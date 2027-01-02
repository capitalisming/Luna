using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Luna.Core;

/// <param name="More">How many further lines were skipped than Skipped lists.</param>
public sealed record ApoResult(Curve? Curve, ImmutableArray<string> Skipped, int More = 0);

public enum ApoKind { Peak, LowShelf, HighShelf, LowPass, HighPass, BandPass, Notch }

/// <summary>One filter as the file states it, before any device limits.</summary>
/// <param name="Quality">The ordinary Q. Equalizer APO reads it that way for shelves too. Null if a shelf has a slope.</param>
/// <param name="Slope">The cookbook's shelf slope S, where 1 is 12 dB per octave.</param>
public readonly record struct ApoFilter(ApoKind Kind, double Hertz, double Gain, double? Quality, double? Slope = null,
    bool Enabled = true, int Line = 0);

/// <summary>Why a line of a file has no effect. Scope and External also question the lines after it: Equalizer APO
/// would apply them to one channel or device only, or add what another file says.</summary>
public enum ApoReason { Syntax, FilterType, Number, MissingValue, Command, Scope, External }
public readonly record struct ApoIssue(int Line, string Text, ApoReason Reason);

/// <param name="Preamp">The sum of all Preamp lines. Not limited to what a device can hold.</param>
/// <param name="More">How many further issues there are than Issues lists.</param>
public sealed record ApoDocument(ImmutableArray<ApoFilter> Filters, double Preamp, ImmutableArray<ApoIssue> Issues, int More = 0);

