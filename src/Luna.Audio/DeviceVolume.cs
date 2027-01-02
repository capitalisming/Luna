using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Channels;

namespace Luna.Audio;

public enum AudioFlow { Playback, Microphone }

public enum EndpointStatus
{
    Unknown,
    /// <summary>Windows has no active endpoint of this device.</summary>
    Absent,
    /// <summary>The device has several. Luna does not guess which one is meant.</summary>
    Ambiguous,
    Ready,
    /// <summary>Windows did not answer. Refresh tries again.</summary>
    Failed
}

/// <param name="Level">The position of the Windows slider from 0 to 1. Neither dB nor loudness.</param>
public readonly record struct EndpointState(EndpointStatus Status, float Level = 0, bool Muted = false);
public sealed record VolumeState(EndpointState Playback, EndpointState Microphone)
{
    public EndpointState this[AudioFlow flow] => flow == AudioFlow.Playback ? Playback : Microphone;
}

/// <summary>The part of Windows that DeviceVolume needs. Tests replace it.</summary>
internal interface IAudioSystem : IDisposable
{
    /// <summary>An endpoint came or went. Any thread.</summary>
    event Action? EndpointsChanged;
    /// <summary>All active endpoints with the physical device they belong to, null if Windows does not say.</summary>
    IReadOnlyList<(string Id, Guid? Container)> List(AudioFlow flow);
    IAudioEndpoint Open(string id);
}

internal interface IAudioEndpoint : IDisposable
{
    /// <summary>Level or mute changed, here or in another program. Any thread.</summary>
    event Action? Changed;
    (float Level, bool Muted) Read();
    void SetLevel(float level);
    void SetMuted(bool muted);
}

/// <summary>Windows volume and mute of one physical device. The device is recognized by its Windows container id, which its
/// control interface and its endpoints share. Names and the default device play no part. Nothing changes without a call
/// to SetLevelAsync or SetMutedAsync. Events instead of polling, and no audio stream is opened.</summary>
public sealed class DeviceVolume : IAsyncDisposable
{
    // Windows puts everything that is built into the computer in this container, so it proves nothing.
    private static readonly Guid Computer = new("00000000-0000-0000-FFFF-FFFFFFFFFFFF");

    private sealed class Line
    {
        public string? Id;
        public IAudioEndpoint? Endpoint;
        public float? Wanted;
        public bool Written;
        public int Reading;
    }

    private readonly Guid container;
    private readonly Func<IAudioSystem> connect;
    private readonly Line[] lines = [new(), new()];
    // One reader: Windows is called by one worker at a time and never by the user interface or from a callback.
    private readonly Channel<Action> work = Channel.CreateUnbounded<Action>(new() { SingleReader = true });
    private readonly Task worker;
    private readonly Lock gate = new();
    private IAudioSystem? system;
    private int scanning;
    private volatile VolumeState state = new(default, default);

    /// <summary>Latest known values.</summary>
    public VolumeState State => state;
    /// <summary>State has changed. Raised on a worker thread, which must not be blocked.</summary>
    public event Action? Changed;

    [SupportedOSPlatform("windows")]
    public DeviceVolume(Guid container) : this(container, () => new WindowsAudioSystem()) { }

    internal DeviceVolume(Guid container, Func<IAudioSystem> connect)
    {
        if (container == Guid.Empty || container == Computer) throw new ArgumentException("Not one device", nameof(container));
        (this.container, this.connect) = (container, connect);
        worker = Task.Run(RunAsync);
        work.Writer.TryWrite(Connect);
    }

    private async Task RunAsync()
    {
        try { await foreach (var action in work.Reader.ReadAllAsync().ConfigureAwait(false)) action(); }
        finally
        {
            work.Writer.TryComplete();
            Disconnect();
        }
    }

    /// <summary>Starts over, for example after sleep. Changes no setting.</summary>
    public Task RefreshAsync() => DoAsync(() => { Connect(); return true; });

    /// <returns>False if nothing was changed, because there is no single endpoint or Windows refused.</returns>
    public Task<bool> SetLevelAsync(AudioFlow flow, float level)
    {
        if (level is not (>= 0 and <= 1)) throw new ArgumentOutOfRangeException(nameof(level));
        var line = lines[(int)flow];
        // Only the latest position of a slider counts. Those that Windows has not seen yet are dropped.
        lock (gate) line.Wanted = level;
        return DoAsync(() =>
        {
            float? wanted;
            lock (gate) (wanted, line.Wanted) = (line.Wanted, null);
            // Already done by an earlier call in the queue: its outcome holds for this one too.
            return wanted is { } value ? line.Written = Write(flow, e => e.SetLevel(value)) : line.Written;
        });
    }

