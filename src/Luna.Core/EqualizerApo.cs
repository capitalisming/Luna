using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Luna.Core;

/// <param name="More">How many further lines were skipped than Skipped lists.</param>
public sealed record ApoResult(Curve? Curve, ImmutableArray<string> Skipped, int More = 0);

/// <summary>The part of the Equalizer APO text format that a ten-band curve can hold. Nothing is clamped:
/// a line that does not fit is reported instead.</summary>
public static partial class EqualizerApo
{
    private const int Bands = 10;
    private static readonly int[] Spare = [31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    [GeneratedRegex(@"^Filter(?:\s*\d+)?\s*:\s*(?<state>ON|OFF)\b\s*(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Line();
    [GeneratedRegex(@"^(?<type>PK|PEQ|LSC|HSC)\s+Fc\s+(?<hz>[\d.]+)\s*Hz\s+Gain\s+(?<gain>[+-]?[\d.]+)\s*dB\s+Q\s+(?<q>[\d.]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Band();
    [GeneratedRegex(@"^Preamp\s*:\s*(?<gain>[+-]?[\d.]+)\s*dB$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Level();

    public static ApoResult Parse(string text)
    {
        if (text.Length > 65536) return new(null, []);
        var filters = new List<Filter>();
        var skipped = ImmutableArray.CreateBuilder<string>();
        double preamp = 0;
        int more = 0;
        foreach (string raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var filter = Line().Match(line);
            if (filter.Success && filter.Groups["state"].Value.Equals("OFF", StringComparison.OrdinalIgnoreCase)) continue;
            if (filter.Success && filters.Count < Bands && Read(filter.Groups["rest"].Value) is { } band) filters.Add(band);
            else if (Level().Match(line) is { Success: true } level && Number(level, "gain") is { } value &&
                preamp + value is >= -96 and <= 0) preamp += value; // Equalizer APO adds them up.
            else if (skipped.Count < 20) skipped.Add(line.Length > 120 ? line[..120] : line);
            else more++;
        }
        if (filters.Count == 0) return new(null, skipped.ToImmutable(), more);
        // Unused bands stay flat, away from the frequencies in use.
        foreach (int hz in Spare.OrderByDescending(hz => filters.Min(f => Math.Abs(Math.Log((double)f.Hertz / hz)))).Take(Bands - filters.Count))
            filters.Add(new(Shape.Peak, hz, 1, 0));
        return new(new([.. filters.OrderBy(f => f.Hertz)], preamp), skipped.ToImmutable(), more);
    }

    private static double? Number(Match match, string group) =>
        double.TryParse(match.Groups[group].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out double value) ? value : null;

    private static Filter? Read(string text)
    {
        var match = Band().Match(text.Trim());
        if (!match.Success) return null;
        var shape = match.Groups["type"].Value.ToUpperInvariant() switch { "LSC" => Shape.LowShelf, "HSC" => Shape.HighShelf, _ => Shape.Peak };
        // The frequency is whole on the headset. Check it before rounding, so 19.6 Hz is not taken for 20.
        return Number(match, "hz") is >= 20 and <= 20000 and var hz && Number(match, "gain") is { } gain && Number(match, "q") is { } q &&
            new Filter(shape, (int)Math.Round(hz), q, gain) is var band && band.Fits() ? band : null;
    }

    public static string Format(Curve curve)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Preamp: {curve.Preamp:0.0###} dB");
        int number = 0;
        foreach (var band in curve.Bands.Where(b => b.Gain != 0).DefaultIfEmpty(curve.Bands[0]))
        {
            string type = band.Shape switch { Shape.LowShelf => "LSC", Shape.HighShelf => "HSC", _ => "PK" };
            text.AppendLine(CultureInfo.InvariantCulture, $"Filter {++number}: ON {type} Fc {band.Hertz} Hz Gain {band.Gain:0.0###} dB Q {band.Quality:0.0###}");
        }
        return text.ToString();
    }
}
