using System.Globalization;
using static Check;

internal static class FormatChecks
{
    private static ApoDocument Read(string text) => EqualizerApo.Read(text) ?? throw new InvalidOperationException("too long");
    private static EqFit Fit(string text) => EqFit.Create(EqProfile.From(Read(text)), EqualizerLimits.TenBand, EqSteps.TenBand);

    internal static async Task RunAsync()
    {
        await Case("every filter type is read with Equalizer APO's meaning", () =>
        {
            var file = Read("""
                Filter 1: ON PK Fc 1000 Hz Gain -3.0 dB Q 1.41
                Filter 2: ON LSC Fc 105 Hz Gain 4.5 dB Q 0.7
                Filter 3: ON HSC 6 dB Fc 10000 Hz Gain -2 dB
                Filter 4: ON LS Fc 100 Hz Gain 3 dB
                Filter 5: ON LP Fc 8000 Hz
                Filter 6: ON HPQ Fc 30 Hz Q 0.5
                Filter 7: ON NO Fc 50 Hz
                Filter 8: OFF PK Gain 1 dB Q 2 Fc 60 Hz
                Filter 9: ON None
                """);
            ApoFilter[] expected =
            [
                new(ApoKind.Peak, 1000, -3, 1.41, Line: 1), new(ApoKind.LowShelf, 105, 4.5, .7, Line: 2),
                new(ApoKind.HighShelf, 10000, -2, null, .5, Line: 3), new(ApoKind.LowShelf, 100, 3, null, .9, Line: 4),
                new(ApoKind.LowPass, 8000, 0, Math.Sqrt(.5), Line: 5), new(ApoKind.HighPass, 30, 0, .5, Line: 6),
                new(ApoKind.Notch, 50, 0, 30, Line: 7), new(ApoKind.Peak, 60, 1, 2, Enabled: false, Line: 8)
            ];
            Require(file.Filters.SequenceEqual(expected), string.Join("\n", file.Filters));
            Require(file.Issues.IsEmpty, string.Join("\n", file.Issues));
        });
        foreach (var culture in new[] { "en-US", "ru-RU", "de-DE", "ar-SA" })
            await Case($"numbers mean the same under {culture}", () =>
            {
                var before = CultureInfo.CurrentCulture;
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                try
                {
                    foreach (var (text, hz, gain) in new[] { ("105", 105d, "-3.5"), ("105.5", 105.5, "-3,5"), ("1.000", 1000, "-3.50"), ("1,000", 1000, "-35e-1"),
                        ("12.500", 12500, "-3.5"), ("1\u00A0000", 1000, "-3.5"), ("1e3", 1000, "-3.5") })
                    {
                        var file = Read($"Preamp: -6,25 dB\r\nFilter: ON PK Fc {text} Hz Gain {gain} dB Q 1,5");
                        Require(file.Preamp == -6.25 && file.Filters is [{ Gain: -3.5, Quality: 1.5 } f] && f.Hertz == hz, $"{text}, {gain}: {string.Join(" ", file.Filters)}");
                        Require(!EqualizerApo.Format(file).Contains(','), "a comma was written");
                    }
                }
                finally { CultureInfo.CurrentCulture = before; }
            });
        foreach (var (line, reason) in new[]
        {
            ("Filter: ON AP Fc 900 Hz Q 0.7", ApoReason.FilterType), ("Filter: ON IIR Order 2 Coefficients 1 2 3 4 5 6", ApoReason.FilterType),
            ("Filter: ON PK Fc 100 Hz Gain 3 dB BW Oct 1", ApoReason.FilterType), ("Filter: ON LS 6dB Fc 50 Hz Gain 3 dB", ApoReason.FilterType),
            ("Filter: ON PK Fc 100 Hz Gain 3 dB", ApoReason.MissingValue), ("Filter: ON LSC Fc 100 Hz Q 1", ApoReason.MissingValue),
            ("Filter: ON PK Fc 1e999 Hz Gain 3 dB Q 1", ApoReason.Number), ("Filter: ON PK Fc 100 Hz Gain 3 dB Q -1", ApoReason.Number),
            ("Filter: ON PK Fc -100 Hz Gain 3 dB Q 1", ApoReason.Number), ("Filter: ON PK Fc 1.2.3 Hz Gain 3 dB Q 1", ApoReason.Number),
            ("Filter: ON PK Fc NaN Hz Gain 3 dB Q 1", ApoReason.Syntax), ("Filter: ON PK Fc 1 Hz Fc 2 Hz Gain 3 dB Q 1", ApoReason.Syntax),
            ("Channel: L", ApoReason.Scope), ("Device: Speakers", ApoReason.Scope), ("If: 1 == 1", ApoReason.Scope),
            ("Include: https://example.com/a.txt", ApoReason.External), (@"Include: \\server\share\a.txt", ApoReason.External),
            ("Convolution: room.wav", ApoReason.External), ("VSTPlugin: Library a.dll", ApoReason.External),
            ("GraphicEQ: 20 1; 1000 -2", ApoReason.Command), ("Eval: a=1", ApoReason.Command), ("hello", ApoReason.Syntax)
        })
            await Case($"refused as {reason}: {line}", () =>
            {
                var file = Read("# first\n" + line + "\nFilter: ON PK Fc 700 Hz Gain -2 dB Q 1");
                Require(file.Issues is [var issue] && issue == new ApoIssue(2, line, reason), string.Join(" ", file.Issues));
                Require(file.Filters is [{ Hertz: 700 }], "the next line was lost");
            });
        await Case("damaged and hostile text neither throws nor takes long", () =>
        {
            var random = new Random(8);
            string good = "Preamp: -3 dB\nFilter 1: ON PK Fc 1000 Hz Gain -3.0 dB Q 1.41\nFilter 2: ON LSC 12 dB Fc 105 Hz Gain 4.5 dB\n";
            EqualizerApo.Read(good);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 5000; i++)
            {
                var text = good.ToCharArray();
                for (int j = random.Next(1, 12); j > 0; j--) text[random.Next(text.Length)] = (char)random.Next(j % 2 == 0 ? 128 : 65536);
                var fit = Fit(new string(text));
                Require(fit.Curve?.Fits() != false, "a curve outside the limits");
            }
            Console.WriteLine($"  5000 damaged files in {timer.ElapsedMilliseconds} ms");
            foreach (string unit in new[] { "Filter: ON PK Fc 1 Hz Gain 1 dB Q 1\n", " ", "Filter: ON PK" + new string(' ', 400) + "x\n", "\n", "1,", "Filter: ON PK Fc 1 Hz Fc ", "Preamp: -1 dB\n" })
            {
                string text = string.Concat(Enumerable.Repeat(unit, EqualizerApo.MaxLength / unit.Length));
                timer.Restart();
                _ = Fit(text);
                Require(timer.ElapsedMilliseconds < 500, $"{timer.ElapsedMilliseconds} ms for {unit.Trim()}");
            }
            Require(EqualizerApo.Read(new string('x', EqualizerApo.MaxLength + 1)) == null, "too long");
        });
        await Case("the full export returns the same profile", () =>
        {
            var random = new Random(9);
            for (int i = 0; i < 500; i++)
            {
                var source = new EqProfile([.. Enumerable.Range(0, random.Next(1, 21)).Select(_ =>
                {
                    var type = (FilterType)random.Next(7);
                    bool shelf = type is FilterType.LowShelf or FilterType.HighShelf, slope = shelf && random.Next(2) == 0;
                    double q = .1 + random.NextDouble() * 9;
                    return new EqBand(type, random.Next(2) == 0 ? random.Next(20, 20000) : Math.Round(20 + random.NextDouble() * 19000, random.Next(1, 6)),
                        shelf || type == FilterType.Peak ? random.NextDouble() * 30 - 18 : 0, shelf ? null : q, slope ? random.Next(1, 13) / 12d : null,
                        random.Next(4) > 0, shelf && !slope ? q : null);
                })], random.NextDouble() * -96);
                var back = EqProfile.From(Read(EqualizerApo.Format(source.ToApo())));
                Require(back.Bands.Length == source.Bands.Length, "filters were lost");
                Near(back.PreampDb, source.PreampDb, 1e-12, "preamp");
                foreach (var (a, b) in source.Bands.Zip(back.Bands))
                {
                    Require(a.Type == b.Type && a.Enabled == b.Enabled && (a.ShelfSlope == null) == (b.ShelfSlope == null), $"{a} became {b}");
                    Near(b.Hz, a.Hz, 1e-9, "frequency");
                    Near(b.GainDb, a.GainDb, 1e-12, "gain");
                    Near(b.Q ?? b.ShelfQ ?? b.ShelfSlope!.Value, a.Q ?? a.ShelfQ ?? a.ShelfSlope!.Value, 1e-12, "Q or slope");
                }
            }
        });
        await Case("a device curve returns exactly from Equalizer APO text", () =>
        {
            for (int step = -4608; step <= 3072; step++) // Every gain the headset can hold.
            {
                var curve = new Curve([new(Shape.Peak, 1000, (26 + (step + 4608) % 2535) / 256d, step / 256d), .. Enumerable.Range(0, 9).Select(i => new Filter(Shape.Peak, 31 << i, 1, 1))], -(step + 4608) / 256d);
                var fit = Fit(EqualizerApo.Format(curve));
                var expected = curve.Bands.Where(b => b.Gain != 0).OrderBy(b => b.Hertz);
                Require(fit.Curve!.Preamp == curve.Preamp && fit.Curve.Bands.Where(b => b.Gain != 0).SequenceEqual(expected), $"step {step}");
            }
        });
        await Case("a fitted profile lists every change", () =>
        {
            var fit = Fit("Preamp: 3 dB\n" + """
                Filter: ON PK Fc 100.4 Hz Gain 3.3 dB Q 1.41
                Filter: ON LP Fc 8000 Hz
                Filter: OFF PK Fc 60 Hz Gain 9 dB Q 2
                Filter: ON PK Fc 15 Hz Gain 1 dB Q 1
                Filter: ON PK Fc 500 Hz Gain 15 dB Q 1
                Filter: ON HSC Fc 9000 Hz Gain 2 dB Q 1.41
                """);
            var kinds = fit.Deviations.Select(d => (d.Band, d.Kind)).ToArray();
            (int, DeviationKind)[] expected = [(-1, DeviationKind.Preamp), (0, DeviationKind.FrequencyRounded), (0, DeviationKind.QualityRounded),
                (0, DeviationKind.GainRounded), (1, DeviationKind.FilterType), (2, DeviationKind.Disabled), (3, DeviationKind.Frequency),
                (4, DeviationKind.Gain), (5, DeviationKind.Quality)];
            Require(kinds.SequenceEqual(expected), string.Join(" ", kinds));
            Require(!fit.Lossless && fit.Curve is { Preamp: 0 } curve && curve.Fits() && curve.Bands.Count(b => b.Gain != 0) == 1, "curve");
            Require(fit.Source.Bands is [{ Hz: 100.4, GainDb: 3.3 }, ..] && fit.Source.PreampDb == 3, "the source was changed");
            Require(fit.Differences is [{ MaxDb: > 10 } d] && d.Ranges.Length > 0, "the loss is not in the difference");
        });
        await Case("a file that fits has no loss and almost no difference", () =>
        {
            var fit = Fit("Preamp: -6.2 dB\nFilter: ON PK Fc 1000 Hz Gain -3.3 dB Q 1.41\nFilter: ON PK Fc 3000 Hz Gain 5.7 dB Q 4.32");
            Require(fit.Lossless && fit.Deviations.All(d => d.Kind is DeviationKind.GainRounded or DeviationKind.QualityRounded or DeviationKind.PreampRounded), "deviations");
            Require(fit.Differences is [{ MaxDb: < .02, Ranges.IsEmpty: true }], $"difference {fit.Differences[0].MaxDb}");
        });
        await Case("a shelf shows both readings of its Q", () =>
        {
            var fit = Fit("Filter: ON LSC Fc 105 Hz Gain 6 dB Q 0.7");
            Require(fit.Differences is [{ Reading: ShelfReading.Q, MaxDb: < .02 }, { Reading: ShelfReading.Slope }], "readings");
            Console.WriteLine($"  AutoEq low shelf 6 dB, Q 0.7: {fit.Differences[1].MaxDb:F2} dB off at {fit.Differences[1].MaxHz:F0} Hz if the headset reads Q as a slope");
            Require(fit.Differences[1].MaxDb is > .1 and < 1, "slope difference");
        });
        await Case("limits of other models are kept, and filters that are off never take a band from others", () =>
        {
            var limits = new EqualizerLimits(5, [Shape.Peak], 40, 16000, -6, 3, .5, 4, 1, -12, 0);
            var steps = new EqSteps(.5, .25, 1);
            var source = new EqProfile([new(FilterType.Peak, 100, 1, 1, Enabled: false), new(FilterType.LowShelf, 100, 1, ShelfQ: 1),
                .. Enumerable.Range(1, 6).Select(i => new EqBand(FilterType.Peak, i * 1000, 1.3, .9))], -2.4);
            var fit = EqFit.Create(source, limits, steps);
            Require(limits.Fits(fit.Curve!) && fit.Curve!.Preamp == -2 && fit.Curve.Bands.All(b => b is { Gain: 1.5, Quality: 1 }), string.Join(" ", fit.Curve!.Bands));
            Require(fit.Deviations.Single(d => d.Kind == DeviationKind.TooMany).Band == 7 && fit.Deviations.Single(d => d.Kind == DeviationKind.FilterType).Band == 1, "kinds");
            foreach (int bands in new[] { 1, 5, 8, 20 })
            {
                var flat = EqFit.Values(new([], 0), limits with { Bands = bands }, steps)!;
                Require((limits with { Bands = bands }).Fits(flat) && flat.Bands.All(b => b.Gain == 0), $"{bands} flat bands");
            }
            foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                var broken = EqFit.Create(new([new(FilterType.Peak, bad, 1, 1), new(FilterType.Peak, 100, bad, 1), new(FilterType.Peak, 100, 1, bad), new(FilterType.Peak, 100, 1, 1)], bad), limits, steps);
                Require(limits.Fits(broken.Curve!) && broken.Deviations.Count(d => d.Loss) == 4 && broken.Differences.IsEmpty, $"{bad} got through");
            }
            Require(EqFit.Create(new([new(FilterType.Notch, 100, 0, 1)], 0), limits, steps).Curve == null, "nothing left");
        });
        await Case("headroom is the worst case over rates and shelf readings", () =>
        {
            HeadroomReport Of(double preamp, params Filter[] bands) => CurveMath.Headroom(new([.. bands], preamp), EqualizerLimits.TenBand, EqSteps.TenBand);
            var one = Of(-2, new Filter(Shape.Peak, 1000, 1, 6));
            Near(one.PeakDb, 4, 1e-6, "peak");
            Near(one.HeadroomDb, -4, 1e-6, "headroom");
            Require(one.Risk && one.Enough && one.SuggestedPreampDb is <= -7 and > -7 - 2d / 256, $"suggested {one.SuggestedPreampDb}");
            Near(Of(0, new Filter(Shape.Peak, 1000, 1, .25)).SuggestedPreampDb, -.5, 1d / 128, "a small boost keeps a small margin");
            var cut = Of(-5, new Filter(Shape.Peak, 1000, 1, -6));
            Require(!cut.Risk && cut.SuggestedPreampDb == 0, "a cut needs no preamp");
            var shelf = Of(0, new Filter(Shape.LowShelf, 1000, 1, 6));
            Require(shelf.Reading == ShelfReading.Q && shelf.PeakDb > 6.2, "overshoot of Q 1");
            Require(!Of(0, [.. Enumerable.Repeat(new Filter(Shape.Peak, 1000, 1, 12), 10)]).Enough, "-120 dB is out of reach");
        });
        await Case("compared responses share their frequencies", () =>
        {
            var a = MathChecks.Eq(48000, -3, new EqBand(FilterType.Peak, 1000, 6, 1));
            var b = MathChecks.Eq(48000, 0);
            var both = CurveMath.Compare(a, b, 20, 20000, 512);
            Require(both.Hz.Length == 512 && both.Hz[0] == 20 && both.Hz[^1] == 20000, "grid");
            for (int i = 0; i < 512; i++) Require(both.A[i] == a.At(both.Hz[i]) && both.DifferenceDb[i] == both.B[i] - both.A[i], "values");
        });
    }
}
