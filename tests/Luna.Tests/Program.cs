using Luna.Core;
using Luna.Simulator;

if (args is ["--desktop-boundary", var assemblyPath])
{
    try { DesktopBoundary.Check(assemblyPath); }
    catch (InvalidOperationException ex)
    {
        Console.Error.WriteLine(ex.Message);
        Environment.ExitCode = 1;
    }
    return;
}

int passed = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine($"PASS {++passed}: {name}");
}
async Task Reject(Task operation, Fault expected)
{
    try { await operation; }
    catch (DeviceException e) when (e.Fault == expected) { Check(true, $"reject {expected}"); return; }
    throw new InvalidOperationException("Expected " + expected);
}

var sim = new SimulatedDevice();
await using var controller = new DeviceController(sim, TimeSpan.FromMilliseconds(650));
var events = new List<Connection>();
controller.Changed += () => { lock (events) events.Add(controller.State.Status); };
await controller.RefreshAsync();
Check(controller.State is { Stale: false, Confirmed: { BatteryPercent: 76, DemoLevel: 40 } }, "startup");
Check(events.SequenceEqual([Connection.Discovering, Connection.Connecting, Connection.Connected]), "transition order");
await Reject(controller.ApplyAsync(new(-1)), Fault.Invalid);
await Reject(controller.ApplyAsync(new(101)), Fault.Invalid);
var change = controller.ApplyAsync(new(70));
Check(controller.State is { Pending.Value: 70, Confirmed.DemoLevel: 40 }, "pending separate");
await Reject(controller.ApplyAsync(new(85)), Fault.Busy);
await change;
Check(controller.State is { Pending: null, Confirmed.DemoLevel: 70 }, "confirmed");
sim.Scenario = Scenario.WriteError;
await controller.ApplyAsync(new(6));
Check(controller.State is { Pending: null, Error: Fault.Write, Stale: true }, "no false write");
sim.Scenario = Scenario.DropOnWrite;
await controller.RefreshAsync();
Check(controller.State.Confirmed?.DemoLevel == 70, "failed write did not mutate");
await controller.ApplyAsync(new(99));
Check(controller.State.Status == Connection.Disconnected, "removed during command");
await Reject(controller.ApplyAsync(new(1)), Fault.Unsupported);

foreach (var (scenario, status, fault, battery) in new (Scenario, Connection, Fault, int?)[]
{
    (Scenario.Absent, Connection.Disconnected, Fault.None, null),
    (Scenario.LowBattery, Connection.Connected, Fault.None, 9),
    (Scenario.FullBattery, Connection.Connected, Fault.None, 100),
    (Scenario.ReadError, Connection.Faulted, Fault.Read, null),
    (Scenario.Timeout, Connection.Faulted, Fault.Timeout, null),
    (Scenario.LinkLost, Connection.Unavailable, Fault.LinkLost, null),
    (Scenario.Unsupported, Connection.Connected, Fault.None, null)
})
{
    sim.Scenario = scenario;
    await controller.RefreshAsync();
    Check(controller.State.Status == status && controller.State.Error == fault &&
        controller.State.Confirmed?.BatteryPercent == battery, scenario.ToString());
}
await Reject(controller.ApplyAsync(new(30)), Fault.Unsupported);
sim.Scenario = Scenario.Normal;
await controller.RefreshAsync();
sim.Scenario = Scenario.Slow;
var pending = controller.ApplyAsync(new(17));
await controller.SuspendAsync();
await pending;
Check(controller.State is { Stale: true, Status: Connection.Suspended, Pending: null }, "sleep");
sim.Scenario = Scenario.Normal;
await controller.RefreshAsync();
Check(controller.State.Confirmed?.DemoLevel == 70, "resume no replay");
using (var cts = new CancellationTokenSource(25))
{
    sim.Scenario = Scenario.Timeout;
    try { await controller.RefreshAsync(cts.Token); throw new Exception("Expected cancellation"); }
    catch (OperationCanceledException) { Check(controller.State.Stale, "external cancellation"); }
}
sim.Scenario = Scenario.Normal;
await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => controller.RefreshAsync()));
Check(controller.State.Status == Connection.Connected, "latest scan wins");
await controller.DisposeAsync();
try { await controller.RefreshAsync(); throw new Exception("Disposed"); }
catch (ObjectDisposedException) { Check(true, "disposed"); }

var fake = new Probe();
await using (var test = new DeviceController(fake))
{
    await test.RefreshAsync();
    Check(test.State.Error == Fault.Multiple && fake.Opens == 0, "ambiguous candidates");
    fake.Multiple = false;
    await test.RefreshAsync();
    Check(test.State is { Error: Fault.LinkUnknown, Confirmed: null }, "USB is not radio");
    fake.Result = new(true, new(Support.Supported), 120);
    await test.RefreshAsync();
    Check(test.State.Error == Fault.Invalid, "malformed readback");
    fake.Result = new(true, new(Support.Supported, Support.Supported), 80, 5);
    await test.RefreshAsync();
    await Reject(test.ApplyAsync(new(15)), Fault.Unsupported);
    Check(fake.Writes == 0, "physical write blocked");
    fake.Hold = true;
    var first = test.RefreshAsync();
    await fake.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
    var second = test.SuspendAsync();
    fake.Release.SetResult();
    await Task.WhenAll(first, second);
    Check(test.State.Status == Connection.Suspended && fake.Closed == fake.Opens, "late read discarded and sessions released");
}

