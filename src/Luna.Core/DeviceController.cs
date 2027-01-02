namespace Luna.Core;

/// <summary>One serialized session. A rescan, suspend or stop supersedes prior work.</summary>
public sealed class DeviceController(IDeviceBackend backend, TimeSpan? timeout = null) : IAsyncDisposable
{
    private enum Job { Scan, Write, Submit, Check, Curve, Suspend, Stop }
    private readonly object sync = new();
    private readonly SemaphoreSlim lane = new(1);
    private CancellationTokenSource? current;
    private static long sessions;
    private IDeviceSession? session;
    private DeviceSessionId opened;
    private DeviceState state = new();
    private bool disposed;
    private Task? stop;

    public DeviceState State => Volatile.Read(ref state);
    public event Action? Changed;
    /// <summary>The type name of an exception that no device fault explains.</summary>
    public event Action<string>? Unexpected;
    public Task RefreshAsync(CancellationToken token = default) => Start(Job.Scan, null, token);
    public Task SuspendAsync() => Start(Job.Suspend, null, default);
    public Task ApplyAsync(SetDemoLevel command, CancellationToken token = default) =>
        Start(Job.Write, command, token);

    public Task CheckAsync(bool curve = false) => Start(curve ? Job.Curve : Job.Check, null, default);
    /// <summary>Ends normally if <see cref="State"/> shows the result: the new values or the fault. If sleep or exit replaced
    /// that state, it ends normally only after a confirmed change, with OperationCanceledException if nothing was sent, and
    /// with Fault.Restored, Fault.Uncertain or the reason of a refusal otherwise.</summary>
    public Task SubmitAsync(Change change) => Start(Job.Submit, null, default, change);

    private Task Start(Job job, SetDemoLevel? command, CancellationToken token, Change? change = null)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            token.ThrowIfCancellationRequested();
            if (job is Job.Check or Job.Curve or Job.Submit)
            {
                if (current != null || session is not ISoundSession ||
                    state is not { Status: Connection.Connected, Stale: false, Identity.Transport: not Transport.Simulation })
                    return job != Job.Submit ? Task.CompletedTask : Task.FromException(new DeviceException(Fault.Busy));
                if (job == Job.Submit && (change == null || !ReferenceEquals(state.Confirmed?.Sound, change.Expected) ||
                    change.In(state.Confirmed!.Capabilities) != Support.Supported || change.Target is { } target && target != state.Target))
                    return Task.FromException(new DeviceException(Fault.Invalid));
            }
            if (job == Job.Write)
            {
                if (current != null) return Task.FromException(new DeviceException(Fault.Busy));
                if (state is not { Status: Connection.Connected, Stale: false,
                    Confirmed.Capabilities.DemoLevel: Support.Supported, Identity.Transport: Transport.Simulation })
                    return Task.FromException(new DeviceException(Fault.Unsupported));
                if (command is not { Value: >= 0 and <= 100 })
                    return Task.FromException(new DeviceException(Fault.Invalid));
            }

