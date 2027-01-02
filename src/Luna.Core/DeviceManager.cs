using System.Collections.Immutable;

namespace Luna.Core;

/// <summary>One device with its own controller, session and state. Commands go to this object, so choosing
/// another device can never redirect them.</summary>
public sealed class ManagedDevice
{
    private readonly DeviceController controller;
    private readonly Scope scope;
    internal DeviceIdentity Latest;
    private string? stableKey, known;

    public DeviceModel Model { get; }
    public string InstanceId => Latest.InstanceId;
    /// <summary>The current identity, also while the device is not connected.</summary>
    public DeviceIdentity Identity => State.Identity ?? Latest;
    /// <summary>Finds the user's settings of this unit. Null while another attached device has the same key, so use this
    /// one and not the key in <see cref="Identity"/>.</summary>
    public string? StableKey { get => Volatile.Read(ref stableKey); internal set => Volatile.Write(ref stableKey, value); }
    public DeviceState State => controller.State;
    /// <summary>True if another unit has taken over the InstanceId, as in the same port. Windows may not give the key for
    /// a while, which proves nothing, so the last known one counts.</summary>
    internal bool ReplacedBy(DeviceIdentity found) => known != null && found.StableKey != null && found.StableKey != known;
    internal void Recognize(FoundDevice found)
    {
        StableKey = found.Key;
        known = found.Identity.StableKey ?? known;
    }
    internal bool Busy => State is { Saving: true } or { Pending: not null };
    /// <summary>A search leaves it alone: it works, is being connected, or shows how a change went wrong.</summary>
    internal bool Settled => Busy || State is { Status: Connection.Connected or Connection.Discovering or Connection.Connecting or
        Connection.Reconnecting } || Failed;
    /// <summary>Shows how a change went wrong. Nobody but the user may clear that.</summary>
    internal bool Failed => State.Error is Fault.Uncertain or Fault.Restored or Fault.Invalid;

    /// <param name="earlier">Ends when the sessions of the same device from before its removal are closed.</param>
    internal ManagedDevice(DeviceAdapter adapter, DeviceIdentity identity, Task earlier, TimeSpan? timeout, Action changed, Action<string> unexpected)
    {
        Model = adapter.Model;
        Latest = identity;
        scope = adapter.Backend is ISoundBackend ? new SoundScope(adapter.Backend, identity.InstanceId, earlier)
            : new Scope(adapter.Backend, identity.InstanceId, earlier);
        controller = new(scope, timeout);
        controller.Changed += changed;
        controller.Unexpected += unexpected;
    }

    /// <summary>Does nothing once the device is gone, so a timer may still hold it.</summary>
    public Task CheckAsync(bool curve = false)
    {
        try { return controller.CheckAsync(curve); }
        catch (ObjectDisposedException) { return Task.CompletedTask; }
    }

    /// <summary>The change has to name the connection it was made for, and a curve has to fit the model.</summary>
    public Task SubmitAsync(Change change) => change.Target == null || change is SetCurve curve && Model.Equalizer?.Fits(curve.Value) != true
        ? Task.FromException(new DeviceException(Fault.Invalid)) : Present(() => controller.SubmitAsync(change));

    public Task ApplyAsync(SetDemoLevel command) => Present(() => controller.ApplyAsync(command));

    private static Task Present(Func<Task> start)
    {
        try { return start(); }
        catch (ObjectDisposedException) { return Task.FromException(new DeviceException(Fault.Removed)); }
    }

    /// <param name="found">The identity from a scan that has just ended, which saves a second one.</param>
    internal Task RefreshAsync(DeviceIdentity? found)
    {
        if (found != null) Latest = found;
        scope.Found = found;
        return controller.RefreshAsync();
    }

    internal Task SuspendAsync() => controller.SuspendAsync();
    internal Task StopAsync() => controller.DisposeAsync().AsTask();

    // Lets a controller see only its own device.
    private class Scope(IDeviceBackend backend, string id, Task earlier) : IDeviceBackend
    {
        internal DeviceIdentity? Found;

        public async Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token)
        {
            if (Interlocked.Exchange(ref Found, null) is { } found) return [found];
            return [.. (await backend.DiscoverAsync(token).ConfigureAwait(false)).Where(d => d.InstanceId == id)];
        }

        public async Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token)
        {
            if (device.InstanceId != id) throw new DeviceException(Fault.Invalid);
            await earlier.WaitAsync(token).ConfigureAwait(false);
            return await backend.OpenAsync(device, token).ConfigureAwait(false);
        }
    }

    private sealed class SoundScope(IDeviceBackend backend, string id, Task earlier) : Scope(backend, id, earlier), ISoundBackend;
}

/// <summary>Keeps one independent <see cref="ManagedDevice"/> per attached device and remembers which one the user chose.
/// All members may be called from any thread. Events come from worker threads.</summary>
public sealed class DeviceManager(DeviceRegistry registry, TimeSpan? timeout = null) : IAsyncDisposable
{
    private sealed record View(ImmutableArray<ManagedDevice> Devices, ManagedDevice? Active, DeviceState Empty);

    private readonly object sync = new();
    private View view = new([], null, new());
    private CancellationTokenSource? scan;
    private Task closing = Task.CompletedTask;
    // Removed devices whose sessions are not closed yet, by InstanceId.
    private readonly Dictionary<string, Task> leaving = [];
    private bool disposed;

