using System.Collections.Immutable;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Luna.Devices.Inspection;

internal static class Expect
{
    internal static void True(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    internal static void Equal<T>(T expected, T actual, string what) =>
        True(EqualityComparer<T>.Default.Equals(expected, actual), $"{what}: expected {expected}, got {actual}");
}

/// <summary>Synthetic Windows data. Records every operation and can fail, stall or lose the device at any of them.</summary>
internal sealed class FakePlatform(params RawDevice[] devices) : IReadOnlyPlatform
{
    internal List<string> Operations { get; } = [];
    internal ImmutableArray<RawDevice> Devices { get; set; } = [.. devices];
    internal Func<CancellationToken, Partial<RawCollection>> Hid { get; set; } = _ => new([Samples.Control, Samples.Keys], []);
    internal Func<CancellationToken, Partial<RawEndpoint>> Audio { get; set; } = _ => new([new(EndpointDirection.Playback, EndpointState.Active, 3)], []);
    internal Action<CancellationToken>? BeforeScan { get; set; }

    public ImmutableArray<RawDevice> Scan(CancellationToken token) { Log("Scan"); BeforeScan?.Invoke(token); return Devices; }
    public Partial<RawCollection> ReadHid(RawDevice device, CancellationToken token) { Log("ReadHid"); return Hid(token); }
    public Partial<RawEndpoint> ReadAudio(RawDevice device, CancellationToken token) { Log("ReadAudio"); return Audio(token); }
    private void Log(string name) { lock (Operations) Operations.Add(name); }

    internal DeviceInspector Inspector(int milliseconds = 5000) => new(this, TimeSpan.FromMilliseconds(milliseconds), DataOrigin.Synthetic);

    internal async Task<InspectionResult> InspectAsync(CancellationToken token = default)
    {
        var inspector = Inspector();
        return await inspector.InspectAsync((await inspector.DiscoverAsync(default))[0], null, token);
    }
}

/// <summary>Invented devices. Only the GM01 Pro layout follows docs/DEVICES.md.</summary>
internal static class Samples
{
    private static RawItem Array(ReportDirection d, byte id) => new(d, ReportItemKind.Values, id, 0xFF01, 0, 0, 8, 63, 0, 255, 0, 0, 0, 0);
    internal static readonly RawCollection Control = new(3, 0x0C, 1, 64, 64, 0,
        [Array(ReportDirection.Input, 0x4B), Array(ReportDirection.Input, 0x54), Array(ReportDirection.Output, 0x4B), Array(ReportDirection.Output, 0x54)]);
    internal static readonly RawCollection Keys = new(3, 0x0C, 1, 3, 0, 0, [new(ReportDirection.Input, ReportItemKind.Buttons, 1, 0x0C, 0xB5, 0xB6)]);

    internal static RawDevice Usb(ushort vendor = 0x35D8, ushort product = 0x0133, string name = "MOONDROP GM01 Pro", uint node = 10) => new(LinkType.Usb, node,
        new Guid(node, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10), name, new(vendor, product, 0x0100, null), new(0, 0, 0),
        [new(node + 1, 0, new(1, 1, 0)), new(node + 2, 3, new(3, 0, 0))],
        ImmutableDictionary<uint, byte?>.Empty.Add(node + 3, 3).Add(node + 4, 3).Add(node + 5, 3).Add(node + 6, 3), false, false, [], false);

    internal static Guid Service(ushort id) => Guid.Parse($"0000{id:x4}-0000-1000-8000-00805f9b34fb");
    internal static readonly Guid Gaia = Guid.Parse("00001100-d102-11e1-9b23-00025b00a5a5");

    internal static RawDevice Bluetooth(string name = "Space Travel 2", bool classic = true, bool low = true, params Guid[] services) =>
        new(LinkType.Bluetooth, 50, new Guid(50, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10), name, null, null, [], ImmutableDictionary<uint, byte?>.Empty,
            classic, low, [.. services], false);
}

/// <summary>The part of JSON Schema that diagnostic-report.schema.json uses. An unknown keyword is an error.</summary>
internal static class Schema
{
    internal static JsonObject Load()
    {
        using var stream = typeof(Schema).Assembly.GetManifestResourceStream("schema.json")!;
        return JsonNode.Parse(stream)!.AsObject();
    }

    internal static void Validate(string json) => Visit(Load(), JsonNode.Parse(json), "$");
    internal static bool Accepts(JsonNode? value)
    {
        try { Visit(Load(), value, "$"); return true; }
        catch (InvalidOperationException) { return false; }
    }

    private static void Visit(JsonObject rule, JsonNode? value, string path)
    {
        string kind = value?.GetValueKind().ToString() ?? "Null";
        foreach (var (word, node) in rule)
        {
            bool valid = word switch
            {
                "$schema" or "title" or "description" or "required" or "additionalProperties" or "items" => true,
                "type" => node!.GetValue<string>() switch
                {
                    "object" => kind == "Object",
                    "array" => kind == "Array",
                    "string" => kind == "String",
                    "null" => kind == "Null",
                    "boolean" => kind is "True" or "False",
                    "integer" => kind == "Number" && long.TryParse(value!.ToJsonString(), out _),
                    _ => false
                },
                "const" => JsonNode.DeepEquals(node, value),
                "enum" => node!.AsArray().Any(v => JsonNode.DeepEquals(v, value)),
                "pattern" => kind == "String" && Regex.IsMatch(value!.GetValue<string>(), node!.GetValue<string>()),
                "minimum" => kind == "Number" && value!.GetValue<long>() >= node!.GetValue<long>(),
                "maxItems" => kind == "Array" && value!.AsArray().Count <= node!.GetValue<int>(),
                "anyOf" => node!.AsArray().Any(r => { try { Visit(r!.AsObject(), value, path); return true; } catch (InvalidOperationException) { return false; } }),
                "properties" => kind == "Object",
                _ => throw new NotSupportedException(word)
            };
            Expect.True(valid, $"{path}: {word}");
        }
        if (rule["properties"] is JsonObject properties)
        {
            var all = value!.AsObject();
            foreach (var name in rule["required"]!.AsArray()) Expect.True(all.ContainsKey(name!.GetValue<string>()), $"{path}: missing {name}");
            foreach (var (name, child) in all)
            {
                Expect.True(properties.ContainsKey(name), $"{path}: unexpected {name}");
                Visit(properties[name]!.AsObject(), child, $"{path}.{name}");
            }
        }
        if (rule["items"] is JsonObject item) foreach (var child in value!.AsArray()) Visit(item, child, path + "[]");
    }
}
