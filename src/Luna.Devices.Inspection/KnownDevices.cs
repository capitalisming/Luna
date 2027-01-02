using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Luna.Devices.Inspection;

public enum ControlFamily { SpvMain, SpvHeadset, SpvVariant, KtMicro, Synopsys, Comtrue, Gaia }
public enum KnownTransport { UsbHid, UsbVendor, BluetoothClassic, BluetoothLe }
public enum EvidenceLevel { VerifiedOnHardware, OfficialDocumentation, SourceCodeVerified, CommunityReported, Inferred, Unverified, ConflictingEvidence, NotSupported }
public enum KnownCapability { ParametricEq, FactoryPresets, Battery, Anc, Transparency, Enc, Led, VoicePrompts, OutputGain, Volume, DacFilter }

/// <param name="ProductName">Set if other products use the same pair of IDs.</param>
public sealed record UsbIdentifier(string VendorId, string ProductId, string? ProductName = null)
{
    internal ushort Vendor => Hex.Parse(VendorId);
    internal ushort Product => Hex.Parse(ProductId);
}

/// <summary>Research facts about a product. An entry is not a permission to send it anything.</summary>
public sealed record KnownDevice(string Id, string Manufacturer, string Model, DeviceCategory Category,
    ImmutableArray<KnownTransport> Transports, ImmutableArray<UsbIdentifier> Usb, ImmutableArray<string> BluetoothNames,
    ControlFamily ControlFamily, ImmutableArray<KnownCapability> DocumentedCapabilities, ImmutableArray<string> KnownFirmware,
    EvidenceLevel Evidence, SupportStatus Support, DateOnly Checked, ImmutableArray<string> References);

public static class KnownDevices
{
    private sealed record Document(int Version, ImmutableArray<KnownDevice> Devices);

    public static ImmutableArray<KnownDevice> All { get; } = Load();

    internal static KnownDevice? FindUsb(ushort vendor, ushort product, string? productName) =>
        All.FirstOrDefault(d => d.Usb.Any(u => u.Vendor == vendor && u.Product == product &&
            (u.ProductName is null || u.ProductName.Equals(productName, StringComparison.Ordinal))));

    internal static KnownDevice? FindBluetooth(string? name) =>
        name is null ? null : All.FirstOrDefault(d => d.BluetoothNames.Contains(name, StringComparer.Ordinal));

    internal static bool IsKnownVendor(ushort vendor) => All.Any(d => d.Usb.Any(u => u.Vendor == vendor));

    private static ImmutableArray<KnownDevice> Load()
    {
        using var stream = typeof(KnownDevices).Assembly.GetManifestResourceStream("known-devices.json")!;
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
        };
        var document = JsonSerializer.Deserialize<Document>(stream, options)!;
        return document.Version == 1 ? document.Devices : throw new InvalidDataException("known-devices.json version");
    }
}
