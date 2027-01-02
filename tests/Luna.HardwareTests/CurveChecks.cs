using Luna.Core;
using Luna.Devices.Moondrop;
using Failure = Luna.Core.Fault;
using Glitch = FaultChecks.Glitch;
using Kind = FaultChecks.Kind;

// Re-reading only the curve, late replies, and a receiver next to a cabled headset. In-memory only.
internal static class CurveChecks
{
    private static void Require(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    private static bool Same(Curve? a, Curve b) => a != null && a.Preamp == b.Preamp && a.Bands.SequenceEqual(b.Bands);
    private static Curve Make(double preamp, params Filter[] used) => PreampChecks.Make(preamp, used);
    private static Filter Peaking(int hz, double gain) => PreampChecks.Peaking(hz, gain);

    private static async Task<(LiveSessionChecks.Port, LiveSession, Reading)> OpenAsync()
    {
        var port = new LiveSessionChecks.Port();
        port.Device.Snapshot = SoundProfiles.Encode(Make(-7, Peaking(1000, 6)));
        var session = new LiveSession(port, LiveSessionChecks.Inventory.Identity, new LiveSessionChecks.Inventory());
        var reading = await session.ReadAsync(default);
        port.Device.Log.Clear();
        return (port, session, reading);
    }

    private static async Task RejectedAsync(LiveSession session, Sound old, ConfigurationChecks.Device device, string what)
    {
        int writes = device.Writes;
        try { await session.SubmitAsync(new SetLed(old, false), default); }
        catch (DeviceException) { Require(device.Writes == writes, what + " wrote"); return; }
        throw new InvalidOperationException(what + " was accepted");
    }

    private static async Task UnchangedAsync()
    {
        var (port, session, first) = await OpenAsync();
        var device = port.Device;
        device.Led = false; // Another setting changed elsewhere must not be read.
        device.Battery = 40;
        var reading = await session.ReadCurveAsync(default);
        var ops = device.Log.Select(e => e.Op).ToArray();
        string all = string.Join(' ', ops);
        Require(ops.Where(o => o.StartsWith("R9.")).Order().SequenceEqual(Enumerable.Range(0, 10).Select(i => "R9." + i)) &&
            ops.Count(o => o == "R35") == 1, "ten bands and the preamp once each, got " + all);
        Require(ops.All(o => o == "R49" || o == "R35" || o.StartsWith("R9.")), "nothing but the curve and the link, got " + all);
        Require(device.Writes == 0 && device.Overlaps == 0, "wrote or overlapped queries");
        Require(reading.Linked == true && ReferenceEquals(reading.Sound, first.Sound), "same content keeps the Sound instance");
        Require(reading.BatteryPercent == 83 && reading.Capabilities.Battery == Support.Supported, "the known battery level is lost");
    }

    private static async Task ChangedAsync(Curve other, string what)
    {
        var (port, session, first) = await OpenAsync();
        var old = first.Sound!;
        port.Device.Snapshot = SoundProfiles.Encode(other);
        port.Device.Led = false;
        var reading = await session.ReadCurveAsync(default);
        var now = reading.Sound!;
        Require(reading.Linked == true && !ReferenceEquals(now, old) && Same(now.Eq, other), what + ": new curve");
        Require(ReferenceEquals(now.Playback, old.Playback) && now with { Eq = old.Eq } == old, what + ": only Eq is replaced");
        await RejectedAsync(session, old, port.Device, what + ": a change for the old reading");
        await session.SubmitAsync(new SetCurve(now, Make(0)), default);
        Require(Gm01Profiles.Same(port.Device.Snapshot, SoundProfiles.Encode(Make(0))), what + ": change after seeing it");
    }

    private static async Task UnreadableAsync()
    {
        var (port, session, _) = await OpenAsync();
        var band = port.Device.Snapshot.Bands[3];
        port.Device.Snapshot = port.Device.Snapshot with
        {
            Bands = port.Device.Snapshot.Bands.SetItem(3, band with { TypeCode = 4, GainDb = 0 })
        };
        var reading = await session.ReadCurveAsync(default);
        Require(reading is { Linked: true, Sound: { Eq: null, Led: true, Firmware: "1.5.3" } }, "unreadable filter leaves Eq null only");
    }

    private static async Task LinkLostAsync()
    {
        var (port, session, first) = await OpenAsync();
        port.Device.Linked = false;
        var reading = await session.ReadCurveAsync(default);
        Require(reading.Linked != true && reading.Sound?.Eq == null && (reading.Linked == false || reading.Issue != Failure.None),
            "switched off headset still reports a curve");
        await RejectedAsync(session, first.Sound!, port.Device, "a change after the link was lost");
    }

    private static async Task<(FaultChecks.Headset, LiveSession, Sound)> ScriptedAsync()
    {
        var headset = new FaultChecks.Headset();
        headset.Device.Snapshot = SoundProfiles.Encode(Make(0));
        var session = new FaultChecks.Usb(headset).Session();
        var sound = (await session.ReadAsync(default)).Sound!;
        headset.Arm();
        return (headset, session, sound);
    }

    // Every query of the curve read fails in every way. A stale or wrong curve is never confirmed.
    private static async Task FaultsAsync()
    {
        var truth = Make(-7, Peaking(1000, 6));
        var failed = new List<string>();
        async Task<(FaultChecks.Headset, LiveSession, Sound)> ArrangeAsync()
        {
            var arranged = await ScriptedAsync();
            arranged.Item1.Device.Snapshot = SoundProfiles.Encode(truth); // Another program.
            return arranged;
        }
        var (clean, first, _) = await ArrangeAsync();
        await first.ReadCurveAsync(default);
        int frames = clean.Trace.Count;
        Require(frames >= 11, "only " + frames + " queries");
        var kinds = new[] { Kind.Removed, Kind.HeadsetOff, Kind.NoReply, Kind.NoReplyForever, Kind.LateReply, Kind.Corrupt, Kind.Cancel };
        await Task.WhenAll(Enumerable.Range(1, frames).SelectMany(at => kinds.Select(async kind =>
        {
            var (headset, session, _) = await ArrangeAsync();
            headset.Arm(new Glitch(kind, at));
            string where = $"{kind} at query {at}";
            Reading? reading = null;
            try { reading = await session.ReadCurveAsync(headset.Cancel.Token).WaitAsync(TimeSpan.FromSeconds(15)); }
            catch (DeviceException) { }
            catch (OperationCanceledException) when (kind == Kind.Cancel) { }
            catch (Exception e) { lock (failed) failed.Add($"{where}: {e.GetType().Name}"); return; }
            bool honest = reading == null || (reading.Linked == true
                ? reading.Sound?.Eq == null || Same(reading.Sound.Eq, truth)
                : reading.Sound?.Eq == null);
            lock (failed)
            {
                if (!honest) failed.Add(where + ": stale curve reported as confirmed");
                if (headset.WriteFrames != 0) failed.Add(where + ": wrote");
                if (headset.Overlaps != 0) failed.Add(where + ": two queries outstanding");
            }
        })));
        Require(failed.Count == 0, $"{failed.Count} faults mishandled, first: {string.Join("; ", failed.Order().Take(3))}");
    }

    // Earlier replies arrive in front of one reply. Only the readback of a recovery steps over them.
    private static async Task LateRepliesAsync(bool recovery, int stale, Failure expected)
    {
        var target = Make(-7, Peaking(1000, 6));
        // Without a fault the first R9.4 is the readback. After a lost band write the last one is the recovery's.
        var (probe, probing, shown) = await ScriptedAsync();
        Glitch[] trigger = [];
        if (recovery)
        {
            await probing.SubmitAsync(new SetCurve(shown, target), default);
            int lost = probe.Trace.FindLastIndex(o => o.StartsWith("W9.")) + 1;
            var writes = probe.Trace.Select((o, i) => (o, i)).Where(x => x.o.StartsWith("W9.")).ToArray();
            (probe, probing, shown) = await ScriptedAsync();
            // Losing a write of a flat band changes nothing, so take the write of band 0, which carries the boost.
            lost = writes.First(x => x.o == "W9.0").i + 1;
            trigger = [new Glitch(Kind.Lost, lost)];
            probe.Arm(trigger);
        }
        try { await probing.SubmitAsync(new SetCurve(shown, target), default); }
        catch (DeviceException) when (recovery) { }
        int at = (recovery ? probe.Trace.LastIndexOf("R9.4") : probe.Trace.IndexOf("R9.4")) + 1;
        Require(at > 0, "no query of band 4");

        var (headset, session, sound) = await ScriptedAsync();
        headset.Arm(trigger);
        headset.StaleAt = at;
        headset.StaleCount = stale;
        Failure outcome = Failure.None;
        try { await session.SubmitAsync(new SetCurve(sound, target), default); }
        catch (DeviceException e) { outcome = e.Fault; }
        Require(outcome == expected, $"gave {outcome}, expected {expected}");
        var old = SoundProfiles.Encode(Make(0));
        var held = headset.Device.Snapshot;
        if (expected == Failure.Uncertain)
        {
            // The bands cannot be confirmed, so the preamp is deliberately not raised again.
            Require(held.Bands.SequenceEqual(old.Bands), "old bands not on the headset");
            Require(held.PreampDb <= old.PreampDb, "preamp above the old one");
            Require(headset.Device.States.Append(held).All(s => PeakOracle.Peak(new Curve(
                [.. s.Bands.Select(x => new Filter((Shape)x.TypeCode, x.Hertz, x.Q, x.GainDb))], s.PreampDb)) <= 1d / 256 + 1e-9),
                "peak limit exceeded");
        }
        else Require(Gm01Profiles.Same(held, old), "old curve not on the headset");
        Require(headset.Overlaps == 0, "two queries outstanding");
    }

    private static async Task OrdinaryReadAsync()
    {
        var (headset, _, _) = await ScriptedAsync();
        headset.StaleAt = 2;
        headset.StaleCount = 1;
        var reader = new Gm01Reader(headset, default, null);
        await reader.LinkedAsync();
        try { await reader.PreampAsync(); }
        catch (DeviceException e) when (e.Fault == Failure.Read) { return; }
        throw new InvalidOperationException("an ordinary read accepted a mismatched reply");
    }

    private static Task SelectAsync(Failure expected, int? index, params (uint Group, Layout Layout)[] found)
    {
        var layouts = found.Select(f => f.Layout).ToArray();
        var groups = found.Select(f => f.Group).ToArray();
        try
        {
            int picked = BatteryProbe.Select(layouts, groups);
            Require(expected == Failure.None && picked == index, $"picked {picked}, expected {expected} {index}");
        }
        catch (DeviceException e) { Require(e.Fault == expected, $"gave {e.Fault}, expected {expected}"); }
        return Task.CompletedTask;
    }

    // One of two identical receivers is addressed. The other one must never answer for it.
    private static Task AddressAsync(Failure expected, int? index, uint receiver, params (uint Group, Layout Layout)[] found)
    {
        try
        {
            int picked = BatteryProbe.Select(found.Select(f => f.Layout).ToArray(), found.Select(f => f.Group).ToArray(), receiver);
            Require(expected == Failure.None && picked == index && found[picked].Group == receiver, $"picked {picked}, expected {expected} {index}");
        }
        catch (DeviceException e) { Require(e.Fault == expected, $"gave {e.Fault}, expected {expected}"); }
        return Task.CompletedTask;
    }

    private static Task VanishedAsync()
    {
        var left = MoondropBackend.Identify([new(7, 4), new(8, 4)], node => node == 7 ? null : Guid.NewGuid());
        Require(left.Length == 1 && MoondropBackend.Node(left[0]) == 8, $"{left.Length} receivers left");
        // No device has this number, so Windows is asked about nothing real.
        if (OperatingSystem.IsWindows()) Require(HidInventory.FindContainer(uint.MaxValue) == null, "a missing node has a container");
        return Task.CompletedTask;
    }

    // Nothing tells which receiver a cabled headset belongs to.
    private static Task OneReceiverAsync()
    {
        static bool Cabled(params int[] sizes) => MoondropBackend.Cabled(sizes.Index().ToDictionary(s => (uint)s.Index, s => s.Item));
        Require(Cabled(4, 1) && Cabled(1) && !Cabled(4) && !Cabled(4, 4, 1), "wrong reason");
        return Task.CompletedTask;
    }

    private static Task LockAsync()
    {
        var alone = Gm01Reader.LockNames(7, [new(7, 4), new(9, 1)]);
        Require(alone.Contains(@"Local\Luna.GM01.0133.Telemetry"), "a lone receiver lost the lock shared with 0.3.0");
        string[] a = Gm01Reader.LockNames(7, [new(7, 4), new(8, 4)]), b = Gm01Reader.LockNames(8, [new(7, 4), new(8, 4)]);
        Require(!a.Intersect(b).Any(), "two receivers share a lock");

        // The same names with a random end, so that a running Luna is not disturbed.
        string tail = ".Test." + Guid.NewGuid().ToString("N");
        string[] Test(string[] names) => [.. names.Select(n => n + tail)];
        static bool Free(string[] names)
        {
            try { Gm01Reader.Hold(names).Dispose(); return true; }
            catch (DeviceException e) when (e.Fault == Failure.Busy) { return false; }
        }
        using (Gm01Reader.Hold(Test(alone)))
            Require(!Free(Test(a)) && Free(Test(b)), "a second receiver appeared during a query and let another query in");
        using (Gm01Reader.Hold(Test(a)))
            Require(!Free(Test(alone)) && Free(Test(b)), "the second receiver left during a query and let another query in");
        using (Gm01Reader.Hold(Test([alone[^1]])))
            Require(!Free(Test(alone)) && Free(Test([alone[0]])), "0.3.0 is querying, or a failed attempt kept a name");
        Require(Free(Test(alone)), "names were not released");
        return Task.CompletedTask;
    }

    private static Task IdentityAsync()
    {
        var id = LiveSessionChecks.Inventory.Identity;
        Require(MoondropBackend.Node(id with { InstanceId = "usb-1F" }) == 0x1F, "node");
        foreach (var bad in new[] { "fake", "usb-", "usb-xyz", "1F", "usb-123456789" })
            try { MoondropBackend.Node(id with { InstanceId = bad }); throw new InvalidOperationException("accepted " + bad); }
            catch (DeviceException e) when (e.Fault == Failure.Invalid) { }
        var container = Guid.NewGuid();
        string key = MoondropBackend.Key("m", container);
        Require(key == MoondropBackend.Key("m", container) && key != MoondropBackend.Key("m", Guid.NewGuid()) &&
            key != MoondropBackend.Key("n", container) && !key.Contains(container.ToString("N")[..8], StringComparison.OrdinalIgnoreCase), "stable key");
        return Task.CompletedTask;
    }

    private static Task ReceiversAsync((uint, int)[] found, params uint[] expected)
    {
        var kept = MoondropBackend.Receivers(found.ToDictionary(f => f.Item1, f => f.Item2)).Select(p => p.Key).Order().ToArray();
        Require(kept.SequenceEqual(expected), $"kept [{string.Join(',', kept)}], expected [{string.Join(',', expected)}]");
        return Task.CompletedTask;
    }

    internal static async Task RunAsync()
    {
        var ok = BatteryProbe.Allowed;
        var other = ok with { Page = 0xff02, Usage = 2 };
        (uint, Layout)[] dongle = [(7, other), (7, other), (7, ok), (7, other)];
        var cases = new List<(string Name, Func<Task> Run)>
        {
            ("unchanged curve", UnchangedAsync),
            ("another band", () => ChangedAsync(Make(-7, Peaking(1000, 6), Peaking(4000, -3)), "band")),
            ("another preamp only", () => ChangedAsync(Make(-9, Peaking(1000, 6)), "preamp")),
            ("unreadable filter", UnreadableAsync),
            ("link lost", LinkLostAsync),
            ("faults during the curve read", FaultsAsync),
            ("recovery steps over one late reply", () => LateRepliesAsync(true, 1, Failure.Restored)),
            ("recovery steps over two late replies", () => LateRepliesAsync(true, 2, Failure.Restored)),
            ("recovery stops at a third late reply", () => LateRepliesAsync(true, 3, Failure.Uncertain)),
            ("a late reply fails the readback, recovery still confirms", () => LateRepliesAsync(false, 1, Failure.Restored)),
            ("ordinary read rejects a mismatched reply", OrdinaryReadAsync),
            ("receiver then cable", () => SelectAsync(Failure.None, 2, [.. dongle, (9, other)])),
            ("cable then receiver", () => SelectAsync(Failure.None, 3, [(9, other), .. dongle])),
            ("cable between, allowed layout", () => SelectAsync(Failure.None, 3, (7, other), (9, ok), (7, other), (7, ok), (7, other))),
            ("two cables beside one receiver", () => SelectAsync(Failure.None, 3, [(9, other), .. dongle, (11, ok)])),
            ("one cable", () => SelectAsync(Failure.Wired, null, (9, ok))),
            ("two cables", () => SelectAsync(Failure.Wired, null, (9, other), (11, ok))),
            ("nothing", () => SelectAsync(Failure.Unsupported, null)),
            ("two receivers", () => SelectAsync(Failure.Multiple, null, [.. dongle, (8, ok), (8, other), (8, other), (8, other)])),
            ("two receivers and a cable", () => SelectAsync(Failure.Multiple, null,
                [.. dongle, (8, ok), (8, other), (8, other), (8, other), (9, other)])),
            ("collections split over two interfaces", () => SelectAsync(Failure.Unsupported, null, (7, other), (7, ok), (8, other), (8, other))),
            ("unknown receiver beside a cable", () => SelectAsync(Failure.Unsupported, null, (7, other), (7, other), (7, other), (7, other), (9, ok))),
            ("receiver beside an unknown four", () => SelectAsync(Failure.Unsupported, null, [.. dongle, (8, other), (8, other), (8, other), (8, other)])),
            ("two-collection interface beside a cable", () => SelectAsync(Failure.Unsupported, null, (7, ok), (7, other), (9, other))),
            ("first of two receivers", () => AddressAsync(Failure.None, 2, 7, [.. dongle, (8, ok), (8, other), (8, other), (8, other)])),
            ("second of two receivers", () => AddressAsync(Failure.None, 4, 8, [.. dongle, (8, ok), (8, other), (8, other), (8, other)])),
            ("receiver replaced by another", () => AddressAsync(Failure.Removed, null, 5, dongle)),
            ("nothing attached", () => AddressAsync(Failure.Removed, null, 7)),
            ("addressed cable", () => AddressAsync(Failure.Wired, null, 9, [.. dongle, (9, ok)])),
            ("addressed unknown layout", () => AddressAsync(Failure.Unsupported, null, 8, [.. dongle, (8, other), (8, other), (8, other), (8, other)])),
            ("lock names", LockAsync),
            ("instance and stable identifiers", IdentityAsync),
            ("discovery drops the cable", () => ReceiversAsync([(7, 4), (9, 1)], 7)),
            ("discovery drops the cable listed first", () => ReceiversAsync([(9, 1), (7, 4)], 7)),
            ("discovery skips a receiver that has just left", VanishedAsync),
            ("a cable explains a lost link only beside one receiver", OneReceiverAsync),
            ("discovery keeps a lone cable", () => ReceiversAsync([(9, 1)], 9)),
            ("discovery keeps a lone receiver", () => ReceiversAsync([(7, 4)], 7)),
            ("discovery keeps both receivers", () => ReceiversAsync([(7, 4), (8, 4), (9, 1)], 7, 8)),
            ("discovery of nothing", () => ReceiversAsync([]))
        };
        // Side by side: the recovery cases wait for the real write pacing.
        var failed = (await Task.WhenAll(cases.Select(c => Task.Run(async () =>
        {
            try { await c.Run(); return null; }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Console.WriteLine($"FAIL: curve: {c.Name} -> {e.GetType().Name}: {e.Message.Split('\n')[0]}");
                return c.Name;
            }
        })))).OfType<string>().ToList();
        if (failed.Count > 0)
            throw new InvalidOperationException($"{failed.Count} curve checks failed, first: {failed[0]}");
        Console.WriteLine($"Curve re-read, late replies and receiver selection: {cases.Count} cases passed.");
    }
}
