using System.Collections.Immutable;
using Luna.Core;

namespace Luna.Audio;

/// <summary>The steps in which a device stores its values. Frequencies are whole.</summary>
public sealed record EqSteps(double Gain, double Quality, double Preamp)
{
    /// <summary>Belongs to <see cref="EqualizerLimits.TenBand"/>. Read back from a GM01 Pro.</summary>
    public static EqSteps TenBand { get; } = new(1d / 256, 1d / 256, 1d / 256);
}

public enum DeviationKind
{
    /// <summary>A switched off filter. It sounds the same and takes a flat band if one is free.</summary>
    Disabled,
    /// <summary>The device has no such filter. Left out.</summary>
    FilterType,
    /// <summary>All bands are taken. Left out.</summary>
    TooMany,
    /// <summary>Outside the limits. The whole filter is left out, never clamped.</summary>
    Frequency, Gain, Quality,
    /// <summary>The device cannot hold the preamp. Its highest allowed value up to 0 dB is used.</summary>
    Preamp,
    /// <summary>The nearest step was taken.</summary>
    FrequencyRounded, GainRounded, QualityRounded, PreampRounded
}

/// <param name="Band">Position in the source profile, or -1 for the preamp.</param>
/// <param name="Used">The value in the curve, null if the filter was left out.</param>
public readonly record struct Deviation(DeviationKind Kind, int Band, double? Wanted, double? Used)
{
    /// <summary>Whether the sound changes by more than a step.</summary>
    public bool Loss => Kind is DeviationKind.FilterType or DeviationKind.TooMany or DeviationKind.Frequency or DeviationKind.Gain or
        DeviationKind.Quality or DeviationKind.Preamp;
}

/// <summary>How far the fitted curve is from the source between 20 Hz and 20 kHz. Calculated at 48 kHz.</summary>
/// <param name="Ranges">Where the difference exceeds <see cref="EqFit.NoticeableDb"/>.</param>
public sealed record FitDifference(ShelfReading Reading, double MaxDb, double MaxHz, double MeanDb, ImmutableArray<(double From, double To)> Ranges);

/// <summary>A profile brought to what a device can hold. Calculating it sends nothing to any device.</summary>
/// <param name="Curve">Ready to be applied, or null if no filter of the source is left.</param>
/// <param name="Differences">One entry per possible reading of a shelf's Q. Empty if the source cannot be calculated.</param>
public sealed record EqFit(EqProfile Source, Curve? Curve, ImmutableArray<Deviation> Deviations, ImmutableArray<FitDifference> Differences)
{
    /// <summary>A threshold for the report, not a limit of hearing.</summary>
    public const double NoticeableDb = .5;
    private const int Rate = 48000;

    public bool Lossless => Curve != null && !Deviations.Any(d => d.Loss);

    private static double Round(double value, double step) => Math.Round(value / step, MidpointRounding.AwayFromZero) * step;

    /// <summary>Only the values, for a draft that is being edited. Create adds the differences.</summary>
    public static Curve? Values(EqProfile source, EqualizerLimits limits, EqSteps steps) => Values(source, limits, steps, []);

    public static EqFit Create(EqProfile source, EqualizerLimits limits, EqSteps steps)
    {
        var deviations = ImmutableArray.CreateBuilder<Deviation>();
        var curve = Values(source, limits, steps, deviations);
        return new(source, curve, [.. deviations.OrderBy(d => d.Band)], curve == null ? [] : Compare(source, curve));
    }

    private static Curve? Values(EqProfile source, EqualizerLimits limits, EqSteps steps, IList<Deviation> deviations)
    {
        var bands = new List<Filter>();
        // Filters that are on come first, so one that is off never takes the last band.
        foreach (bool on in new[] { true, false })
            for (int i = 0; i < source.Bands.Length; i++)
            {
                if (source.Bands[i].Enabled != on) continue;
                var notes = new List<Deviation>();
                var band = Fit(source.Bands[i], i, limits, steps, notes);
                if (on && band != null && bands.Count == limits.Bands)
                {
                    notes = [new(DeviationKind.TooMany, i, null, null)];
                    band = null;
                }
                if (!on)
                {
                    notes = [new(DeviationKind.Disabled, i, null, null)];
                    if (bands.Count == limits.Bands) band = null;
                }
                foreach (var note in notes) deviations.Add(note);
                if (band is { } value) bands.Add(on ? value : value with { Gain = 0 });
            }

        double preamp = source.PreampDb;
        if (!(preamp >= limits.MinPreamp && preamp <= limits.MaxPreamp))
        {
            preamp = Math.Clamp(0, limits.MinPreamp, limits.MaxPreamp);
            deviations.Add(new(DeviationKind.Preamp, -1, source.PreampDb, preamp));
        }
        else
        {
            preamp = Math.Clamp(Round(preamp, steps.Preamp), limits.MinPreamp, limits.MaxPreamp);
            if (preamp != source.PreampDb) deviations.Add(new(DeviationKind.PreampRounded, -1, source.PreampDb, preamp));
        }
        if (source.Bands.Length > 0 && bands.Count == 0) return null;
        return new([.. bands.Concat(Flat(limits, bands)).OrderBy(b => b.Hertz)], preamp);
    }

