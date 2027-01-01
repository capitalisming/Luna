using Luna.Core;
using Luna.Devices.Moondrop;

// LiveSession over in-memory streams only. Nothing here can reach a receiver.
internal static class LiveSessionChecks
{
    internal sealed class Port : IReceiver
    {
        internal readonly ConfigurationChecks.Device Device = new();
        internal Guid Id = Guid.NewGuid();

        internal WindowsLevels Levels = new(new(0.5f, false, 2), new(0.25f, true, 1));

        internal Fault Refusal; // The receiver cannot be opened.

        public Task<T> UseAsync<T>(Func<Stream, Guid, CancellationToken, Task<T>> action, CancellationToken ct)
        {
            if (Refusal != Fault.None) throw new DeviceException(Refusal);
            Device.LateReplyPossible = false; // Every call is a fresh, flushed handle.
            return action(Device, Id, ct);
        }

        public Task<WindowsLevels?> AudioAsync(CancellationToken ct) => Task.FromResult<WindowsLevels?>(Levels);
    }

    internal sealed class Inventory : IDeviceBackend
    {
        internal static readonly DeviceIdentity Identity = new(1, 1, "test", "test", "model", "fake", Transport.UsbHid, 4);

        internal Func<bool> Present = () => true;

        public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DeviceIdentity>>(Present() ? [Identity] : []);

