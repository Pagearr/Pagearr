using System.Collections.Concurrent;
using System.Globalization;
using System.Threading.Channels;
using Pagearr.Common;

namespace Pagearr.Host.Logging;

/// <summary>
/// Writes logs to &lt;config&gt;/logs/pagearr.yyyy-MM-dd.txt, one file per day (old files are removed by
/// Housekeeping). Secrets are cleansed before anything reaches the disk. Writing happens on a background
/// task so logging never blocks a request.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _folder;
    private readonly Channel<string> _lines = Channel.CreateBounded<string>(new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();
    private readonly Task _writer;

    public FileLoggerProvider(AppFolders folders)
    {
        _folder = Path.Combine(folders.ConfigDir, "logs");
        Directory.CreateDirectory(_folder);
        _writer = Task.Run(WriteAsync);
    }

    public string Folder => _folder;

    public ILogger CreateLogger(string categoryName) => _loggers.GetOrAdd(categoryName, name => new FileLogger(name, this));

    public void Dispose()
    {
        _lines.Writer.TryComplete();
        _writer.Wait(TimeSpan.FromSeconds(5));
    }

    private void Enqueue(string line) => _lines.Writer.TryWrite(line);

    private async Task WriteAsync()
    {
        await foreach (var line in _lines.Reader.ReadAllAsync())
        {
            try
            {
                var file = Path.Combine(_folder, $"pagearr.{DateTime.UtcNow:yyyy-MM-dd}.txt");
                await File.AppendAllTextAsync(file, line);
            }
            catch (IOException)
            {
                // The disk being full must not take the app down; console logging continues.
            }
        }
    }

    private sealed class FileLogger(string category, FileLoggerProvider provider) : ILogger
    {
        private readonly string _shortCategory = category[(category.LastIndexOf('.') + 1)..];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var level = logLevel switch
            {
                LogLevel.Information => "Info",
                LogLevel.Warning => "Warn",
                LogLevel.Error => "Error",
                LogLevel.Critical => "Fatal",
                _ => logLevel.ToString(),
            };
            var message = formatter(state, exception);
            if (exception is not null)
            {
                message += Environment.NewLine + exception;
            }

            var time = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.f", CultureInfo.InvariantCulture);
            provider.Enqueue($"{time}|{level}|{_shortCategory}|{LogCleanser.Cleanse(message).Replace("\n", "\n    ")}{Environment.NewLine}");
        }
    }
}
