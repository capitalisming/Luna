using System.Diagnostics;
using Luna.Core;
using Luna.Devices.Moondrop;

// Faster switching through LiveSession: exact query sequence, restore and pacing. In-memory streams only.
internal static class QuickSwitchChecks
{
    private const double Limit = 1d / 256 + 1e-9;
    private static readonly string[] Readback = ["R49", .. Enumerable.Range(0, 10).Select(i => "R9." + i), "R35", "R49"];
    private static readonly string[] Before = ["R49", "R12", "R35"];
    private static readonly string[] BandWrites = [.. Enumerable.Range(0, 10).Select(i => "W9." + i)];

    private static void Require(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("Quick switch: " + what);
    }

    private static Curve Make(double preamp, params Filter[] used) => PreampChecks.Make(preamp, used);
    private static Filter Peaking(int hz, double gain) => PreampChecks.Peaking(hz, gain);
    private static bool Same(Curve a, Curve b) => a.Preamp == b.Preamp && a.Bands.SequenceEqual(b.Bands);
    private static bool Holds(ConfigurationChecks.Device device, Curve curve) =>
        Gm01Profiles.Same(device.Snapshot, SoundProfiles.Encode(curve));

    // A session that has confirmed the curve. The device log starts empty afterwards.
    private static async Task<(ConfigurationChecks.Device, LiveSession, Sound)> OpenAsync(Curve from)
    {
        var port = new LiveSessionChecks.Port();
        port.Device.Snapshot = SoundProfiles.Encode(from);
        var session = new LiveSession(port, LiveSessionChecks.Inventory.Identity, new LiveSessionChecks.Inventory());
        var sound = (await session.ReadAsync(default)).Sound!;
        port.Device.Log.Clear();
        return (port.Device, session, sound);
    }

    // Link, firmware and preamp queries, a lowered preamp with its readback, the ten bands and their readback,
    // only then a raised preamp, and the preamp and link readback. Exactly this and nothing else.
    private static void Writing(ConfigurationChecks.Device device, Curve from, bool lowers, bool raises, string name)
    {
        var log = device.Log.Select(e => e.Op).ToArray();
        string all = $"{name}: {string.Join(' ', log)}";
        int first = Before.Length + (lowers ? 2 : 0);
        string[] expected =
        [
            .. Before, .. lowers ? ["W35", "R35"] : Array.Empty<string>(),
            .. log.Skip(first).Take(10).Order(), // The bands in any order.
            .. Readback[..^2], .. raises ? ["W35"] : Array.Empty<string>(), .. Readback[^2..]
        ];
        string[] actual = [.. log[..Math.Min(first, log.Length)], .. log.Skip(first).Take(10).Order(), .. log.Skip(first + 10)];
        Require(log.Skip(first).Take(10).Order().SequenceEqual(BandWrites), "ten bands written once, " + all);
        Require(actual.SequenceEqual(expected), "the approved order and nothing else, " + all);

        double preamp = SoundProfiles.Encode(from).PreampDb;
        int writes = 0;
        for (int i = 0; i < log.Length; i++)
        {
            if (!log[i].StartsWith('W')) continue;
            double next = device.States[writes++].PreampDb;
            if (next > preamp)
            {
                var earlier = log[..i];
                int lastBand = Array.FindLastIndex(earlier, o => o.StartsWith("W9."));
                Require(earlier.Count(o => o.StartsWith("W9.")) == 10 &&
                    Readback[1..11].All(earlier[(lastBand + 1)..].Contains), "preamp raised before the bands were read back, " + all);
            }
            preamp = next;
        }
    }

    private static async Task SuccessAsync(Curve from, Curve to, string preamp, string name)
    {
        var (device, session, sound) = await OpenAsync(from);
        // Another program and a new battery level must not be noticed: nothing else is read.
        device.Led = false;
        device.Battery = 40;
        var reading = await session.SubmitAsync(new SetCurve(sound, to), default);
        Writing(device, from, preamp is "down" or "both", preamp is "up" or "both", name);
        Require(Holds(device, to), name + ": final state");
        foreach (var state in device.States)
            Require(PeakOracle.Peak(SoundProfiles.Decode(state)) <= Limit, name + ": a state exceeded the limit");

        var after = reading.Sound!;
        Require(reading is { Linked: true, BatteryPercent: 83, Capabilities.Battery: Support.Supported }, name + ": battery kept");
        Require(!ReferenceEquals(after, sound) && Same(after.Eq!, to) && after with { Eq = sound.Eq } == sound,
            name + ": only the curve differs");
        var next = (await session.SubmitAsync(new SetCurve(after, from), default)).Sound!;
        Require(Holds(device, from) && Same(next.Eq!, from), name + ": next change from the returned sound");
        Require(device.Overlaps == 0, name + ": two queries outstanding");
    }

