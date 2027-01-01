using System.Collections.Immutable;

namespace Luna.Core;

public enum Shape { LowShelf = 1, Peak, HighShelf }
public readonly record struct Filter(Shape Shape, int Hertz, double Quality, double Gain)
{
    /// <summary>Whether a headset band can hold these values.</summary>
    public bool Fits() => EqualizerLimits.TenBand.Fits(this);
}
/// <summary>What the equalizer of a model can hold.</summary>
public sealed record EqualizerLimits(int Bands, ImmutableArray<Shape> Shapes, int MinHertz, int MaxHertz,
    double MinGain, double MaxGain, double MinQuality, double MaxQuality, double MaxShelfQuality, double MinPreamp, double MaxPreamp)
{
    /// <summary>The GM01 Pro, and the format of curves saved by Luna up to schema 4.</summary>
    public static EqualizerLimits TenBand { get; } =
        new(10, [Shape.LowShelf, Shape.Peak, Shape.HighShelf], 20, 20000, -18, 12, .1, 10, 1, -96, 0);

    public bool Fits(Filter band) => Shapes.Contains(band.Shape) && band.Hertz >= MinHertz && band.Hertz <= MaxHertz &&
        band.Gain >= MinGain && band.Gain <= MaxGain && band.Quality >= MinQuality &&
        band.Quality <= (band.Shape == Shape.Peak ? MaxQuality : MaxShelfQuality);
    public bool Fits(Curve curve) => !curve.Bands.IsDefault && curve.Bands.Length == Bands && curve.Bands.All(Fits) &&
        curve.Preamp >= MinPreamp && curve.Preamp <= MaxPreamp;
}
public sealed record Curve(ImmutableArray<Filter> Bands, double Preamp)
{
    public bool Fits() => EqualizerLimits.TenBand.Fits(this);

    // ImmutableArray compares by reference, a second reading of the same curve has to be equal.
    public bool Equals(Curve? other) => other != null && Preamp == other.Preamp && Bands.AsSpan().SequenceEqual(other.Bands.AsSpan());
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Preamp);
        foreach (var band in Bands) hash.Add(band);
        return hash.ToHashCode();
    }
}
public enum OutputGain { High, Mid, Low }
public sealed record Voice(bool Enabled, byte Level, byte VoiceId);
public sealed record AudioLevel(float Scalar, bool Muted);
public sealed record Sound(string? Firmware, Curve? Eq, bool? Enc, bool? Led, Voice? Prompts, OutputGain? Gain,
    AudioLevel? Playback = null, AudioLevel? Microphone = null);
public abstract record Change(Sound Expected)
{
    /// <summary>The connection that confirmed Expected. Another device can hold exactly the same settings.</summary>
    public DeviceTarget? Target { get; init; }
    /// <summary>Whether these capabilities allow the change. Only Supported does.</summary>
    public abstract Support In(DeviceCapabilities capabilities);
}
public sealed record SetCurve(Sound Source, Curve Value) : Change(Source)
{
    public override Support In(DeviceCapabilities capabilities) => capabilities.Equalizer;
}
public sealed record SetEnc(Sound Source, bool Value) : Change(Source)
{
    public override Support In(DeviceCapabilities capabilities) => capabilities.NoiseReduction;
}
public sealed record SetLed(Sound Source, bool Value) : Change(Source)
{
    public override Support In(DeviceCapabilities capabilities) => capabilities.Indicator;
}
public sealed record SetVoice(Sound Source, bool Value) : Change(Source)
{
    public override Support In(DeviceCapabilities capabilities) => capabilities.Prompts;
}
public sealed record SetGain(Sound Source, OutputGain Value) : Change(Source)
{
    public override Support In(DeviceCapabilities capabilities) => capabilities.Gain;
}

public interface ISoundBackend : IDeviceBackend { }

public interface ISoundSession : IDeviceSession
{
    Task<Reading> CheckLinkAsync(CancellationToken token);
    /// <summary>Reads only the EQ again. An unchanged curve keeps the confirmed Sound instance.</summary>
    Task<Reading> ReadCurveAsync(CancellationToken token);
    Task<Reading> SubmitAsync(Change change, CancellationToken token);
}
