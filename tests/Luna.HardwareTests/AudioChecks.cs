using Luna.Devices.Moondrop.Audio;
using System.Diagnostics;

internal static class AudioChecks
{
    private static void Near(double actual, double expected, double tolerance = 1e-6)
    {
        if (!double.IsFinite(actual) || Math.Abs(actual - expected) > tolerance)
            throw new InvalidOperationException($"Expected {expected}, got {actual}");
    }

    internal static void Run()
    {
        EqBand peak = new(FilterType.Peak, 1000, 6, 1);
        EqPreset preset = new("Synthetic", "preview", 48000, -3, [peak, peak, peak with { Enabled = false }]);
        var eq = new Equalizer(preset);
        Near(eq.At(1000), 9);
        Near(eq.At(0), -3);
        Near(eq.At(24000), -3);
        var curve = eq.Plot(100, 10000, 3);
        Near(curve.Hz[1], 1000);
        Near(curve.TotalDb[1], 9);
        Near(curve.BandsDb[2][1], 0);
        var estimate = eq.Estimate(1);
        Near(estimate.PeakDb, 9);
        Near(estimate.SuggestedPreampDb, -13);
        if (!estimate.Risk) throw new InvalidOperationException();
        foreach (var rate in new[] { 44100, 48000, 96000, 192000 })
        {
            Equalizer One(EqBand band) => new(preset with { Bands = [band], SampleRate = rate, PreampDb = 0 });
            foreach (double q in new[] { 0.01, 0.707, 100 })
            {
                Near(One(peak with { Q = q }).At(1000), 6);
                Near(One(peak with { Q = q, GainDb = 0 }).At(988), 0);
            }
            foreach (var type in new[] { FilterType.LowShelf, FilterType.HighShelf })
            {
                var shelf = One(new(type, 1000, -8, ShelfSlope: 1));
                Near(shelf.At(1000), -4);
                Near(shelf.At(0), type == FilterType.LowShelf ? -8 : 0);
                Near(shelf.At(rate / 2d), type == FilterType.HighShelf ? -8 : 0);
            }
            foreach (var type in new[] { FilterType.LowPass, FilterType.HighPass })
                Near(One(new(type, 1000, Q: Math.Sqrt(0.5))).At(1000), -3.01029995664);
            Near(One(new(FilterType.BandPass, 1000, Q: 5)).At(1000), 0);
            if (One(new(FilterType.Notch, 1000, Q: 5)).At(1000) > -180) throw new InvalidOperationException();
        }
        foreach (var band in new[]{peak with { Hz=24000 },peak with { Q=double.NaN },peak with { GainDb=double.PositiveInfinity },
            peak with { Q=0 },peak with { Type=FilterType.HighShelf },peak with { Hz=0 }})
        {
            try { Biquad.Design(band, 48000); }
            catch (ArgumentOutOfRangeException) { continue; }
            throw new InvalidOperationException("Accepted invalid filter");
        }
        // Independent impulse response DFT at an off-centre frequency.
        var b = Biquad.Design(peak, 48000);
        double y1 = 0, y2 = 0, re = 0, im = 0;
        for (int i = 0; i < 8192; i++)
        {
            var y = (i switch { 0 => b.B0, 1 => b.B1, 2 => b.B2, _ => 0 }) - b.A1 * y1 - b.A2 * y2;
            (y1, y2) = (y, y1);
            double phase = 2 * Math.PI * 1373 * i / 48000;
            re += y * Math.Cos(phase);
            im -= y * Math.Sin(phase);
        }
        Near(eq.At(1373), 20 * Math.Log10(re * re + im * im) - 3);

        var ten = new Equalizer(preset with { Bands = [.. Enumerable.Range(0, 10).Select(i => peak with { Hz = 30 * Math.Pow(2, i) })] });
        ten.Plot(20, 20000);
        var timer = Stopwatch.StartNew();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) ten.Plot(20, 20000);
        var bytes = (GC.GetAllocatedBytesForCurrentThread() - start) / 100;
        Console.WriteLine($"DSP checks passed. 10 bands, 512 points: {timer.Elapsed.TotalMilliseconds / 100:F3} ms, {bytes} B per plot.");
    }
}
