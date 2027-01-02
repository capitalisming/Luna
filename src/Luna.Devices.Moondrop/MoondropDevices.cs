using Luna.Core;

namespace Luna.Devices.Moondrop;

/// <summary>Every supported model is listed here and nowhere else.</summary>
public static class MoondropDevices
{
    internal static readonly DeviceModel Gm01 = new("moondrop.gm01-pro", "MOONDROP", "GM01 Pro", DeviceKind.Headset, EqualizerLimits.TenBand);

    public static DeviceRegistry Registry(IDeviceInspector? inspector) => new([new(Gm01, new LiveBackend())], inspector);
}
