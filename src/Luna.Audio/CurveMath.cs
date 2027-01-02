using System.Collections.Immutable;
using Luna.Core;

namespace Luna.Audio;

/// <summary>How a device may read the Q of a shelf. Files mean the ordinary Q. What the GM01 Pro does is not known.</summary>
public enum ShelfReading { Q, Slope }

/// <summary>A calculated level, never a measured one. It concerns steady tones: a passing sound can still clip below 0 dB,
/// and a device may have headroom of its own.</summary>
/// <param name="PeakDb">Highest level including the preamp.</param>
/// <param name="SampleRate">The assumed rate that gives this peak.</param>
/// <param name="SuggestedPreampDb">Only a suggestion, nothing applies it by itself.</param>
/// <param name="Enough">Whether the device can hold a preamp that low.</param>
public sealed record HeadroomReport(double PeakDb, double PeakHz, int SampleRate, ShelfReading Reading, double SuggestedPreampDb, bool Enough)
{
    public double HeadroomDb => -PeakDb;
    /// <summary>Above 0 dB by more than one step of 1/256 dB, the limit of Luna's write guard.</summary>
    public bool Risk => PeakDb > 1d / 256;
}

/// <summary>Two responses over the same frequencies. DifferenceDb is B minus A.</summary>
public sealed record ComparedResponse(double[] Hz, double[] A, double[] B, double[] DifferenceDb);

public static class CurveMath
{
    /// <summary>The rates a headset is likely to work at. An assumption, no device has disclosed its rate.</summary>
    public static ImmutableArray<int> AssumedRates { get; } = [44100, 48000, 96000];

    public static Equalizer Response(Curve curve, int sampleRate, ShelfReading reading) =>
        new(new("Curve", "none", sampleRate, curve.Preamp, [.. curve.Bands.Select(b => Band(b, reading))]));

    private static EqBand Band(Filter b, ShelfReading reading)
    {
        if (b.Shape == Shape.Peak) return new(FilterType.Peak, b.Hertz, b.Gain, b.Quality);
        var type = b.Shape == Shape.LowShelf ? FilterType.LowShelf : FilterType.HighShelf;
        return reading == ShelfReading.Q ? new(type, b.Hertz, b.Gain, ShelfQ: b.Quality) : new(type, b.Hertz, b.Gain, ShelfSlope: b.Quality);
    }

    /// <summary>The readings that make a difference for this curve.</summary>
    internal static ShelfReading[] Readings(Curve curve) =>
        curve.Bands.Any(b => b.Shape != Shape.Peak && b.Gain != 0) ? [ShelfReading.Q, ShelfReading.Slope] : [ShelfReading.Q];

    /// <summary>The worst case over the assumed rates and both readings of a shelf. Takes milliseconds: call it after an
    /// edit, not on every step of a drag.</summary>
    /// <param name="marginDb">Left below 0 dB. Never more than the boost itself, so that a small one costs little level.</param>
    public static HeadroomReport Headroom(Curve curve, EqualizerLimits limits, EqSteps steps, double marginDb = 1)
    {
        if (marginDb is not (>= 0 and <= 24)) throw new ArgumentOutOfRangeException(nameof(marginDb));
        HeadroomReport? worst = null;
        foreach (int rate in AssumedRates)
            foreach (var reading in Readings(curve))
            {
                var found = Response(curve, rate, reading).Estimate();
                if (worst == null || found.PeakDb > worst.PeakDb) worst = new(found.PeakDb, found.PeakHz, rate, reading, 0, true);
            }
        double boost = worst!.PeakDb - curve.Preamp;
        // Summing many filters leaves a residue far below any real boost.
        double wanted = boost <= 1e-6 ? 0 : Math.Floor(-(boost + Math.Min(marginDb, boost)) / steps.Preamp) * steps.Preamp;
        return worst with { SuggestedPreampDb = Math.Clamp(wanted, limits.MinPreamp, limits.MaxPreamp), Enough = wanted >= limits.MinPreamp };
    }

    public static ComparedResponse Compare(Equalizer a, Equalizer b, double low = 20, double high = 20000, int points = 512)
    {
        var first = a.Plot(low, high, points);
        var second = b.Plot(low, high, points);
        return new(first.Hz, first.TotalDb, second.TotalDb, [.. second.TotalDb.Zip(first.TotalDb, (y, x) => y - x)]);
    }
}
