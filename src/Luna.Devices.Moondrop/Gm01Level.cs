using Luna.Devices.Moondrop.Audio;
using static System.Math;

namespace Luna.Devices.Moondrop;

/// <summary>Level estimates from curve parameters. Nothing here is measured on a headset.</summary>
internal static class Gm01Level
{
    // One device step. A stored preamp cannot follow the peak any closer.
    internal const double Tolerance = 1d / 256;
    private const double Margin = 1;
    // The headset has not disclosed its processing rate, so every plausible one has to fit.
    private static readonly int[] Rates = [44100, 48000, 96000];
    private static readonly double[] Log = [.. Enumerable.Range(0, 1601).Select(i => Pow(48000, i / 1600d))];
    private static readonly double[] Audible = [.. Enumerable.Range(0, 301).Select(i => 20 * Pow(1000, i / 300d))];
    // ITU-R BS.1770 K-weighting at 48 kHz: head shelf, then low cut.
    private static readonly double[] Weights = [.. Audible.Select(hz => Power(
        new Biquad(1.53512485958697, -2.69169618940638, 1.19839281085285, -1.69065929318241, 0.73248077421585).Db(hz, 48000) +
        new Biquad(1, -2, 1, -1.99004745483398, 0.99007225036621).Db(hz, 48000)))];

    private static double Power(double db) => Pow(10, db / 10);

    /// <summary>Highest level of the whole response including the preamp, for any rate and shelf reading.</summary>
    internal static double Peak(DspSnapshot curve) => Peak(curve, null);

    /// <summary>Highest level without a preamp for any mix of the bands of both curves.</summary>
    internal static double MixedPeak(DspSnapshot curve, DspSnapshot other) => Peak(curve, other);

    private static double Peak(DspSnapshot curve, DspSnapshot? other)
    {
        var bands = other == null ? curve.Bands : curve.Bands.AddRange(other.Bands);
        bool shelves = bands.Any(b => b.TypeCode is 1 or 3 && b.GainDb != 0);
        double peak = double.NegativeInfinity;
        foreach (int rate in Rates)
            foreach (bool slope in shelves ? new[] { true, false } : [true])
            {
                var eq = Gm01Profiles.Preview(curve, rate, slope);
                var mix = other == null ? null : Gm01Profiles.Preview(other, rate, slope);
                foreach (double hz in Log.TakeWhile(hz => hz < rate / 2d).Concat(bands.Select(b => (double)b.Hertz)).Append(0).Append(rate / 2d))
                    peak = Max(peak, mix == null ? eq.At(hz) : eq.Mixed(mix, hz));
            }
        return peak;
    }

    internal static double AutoPreamp(DspSnapshot curve)
    {
        double peak = Peak(curve with { PreampDb = 0 });
        // Summing many filters leaves a residue around 1e-15 dB. It is not a boost.
        return peak <= 1e-6 ? 0 : Max(-96, Floor(-(peak + Min(Margin, peak)) * 256) / 256);
    }

    /// <summary>K-weighted pink noise level through the curve, relative to a flat curve.</summary>
    internal static double Loudness(DspSnapshot curve)
    {
        var eq = Gm01Profiles.Preview(curve, 48000);
        return 10 * Log10(Audible.Select((hz, i) => Weights[i] * Power(eq.At(hz))).Sum() / Weights.Sum());
    }
}
