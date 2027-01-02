using Luna.Core;
using Luna.Devices.Moondrop;

// Unsupported and half-readable devices, over in-memory streams only.
internal static class UnsupportedDeviceChecks
{
    private static void Require(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    private static async Task<(LiveSessionChecks.Port, LiveSession)> OpenAsync(Action<ConfigurationChecks.Device> setup)
    {
        var port = new LiveSessionChecks.Port();
        setup(port.Device);
        await Task.Yield();
        return (port, new LiveSession(port, LiveSessionChecks.Inventory.Identity, new LiveSessionChecks.Inventory()));
    }

    // One change of every kind, each different from the fake's current value.
    private static Change[] Changes(Sound sound)
    {
        var curve = SoundProfiles.Decode(ProfileTrial.Flat);
        curve = curve with { Bands = curve.Bands.SetItem(4, curve.Bands[4] with { Gain = -2 }) };
        return [new SetCurve(sound, curve), new SetEnc(sound, true), new SetLed(sound, false),
            new SetVoice(sound, false), new SetGain(sound, OutputGain.Mid)];
    }

    private static async Task RefusesAllAsync(LiveSession session, Sound sound)
    {
        foreach (var change in Changes(sound))
        {
            try { await session.SubmitAsync(change, default); }
            catch (DeviceException) { continue; }
            throw new InvalidOperationException($"{change.GetType().Name} was accepted");
        }
    }

    private static async Task FirmwareAsync(string firmware, bool wellFormed)
    {
        var (port, session) = await OpenAsync(d => d.Firmware = firmware);
        var reading = await session.ReadAsync(default);
        var sound = reading.Sound;
        Require(reading is { Linked: true, BatteryPercent: 83 } && sound is { Eq: not null, Enc: false, Led: true,
            Prompts: not null, Gain: OutputGain.High } && reading.Capabilities is { Equalizer: Support.Restricted, NoiseReduction: Support.Restricted,
            Indicator: Support.Restricted, Prompts: Support.Restricted, Gain: Support.Restricted }, "not readable or editable");
        Require(sound!.Firmware == (wellFormed ? firmware : null), $"shown as '{sound.Firmware}'");
        await RefusesAllAsync(session, sound);
        Require(port.Device.Writes == 0, $"{port.Device.Writes} writes");
    }

    // The firmware is read again on the writing handle, so a confirmed 1.5.3 reading is not enough.
    private static async Task FirmwareChangedAsync()
    {
        var (port, session) = await OpenAsync(_ => { });
        var sound = (await session.ReadAsync(default)).Sound!;
        foreach (string firmware in new[] { "1.5.4", "" })
        {
            port.Device.Firmware = firmware;
            port.Device.LateReplyPossible = false;
            await RefusesAllAsync(session, sound);
            Require(port.Device.Writes == 0, $"{port.Device.Writes} writes after firmware became '{firmware}'");
        }
    }

    // Control: the refusals above are not caused by the changes themselves.
    private static async Task VerifiedFirmwareAcceptsAsync()
    {
        var (port, session) = await OpenAsync(_ => { });
        var sound = (await session.ReadAsync(default)).Sound!;
        for (int i = 0; i < Changes(sound).Length; i++)
        {
            int writes = port.Device.Writes;
            sound = (await session.SubmitAsync(Changes(sound)[i], default)).Sound!;
            Require(port.Device.Writes > writes, $"change {i} wrote nothing");
        }
    }

    private static async Task MalformedAsync(byte command)
    {
        var (port, session) = await OpenAsync(d => d.Garbled.Add(command));
        var reading = await session.ReadAsync(default);
        var kind = (QueryKind)command;
        var s = reading.Sound!;
        Require(reading.Linked == true && reading.BatteryPercent == (kind == QueryKind.Battery ? null : 83), "battery");
        Require((s.Firmware == null) == (kind == QueryKind.Firmware), "firmware");
        Require((s.Eq == null) == (kind is QueryKind.Band or QueryKind.Preamp), "EQ");
        Require((s.Enc == null) == (kind == QueryKind.DualMicEnc), "ENC");
        Require((s.Led == null) == (kind == QueryKind.Led), "LED");
        Require((s.Prompts == null) == (kind == QueryKind.Prompt), "prompts");
        Require((s.Gain == null) == (kind == QueryKind.Gain), "gain");
        Require(port.Device.Writes == 0 && port.Device.QueriesAfterFailure == 0, "wrote or reused a failed handle");
    }

    private static async Task FilterAsync(int type, double? quality)
    {
        var (port, session) = await OpenAsync(d =>
        {
            var band = d.Snapshot.Bands[3];
            d.Snapshot = d.Snapshot with
            {
                Bands = d.Snapshot.Bands.SetItem(3, band with { TypeCode = type, Q = quality ?? band.Q })
            };
        });
        var reading = await session.ReadAsync(default);
        var sound = reading.Sound!;
        Require(sound.Eq == null, "an EQ is shown");
        Require(reading.BatteryPercent == 83 && sound is { Firmware: "1.5.3", Enc: false, Led: true,
            Prompts: not null, Gain: OutputGain.High }, "other settings are lost");
        try { await session.SubmitAsync(Changes(sound)[0], default); throw new InvalidOperationException("EQ write accepted"); }
        catch (DeviceException) { }
        Require(port.Device.Writes == 0, $"{port.Device.Writes} writes");
    }

    private static async Task BatteryAsync(byte level)
    {
        var (port, session) = await OpenAsync(d => d.Battery = level);
        var reading = await session.ReadAsync(default);
        var expected = level <= 100 ? (int?)level : null;
        Require(reading.Linked == true && reading.BatteryPercent == expected &&
            (reading.Capabilities.Battery == Support.Supported) == expected.HasValue, $"shown as {reading.BatteryPercent}");
        Require(reading.Sound is { Firmware: "1.5.3", Eq: not null, Gain: not null }, "other settings are lost");
        var checkedLink = await session.CheckLinkAsync(default);
        Require(checkedLink.BatteryPercent == expected && port.Device.Writes == 0, "link check");
    }

    internal static async Task RunAsync()
    {
        var cases = new List<(string Name, Task Run)>();
        foreach (string firmware in new[] { "1.5.2", "1.4.9", "0.9", "1.5.4", "1.6.0", "2.0.0", "1.5.30", "1.5.3.1", "01.5.3" })
            cases.Add(($"firmware '{firmware}' is read only", FirmwareAsync(firmware, true)));
        foreach (string firmware in new[] { "", "1.5.x", "v1.5.3", "1..3", "1.5.3 ", "1.5.3-beta" })
            cases.Add(($"malformed firmware '{firmware}' is read only", FirmwareAsync(firmware, false)));
        cases.Add(("firmware 1.5.3 accepts the same changes", VerifiedFirmwareAcceptsAsync()));
        cases.Add(("firmware changed since the last read", FirmwareChangedAsync()));
        foreach (var kind in new[] { QueryKind.Battery, QueryKind.Firmware, QueryKind.Band, QueryKind.Preamp,
            QueryKind.DualMicEnc, QueryKind.Led, QueryKind.Prompt, QueryKind.Gain })
            cases.Add(($"malformed {kind} reply hides only that setting", MalformedAsync((byte)kind)));
        foreach (int type in new[] { 0, 4, 5, 6, 255 })
            cases.Add(($"filter type {type} leaves the EQ unavailable", FilterAsync(type, null)));
        cases.Add(("steep shelf leaves the EQ unavailable", FilterAsync(1, 2)));
        foreach (byte level in new byte[] { 0, 100, 101, 255 })
            cases.Add(($"battery reply {level}", BatteryAsync(level)));

        var failed = new List<string>();
        foreach (var (name, run) in cases)
        {
            try { await run; }
            catch (Exception e)
            {
                failed.Add(name);
                Console.WriteLine($"FAIL: unsupported device: {name} -> {e.GetType().Name}: {e.Message.Split('\n')[0]}");
            }
        }
        if (failed.Count > 0)
            throw new InvalidOperationException($"{failed.Count} unsupported device checks failed, first: {failed[0]}");
        Console.WriteLine($"Unsupported devices: {cases.Count} firmware, reply, filter and battery cases passed.");
    }
}
