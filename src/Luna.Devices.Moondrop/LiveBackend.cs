using Luna.Core;

namespace Luna.Devices.Moondrop;

// The receiver identity is retained only for this connection. Each operation opens one
// bounded transaction and must match the same receiver before querying or modifying it.
public sealed class LiveBackend : ISoundBackend
{
    private readonly MoondropBackend inventory = new();

    public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token) => inventory.DiscoverAsync(token);

    public async Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token)
    {
        await using var check = await inventory.OpenAsync(device, token).ConfigureAwait(false);
        await check.ReadAsync(token).ConfigureAwait(false);
        return new LiveSession(new Receiver(MoondropBackend.Node(device)), device, inventory, MoondropBackend.CabledAsync);
    }
}

internal interface IReceiver
{
    Task<T> UseAsync<T>(Func<Stream, Guid, CancellationToken, Task<T>> action, CancellationToken ct);
    Task<WindowsLevels?> AudioAsync(CancellationToken ct);
}

internal sealed class Receiver(uint node) : IReceiver
{
    public Task<T> UseAsync<T>(Func<Stream, Guid, CancellationToken, Task<T>> action, CancellationToken ct)
        => Gm01Reader.WithReceiverAsync(action, ct, null, node);

    public async Task<WindowsLevels?> AudioAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return await WindowsAudio.ReadAsync(ct, node).WaitAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false); }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException)) { return null; }
    }
}

public static class SoundProfiles
{
    internal static DspSnapshot Encode(Curve curve) => Gm01Profiles.Normalize(new(
        [.. curve.Bands.Select((b, i) => new HardwareBand(i, (int)b.Shape, b.Hertz, b.Quality, b.Gain))], curve.Preamp));

    internal static Curve Decode(DspSnapshot eq)
    {
        if (eq.Bands.Any(b => b.TypeCode is < 1 or > 3 || b.TypeCode != 2 && b.Q > 1) ||
            !Gm01Profiles.Same(eq, Gm01Profiles.Normalize(eq))) throw new DeviceException(Fault.Unsupported);
        return new([.. eq.Bands.Select(b => new Filter((Shape)b.TypeCode, b.Hertz, b.Q, b.GainDb))], eq.PreampDb);
    }

    public static Curve Normalize(Curve eq) => Decode(Encode(eq));
    public static double Peak(Curve curve) => Gm01Level.Peak(Encode(curve));
    public static double AutoPreamp(Curve curve) => Gm01Level.AutoPreamp(Encode(curve));
    public static double Loudness(Curve curve) => Gm01Level.Loudness(Encode(curve));
    public static string Export(string name, Curve curve) => Gm01Profiles.Export(name, Encode(curve));
    public static Curve Import(string json) => Decode(Gm01Profiles.Import(json).Equalizer);
}

