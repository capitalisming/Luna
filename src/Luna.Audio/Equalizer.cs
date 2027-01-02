using System.Collections.Immutable;
using System.Numerics;
using static System.Math;

namespace Luna.Audio;

public enum FilterType { Peak, LowShelf, HighShelf, LowPass, HighPass, BandPass, Notch }
/// <param name="ShelfSlope">The cookbook's slope S of a shelf. A shelf takes either this or ShelfQ.</param>
/// <param name="ShelfQ">The ordinary Q of a shelf, as Equalizer APO and AutoEq write it.</param>
public readonly record struct EqBand(FilterType Type, double Hz, double GainDb = 0,
    double? Q = null, double? ShelfSlope = null, bool Enabled = true, double? ShelfQ = null);
public sealed record EqPreset(string Name, string ModelId, int SampleRate, double PreampDb,
    ImmutableArray<EqBand> Bands, int Schema = 1);
public readonly record struct Headroom(double PeakDb, double PeakHz, double SuggestedPreampDb)
{
    public bool Risk => PeakDb > 1e-8;
}
public sealed record Response(double[] Hz, double[] TotalDb, double[][] BandsDb);
public readonly record struct Biquad(double B0, double B1, double B2, double A1, double A2)
{
    /// <summary>Whether Design takes these values. These are limits of the math, not of any device.</summary>
    public static bool Accepts(EqBand band, int sampleRate)
    {
        bool shelf = band.Type is FilterType.LowShelf or FilterType.HighShelf;
        return sampleRate is >= 8000 and <= 384000 && Enum.IsDefined(band.Type) &&
            band.Hz >= 1 && band.Hz <= sampleRate / 2d - 1 && Abs(band.GainDb) <= 48 &&
            (shelf || band.Type == FilterType.Peak || band.GainDb == 0) &&
            (shelf ? band.Q == null && (band.ShelfQ == null ? band.ShelfSlope is > 0.001 and <= 2
                       : band.ShelfSlope == null && band.ShelfQ is >= 0.01 and <= 100)
                   : band.ShelfSlope == null && band.ShelfQ == null && band.Q is >= 0.01 and <= 100);
    }

    public static Biquad Design(EqBand band, int sampleRate)
    {
        if (!Accepts(band, sampleRate)) throw new ArgumentOutOfRangeException(nameof(band));

        double w = 2 * PI * band.Hz / sampleRate, c = Cos(w), a = Pow(10, band.GainDb / 40);
        double alpha = band.ShelfSlope is { } slope ? Sin(w) / 2 * Sqrt((a + 1 / a) * (1 / slope - 1) + 2)
                             : Sin(w) / (2 * (band.Q ?? band.ShelfQ!.Value));
        double p = a + 1, m = a - 1, r = 2 * Sqrt(a) * alpha;
        Biquad Normalize(double b0, double b1, double b2, double a0, double a1, double a2)
        {
            var b = new Biquad(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
            if (!(Abs(b.A2) < 1 && 1 + b.A2 > Abs(b.A1)) || !double.IsFinite(b.B0 + b.B1 + b.B2))
                throw new ArithmeticException("Unstable biquad");
            return b;
        }
        var filter = band.Type switch
        {
            FilterType.Peak => Normalize(1 + alpha * a, -2 * c, 1 - alpha * a, 1 + alpha / a, -2 * c, 1 - alpha / a),
            FilterType.LowShelf => Normalize(a * (p - m * c + r), 2 * a * (m - p * c), a * (p - m * c - r), p + m * c + r, -2 * (m + p * c), p + m * c - r),
            FilterType.HighShelf => Normalize(a * (p + m * c + r), -2 * a * (m + p * c), a * (p + m * c - r), p - m * c + r, 2 * (m - p * c), p - m * c - r),
            FilterType.LowPass => Normalize((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + alpha, -2 * c, 1 - alpha),
            FilterType.HighPass => Normalize((1 + c) / 2, -1 - c, (1 + c) / 2, 1 + alpha, -2 * c, 1 - alpha),
            FilterType.BandPass => Normalize(alpha, 0, -alpha, 1 + alpha, -2 * c, 1 - alpha),
            FilterType.Notch => Normalize(1, -2 * c, 1, 1 + alpha, -2 * c, 1 - alpha),
            _ => throw new ArgumentOutOfRangeException(nameof(band))
        };
        return band.Enabled ? filter : new(1, 0, 0, 0, 0);
    }

    internal double Db(double hz, int sampleRate) => Db(Complex.FromPolarCoordinates(1, -2 * PI * hz / sampleRate));

    internal double Db(Complex z)
    {
        var h = (B0 + z * (B1 + z * B2)) / (1 + z * (A1 + z * A2));
        double db = 20 * Log10(Max(1e-15, h.Magnitude));
        return double.IsFinite(db) ? db : throw new ArithmeticException();
    }
}

/// <summary>Analytical preview only. No hardware sample rate or DSP parameters are implied.</summary>
public sealed class Equalizer
{
    public const int MaxBands = 32;
    public const double MaxPreampDb = 96;
    private readonly EqPreset preset;
    private readonly Biquad[] filters;

    public Equalizer(EqPreset settings)
    {
        if (settings.Schema != 1 || string.IsNullOrWhiteSpace(settings.Name) ||
            string.IsNullOrWhiteSpace(settings.ModelId) || settings.Bands.IsDefault || settings.Bands.Length > MaxBands ||
            settings.SampleRate is < 8000 or > 384000 || !double.IsFinite(settings.PreampDb) || Abs(settings.PreampDb) > MaxPreampDb)
            throw new ArgumentException("Invalid preview preset", nameof(settings));
        preset = settings;
        filters = settings.Bands.Select(b => Biquad.Design(b, settings.SampleRate)).ToArray();
    }

    private Complex Z(double hz)
    {
        if (!double.IsFinite(hz) || hz < 0 || hz > preset.SampleRate / 2d) throw new ArgumentOutOfRangeException(nameof(hz));
        return Complex.FromPolarCoordinates(1, -2 * PI * hz / preset.SampleRate);
    }

    public double At(double hz)
    {
        var z = Z(hz);
        double sum = preset.PreampDb;
        foreach (var f in filters) sum += f.Db(z);
        return sum;
    }

    /// <summary>Upper bound while each band may still be the one or already the other. Ignores both preamps.</summary>
    internal double Mixed(Equalizer other, double hz)
    {
        var z = Z(hz);
        double sum = 0;
        for (int i = 0; i < filters.Length; i++) sum += Max(filters[i].Db(z), other.filters[i].Db(z));
        return sum;
    }

    public Response Plot(double low, double high, int points = 512)
    {
        if (!(low > 0 && low < high && high <= preset.SampleRate / 2d) || points is < 2 or > 65536)
            throw new ArgumentOutOfRangeException(nameof(points));
        var hz = new double[points];
        var total = new double[points];
        var bands = filters.Select(_ => new double[points]).ToArray();
        for (int i = 0; i < points; i++)
        {
            hz[i] = i == points - 1 ? high : low * Pow(high / low, (double)i / (points - 1));
            var z = Z(hz[i]);
            total[i] = preset.PreampDb;
            for (int j = 0; j < filters.Length; j++) total[i] += bands[j][i] = filters[j].Db(z);
        }
        return new(hz, total, bands);
    }

    public Headroom Estimate(double marginDb = 0)
    {
        if (marginDb is not (>= 0 and <= 24)) throw new ArgumentOutOfRangeException(nameof(marginDb));
        double nyquist = preset.SampleRate / 2d;
        // Log grid in digital frequency and its mirror covers both warped ends.
        var grid = new List<double>(8300) { 0, nyquist };
        for (int i = 0; i <= 4096; i++)
        {
            double f = Pow(nyquist / 2, i / 4096d);
            grid.Add(f);
            grid.Add(nyquist - f);
        }
        foreach (var b in preset.Bands) grid.Add(b.Hz);
        grid.Sort();
        var values = grid.Select(At).ToArray();
        int best = Array.IndexOf(values, values.Max());
        double peak = values[best], hz = grid[best];
        for (int i = 1; i < grid.Count - 1; i++)
        {
            if (values[i] <= values[i - 1] || values[i] < values[i + 1] || values[i] < peak - 1) continue;
            double lo = grid[i - 1], hi = grid[i + 1];
            for (int step = 0; step < 30; step++)
            {
                double left = (2 * lo + hi) / 3, right = (lo + 2 * hi) / 3;
                if (At(left) < At(right)) lo = left; else hi = right;
            }
            double x = (hi + lo) / 2, db = At(x);
            if (db > peak) (peak, hz) = (db, x);
        }
        return new(peak, hz, preset.PreampDb - Max(0, peak + marginDb));
    }
}
