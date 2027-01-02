using System.Collections.Immutable;

namespace Luna.Devices.Inspection;

internal sealed record Outcome<T>(Partial<T>? Data, Limitation? Failure);

/// <summary>Builds the report value by value. New internal data stays out until somebody copies it here.</summary>
internal static class ReportProjection
{
    private static readonly string LunaVersion = typeof(ReportProjection).Assembly.GetName().Version!.ToString(3);

    internal static DiagnosticReport Build(RawDevice device, Outcome<RawCollection>? hid, Outcome<RawEndpoint>? audio,
        bool disconnected, DataOrigin origin)
    {
        var limits = ImmutableArray.CreateBuilder<LimitationEntry>();
        var evidence = ImmutableArray.CreateBuilder<EvidenceEntry>();
        void Limit(ReportSection section, Limitation reason)
        {
            var entry = new LimitationEntry(section, reason);
            if (!limits.Contains(entry)) limits.Add(entry);
        }

        bool usb = device.Transport == LinkType.Usb;
        var known = Find(device);
        if (known is null) Limit(ReportSection.Device, Limitation.ModelNotIdentified);
        else evidence.Add(new(ReportSection.Device, EvidenceSource.LunaCatalog));
        var support = known?.Support ?? SupportStatus.Unknown;
        if (support == SupportStatus.Supported && HasKnownLayout(device, hid?.Data) is not true and var layout)
        {
            support = layout is null ? SupportStatus.Unknown : SupportStatus.Research;
            Limit(ReportSection.Device, layout is null ? Limitation.ControlLayoutNotConfirmed : Limitation.ControlLayoutDiffers);
        }
        if (disconnected) Limit(ReportSection.Device, Limitation.DeviceDisconnected);

        var report = new DiagnosticReport(DiagnosticReport.CurrentSchema, LunaVersion, origin,
            new(known?.Manufacturer, known?.Model, known?.Category ?? DeviceCategory.Unknown, device.Transport,
                known is null ? Identification.None : !usb ? Identification.BluetoothName :
                known.Usb.Any(u => u.ProductName is not null) ? Identification.UsbIdAndName : Identification.UsbId,
                support),
            Usb(), Hid(), Bluetooth(), Audio(), Firmware(), [], []);
        return report with { DiagnosticLimitations = limits.ToImmutable(), Evidence = evidence.ToImmutable() };

        UsbSection Usb()
        {
            if (!usb) return new(SectionStatus.NotApplicable, null, null, null, null, null, null, []);
            evidence.Add(new(ReportSection.Usb, EvidenceSource.WindowsPnpProperties));
            if (device.Interfaces.Length > 0) Limit(ReportSection.Usb, Limitation.InterfacesGroupedByWindows);
            bool complete = device is { Usb.Revision: not null, Class: not null } && device.Interfaces.All(i => i is { Number: not null, Class: not null });
            return new(device.Usb is null ? SectionStatus.Unavailable : complete ? SectionStatus.Complete : SectionStatus.Partial,
                Word(device.Usb?.Vendor), Word(device.Usb?.Product), Word(device.Usb?.Revision),
                Byte(device.Class?.Class), Byte(device.Class?.Subclass), Byte(device.Class?.Protocol),
                [.. device.Interfaces.OrderBy(i => i.Number ?? 256).Select(i => new UsbInterfaceEntry(i.Number,
                    Byte(i.Class?.Class), Byte(i.Class?.Subclass), Byte(i.Class?.Protocol)))]);
        }

        HidSection Hid()
        {
            if (!usb || device.HidNodes.IsEmpty) return new(SectionStatus.NotApplicable, []);
            var status = Read(ReportSection.Hid, hid, EvidenceSource.WindowsHidParser);
            if (hid?.Data is not { } data) return new(status, []);
            if (data.Items.Length > 0) Limit(ReportSection.Hid, Limitation.ParsedCapabilitiesOnly);
            return new(status, [.. data.Items.OrderBy(c => c.Interface ?? 256).ThenBy(c => c.Page).ThenBy(c => c.Usage).ThenBy(c => c.Input)
                .Select(c => new HidCollectionEntry(c.Interface, Hex.Word(c.Page), Hex.Word(c.Usage), c.Input, c.Output, c.Feature,
                    [.. c.Items.Select(i => new HidItemEntry(i.Direction, i.Kind, Hex.Byte(i.ReportId), Hex.Word(i.Page),
                        Hex.Word(i.UsageMin), Hex.Word(i.UsageMax), i.Bits, i.Count, i.LogicalMin, i.LogicalMax,
                        i.PhysicalMin, i.PhysicalMax, i.Units is { } u ? Hex.Unit(u) : null, Exponent(i.Exponent)))]))]);
        }

        BluetoothSection Bluetooth()
        {
            if (usb) return new(SectionStatus.NotApplicable, null, null, [], null);
            evidence.Add(new(ReportSection.Bluetooth, EvidenceSource.WindowsPnpProperties));
            Limit(ReportSection.Bluetooth, Limitation.ServicesFromWindowsCache);
            if (device.Services.IsEmpty) Limit(ReportSection.Bluetooth, Limitation.NoData);
            var services = device.Services.Distinct().ToArray();
            return new(SectionStatus.Partial, device.Classic, device.LowEnergy,
                [.. services.Where(BluetoothServices.Known.ContainsKey).OrderBy(s => s.ToString("D"), StringComparer.Ordinal)
                    .Select(s => new BluetoothServiceEntry(s.ToString("D"), BluetoothServices.Known[s]))],
                services.Count(s => !BluetoothServices.Known.ContainsKey(s)));
        }

        AudioSection Audio()
        {
            var status = Read(ReportSection.Audio, audio, EvidenceSource.WindowsAudioEndpoints);
            bool? audioClass = !usb ? null : device.Interfaces.Any(i => i.Class?.Class == 1) || device.Class?.Class == 1 ? true :
                device.Interfaces.Length > 0 && device.Interfaces.All(i => i.Class is not null) ? false : null;
            return new(status, audioClass, audio?.Data is not { } data ? [] :
                [.. data.Items.OrderBy(e => e.Direction).ThenBy(e => e.State).ThenBy(e => e.Form)
                    .Select(e => new AudioEndpointEntry(e.Direction, e.State, Form(e.Form)))]);
        }

        FirmwareSection Firmware()
        {
            Limit(ReportSection.Firmware, Limitation.FirmwareNotRead);
            return new(SectionStatus.Unavailable, known?.KnownFirmware ?? []);
        }

        SectionStatus Read<T>(ReportSection section, Outcome<T>? outcome, EvidenceSource source)
        {
            if (outcome?.Data is not { } data)
            {
                Limit(section, outcome?.Failure ?? (disconnected ? Limitation.DeviceDisconnected : Limitation.NoData));
                return SectionStatus.Unavailable;
            }
            foreach (var problem in data.Problems) Limit(section, problem);
            if (data.Items.IsEmpty)
            {
                if (data.Problems.IsEmpty) Limit(section, Limitation.NoData);
                return SectionStatus.Unavailable;
            }
            evidence.Add(new(section, source));
            return data.Problems.IsEmpty ? SectionStatus.Complete : SectionStatus.Partial;
        }
    }

