using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Luna.Devices.Inspection;

internal static class ExportChecks
{
    internal static async Task SchemaAsync()
    {
        foreach (var device in new[] { Samples.Usb(), Samples.Usb(0x1234, 0x5678, "Some DAC"), Samples.Bluetooth(services: [Samples.Service(0x110B), Guid.NewGuid()]) })
            Schema.Validate((await new FakePlatform(device).InspectAsync()).Report!.Json);
        // Every model and limitation in the code has to fit the schema too.
        foreach (var known in KnownDevices.All)
            Schema.Validate((await new FakePlatform(known.Usb.FirstOrDefault() is { } u ? Samples.Usb(u.Vendor, u.Product, u.ProductName ?? "x") : Samples.Bluetooth(known.BluetoothNames[0])).InspectAsync()).Report!.Json);
        var rules = Schema.Load()["properties"]!["diagnosticLimitations"]!["items"]!["properties"]!["reason"]!["enum"]!.AsArray().Select(n => n!.GetValue<string>());
        Expect.True(rules.Order().SequenceEqual(Enum.GetValues<Limitation>().Select(ReportPreview.Text).Order()), "limitations of schema and code");

        JsonNode Good() => JsonNode.Parse((Task.Run(() => new FakePlatform(Samples.Usb()).InspectAsync()).Result).Report!.Json)!;
        Expect.True(Schema.Accepts(Good()), "the validator refuses a good report");
        var extra = Good(); extra["usb"]!["serialNumber"] = "1"; Expect.True(!Schema.Accepts(extra), "an extra property");
        var missing = Good(); missing.AsObject().Remove("hid"); Expect.True(!Schema.Accepts(missing), "a missing section");
        var number = Good(); number["usb"]!["vendorId"] = 13784; Expect.True(!Schema.Accepts(number), "a number as ID");
        var future = Good(); future["schemaVersion"] = 2; Expect.True(!Schema.Accepts(future), "another version");
    }

    // Every value of the JSON file is visible in the Markdown file, so the two cannot drift apart.
    internal static async Task SameContentAsync()
    {
        foreach (var device in new[] { Samples.Usb(), Samples.Bluetooth(services: [Samples.Service(0x110B), Samples.Gaia, Guid.NewGuid()]) })
        {
            var report = (await new FakePlatform(device).InspectAsync()).Report!;
            string text = Regex.Replace(report.Markdown, "&#([0-9]+);", m => ((char)int.Parse(m.Groups[1].Value)).ToString());
            void Visit(JsonNode? node)
            {
                if (node is JsonObject o) foreach (var child in o) Visit(child.Value);
                else if (node is JsonArray a) foreach (var child in a) Visit(child);
                else if (node is not null) Expect.True(text.Contains($" {node}", StringComparison.Ordinal), $"{node} is only in JSON");
            }
            Visit(JsonNode.Parse(report.Json));
            foreach (string value in report.Sections.SelectMany(s => s.Rows.Select(r => r.Value).Concat(s.Tables.SelectMany(t => t.Rows.SelectMany(r => r)))).OfType<string>())
                Expect.True(text.Contains(value, StringComparison.Ordinal), $"{value} is only in the preview");
        }
    }

    internal static async Task MarkdownAsync()
    {
        string text = (await new FakePlatform(Samples.Usb()).InspectAsync()).Report!.Markdown;
        foreach (string heading in new[] { "# Luna Device Diagnostic Report", "## Device Overview", "## USB Information", "## HID Collections", "## Bluetooth Information", "## Audio Capabilities", "## Known Limitations", "## Diagnostic Notes" })
            Expect.True(text.Split('\n').Contains(heading), heading);
        Expect.True(text.Contains("Synthetic test data", StringComparison.Ordinal), "synthetic data is marked");
        Expect.True(text.Contains("Status: notApplicable", StringComparison.Ordinal) && text.Contains("unavailable", StringComparison.Ordinal), "not applicable differs from unavailable");
        int width = 0;
        foreach (string line in text.Split('\n'))
        {
            int bars = line.StartsWith('|') ? line.Count(c => c == '|') : 0;
            Expect.True(width == 0 || bars == 0 || bars == width, "table width");
            width = bars;
        }
    }

    internal static async Task SaveAsync()
    {
        var report = (await new FakePlatform(Samples.Usb()).InspectAsync()).Report!;
        string folder = Directory.CreateTempSubdirectory("luna-inspection-").FullName;
        try
        {
            string file = Path.Combine(folder, "report.json");
            foreach (var format in Enum.GetValues<ExportFormat>())
            {
                Expect.Equal(ExportStatus.Saved, await report.SaveAsync(file, format, default), "save");
                Expect.True(File.ReadAllBytes(file).SequenceEqual(Encoding.UTF8.GetBytes(report.Text(format))), "the file differs from the preview");
                Expect.True(!report.Text(format).Contains(Path.GetFileName(folder), StringComparison.Ordinal), "the path is in the report");
            }
            string before = File.ReadAllText(file);
            Expect.Equal(ExportStatus.Cancelled, await report.SaveAsync(file, ExportFormat.Json, new(true)), "cancelled");
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                Expect.True(await report.SaveAsync(file, ExportFormat.Json, default) is ExportStatus.AccessDenied or ExportStatus.Failed, "a file in use");
            Expect.Equal(before, File.ReadAllText(file), "an old file after a failure");
            Expect.Equal(ExportStatus.Failed, await report.SaveAsync(Path.Combine(folder, "missing", "a.json"), ExportFormat.Json, default), "a missing folder");
            Expect.Equal(ExportStatus.Failed, await report.SaveAsync("", ExportFormat.Json, default), "an empty path");
            Expect.Equal(1, Directory.GetFileSystemEntries(folder).Length, "leftover drafts");
        }
        finally { Directory.Delete(folder, true); }
    }
}