static Sound NewSound(string firmware = "1.5.3") =>
    new(firmware, new([new(Shape.Peak, 1000, 1, -1)], 0), false, true, new(true, 100, 0), OutputGain.High);

var headset = new SoundProbe { Current = NewSound() };
await using (var live = new DeviceController(headset))
{
    int notified = 0;
    live.Changed += () => notified++;
    await live.CheckAsync();
    Check(live.State.Status == Connection.Disconnected && notified == 0 && headset.Checks == 0 && headset.Opens == 0,
        "check without connection is a no-op");

    await live.RefreshAsync();
    var before = live.State.Confirmed!.Sound!;
    await live.CheckAsync();
    Check(headset.Checks == 1 && headset.Reads == 1 && live.State.Status == Connection.Connected &&
        ReferenceEquals(before, live.State.Confirmed?.Sound), "check keeps confirmed sound instance");

    await Reject(live.SubmitAsync(new SetEnc(before with { }, true)), Fault.Invalid);
    Check(headset.Submits == 0 && live.State is { Status: Connection.Connected, Saving: false }, "unconfirmed instance never sent");

    headset.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    var saving = new List<bool>();
    live.Changed += () => saving.Add(live.State.Saving);
    var submit = live.SubmitAsync(new SetEnc(before, true));
    Check(live.State is { Saving: true, Status: Connection.Connected }, "saving while in flight");
    var fresh = before with { Enc = true };
    headset.Current = fresh;
    headset.Gate.SetResult();
    await submit;
    Check(saving.Contains(true) && !saving[^1] && headset.Submits == 1 &&
        live.State is { Status: Connection.Connected, Saving: false, Stale: false, Error: Fault.None } &&
        ReferenceEquals(fresh, live.State.Confirmed?.Sound), "successful submit ends with fresh sound");
}

var older = new SoundProbe { Current = NewSound("1.6.0") };
await using (var live = new DeviceController(older))
{
    await live.RefreshAsync();
    await Reject(live.SubmitAsync(new SetLed(live.State.Confirmed!.Sound!, false)), Fault.Invalid);
    Check(older.Submits == 0 && live.State.Status == Connection.Connected, "unverified firmware is read only");
}

foreach (var (name, failure, expected) in new (string, Exception?, Fault)[]
{
    ("restored", new DeviceException(Fault.Restored), Fault.Restored),
    ("timeout", new DeviceException(Fault.Timeout), Fault.Uncertain),
    ("read", new DeviceException(Fault.Read), Fault.Uncertain),
    ("io", new IOException("Injected"), Fault.Uncertain),
    ("link lost", new DeviceException(Fault.LinkLost), Fault.LinkLost),
    ("denied", new DeviceException(Fault.Denied), Fault.Denied),
    ("removed", new DeviceException(Fault.Removed), Fault.Removed),
    ("deadline", null, Fault.Uncertain)
})
{
    var probe = new SoundProbe { Current = NewSound(), Failure = failure };
    await using var live = new DeviceController(probe, TimeSpan.FromMilliseconds(500));
    await live.RefreshAsync();
    if (failure == null) probe.Gate = new();
    await live.SubmitAsync(new SetLed(live.State.Confirmed!.Sound!, false));
    Check(live.State.Status != Connection.Connected && live.State.Error == expected && !live.State.Saving,
        $"submit {name} -> {expected}");
    if (expected == Fault.Removed) Check(live.State.Status == Connection.Disconnected, "submit removed disconnects");
    await live.CheckAsync();
    await live.RefreshAsync();
    Check(probe.Submits == 1, $"submit {name} is not resent");
}

var path = Directory.CreateTempSubdirectory("luna-test-");
try
{
    var file = Path.Combine(path.FullName, "luna.json");
    var store = new LocalStore(path.FullName);
    var initial = await store.LoadAsync("ru");
    Check(initial.Data.Settings.Language == "ru", "defaults");
    var profile = new Profile(Guid.NewGuid(), "Тихий", "sim.gm01", 68, DateTimeOffset.UtcNow);
    Check(!LocalStore.Valid(profile with { DemoLevel = 101 }) && !LocalStore.Valid(profile with { Name = " " }), "profile validation");
    var data = initial.Data with { Profiles = [profile] };
    await store.SaveAsync(data);
    await store.SaveAsync(data with { Settings = new("en", Theme.Dark) });
    Check((await store.LoadAsync("ru")).Data.Settings.Theme == Theme.Dark, "settings");
    await File.WriteAllTextAsync(file, "{");
    var restored = await store.LoadAsync("en");
    Check(restored.Recovered && restored.Data.Profiles.Single() == profile, "recover backup");
    await File.WriteAllTextAsync(file, """{"Schema":1,"Settings":{"Language":"en"}}""");
    Check((await store.LoadAsync("ru")).Data is { Schema: 4, Settings.Language: "en", Profiles.Length: 0 }, "migration");
    await File.WriteAllTextAsync(file, """{"Schema":42}""");
    Check((await store.LoadAsync("ru")).ReadOnly, "future schema");
    try { await store.SaveAsync(data); throw new Exception("Future schema overwritten"); }
    catch (IOException) { Check((await File.ReadAllTextAsync(file)).Contains("42"), "future schema preserved"); }
}
finally { path.Delete(true); }