    /// <returns>False if nothing was changed.</returns>
    public Task<bool> SetMutedAsync(AudioFlow flow, bool muted) => DoAsync(() => Write(flow, e => e.SetMuted(muted)));

    /// <summary>Turns mute on or off by what Windows holds at that moment.</summary>
    public Task<bool> ToggleMutedAsync(AudioFlow flow) => DoAsync(() => Write(flow, e => e.SetMuted(!e.Read().Muted)));

    private async Task<bool> DoAsync(Func<bool> action)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool queued = work.Writer.TryWrite(() =>
        {
            try { done.SetResult(action()); }
            catch (Exception e) { done.SetException(e); }
        });
        return queued && await done.Task.ConfigureAwait(false);
    }

    private static bool Expected(Exception e) => e is COMException or UnauthorizedAccessException or InvalidCastException or
        FileNotFoundException or ArgumentException or NotImplementedException;

    private bool Write(AudioFlow flow, Action<IAudioEndpoint> change)
    {
        if (lines[(int)flow].Endpoint is not { } endpoint) return false;
        try { change(endpoint); }
        catch (Exception e) when (Expected(e))
        {
            // Probably unplugged a moment ago. Look again, but never repeat the change.
            Scan(true);
            return false;
        }
        Read(flow);
        return true;
    }

    private void Connect()
    {
        Disconnect();
        try
        {
            system = connect();
            system.EndpointsChanged += () =>
            {
                if (Interlocked.Exchange(ref scanning, 1) == 0) work.Writer.TryWrite(() => Scan(false));
            };
            Scan(false);
        }
        catch (Exception e) when (Expected(e)) { Publish(new(new(EndpointStatus.Failed), new(EndpointStatus.Failed))); }
    }

    private void Disconnect()
    {
        foreach (var line in lines) Close(line);
        system?.Dispose();
        system = null;
    }

    private static void Close(Line line)
    {
        line.Endpoint?.Dispose();
        (line.Endpoint, line.Id) = (null, null);
    }

    private void Scan(bool reopen)
    {
        // Cleared first: a change during the scan asks for another one.
        Volatile.Write(ref scanning, 0);
        if (system == null) return;
        var found = state;
        foreach (var flow in new[] { AudioFlow.Playback, AudioFlow.Microphone })
        {
            var line = lines[(int)flow];
            EndpointState result;
            try
            {
                var ids = system.List(flow).Where(e => e.Container == container).Select(e => e.Id).ToArray();
                if (ids.Length != 1)
                {
                    Close(line);
                    result = new(ids.Length == 0 ? EndpointStatus.Absent : EndpointStatus.Ambiguous);
                }
                else
                {
                    if (reopen || line.Id != ids[0])
                    {
                        Close(line);
                        var endpoint = system.Open(ids[0]);
                        (line.Endpoint, line.Id) = (endpoint, ids[0]);
                        endpoint.Changed += () =>
                        {
                            // The values in a notification can be older than a change made since. Ask for the current ones.
                            if (Interlocked.Exchange(ref line.Reading, 1) != 0) return;
                            work.Writer.TryWrite(() =>
                            {
                                Volatile.Write(ref line.Reading, 0);
                                if (ReferenceEquals(line.Endpoint, endpoint)) Read(flow);
                            });
                        };
                    }
                    result = Values(line.Endpoint!);
                }
            }
            catch (Exception e) when (Expected(e))
            {
                Close(line);
                result = new(EndpointStatus.Failed);
            }
            found = With(found, flow, result);
        }
        Publish(found);
    }

    private static VolumeState With(VolumeState state, AudioFlow flow, EndpointState value) =>
        flow == AudioFlow.Playback ? state with { Playback = value } : state with { Microphone = value };

    private static EndpointState Values(IAudioEndpoint endpoint)
    {
        var (level, muted) = endpoint.Read();
        return level is >= 0 and <= 1 ? new(EndpointStatus.Ready, level, muted) : new(EndpointStatus.Failed);
    }

    private void Read(AudioFlow flow)
    {
        if (lines[(int)flow].Endpoint is not { } endpoint) return;
        try { Publish(With(state, flow, Values(endpoint))); }
        catch (Exception e) when (Expected(e))
        {
            Close(lines[(int)flow]);
            Publish(With(state, flow, new(EndpointStatus.Failed)));
        }
    }

    private void Publish(VolumeState next)
    {
        // An echo of Luna's own change brings no new values, so it ends here.
        if (next == state) return;
        state = next;
        Changed?.Invoke();
    }

    /// <summary>Finishes the work under way, then releases everything in Windows.</summary>
    public async ValueTask DisposeAsync()
    {
        work.Writer.TryComplete();
        await worker.ConfigureAwait(false);
    }
}
