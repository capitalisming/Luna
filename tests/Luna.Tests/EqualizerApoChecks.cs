using System.Globalization;
using System.Text.RegularExpressions;
using Luna.Core;
using static Cases;

internal static class EqualizerApoChecks
{
    private const double Step = 1d / 256;
    private static bool Near(double a, double b) => Math.Abs(a - b) <= Step;

    private static bool Is(Filter f, Shape shape, int hertz, double gain, double q) =>
        f.Shape == shape && f.Hertz == hertz && Near(f.Gain, gain) && Near(f.Quality, q);

    private static string Peak(int hertz = 1000, string gain = "-3", string q = "1.41") =>
        $"Filter: ON PK Fc {hertz} Hz Gain {gain} dB Q {q}";

    private static Filter[] Boosts(Curve? curve) => curve?.Bands.Where(b => b.Gain != 0)
        .OrderBy(b => b.Hertz).ThenBy(b => b.Shape).ThenBy(b => b.Gain).ToArray() ?? [];

    // Ten bands, the unused ones flat peaks the headset accepts.
    private static Curve Parsed(ApoResult result, int used)
    {
        var curve = result.Curve ?? throw new InvalidOperationException("Curve is null, skipped: " + string.Join(" | ", result.Skipped));
        Require(curve.Bands.Length == 10, $"{curve.Bands.Length} bands");
        Require(Boosts(curve).Length == used, $"{Boosts(curve).Length} bands with a gain");
        Require(curve.Bands.Where(b => b.Gain == 0).All(b => b.Shape == Shape.Peak && b.Hertz is >= 20 and <= 20000 &&
            b.Quality is >= 0.1 and <= 10), "a filler is not a flat peak in range");
        return curve;
    }

    private static void SameSound(Curve expected, Curve? actual, string what)
    {
        Require(actual != null, what + ": no curve");
        var (a, b) = (Boosts(expected), Boosts(actual));
        Require(Near(expected.Preamp, actual!.Preamp), $"{what}: preamp {actual.Preamp}, expected {expected.Preamp}");
        Require(a.Length == b.Length && a.Zip(b).All(p => Is(p.Second, p.First.Shape, p.First.Hertz, p.First.Gain, p.First.Quality)),
            what + ": bands " + string.Join(" ", b));
    }

