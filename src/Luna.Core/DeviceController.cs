namespace Luna.Core;

/// <summary>One serialized session. A rescan, suspend or stop supersedes prior work.</summary>
public sealed class DeviceController(IDeviceBackend backend, TimeSpan? timeout = null) : IAsyncDisposable
{
    private enum Job { Scan, Write, Suspend, Stop }
    private readonly object sync = new();
    private readonly SemaphoreSlim lane = new(1);
    private CancellationTokenSource? current;
    private IDeviceSession? session;
    private DeviceState state = new();
    private bool disposed;
    private Task? stop;

    public DeviceState State => Volatile.Read(ref state);
    public event Action? Changed;
    public Task RefreshAsync(CancellationToken token = default) => Start(Job.Scan, null, token);
    public Task SuspendAsync() => Start(Job.Suspend, null, default);
    public Task ApplyAsync(SetDemoLevel command, CancellationToken token = default) =>
        Start(Job.Write, command, token);

    private Task Start(Job job, SetDemoLevel? command, CancellationToken token)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            token.ThrowIfCancellationRequested();
            if (job == Job.Write)
            {
                if (current != null) return Task.FromException(new DeviceException(Fault.Busy));
                if (state is not { Status: Connection.Connected, Stale: false,
                    Confirmed.Capabilities.DemoLevel: Support.Supported, Identity.Transport: Transport.Simulation })
                    return Task.FromException(new DeviceException(Fault.Unsupported));
                if (command is not { Value: >= 0 and <= 100 })
                    return Task.FromException(new DeviceException(Fault.Invalid));
            }

            current?.Cancel();
            var ticket = current = CancellationTokenSource.CreateLinkedTokenSource(token);
            var initial = job switch
            {
                Job.Write => state with { Pending = command, Error = Fault.None },
                Job.Suspend => new DeviceState(Connection.Suspended),
                Job.Stop => new DeviceState(),
                _ => new DeviceState(state.Identity == null ? Connection.Discovering : Connection.Reconnecting)
            };
            Volatile.Write(ref state, initial);
            return Task.Run(() => RunAsync(job, initial, ticket, token));
        }
    }

    private async Task RunAsync(Job job, DeviceState initial, CancellationTokenSource ticket, CancellationToken external)
    {
        var entered = false;
        var final = initial;
        try
        {
            if (ticket.IsCancellationRequested && !external.IsCancellationRequested) return;
            if (job is Job.Scan or Job.Write) Changed?.Invoke();
            await lane.WaitAsync(ticket.Token).ConfigureAwait(false);
            entered = true;
            ticket.Token.ThrowIfCancellationRequested();
            if (job != Job.Write) await CloseAsync().ConfigureAwait(false);
            if (job is Job.Suspend or Job.Stop) return;
            ticket.CancelAfter(timeout ?? TimeSpan.FromSeconds(3));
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
            }
            ticket.Token.ThrowIfCancellationRequested();
            var reading = initial.Pending is { } command
                ? await session!.ApplyAsync(command, ticket.Token).ConfigureAwait(false)
                : await session!.ReadAsync(ticket.Token).ConfigureAwait(false);
            ticket.Token.ThrowIfCancellationRequested();
            Validate(reading);
            if (initial.Pending != null && reading.DemoLevel != initial.Pending.Value)
                throw new DeviceException(Fault.Write);

            final = reading.Linked == true
                ? new(Connection.Connected, id, reading, LastUpdatedAt: DateTimeOffset.UtcNow, Stale: false)
                : new(Connection.Unavailable, id, Error: reading.Linked == false ? Fault.LinkLost : Fault.LinkUnknown);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var error = ex switch
            {
                OperationCanceledException => Fault.Timeout,
                DeviceException e => e.Fault,
                UnauthorizedAccessException => Fault.Busy,
                _ => job == Job.Write ? Fault.Write : Fault.Read
            };
            final = error switch
            {
                Fault.Removed => new(Error: error),
                Fault.Busy => new(Connection.Unavailable, final.Identity, Error: error),
                _ => new(Connection.Faulted, final.Identity, Error: error)
            };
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
                    catch (Exception e) when (e is not OutOfMemoryException) { final = new(Connection.Faulted, Error: Fault.Read); }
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
        }
    }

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
