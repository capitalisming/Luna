using System.Collections.Concurrent;
using System.Diagnostics;
using Luna.Core;

// --seed N repeats one random run. Without arguments everything runs.
int? only = args is ["--seed", var number] ? int.Parse(number) : null;
var failed = new List<string>();
var limit = TimeSpan.FromSeconds(10);

static void Require(bool condition, string what)
{
    if (!condition) throw new InvalidOperationException(what);
}
static void Clean(VirtualBus bus) => Require(bus.Broken.Length == 0, string.Join("; ", bus.Broken.Take(3)));
static bool Connected(ManagedDevice device) => device.State is { Status: Connection.Connected, Stale: false };
static async Task Until(Func<bool> condition, string what)
{
    var clock = Stopwatch.StartNew();
    while (!condition())
    {
        Require(clock.Elapsed.TotalSeconds < 8, "never happened: " + what);
        await Task.Delay(2);
    }
}
static async Task<Fault> Outcome(Task task)
{
    try { await task; return Fault.None; }
    catch (DeviceException e) { return e.Fault; }
}
static ManagedDevice Of(DeviceManager manager, VirtualDevice device) => manager.Devices.Single(d => d.InstanceId == device.Identity.InstanceId);
static SetCurve Curve(ManagedDevice device, double preamp)
{
    var sound = device.State.Confirmed!.Sound!;
    var bands = sound.Eq!.Bands;
    return new(sound, new(bands.SetItem(0, bands[0] with { Gain = preamp / 2 }), preamp)) { Target = device.State.Target };
}
static async Task<DeviceManager> StartAsync(VirtualBus bus)
{
    var manager = new DeviceManager(bus.Registry());
    await manager.RefreshAsync();
    await Until(() => manager.Devices.Length == bus.Devices.Count(d => d.Attached) && manager.Devices.All(Connected), "all connected");
    return manager;
}
async Task Case(string name, Func<Task> body)
{
    var clock = Stopwatch.StartNew();
    try { await body().WaitAsync(TimeSpan.FromSeconds(40)); Console.WriteLine($"PASS {name} [{clock.ElapsedMilliseconds} ms]"); }
    catch (Exception e) when (e is not OutOfMemoryException)
    {
        lock (failed) failed.Add(name);
        Console.WriteLine($"FAIL {name}: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
    }
}

if (only is { } one) await Case($"random run, seed {one}", () => RandomAsync(one));
else
{
    await Case("the kit cannot reach equipment", () =>
    {
        var names = typeof(VirtualBus).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();
        Require(names.Where(n => n.StartsWith("Luna")).SequenceEqual(["Luna.Core"]), string.Join(", ", names));
        var native = typeof(VirtualBus).Assembly.GetTypes().Concat(typeof(DeviceManager).Assembly.GetTypes())
            .SelectMany(t => t.GetMethods((System.Reflection.BindingFlags)0x3E)).Where(m => m.Attributes.HasFlag(System.Reflection.MethodAttributes.PinvokeImpl));
        Require(!native.Any(), "native call: " + native.FirstOrDefault()?.Name);
        return Task.CompletedTask;
    });
    await Case("every class of device reports only what it has", async () =>
    {
        var bus = new VirtualBus { Unknown = [new("?", null, 0x1234, 1, Transport.UsbHid, [])] };
        var all = new[] { bus.AddGm01("gm"), bus.AddDac("dac"), bus.AddIem("iem"), bus.AddTws("tws"), bus.AddAnc("anc") };
        await using var manager = await StartAsync(bus);
        foreach (var device in all)
        {
            var managed = Of(manager, device);
            var sound = managed.State.Confirmed!.Sound!;
            Change[] changes = [new SetCurve(sound, VirtualBus.Flat(device.Model.Equalizer?.Bands ?? 10, -1)), new SetEnc(sound, true),
                new SetLed(sound, false), new SetVoice(sound, false), new SetGain(sound, OutputGain.High)];
            foreach (var kind in changes)
            {
                // A new reading after each change, so build it again on the current one.
                var now = managed.State.Confirmed!.Sound!;
                var change = kind with { Expected = now, Target = managed.State.Target };
                int before = bus.Log.Count(e => e.Call == Call.Submit);
                bool allowed = change.In(device.Features) == Support.Supported;
                var fault = await Outcome(managed.SubmitAsync(change));
                Require((fault == Fault.None) == allowed, $"{device.Model.Name} {kind.GetType().Name}: {fault}");
                Require(bus.Log.Count(e => e.Call == Call.Submit) == before + (allowed ? 1 : 0), $"{device.Model.Name} {kind.GetType().Name} reached the device");
            }
        }
        Require(manager.Devices.Length == 5 && (await bus.Registry().Inspector!.InspectAsync(default)).Count == 1, "unknown device was opened");
        Clean(bus);
    });
    await Case("a curve outside the limits of the model never reaches it", async () =>
    {
        var bus = new VirtualBus();
        var iem = bus.AddIem("iem");
        await using var manager = await StartAsync(bus);
        var managed = Of(manager, iem);
        var change = Curve(managed, -1);
        foreach (var bad in new[] { VirtualBus.Flat(10, -1), change.Value with { Preamp = -40 }, change.Value with { Bands = change.Value.Bands.SetItem(0, new(Shape.Peak, 40, 1, 12)) } })
            await Outcome(managed.SubmitAsync(change with { Value = bad }));
        Clean(bus);
    });
    foreach (var (glitch, expected, changed) in new (Glitch, Fault, bool)[]
    {
        (Glitch.Gone, Fault.Removed, false), (Glitch.GoneAfterWrite, Fault.Uncertain, true), (Glitch.Timeout, Fault.Uncertain, false),
        (Glitch.Busy, Fault.Busy, false), (Glitch.Denied, Fault.Denied, false), (Glitch.WriteError, Fault.Uncertain, false),
        (Glitch.ReadError, Fault.Uncertain, false), (Glitch.Corrupt, Fault.Uncertain, true), (Glitch.HalfRestored, Fault.Restored, false), (Glitch.HalfStuck, Fault.Uncertain, true)
    })
        await Case($"write with {glitch} ends as {expected} and is never repeated", async () =>
        {
            var bus = new VirtualBus();
            VirtualDevice a = bus.AddGm01("a"), b = bus.AddGm01("b");
            await using var manager = await StartAsync(bus);
            var (first, other, before) = (Of(manager, a), Of(manager, b).State, a.Sound);
            a.Next(Call.Submit, glitch);
            var thrown = await Outcome(first.SubmitAsync(Curve(first, -5)));
            Require(first.State.Error == expected && first.State.Stale, $"{first.State.Error}, thrown {thrown}");
            Require((a.Sound != before) == changed, "device state");
            Require(ReferenceEquals(Of(manager, b).State, other), "the other device changed");
            a.Heal();
            await manager.RefreshAsync();
            if (expected != Fault.Removed) await manager.RefreshAsync();
            await Until(() => manager.Devices.Length == 2 && manager.Devices.All(Connected), "reconnect");
            Require(Of(manager, a).State.Confirmed!.Sound == a.Sound, "shows something the device does not hold");
            Require(bus.Log.Count(e => e.Call == Call.Submit) == 1 && a.OpenSessions == 1, "repeated, or a session leaked");
            Clean(bus);
        });
    foreach (var (glitch, expected) in new[] { (Glitch.Gone, Fault.Removed), (Glitch.Timeout, Fault.Timeout), (Glitch.Busy, Fault.Busy),
        (Glitch.Denied, Fault.Denied), (Glitch.ReadError, Fault.Read), (Glitch.Corrupt, Fault.Invalid), (Glitch.LinkLost, Fault.LinkLost) })
        await Case($"first reading with {glitch} shows {expected} and no values", async () =>
        {
            var bus = new VirtualBus();
            var a = bus.AddGm01("a");
            a.Next(Call.Read, glitch);
            await using var manager = new DeviceManager(bus.Registry());
            await manager.RefreshAsync();
            Require(manager.State.Error == expected && manager.State.Confirmed == null && a.OpenSessions == 0, manager.State.ToString());
            a.Heal();
            await manager.RefreshAsync();
            await Until(() => manager.Active is { } d && Connected(d), "recovers");
            Clean(bus);
        });
    await Case("a late answer of the previous session changes nothing", async () =>
    {
        var bus = new VirtualBus();
        var a = bus.AddGm01("a");
        await using var manager = await StartAsync(bus);
        var managed = Of(manager, a);
        while (a.Reached.Wait(0)) { }
        a.Next(Call.Check, Glitch.Stuck);
        var check = managed.CheckAsync();
        Require(await a.Reached.WaitAsync(limit), "check started");
        var sleep = manager.SuspendAsync();
        a.Sound = a.Sound with { Eq = VirtualBus.Flat(10, -9) };
        Require(managed.State.Status == Connection.Suspended, "suspended at once");
        var seen = new System.Collections.Concurrent.ConcurrentQueue<Connection>();
        manager.Changed += () => seen.Enqueue(managed.State.Status);
        // The session may only be closed after the driver has returned.
        await Task.Delay(50);
        Require(a.OpenSessions == 1, "closed under a running call");
        a.Release();
        await Task.WhenAll(check, sleep);
        Require(seen.All(s => s == Connection.Suspended), "published by the replaced call: " + string.Join(", ", seen));
        Require(managed.State.Status == Connection.Suspended && managed.State.Confirmed == null && a.OpenSessions == 0, "late answer shown");
        await manager.RefreshAsync();
        Require(manager.State.Confirmed!.Sound!.Eq!.Preamp == -9, "fresh values");
        Clean(bus);
    });
    await Case("a replaced call publishes nothing while its successor is still working", async () =>
    {
        var bus = new VirtualBus();
        var a = bus.AddGm01("a");
        await using var manager = await StartAsync(bus);
        var managed = Of(manager, a);
        while (a.Reached.Wait(0)) { }
        a.Next(Call.Check, Glitch.Stuck);
        a.Next(Call.Read, Glitch.Stuck);
        var check = managed.CheckAsync();
        Require(await a.Reached.WaitAsync(limit), "check started");
        var refresh = manager.RefreshAsync();
        await Until(() => managed.State.Status == Connection.Reconnecting, "refresh replaces the check");
        a.Release();
        await check;
        // Open and the held read of the successor.
        Require(await a.Reached.WaitAsync(limit) && await a.Reached.WaitAsync(limit), "successor started");
        var shown = managed.State;
        a.Release();
        await refresh;
        Require(shown.Status == Connection.Connecting && Connected(managed), $"{shown.Status} {shown.Error}, then {managed.State.Status}");
        Clean(bus);
    });
    await Case("the same id on a new connection is not the old target", async () =>
    {
        var bus = new VirtualBus();
        var a = bus.AddGm01("a");
        await using var manager = await StartAsync(bus);
        var old = Curve(Of(manager, a), -3);
        a.Attached = false;
        await manager.RefreshAsync();
        a.Attached = true;
        await manager.RefreshAsync();
        await Until(() => manager.Active is { } d && Connected(d), "back");
        Require(await Outcome(Of(manager, a).SubmitAsync(old)) == Fault.Invalid && !bus.Log.Any(e => e.Call == Call.Submit), "old change accepted");
        Clean(bus);
    });
    foreach (var (glitch, shown) in new[] { (Glitch.HalfStuck, Fault.Uncertain), (Glitch.HalfRestored, Fault.Restored) })
    {
        await Case($"{shown} stays visible while devices come, go and change places", async () =>
        {
            var bus = new VirtualBus();
            VirtualDevice a = bus.AddGm01("a"), b = bus.AddGm01("b"), c = bus.AddDac("c");
            c.Attached = false;
            await using var manager = await StartAsync(bus);
            var device = Of(manager, a);
            a.Next(Call.Submit, glitch);
            await Outcome(device.SubmitAsync(Curve(device, -5)));
            var failure = device.State;
            void Kept(string when) => Require(ReferenceEquals(Of(manager, a), device) && ReferenceEquals(device.State, failure) && failure.Error == shown,
                $"{when}: {manager.Devices.FirstOrDefault(d => d.InstanceId == "a")?.State.Error.ToString() ?? "device gone"}");
            await manager.RefreshAsync(false); Kept("search");
            a.Attached = false;
            await manager.RefreshAsync(false); Kept("unplugged");
            c.Attached = true;
            await manager.RefreshAsync(false); Kept("another device came");
            Require(manager.Select("b"), "select");
            await manager.RefreshAsync(); Kept("another device refreshed by the user");
            Require(await Outcome(Of(manager, b).SubmitAsync(Curve(Of(manager, b), -2))) == Fault.None, "the other device is blocked");
            a.Attached = true;
            await manager.RefreshAsync(false); Kept("plugged in again");
            await device.CheckAsync(true); Kept("timer");
            Require(await Outcome(device.SubmitAsync(new SetEnc(a.Sound, true) { Target = new("a", new(1)) })) != Fault.None, "accepted a change"); Kept("refused change");
            Require(bus.Log.Count(e => e.Device == "a" && e.Call == Call.Open) == 1, "reopened");
            Require(manager.Select("a"), "select back"); Kept("selected again");
            await manager.RefreshAsync();
            Require(Connected(device) && device.State.Confirmed!.Sound == a.Sound, "an explicit refresh has to read the device");
            Clean(bus);
        });
        await Case($"{shown} on an unplugged device goes only with an explicit refresh", async () =>
        {
            var bus = new VirtualBus();
            var a = bus.AddGm01("a");
            await using var manager = await StartAsync(bus);
            a.Next(Call.Submit, glitch);
            await Outcome(manager.Active!.SubmitAsync(Curve(manager.Active, -5)));
            a.Attached = false;
            await manager.RefreshAsync(false);
            Require(manager.State.Error == shown, "hidden: " + manager.State);
            await manager.RefreshAsync();
            Require(manager.Devices.Length == 0 && a.OpenSessions == 0, "stuck in the list");
        });
        await Case($"{shown} survives a search that began before the write", async () =>
        {
            var bus = new VirtualBus();
            var a = bus.AddGm01("a");
            await using var manager = await StartAsync(bus);
            var device = manager.Active!;
            bus.ScanGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var search = manager.RefreshAsync();
            Require(await bus.Searching.WaitAsync(limit), "search started");
            a.Next(Call.Submit, glitch);
            await Outcome(device.SubmitAsync(Curve(device, -5)));
            Require(device.State.Error == shown, "write: " + device.State.Error);
            bus.ScanGate.SetResult();
            await search;
            Require(device.State.Error == shown, $"cleared, now {device.State.Status}");
        });
    }
    await Case("a device that returns waits for the last call of its old session", async () =>
    {
        var bus = new VirtualBus();
        var a = bus.AddGm01("a");
        await using var manager = await StartAsync(bus);
        while (a.Reached.Wait(0)) { }
        a.Next(Call.Check, Glitch.Stuck);
        var check = manager.Active!.CheckAsync();
        Require(await a.Reached.WaitAsync(limit), "check started");
        a.Attached = false;
        await manager.RefreshAsync(false);
        a.Attached = true;
        var back = manager.RefreshAsync(false);
        await Task.Delay(100);
        int open = a.OpenSessions;
        a.Release();
        await Task.WhenAll(check, back);
        await Until(() => manager.Active is { } d && Connected(d) && a.OpenSessions == 1, $"one session, now {a.OpenSessions}");
        Require(open == 1, $"{open} sessions open at once");
        Clean(bus);
    });
    // An old session that hangs, and the device that came back meanwhile.
    async Task Returned(string name, TimeSpan? timeout, Func<DeviceManager, VirtualDevice, Task, Task> body) => await Case(name, async () =>
    {
        var bus = new VirtualBus();
        var a = bus.AddGm01("a");
        await using var manager = new DeviceManager(bus.Registry(), timeout);
        await manager.RefreshAsync();
        Require(manager.Active is { } first && Connected(first), "connected");
        while (a.Reached.Wait(0)) { }
        a.Next(Call.Check, Glitch.Stuck);
        var check = manager.Active!.CheckAsync();
        Require(await a.Reached.WaitAsync(limit), "check started");
        try
        {
            a.Attached = false;
            await manager.RefreshAsync(false);
            a.Attached = true;
            var back = manager.RefreshAsync(false);
            await Until(() => manager.Active is { State.Status: Connection.Connecting }, "the returned device waits");
            await body(manager, a, Task.WhenAll(check, back));
        }
        finally { a.Release(); }
        Require(bus.Log.Where(e => e.Call is Call.Open or Call.Close).Select((e, i) => e.Call == (i % 2 == 0 ? Call.Open : Call.Close)).All(ok => ok),
            "sessions overlap: " + string.Join(", ", bus.Log.Select(e => $"{e.Call} {e.Session}")));
        Clean(bus);
    });
    await Returned("sleep and wake while a returned device waits open no second session", null, async (manager, a, work) =>
    {
        await manager.SuspendAsync().WaitAsync(limit);
        Require(manager.State.Status == Connection.Suspended && a.OpenSessions == 1, "asleep: " + manager.State.Status);
        var wake = manager.RefreshAsync();
        await Until(() => manager.State.Status == Connection.Connecting, "waits again");
        await Task.Delay(50);
        Require(a.OpenSessions == 1, $"{a.OpenSessions} sessions after waking");
        a.Release();
        await Task.WhenAll(work, wake);
        Require(Connected(manager.Active!) && a.OpenSessions == 1, "after waking: " + manager.State);
    });
    await Returned("sleep while a returned device waits is not undone by the old session", null, async (manager, a, work) =>
    {
        await manager.SuspendAsync().WaitAsync(limit);
        a.Release();
        await work;
        await Until(() => a.OpenSessions == 0, "the old session closes");
        await Task.Delay(50);
        Require(manager.State.Status == Connection.Suspended && a.OpenSessions == 0, "woken: " + manager.State.Status);
    });
    await Returned("exit while a returned device waits ends with the old session and opens nothing", null, async (manager, a, work) =>
    {
        var exit = manager.DisposeAsync().AsTask();
        await Task.Delay(50);
        Require(!exit.IsCompleted && a.OpenSessions == 1, "exit did not wait for the old session");
        a.Release();
        await Task.WhenAll(exit, work).WaitAsync(limit);
        Require(a.OpenSessions == 0, $"{a.OpenSessions} sessions after exit");
    });
    await Returned("exit after sleep still waits for the old session", null, async (manager, a, work) =>
    {
        await manager.SuspendAsync().WaitAsync(limit);
        var exit = manager.DisposeAsync().AsTask();
        await Task.Delay(50);
        Require(!exit.IsCompleted, "exit did not wait for the old session");
        a.Release();
        await Task.WhenAll(exit, work).WaitAsync(limit);
        Require(a.OpenSessions == 0, $"{a.OpenSessions} sessions after exit");
    });
    await Returned("a returned device shows a timeout while its old session hangs and recovers after it", TimeSpan.FromMilliseconds(300), async (manager, a, work) =>
    {
        await Until(() => manager.State.Error == Fault.Timeout, "timeout");
        await manager.RefreshAsync(false);
        Require(a.OpenSessions == 1, $"{a.OpenSessions} sessions after the second attempt");
        a.Release();
        await work;
        await Until(() => a.OpenSessions == 0, "the old session closes");
        await manager.RefreshAsync();
        Require(Connected(manager.Active!) && a.OpenSessions == 1, "recovers: " + manager.State);
    });
    await Returned("a device that returns twice still waits for its first session", null, async (manager, a, work) =>
    {
        a.Attached = false;
        await manager.RefreshAsync(false);
        a.Attached = true;
        var back = manager.RefreshAsync(false);
        await Until(() => manager.Active is { State.Status: Connection.Connecting }, "waits again");
        await Task.Delay(50);
        Require(a.OpenSessions == 1, $"{a.OpenSessions} sessions open at once");
        a.Release();
        await Task.WhenAll(work, back);
        await Until(() => manager.Active is { } d && Connected(d) && a.OpenSessions == 1, "connected again");
    });
    await MigrationChecks.RunAsync(Case);
    await Case("1000 switches and 1000 EQ changes stay on their device", () => SwitchAsync(1000));
    await Case("100 reconnects leave one session and no growth", ReconnectAsync);
    await Task.WhenAll(Enumerable.Range(0, 200).Select(i => 20270102 + i).Select(seed => Case($"random run, seed {seed}", () => RandomAsync(seed))));
}
Console.WriteLine(failed.Count == 0 ? "All virtual device checks passed." : $"{failed.Count} failed: {string.Join("; ", failed.Take(5))}");
return failed.Count == 0 ? 0 : 1;

static async Task SwitchAsync(int count)
{
    var bus = new VirtualBus();
    VirtualDevice[] units = [bus.AddGm01("a"), bus.AddGm01("b"), bus.AddIem("c")];
    await using var manager = await StartAsync(bus);
    var wanted = new double[units.Length];
    for (int i = 0; i < count; i++)
    {
        int now = i % units.Length;
        var device = Of(manager, units[now]);
        var change = Curve(device, wanted[now] = -(i % 11) - 1);
        // Another device becomes active between preparing the change and sending it.
        Require(manager.Select(units[(now + 1) % units.Length].Identity.InstanceId), "select");
        Require(await Outcome(device.SubmitAsync(change)) == Fault.None, $"change {i}");
    }
    Require(units.Select((u, i) => u.Sound.Eq!.Preamp == wanted[i]).All(ok => ok), "a device holds the wrong curve");
    Require(bus.Log.Count(e => e.Call == Call.Submit) == count && units.All(u => u.OpenSessions == 1), "count");
    Clean(bus);
}

static async Task ReconnectAsync()
{
    var bus = new VirtualBus();
    VirtualDevice a = bus.AddGm01("a"), b = bus.AddDac("b");
    await using var manager = await StartAsync(bus);
    long Measure() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); return GC.GetTotalMemory(true); }
    long middle = 0;
    for (int i = 0; i < 100; i++)
    {
        a.Attached = false;
        await manager.RefreshAsync(false);
        await Until(() => manager.Devices.Length == 1 && a.OpenSessions == 0, $"removed {i}");
        a.Attached = true;
        await manager.RefreshAsync(false);
        await Until(() => manager.Devices.Length == 2 && manager.Devices.All(Connected), $"returned {i}");
        if (i == 49) middle = Measure();
    }
    Require(a.OpenSessions == 1 && b.OpenSessions == 1, "sessions");
    Require(Measure() - middle < 200_000, $"managed memory grew by {Measure() - middle} bytes in 50 reconnects");
    Clean(bus);
}