    internal static KnownDevice? Find(RawDevice device) => device.Transport == LinkType.Bluetooth
        ? KnownDevices.FindBluetooth(device.LocalName)
        : device.Usb is { } ids ? KnownDevices.FindUsb(ids.Vendor, ids.Product, device.LocalName) : null;

    /// <summary>Whether the adapter of a supported model would accept this device, null if Windows did not give enough data.
    /// The IDs alone are not enough: the headset on a cable has the same ones. Must follow BatteryProbe.Select, its Allowed layout
    /// and the interface that HidInventory looks at. Some receivers have the same ones on interface 4.</summary>
    internal static bool? HasKnownLayout(RawDevice device, Partial<RawCollection>? hid)
    {
        if (Find(device)?.Id != "moondrop.gm01-pro" || device.Usb?.Revision is not (null or 0x0100) ||
            device.HidNodes.Count != 4 || device.HidNodes.Values.Any(i => i is not (null or 3))) return false;
        if (device.Usb?.Revision is null || device.HidNodes.ContainsValue(null) || hid is null or { Items.IsEmpty: true }) return null;
        int found = hid.Items.Count(c => c is { Page: 0x0C, Usage: 1, Input: 64, Output: 64, Feature: 0, Items.Length: 4 } &&
            new[] { ReportDirection.Input, ReportDirection.Output }.All(d => new byte[] { 0x4B, 0x54 }.All(id =>
                c.Items.Any(i => i is { Kind: ReportItemKind.Values, Bits: 8, Count: 63 } && i.Direction == d && i.ReportId == id))));
        return found == 0 && !hid.Problems.IsEmpty ? null : found == 1;
    }

    /// <summary>The GM01 Pro headset itself on a cable: one collection that accepts no reports. The adapter already explains it.</summary>
    internal static bool IsCabled(RawDevice device, Partial<RawCollection>? hid) =>
        device.HidNodes.Count == 1 && (hid is null || hid.Items.All(c => c is { Output: 0, Feature: 0 }));

    // EndpointForm follows mmdeviceapi.h EndpointFormFactor, moved by one: 0 remote, 1 speakers, 2 line, 3 headphones, 4 microphone, 5 headset, 6 handset,
    // 7 unknown digital passthrough, 8 S/PDIF, 9 display audio, 10 unknown.
    private static EndpointForm Form(uint form) => form <= 9 ? (EndpointForm)(form + 1) : EndpointForm.Unknown;

    private static string? Word(ushort? value) => value is { } v ? Hex.Word(v) : null;
    private static string? Byte(byte? value) => value is { } v ? Hex.Byte(v) : null;
    // HID 1.11, 6.2.2.7: a four-bit two's complement code.
    private static int? Exponent(uint? code) => code is { } c and <= 15 ? (int)c - (c > 7 ? 16 : 0) : null;
}
