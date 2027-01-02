using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Luna.Core;

namespace Luna.Devices.Moondrop;

/// <summary>Passive Windows PnP inventory. A USB receiver does not prove a radio link.</summary>
public sealed class MoondropBackend : IDeviceBackend
{
    private readonly bool telemetry;
    public MoondropBackend() { }
    private MoondropBackend(bool enabled) => telemetry = enabled;
    public static MoondropBackend WithReadOnlyTelemetry() => new(true);

    private const string Prefix = "usb-";

    /// <summary>The USB interface of this receiver among the present ones. Windows may reuse the number later.</summary>
    internal static uint Node(DeviceIdentity device) => device.InstanceId.StartsWith(Prefix, StringComparison.Ordinal) &&
        uint.TryParse(device.InstanceId.AsSpan(Prefix.Length), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint node)
        ? node : throw new DeviceException(Fault.Invalid);

    // Windows makes the container up itself when a device has no serial number, per USB port.
    internal static string Key(string model, Guid container) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{model}/{container:N}")), 0, 16);

    public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token) =>
        Task.Run<IReadOnlyList<DeviceIdentity>>(() =>
        {
            if (!OperatingSystem.IsWindows()) throw new DeviceException(Fault.Unsupported);
            return Identify(HidInventory.Scan(token), HidInventory.FindContainer);
        }, token);

    /// <summary>A receiver without a container was unplugged after the scan. It must not hide the others.</summary>
    internal static DeviceIdentity[] Identify(IEnumerable<KeyValuePair<uint, int>> found, Func<uint, Guid?> container) =>
        [.. Receivers(found).Select(item => (item.Key, item.Value, Container: container(item.Key))).Where(r => r.Container != null)
            .Select(r => new DeviceIdentity(0x35D8, 0x0133, MoondropDevices.Gm01.Manufacturer, MoondropDevices.Gm01.Name,
                MoondropDevices.Gm01.Id, $"{Prefix}{r.Key:X}", Transport.UsbHid, r.Value)
                { StableKey = Key(MoondropDevices.Gm01.Id, r.Container!.Value) })];

    internal static Task<bool> CabledAsync(CancellationToken token) =>
        Task.Run(() => OperatingSystem.IsWindows() && Cabled(HidInventory.Scan(token)), token);

    /// <summary>With several receivers nothing tells whose headset is on the cable, so the cable explains nothing.</summary>
    internal static bool Cabled(IReadOnlyDictionary<uint, int> found) => found.Values.Any(n => n == 1) && found.Values.Count(n => n > 1) <= 1;

    /// <summary>A headset charging from this PC is a second device with one collection. The receiver controls it.</summary>
    internal static IEnumerable<KeyValuePair<uint, int>> Receivers(IEnumerable<KeyValuePair<uint, int>> found)
    {
        var all = found.ToArray();
        return all.Any(p => p.Value > 1) ? all.Where(p => p.Value > 1) : all;
    }

    public Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (device is not
            {
                VendorId: 0x35D8, ProductId: 0x0133,
                Transport: Transport.UsbHid, CollectionCount: > 0
            } || device.ModelId != MoondropDevices.Gm01.Id)
            throw new DeviceException(Fault.Invalid);

        // A logical session only. The first read checks for removal since discovery.
        return Task.FromResult<IDeviceSession>(new InventorySession(this, device));
    }

    private sealed class InventorySession(MoondropBackend owner, DeviceIdentity identity) : IDeviceSession
    {
        private volatile bool closed;

        public async Task<Reading> ReadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (closed) throw new DeviceException(Fault.Removed);
            var devices = await owner.DiscoverAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (closed || !devices.Contains(identity)) throw new DeviceException(Fault.Removed);
            if (!owner.telemetry) return new Reading(null, new DeviceCapabilities());
            if (devices.Count != 1) throw new DeviceException(Fault.Multiple);
            var status = await Gm01Telemetry.ReadStatusAsync(token).ConfigureAwait(false);
            var current = await owner.DiscoverAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (closed || current.Count != 1 || current[0] != identity) throw new DeviceException(Fault.Removed);
            return status;
        }

        public Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            throw new DeviceException(closed ? Fault.Removed : Fault.Unsupported);
        }

        public ValueTask DisposeAsync()
        {
            closed = true;
            return ValueTask.CompletedTask;
        }
    }
}