        public Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token) =>
            throw new InvalidOperationException("The live session must not reopen discovery.");
    }

    private static void Require(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("Live session: " + what);
    }

    private static async Task Reject(Func<Task> operation, Fault expected, string what)
    {
        try { await operation(); }
        catch (DeviceException e) when (e.Fault == expected) { return; }
        catch (DeviceException e) { throw new InvalidOperationException($"Live session: {what} gave {e.Fault}"); }
        throw new InvalidOperationException($"Live session: {what} was accepted");
    }

    private static bool Same(Curve a, Curve b) => a.Preamp == b.Preamp && a.Bands.SequenceEqual(b.Bands);

    private static Curve Gain(Curve curve, int band, double gain) =>
        curve with { Bands = curve.Bands.SetItem(band, curve.Bands[band] with { Gain = gain }) };

    private static async Task<(Port, LiveSession, Sound)> OpenAsync()
    {
        var port = new Port();
        var session = new LiveSession(port, Inventory.Identity, new Inventory());
        var reading = await session.ReadAsync(default);
        Require(reading.Sound != null, "first read");
        return (port, session, reading.Sound!);
    }

    private static async Task RegressionsAsync()
    {
        // Windows volume and mute change without any headset setting changing.
        var (port, session, sound) = await OpenAsync();
        port.Levels = new(new(0.8f, true, 2), new(0.1f, false, 1));
        var louder = (await session.CheckLinkAsync(default)).Sound!;
        Require(louder.Playback == new AudioLevel(0.8f, true) && louder.Microphone == new AudioLevel(0.1f, false),
            "link check reports new Windows levels");
        Require(louder with { Playback = sound.Playback, Microphone = sound.Microphone } == sound,
            "new Windows levels keep the headset values");
        Require(ReferenceEquals(louder, (await session.CheckLinkAsync(default)).Sound), "unchanged levels keep the instance");

        // A setting that failed during the first read is filled in later.
        port = new Port();
        session = new LiveSession(port, Inventory.Identity, new Inventory());
        port.Device.Garbled.Add((byte)QueryKind.DualMicEnc);
        var partial = (await session.ReadAsync(default)).Sound;
        Require(partial is { Enc: null, Firmware: "1.5.3", Eq: not null, Led: true, Gain: OutputGain.High } &&
            partial.Prompts == new Voice(true, 100, 0), "one failed setting does not hide the others");
        var retried = await session.CheckLinkAsync(default);
        Require(retried is { Linked: true, Sound.Enc: null }, "setting stays unknown while the device fails");
        Require(port.Device.QueriesAfterFailure == 0, "queried a handle after a failed reply");
        port.Device.Garbled.Clear();
        Sound? filled = null;
        for (int i = 0; i < 3 && filled?.Enc == null; i++) filled = (await session.CheckLinkAsync(default)).Sound;
        Require(filled is { Enc: false, Firmware: "1.5.3", Eq: not null, Led: true }, "failed setting is read later");
        Require(port.Device.Writes == 0, "reading wrote to the headset");

        (port, session, sound) = await OpenAsync();
        port.Device.Linked = false;
        await Reject(() => session.SubmitAsync(new SetLed(sound, false), default), Fault.LinkLost, "change with the headset off");
        Require(port.Device.Writes == 0, "switched off headset was written");

        port = new Port();
        var written = port.Device;
        session = new LiveSession(port, Inventory.Identity, new Inventory { Present = () => written.Writes == 0 });
        sound = (await session.ReadAsync(default)).Sound!;
        await Reject(() => session.SubmitAsync(new SetLed(sound, false), default), Fault.Uncertain, "receiver lost after the write");
        Require(written.Writes == 1 && !written.Led, "write before the receiver was lost");
    }

    private static async Task WiredAsync()
    {
        var port = new Port { Refusal = Fault.Wired };
        await using var session = new LiveSession(port, Inventory.Identity, new Inventory());
        var reading = await session.ReadAsync(default);
        Require(reading is { Linked: null, Issue: Fault.Wired }, $"cable connection read as {reading.Linked}, {reading.Issue}");
        Require(port.Device.Log.Count == 0, "cable connection was queried");
    }

    internal static async Task RunAsync()
    {
        await WiredAsync();
        var (port, session, sound) = await OpenAsync();
        var flat = SoundProfiles.Decode(ProfileTrial.Flat);
        Require(sound.Firmware == "1.5.3" && sound.Eq != null && Same(sound.Eq, flat), "firmware and EQ");
        Require(sound is { Enc: false, Led: true, Gain: OutputGain.High } && sound.Prompts == new Voice(true, 100, 0), "controls");
        Require(sound.Playback == new AudioLevel(0.5f, false) && sound.Microphone == new AudioLevel(0.25f, true), "Windows levels");
        var checkedLink = await session.CheckLinkAsync(default);
        Require(checkedLink is { Linked: true, BatteryPercent: 83, Capabilities.Battery: Support.Supported }, "battery");
        Require(ReferenceEquals(sound, checkedLink.Sound) && port.Device.Writes == 0, "link check keeps the sound instance");

        // Each accepted change is confirmed by a new read of the headset.
        var cut = Gain(sound.Eq!, 4, -2);
        var after = (await session.SubmitAsync(new SetCurve(sound, cut), default)).Sound!;
        Require(!ReferenceEquals(after, sound) && Same(after.Eq!, cut) && port.Device.Snapshot.Bands[4].GainDb == -2, "set curve");
        after = (await session.SubmitAsync(new SetEnc(after, true), default)).Sound!;
        Require(after.Enc == true && port.Device.Enc, "set ENC");
        after = (await session.SubmitAsync(new SetLed(after, false), default)).Sound!;
        Require(after.Led == false && !port.Device.Led, "set LED");
        after = (await session.SubmitAsync(new SetVoice(after, false), default)).Sound!;
        Require(after.Prompts == new Voice(false, 100, 0) && port.Device.Prompt == 0, "set voice");
        after = (await session.SubmitAsync(new SetGain(after, OutputGain.Mid), default)).Sound!;
        Require(after.Gain == OutputGain.Mid && port.Device.Gain == 1, "set gain");

        int writes = port.Device.Writes;
        await Reject(() => session.SubmitAsync(new SetGain(after, OutputGain.Low), default), Fault.Unsupported, "low gain");
        await Reject(() => session.SubmitAsync(new SetCurve(after, Gain(after.Eq!, 4, 2)), default), Fault.Invalid, "boost without headroom");
        Require(port.Device.Writes == writes, "rejected changes wrote to the headset");

        (port, session, sound) = await OpenAsync();
        port.Id = Guid.NewGuid();
        await Reject(() => session.SubmitAsync(new SetEnc(sound, true), default), Fault.Removed, "submit to another receiver");
        await Reject(() => session.CheckLinkAsync(default), Fault.Removed, "check of another receiver");
        Require(port.Device.Writes == 0, "another receiver was written");

        (port, session, sound) = await OpenAsync();
        port.Device.FailAt = 1;
        await Reject(() => session.SubmitAsync(new SetLed(sound, false), default), Fault.Restored, "failed LED write");
        Require(port.Device.Led, "LED not restored");

        (port, session, sound) = await OpenAsync();
        port.Device.FailAt = 2;
        await Reject(() => session.SubmitAsync(new SetCurve(sound, Gain(Gain(sound.Eq!, 2, -1), 4, -2)), default),
            Fault.Restored, "failed curve write");
        Require(Gm01Profiles.Same(port.Device.Snapshot, ProfileTrial.Flat), "EQ not restored");

        (port, session, _) = await OpenAsync();
        port.Device.Linked = false;
        var lost = await session.CheckLinkAsync(default);
        Require(lost is { Linked: false, BatteryPercent: null } && lost.Sound?.Eq == null, "link off");

        var curve = Gain(new Curve(flat.Bands, -3), 6, 2.5);
        var imported = SoundProfiles.Import(SoundProfiles.Export("Test", curve));
        Require(Same(imported, SoundProfiles.Normalize(curve)) && Same(imported, curve), "profile round trip");
        string json = SoundProfiles.Export("Test", curve);
        foreach (var broken in new[] { "", "{", json.Replace("gm01-pro", "other"), json[..(json.Length / 2)] })
            await Reject(() => { SoundProfiles.Import(broken); return Task.CompletedTask; }, Fault.Invalid, "broken profile");

        await RegressionsAsync();
        await CableChecks.RunAsync();
        Console.WriteLine("Live session read, link check, changes, guards, restore and profiles passed.");
    }
}