// Overlapping user actions, faults, removal and sleep. The seed repeats the plan, the scheduler still interleaves the work.
static async Task RandomAsync(int seed)
{
    var random = new Random(seed);
    var bus = new VirtualBus();
    VirtualDevice[] units = [bus.AddGm01("a"), bus.AddGm01("b"), bus.AddIem("c"), bus.AddAnc("d"), bus.AddTws("e")];
    await using (var manager = await StartAsync(bus))
    {
        var work = new List<Task>();
        var meant = new Dictionary<Curve, string>(ReferenceEqualityComparer.Instance);
        var held = new List<(ManagedDevice Device, SetCurve Change)>();
        // What the callers were told: a change that is done has reached its device, a cancelled one has not.
        var told = new ConcurrentQueue<(Change Change, bool Done)>();
        async Task Send(ManagedDevice device, SetCurve change)
        {
            try { await device.SubmitAsync(change); told.Enqueue((change, true)); }
            catch (DeviceException) { }
            catch (OperationCanceledException) { told.Enqueue((change, false)); }
        }
        var tries = new Dictionary<Change, int>(ReferenceEqualityComparer.Instance);
        void Submit(ManagedDevice device, SetCurve change)
        {
            tries[change] = tries.GetValueOrDefault(change) + 1;
            work.Add(Send(device, change));
        }
        for (int step = 0; step < 60; step++)
        {
            var unit = units[random.Next(units.Length)];
            switch (random.Next(12))
            {
                case 0: manager.Select(unit.Identity.InstanceId); break;
                case 1: unit.Attached = !unit.Attached; break;
                case 2: unit.Next((Call)random.Next((int)Call.Open, (int)Call.Close), (Glitch)random.Next(1, (int)Glitch.Stuck)); break;
                case 3: work.Add(manager.RefreshAsync(random.Next(2) == 0)); break;
                case 4: if (random.Next(4) == 0) work.Add(manager.SuspendAsync()); break;
                case 5: foreach (var d in manager.Devices) work.Add(d.CheckAsync(random.Next(2) == 0)); break;
                case 6 when held.Count > 0: // A change prepared long ago.
                    var late = held[random.Next(held.Count)];
                    Submit(late.Device, late.Change);
                    break;
                case 10: if (random.Next(2) == 0) unit.Replace(); break;
                case 11: if (random.Next(2) == 0) unit.HideKey(random.Next(2) == 0); break;
                default:
                    if (manager.Devices.FirstOrDefault(d => d.InstanceId == unit.Identity.InstanceId) is { State.Confirmed.Sound.Eq: not null } device)
                    {
                        try
                        {
                            var change = Curve(device, -random.Next(1, 12));
                            meant[change.Value] = device.InstanceId;
                            held.Add((device, change));
                            if (random.Next(3) > 0) Submit(device, change);
                            if (random.Next(8) == 0) work.Add(manager.SuspendAsync()); // Right behind the change.
                        }
                        catch (NullReferenceException) { } // The reading went away while the change was prepared.
                    }
                    break;
            }
            if (random.Next(3) == 0) await Task.Yield();
        }
        await Task.WhenAll(work);
        foreach (var write in bus.Log.Where(e => e.Change is SetCurve))
            Require(meant[((SetCurve)write.Change!).Value] == write.Device, $"a curve meant for {meant[((SetCurve)write.Change!).Value]} reached {write.Device}");
        foreach (var (change, count) in tries)
        {
            int reached = bus.Log.Count(e => ReferenceEquals(e.Change, change)), done = told.Count(t => t.Done && ReferenceEquals(t.Change, change)),
                cancelled = told.Count(t => !t.Done && ReferenceEquals(t.Change, change));
            Require(done <= reached && reached + cancelled <= count, $"{count} tries, {reached} reached the device, {done} reported done, {cancelled} cancelled");
        }
        foreach (var unit in units) { unit.Heal(); unit.HideKey(false); }
        await manager.SuspendAsync(); // Clears the outcomes that only an explicit refresh clears.
        await manager.RefreshAsync();
        await Until(() => manager.Devices.Length == units.Length && manager.Devices.All(Connected), "everything recovers: " +
            string.Join(", ", manager.Devices.Select(d => $"{d.InstanceId} {d.State.Status} {d.State.Error}")));
        // A removed device closes its session in the background.
        await Until(() => units.All(u => u.OpenSessions == 1), "one session each: " + string.Join(", ", units.Select(u => u.OpenSessions)));
        foreach (var unit in units)
            Require(Of(manager, unit) is var d && d.State.Confirmed!.Sound == unit.Sound && d.StableKey == unit.Identity.StableKey && d.State.Identity == unit.Identity,
                $"{unit.Identity.InstanceId}: shows other values or another unit");
    }
    Require(units.All(u => u.OpenSessions == 0), "a session stayed open after exit");
    Clean(bus);
}
