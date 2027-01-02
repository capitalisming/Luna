using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Luna.Devices.Inspection;

// P0. All secrets are invented.
internal static class PrivacyChecks
{
    private static readonly Guid Instance = Guid.Parse("5ec2e7aa-1111-4222-8333-abcdefabcdef");
    private static readonly string[] Secrets =
    [
        "A1:B2:C3:D4:E5:F6", "A1B2C3D4E5F6", "SN-0042-SECRET", @"USB\VID_35D8&PID_0133\SN-0042-SECRET", "jane.doe", "JANE-LAPTOP",
        "192.168.17.23", @"C:\Users\jane.doe\report.json", "5ec2e7aa", "S-1-5-21-1004336348", "{0.0.0.00000000}", "token=abc"
    ];

    private static void Clean(string text, string where)
    {
        foreach (string secret in Secrets) Expect.True(!text.Contains(secret, StringComparison.OrdinalIgnoreCase), $"{where} contains a secret");
    }

    private static string Flat(PreparedReport report) => string.Join('\n', report.Sections.SelectMany(s =>
        s.Rows.Select(r => r.Value).Concat(s.Tables.SelectMany(t => t.Rows.SelectMany(r => r))))) + report.Report;

    internal static async Task SecretsAsync()
    {
        foreach (string secret in Secrets)
        {
            var usb = Samples.Usb(0x1234, 0x5678, secret) with { Container = Instance };
            var bluetooth = Samples.Bluetooth(secret, services: [Instance, Samples.Service(0x110B)]) with { Container = Instance };
            foreach (var device in new[] { usb, bluetooth })
                foreach (bool failing in new[] { false, true })
                {
                    var platform = new FakePlatform(device);
                    if (failing)
                    {
                        platform.Hid = _ => throw new COMException(secret, new IOException(secret));
                        platform.Audio = _ => throw new UnauthorizedAccessException(secret);
                    }
                    var result = await platform.InspectAsync();
                    Clean(result.Report!.Json, "JSON");
                    Clean(result.Report.Markdown, "Markdown");
                    Clean(Flat(result.Report), "preview");
                    Clean(result.ToString(), "result");
                }
            var broken = new FakePlatform(usb) { BeforeScan = _ => throw new IOException(secret) };
            try { await broken.Inspector().DiscoverAsync(default); }
            catch (InspectionException e) { Clean(e.ToString(), "message"); Expect.Equal(null, e.InnerException, "inner exception"); }
        }
    }

    // The key list is written out here, so a new property fails this test and the schema until somebody reviews it.
    private const string Keys = "schemaVersion lunaVersion origin device usb hid bluetooth audio firmwareCompatibility diagnosticLimitations evidence " +
        "manufacturer model category transport identifiedBy lunaSupport status vendorId productId revision deviceClass deviceSubclass deviceProtocol interfaces " +
        "number interfaceClass interfaceSubclass interfaceProtocol collections interfaceNumber usagePage usageId inputReportLength outputReportLength " +
        "featureReportLength items direction kind reportId usageMinimum usageMaximum reportSize reportCount logicalMinimum logicalMaximum physicalMinimum " +
        "physicalMaximum units unitExponent classic lowEnergy knownServices unlistedServiceCount uuid name usbAudioClass endpoints state form versionsKnownToLuna " +
        "section reason source";

    internal static async Task KeysAsync()
    {
        var allowed = Keys.Split(' ').ToHashSet();
        var seen = new HashSet<string>();
        void Visit(JsonNode? node)
        {
            if (node is JsonObject o) foreach (var (key, child) in o) { Expect.True(allowed.Contains(key), $"key {key} is not reviewed"); seen.Add(key); Visit(child); }
            if (node is JsonArray a) foreach (var child in a) Visit(child);
        }
        Visit(JsonNode.Parse((await new FakePlatform(Samples.Usb()).InspectAsync()).Report!.Json));
        Visit(JsonNode.Parse((await new FakePlatform(Samples.Bluetooth(services: Samples.Service(0x110B))).InspectAsync()).Report!.Json));
        Expect.Equal("", string.Join(' ', allowed.Except(seen)), "unused keys");
    }

    internal static async Task GuardAsync()
    {
        var good = (await new FakePlatform(Samples.Usb()).InspectAsync()).Report!.Report;
        foreach (string secret in Secrets.Append("Jane's headphones").Append("1.5.3-jane").Append("0x35d8").Append("0x35D80").Append("GM01 Pro\n"))
        {
            foreach (var bad in new[]
            {
                good with { Device = good.Device with { Model = secret } }, good with { LunaVersion = secret }, good with { Usb = good.Usb with { VendorId = secret } },
                good with { Bluetooth = good.Bluetooth with { KnownServices = [new(secret, "GAIA")] } },
                good with { FirmwareCompatibility = good.FirmwareCompatibility with { VersionsKnownToLuna = [secret] } },
                good with { Hid = good.Hid with { Collections = [good.Hid.Collections[1] with { Items = [good.Hid.Collections[1].Items[0] with { Units = secret }] }] } }
            })
            {
                try { PreparedReport.Create(bad); }
                catch (InspectionException e) { Expect.Equal(InspectionFault.UnsafeContent, e.Fault, "fault"); Clean(e.ToString(), "guard message"); continue; }
                throw new InvalidOperationException("the guard let a foreign string through");
            }
        }
        var flood = good with { DiagnosticLimitations = [.. Enumerable.Repeat(good.DiagnosticLimitations[0], ReportGuard.MaxItems + 1)] };
        try { PreparedReport.Create(flood); }
        catch (InspectionException) { return; }
        throw new InvalidOperationException("the guard has no size limit");
    }

    // Report records may hold only numbers, flags, enums, checked strings and each other.
    internal static void Types()
    {
        var pending = new Queue<Type>([typeof(DiagnosticReport)]);
        var seen = new HashSet<Type>();
        while (pending.TryDequeue(out var type))
        {
            if (!seen.Add(type)) continue;
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var p = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                if (p.IsGenericType && p.GetGenericTypeDefinition() == typeof(ImmutableArray<>)) p = p.GetGenericArguments()[0];
                if (p == typeof(string) || p == typeof(int) || p == typeof(bool) || p.IsEnum) continue;
                Expect.True(p.Assembly == typeof(DiagnosticReport).Assembly && p.Name.EndsWith("Section", StringComparison.Ordinal) || p.Name.EndsWith("Entry", StringComparison.Ordinal), $"{type.Name}.{property.Name} is {p.Name}");
                pending.Enqueue(p);
            }
        }
        Expect.Equal(14, seen.Count, "report records");
    }
}
