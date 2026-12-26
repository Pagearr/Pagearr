using System.Collections.Concurrent;
using System.Threading.Channels;
using Dapper;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pagearr.Core.Datastore;

namespace Pagearr.Core.Jobs;

/// <summary>A unit of background work. Scheduled when <see cref="DefaultInterval"/> is set, otherwise manual only.</summary>
public interface IPagearrTask
{
    /// <summary>Stable command name used by the API, e.g. "RefreshPodcasts".</summary>
    string Name { get; }

    string DisplayName { get; }

    /// <summary>Zero for tasks that only run when started from the UI, API or another task.</summary>
    TimeSpan DefaultInterval { get; }

    /// <param name="itemId">Optional target (e.g. one podcast); null means everything.</param>
    Task ExecuteAsync(int? itemId, CancellationToken cancellationToken);
}

public enum CommandStatus
{
    Queued,
    Started,
    Completed,
    Failed,
    Cancelled,
}

public sealed class CommandModel
{
    public int Id { get; init; }

    public required string Name { get; init; }

    public required string DisplayName { get; init; }

    public int? ItemId { get; init; }

    public required string Trigger { get; init; }

    public CommandStatus Status { get; set; }

    public DateTime Queued { get; init; }

    public DateTime? Started { get; set; }

    public DateTime? Ended { get; set; }

    public string? Message { get; set; }
}

public sealed record ScheduledTaskModel(
    string Name,
    string DisplayName,
    int IntervalMinutes,
    DateTime LastExecution,
    DateTime? LastStartTime,
    DateTime NextExecution,
    bool IsRunning);

