using Luna.Core;
using Luna.Devices.Moondrop;

// Real response peak: the math, the write guard and the order of writes. In-memory streams only.
internal static class PreampChecks
{
    private const double Step = 1d / 256, Limit = Step + 1e-9;

    private static void Require(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("Preamp: " + what);
    }

    // Ten bands. Unused ones are flat peaks.
    internal static Curve Make(double preamp, params Filter[] used)
    {
        int[] idle = [31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
        return SoundProfiles.Normalize(new([.. Enumerable.Range(0, 10)
            .Select(i => i < used.Length ? used[i] : new Filter(Shape.Peak, idle[i], 1, 0))], preamp));
    }

    internal static Filter Peaking(int hz, double gain, double q = 1) => new(Shape.Peak, hz, q, gain);
    private static Filter Low(int hz, double gain, double q = 1) => new(Shape.LowShelf, hz, q, gain);
    private static Filter High(int hz, double gain, double q = 1) => new(Shape.HighShelf, hz, q, gain);

    private static Curve Studio(double preamp) => Make(preamp,
        Peaking(26, 1.6, .65), Peaking(55, 1.8, .75), Peaking(110, .3), Peaking(230, -1.1, .8), Peaking(460, .2),
        Peaking(930, .55), Peaking(2000, 2.5, 1.4), Peaking(4100, .7), Peaking(8800, .2), Peaking(16500, 0));

    private static void MathChecks()
    {
        void Peak(Curve curve, string name, double? exact = null)
        {
            double expected = PeakOracle.Peak(curve), actual = SoundProfiles.Peak(curve);
            Require(exact == null || System.Math.Abs(expected - exact.Value) < .01, "oracle " + name);
            Require(System.Math.Abs(actual - expected) < .01, $"peak of {name}: {actual}, expected {expected}");
        }

        Require(System.Math.Abs(SoundProfiles.Peak(Make(0))) < 1e-9 &&
            System.Math.Abs(SoundProfiles.Peak(Make(-6)) + 6) < 1e-9, "flat peak is the preamp");
        Peak(Make(-2, Peaking(1000, 6)), "single peak with preamp", 4);
        var distant = Make(0, Peaking(31, 6, 4), Peaking(8000, 6, 4));
        Peak(distant, "distant peaks");
        Require(SoundProfiles.Peak(distant) < 6.5, "distant peaks do not add up");
        Peak(Make(0, Peaking(1000, 6), Peaking(1000, 6)), "equal peaks", 12);
        Peak(Make(0, Peaking(5000, 12, 10)), "narrow peak", 12);
        Peak(Make(0, Peaking(20000, 6)), "peak at 20 kHz", 6);
        Peak(Make(0, Peaking(16000, 6), Peaking(20000, 6)), "peaks near Nyquist");
        Peak(Make(0, Low(20, 12, .5)), "gain below 20 Hz", 12);
        Peak(Make(0, High(20000, 12, .5)), "gain up to Nyquist", 12);
        foreach (var (shelf, name) in new[] { (Low(1000, 6), "low shelf"), (High(4000, 6), "high shelf") })
        {
            Peak(Make(0, shelf), name + " with ordinary Q");
            Require(SoundProfiles.Peak(Make(0, shelf)) > 6.2, name + " overshoot counted");
        }
        foreach (var shelf in new[] { Low(1000, -12), High(4000, -12) })
        {
            var pair = Make(0, shelf, shelf);
            Peak(pair, "two cut shelves " + shelf.Shape);
            Require(SoundProfiles.Peak(pair) > 1, "cut shelves exceed 0 dB");
        }

        void Auto(Curve curve, string name)
        {
            double actual = SoundProfiles.AutoPreamp(curve), p = PeakOracle.Peak(curve with { Preamp = 0 });
            double ideal = p <= 1e-6 ? 0 : System.Math.Max(-96, -(p + System.Math.Min(1, p)));
            Require(actual <= ideal + 1e-6 && actual >= ideal - Step - 1e-6, $"auto preamp of {name}: {actual}, ideal {ideal}");
            Require(actual * 256 == System.Math.Floor(actual * 256), "auto preamp is on the 1/256 grid: " + name);
            var report = Luna.Audio.CurveMath.Headroom(curve, EqualizerLimits.TenBand, Luna.Audio.EqSteps.TenBand);
            Require(System.Math.Abs(report.SuggestedPreampDb - actual) <= Step, $"headroom report of {name}: {report.SuggestedPreampDb}, auto preamp {actual}");
        }

        Require(SoundProfiles.AutoPreamp(Make(0)) == 0 && SoundProfiles.AutoPreamp(Make(-30)) == 0, "flat needs no preamp");
        Require(SoundProfiles.AutoPreamp(Make(-5, Peaking(1000, -6))) == 0, "cuts need no preamp");
        Auto(Make(0, Peaking(1000, 6)), "single boost");
        Auto(Make(0, Peaking(1000, .25)), "small boost");
        Auto(Make(0, Peaking(31, 6, 4), Peaking(8000, 6, 4)), "distant boosts");
        Auto(Make(0, Low(1000, -12), Low(1000, -12)), "cut shelves");
        Require(SoundProfiles.AutoPreamp(Make(0, [.. Enumerable.Repeat(Peaking(1000, 12), 10)])) == -96, "lowest preamp");
        Require(SoundProfiles.AutoPreamp(Studio(0)) == SoundProfiles.AutoPreamp(Studio(-30)), "own preamp ignored");
        Auto(Studio(0), "Studio");
        Require(System.Math.Abs(SoundProfiles.AutoPreamp(Studio(0)) + 3.84) < .02, "Studio preamp");

        // The highest level can lie above 22 kHz, which only the 96 kHz response reaches.
        foreach (var (curve, name) in AboveAudio())
        {
            Peak(curve, name);
            double auto = SoundProfiles.AutoPreamp(curve), left = PeakOracle.Peak(curve with { Preamp = auto });
            Require(left <= 1e-6, $"auto preamp of {name} leaves {left:F3} dB");
        }

        void Loud(Curve curve, string name)
        {
            double actual = SoundProfiles.Loudness(curve), expected = PeakOracle.Loudness(curve);
            Require(System.Math.Abs(actual - expected) < .15, $"loudness of {name}: {actual}, expected {expected}");
        }

        Require(System.Math.Abs(SoundProfiles.Loudness(Make(0))) < 1e-6 &&
            System.Math.Abs(SoundProfiles.Loudness(Make(-6)) + 6) < 1e-6, "flat loudness is the preamp");
        Loud(Studio(-7.85), "Studio");
        Require(System.Math.Abs(SoundProfiles.Loudness(Studio(-7.85)) + 6.9) < .2, "Studio loudness");
        Loud(Make(0, Peaking(31, 12, 2)), "bass boost");
        Loud(Make(0, Peaking(4000, 12, 2)), "presence boost");
        Loud(Make(-3, Peaking(100, -12, .5), Peaking(8000, 6)), "mixed");
    }

    private static (Curve, string)[] AboveAudio() =>
    [
        (Make(0, Low(20000, -12), Peaking(16000, 12, .3)), "low shelf 20 kHz under a wide 16 kHz peak"),
        (Make(0, Low(18000, -12), Peaking(14000, 12, .3)), "low shelf 18 kHz under a wide 14 kHz peak"),
        (Make(0, Low(20000, -12), Peaking(20000, 12, .3)), "low shelf under a wide peak at 20 kHz"),
        (Make(0, High(20000, 12)), "high shelf boost at 20 kHz"),
        (Make(0, High(20000, 12), Peaking(20000, 6, .3)), "high shelf and wide peak at 20 kHz"),
    ];

    private static async Task Guard(Curve target, bool accepted, string name)
    {
        var flat = SoundProfiles.Encode(Make(0));
        var to = SoundProfiles.Encode(target);
        var device = new ConfigurationChecks.Device { Snapshot = flat };
        try
        {
            var result = await Gm01Configuration.ApplyCoreAsync(device, flat, to, false, default);
            Require(accepted, name + " was accepted");
            Require(result == UpdateResult.Applied && Gm01Profiles.Same(device.Snapshot, to), name + " not applied");
        }
        catch (DeviceException e)
        {
            Require(!accepted && e.Fault == Fault.Invalid && device.Writes == 0, $"{name} gave {e.Fault}");
        }
    }

    // Applies one change and checks every state the device went through.
    private static async Task<ConfigurationChecks.Device> Transition(Curve from, Curve to, Func<Curve, double> peak,
        string name, int failAt = -1, int failAfter = -1, int failVerify = -1,
        bool bandReply = false)
    {
        var initial = SoundProfiles.Encode(from);
        var target = SoundProfiles.Encode(to);
        var device = new ConfigurationChecks.Device { Snapshot = initial, FailAt = failAt, FailAfter = failAfter };
        if (failVerify >= 0)
        {
            bool done = false;
            // A readback reply: of a band or of the preamp, whichever comes first.
            device.GarbleIf = command => !done && (command == 9 || command == 35 && !bandReply) &&
                device.Writes >= failVerify && (done = true);
        }
        UpdateResult result;
        try { result = await Gm01Configuration.ApplyCoreAsync(device, initial, target, false, default); }
        catch (DeviceException e) { throw new InvalidOperationException($"Preamp: {name} threw {e.Fault}"); }
        foreach (var state in device.States.Distinct())
        {
            double level = peak(SoundProfiles.Decode(state));
            Require(level <= Limit, $"{name}: a state reached {level:F2} dB (fail {failAt}/{failAfter}/{failVerify})");
        }
        bool failed = failAt >= 0 || failAfter >= 0 || failVerify >= 0;
        Require(result == (failed ? UpdateResult.Restored : UpdateResult.Applied), $"{name}: result {result}");
        Require(Gm01Profiles.Same(device.Snapshot, failed ? initial : target), name + ": final state");
        return device;
    }

    private static async Task<ConfigurationChecks.Device> Every(Curve from, Curve to, string name)
    {
        var clean = await Transition(from, to, PeakOracle.Peak, name);
        var runs = new List<Task>();
        for (int i = 1; i <= clean.Writes; i++)
        {
            runs.Add(Transition(from, to, PeakOracle.Peak, name, failAt: i));
            runs.Add(Transition(from, to, PeakOracle.Peak, name, failAfter: i));
        }
        runs.Add(Transition(from, to, PeakOracle.Peak, name, failVerify: clean.Writes));
        int lastBand = clean.Log.Select(e => e.Op).Where(o => o.StartsWith('W')).ToList().FindLastIndex(o => o.StartsWith("W9.")) + 1;
        runs.Add(Transition(from, to, PeakOracle.Peak, name, failVerify: lastBand, bandReply: true));
        await Task.WhenAll(runs);
        return clean;
    }

    private static async Task OrderAsync()
    {
        var masked = Make(0, Peaking(1000, 12), Peaking(1000, -12));
        var boost = Make(-6, Peaking(1000, 6));

        // The boost and its mask move together. No single write order is safe without extra headroom.
        async Task Moved()
        {
            var device = await Every(masked, Make(0, Peaking(4000, 12), Peaking(4000, -12)), "masked boost moved");
            Require(device.States[0].PreampDb < 0 && device.States[0].Bands.SequenceEqual(SoundProfiles.Encode(masked).Bands),
                "preamp is lowered before the first band");
            Require(device.States[^1].PreampDb == 0 && device.States[^2].PreampDb < 0, "target preamp is written last");
        }

        // Changes that are safe as they are keep their write count.
        async Task Count(Curve from, Curve to, int writes, string name) =>
            Require((await Every(from, to, name)).Writes == writes, $"{name} takes {writes} writes");

        await Task.WhenAll(Moved(),
            Every(masked, Make(0, Peaking(1000, -12), Peaking(1000, 12)), "masked boost swapped"),
            Every(masked, Make(-6, Peaking(2000, 6)), "masked boost replaced"),
            Count(Make(0), boost, 2, "boost with preamp"),
            Count(boost, Make(0), 2, "boost removal"),
            Count(Make(0), Make(0, Peaking(1000, -3)), 1, "single cut"));
    }

    private static async Task RandomAsync()
    {
        var random = new Random(20261231);
        int[] frequencies = [60, 250, 1000, 1100, 4000, 12000];
        Filter Any()
        {
            var shape = random.Next(4) switch { 0 => Shape.LowShelf, 1 => Shape.HighShelf, _ => Shape.Peak };
            return new(shape, frequencies[random.Next(frequencies.Length)], random.Next(2) == 0 ? .5 : 1,
                random.Next(-24, 25) / 2d);
        }
        Filter[] Bands()
        {
            var first = Any();
            var second = random.Next(2) == 0 ? first with { Gain = -first.Gain } : Any(); // Often a mask.
            return [first, second, Any()];
        }
        Curve Tight(Filter[] bands)
        {
            double p = SoundProfiles.Peak(Make(0, bands));
            return Make(p <= 0 ? 0 : System.Math.Floor(-p * 256) / 256, bands);
        }

        var cases = new List<(Curve From, Curve To, int FailAt)>();
        for (int i = 0; i < 200; i++)
        {
            var from = Bands();
            var to = random.Next(2) == 0 ? Bands() : from.Reverse().ToArray();
            var (a, b) = (Tight(from), Tight(to));
            if (!a.Bands.SequenceEqual(b.Bands)) cases.Add((a, b, i % 2 == 0 ? -1 : 1));
        }
        await Task.WhenAll(cases.Select((c, i) => Task.Run(() =>
            Transition(c.From, c.To, SoundProfiles.Peak, "random " + i, failAt: c.FailAt))));
    }

    internal static async Task RunAsync()
    {
        MathChecks();
        await Task.WhenAll(
            Guard(Studio(SoundProfiles.AutoPreamp(Studio(0))), true, "Studio at its automatic preamp"),
            Guard(Make(-6, Peaking(1000, 6)), true, "covered boost"),
            Guard(Make(-7, Peaking(31, 6, 4), Peaking(8000, 6, 4)), true, "distant boosts below the sum"),
            Guard(Make(-6 + 3 * Step, Peaking(1000, 6)), false, "boost above the limit"),
            Guard(Make(0, Peaking(1000, 2)), false, "uncovered boost"),
            // -7.345 on the device grid. The audible part stays below 0 dB, the part near 27 kHz reaches +2 dB.
            Guard(AboveAudio()[0].Item1 with { Preamp = -1880 * Step }, false, "level above 22 kHz"),
            Guard(Make(0, Low(1000, -12), Low(1000, -12)), false, "overshooting low shelves"),
            Guard(Make(0, High(4000, -12), High(4000, -12)), false, "overshooting high shelves"));
        await OrderAsync();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await RandomAsync();
        Console.WriteLine($"Response peak, write guard and write order passed. Random transitions {timer.Elapsed.TotalSeconds:F1} s.");
    }
}