    private static Filter? Fit(EqBand band, int index, EqualizerLimits limits, EqSteps steps, List<Deviation> notes)
    {
        Filter? Refuse(DeviationKind kind, double? wanted)
        {
            notes.Clear();
            notes.Add(new(kind, index, wanted, null));
            return null;
        }
        Shape? shape = band.Type switch
        {
            FilterType.Peak => Shape.Peak,
            FilterType.LowShelf => Shape.LowShelf,
            FilterType.HighShelf => Shape.HighShelf,
            _ => null
        };
        // A slope would need a Q that also depends on the gain. That is another filter, so it is not made up here.
        if (shape is not { } known || !limits.Shapes.Contains(known) || (band.Q ?? band.ShelfQ) is not { } q) return Refuse(DeviationKind.FilterType, null);
        double highest = known == Shape.Peak ? limits.MaxQuality : limits.MaxShelfQuality;
        // Checked before rounding, so that 19.6 Hz is not taken for 20.
        if (!(band.Hz >= limits.MinHertz && band.Hz <= limits.MaxHertz)) return Refuse(DeviationKind.Frequency, band.Hz);
        if (!(band.GainDb >= limits.MinGain && band.GainDb <= limits.MaxGain)) return Refuse(DeviationKind.Gain, band.GainDb);
        if (!(q >= limits.MinQuality && q <= highest)) return Refuse(DeviationKind.Quality, q);

        double Near(double value, double step, double low, double high, DeviationKind kind)
        {
            double used = Round(value, step);
            // The nearest step can lie just outside a limit that is not a step itself.
            if (used < low) used = Math.Ceiling(low / step) * step;
            if (used > high) used = Math.Floor(high / step) * step;
            if (used != value) notes.Add(new(kind, index, value, used));
            return used;
        }
        return new(known, (int)Near(band.Hz, 1, limits.MinHertz, limits.MaxHertz, DeviationKind.FrequencyRounded),
            Near(q, steps.Quality, limits.MinQuality, highest, DeviationKind.QualityRounded),
            Near(band.GainDb, steps.Gain, limits.MinGain, limits.MaxGain, DeviationKind.GainRounded));
    }

    // Bands without a use stay flat, away from the frequencies in use.
    private static IEnumerable<Filter> Flat(EqualizerLimits limits, List<Filter> used)
    {
        var shape = limits.Shapes.Contains(Shape.Peak) ? Shape.Peak : limits.Shapes[0];
        return Enumerable.Range(0, limits.Bands)
            .Select(i => Math.Round(31.25 * Math.Pow(512, limits.Bands == 1 ? .5 : i / (limits.Bands - 1d)), MidpointRounding.AwayFromZero))
            .Select(hz => (int)Math.Clamp(hz, limits.MinHertz, limits.MaxHertz))
            .OrderByDescending(hz => used.Count == 0 ? 0 : used.Min(b => Math.Abs(Math.Log((double)b.Hertz / hz))))
            .Take(limits.Bands - used.Count)
            .Select(hz => new Filter(shape, hz, 1, 0));
    }

    private static ImmutableArray<FitDifference> Compare(EqProfile source, Curve curve)
    {
        if (source.Response(Rate) is not { } wanted) return [];
        return [.. CurveMath.Readings(curve).Select(reading =>
        {
            var (hz, _, _, difference) = CurveMath.Compare(wanted, CurveMath.Response(curve, Rate, reading));
            int max = 0;
            var ranges = ImmutableArray.CreateBuilder<(double, double)>();
            int start = -1;
            for (int i = 0; i <= hz.Length; i++)
            {
                bool far = i < hz.Length && Math.Abs(difference[i]) > NoticeableDb;
                if (far && start < 0) start = i;
                if (!far && start >= 0) { ranges.Add((hz[start], hz[i - 1])); start = -1; }
                if (i < hz.Length && Math.Abs(difference[i]) > Math.Abs(difference[max])) max = i;
            }
            return new FitDifference(reading, Math.Abs(difference[max]), hz[max], difference.Average(Math.Abs), ranges.ToImmutable());
        })];
    }
}
