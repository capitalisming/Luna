using Luna.Core;
using static Cases;

// Several simulated devices behind one DeviceManager. Every device records what reached it.
internal static class DeviceManagerChecks
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);
    private static Sound NewSound(string firmware = "1.5.3") =>
        new(firmware, new([new(Shape.Peak, 1000, 1, -1)], 0), false, true, new(true, 100, 0), OutputGain.High);

    // One attached unit. Sound values are equal between units on purpose: only identity tells them apart.
    private sealed class Unit(string id, string model = "model", string? key = null)
    {
        public DeviceIdentity Identity = new(1, 1, "test", "test", model, id, Transport.UsbHid, 4) { StableKey = key };
        public Sound Sound = NewSound();
        public bool Attached = true;
        public Fault Failure;
        public TaskCompletionSource? ReadGate, SubmitGate, CheckGate;
        public readonly TaskCompletionSource Submitted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool IgnoresCancellation, Nonsense;
        public int Opens, Open, Reads, Checks;
        public readonly List<Change> Changes = [];
    }

    private static readonly Curve Flat = new([.. Enumerable.Range(1, 10).Select(i => new Filter(Shape.Peak, i * 1000, 1, 0))], 0);

    private sealed class Hub(params Unit[] units) : ISoundBackend
    {
        public readonly List<Unit> Units = [.. units];
        public Exception? Failure;
        public TaskCompletionSource? ScanGate;
        public int Scans;

        public async Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token)
        {
            Interlocked.Increment(ref Scans);
            if (ScanGate != null) await ScanGate.Task.WaitAsync(token);
            return Failure != null ? throw Failure : [.. Units.Where(u => u.Attached).Select(u => u.Identity)];
        }

        public Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token)
        {
            var unit = Units.Single(u => u.Identity.InstanceId == device.InstanceId);
            Interlocked.Increment(ref unit.Opens);
            Interlocked.Increment(ref unit.Open);
            return Task.FromResult<IDeviceSession>(new Session(unit, device));
        }
    }

    private sealed class Session(Unit unit, DeviceIdentity identity) : ISoundSession
    {
        private bool closed;
        private Reading Now() => closed ? throw new InvalidOperationException("closed session used")
            : !unit.Attached || unit.Identity != identity ? throw new DeviceException(Fault.Removed) : unit.Failure != Fault.None ? throw new DeviceException(unit.Failure)
            : new(true, DeviceCapabilities.Of(unit.Sound, unit.Sound.Firmware == "1.5.3"), 50, Sound: unit.Sound);

        public async Task<Reading> ReadAsync(CancellationToken token)
        {
            Interlocked.Increment(ref unit.Reads);
            if (unit.ReadGate != null) await unit.ReadGate.Task.WaitAsync(token);
            return Now();
        }
        // Like a system call that cannot be interrupted.
        public async Task<Reading> CheckLinkAsync(CancellationToken token)
        {
            Interlocked.Increment(ref unit.Checks);
            if (unit.CheckGate != null) await unit.CheckGate.Task;
            return Now();
        }
        public Task<Reading> ReadCurveAsync(CancellationToken token) => Task.FromResult(Now());
        public async Task<Reading> SubmitAsync(Change change, CancellationToken token)
        {
            lock (unit.Changes) unit.Changes.Add(change);
            unit.Submitted.TrySetResult();
            if (unit.SubmitGate != null) await unit.SubmitGate.Task.WaitAsync(unit.IgnoresCancellation ? default : token);
            if (unit.Nonsense) return Now() with { BatteryPercent = 120 };
            if (change is SetEnc enc) unit.Sound = unit.Sound with { Enc = enc.Value };
            return Now();
        }
        public Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token) => throw new InvalidOperationException();
        public ValueTask DisposeAsync()
        {
            if (!closed) Interlocked.Decrement(ref unit.Open);
            closed = true;
            return ValueTask.CompletedTask;
        }
    }

    private static DeviceModel Model(string id) => new(id, "test", id, DeviceKind.Headset);
    private static DeviceRegistry Registry(params (string Model, IDeviceBackend Backend)[] all) =>
        new(all.Select(a => new DeviceAdapter(Model(a.Model), a.Backend)));

    private static async Task Until(Func<bool> condition, string what)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            Require(clock.Elapsed < Limit, "never happened: " + what);
            await Task.Delay(5);
        }
    }

    private static ManagedDevice Of(DeviceManager manager, string id) => manager.Devices.Single(d => d.InstanceId == id);
    private static bool Connected(ManagedDevice device) => device.State is { Status: Connection.Connected, Stale: false };
    private static SetEnc Enc(ManagedDevice device, bool value = true) => new(device.State.Confirmed!.Sound!, value) { Target = device.State.Target };

    private static async Task Refused(Task task, Fault expected, string what)
    {
        try { await task; }
        catch (DeviceException e) when (e.Fault == expected) { return; }
        throw new InvalidOperationException(what + " was not refused with " + expected);
    }

    private static async Task<DeviceManager> StartAsync(Hub hub, string? preferred = null)
    {
        var manager = new DeviceManager(Registry(("model", hub))) { Preferred = preferred };
        await manager.RefreshAsync();
        await Until(() => manager.Devices.Length == hub.Units.Count(u => u.Attached) && manager.Devices.All(Connected), "all connected");
        return manager;
    }

    internal static async Task RunAsync(Action<bool, string> check)
    {
        Task Case(string name, Func<Task> body) => Cases.RunAsync(check, "devices: " + name, body);

        await Case("no device gives an empty list", async () =>
        {
            await using var manager = new DeviceManager(Registry(("model", new Hub())));
            await manager.RefreshAsync();
            Require(manager is { Active: null, Devices.Length: 0, State: { Status: Connection.Disconnected, Error: Fault.None } }, manager.State.ToString());
        });
        await Case("one device connects with a single search", async () =>
        {
            var hub = new Hub(new Unit("a"));
            await using var manager = await StartAsync(hub);
            Require(manager.Active?.InstanceId == "a" && hub.Scans == 1 && hub.Units[0].Opens == 1, $"{hub.Scans} searches");
        });
        await Case("two units of one model and one of another get their own sessions", async () =>
        {
            Unit a = new("a"), b = new("b"), c = new("c", "other");
            await using var manager = new DeviceManager(Registry(("model", new Hub(a, b)), ("other", new Hub(c))));
            await manager.RefreshAsync();
            await Until(() => manager.Devices.Length == 3 && manager.Devices.All(Connected), "three connected");
            Require(manager.Devices.Select(d => d.State.Session).Distinct().Count() == 3 && a.Opens == 1 && b.Opens == 1 && c.Opens == 1, "sessions");
            Require(Of(manager, "c").Model.Id == "other", "model");
        });

        await Case("a change reaches only its own device, whatever is active", async () =>
        {
            Unit a = new("a") { SubmitGate = new(TaskCreationOptions.RunContinuationsAsynchronously) }, b = new("b");
            await using var manager = await StartAsync(new(a, b));
            var first = Of(manager, "a");
            var write = first.SubmitAsync(Enc(first));
            await a.Submitted.Task.WaitAsync(Limit);
            Require(manager.Select("b") && manager.Active!.InstanceId == "b", "select");
            var before = manager.State;
            a.SubmitGate.SetResult();
            await write;
            Require(a.Changes.Count == 1 && b.Changes.Count == 0, "redirected");
            Require(first.State.Confirmed!.Sound!.Enc == true && ReferenceEquals(manager.State, before), "the other device changed");
        });
        await Case("a change for A is refused by B although both hold equal settings", async () =>
        {
            Unit a = new("a"), b = new("b");
            b.Sound = a.Sound; // Even the same instance does not help.
            await using var manager = await StartAsync(new(a, b));
            await Refused(Of(manager, "b").SubmitAsync(Enc(Of(manager, "a"))), Fault.Invalid, "foreign instance");
            var device = Of(manager, "b");
            await Refused(device.SubmitAsync(Enc(device) with { Target = new("b", Of(manager, "a").State.Session) }), Fault.Invalid, "foreign session");
            await Refused(device.SubmitAsync(Enc(device) with { Target = null }), Fault.Invalid, "missing target");
            Require(a.Changes.Count == 0 && b.Changes.Count == 0, "something was sent");
        });
        await Case("a change from before a reconnect is refused", async () =>
        {
            var a = new Unit("a");
            await using var manager = await StartAsync(new(a));
            var old = Enc(manager.Active!);
            await manager.RefreshAsync();
            Require(a.Opens == 2 && ReferenceEquals(manager.State.Confirmed!.Sound, old.Expected), "the settings object has to be the same one");
            await Refused(manager.Active!.SubmitAsync(old), Fault.Invalid, "old session");
            Require(a.Changes.Count == 0, "sent");
        });
        await Case("A is removed during its write: B keeps its state and the late reply is dropped", async () =>
        {
            Unit a = new("a") { SubmitGate = new(TaskCreationOptions.RunContinuationsAsynchronously), IgnoresCancellation = true }, b = new("b");
            await using var manager = await StartAsync(new(a, b));
            var first = Of(manager, "a");
            var write = first.SubmitAsync(Enc(first));
            await a.Submitted.Task.WaitAsync(Limit);
            manager.Select("b");
            var before = manager.State;
            a.Attached = false;
            await manager.RefreshAsync(false);
            Require(manager.Devices.Length == 2, "a device was dropped during its write");
            a.SubmitGate.SetResult();
            await write;
            Require(first.State.Error == Fault.Removed && ReferenceEquals(manager.State, before) && b.Changes.Count == 0, first.State.ToString());
            await manager.RefreshAsync(false);
            Require(manager.Devices.Single().InstanceId == "b", "still listed");
            await Until(() => a.Open == 0, "released");
            await Refused(first.SubmitAsync(new SetEnc(a.Sound, false) { Target = new("a", new(1)) }), Fault.Removed, "write after removal");
            await first.CheckAsync();
        });
        await Case("a change that the firmware does not allow is never sent", async () =>
        {
            var a = new Unit("a") { Sound = NewSound("1.6.0") };
            await using var manager = await StartAsync(new(a));
            Require(manager.State.Confirmed!.Capabilities.NoiseReduction == Support.Restricted, "capability");
            await Refused(manager.Active!.SubmitAsync(Enc(manager.Active)), Fault.Invalid, "restricted");
            a.Sound = NewSound() with { Enc = null };
            await manager.RefreshAsync();
            await Refused(manager.Active!.SubmitAsync(Enc(manager.Active)), Fault.Invalid, "unavailable");
            Require(a.Changes.Count == 0, "sent");
        });

        await Case("a curve outside the limits of the model is never sent", async () =>
        {
            var a = new Unit("a") { Sound = NewSound() with { Eq = Flat } };
            var limits = EqualizerLimits.TenBand with { MaxGain = 6 };
            await using var manager = new DeviceManager(new([new(Model("model") with { Equalizer = limits }, new Hub(a))]));
            await manager.RefreshAsync();
            SetCurve Curve(Curve value) => new(manager.State.Confirmed!.Sound!, value) { Target = manager.State.Target };
            Curve Gain(double gain) => Flat with { Bands = Flat.Bands.SetItem(3, Flat.Bands[3] with { Gain = gain }) };
            foreach (var bad in new[] { Gain(6.5), Gain(double.NaN), Flat with { Preamp = 1 }, Flat with { Bands = Flat.Bands.RemoveAt(0) }, Flat with { Bands = default } })
                await Refused(manager.Active!.SubmitAsync(Curve(bad)), Fault.Invalid, "curve");
            Require(a.Changes.Count == 0, "sent");
            await manager.Active!.SubmitAsync(Curve(Gain(6)));
            Require(a.Changes.Count == 1, "a fitting curve was refused");
        });
        await Case("a model without an equalizer accepts no curve", async () =>
        {
            var a = new Unit("a");
            await using var manager = await StartAsync(new(a));
            await Refused(manager.Active!.SubmitAsync(new SetCurve(a.Sound, Flat) { Target = manager.State.Target }), Fault.Invalid, "curve");
            Require(a.Changes.Count == 0, "sent");
        });
        await Case("a malformed answer after a write is an unknown outcome", async () =>
        {
            var a = new Unit("a") { Nonsense = true };
            await using var manager = await StartAsync(new(a));
            await manager.Active!.SubmitAsync(Enc(manager.Active));
            Require(manager.State.Error == Fault.Uncertain, "shown as " + manager.State.Error);
        });
        await Case("a slow device does not hold up the others", async () =>
        {
            Unit a = new("a"), b = new("b") { ReadGate = new() };
            await using var manager = new DeviceManager(Registry(("model", new Hub(a, b))));
            await manager.RefreshAsync().WaitAsync(Limit);
            Require(Connected(Of(manager, "a")) && Of(manager, "b").State.Status != Connection.Connected, "blocked");
            await manager.RefreshAsync(false);
            Require(b.Opens == 1, "a second search restarted the slow connection");
            b.ReadGate.SetResult();
            await Until(() => Connected(Of(manager, "b")), "slow one connects");
        });
        await Case("both write at the same time", async () =>
        {
            Unit a = new("a") { SubmitGate = new() }, b = new("b") { SubmitGate = new() };
            await using var manager = await StartAsync(new(a, b));
            var writes = manager.Devices.Select(d => d.SubmitAsync(Enc(d))).ToArray();
            await Task.WhenAll(a.Submitted.Task, b.Submitted.Task).WaitAsync(Limit);
            a.SubmitGate.SetResult();
            b.SubmitGate.SetResult();
            await Task.WhenAll(writes);
            Require(a.Changes.Count == 1 && b.Changes.Count == 1, "one waited for the other");
        });
        await Case("a search leaves a working device and its session alone", async () =>
        {
            Unit a = new("a"), b = new("b") { Attached = false };
            var hub = new Hub(a, b);
            await using var manager = await StartAsync(hub);
            var before = manager.State;
            b.Attached = true;
            await manager.RefreshAsync(false);
            await Until(() => manager.Devices.Length == 2 && manager.Devices.All(Connected), "B joins");
            Require(ReferenceEquals(before, manager.State) && a.Opens == 1 && manager.Active!.InstanceId == "a", "A was disturbed");
        });
        await Case("an unknown outcome on a device in the background survives a search", async () =>
        {
            Unit a = new("a"), b = new("b");
            await using var manager = await StartAsync(new(a, b));
            b.Failure = Fault.Timeout;
            await Of(manager, "b").SubmitAsync(Enc(Of(manager, "b")));
            await manager.RefreshAsync();
            Require(Of(manager, "b").State.Error == Fault.Uncertain && b.Opens == 1 && b.Changes.Count == 1, "cleared or repeated");
        });
        foreach (bool attached in new[] { true, false })
            await Case($"a refresh does not clear a failure that is newer than itself, attached {attached}", async () =>
            {
                var a = new Unit("a");
                var hub = new Hub(a);
                await using var manager = await StartAsync(hub);
                hub.ScanGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var search = manager.RefreshAsync();
                await Until(() => hub.Scans == 2, "searching");
                a.Failure = Fault.Timeout;
                await manager.Active!.SubmitAsync(Enc(manager.Active));
                (a.Failure, a.Attached) = (Fault.None, attached);
                hub.ScanGate.SetResult();
                await search;
                Require(manager.State.Error == Fault.Uncertain && a.Opens == 1, "cleared: " + manager.State);
                await manager.RefreshAsync();
                Require(attached ? Connected(manager.Active!) : manager.Devices.Length == 0, "the next refresh has to clear it");
            });
        await Case("the failure of a device that becomes active because the other one is gone stays visible", async () =>
        {
            Unit a = new("a"), b = new("b");
            await using var manager = await StartAsync(new(a, b));
            b.Failure = Fault.Timeout;
            await Of(manager, "b").SubmitAsync(Enc(Of(manager, "b")));
            a.Attached = false;
            await manager.RefreshAsync();
            Require(manager.Active?.InstanceId == "b" && manager.State.Error == Fault.Uncertain && b.Opens == 1, manager.State.ToString());
        });
        await Case("one failing device leaves the other usable", async () =>
        {
            Unit a = new("a") { Failure = Fault.Read }, b = new("b");
            await using var manager = new DeviceManager(Registry(("model", new Hub(a, b))));
            await manager.RefreshAsync();
            await Until(() => Connected(Of(manager, "b")), "B connects");
            Require(Of(manager, "a").State is { Status: Connection.Faulted, Error: Fault.Read }, "A");
        });
        await Case("a failing adapter neither hides nor drops devices", async () =>
        {
            Hub one = new(new Unit("a")), two = new(new Unit("b", "other"));
            await using var manager = new DeviceManager(Registry(("model", one), ("other", two)));
            string? type = null;
            manager.Unexpected += t => type = t;
            await manager.RefreshAsync();
            await Until(() => manager.Devices.Length == 2 && manager.Devices.All(Connected), "both");
            two.Failure = new InvalidOperationException();
            await manager.RefreshAsync(false);
            Require(manager.Devices.Length == 2 && Connected(Of(manager, "b")) && type == nameof(InvalidOperationException), $"dropped, {type}");
        });
        await Case("a failed search without devices is reported", async () =>
        {
            await using var manager = new DeviceManager(Registry(("model", new Hub { Failure = new DeviceException(Fault.Denied) })));
            await manager.RefreshAsync();
            Require(manager.State is { Status: Connection.Faulted, Error: Fault.Denied }, manager.State.ToString());
        });

        await Case("a receiver in another port becomes the active device", async () =>
        {
            Unit a = new("a"), moved = new("z") { Attached = false };
            await using var manager = await StartAsync(new(a, moved));
            (a.Attached, moved.Attached) = (false, true);
            await manager.RefreshAsync();
            Require(manager.Active?.InstanceId == "z" && Connected(manager.Active), "not followed");
            await Until(() => a.Open == 0, "the old session is released");
        });
        foreach (int times in new[] { 1, 2 })
            await Case($"a device that returns {times} times waits until its first session is closed", async () =>
            {
                Unit a = new("a") { CheckGate = new(TaskCreationOptions.RunContinuationsAsynchronously) }, b = new("b");
                await using var manager = await StartAsync(new(a, b));
                var check = Of(manager, "a").CheckAsync();
                // Removed any earlier, the check is cancelled before it uses the session.
                await Until(() => a.Checks == 1, "checking");
                for (int i = 0; i < times; i++)
                {
                    a.Attached = false;
                    await manager.RefreshAsync(false);
                    a.Attached = true;
                    _ = manager.RefreshAsync(false);
                    await Until(() => manager.Devices.Any(d => d.InstanceId == "a"), "listed again");
                }
                await Task.Delay(50);
                var (opens, open) = (a.Opens, a.Open);
                a.CheckGate.SetResult();
                await check;
                Require(opens == 1 && open == 1 && Connected(Of(manager, "b")), $"{opens} opened, {open} open at once");
                await Until(() => Connected(Of(manager, "a")), "connected again");
                Require(a is { Opens: 2, Open: 1 }, $"{a.Opens} opened, {a.Open} open");
            });
        await Case("all devices removed", async () =>
        {
            Unit a = new("a"), b = new("b");
            await using var manager = await StartAsync(new(a, b));
            a.Attached = b.Attached = false;
            await manager.RefreshAsync();
            Require(manager is { Active: null, Devices.Length: 0, State.Status: Connection.Disconnected }, "left over");
            await Until(() => a.Open == 0 && b.Open == 0, "sessions are released");
        });
        await Case("the chosen unit is found again by its key, an unknown key changes nothing", async () =>
        {
            await using (var manager = await StartAsync(new(new Unit("a", key: "A"), new Unit("b", key: "B")), "B"))
                Require(manager.Active!.InstanceId == "b", "key ignored");
            await using var other = await StartAsync(new(new Unit("a", key: "A"), new Unit("b", key: "B")), "C");
            Require(other.Active!.InstanceId == "a" && !other.Select("nothing") && other.Active.InstanceId == "a", "unknown key");
        });
        await Case("a key shared by two units identifies neither", async () =>
        {
            await using var manager = await StartAsync(new(new Unit("a", key: "K"), new Unit("b", key: "K")));
            Require(manager.Devices.All(d => d.StableKey == null), "ambiguous key kept");
        });
        await Case("a key becomes ambiguous when its double arrives and returns when it leaves", async () =>
        {
            Unit a = new("a", key: "K"), b = new("b", key: "K") { Attached = false };
            await using var manager = await StartAsync(new(a, b));
            Require(manager.Active!.StableKey == "K", "alone");
            b.Attached = true;
            await manager.RefreshAsync(false);
            await Until(() => manager.Devices.Length == 2 && manager.Devices.All(Connected), "both connect");
            Require(manager.Devices.All(d => d.StableKey == null) && a.Opens == 1, "together");
            b.Attached = false;
            await manager.RefreshAsync(false);
            Require(manager.Active!.StableKey == "K" && a.Opens == 1, "alone again");
        });
        await Case("a device claimed by two models is opened by neither", async () =>
        {
            Unit one = new("same"), two = new("same", "other"), fine = new("b");
            await using var manager = new DeviceManager(Registry(("model", new Hub(one, fine)), ("other", new Hub(two))));
            await manager.RefreshAsync();
            Require(manager.Devices.Single().InstanceId == "b" && one.Opens == 0 && two.Opens == 0, "opened");
        });
        await Case("a backend cannot report a model it is not registered for", async () =>
        {
            var wrong = new Unit("a", "other");
            await using var manager = new DeviceManager(Registry(("model", new Hub(wrong))));
            await manager.RefreshAsync();
            Require(manager.Devices.Length == 0 && wrong.Opens == 0 && manager.State.Error == Fault.Invalid, "accepted");
        });
        await Cases.Run(check, "devices: a model cannot be registered twice", () =>
        {
            try { Registry(("model", new Hub()), ("model", new Hub())); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("accepted");
        });

        await Case("sleep closes every session and resume opens new ones", async () =>
        {
            Unit a = new("a"), b = new("b");
            await using var manager = await StartAsync(new(a, b));
            var old = manager.Devices.Select(d => d.State.Session).ToArray();
            await manager.SuspendAsync();
            Require(manager.Devices.All(d => d.State.Status == Connection.Suspended) && a.Open == 0 && b.Open == 0, "still open");
            await manager.RefreshAsync();
            await Until(() => manager.Devices.All(Connected), "both resume");
            Require(!manager.Devices.Select(d => d.State.Session).Intersect(old).Any() && a.Changes.Count + b.Changes.Count == 0, "session reused or replayed");
        });
        await Case("sleep during a search wins", async () =>
        {
            var a = new Unit("a") { ReadGate = new() };
            await using var manager = new DeviceManager(Registry(("model", new Hub(a))));
            var search = manager.RefreshAsync();
            await Until(() => a.Reads == 1, "reading");
            await manager.SuspendAsync();
            await search;
            Require(manager.State.Status == Connection.Suspended && a.Open == 0, manager.State.ToString());
        });
        await Case("many searches at once end with one open session per device", async () =>
        {
            Unit a = new("a"), b = new("b");
            await using var manager = new DeviceManager(Registry(("model", new Hub(a, b))));
            await Task.WhenAll(Enumerable.Range(0, 100).Select(i => manager.RefreshAsync(i % 2 == 0)));
            await Until(() => manager.Devices.Length == 2 && manager.Devices.All(Connected), "settled");
            Require(a.Open == 1 && b.Open == 1, $"{a.Open} and {b.Open} open");
        });
        await Case("stopping waits for a write and releases everything", async () =>
        {
            Unit a = new("a") { SubmitGate = new(TaskCreationOptions.RunContinuationsAsynchronously), IgnoresCancellation = true }, b = new("b");
            var manager = await StartAsync(new(a, b));
            var write = Of(manager, "a").SubmitAsync(Enc(Of(manager, "a")));
            await a.Submitted.Task.WaitAsync(Limit);
            var stop = manager.DisposeAsync().AsTask();
            await Task.Delay(30);
            Require(!stop.IsCompleted, "did not wait");
            a.SubmitGate.SetResult();
            await stop.WaitAsync(Limit);
            await write;
            Require(a.Open == 0 && b.Open == 0 && !manager.Select("b"), "left open");
            try { await manager.RefreshAsync(); }
            catch (ObjectDisposedException) { return; }
            throw new InvalidOperationException("usable after disposal");
        });
    }
}