    public ImmutableArray<ManagedDevice> Devices => Volatile.Read(ref view).Devices;
    public ManagedDevice? Active => Volatile.Read(ref view).Active;
    /// <summary>The state of the active device, or of the search while there is none.</summary>
    public DeviceState State => Volatile.Read(ref view) is var now && now.Active != null ? now.Active.State : now.Empty;
    /// <summary>The StableKey of the device to choose when it is attached and nothing else is active yet.</summary>
    public string? Preferred { get; set; }
    public event Action? Changed;
    /// <summary>The type name of an exception that no device fault explains.</summary>
    public event Action<string>? Unexpected;

    private void Notify() => Changed?.Invoke();
    private void Report(string type) => Unexpected?.Invoke(type);

    /// <summary>False if the device is gone. Work already started for another device continues there.</summary>
    public bool Select(string instanceId)
    {
        lock (sync)
        {
            if (disposed || view.Devices.FirstOrDefault(d => d.InstanceId == instanceId) is not { } device) return false;
            Volatile.Write(ref view, view with { Active = device });
            Preferred = device.StableKey;
        }
        Notify();
        return true;
    }

    /// <summary>Looks for devices, connects new and lost ones, drops removed ones. Devices that work, are being
    /// connected or show a failed change are left alone. With <paramref name="active"/> the active one is read again,
    /// unless it is being written to or a change has failed since this call.</summary>
    public Task RefreshAsync(bool active = true)
    {
        CancellationTokenSource ticket;
        DeviceState? seen;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            scan?.Cancel();
            ticket = scan = new();
            seen = view.Active?.State;
            if (view.Active == null) Volatile.Write(ref view, view with { Empty = new(Connection.Discovering) });
        }
        return Task.Run(() => ScanAsync(ticket, active, seen));
    }

    private async Task ScanAsync(CancellationTokenSource ticket, bool active, DeviceState? seen)
    {
        Task current = Task.CompletedTask;
        try
        {
            Notify();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ticket.Token);
            limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(16));
            var found = await registry.DiscoverAsync(limit.Token).ConfigureAwait(false);
            lock (sync)
            {
                if (scan != ticket) return;
                scan = null;
                current = Update(found, active, seen);
            }
            foreach (var error in found.Failed.Values)
                if (error is not (DeviceException or OperationCanceledException or IOException or UnauthorizedAccessException))
                    Report(error.GetType().Name);
            Notify();
        }
        finally { ticket.Dispose(); }
        await current.ConfigureAwait(false);
    }

    // Returns the work of the active device. The others connect on their own and report through Changed.
    private Task Update(Inventory found, bool active, DeviceState? seen)
    {
        // The user can only have dismissed the failure that was shown when the refresh was asked for.
        bool Kept(ManagedDevice d) => d.Busy || d.Failed && !(active && d == view.Active && ReferenceEquals(d.State, seen));
        var identities = found.Found.ToDictionary(d => d.Identity.InstanceId);
        var kept = view.Devices.Where(d => (identities.TryGetValue(d.InstanceId, out var f) ? !d.ReplacedBy(f.Identity)
            : found.Failed.ContainsKey(d.Model.Id)) || Kept(d)).ToArray();
        var gone = view.Devices.Except(kept).ToArray();
        foreach (string id in leaving.Where(l => l.Value.IsCompleted).Select(l => l.Key).ToArray()) leaving.Remove(id);
        // Before the new devices, because one of them can have the id of a device that leaves and has to wait for it.
        foreach (var device in gone)
            leaving[device.InstanceId] = Task.WhenAll(leaving.GetValueOrDefault(device.InstanceId, Task.CompletedTask), device.StopAsync());
        closing = Task.WhenAll([closing, .. gone.Select(d => leaving[d.InstanceId])]);
        var added = identities.Values.Where(f => kept.All(d => d.InstanceId != f.Identity.InstanceId))
            .Select(f => new ManagedDevice(f.Adapter, f.Identity,
                leaving.GetValueOrDefault(f.Identity.InstanceId, Task.CompletedTask), timeout, Notify, Report)).ToArray();
        ImmutableArray<ManagedDevice> all = [.. kept, .. added];
        foreach (var device in all)
            if (identities.TryGetValue(device.InstanceId, out var present) && !device.ReplacedBy(present.Identity)) device.Recognize(present);
        var previous = view.Active;
        var chosen = previous != null && all.Contains(previous) ? previous
            : all.FirstOrDefault(d => d.StableKey is { } key && key == Preferred)
            ?? all.FirstOrDefault(d => d.Model.Id == previous?.Model.Id) ?? all.FirstOrDefault();

        // Started before it is published, so nobody sees a new device as disconnected first.
        var current = Task.CompletedTask;
        foreach (var device in all)
        {
            if (active && device == chosen ? Kept(device) : device.Settled) continue;
            var work = device.RefreshAsync(identities.TryGetValue(device.InstanceId, out var f) ? f.Identity : null);
            if (device == chosen) current = work;
        }
        var failure = found.Failed.Values.FirstOrDefault();
        Volatile.Write(ref view, new(all, chosen, failure == null ? new() : DeviceController.Failed(DeviceController.FaultOf(failure), null)));
        return current;
    }

    public Task SuspendAsync()
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            scan?.Cancel();
            scan = null;
            Volatile.Write(ref view, view with { Empty = new(Connection.Suspended) });
            return Task.WhenAll(view.Devices.Select(d => d.SuspendAsync()));
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (sync)
        {
            if (!disposed)
            {
                disposed = true;
                scan?.Cancel();
                scan = null;
                closing = Task.WhenAll([closing, .. view.Devices.Select(d => d.StopAsync())]);
            }
            return new(closing);
        }
    }
}
