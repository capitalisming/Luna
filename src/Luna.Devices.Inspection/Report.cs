using System.Collections.Immutable;

namespace Luna.Devices.Inspection;

// The export allowlist. Everything in a saved report is a property of a record in this file.
// Strings are only identifiers in hexadecimal or words from a fixed vocabulary, see ReportGuard.
// A new property needs a review against docs/device-inspector/PRIVACY_MODEL.md and a schema change.

public enum DeviceCategory { Unknown, Headset, Headphone, InEar, TrueWireless, UsbDac, Speaker, Other }
public enum LinkType { Usb, Bluetooth }
public enum Identification { None, UsbId, UsbIdAndName, BluetoothName }
public enum SupportStatus { Unknown, Research, Supported }
public enum SectionStatus { Complete, Partial, Unavailable, NotApplicable }
public enum ReportSection { Device, Usb, Hid, Bluetooth, Audio, Firmware }
public enum ReportDirection { Input, Output, Feature }
public enum ReportItemKind { Buttons, Values }
public enum EndpointDirection { Playback, Recording }
public enum EndpointState { Active, Disabled, NotPresent, Unplugged }
public enum EndpointForm { Unknown, Remote, Speakers, LineLevel, Headphones, Microphone, Headset, Handset, Digital, Spdif, Display }
public enum DataOrigin { Hardware, Synthetic }

public enum EvidenceSource { WindowsPnpProperties, WindowsHidParser, WindowsAudioEndpoints, LunaCatalog }

public enum Limitation
{
    ModelNotIdentified,
    /// <summary>The IDs belong to a model that Luna controls, but the control channel differs, so Luna refuses the device.</summary>
    ControlLayoutDiffers,
    /// <summary>The IDs belong to a model that Luna controls, but Windows did not give enough data to check the control channel.</summary>
    ControlLayoutNotConfirmed,
    /// <summary>Windows joins related USB interfaces into one function, so some numbers can be missing.</summary>
    InterfacesGroupedByWindows,
    /// <summary>Windows gives parsed capabilities, not the raw report descriptor.</summary>
    ParsedCapabilitiesOnly,
    /// <summary>Services Windows stored at pairing. The device was not contacted.</summary>
    ServicesFromWindowsCache,
    FirmwareNotRead,
    /// <summary>Another device shares the Windows container, so its endpoints cannot be told apart.</summary>
    SharedContainer,
    NoData,
    AccessDenied,
    InUse,
    InterfaceUnavailable,
    InvalidData,
    TooMuchData,
    TimedOut,
    DeviceDisconnected,
    WindowsError
}

public sealed record DiagnosticReport(int SchemaVersion, string LunaVersion, DataOrigin Origin, DeviceSection Device, UsbSection Usb,
    HidSection Hid, BluetoothSection Bluetooth, AudioSection Audio, FirmwareSection FirmwareCompatibility,
    ImmutableArray<LimitationEntry> DiagnosticLimitations, ImmutableArray<EvidenceEntry> Evidence)
{
    public const int CurrentSchema = 1;
}

public sealed record DeviceSection(string? Manufacturer, string? Model, DeviceCategory Category, LinkType Transport,
    Identification IdentifiedBy, SupportStatus LunaSupport);

public sealed record UsbSection(SectionStatus Status, string? VendorId, string? ProductId, string? Revision,
    string? DeviceClass, string? DeviceSubclass, string? DeviceProtocol, ImmutableArray<UsbInterfaceEntry> Interfaces);
public sealed record UsbInterfaceEntry(int? Number, string? InterfaceClass, string? InterfaceSubclass, string? InterfaceProtocol);

public sealed record HidSection(SectionStatus Status, ImmutableArray<HidCollectionEntry> Collections);
/// <summary>Lengths are in bytes and include the report ID.</summary>
public sealed record HidCollectionEntry(int? InterfaceNumber, string UsagePage, string UsageId, int InputReportLength,
    int OutputReportLength, int FeatureReportLength, ImmutableArray<HidItemEntry> Items);
public sealed record HidItemEntry(ReportDirection Direction, ReportItemKind Kind, string ReportId, string UsagePage,
    string UsageMinimum, string UsageMaximum, int? ReportSize, int? ReportCount, int? LogicalMinimum, int? LogicalMaximum,
    int? PhysicalMinimum, int? PhysicalMaximum, string? Units, int? UnitExponent);

public sealed record BluetoothSection(SectionStatus Status, bool? Classic, bool? LowEnergy,
    ImmutableArray<BluetoothServiceEntry> KnownServices, int? UnlistedServiceCount);
public sealed record BluetoothServiceEntry(string Uuid, string Name);

public sealed record AudioSection(SectionStatus Status, bool? UsbAudioClass, ImmutableArray<AudioEndpointEntry> Endpoints);
public sealed record AudioEndpointEntry(EndpointDirection Direction, EndpointState State, EndpointForm Form);

/// <summary>The version in the device is never read, because that needs a vendor command.</summary>
public sealed record FirmwareSection(SectionStatus Status, ImmutableArray<string> VersionsKnownToLuna);

public sealed record LimitationEntry(ReportSection Section, Limitation Reason);
public sealed record EvidenceEntry(ReportSection Section, EvidenceSource Source);
