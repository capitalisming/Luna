using System.Collections.Immutable;

namespace Luna.Devices.Inspection;

// Internal data. It may hold local names and handles and is never serialized, see ReportProjection.

internal sealed record RawInterface(uint Node, byte? Number, UsbClass? Class);
/// <param name="Node">A temporary devnode number. Windows can reuse it after the device is gone.</param>
internal sealed record RawDevice(LinkType Transport, uint Node, Guid Container, string LocalName, UsbIds? Usb, UsbClass? Class,
    ImmutableArray<RawInterface> Interfaces, ImmutableDictionary<uint, byte?> HidNodes,
    bool Classic, bool LowEnergy, ImmutableArray<Guid> Services, bool ContainerShared)
{
    internal bool Same(RawDevice other) => (Transport, Node, Container, Usb?.Vendor, Usb?.Product) ==
        (other.Transport, other.Node, other.Container, other.Usb?.Vendor, other.Usb?.Product);
}

internal sealed record RawItem(ReportDirection Direction, ReportItemKind Kind, byte ReportId, ushort Page, ushort UsageMin, ushort UsageMax,
    ushort? Bits = null, ushort? Count = null, int? LogicalMin = null, int? LogicalMax = null, int? PhysicalMin = null, int? PhysicalMax = null,
    uint? Units = null, uint? Exponent = null);
internal sealed record RawCollection(byte? Interface, ushort Page, ushort Usage, ushort Input, ushort Output, ushort Feature,
    ImmutableArray<RawItem> Items);
internal sealed record RawEndpoint(EndpointDirection Direction, EndpointState State, uint Form);
internal sealed record Partial<T>(ImmutableArray<T> Items, ImmutableArray<Limitation> Problems);

/// <summary>Everything the Inspector can ask of Windows. There is deliberately no operation that changes or contacts a device.</summary>
internal interface IReadOnlyPlatform
{
    ImmutableArray<RawDevice> Scan(CancellationToken token);
    Partial<RawCollection> ReadHid(RawDevice device, CancellationToken token);
    Partial<RawEndpoint> ReadAudio(RawDevice device, CancellationToken token);
}

/// <summary>A failed read of one section. Carries a code only, never the text of a Windows error.</summary>
internal sealed class SectionException(Limitation reason) : Exception(reason.ToString())
{
    internal Limitation Reason { get; } = reason;
}
