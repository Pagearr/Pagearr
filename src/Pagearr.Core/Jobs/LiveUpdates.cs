using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Pagearr.Core.Jobs;

/// <summary>Tells open browser windows that something changed, so they load it again (Sonarr: SignalR).</summary>
public sealed class LiveUpdates
{
    private readonly ConcurrentDictionary<Channel<bool>, byte> _listeners = new();

    public void Changed()
    {
        foreach (var listener in _listeners.Keys)
        {
            listener.Writer.TryWrite(true);
        }
    }

    /// <summary>Holds one waiting signal at most: many changes in a row are one reload.</summary>
    public Channel<bool> Listen()
    {
        var channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        _listeners[channel] = 0;
        return channel;
    }

    public void Stop(Channel<bool> channel) => _listeners.TryRemove(channel, out _);
}