/// <summary>The Equalizer APO text format, also written by AutoEq. Files are only read as text: no command runs, and no
/// other file is opened. Nothing is clamped or turned into another filter. What does not fit is reported instead.</summary>
public static partial class EqualizerApo
{
    public const int MaxLength = 65536;
    private const int Bands = 10, MaxLine = 500, Listed = 20;
    private static readonly int[] Spare = [31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    private const string Value = @"[-+\d.,eE\u00A0]+";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    [GeneratedRegex(@"^Filter(?:\s*\d+)?\s*:\s*(?<state>ON|OFF)\b\s*(?<rest>.*)$", Options)]
    private static partial Regex Line();
    [GeneratedRegex(@"^(?<type>[a-z]+)(?:\s+(?<slope>" + Value + @")\s*dB)?(?:\s+(?:Fc\s*(?<hz>" + Value + @")\s*Hz|Gain\s*(?<gain>" +
        Value + @")\s*dB|Q\s*(?<q>" + Value + @")|(?<bw>BW\s+Oct)\s*" + Value + @"))*$", Options)]
    private static partial Regex Band();
    [GeneratedRegex(@"^Preamp\s*:\s*(?<gain>" + Value + @")\s*(?:dB)?$", Options)]
    private static partial Regex Level();
    [GeneratedRegex(@"^(?<name>[a-z]+)\s*\d*\s*:", Options)]
    private static partial Regex Command();

    /// <summary>A line with a meaning. At most one of Filter, Preamp and Reason is set.</summary>
    private readonly record struct Entry(int Number, string Text, ApoFilter? Filter = null, double? Preamp = null, ApoReason? Reason = null);

    private static IEnumerable<Entry> Scan(string text)
    {
        int number = 0;
        foreach (string raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            number++;
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var entry = new Entry(number, line.Length > 120 ? line[..120] : line);
            if (line.Length > MaxLine) { yield return entry with { Reason = ApoReason.Syntax }; continue; }
            if (Line().Match(line) is { Success: true } match)
            {
                bool on = match.Groups["state"].Value.Equals("ON", StringComparison.OrdinalIgnoreCase);
                var reason = Read(match.Groups["rest"].Value.Trim(), out var filter);
                if (reason == null) yield return entry with { Filter = filter with { Enabled = on, Line = number } };
                // A switched off filter changes nothing, whatever it says. Room EQ Wizard writes None for an empty slot.
                else if (on && !match.Groups["rest"].Value.Trim().Equals("None", StringComparison.OrdinalIgnoreCase))
                    yield return entry with { Reason = reason };
            }
            else if (Level().Match(line) is { Success: true } level)
                yield return Number(level.Groups["gain"]) is { } gain ? entry with { Preamp = gain } : entry with { Reason = ApoReason.Number };
            else
                yield return entry with
                {
                    Reason = Command().Match(line).Groups["name"].Value.ToUpperInvariant() switch
                    {
                        "" or "FILTER" or "PREAMP" => ApoReason.Syntax,
                        "DEVICE" or "CHANNEL" or "STAGE" or "IF" or "ELSEIF" or "ELSE" or "ENDIF" => ApoReason.Scope,
                        "INCLUDE" or "CONVOLUTION" or "VSTPLUGIN" => ApoReason.External,
                        _ => ApoReason.Command
                    }
                };
        }
    }

    // Independent of the language of Windows. A comma is a decimal mark, as in Equalizer APO.
    private static double? Number(Group group) => double.TryParse(group.Value.Replace("\u00A0", "").Replace(',', '.'),
        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
        CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;

    private static double? Hertz(Group group)
    {
        string text = group.Value.Replace("\u00A0", "");
        // Equalizer APO takes "1.000" and "1,000" for one thousand, because Room EQ Wizard writes it.
        bool thousands = text.Length >= 5 && text[^4] is '.' or ',' && !text.Contains('e', StringComparison.OrdinalIgnoreCase);
        return Number(group) * (thousands ? 1000 : 1);
    }

    private static ApoReason? Read(string text, out ApoFilter filter)
    {
        filter = default;
        string type = text.Split(' ', '\t')[0].ToUpperInvariant();
        ApoKind? known = type switch
        {
            "PK" or "PEQ" or "MODAL" => ApoKind.Peak,
            "LS" or "LSC" => ApoKind.LowShelf,
            "HS" or "HSC" => ApoKind.HighShelf,
            "LP" or "LPQ" => ApoKind.LowPass,
            "HP" or "HPQ" => ApoKind.HighPass,
            "BP" => ApoKind.BandPass,
            "NO" => ApoKind.Notch,
            _ => null
        };
        if (known is not { } kind) return type.Length == 0 ? ApoReason.Syntax : ApoReason.FilterType;
        var match = Band().Match(text);
        Group hz = match.Groups["hz"], gain = match.Groups["gain"], q = match.Groups["q"], slope = match.Groups["slope"];
        if (!match.Success || hz.Captures.Count > 1 || gain.Captures.Count > 1 || q.Captures.Count > 1) return ApoReason.Syntax;
        // A bandwidth equals no fixed Q: the conversion depends on the sample rate.
        if (match.Groups["bw"].Success) return ApoReason.FilterType;
        bool shelf = kind is ApoKind.LowShelf or ApoKind.HighShelf, level = shelf || kind == ApoKind.Peak;
        if (slope.Success && (!shelf || q.Success)) return ApoReason.Syntax;
        // LS and HS with a slope or Q give the corner frequency and not the centre.
        if (type is "LS" or "HS" && (slope.Success || q.Success)) return ApoReason.FilterType;
        if (!hz.Success || level && !gain.Success || kind == ApoKind.Peak && !q.Success) return ApoReason.MissingValue;

        double? quality = q.Success ? Number(q) : shelf ? null : kind == ApoKind.Notch ? 30 : Math.Sqrt(.5);
        double? steepness = !shelf || q.Success ? null : slope.Success ? Number(slope) / 12 : .9; // Equalizer APO's own defaults.
        double? strength = level ? Number(gain) : 0;
        if (Hertz(hz) is not (> 0 and var centre) || strength == null || (quality ?? steepness) is not > 0) return ApoReason.Number;
        filter = new(kind, centre, strength.Value, quality, steepness);
        return null;
    }

    /// <summary>Everything the file says, without device limits. Null if it is too long.</summary>
    public static ApoDocument? Read(string text)
    {
        if (text.Length > MaxLength) return null;
        var filters = ImmutableArray.CreateBuilder<ApoFilter>();
        var issues = ImmutableArray.CreateBuilder<ApoIssue>();
        double preamp = 0;
        int more = 0;
        foreach (var entry in Scan(text))
        {
            if (entry.Filter is { } filter) filters.Add(filter);
            else if (entry.Preamp is { } gain) preamp += gain; // Equalizer APO adds them up.
            else if (issues.Count < Listed) issues.Add(new(entry.Number, entry.Text, entry.Reason!.Value));
            else more++;
        }
        return new(filters.ToImmutable(), preamp, issues.ToImmutable(), more);
    }

    /// <summary>The part of a file that a ten-band curve can hold.</summary>
    public static ApoResult Parse(string text)
    {
        if (text.Length > MaxLength) return new(null, []);
        var filters = new List<Filter>();
        var skipped = ImmutableArray.CreateBuilder<string>();
        double preamp = 0;
        int more = 0;
        foreach (var entry in Scan(text))
        {
            if (entry.Filter is { Enabled: false }) continue;
            if (entry.Filter is { } filter && filters.Count < Bands && Fit(filter) is { } band) filters.Add(band);
            else if (entry.Preamp is { } value && preamp + value is >= -96 and <= 0) preamp += value;
            else if (skipped.Count < Listed) skipped.Add(entry.Text);
            else more++;
        }
        if (filters.Count == 0) return new(null, skipped.ToImmutable(), more);
        // Unused bands stay flat, away from the frequencies in use.
        foreach (int hz in Spare.OrderByDescending(hz => filters.Min(f => Math.Abs(Math.Log((double)f.Hertz / hz)))).Take(Bands - filters.Count))
            filters.Add(new(Shape.Peak, hz, 1, 0));
        return new(new([.. filters.OrderBy(f => f.Hertz)], preamp), skipped.ToImmutable(), more);
    }

    private static Filter? Fit(ApoFilter filter)
    {
        Shape? shape = filter.Kind switch
        {
            ApoKind.Peak => Shape.Peak,
            ApoKind.LowShelf => Shape.LowShelf,
            ApoKind.HighShelf => Shape.HighShelf,
            _ => null
        };
        // The frequency is whole on the headset. Check it before rounding, so 19.6 Hz is not taken for 20.
        return shape is { } known && filter.Quality is { } q && filter.Hertz is >= 20 and <= 20000 &&
            new Filter(known, (int)Math.Round(filter.Hertz), q, filter.Gain) is var band && band.Fits() ? band : null;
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

    /// <summary>Writes every filter, also those a device cannot hold or that are switched off. Read gives the same values.</summary>
    public static string Format(ApoDocument document)
    {
        const string exact = "0.0################";
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Preamp: {document.Preamp.ToString(exact, CultureInfo.InvariantCulture)} dB");
        int number = 0;
        foreach (var f in document.Filters)
        {
            string type = f.Kind switch
            {
                ApoKind.Peak => "PK", ApoKind.LowShelf => "LSC", ApoKind.HighShelf => "HSC",
                ApoKind.LowPass => "LPQ", ApoKind.HighPass => "HPQ", ApoKind.BandPass => "BP", _ => "NO"
            };
            // Never three decimals, which would be read as thousands.
            string hz = f.Hertz.ToString(f.Hertz == Math.Floor(f.Hertz) ? "0" : "0.0000############", CultureInfo.InvariantCulture);
            string Exact(double value) => value.ToString(exact, CultureInfo.InvariantCulture);
            text.Append(CultureInfo.InvariantCulture, $"Filter {++number}: {(f.Enabled ? "ON" : "OFF")} {type}");
            if (f.Slope is { } slope) text.Append(CultureInfo.InvariantCulture, $" {Exact(slope * 12)} dB");
            text.Append(CultureInfo.InvariantCulture, $" Fc {hz} Hz");
            if (f.Kind is ApoKind.Peak or ApoKind.LowShelf or ApoKind.HighShelf) text.Append(CultureInfo.InvariantCulture, $" Gain {Exact(f.Gain)} dB");
            if (f.Quality is { } q) text.Append(CultureInfo.InvariantCulture, $" Q {Exact(q)}");
            text.AppendLine();
        }
        return text.ToString();
    }
}
