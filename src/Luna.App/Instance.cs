using System;
using System.Threading;

namespace Luna.App;

/// <summary>One Luna per Windows session. A second start asks the first to show its window.</summary>
internal sealed class Instance : IDisposable
{
    private readonly Mutex mutex;
    public EventWaitHandle Wake { get; }
    public bool First { get; }

    private Instance(EventWaitHandle wake, Mutex mutex, bool first) => (Wake, this.mutex, First) = (wake, mutex, first);

    /// <summary>Null when a copy with other rights, or another program, holds the names.</summary>
    public static Instance? Open(string name)
    {
        EventWaitHandle? wake = null;
        try
        {
            wake = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show");
            var mutex = new Mutex(true, name, out bool first);
            if (!first) wake.Set();
            return new(wake, mutex, first);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            wake?.Dispose();
            return null;
        }
    }

    public void Dispose()
    {
        mutex.Dispose();
        Wake.Dispose();
    }
}
