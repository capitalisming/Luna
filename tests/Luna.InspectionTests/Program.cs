using System.Diagnostics;
using Luna.Devices.Inspection;

// Without arguments: offline checks on synthetic data. --inspect reads Windows data about one attached supported device.
if (args is ["--inspect", .. var rest] && OperatingSystem.IsWindows())
{
    var inspector = new DeviceInspector();
    var clock = Stopwatch.StartNew();
    var targets = (await inspector.DiscoverAsync(default)).Where(t => t.KnownModel is not null).ToArray();
    Console.WriteLine($"Discovery {clock.ElapsedMilliseconds} ms, known devices {targets.Length}");
    if (targets.Length == 0) return 77;
    for (int run = 0; run < 5; run++)
    {
        clock.Restart();
        var result = await inspector.InspectAsync(targets[0], null, default);
        Console.WriteLine($"{result.State} in {clock.ElapsedMilliseconds} ms, JSON {result.Report?.Json.Length}, Markdown {result.Report?.Markdown.Length} characters");
        if (run < 4) continue;
        if (result.Report is null) return 1;
        Schema.Validate(result.Report.Json);
        if (rest is [var folder])
            foreach (var (name, format) in new[] { ("gm01-pro.example.json", ExportFormat.Json), ("gm01-pro.example.md", ExportFormat.Markdown) })
                Console.WriteLine(await result.Report.SaveAsync(Path.Combine(folder, name), format, default));
        else Console.WriteLine(result.Report.Markdown);
    }
    return 0;
}

if (args is ["--write-examples", var target])
{
    foreach (var (name, device) in new[] { ("unknown-usb-device", Samples.Usb(0x1234, 0x5678, "x")),
        ("bluetooth-device", Samples.Bluetooth("x", services: [Samples.Service(0x1101), Samples.Service(0x110B), Samples.Service(0x111E), Samples.Service(0x180F), Guid.NewGuid()])) })
    {
        var report = (await new FakePlatform(device).InspectAsync()).Report!;
        await report.SaveAsync(Path.Combine(target, name + ".example.json"), ExportFormat.Json, default);
        await report.SaveAsync(Path.Combine(target, name + ".example.md"), ExportFormat.Markdown, default);
    }
    return 0;
}

(string Name, Func<Task> Run)[] checks =
[
    ("identifiers", Sync(InspectionChecks.Identifiers)), ("capability layout", Sync(InspectionChecks.CapabilityLayout)), ("catalogue", Sync(InspectionChecks.Catalogue)), ("catalogue and registry", Sync(CatalogueAndRegistry)),
    ("discovery", InspectionChecks.DiscoveryAsync), ("identical devices", InspectionChecks.IdenticalDevicesAsync), ("supported device", InspectionChecks.SupportedAsync), ("control layout", InspectionChecks.LayoutAsync), ("headset on a cable", InspectionChecks.CabledAsync), ("unreadable layout", InspectionChecks.UnreadableLayoutAsync),
    ("Core device list", InspectionChecks.CoreListAsync), ("unknown devices", InspectionChecks.UnknownAsync), ("missing data", InspectionChecks.MissingDataAsync), ("HID variants", InspectionChecks.HidVariantsAsync),
    ("Bluetooth", InspectionChecks.BluetoothAsync), ("failures", InspectionChecks.FailuresAsync), ("disconnect", InspectionChecks.DisconnectAsync),
    ("cancellation", InspectionChecks.CancelAsync), ("one at a time", InspectionChecks.OneAtATimeAsync),
    ("privacy: secrets", PrivacyChecks.SecretsAsync), ("privacy: keys", PrivacyChecks.KeysAsync), ("privacy: guard", PrivacyChecks.GuardAsync), ("privacy: types", Sync(PrivacyChecks.Types)),
    ("safety: native surface", Sync(SafetyChecks.NativeSurface)), ("safety: operations", SafetyChecks.OperationsAsync),
    ("export: schema", ExportChecks.SchemaAsync), ("export: same content", ExportChecks.SameContentAsync), ("export: Markdown", ExportChecks.MarkdownAsync), ("export: save", ExportChecks.SaveAsync)
];
// "Supported" is a promise that an adapter exists, and every adapter has to be known to the report.
static void CatalogueAndRegistry() => Expect.Equal(
    string.Join(' ', Luna.Devices.Moondrop.MoondropDevices.Registry(null).Adapters.Select(a => $"{a.Model.Id}/{a.Model.Name}").Order(StringComparer.Ordinal)),
    string.Join(' ', KnownDevices.All.Where(d => d.Support == SupportStatus.Supported).Select(d => $"{d.Id}/{d.Model}").Order(StringComparer.Ordinal)), "supported models");

int failed = 0;
foreach (var (name, run) in checks)
{
    try { await run(); Console.WriteLine($"ok   {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL {name}: {e.GetType().Name} {e.Message}"); }
}
Console.WriteLine($"{checks.Length - failed} of {checks.Length} passed");
return failed == 0 ? 0 : 1;

static Func<Task> Sync(Action check) => () => { check(); return Task.CompletedTask; };
