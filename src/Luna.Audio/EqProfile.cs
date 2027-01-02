using System.Collections.Immutable;
using Luna.Core;

namespace Luna.Audio;

/// <summary>An equalizer setting as the user or a file states it. No device limits apply, filters can be switched off.
/// <see cref="EqFit"/> turns it into the <see cref="Curve"/> that a device can hold.</summary>
/// <param name="AutoPreamp">The preamp follows the curve. A wish of the user, PreampDb is the value in use.</param>
public sealed record EqProfile(ImmutableArray<EqBand> Bands, double PreampDb, bool AutoPreamp = false)
{
    public static EqProfile From(Curve curve) => new([.. curve.Bands.Select(b => b.Shape switch
    {
        Shape.LowShelf => new EqBand(FilterType.LowShelf, b.Hertz, b.Gain, ShelfQ: b.Quality),
        Shape.HighShelf => new EqBand(FilterType.HighShelf, b.Hertz, b.Gain, ShelfQ: b.Quality),
        _ => new EqBand(FilterType.Peak, b.Hertz, b.Gain, b.Quality)
    })], curve.Preamp);

    public static EqProfile From(ApoDocument file) => new([.. file.Filters.Select(f => new EqBand(f.Kind switch
    {
        ApoKind.Peak => FilterType.Peak,
        ApoKind.LowShelf => FilterType.LowShelf,
        ApoKind.HighShelf => FilterType.HighShelf,
        ApoKind.LowPass => FilterType.LowPass,
        ApoKind.HighPass => FilterType.HighPass,
        ApoKind.BandPass => FilterType.BandPass,
        _ => FilterType.Notch
    }, f.Hertz, f.Gain, Shelf(f) ? null : f.Quality, f.Slope, f.Enabled, Shelf(f) ? f.Quality : null))], file.Preamp);

    private static bool Shelf(ApoFilter f) => f.Kind is ApoKind.LowShelf or ApoKind.HighShelf;

    /// <summary>For export with everything the profile holds. Automatic preamp is written as its value.</summary>
    public ApoDocument ToApo() => new([.. Bands.Select(b => new ApoFilter(b.Type switch
    {
        FilterType.Peak => ApoKind.Peak,
        FilterType.LowShelf => ApoKind.LowShelf,
        FilterType.HighShelf => ApoKind.HighShelf,
        FilterType.LowPass => ApoKind.LowPass,
        FilterType.HighPass => ApoKind.HighPass,
        FilterType.BandPass => ApoKind.BandPass,
        _ => ApoKind.Notch
    }, b.Hz, b.GainDb, b.Q ?? b.ShelfQ, b.ShelfSlope, b.Enabled))], PreampDb, []);

    /// <summary>The response of these values, or null if the math cannot take one of them.</summary>
    public Equalizer? Response(int sampleRate) =>
        Bands.Length <= Equalizer.MaxBands && Math.Abs(PreampDb) <= Equalizer.MaxPreampDb && Bands.All(b => Biquad.Accepts(b, sampleRate))
            ? new(new("Profile", "none", sampleRate, PreampDb, Bands)) : null;

    // ImmutableArray compares by reference.
    public bool Equals(EqProfile? other) => other != null && PreampDb == other.PreampDb && AutoPreamp == other.AutoPreamp &&
        Bands.AsSpan().SequenceEqual(other.Bands.AsSpan());
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(PreampDb);
        foreach (var band in Bands) hash.Add(band);
        return hash.ToHashCode();
    }
}
