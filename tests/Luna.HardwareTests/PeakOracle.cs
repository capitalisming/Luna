using System.Numerics;
using Luna.Core;

// The test's own cookbook math, independent of the production response code.
internal static class PeakOracle
{
    private static readonly double[] Rates = [44100, 48000, 96000];

    private static double Db(Filter f, Complex z, double rate, bool ordinaryQ)
    {
        double w = 2 * Math.PI * f.Hertz / rate, c = Math.Cos(w), a = Math.Pow(10, f.Gain / 40);
        bool shelf = f.Shape != Shape.Peak;
        double alpha = shelf && !ordinaryQ ? Math.Sin(w) / 2 * Math.Sqrt((a + 1 / a) * (1 / f.Quality - 1) + 2)
            : Math.Sin(w) / (2 * f.Quality);
        double p = a + 1, m = a - 1, r = 2 * Math.Sqrt(a) * alpha;
        var (b0, b1, b2, a0, a1, a2) = f.Shape switch
        {
            Shape.Peak => (1 + alpha * a, -2 * c, 1 - alpha * a, 1 + alpha / a, -2 * c, 1 - alpha / a),
            Shape.LowShelf => (a * (p - m * c + r), 2 * a * (m - p * c), a * (p - m * c - r),
                p + m * c + r, -2 * (m + p * c), p + m * c - r),
            _ => (a * (p + m * c + r), -2 * a * (m + p * c), a * (p + m * c - r),
                p - m * c + r, 2 * (m - p * c), p - m * c - r)
        };
        return 20 * Math.Log10(((b0 + z * (b1 + z * b2)) / (a0 + z * (a1 + z * a2))).Magnitude);
    }

    private static double At(Curve curve, double hz, double rate, bool ordinaryQ)
    {
        var z = Complex.FromPolarCoordinates(1, -2 * Math.PI * hz / rate);
        double sum = curve.Preamp;
        foreach (var f in curve.Bands)
            if (f.Gain != 0) sum += Db(f, z, rate, ordinaryQ);
        return sum;
    }

    // One reading of the shelf Q for the whole curve. Cases with shelves use identical ones, where mixing changes nothing.
    internal static double Peak(Curve curve)
    {
        double best = double.NegativeInfinity;
        foreach (double rate in Rates)
        foreach (bool ordinaryQ in new[] { false, true })
        {
            if (ordinaryQ && curve.Bands.All(b => b.Shape == Shape.Peak || b.Gain == 0)) continue;
            double nyquist = rate / 2;
            var grid = new List<double> { 0, nyquist };
            for (int i = 0; i <= 3000; i++) grid.Add(.05 * Math.Pow(nyquist / .05, i / 3000d));
            for (int i = 0; i <= 500; i++) grid.Add(nyquist - .05 * Math.Pow(nyquist / .1, i / 500d));
            grid.AddRange(curve.Bands.Select(b => (double)b.Hertz));
            grid.Sort();
            var values = grid.Select(hz => At(curve, hz, rate, ordinaryQ)).ToArray();
            double top = values.Max();
            best = Math.Max(best, top);
            for (int i = 1; i < values.Length - 1; i++)
            {
                if (values[i] < values[i - 1] || values[i] < values[i + 1] || values[i] < top - 1 ||
                    values[i] - Math.Min(values[i - 1], values[i + 1]) < 1e-7) continue; // Not rounding noise on a flat part.
                double low = grid[i - 1], high = grid[i + 1];
                for (int step = 0; step < 40; step++)
                {
                    double left = (2 * low + high) / 3, right = (low + 2 * high) / 3;
                    if (At(curve, left, rate, ordinaryQ) < At(curve, right, rate, ordinaryQ)) low = left;
                    else high = right;
                }
                best = Math.Max(best, At(curve, (low + high) / 2, rate, ordinaryQ));
            }
        }
        return best;
    }

    // Pink noise has equal power per octave. Weighting: the two BS.1770 filters as published for 48 kHz.
    internal static double Loudness(Curve curve)
    {
        double through = 0, flat = 0;
        for (int i = 0; i < 2000; i++)
        {
            double hz = 20 * Math.Pow(1000, (i + .5) / 2000);
            var z = Complex.FromPolarCoordinates(1, -2 * Math.PI * hz / 48000);
            var k = (1.53512485958697 + z * (-2.69169618940638 + z * 1.19839281085285)) /
                (1 + z * (-1.69065929318241 + z * .73248077421585)) *
                (1 + z * (-2 + z)) / (1 + z * (-1.99004745483398 + z * .99007225036621));
            double weight = k.Magnitude * k.Magnitude;
            flat += weight;
            through += weight * Math.Pow(10, At(curve, hz, 48000, false) / 10);
        }
        return 10 * Math.Log10(through / flat);
    }
}
