using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Luna.Core;
using Luna.Devices.Moondrop.Audio;

namespace Luna.Devices.Moondrop;

public enum Gm01Filter { Disabled, LowShelf, Peak, HighShelf, LowPass, HighPass }
public sealed record Gm01Preset(string Name, DspSnapshot Equalizer, string Model, int Schema);

/// <summary>Host-managed profiles. Import, preview and normalization never open a device.</summary>
public static class Gm01Profiles
{
    public const string Model = "moondrop.gm01-pro";
    private static readonly JsonSerializerOptions Options = new()
    {
        MaxDepth = 8,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        WriteIndented = true
    };

    internal static double Grid(double value, double low, double high)
    {
        if (!double.IsFinite(value) || value < low || value > high) throw new DeviceException(Fault.Invalid);
        return Math.Round(value * 256, MidpointRounding.AwayFromZero) / 256;
    }

    public static DspSnapshot Normalize(DspSnapshot input)
    {
        if (input == null || input.Bands.IsDefault || input.Bands.Length != 10) throw new DeviceException(Fault.Invalid);
        var result = ImmutableArray.CreateBuilder<HardwareBand>(10);
        foreach (var b in input.Bands)
        {
            if (b.Index != result.Count || b.TypeCode is < 0 or > 5) throw new DeviceException(Fault.Invalid);
            if (b.TypeCode == 0 && b.Hertz == 0 && b.Q == 0 && b.GainDb == 0) { result.Add(b); continue; }
            if (b.Hertz is < 20 or > 20000 || (b.TypeCode >= 4 && b.GainDb != 0))
                throw new DeviceException(Fault.Invalid);
            result.Add(b with { Q = Grid(b.Q, 0.1, 10), GainDb = Grid(b.GainDb, -18, 12) });
        }
        return new(result.MoveToImmutable(), Grid(input.PreampDb, -96, 0));
    }

    internal static bool Same(DspSnapshot a, DspSnapshot b) =>
        a.PreampDb == b.PreampDb && a.Bands.SequenceEqual(b.Bands);

    public static Equalizer Preview(DspSnapshot input, int assumedSampleRate) => Preview(input, assumedSampleRate, true);

    // It is not known whether the headset reads a shelf's Q as cookbook slope or as ordinary Q.
    internal static Equalizer Preview(DspSnapshot input, int assumedSampleRate, bool shelfSlope)
    {
        var snapshot = Normalize(input);
        EqBand Convert(HardwareBand b)
        {
            if (b.TypeCode == 0) return new(FilterType.Peak, 1000, Q: 1, Enabled: false);
            var type = (Gm01Filter)b.TypeCode switch
            {
                Gm01Filter.LowShelf => FilterType.LowShelf,
                Gm01Filter.HighShelf => FilterType.HighShelf,
                Gm01Filter.Peak => FilterType.Peak,
                Gm01Filter.LowPass => FilterType.LowPass,
                Gm01Filter.HighPass => FilterType.HighPass,
                _ => throw new DeviceException(Fault.Invalid)
            };
            if (type is FilterType.LowShelf or FilterType.HighShelf)
            {
                if (b.Q > 1) throw new DeviceException(Fault.Unsupported);
                double a = Math.Pow(10, b.GainDb / 40);
                return new(type, b.Hertz, b.GainDb, ShelfSlope: shelfSlope ? b.Q :
                    1 / (1 + (1 / (b.Q * b.Q) - 2) / (a + 1 / a)));
            }
            return new(type, b.Hertz, b.GainDb, b.Q);
        }
        return new(new EqPreset("GM01 preview", Model, assumedSampleRate, snapshot.PreampDb,
            snapshot.Bands.Select(Convert).ToImmutableArray()));
    }

    private static Gm01Preset Validate(Gm01Preset? preset)
    {
        if (preset is not { Model: Model, Schema: 1 } || string.IsNullOrWhiteSpace(preset.Name) ||
            preset.Name.Length > 80 || preset.Name.Any(char.IsControl)) throw new DeviceException(Fault.Invalid);
        return preset with { Equalizer = Normalize(preset.Equalizer) };
    }

    public static string Export(string name, DspSnapshot eq) =>
        JsonSerializer.Serialize(Validate(new(name, eq, Model, 1)), Options);

    public static Gm01Preset Import(string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > 32768) throw new DeviceException(Fault.Invalid);
        try { return Validate(JsonSerializer.Deserialize<Gm01Preset>(json, Options)); }
        catch (Exception e) when (e is JsonException or ArgumentException) { throw new DeviceException(Fault.Invalid); }
    }
}