internal sealed class LiveSession(IReceiver port, DeviceIdentity identity, IDeviceBackend inventory,
    Func<CancellationToken, Task<bool>>? cabled = null) : ISoundSession
{
    private Guid? receiver;
    private Sound? confirmed;
    private Reading? last;
    private bool closed;
    private int retry;

    private async Task VerifyAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var list = await inventory.DiscoverAsync(ct).ConfigureAwait(false);
        if (closed || !list.Contains(identity)) throw new DeviceException(Fault.Removed);
    }

    private void Bind(Guid id)
    {
        if (closed || id == Guid.Empty || receiver != null && receiver != id) throw new DeviceException(Fault.Removed);
        receiver = id;
    }

    public Task<Reading> ReadAsync(CancellationToken ct) => CaptureAsync(true, ct);
    public Task<Reading> CheckLinkAsync(CancellationToken ct) => CaptureAsync(false, ct);

    public async Task<Reading> ReadCurveAsync(CancellationToken ct)
    {
        if (closed || confirmed is not { } before || last == null) throw new DeviceException(Fault.Invalid);
        await VerifyAsync(ct);
        Curve? curve;
        try
        {
            curve = await port.UseAsync(async (io, id, token) =>
            {
                Bind(id);
                var eq = await new Gm01Reader(io, token, null).DspAsync();
                try { return SoundProfiles.Decode(eq); }
                catch (DeviceException e) when (e.Fault is Fault.Unsupported or Fault.Invalid) { return null; }
            }, ct).ConfigureAwait(false);
        }
        catch (DeviceException e) when (Unavailable(e.Fault))
        {
            confirmed = null;
            return last = new(null, new(), Sound: new(null, null, null, null, null, null, before.Playback, before.Microphone), Issue: e.Fault);
        }
        await VerifyAsync(ct);
        if (curve != before.Eq)
        {
            confirmed = before with { Eq = curve };
            last = last with { Sound = confirmed, Capabilities = Capabilities(confirmed, last.BatteryPercent.HasValue) };
        }
        return last;
    }

    private static DeviceCapabilities Capabilities(Sound sound, bool battery)
    {
        var all = DeviceCapabilities.Of(sound, sound.Firmware == Gm01Configuration.Firmware, battery ? Support.Supported : Support.Unknown);
        // Only High and Mid were ever written to a headset.
        return sound.Gain == OutputGain.Low ? all with { Gain = Support.ReadOnly } : all;
    }

    private static bool Unavailable(Fault fault) => fault is Fault.Denied or Fault.LinkLost or Fault.Busy or
        Fault.Unsupported or Fault.Timeout or Fault.Read or Fault.Wired;

    private enum Part { Battery, Firmware, Eq, Enc, Led, Prompts, Gain }

    private static List<Part> Missing(Sound sound)
    {
        var parts = new List<Part>();
        if (sound.Firmware == null) parts.Add(Part.Firmware);
        if (sound.Eq == null) parts.Add(Part.Eq);
        if (sound.Enc == null) parts.Add(Part.Enc);
        if (sound.Led == null) parts.Add(Part.Led);
        if (sound.Prompts == null) parts.Add(Part.Prompts);
        if (sound.Gain == null) parts.Add(Part.Gain);
        return parts;
    }

    private async Task<Reading> CaptureAsync(bool full, CancellationToken ct)
    {
        await VerifyAsync(ct);
        var audio = await port.AudioAsync(ct);
        static AudioLevel? Level(EndpointLevel? v) => v is { Scalar: >= 0 and <= 1 } ? new(v.Scalar, v.Muted) : null;
        var levels = new Sound(null, null, null, null, null, null, Level(audio?.Playback), Level(audio?.Microphone));
        var known = full ? null : confirmed;
        var sound = known == null ? levels : known with { Playback = levels.Playback, Microphone = levels.Microphone };
        var todo = new Queue<Part>([Part.Battery]);
        var missing = Missing(sound);
        // A headset that has just woken up answers a moment later, so the first link checks ask for everything
        // that is missing. Later ones retry one setting, a different one each time.
        if (known == null) retry = 0;
        if (known == null || missing.Count > 0 && retry++ < 3) missing.ForEach(todo.Enqueue);
        else if (missing.Count > 0) todo.Enqueue(missing[retry % missing.Count]);

        int? battery = null;
        async Task<bool> TryAsync(Gm01Reader reader, Part part, CancellationToken token)
        {
            try
            {
                switch (part)
                {
                    case Part.Battery: battery = (await reader.ControlBatteryAsync())[9]; break;
                    case Part.Firmware: sound = sound with { Firmware = await reader.FirmwareAsync() }; break;
                    case Part.Eq: sound = sound with { Eq = SoundProfiles.Decode(await reader.DspAsync()) }; break;
                    case Part.Enc: sound = sound with { Enc = (await reader.ControlAsync(QueryKind.DualMicEnc))[4] == 1 }; break;
                    case Part.Led: sound = sound with { Led = (await reader.ControlAsync(QueryKind.Led))[4] == 1 }; break;
                    case Part.Prompts:
                        var p = await reader.ControlAsync(QueryKind.Prompt);
                        sound = sound with { Prompts = new(p[4] == 1, p[5], p[6]) };
                        break;
                    case Part.Gain: sound = sound with { Gain = (OutputGain)(await reader.ControlAsync(QueryKind.Gain))[4] }; break;
                }
                return true;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
            catch (DeviceException e) when (e.Fault is Fault.Read or Fault.Timeout) { return false; }
            catch (DeviceException e) when (e.Fault is Fault.Unsupported or Fault.Invalid) { return true; }
        }

        Reading result;
        try
        {
            bool linked;
            int failures = 0;
            do
            {
                linked = await port.UseAsync(async (io, id, token) =>
                {
                    Bind(id);
                    var reader = new Gm01Reader(io, token, null);
                    if (!await reader.LinkedAsync()) return false;
                    while (todo.TryDequeue(out var part))
                    {
                        if (await TryAsync(reader, part, token)) continue;
                        // A late reply could answer the next query. Continue on a fresh, flushed handle.
                        failures++;
                        return true;
                    }
                    return await reader.LinkedAsync();
                }, ct).ConfigureAwait(false);
            }
            while (linked && todo.Count > 0 && failures < 3);
            result = linked
                ? new(true, Capabilities(sound, battery.HasValue), battery, Sound: sound == known ? known : sound)
                // On a cable the headset leaves the radio link.
                : cabled != null && await cabled(ct).ConfigureAwait(false)
                ? new(null, new(), Sound: levels, Issue: Fault.Wired)
                : new(false, new(), Sound: levels);
        }
        catch (DeviceException e) when (Unavailable(e.Fault))
        {
            result = new(null, new(), Sound: levels, Issue: e.Fault);
        }
        await VerifyAsync(ct);
        confirmed = result.Linked == true ? result.Sound : null;
        last = result;
        return result;
    }

    public async Task<Reading> SubmitAsync(Change change, CancellationToken ct)
    {
        if (closed || confirmed is not { Firmware: Gm01Configuration.Firmware } before || !ReferenceEquals(change.Expected, before) || receiver == null)
            throw new DeviceException(Fault.Invalid);
        await VerifyAsync(ct);
        bool attempted = false;
        async Task<UpdateResult> WriteAsync(Stream io, Guid id, CancellationToken token)
        {
            Bind(id);
            // Configuration checks the link, firmware and the expected preamp or setting on this same handle.
            // It throws only before the first write, later failures become a result.
            var outcome = await ConfigureAsync(io, token).ConfigureAwait(false);
            attempted = true;
            return outcome;
        }

        Task<UpdateResult> ConfigureAsync(Stream io, CancellationToken token) => change switch
        {
            SetCurve c when before.Eq != null => Gm01Configuration.ReplaceCoreAsync(io,
                SoundProfiles.Encode(before.Eq), SoundProfiles.Encode(c.Value), token),
            SetEnc c when before.Enc.HasValue => Gm01Configuration.SwitchCoreAsync(io,
                Gm01Switch.DualMicEnc, before.Enc, c.Value, false, token),
            SetLed c when before.Led.HasValue => Gm01Configuration.SwitchCoreAsync(io,
                Gm01Switch.Indicator, before.Led, c.Value, false, token),
            SetVoice c when before.Prompts is { } v => Gm01Configuration.FeatureAsync(io, QueryKind.Prompt,
                [(byte)(v.Enabled ? 1 : 0), v.Level, v.VoiceId], (byte)(c.Value ? 1 : 0), false, token),
            SetGain c when before.Gain is OutputGain.High or OutputGain.Mid && c.Value is OutputGain.High or OutputGain.Mid =>
                Gm01Configuration.FeatureAsync(io, QueryKind.Gain, [(byte)before.Gain.Value], (byte)c.Value, false, token),
            _ => throw new DeviceException(Fault.Unsupported)
        };

        // From here on the old values are only a guess until the outcome is known.
        confirmed = null;
        UpdateResult result;
        try { result = await port.UseAsync(WriteAsync, ct).ConfigureAwait(false); }
        catch (DeviceException) when (attempted) { throw new DeviceException(Fault.Uncertain); }
        if (result == UpdateResult.Restored) throw new DeviceException(Fault.Restored);
        if (result is not (UpdateResult.Applied or UpdateResult.Unchanged)) throw new DeviceException(Fault.Uncertain);
        try { await VerifyAsync(ct).ConfigureAwait(false); }
        catch (DeviceException) { throw new DeviceException(Fault.Uncertain); }
        // The configuration has just read the new value back. The other settings were not touched.
        confirmed = change switch
        {
            SetCurve c => before with { Eq = SoundProfiles.Normalize(c.Value) },
            SetEnc c => before with { Enc = c.Value },
            SetLed c => before with { Led = c.Value },
            SetVoice c => before with { Prompts = before.Prompts! with { Enabled = c.Value } },
            SetGain c => before with { Gain = c.Value },
            _ => throw new DeviceException(Fault.Unsupported)
        };
        return last = last! with { Sound = confirmed, Capabilities = Capabilities(confirmed, last.BatteryPercent.HasValue) };
    }

    public Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token) => throw new DeviceException(Fault.Unsupported);
    public ValueTask DisposeAsync() { closed = true; confirmed = null; return ValueTask.CompletedTask; }
}
