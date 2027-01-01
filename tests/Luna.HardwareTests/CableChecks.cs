using Luna.Core;
using Luna.Devices.Moondrop;

// A headset charging or playing over its cable while the receiver stays plugged in, and a headset
// that answers the link query a moment before it answers for its settings. In memory only.
internal static class CableChecks
{
    private static readonly List<string> Failed = [];

    private static void Require(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    private static async Task CaseAsync(string name, Func<Task> body)
    {
        try { await body(); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Failed.Add(name);
            Console.WriteLine($"FAIL: {name} -> {e.Message.Split('\n')[0]}");
        }
    }

    private static (LiveSessionChecks.Port, LiveSession) Open(Func<bool> cable)
    {
        var port = new LiveSessionChecks.Port();
        return (port, new LiveSession(port, LiveSessionChecks.Inventory.Identity, new LiveSessionChecks.Inventory(),
            cabled: _ => Task.FromResult(cable())));
    }

    private static string Shown(Reading reading) => $"Linked {reading.Linked?.ToString() ?? "null"}, {reading.Issue}";

    private static void RequireCable(Reading reading, string what) =>
        Require(reading is { Linked: null, Issue: Fault.Wired, BatteryPercent: null }, $"{what}: {Shown(reading)}");

    private static void RequireOff(Reading reading, string what) =>
        Require(reading is { Linked: false, Issue: Fault.None, BatteryPercent: null }, $"{what}: {Shown(reading)}");

    private static int Known(Sound s) => new object?[] { s.Firmware, s.Eq, s.Enc, s.Led, s.Prompts, s.Gain }
        .Count(value => value != null);

    // Every setting gets a bad reply. The link and the battery still answer.
    private static readonly byte[] Settings =
    [
        12, 9, (byte)QueryKind.DualMicEnc, (byte)QueryKind.Led, (byte)QueryKind.Prompt, (byte)QueryKind.Gain
    ];

    private static void Silence(LiveSessionChecks.Port port) => port.Device.Garbled.UnionWith(Settings);

    private static async Task<Sound> CheckAsync(LiveSession session)
    {
        var reading = await session.CheckLinkAsync(default);
        Require(reading is { Linked: true, Sound: not null }, "link check: " + Shown(reading));
        return reading.Sound!;
    }

    private static async Task ReadSilentAsync(LiveSessionChecks.Port port, LiveSession session)
    {
        Silence(port);
        var reading = await session.ReadAsync(default);
        Require(reading is { Linked: true, Sound: not null } && Known(reading.Sound) == 0,
            "full read of a headset that only answers for its link");
    }

    // The full read and the first checks find nothing, then the headset wakes up.
    private static async Task WakesBeforeCheckAsync(int number)
    {
        var (port, session) = Open(() => false);
        await ReadSilentAsync(port, session);
        for (int i = 1; i < number; i++) Require(Known(await CheckAsync(session)) == 0, $"silent check {i} found a setting");
        port.Device.Garbled.Clear();
        var sound = await CheckAsync(session);
        Require(Known(sound) == 6, $"check {number} read {Known(sound)} of 6 missing settings");
        Require(port.Device.Writes == 0 && port.Device.QueriesAfterFailure == 0, "wrote, or queried a handle after a failed reply");
    }

    internal static async Task RunAsync()
    {
        await CaseAsync("receiver without a link and a cabled headset reads as Wired", async () =>
        {
            var (port, session) = Open(() => true);
            port.Device.Linked = false;
            RequireCable(await session.ReadAsync(default), "full read");
            RequireCable(await session.CheckLinkAsync(default), "link check");
            Require(port.Device.Writes == 0, "the headset was written");
        });

        await CaseAsync("a cable plugged in during a session is reported by the link check", async () =>
        {
            bool cable = false;
            var (port, session) = Open(() => cable);
            Require((await session.ReadAsync(default)).Linked == true, "first read");
            cable = true;
            port.Device.Linked = false;
            RequireCable(await session.CheckLinkAsync(default), "link check after plugging in");
            cable = false;
            RequireOff(await session.CheckLinkAsync(default), "link check after unplugging");
            port.Device.Linked = true;
            var back = await session.CheckLinkAsync(default);
            Require(back is { Linked: true, Issue: Fault.None, Sound: not null } && Known(back.Sound) == 6,
                "link back: " + Shown(back));
        });

        await CaseAsync("receiver without a link and no cable stays switched off", async () =>
        {
            var (port, session) = Open(() => false);
            port.Device.Linked = false;
            RequireOff(await session.ReadAsync(default), "full read");
            RequireOff(await session.CheckLinkAsync(default), "link check");
        });

        await CaseAsync("a cable is ignored while the radio link works", async () =>
        {
            var (port, session) = Open(() => true);
            var reading = await session.ReadAsync(default);
            Require(reading is { Linked: true, Issue: Fault.None, BatteryPercent: 83, Sound: not null } &&
                Known(reading.Sound) == 6, "full read: " + Shown(reading));
            var check = await session.CheckLinkAsync(default);
            Require(check is { Linked: true, Issue: Fault.None, BatteryPercent: 83 } &&
                ReferenceEquals(reading.Sound, check.Sound), "link check: " + Shown(check));
            var changed = await session.SubmitAsync(new SetLed(reading.Sound!, false), default);
            Require(changed.Sound?.Led == false && !port.Device.Led, "a change over the radio link");
        });

        foreach (var number in new[] { 1, 2, 3 })
            await CaseAsync($"link check {number} after a full read asks for all missing settings",
                () => WakesBeforeCheckAsync(number));

        await CaseAsync("link checks after the third ask for one missing setting each", async () =>
        {
            var (port, session) = Open(() => false);
            await ReadSilentAsync(port, session);
            for (int i = 1; i <= 3; i++) await CheckAsync(session);
            port.Device.Garbled.Clear();
            int fourth = Known(await CheckAsync(session)), fifth = Known(await CheckAsync(session));
            Require(fourth == 1 && fifth == 2, $"checks 4 and 5 left {fourth} and {fifth} settings known, not 1 and 2");
        });

        await CaseAsync("a new full read starts the three complete checks again", async () =>
        {
            var (port, session) = Open(() => false);
            await ReadSilentAsync(port, session);
            for (int i = 1; i <= 4; i++) await CheckAsync(session);
            await ReadSilentAsync(port, session);
            port.Device.Garbled.Clear();
            var sound = await CheckAsync(session);
            Require(Known(sound) == 6, $"the first check after the new read read {Known(sound)} of 6 missing settings");
        });

        if (Failed.Count > 0)
            throw new InvalidOperationException($"{Failed.Count} cable and wake checks failed, first: {Failed[0]}");
        Console.WriteLine("Cable beside the receiver and late settings after waking passed.");
    }
}
