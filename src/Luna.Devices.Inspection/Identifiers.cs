using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Luna.Devices.Inspection;

internal static class Hex
{
    internal static string Word(ushort value) => $"0x{value:X4}";
    internal static string Byte(byte value) => $"0x{value:X2}";
    internal static string Unit(uint value) => $"0x{value:X8}";
    internal static ushort Parse(string text) => ushort.Parse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}

internal sealed record UsbIds(ushort Vendor, ushort Product, ushort? Revision, byte? Interface);
internal sealed record UsbClass(byte Class, byte Subclass, byte Protocol);

/// <summary>Takes typed numbers out of Windows hardware IDs. The text itself can hold an address and goes no further.</summary>
internal static partial class HardwareIds
{
    internal static UsbIds? Usb(IEnumerable<string> ids)
    {
        UsbIds? best = null;
        foreach (string id in ids)
        {
            if (UsbPattern().Match(id) is not { Success: true } m) continue;
            var found = new UsbIds(Word(m, "vid"), Word(m, "pid"), m.Groups["rev"].Success ? Word(m, "rev") : null,
                m.Groups["mi"].Success ? (byte)Word(m, "mi") : null);
            if (best is null || (best.Revision is null && found.Revision is not null)) best = found;
        }
        return best;
    }

    internal static UsbClass? Class(IEnumerable<string> compatible) =>
        compatible.Select(id => ClassPattern().Match(id)).FirstOrDefault(m => m.Success) is { } m
            ? new((byte)Word(m, "c"), (byte)Word(m, "s"), (byte)Word(m, "p")) : null;

    internal static Guid? Service(IEnumerable<string> ids) =>
        ids.Select(id => ServicePattern().Match(id)).FirstOrDefault(m => m.Success) is { } m ? Guid.Parse(m.Groups["uuid"].Value) : null;

    private static ushort Word(Match match, string group) =>
        ushort.Parse(match.Groups[group].Value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;

    [GeneratedRegex(@"\A(USB|HID)\\VID_(?<vid>[0-9A-F]{4})&PID_(?<pid>[0-9A-F]{4})(&REV_(?<rev>[0-9A-F]{4}))?(&MI_(?<mi>[0-9A-F]{2}))?(&Col[0-9A-F]{2})?\z", Options)]
    private static partial Regex UsbPattern();
    [GeneratedRegex(@"\AUSB\\(Dev)?Class_(?<c>[0-9A-F]{2})&SubClass_(?<s>[0-9A-F]{2})&Prot_(?<p>[0-9A-F]{2})\z", Options)]
    private static partial Regex ClassPattern();
    [GeneratedRegex(@"\A(BTHENUM|BTHLEDEVICE)\\\{(?<uuid>[0-9A-F]{8}(-[0-9A-F]{4}){3}-[0-9A-F]{12})\}", Options)]
    private static partial Regex ServicePattern();
}

/// <summary>Services that may be named in a report. They are the same for every unit. Anything else is only counted.</summary>
internal static class BluetoothServices
{
    private static Guid Short(ushort id) => new(id, 0, 0x1000, 0x80, 0, 0, 0x80, 0x5F, 0x9B, 0x34, 0xFB);

    internal static readonly FrozenDictionary<Guid, string> Known = new Dictionary<Guid, string>
    {
        [Short(0x1101)] = "Serial Port",
        [Short(0x1108)] = "Headset",
        [Short(0x110A)] = "Audio Source",
        [Short(0x110B)] = "Audio Sink",
        [Short(0x110C)] = "AV Remote Control Target",
        [Short(0x110E)] = "AV Remote Control",
        [Short(0x111E)] = "Hands-Free",
        [Short(0x1131)] = "Headset HS",
        [Short(0x1800)] = "Generic Access",
        [Short(0x1801)] = "Generic Attribute",
        [Short(0x180A)] = "Device Information",
        [Short(0x180F)] = "Battery",
        [Short(0x1812)] = "Human Interface Device",
        [Short(0x1844)] = "Volume Control",
        [Short(0x184E)] = "Audio Stream Control",
        [Short(0x1850)] = "Published Audio Capabilities",
        // Published by vendors for a whole product range, see docs/hardware/SHARED_HARDWARE_PLATFORMS.md.
        [new("00001100-d102-11e1-9b23-00025b00a5a5")] = "GAIA",
        [new("00001107-d102-11e1-9b23-00025b00a5a5")] = "GAIA Serial",
        [new("9eca0000-7f3a-4f32-9a38-a91b2c6e0100")] = "MOONDROP 9ECA",
    }.ToFrozenDictionary();

    private static readonly FrozenSet<Guid> Audio =
        new[] { Short(0x1108), Short(0x110B), Short(0x111E), Short(0x1131), Short(0x184E) }.ToFrozenSet();

    internal static bool IsAudio(Guid service) => Audio.Contains(service);
}