    private static async Task FailureAsync(Curve from, Curve to, Action<ConfigurationChecks.Device> arrange,
        Fault expected, string name, bool bandsUntouched = false)
    {
        var (device, session, sound) = await OpenAsync(from);
        arrange(device);
        try
        {
            await session.SubmitAsync(new SetCurve(sound, to), default);
            Require(false, name + " was accepted");
        }
        catch (DeviceException e) { Require(e.Fault == expected, $"{name} gave {e.Fault}"); }
        Require(device.Overlaps == 0, name + ": two queries outstanding");
        if (expected == Fault.Restored) Require(Holds(device, from), name + ": baseline not restored");
        if (bandsUntouched)
            Require(device.States.All(s => s.Bands.SequenceEqual(SoundProfiles.Encode(from).Bands)), name + ": a band was written");
        // With foreign changes on the device the states before the restore cannot be bounded.
        if (!name.Contains("foreign"))
            foreach (var state in device.States)
                Require(SoundProfiles.Peak(SoundProfiles.Decode(state)) <= Limit, name + ": a state exceeded the limit");
    }

    // Refused before anything is written.
    private static async Task RefusedAsync(Curve from, Curve to, Action<ConfigurationChecks.Device> arrange,
        Fault expected, string name)
    {
        var (device, session, sound) = await OpenAsync(from);
        arrange(device);
        try
        {
            await session.SubmitAsync(new SetCurve(sound, to), default);
            Require(false, name + " was accepted");
        }
        catch (DeviceException e) { Require(e.Fault == expected, $"{name} gave {e.Fault}"); }
        Require(device.Writes == 0, $"{name}: {device.Writes} writes");
        Require(device.Overlaps == 0, name + ": two queries outstanding");
    }

    private static async Task CancelAsync(Curve from, Curve to, int at, bool unverifiable)
    {
        string name = $"cancelled at write {at}" + (unverifiable ? ", unreadable" : "");
        var (device, session, sound) = await OpenAsync(from);
        using var cancel = new CancellationTokenSource();
        device.IgnoreIf = (_, _) =>
        {
            if (device.Writes == at) cancel.Cancel();
            return false;
        };
        if (unverifiable) device.GarbleIf = c => c == 9 && device.Writes >= at;
        try
        {
            await session.SubmitAsync(new SetCurve(sound, to), cancel.Token);
            Require(false, name + " was accepted");
        }
        catch (DeviceException e) { Require(e.Fault == (unverifiable ? Fault.Uncertain : Fault.Restored), $"{name} gave {e.Fault}"); }
        catch (OperationCanceledException) when (!unverifiable) { }
        if (!unverifiable) Require(Holds(device, from), name + ": confirmed curve not restored");
        Require(device.Overlaps == 0, name + ": two queries outstanding");
    }

    private static Func<byte, bool> Once(ConfigurationChecks.Device device, byte command)
    {
        bool done = false;
        return c => !done && c == command && device.Writes > 0 && (done = true);
    }

    private static void Change(ConfigurationChecks.Device device, int band, double gain) =>
        device.Snapshot = device.Snapshot with
        {
            Bands = device.Snapshot.Bands.SetItem(band, device.Snapshot.Bands[band] with { GainDb = gain })
        };

    // Writes follow each other quickly, but not closer than the measured safe gap.
    private static async Task PaceAsync()
    {
        var (device, session, sound) = await OpenAsync(Make(0));
        await session.SubmitAsync(new SetCurve(sound, Make(0, Peaking(1000, -3))), default);
        var times = device.Log.Where(e => e.Op.StartsWith('W')).Select(e => e.Time).ToArray();
        var gaps = times.Zip(times.Skip(1), (a, b) => Stopwatch.GetElapsedTime(a, b).TotalMilliseconds).ToArray();
        Require(gaps.Length >= 9, "ten writes expected, got " + times.Length);
        Require(gaps.Min() >= 24, $"writes only {gaps.Min():F0} ms apart");
        Require(gaps.Order().ElementAt(gaps.Length / 2) <= 70, $"writes {gaps.Order().ElementAt(gaps.Length / 2):F0} ms apart");
    }