/// <summary>
/// Runs scheduled and manual commands in the background, like Sonarr's TaskManager and CommandQueue:
/// the same command (name + item) is never queued or run twice at once, and up to three different
/// commands run in parallel so a long download does not hold back a feed refresh.
/// </summary>
public sealed class TaskManager(
    IEnumerable<IPagearrTask> tasks,
    DbConnectionFactory db,
    LiveUpdates updates,
    ILogger<TaskManager> logger) : BackgroundService
{
    private const int Workers = 3;
    private const int KeepFinished = 100;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);

    private readonly Dictionary<string, IPagearrTask> _tasks = tasks.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
    private readonly Channel<CommandModel> _queue = Channel.CreateUnbounded<CommandModel>();
    private readonly ConcurrentDictionary<int, CommandModel> _commands = new();
    private readonly Lock _lock = new();
    private int _nextId;

    public IReadOnlyCollection<IPagearrTask> Tasks => _tasks.Values;

    public bool IsKnown(string name) => _tasks.ContainsKey(name);

    /// <summary>Queues a command unless the same one is already queued or running; returns the existing one then.</summary>
    public CommandModel Push(string name, int? itemId = null, string trigger = "manual")
    {
        if (!_tasks.TryGetValue(name, out var task))
        {
            throw new ArgumentException($"Unknown command '{name}'.", nameof(name));
        }

        lock (_lock)
        {
            var existing = _commands.Values.FirstOrDefault(c =>
                c.Name == task.Name && c.ItemId == itemId && c.Status is CommandStatus.Queued or CommandStatus.Started);
            if (existing is not null)
            {
                return existing;
            }

            var command = new CommandModel
            {
                Id = Interlocked.Increment(ref _nextId),
                Name = task.Name,
                DisplayName = task.DisplayName,
                ItemId = itemId,
                Trigger = trigger,
                Status = CommandStatus.Queued,
                Queued = DateTime.UtcNow,
            };
            _commands[command.Id] = command;
            Trim();
            _queue.Writer.TryWrite(command);
            return command;
        }
    }

    public IReadOnlyList<CommandModel> Commands() => [.. _commands.Values.OrderByDescending(c => c.Id)];

    public CommandModel? Find(int id) => _commands.GetValueOrDefault(id);

    public IReadOnlyList<ScheduledTaskModel> ScheduledTasks()
    {
        using var connection = db.Open();
        var rows = connection.Query<ScheduledTaskRow>("SELECT \"TypeName\", \"Interval\", \"LastExecution\", \"LastStartTime\" FROM \"ScheduledTasks\"")
            .ToDictionary(r => r.TypeName, StringComparer.OrdinalIgnoreCase);

        return [.. _tasks.Values
            .Where(t => t.DefaultInterval > TimeSpan.Zero && rows.ContainsKey(t.Name))
            .Select(t =>
            {
                var row = rows[t.Name];
                var running = _commands.Values.Any(c => c.Name == t.Name && c.Status == CommandStatus.Started);
                return new ScheduledTaskModel(t.Name, t.DisplayName, row.Interval, Utc(row.LastExecution), row.LastStartTime is { } s ? Utc(s) : null,
                    Utc(row.LastExecution).AddMinutes(row.Interval), running);
            })
            .OrderBy(t => t.DisplayName)];
    }

    /// <summary>Changes how often a scheduled task runs; 0 turns the schedule off.</summary>
    public void SetInterval(string name, int minutes)
    {
        using var connection = db.Open();
        connection.Execute("UPDATE \"ScheduledTasks\" SET \"Interval\" = @minutes WHERE \"TypeName\" = @name", new { minutes, name });
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        EnsureScheduledTasks();

        var workers = Enumerable.Range(0, Workers).Select(_ => WorkAsync(stoppingToken)).ToList();
        try
        {
            using var timer = new PeriodicTimer(PollInterval);
            do
            {
                QueueDueTasks();
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }

        _queue.Writer.TryComplete();
        await Task.WhenAll(workers);
    }

    private void EnsureScheduledTasks()
    {
        using var connection = db.Open();
        foreach (var task in _tasks.Values.Where(t => t.DefaultInterval > TimeSpan.Zero))
        {
            // New tasks count as just run, so a fresh install does not start every job at once (as in Sonarr).
            connection.Execute(
                "INSERT INTO \"ScheduledTasks\" (\"TypeName\", \"Interval\", \"LastExecution\") " +
                "SELECT @name, @interval, @now WHERE NOT EXISTS (SELECT 1 FROM \"ScheduledTasks\" WHERE \"TypeName\" = @name)",
                new { name = task.Name, interval = (int)task.DefaultInterval.TotalMinutes, now = DateTime.UtcNow });
        }
    }

    private void QueueDueTasks()
    {
        try
        {
            foreach (var task in ScheduledTasks().Where(t => t.IntervalMinutes > 0 && t.NextExecution <= DateTime.UtcNow && !t.IsRunning))
            {
                Push(task.Name, trigger: "scheduled");
            }
        }
        catch (Exception e)
        {
            logger.LogError(e, "Could not check scheduled tasks");
        }
    }

    private async Task WorkAsync(CancellationToken stoppingToken)
    {
        await foreach (var command in _queue.Reader.ReadAllAsync(CancellationToken.None))
        {
            if (stoppingToken.IsCancellationRequested)
            {
                command.Status = CommandStatus.Cancelled;
                continue;
            }

            await RunAsync(command, stoppingToken);
        }
    }

    private async Task RunAsync(CommandModel command, CancellationToken stoppingToken)
    {
        var task = _tasks[command.Name];
        command.Status = CommandStatus.Started;
        command.Started = DateTime.UtcNow;
        UpdateSchedule(task, "LastStartTime", command.Started.Value);

        try
        {
            await task.ExecuteAsync(command.ItemId, stoppingToken);
            command.Status = CommandStatus.Completed;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            command.Status = CommandStatus.Cancelled;
        }
        catch (Exception e)
        {
            command.Status = CommandStatus.Failed;
            command.Message = e.Message;
            logger.LogError(e, "{Command} failed", task.DisplayName);
        }
        finally
        {
            command.Ended = DateTime.UtcNow;
        }

        if (command.ItemId is null && command.Status == CommandStatus.Completed)
        {
            UpdateSchedule(task, "LastExecution", command.Ended ?? DateTime.UtcNow);
        }

        updates.Changed();
    }

    private void UpdateSchedule(IPagearrTask task, string column, DateTime value)
    {
        if (task.DefaultInterval <= TimeSpan.Zero)
        {
            return;
        }

        using var connection = db.Open();
        connection.Execute($"UPDATE \"ScheduledTasks\" SET \"{column}\" = @value WHERE \"TypeName\" = @name", new { value, name = task.Name });
    }

    private void Trim()
    {
        foreach (var old in _commands.Values
                     .Where(c => c.Status is not (CommandStatus.Queued or CommandStatus.Started))
                     .OrderByDescending(c => c.Id)
                     .Skip(KeepFinished))
        {
            _commands.TryRemove(old.Id, out _);
        }
    }

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private sealed class ScheduledTaskRow
    {
        public string TypeName { get; set; } = string.Empty;

        public int Interval { get; set; }

        public DateTime LastExecution { get; set; }

        public DateTime? LastStartTime { get; set; }
    }
}
