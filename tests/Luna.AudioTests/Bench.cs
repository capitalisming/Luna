using System.Diagnostics;
using System.Globalization;

// Not BenchmarkDotNet, so that the project needs no package. Every sample is one operation after a warm-up.
internal static class Bench
{
    private static Curve Curve(int bands, double shift = 0) => new([.. Enumerable.Range(0, bands).Select(i =>
        new Filter(i == 0 ? Shape.LowShelf : i == bands - 1 ? Shape.HighShelf : Shape.Peak, (int)(30 * Math.Pow(600, (double)i / bands)), .7, 3 + shift - i % 5))], -6);

    private static void Measure(string name, Action body, int samples = 2000)
    {
        long cold = Stopwatch.GetTimestamp();
        body();
        double first = Stopwatch.GetElapsedTime(cold).TotalMicroseconds;
        for (var warm = Stopwatch.StartNew(); warm.ElapsedMilliseconds < 400;) body();
        var times = new double[samples];
        int collections = GC.CollectionCount(0);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < samples; i++)
        {
            long start = Stopwatch.GetTimestamp();
            body();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        }
        bytes = (GC.GetAllocatedBytesForCurrentThread() - bytes) / samples;
        collections = GC.CollectionCount(0) - collections;
        Array.Sort(times);
        Console.WriteLine(FormattableString.Invariant($"{name},{samples},{times.Average():F1},{times[samples / 2]:F1},{times[samples * 95 / 100]:F1},{first:F0},{bytes},{collections}"));
    }

    internal static void Run()
    {
        // Other work on the computer must not decide the result.
        using (var process = Process.GetCurrentProcess()) process.PriorityClass = ProcessPriorityClass.High;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"# {System.Runtime.InteropServices.RuntimeInformation.OSDescription}, .NET {Environment.Version}, {Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER")}, {Environment.ProcessorCount} threads"));
        Console.WriteLine("case,samples,mean_us,p50_us,p95_us,first_us,bytes,gen0");
        foreach (int bands in new[] { 5, 10, 20 })
            foreach (int points in new[] { 512, 1024, 2048 })
            {
                var curve = Curve(bands);
                Measure($"response {bands} bands {points} points", () => CurveMath.Response(curve, 48000, ShelfReading.Q).Plot(20, 20000, points));
            }
        Curve a = Curve(10), b = Curve(10, 1);
        Measure("A and B with difference 512 points", () => CurveMath.Compare(CurveMath.Response(a, 48000, ShelfReading.Q), CurveMath.Response(b, 48000, ShelfReading.Q)));
        int step = 0;
        Measure("edit of one band then 512 points", () => CurveMath.Response(a with { Bands = a.Bands.SetItem(4, a.Bands[4] with { Gain = step++ % 24 / 2d }) }, 48000, ShelfReading.Q).Plot(20, 20000));
        Measure("headroom at 3 rates and 2 shelf readings", () => CurveMath.Headroom(a, EqualizerLimits.TenBand, EqSteps.TenBand), 100);
        string small = EqualizerApo.Format(Curve(1)), typical = EqualizerApo.Format(a);
        string largest = string.Concat(Enumerable.Repeat("Filter: ON PK Fc 1000 Hz Gain 1 dB Q 1\n", EqualizerApo.MaxLength / 39));
        foreach (var (name, text) in new[] { ("1 filter", small), ("10 filters", typical), ("64 KiB", largest) })
            Measure("import " + name, () => EqFit.Create(EqProfile.From(EqualizerApo.Read(text)!), EqualizerLimits.TenBand, EqSteps.TenBand), name == "64 KiB" ? 100 : 1000);
        var profiles = Enumerable.Range(0, 65).Select(i => EqProfile.From(Curve(10, i))).ToArray();
        Measure("64 edits then 64 undos", () =>
        {
            var editor = new CurveEditor(profiles[0]);
            for (int i = 1; i <= 64; i++) editor.Edit(profiles[i]);
            while (editor.CanUndo) editor.Undo();
        });
    }
}
