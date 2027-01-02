using System.Collections;
using System.Collections.Frozen;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Luna.Devices.Inspection;

/// <summary>The last check before preview and export. The projection should already be safe, so a hit is a programming error.</summary>
internal static partial class ReportGuard
{
    internal const int MaxItems = 1024;

    private static readonly FrozenSet<Type> Records = new[]
    {
        typeof(DiagnosticReport), typeof(DeviceSection), typeof(UsbSection), typeof(UsbInterfaceEntry), typeof(HidSection),
        typeof(HidCollectionEntry), typeof(HidItemEntry), typeof(BluetoothSection), typeof(BluetoothServiceEntry),
        typeof(AudioSection), typeof(AudioEndpointEntry), typeof(FirmwareSection), typeof(LimitationEntry), typeof(EvidenceEntry)
    }.ToFrozenSet();

    private static readonly FrozenSet<string> Words = KnownDevices.All
        .SelectMany(d => d.KnownFirmware.Append(d.Manufacturer).Append(d.Model))
        .Concat(BluetoothServices.Known.Values).Concat(BluetoothServices.Known.Keys.Select(k => k.ToString("D")))
        .ToFrozenSet(StringComparer.Ordinal);

    internal static void Check(DiagnosticReport report)
    {
        int items = 0;
        Visit(report, nameof(DiagnosticReport), ref items);
    }

    private static void Visit(object? value, string property, ref int items)
    {
        switch (value)
        {
            case null or bool or int or Enum: return;
            case string text:
                if (!Words.Contains(text) && !HexPattern().IsMatch(text) &&
                    !(property == nameof(DiagnosticReport.LunaVersion) && VersionPattern().IsMatch(text))) throw Unsafe();
                return;
            case IEnumerable list:
                foreach (var item in list)
                {
                    if (++items > MaxItems) throw Unsafe();
                    Visit(item, property, ref items);
                }
                return;
        }
        if (!Records.Contains(value.GetType())) throw Unsafe();
        foreach (var member in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            Visit(member.GetValue(value), member.Name, ref items);
    }

    private static InspectionException Unsafe() => new(InspectionFault.UnsafeContent);

    [GeneratedRegex(@"\A0x([0-9A-F]{2}|[0-9A-F]{4}|[0-9A-F]{8})\z", RegexOptions.CultureInvariant)]
    private static partial Regex HexPattern();
    [GeneratedRegex(@"\A[0-9]{1,3}(\.[0-9]{1,3}){2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}