Check(Preferences.Languages.SequenceEqual(["en", "ru", "zh"]), "language list");
foreach (var (culture, language) in new[] { ("en-US", "en"), ("ru-RU", "ru"), ("zh-CN", "zh"), ("zh-TW", "zh"),
    ("de-DE", "en"), ("ja-JP", "en"), ("", "en") })
    Check(Preferences.LanguageOf(System.Globalization.CultureInfo.GetCultureInfo(culture)) == language,
        $"language of '{culture}'");

var languages = Directory.CreateTempSubdirectory("luna-language-");
try
{
    var store = new LocalStore(languages.FullName);
    Check((await store.LoadAsync("zh")).Data.Settings.Language == "zh", "Chinese default");
    await store.SaveAsync(new(new("zh"), []));
    var loaded = await new LocalStore(languages.FullName).LoadAsync("en");
    Check(loaded is { Recovered: false, ReadOnly: false, Data.Settings.Language: "zh" }, "Chinese is saved and loaded");
    await File.WriteAllTextAsync(Path.Combine(languages.FullName, "luna.json"),
        """{"Schema":2,"Settings":{"Language":"de"},"Profiles":[]}""");
    Check((await new LocalStore(languages.FullName).LoadAsync("ru")).Data.Settings.Language == "ru", "unknown language falls back");
}
finally { languages.Delete(true); }
await DamagedSettingsChecks.RunAsync(Check);
await CurveControllerChecks.RunAsync(Check);
await CurveStoreChecks.RunAsync(Check);
await EqualizerApoChecks.RunAsync(Check);
await TransparencyStoreChecks.RunAsync(Check);
await DeviceManagerChecks.RunAsync(Check);
await DeviceStoreChecks.RunAsync(Check);
Check(Cases.Failed.Count == 0, $"{Cases.Failed.Count} checks failed, first: {Cases.Failed.FirstOrDefault()}");
Console.WriteLine($"All {passed} checks passed.");

sealed class Probe : IDeviceBackend, IDeviceSession
{
    public bool Multiple = true, Hold;
    public int Opens, Writes, Closed;
    public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Reading Result = new(null, new());
    public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token)
    {
        var id = new DeviceIdentity(1, 1, "test", "test", "model", "first", Transport.UsbHid, 4);
        return Task.FromResult<IReadOnlyList<DeviceIdentity>>(Multiple ? [id, id with { InstanceId = "second" }] : [id]);
    }
    public Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token)
    {
        Opens++;
        return Task.FromResult<IDeviceSession>(this);
    }
    public async Task<Reading> ReadAsync(CancellationToken token)
    {
        if (Hold)
        {
            Started.SetResult();
            await Release.Task;
        }
        return Result;
    }
    public Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token)
    {
        Writes++;
        throw new InvalidOperationException();
    }
    public ValueTask DisposeAsync() { Closed++; return ValueTask.CompletedTask; }
}

sealed class SoundProbe : ISoundBackend, ISoundSession
{
    public required Sound Current;
    public Exception? Failure;
    public TaskCompletionSource? Gate;
    public int Opens, Reads, Checks, Submits, Curves;
    public TaskCompletionSource? CurveGate;
    public Reading? CurveResult;
    public Fault OnCancel; // How a cancelled write ends.
    private Reading Now => new(true, DeviceCapabilities.Of(Current, Current.Firmware == "1.5.3"), 83, Sound: Current);
    public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token) =>
        Task.FromResult<IReadOnlyList<DeviceIdentity>>([new(1, 1, "test", "test", "model", "sound", Transport.UsbHid, 4)]);
    public Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token)
    {
        Opens++;
        return Task.FromResult<IDeviceSession>(this);
    }
    public Task<Reading> ReadAsync(CancellationToken token) { Reads++; return Task.FromResult(Now); }
    public Task<Reading> CheckLinkAsync(CancellationToken token) { Checks++; return Task.FromResult(Now); }
    public async Task<Reading> ReadCurveAsync(CancellationToken token)
    {
        Curves++;
        if (CurveGate != null) await CurveGate.Task.WaitAsync(token);
        return CurveResult ?? Now;
    }
    public async Task<Reading> SubmitAsync(Change change, CancellationToken token)
    {
        Submits++;
        try { if (Gate != null) await Gate.Task.WaitAsync(token); }
        catch (OperationCanceledException) when (OnCancel != Fault.None) { throw new DeviceException(OnCancel); }
        if (Failure != null) throw Failure;
        return Now;
    }
    public Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token) => throw new InvalidOperationException();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