    private static async Task SwitchAsync(string name, byte command, Func<Sound, Change> change, Func<Sound, Sound> expected)
    {
        var (device, session, sound) = await OpenAsync(Make(0));
        device.Battery = 40;
        Change(device, 3, -4); // A full re-read would pick these up.
        if (command != 40) device.Led = false;
        var after = (await session.SubmitAsync(change(sound), default)).Sound!;
        var log = device.Log.Select(e => e.Op).ToArray();
        string read = "R" + command, write = "W" + command;
        int at = Array.IndexOf(log, write);
        Require(at > 0 && log.All(o => o == "R49" || o == "R12" || o == read || o == write) &&
            log.Count(o => o == write) == 1 && log[..at].Count(o => o == read) == 1 && log[at..].Count(o => o == read) == 1,
            $"{name}: pre-check, write, readback and nothing else, got {string.Join(' ', log)}");
        Require(!ReferenceEquals(after, sound) && after == expected(sound), name + ": only that setting differs");
        var again = await session.CheckLinkAsync(default);
        Require(ReferenceEquals(again.Sound, after), name + ": returned sound is the confirmed one");
        Require(device.Overlaps == 0, name + ": two queries outstanding");
    }

    private static async Task RandomAsync()
    {
        var random = new Random(20270101);
        int[] frequencies = [60, 250, 1000, 4000, 12000];
        Filter Any() => Peaking(frequencies[random.Next(frequencies.Length)], random.Next(-24, 25) / 2d);
        Curve Tight()
        {
            var first = Any();
            Filter[] bands = [first, random.Next(2) == 0 ? first with { Gain = -first.Gain } : Any(), Any()];
            double p = SoundProfiles.Peak(Make(0, bands));
            return Make(p <= 0 ? 0 : Math.Floor(-p * 256) / 256, bands);
        }
        var cases = Enumerable.Range(0, 30).Select(i => (From: Tight(), To: Tight(), Fail: i % 2 == 0 ? -1 : 1 + i % 11)).ToArray();
        await Task.WhenAll(cases.Select((c, i) => Task.Run(async () =>
        {
            var (device, session, sound) = await OpenAsync(c.From);
            device.FailAt = c.Fail;
            bool failed = false;
            try { await session.SubmitAsync(new SetCurve(sound, c.To), default); }
            catch (DeviceException e) when (e.Fault == Fault.Restored) { failed = true; }
            Require(Holds(device, failed ? c.From : c.To), $"random {i}: final state");
            foreach (var state in device.States.Distinct())
                Require(SoundProfiles.Peak(SoundProfiles.Decode(state)) <= Limit, $"random {i}: a state exceeded the limit");
        })));
    }

    // The operator trials still read the whole curve first and compare it.
    private static async Task DirectAsync()
    {
        var initial = SoundProfiles.Encode(Make(0));
        var direct = new ConfigurationChecks.Device { Snapshot = initial };
        await Gm01Configuration.ApplyCoreAsync(direct, initial, SoundProfiles.Encode(Make(0, Peaking(1000, -3))), false, default);
        var before = direct.Log.TakeWhile(e => !e.Op.StartsWith('W')).Select(e => e.Op).ToArray();
        Require(before.Contains("R12") && before.Count(o => o.StartsWith("R9.")) == 10, "direct apply lost its pre-read");
    }

