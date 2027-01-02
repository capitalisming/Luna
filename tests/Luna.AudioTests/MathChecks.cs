using System.Globalization;
using System.Numerics;
using static Check;

internal static class MathChecks
{
    /// <summary>Largest error allowed against the reference. The worst one measured is 2e-8 dB: at a
    /// low frequency and a high sample rate the coefficients nearly cancel. A device step is 0.004 dB, so this leaves
    /// room on both sides.</summary>
    private const double Tolerance = 1e-6;

    private static double Number(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    internal static EqBand Band(FilterType type, double hz, double gain, double q) =>
        type is FilterType.LowShelf or FilterType.HighShelf ? new(type, hz, gain, ShelfQ: q) : new(type, hz, gain, q);

    internal static Equalizer Eq(int rate, double preamp, params EqBand[] bands) => new(new("Test", "test", rate, preamp, [.. bands]));

    /// <summary>The level of the analog prototype after the bilinear transform. No digital coefficients, so a mistake in
    /// them cannot repeat here.</summary>
    private static double Analog(FilterType type, double centre, double gain, double q, double hz, double rate)
    {
        double a = Math.Pow(10, gain / 40), r = Math.Sqrt(a);
        var s = new Complex(0, Math.Tan(Math.PI * hz / rate) / Math.Tan(Math.PI * centre / rate));
        var h = type switch
        {
            FilterType.Peak => (s * s + s * a / q + 1) / (s * s + s / (a * q) + 1),
            FilterType.LowShelf => a * (s * s + s * r / q + a) / (a * s * s + s * r / q + 1),
            _ => a * (a * s * s + s * r / q + 1) / (s * s + s * r / q + a)
        };
        return 20 * Math.Log10(h.Magnitude);
    }

    private static void Reference()
    {
        using var reader = new StreamReader(typeof(MathChecks).Assembly.GetManifestResourceStream("responses.csv")!);
        double worst = 0, sum = 0, centres = 0, ends = 0;
        int count = 0, rows = 0;
        string at = "";
        while (reader.ReadLine() is { } line)
        {
            var part = line.Split(',');
            int rate = int.Parse(part[0], CultureInfo.InvariantCulture);
            var bands = part[2].Split(' ').Select(b => b.Split(':')).Select(b =>
                Band(Enum.Parse<FilterType>(b[0]), Number(b[1]), Number(b[2]), Number(b[3]))).ToArray();
            var eq = Eq(rate, Number(part[1]), bands);
            foreach (var (hz, db) in part[3].Split(' ').Select(Number).Zip(part[4].Split(' ').Select(Number)))
            {
                double error = Math.Abs(eq.At(hz) - db);
                Require(double.IsFinite(error), "not a number at " + line);
                sum += error;
                count++;
                if (error > worst) (worst, at) = (error, $"{part[2]} at {rate}, {hz} Hz");
                if (bands.Any(b => Math.Abs(hz / b.Hz - 1) < .001)) centres = Math.Max(centres, error);
                if (hz < 20 || hz > .9 * rate / 2) ends = Math.Max(ends, error);
            }
            rows++;
        }
        Require(rows > 300, "reference is incomplete");
        Console.WriteLine($"  {rows} curves, {count} points: max {worst:E1} dB ({at}), mean {sum / count:E1}, at centres {centres:E1}, below 20 Hz or near Nyquist {ends:E1}");
        Require(worst <= Tolerance, $"{worst} dB at {at}");
    }

    private static void Random()
    {
        var random = new Random(4);
        double worst = 0;
        for (int i = 0; i < 20000; i++)
        {
            int rate = new[] { 44100, 48000, 96000, 192000 }[random.Next(4)];
            var type = (FilterType)random.Next(3);
            double centre = 20 * Math.Pow(1000, random.NextDouble()), gain = random.NextDouble() * 30 - 18, q = .1 * Math.Pow(100, random.NextDouble());
            double hz = 5 * Math.Pow(rate / 2 * .999 / 5, random.NextDouble());
            worst = Math.Max(worst, Math.Abs(Eq(rate, 0, Band(type, centre, gain, q)).At(hz) - Analog(type, centre, gain, q, hz, rate)));
        }
        Console.WriteLine($"  20000 random filters: max {worst:E1} dB");
        Require(worst <= Tolerance, $"{worst} dB");
    }

    /// <summary>By brute force over a fine grid, for a curve whose peak lies between points.</summary>
    private static double Highest(Equalizer eq, double nyquist)
    {
        double best = Math.Max(eq.At(0), eq.At(nyquist));
        for (int i = 0; i <= 400_000; i++) best = Math.Max(best, eq.At(Math.Pow(nyquist, i / 400_000d)));
        for (int i = 0; i <= 1_200_000; i++) best = Math.Max(best, eq.At(nyquist * i / 1_200_000));
        return best;
    }

    internal static async Task RunAsync()
    {
        await Case("filters match the SciPy reference", Reference);
        await Case("random peaks and shelves match the analog prototypes", Random);
        await Case("a shelf slope means what the cookbook says", () =>
        {
            // S = 1 is the steepest shelf without overshoot, and equals Q = 0.7071 for any gain.
            foreach (double gain in new[] { -18, -3, 6, 12d })
                foreach (var type in new[] { FilterType.LowShelf, FilterType.HighShelf })
                {
                    var slope = Eq(48000, 0, new EqBand(type, 1000, gain, ShelfSlope: 1));
                    var q = Eq(48000, 0, Band(type, 1000, gain, Math.Sqrt(.5)));
                    for (double hz = 10; hz < 24000; hz *= 1.1)
                    {
                        Near(slope.At(hz), q.At(hz), 1e-9, $"{type} {gain} dB at {hz:F0}");
                        Require(slope.At(hz) * Math.Sign(gain) >= -1e-9 && Math.Abs(slope.At(hz)) <= Math.Abs(gain) + 1e-9, "overshoot");
                    }
                }
        });
        await Case("zero gain and disabled filters are exactly flat", () =>
        {
            foreach (var type in new[] { FilterType.Peak, FilterType.LowShelf, FilterType.HighShelf })
                foreach (double hz in new[] { 1, 20, 1000, 23999d })
                    foreach (double q in new[] { .01, 1, 100 })
                        foreach (double at in new[] { 0, 1, hz, 24000 })
                        {
                            Near(Eq(48000, 0, Band(type, hz, 0, q)).At(at), 0, 1e-9, "zero gain");
                            Require(Eq(48000, 0, Band(type, hz, 12, q) with { Enabled = false }).At(at) == 0, "disabled");
                        }
            Require(Eq(48000, -6.5).At(1000) == -6.5 && Eq(48000, 0).At(1000) == 0, "no filters");
        });
        await Case("levels in dB add up and the preamp shifts the whole curve", () =>
        {
            EqBand a = Band(FilterType.Peak, 1000, 6, 2), b = Band(FilterType.LowShelf, 200, -4, .7);
            foreach (double hz in new[] { 30, 200, 1000, 15000d })
            {
                double both = Eq(48000, 0, a, b).At(hz);
                Near(both, Eq(48000, 0, a).At(hz) + Eq(48000, 0, b).At(hz), 1e-12, "sum");
                Near(Eq(48000, -6, a, b).At(hz), both - 6, 1e-12, "preamp");
            }
            Near(Eq(48000, 0, a, a, a with { GainDb = -12 }).At(1000), 0, 1e-9, "same centre");
        });
        await Case("extreme values stay finite", () =>
        {
            foreach (int rate in new[] { 8000, 44100, 384000 })
                foreach (var type in new[] { FilterType.Peak, FilterType.LowShelf, FilterType.HighShelf })
                    foreach (double hz in new[] { 1, rate / 2d - 1 })
                        foreach (double gain in new[] { -48, 48d })
                            foreach (double q in new[] { .01, 100 })
                                foreach (double at in new[] { 0, 1e-9, 1, hz, rate / 2d })
                                    Require(double.IsFinite(Eq(rate, 0, Band(type, hz, gain, q)).At(at)), $"{type} {hz} {gain} {q} at {at}");
        });
        await Case("invalid input is refused", () =>
        {
            var good = Band(FilterType.Peak, 1000, 3, 1);
            foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1, 0, 1e300 })
            {
                foreach (var band in new[] { good with { Hz = bad }, good with { Q = bad }, Band(FilterType.LowShelf, 1000, 3, bad),
                    new EqBand(FilterType.HighShelf, 1000, 3, ShelfSlope: bad) })
                    Throws<ArgumentException>(() => Eq(48000, 0, band), band.ToString());
                if (bad is 0 or -1) continue;
                Throws<ArgumentException>(() => Eq(48000, 0, good with { GainDb = bad }), "gain " + bad);
                Throws<ArgumentException>(() => Eq(48000, bad), "preamp " + bad);
            }
            foreach (int rate in new[] { 0, -48000, 7999, 384001, int.MaxValue }) Throws<ArgumentException>(() => Eq(rate, 0), "rate " + rate);
            foreach (double hz in new[] { double.NaN, -1, 24001, double.PositiveInfinity })
                Throws<ArgumentException>(() => Eq(48000, 0, good).At(hz), "reading at " + hz);
            Throws<ArgumentException>(() => Eq(48000, 0, new EqBand(FilterType.LowShelf, 1000, 3, ShelfSlope: 1, ShelfQ: 1)), "slope and Q");
            Throws<ArgumentException>(() => Eq(48000, 0, good with { Type = (FilterType)99 }), "unknown type");
        });
        await Case("the highest level is found between plotted points", () =>
        {
            foreach (var bands in new EqBand[][]
            {
                [Band(FilterType.Peak, 1000, 6, 10), Band(FilterType.Peak, 1090, 6, 10)],
                [Band(FilterType.Peak, 47, 9, 8), Band(FilterType.Peak, 53, 9, 8), Band(FilterType.LowShelf, 50, 5, 1)],
                [Band(FilterType.Peak, 19000, 12, 10), Band(FilterType.Peak, 20000, 12, 10)],
                [Band(FilterType.HighShelf, 4000, -12, 1), Band(FilterType.HighShelf, 4000, -12, 1)]
            })
            {
                var eq = Eq(48000, -1, bands);
                var found = eq.Estimate();
                Near(found.PeakDb, Highest(eq, 24000), 1e-6, "peak");
                Near(eq.At(found.PeakHz), found.PeakDb, 1e-9, "its frequency");
            }
        });
    }
}