    private static void InCulture(string name, Action body)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
        try { body(); }
        finally { CultureInfo.CurrentCulture = before; }
    }

    internal static async Task RunAsync(Action<bool, string> check)
    {
        Task Case(string name, Action body) => Cases.Run(check, "Equalizer APO: " + name, body);

        await Case("preamp, peak and both shelves", () =>
        {
            var result = EqualizerApo.Parse("""
                Preamp: -6.2 dB
                Filter 1: ON PK Fc 1000 Hz Gain -3.0 dB Q 1.41
                Filter 2: ON LSC Fc 105 Hz Gain 4.5 dB Q 0.7
                Filter 3: ON HSC Fc 10000 Hz Gain -2 dB Q 0.5
                """);
            var curve = Parsed(result, 3);
            Require(Near(curve.Preamp, -6.2), $"preamp {curve.Preamp}");
            var bands = Boosts(curve);
            Require(Is(bands[0], Shape.LowShelf, 105, 4.5, 0.7) && Is(bands[1], Shape.Peak, 1000, -3, 1.41) &&
                Is(bands[2], Shape.HighShelf, 10000, -2, 0.5), string.Join(" ", bands));
            Require(result.Skipped.IsEmpty, "skipped: " + string.Join(" | ", result.Skipped));
        });
        await Case("any case, extra spaces and tabs, CRLF, BOM, PEQ and no filter number", () =>
        {
            var result = EqualizerApo.Parse("\uFEFFpreamp:   -4 DB\r\n  FILTER:\ton\tpeq  fc  250 hz   GAIN +2.5 db  q 2 \r\n" +
                "filter 12 : On lsc Fc 80 Hz Gain 3 dB Q 1\r\n");
            var curve = Parsed(result, 2);
            var bands = Boosts(curve);
            Require(Near(curve.Preamp, -4) && Is(bands[0], Shape.LowShelf, 80, 3, 1) && Is(bands[1], Shape.Peak, 250, 2.5, 2) &&
                result.Skipped.IsEmpty, $"{curve.Preamp} {string.Join(" ", bands)} skipped {result.Skipped.Length}");
        });
        await Case("OFF lines, comments and empty lines are ignored silently", () =>
        {
            var result = EqualizerApo.Parse("# AutoEq\n\n   \n  # Filter 9: ON PK Fc 90 Hz Gain 9 dB Q 1\n" +
                "Filter 1: OFF PK Fc 50 Hz Gain 5 dB Q 1\nFilter 2: OFF NO Fc 60 Hz\n" + Peak());
            Parsed(result, 1);
            Require(result.Skipped.IsEmpty, "skipped: " + string.Join(" | ", result.Skipped));
        });

        foreach (var (name, line) in new (string, string)[]
        {
            ("low pass", "Filter: ON LP Fc 100 Hz"),
            ("high pass with Q", "Filter: ON HPQ Fc 100 Hz Q 0.7"),
            ("notch", "Filter: ON NO Fc 100 Hz"),
            ("shelf without Q", "Filter: ON LSC Fc 100 Hz Gain 3 dB"),
            ("plain shelf", "Filter: ON LS Fc 100 Hz Gain 3 dB"),
            ("shelf with a slope", "Filter: ON LSC 12 dB Fc 100 Hz Gain 3 dB"),
            ("bandwidth instead of Q", "Filter: ON PK Fc 100 Hz Gain 3 dB BW Oct 1.0"),
            ("channel", "Channel: L"),
            ("device", "Device: Speakers"),
            ("include", "Include: other.txt"),
            ("graphic EQ", "GraphicEQ: 20 1; 1000 -2; 20000 0"),
            ("copy", "Copy: L=R"),
            ("unknown command", "Delay: 5 ms"),
            ("not a number", "Filter: ON PK Fc abc Hz Gain 3 dB Q 1"),
            ("NaN gain", "Filter: ON PK Fc 100 Hz Gain NaN dB Q 1"),
            ("huge number", "Filter: ON PK Fc 100 Hz Gain 1e999 dB Q 1"),
            ("below 20 Hz", Peak(19)),
            ("above 20 kHz", Peak(20001)),
            ("gain below -18", Peak(gain: "-18.5")),
            ("gain above 12", Peak(gain: "12.5")),
            ("Q below 0.1", Peak(q: "0.05")),
            ("peak Q above 10", Peak(q: "10.5")),
            ("low shelf Q above 1", "Filter: ON LSC Fc 100 Hz Gain 3 dB Q 1.1"),
            ("high shelf Q above 1", "Filter: ON HSC Fc 100 Hz Gain 3 dB Q 1.41"),
            ("shelf Q below 0.1", "Filter: ON HSC Fc 100 Hz Gain 3 dB Q 0.05"),
            ("preamp above 0", "Preamp: 1 dB"),
            ("preamp below -96", "Preamp: -97 dB")
        })
            await Case($"{name} is listed, not applied and not clamped", () =>
            {
                var result = EqualizerApo.Parse($"  {line}  \r\n{Peak(700, "-2")}\r\n");
                var curve = Parsed(result, 1);
                Require(Is(Boosts(curve)[0], Shape.Peak, 700, -2, 1.41) && curve.Preamp == 0, $"applied: {curve.Preamp} {Boosts(curve)[0]}");
                Require(result.Skipped is [var skipped] && skipped == line, "skipped: " + string.Join(" | ", result.Skipped));
            });

        await Case("values on the limits are applied", () =>
        {
            var result = EqualizerApo.Parse(string.Join("\n", "Preamp: -96 dB", Peak(20, "-18", "0.1"), Peak(20000, "12", "10"),
                "Filter: ON LSC Fc 100 Hz Gain 12 dB Q 1", "Filter: ON HSC Fc 8000 Hz Gain -18 dB Q 0.1"));
            var curve = Parsed(result, 4);
            Require(curve.Preamp == -96 && result.Skipped.IsEmpty, "skipped: " + string.Join(" | ", result.Skipped));
            Require(EqualizerApo.Parse("Preamp: 0 dB\n" + Peak()).Skipped.IsEmpty, "preamp 0");
        });
        await Case("more than ten filters: the first ten are used, the rest are listed", () =>
        {
            var lines = Enumerable.Range(1, 12).Select(i => Peak(i * 100, "-1")).ToArray();
            var result = EqualizerApo.Parse(string.Join("\n", lines));
            var bands = Boosts(Parsed(result, 10));
            Require(bands.Select(b => b.Hertz).SequenceEqual(Enumerable.Range(1, 10).Select(i => i * 100)),
                "used " + string.Join(" ", bands.Select(b => b.Hertz)));
            Require(result.Skipped.SequenceEqual(lines[10..]), "skipped: " + string.Join(" | ", result.Skipped));
        });
        await Case("unusable lines do not count towards the ten", () =>
        {
            var result = EqualizerApo.Parse("Filter: ON NO Fc 100 Hz\n" +
                string.Join("\n", Enumerable.Range(1, 10).Select(i => Peak(i * 100, "-1"))));
            Parsed(result, 10);
            Require(result.Skipped.Length == 1, $"{result.Skipped.Length} skipped");
        });
        await Case("the skipped list is at most 20 lines of at most 120 characters", () =>
        {
            string longLine = "Include: " + new string('x', 500);
            var result = EqualizerApo.Parse(longLine + "\n" +
                string.Join("\n", Enumerable.Range(0, 40).Select(i => "Channel: " + i)) + "\n" + Peak());
            Parsed(result, 1);
            Require(result.Skipped.Length == 20, $"{result.Skipped.Length} lines");
            Require(result.Skipped.All(s => s.Length <= 120) && result.Skipped[0].StartsWith(longLine[..100]) &&
                result.Skipped[1] == "Channel: 0", "long line or order");
        });
        await Case("no usable filter gives no curve", () =>
        {
            foreach (var text in new[] { "", "   \r\n", "# only a comment", "Preamp: -3 dB", "Filter: OFF PK Fc 100 Hz Gain 1 dB Q 1",
                "hello", "\0\u0001\u0002", """{"Name":"json"}""", "Filter: ON NO Fc 100 Hz" })
                Require(EqualizerApo.Parse(text).Curve == null, "curve from: " + text);
            Require(EqualizerApo.Parse("Filter: ON NO Fc 100 Hz").Skipped.Length == 1, "the reason is not listed");
        });
        await Case("input over 64 KiB gives no curve", () =>
        {
            var line = Peak() + "\n";
            var small = line + "#" + new string('x', 60_000);
            var large = line + "#" + new string('x', 70_000);
            Require(EqualizerApo.Parse(small).Curve != null, "60 000 characters rejected");
            Require(EqualizerApo.Parse(large).Curve == null, "70 000 characters accepted");
        });
        foreach (var culture in new[] { "ru-RU", "de-DE" })
            await Case($"dots are used under {culture}", () => InCulture(culture, () =>
            {
                var curve = Parsed(EqualizerApo.Parse("Preamp: -6.5 dB\n" + Peak(1000, "-3.5", "1.5")), 1);
                Require(curve.Preamp == -6.5 && Is(Boosts(curve)[0], Shape.Peak, 1000, -3.5, 1.5), "parsed under culture");
                var text = EqualizerApo.Format(curve);
                Require(text.Contains("-6.5") && text.Contains("-3.5") && text.Contains("1.5") && !text.Contains(','), text);
            }));

        var full = new Curve([
            new(Shape.LowShelf, 105, 0.70703125, 4.5), new(Shape.Peak, 200, 1.41015625, -3.00390625),
            new(Shape.Peak, 400, 0.1015625, -18), new(Shape.Peak, 800, 10, 12), new(Shape.Peak, 1600, 1, 0.00390625),
            new(Shape.Peak, 3200, 1, 0), new(Shape.Peak, 6400, 2, 1), new(Shape.Peak, 12800, 3, -1),
            new(Shape.HighShelf, 10000, 1, -2), new(Shape.Peak, 20000, 1, 0)], -12.00390625);
        await Case("Format writes only bands with a gain, in Equalizer APO syntax", () =>
        {
            var lines = EqualizerApo.Format(full).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToArray();
            var filter = new Regex(@"^Filter( \d+)?: ON (PK|PEQ|LSC|HSC) Fc \d+(\.\d+)? Hz Gain [-+]?\d+(\.\d+)? dB Q \d+(\.\d+)?$");
            var preamp = new Regex(@"^Preamp: -\d+(\.\d+)? dB$");
            Require(lines.Count(preamp.IsMatch) == 1 && lines.Count(filter.IsMatch) == 8 && lines.Length == 9,
                string.Join(" | ", lines));
        });
        // By reflection, so the other checks still build against a result without More.
        int More(ApoResult result) => typeof(ApoResult).GetProperty("More")?.GetValue(result) as int?
            ?? throw new InvalidOperationException("ApoResult.More is missing");
        await Case("More counts the skipped lines beyond the 20 listed", () =>
        {
            foreach (var (lines, more) in new[] { (0, 0), (20, 0), (21, 1), (25, 5) })
            {
                var result = EqualizerApo.Parse(string.Join("\n", Enumerable.Range(0, lines).Select(i => "Channel: " + i)
                    .Append(Peak())));
                Require(More(result) == more && result.Skipped.Length == Math.Min(lines, 20), $"{lines} lines: More {More(result)}");
            }
            Require(More(EqualizerApo.Parse(string.Join("\n", Enumerable.Repeat("Channel: L", 23)))) == 3, "without a usable filter");
        });
        await Case("several Preamp lines add up, one leaving -96 to 0 is listed", () =>
        {
            foreach (var (gains, sum, listed) in new (int[], double, string[])[]
            {
                ([-3, -4], -7, []),
                ([-6, 2], -4, []),
                ([-3, 4, -1], -4, ["Preamp: 4 dB"]),
                ([-90, -10, -6], -96, ["Preamp: -10 dB"])
            })
            {
                var result = EqualizerApo.Parse(string.Join("\n", gains.Select(g => $"Preamp: {g} dB").Append(Peak())));
                var curve = Parsed(result, 1);
                Require(curve.Preamp == sum && result.Skipped.SequenceEqual(listed),
                    $"{string.Join(" ", gains)} gives {curve.Preamp}, listed {string.Join(" | ", result.Skipped)}");
            }
        });
        await Case("Filter followed by 60,000 spaces ends within 200 ms", () =>
        {
            EqualizerApo.Parse(Peak()); // Not the time of the first use.
            string text = "Filter" + new string(' ', 60_000) + "x\n" + Peak();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = EqualizerApo.Parse(text);
            watch.Stop();
            Require(watch.ElapsedMilliseconds < 200, $"{watch.ElapsedMilliseconds} ms");
            Parsed(result, 1);
            Require(result.Skipped.Length == 1, "the line is not listed");
        });
        await Case("a flat curve survives Format and Parse", () =>
        {
            foreach (double preamp in new[] { 0, -6.5 })
            {
                var flat = new Curve([.. full.Bands.Select(b => b with { Gain = 0 })], preamp);
                var result = EqualizerApo.Parse(EqualizerApo.Format(flat));
                SameSound(flat, result.Curve, $"flat at {preamp}");
                Require(result.Skipped.IsEmpty, "skipped: " + string.Join(" | ", result.Skipped));
            }
        });
        await Case("Parse of Format sounds the same", () =>
        {
            var result = EqualizerApo.Parse(EqualizerApo.Format(full));
            SameSound(full, result.Curve, "round trip");
            Require(result.Skipped.IsEmpty, "skipped: " + string.Join(" | ", result.Skipped));
        });
    }
}