    internal static async Task RunAsync()
    {
        var timer = Stopwatch.StartNew();
        await PaceAsync();
        var flat = Make(0);
        var cut = Make(0, Peaking(1000, -3));
        var boost = Make(-7, Peaking(1000, 6));
        var masked = Make(0, Peaking(1000, 12), Peaking(1000, -12));
        var moved = Make(0, Peaking(4000, 12), Peaking(4000, -12));

        var runs = new List<Task>
        {
            SuccessAsync(flat, cut, "none", "cut"),
            SuccessAsync(flat, boost, "down", "boost with preamp"),
            SuccessAsync(boost, flat, "up", "boost removed"),
            SuccessAsync(masked, moved, "both", "masked boost moved"),
            // The headset is not read before writing, so every band is written.
            Task.Run(async () =>
            {
                var (device, session, sound) = await OpenAsync(flat);
                Change(device, 1, -5);
                Change(device, 7, -2);
                await session.SubmitAsync(new SetCurve(sound, cut), default);
                Require(Holds(device, cut), "foreign bands were not overwritten");
            }),
            FailureAsync(flat, boost, d => { bool done = false; d.IgnoreIf = (c, _) => !done && c == 35 && (done = true); },
                Fault.Restored, "preamp not taken", bandsUntouched: true),
            FailureAsync(flat, boost, d => d.GarbleIf = Once(d, 35), Fault.Restored, "preamp not readable", bandsUntouched: true),
            FailureAsync(flat, cut, d => { bool done = false; d.IgnoreIf = (c, i) => !done && c == 9 && i == 0 && (done = true); },
                Fault.Restored, "a band not taken"),
            FailureAsync(flat, cut, d => d.GarbleIf = Once(d, 9), Fault.Restored, "readback failed"),
            FailureAsync(flat, cut, d => d.Garbled.Add(9), Fault.Uncertain, "restore cannot be verified"),
            RefusedAsync(flat, cut, d => d.Linked = false, Fault.LinkLost, "headset off"),
            RefusedAsync(flat, cut, d => d.Firmware = "1.5.4", Fault.Unsupported, "other firmware"),
            SwitchAsync("ENC", 52, s => new SetEnc(s, true), s => s with { Enc = true }),
            SwitchAsync("indicator", 40, s => new SetLed(s, false), s => s with { Led = false }),
            SwitchAsync("voice", 43, s => new SetVoice(s, false), s => s with { Prompts = s.Prompts! with { Enabled = false } }),
            SwitchAsync("gain", 38, s => new SetGain(s, OutputGain.Mid), s => s with { Gain = OutputGain.Mid })
        };
        // Another program changed the preamp: nothing may be written over it.
        var confirmed = Make(-7, Peaking(1000, 6));
        var same = Make(-7, Peaking(1000, 6), Peaking(4000, -3));
        foreach (var external in new[] { flat, Make(-12), Make(-7 + 1d / 256, Peaking(1000, 6)) })
            foreach (var (to, kind) in new[] { (same, "same"), (Make(-9, Peaking(1000, 8)), "lower"), (flat, "higher") })
                runs.Add(RefusedAsync(confirmed, to, d => d.Snapshot = SoundProfiles.Encode(external), Fault.Invalid,
                    $"device preamp {external.Preamp}, target preamp {kind}"));
        // Same preamp but bands from another program: a failure at any write still ends on a safe curve.
        foreach (var (from, to, writes) in new[] { (flat, boost, 11), (confirmed, same, 10) })
            for (int i = 1; i <= writes; i++)
            {
                int at = i;
                foreach (bool late in new[] { false, true })
                    runs.Add(FailureAsync(from, to, d =>
                    {
                        Change(d, 7, 12);
                        Change(d, 8, -6);
                        if (late) d.FailAfter = at; else d.FailAt = at;
                    }, Fault.Restored, $"foreign bands, write {at} of {writes} fails{(late ? " late" : "")}"));
            }
        foreach (int at in new[] { 1, 2, 6, 10 }) runs.Add(CancelAsync(flat, boost, at, false));
        foreach (int at in new[] { 1, 7, 11 }) runs.Add(CancelAsync(masked, moved, at, false));
        runs.Add(CancelAsync(flat, boost, 5, true));
        // Every write of a change with and without a preamp step fails once, before and after taking effect.
        foreach (var (from, to, writes) in new[] { (flat, boost, 11), (masked, moved, 12) })
            for (int i = 1; i <= writes; i++)
            {
                int at = i;
                runs.Add(FailureAsync(from, to, d => d.FailAt = at, Fault.Restored, $"write {at} of {writes} fails"));
                runs.Add(FailureAsync(from, to, d => d.FailAfter = at, Fault.Restored, $"write {at} of {writes} fails late"));
            }
        runs.Add(DirectAsync());
        runs.Add(RandomAsync());
        await Task.WhenAll(runs);
        Console.WriteLine($"Quick switching passed in {timer.Elapsed.TotalSeconds:F1} s.");
    }
}
