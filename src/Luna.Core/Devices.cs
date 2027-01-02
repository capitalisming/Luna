using System.Collections.Immutable;

namespace Luna.Core;

/// <summary>What the equipment is. How it connects is a <see cref="Transport"/>, the two are independent.</summary>
public enum DeviceKind { Unknown, Headset, DspIem, UsbDac, TrueWireless }

/// <summary>One opened connection. Every reconnect gets a new number, which is never reused in this process.</summary>
public readonly record struct DeviceSessionId(long Value);

/// <summary>The exact connection a change was made for. It never fits another device or a later connection.</summary>
public sealed record DeviceTarget(string InstanceId, DeviceSessionId Session);

/// <summary>A supported model. Nothing here proves that a feature works, a session reports that.</summary>
public sealed record DeviceModel(string Id, string Manufacturer, string Name, DeviceKind Kind, EqualizerLimits? Equalizer = null);

/// <summary>A model and the code that finds and opens it. The backend may only report identities with this ModelId.</summary>
public sealed record DeviceAdapter(DeviceModel Model, IDeviceBackend Backend);

/// <summary>A system interface of an unrecognized device, described without serial numbers or device paths.</summary>
public sealed record DeviceEndpoint(string Kind, string Description);

/// <summary>A device that no adapter claims. There is no way to open it or to send it anything.</summary>
public sealed record UnknownDevice(string Name, string? Manufacturer, ushort? VendorId, ushort? ProductId,
    Transport? Transport, ImmutableArray<DeviceEndpoint> Endpoints);

/// <summary>Reads what Windows already knows. Implementations never write to a device.</summary>
public interface IDeviceInspector
{
    Task<IReadOnlyList<UnknownDevice>> InspectAsync(CancellationToken token);
}
