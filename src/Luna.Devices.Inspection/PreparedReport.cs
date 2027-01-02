using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Luna.Devices.Inspection;

public enum ExportFormat { Json, Markdown }
public enum ExportStatus { Saved, Cancelled, AccessDenied, Failed }

/// <param name="Field">A stable key for translation, the same as the JSON property.</param>
/// <param name="Value">Null if the value is not available.</param>
public sealed record PreviewRow(string Field, string? Value);
/// <summary>A table if <see cref="Columns"/> is not empty, otherwise <see cref="Rows"/>.</summary>
public sealed record PreviewSection(ReportSection Section, SectionStatus Status, ImmutableArray<PreviewRow> Rows,
    ImmutableArray<PreviewTable> Tables);
public sealed record PreviewTable(string Field, ImmutableArray<string> Columns, ImmutableArray<ImmutableArray<string?>> Rows);

/// <summary>A checked report with the exact text of both files. Saving writes this text and nothing else.</summary>
public sealed class PreparedReport
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.Default,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public DiagnosticReport Report { get; }
    public ImmutableArray<PreviewSection> Sections { get; }
    public string Json { get; }
    public string Markdown { get; }

    private PreparedReport(DiagnosticReport report)
    {
        Report = report;
        Sections = ReportPreview.Sections(report);
        Json = JsonSerializer.Serialize(report, Options) + "\n";
        Markdown = ReportPreview.Markdown(report, Sections);
    }

    internal static PreparedReport Create(DiagnosticReport report)
    {
        ReportGuard.Check(report);
        return new(report);
    }

    public string Text(ExportFormat format) => format == ExportFormat.Json ? Json : Markdown;

    /// <summary>Writes the file the user chose. An existing file is replaced only once the new one is complete.</summary>
    public async Task<ExportStatus> SaveAsync(string path, ExportFormat format, CancellationToken token)
    {
        string? temporary = null;
        try
        {
            string target = Path.GetFullPath(path);
            string draft = Path.Combine(Path.GetDirectoryName(target) ?? throw new IOException(), Path.GetRandomFileName());
            await using (var file = new FileStream(draft, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
            {
                temporary = draft;
                await file.WriteAsync(Encoding.UTF8.GetBytes(Text(format)), token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            File.Move(draft, target, true);
            temporary = null;
            return ExportStatus.Saved;
        }
        catch (OperationCanceledException) { return ExportStatus.Cancelled; }
        catch (UnauthorizedAccessException) { return ExportStatus.AccessDenied; }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException) { return ExportStatus.Failed; }
        finally
        {
            if (temporary is not null) Discard(temporary);
        }
    }

    private static void Discard(string draft)
    {
        // The result already says that nothing was saved. A draft that cannot be removed holds only the checked report.
        try { File.Delete(draft); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

internal static class ReportPreview
{
    internal static ImmutableArray<PreviewSection> Sections(DiagnosticReport r)
    {
        var usb = r.Usb;
        var bluetooth = r.Bluetooth;
        return
        [
            new(ReportSection.Device, r.Device.Model is null ? SectionStatus.Partial : SectionStatus.Complete,
            [
                new("schemaVersion", Text(r.SchemaVersion)), new("lunaVersion", r.LunaVersion), new("origin", Text(r.Origin)),
                new("manufacturer", r.Device.Manufacturer), new("model", r.Device.Model), new("category", Text(r.Device.Category)),
                new("transport", Text(r.Device.Transport)), new("identifiedBy", Text(r.Device.IdentifiedBy)),
                new("lunaSupport", Text(r.Device.LunaSupport))
            ], []),
            new(ReportSection.Usb, usb.Status, usb.Status == SectionStatus.NotApplicable ? [] :
            [
                new("vendorId", usb.VendorId), new("productId", usb.ProductId), new("revision", usb.Revision),
                new("deviceClass", usb.DeviceClass), new("deviceSubclass", usb.DeviceSubclass), new("deviceProtocol", usb.DeviceProtocol)
            ], Table("interfaces", ["number", "interfaceClass", "interfaceSubclass", "interfaceProtocol"],
                usb.Interfaces.Select(i => Row(Text(i.Number), i.InterfaceClass, i.InterfaceSubclass, i.InterfaceProtocol)))),
            new(ReportSection.Hid, r.Hid.Status, [],
            [
                .. Table("collections", ["#", "interfaceNumber", "usagePage", "usageId", "inputReportLength", "outputReportLength", "featureReportLength"],
                    r.Hid.Collections.Select((c, i) => Row(Text(i + 1), Text(c.InterfaceNumber), c.UsagePage, c.UsageId,
                        Text(c.InputReportLength), Text(c.OutputReportLength), Text(c.FeatureReportLength)))),
                .. Table("items", ["#", "direction", "kind", "reportId", "usagePage", "usageMinimum", "usageMaximum", "reportSize", "reportCount",
                        "logicalMinimum", "logicalMaximum", "physicalMinimum", "physicalMaximum", "units", "unitExponent"],
                    r.Hid.Collections.SelectMany((c, n) => c.Items.Select(i => Row(Text(n + 1), Text(i.Direction), Text(i.Kind), i.ReportId, i.UsagePage,
                        i.UsageMinimum, i.UsageMaximum, Text(i.ReportSize), Text(i.ReportCount), Text(i.LogicalMinimum), Text(i.LogicalMaximum),
                        Text(i.PhysicalMinimum), Text(i.PhysicalMaximum), i.Units, Text(i.UnitExponent)))))
            ]),
            new(ReportSection.Bluetooth, bluetooth.Status, bluetooth.Status == SectionStatus.NotApplicable ? [] :
            [
                new("classic", Text(bluetooth.Classic)), new("lowEnergy", Text(bluetooth.LowEnergy)),
                new("unlistedServiceCount", Text(bluetooth.UnlistedServiceCount))
            ], Table("knownServices", ["uuid", "name"], bluetooth.KnownServices.Select(s => Row(s.Uuid, s.Name)))),
            new(ReportSection.Audio, r.Audio.Status, [new("usbAudioClass", Text(r.Audio.UsbAudioClass))],
                Table("endpoints", ["direction", "state", "form"], r.Audio.Endpoints.Select(e => Row(Text(e.Direction), Text(e.State), Text(e.Form))))),
            new(ReportSection.Firmware, r.FirmwareCompatibility.Status, [],
                Table("versionsKnownToLuna", ["version"], r.FirmwareCompatibility.VersionsKnownToLuna.Select(v => Row(v))))
        ];
    }

    internal static string Markdown(DiagnosticReport report, ImmutableArray<PreviewSection> sections)
    {
        var text = new StringBuilder("# Luna Device Diagnostic Report\n");
        if (report.Origin == DataOrigin.Synthetic) text.Append("\n> Synthetic test data. This is not a real device.\n");
        foreach (var section in sections)
        {
            text.Append("\n## ").Append(Heading(section.Section)).Append("\n\nStatus: ").Append(Text(section.Status)).Append('\n');
            if (section.Rows.Length > 0) Write(text, ["Field", "Value"], section.Rows.Select(r => Row(r.Field, r.Value)));
            foreach (var table in section.Tables)
            {
                text.Append("\n### ").Append(table.Field).Append('\n');
                Write(text, table.Columns, table.Rows);
            }
        }
        text.Append("\n## Known Limitations\n");
        Write(text, ["section", "reason"], report.DiagnosticLimitations.Select(l => Row(Text(l.Section), Text(l.Reason))));
        text.Append("\n## Diagnostic Notes\n");
        Write(text, ["section", "source"], report.Evidence.Select(e => Row(Text(e.Section), Text(e.Source))));
        text.Append("\nRead from Windows only. Nothing was sent to the device.\n");
        return text.ToString();
    }

    private static string Heading(ReportSection section) => section switch
    {
        ReportSection.Device => "Device Overview",
        ReportSection.Usb => "USB Information",
        ReportSection.Hid => "HID Collections",
        ReportSection.Bluetooth => "Bluetooth Information",
        ReportSection.Audio => "Audio Capabilities",
        _ => "Firmware Compatibility"
    };

    private static void Write(StringBuilder text, ImmutableArray<string> columns, IEnumerable<ImmutableArray<string?>> rows)
    {
        text.Append("\n| ").AppendJoin(" | ", columns).Append(" |\n|").Insert(text.Length, " --- |", columns.Length).Append('\n');
        foreach (var row in rows) text.Append("| ").AppendJoin(" | ", row.Select(Cell)).Append(" |\n");
    }

    // ReportGuard leaves no character that means anything in Markdown. This keeps a table intact even if that changes.
    private static string Cell(string? value) => value is null ? "unavailable" :
        string.Concat(value.Select(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '.' or '-' ? c.ToString() : c < ' ' ? " " : $"&#{(int)c};"));

    private static ImmutableArray<PreviewTable> Table(string field, ImmutableArray<string> columns, IEnumerable<ImmutableArray<string?>> rows) =>
        rows.ToImmutableArray() is { IsEmpty: false } all ? [new(field, columns, all)] : [];
    private static ImmutableArray<string?> Row(params ReadOnlySpan<string?> cells) => [.. cells];

    private static string? Text(int? value) => value?.ToString(CultureInfo.InvariantCulture);
    private static string? Text(bool? value) => value switch { true => "true", false => "false", _ => null };
    internal static string Text<T>(T value) where T : struct, Enum => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