            var replaced = current;
            var ticket = current = CancellationTokenSource.CreateLinkedTokenSource(token);
            var initial = job switch
            {
                Job.Check or Job.Curve => state,
                Job.Submit => state with { Saving = true },
                Job.Write => state with { Pending = command, Error = Fault.None },
                Job.Suspend => new DeviceState(Connection.Suspended),
                Job.Stop => new DeviceState(),
                _ => new DeviceState(state.Identity == null ? Connection.Discovering : Connection.Reconnecting)
            };
            Volatile.Write(ref state, initial);
            // Last, because the replaced job can finish inside this call and must see that it was replaced.
            replaced?.Cancel();
            return Task.Run(() => RunAsync(job, initial, ticket, token, change));
        }
    }

    private async Task RunAsync(Job job, DeviceState initial, CancellationTokenSource ticket, CancellationToken external, Change? change)
    {
        var entered = false;
        var superseded = false;
        var sent = false;
        var answered = false;
        var dropped = false;
        var final = initial;
        try
        {
            // The caller of a change has to learn that it was dropped, so that one goes on to the cancelled wait.
            if (job != Job.Submit && ticket.IsCancellationRequested && !external.IsCancellationRequested) return;
            if (job is Job.Scan or Job.Write or Job.Submit) Changed?.Invoke();
            await lane.WaitAsync(ticket.Token).ConfigureAwait(false);
            entered = true;
            ticket.Token.ThrowIfCancellationRequested();
            if (job is Job.Scan or Job.Stop or Job.Suspend) await CloseAsync().ConfigureAwait(false);
            if (job is Job.Suspend or Job.Stop) return;
            ticket.CancelAfter(timeout ?? TimeSpan.FromSeconds(job == Job.Submit ? 34 : backend is ISoundBackend ? 16 : 3));
            var id = initial.Identity;
            if (job == Job.Scan)
            {
                var devices = await backend.DiscoverAsync(ticket.Token).ConfigureAwait(false);
                ticket.Token.ThrowIfCancellationRequested();
                if (devices.Count != 1)
                {
                    final = devices.Count == 0 ? new() : new(Connection.Unavailable, Error: Fault.Multiple);
                    return;
                }

                id = devices[0];
                final = new(Connection.Connecting, id);
                lock (sync)
                {
                    if (current != ticket) return;
                    Volatile.Write(ref state, final);
                }
                Changed?.Invoke();
                session = await backend.OpenAsync(id, ticket.Token).ConfigureAwait(false);
                opened = new(Interlocked.Increment(ref sessions));
            }
            ticket.Token.ThrowIfCancellationRequested();
            // The last look before the device gets the change. The session then checks the device behind its handle.
            if (change?.Target is { } wanted && wanted != new DeviceTarget(id!.InstanceId, opened)) throw new DeviceException(Fault.Invalid);
            sent = true;
            var reading = job == Job.Submit ? await ((ISoundSession)session!).SubmitAsync(change!, ticket.Token).ConfigureAwait(false)
                : job == Job.Check ? await ((ISoundSession)session!).CheckLinkAsync(ticket.Token).ConfigureAwait(false)
                : job == Job.Curve ? await ((ISoundSession)session!).ReadCurveAsync(ticket.Token).ConfigureAwait(false)
                : initial.Pending is { } command
                ? await session!.ApplyAsync(command, ticket.Token).ConfigureAwait(false)
                : await session!.ReadAsync(ticket.Token).ConfigureAwait(false);
            answered = true;
            // A session answers a change only after reading it back, so that result counts even if it is late.
            if (job != Job.Submit) ticket.Token.ThrowIfCancellationRequested();
            Validate(reading);
            if (initial.Pending != null && reading.DemoLevel != initial.Pending.Value)
                throw new DeviceException(Fault.Write);

            final = reading.Linked == true
                ? new(Connection.Connected, id, reading, LastUpdatedAt: DateTimeOffset.UtcNow, Stale: false, Session: opened)
                : new(Connection.Unavailable, id, Error: reading.Issue != Fault.None ? reading.Issue :
                    reading.Linked == false ? Fault.LinkLost : Fault.LinkUnknown, Endpoints: reading.Sound);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            dropped = !sent && ex is OperationCanceledException;
            var error = FaultOf(ex, job == Job.Write ? Fault.Write : Fault.Read);
            // The session reports the listed faults only when nothing was written or a rollback is confirmed.
            // Once it has answered, the change was made.
            if (job == Job.Submit && (answered || error is not (Fault.Restored or Fault.Invalid or Fault.Unsupported or Fault.Busy
                or Fault.LinkLost or Fault.Denied or Fault.Removed or Fault.Wired or Fault.Multiple)))
                error = Fault.Uncertain;
            if (ex is not (DeviceException or OperationCanceledException or IOException or UnauthorizedAccessException))
                Unexpected?.Invoke(ex.GetType().Name);
            final = Failed(error, final.Identity);
            if (external.IsCancellationRequested)
            {
                final = new();
                external.ThrowIfCancellationRequested();
            }
        }
        finally
        {
            if (entered)
            {
                if (final.Status != Connection.Connected)
                {
                    try { await CloseAsync().ConfigureAwait(false); }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        // How a change ended matters more than a session that does not close cleanly.
                        if (final.Error is not (Fault.Uncertain or Fault.Restored)) final = new(Connection.Faulted, Error: Fault.Read);
                    }
                }
                lane.Release();
            }

            bool accepted;
            lock (sync)
            {
                accepted = current == ticket;
                if (accepted)
                {
                    current = null;
                    Volatile.Write(ref state, final);
                }
                ticket.Dispose();
            }
            if (accepted) Changed?.Invoke();
            superseded = !accepted;
        }
        // Sleep or exit replaced this write. The new state cannot show how it ended, so the caller has to.
        if (!superseded || job != Job.Submit) return;
        if (dropped) throw new OperationCanceledException();
        if (final.Error != Fault.None) throw new DeviceException(final.Error);
    }

    internal static Fault FaultOf(Exception error, Fault other = Fault.Read) => error switch
    {
        OperationCanceledException => Fault.Timeout,
        DeviceException e => e.Fault,
        UnauthorizedAccessException => Fault.Busy,
        _ => other
    };

    internal static DeviceState Failed(Fault error, DeviceIdentity? identity) => error switch
    {
        Fault.Removed => new(Error: error),
        Fault.Busy => new(Connection.Unavailable, identity, Error: error),
        _ => new(Connection.Faulted, identity, Error: error)
    };

    private static void Validate(Reading reading)
    {
        if (reading.BatteryPercent is < 0 or > 100 || reading.DemoLevel is < 0 or > 100 ||
            (reading.BatteryPercent.HasValue && reading.Capabilities.Battery != Support.Supported) ||
            (reading.DemoLevel.HasValue && reading.Capabilities.DemoLevel != Support.Supported))
            throw new DeviceException(Fault.Invalid);
    }

    private async ValueTask CloseAsync()
    {
        var previous = session;
        session = null;
        if (previous != null) await previous.DisposeAsync().ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        lock (sync)
        {
            stop ??= Start(Job.Stop, null, default);
            disposed = true;
            return new(stop);
        }
    }
}
