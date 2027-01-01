using System.Collections.Immutable;

namespace Luna.Core;

public enum Shape { LowShelf = 1, Peak, HighShelf }
public readonly record struct Filter(Shape Shape, int Hertz, double Quality, double Gain)
{
    /// <summary>Whether a headset band can hold these values.</summary>
    public bool Fits() => Enum.IsDefined(Shape) && Hertz is >= 20 and <= 20000 && Gain is >= -18 and <= 12 &&
        Quality >= .1 && Quality <= (Shape == Shape.Peak ? 10 : 1);
}
public sealed record Curve(ImmutableArray<Filter> Bands, double Preamp)
{
    public bool Fits() => Bands is { IsDefault: false, Length: 10 } && Bands.All(b => b.Fits()) && Preamp is >= -96 and <= 0;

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
    AudioLevel? Playback = null, AudioLevel? Microphone = null)
{
    public bool Editable => Firmware == "1.5.3";
}
public abstract record Change(Sound Expected);
public sealed record SetCurve(Sound Source, Curve Value) : Change(Source);
public sealed record SetEnc(Sound Source, bool Value) : Change(Source);
public sealed record SetLed(Sound Source, bool Value) : Change(Source);
public sealed record SetVoice(Sound Source, bool Value) : Change(Source);
public sealed record SetGain(Sound Source, OutputGain Value) : Change(Source);

public interface ISoundBackend : IDeviceBackend { }

public interface ISoundSession : IDeviceSession
{
    Task<Reading> CheckLinkAsync(CancellationToken token);
    /// <summary>Reads only the EQ again. An unchanged curve keeps the confirmed Sound instance.</summary>
    Task<Reading> ReadCurveAsync(CancellationToken token);
    Task<Reading> SubmitAsync(Change change, CancellationToken token);
}
