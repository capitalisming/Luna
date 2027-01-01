using System.Diagnostics;
using Luna.Core;
using Luna.Devices.Moondrop;

if (args is ["--offline"] or ["--battery-once"])
{
    ProtocolChecks.Run();
    await ProtocolChecks.CheckExchangeAsync();
    if (args[0] == "--offline") { AudioChecks.Run(); return 0; }
    if (!OperatingSystem.IsWindows()) return 77;
    try
    {
        Console.WriteLine($"Single battery observation: {await BatteryProbe.OnceAsync(CancellationToken.None)}%");
        return 0;
    }
    catch (DeviceException ex)
    {
        Console.WriteLine($"Observation unavailable: {ex.Fault}");
        return 1;
    }
}

if (args is ["--audio"] && OperatingSystem.IsWindows())
{
    try
    {
        Console.WriteLine(await WindowsAudio.ReadAsync(CancellationToken.None));
        return 0;
    }
    catch (DeviceException ex)
    {
        Console.WriteLine($"Core Audio unavailable: {ex.Fault}");
        return 1;
    }
}

if (args is ["--descriptors"] && OperatingSystem.IsWindows())
{
    try
    {
        foreach (var c in HidInventory.Inspect(CancellationToken.None))
            Console.WriteLine($"{c.Descriptor.Page:X4}:{c.Descriptor.Usage:X4} {c.Descriptor}");
        return 0;
    }
    catch (DeviceException ex)
    {
        Console.WriteLine($"Descriptors unavailable: {ex.Fault}");
        return 1;
    }
}

if (args is not ["--inventory"] || !OperatingSystem.IsWindows())
{
    Console.WriteLine("Skipped. Pass --inventory on Windows for passive PnP discovery only.");
    return 77;
}

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var token = deadline.Token;
var backend = new MoondropBackend();
var timer = Stopwatch.StartNew();
var devices = await backend.DiscoverAsync(token);
timer.Stop();
Console.WriteLine($"PnP inventory: {devices.Count} GM01 Pro USB interfaces in {timer.Elapsed.TotalMilliseconds:F1} ms.");
if (devices.Count == 0) return 77;
if (devices.Select(d => d.InstanceId).Distinct().Count() != devices.Count)
    throw new InvalidOperationException("Duplicate USB interface.");

foreach (var device in devices)
{
    if (device is not { VendorId: 0x35D8, ProductId: 0x0133, Transport: Transport.UsbHid, CollectionCount: > 0 })
        throw new InvalidOperationException("Unexpected inventory entry.");
    await using var session = await backend.OpenAsync(device, token);
    if (await session.ReadAsync(token) != new Reading(null, new DeviceCapabilities()))
        throw new InvalidOperationException("Unverified device state.");
    Console.WriteLine($"35D8:0133, {device.CollectionCount} HID collections. Radio link and features unknown.");
}

await using var controller = new DeviceController(backend);
await controller.RefreshAsync(token);
var state = controller.State;
var expected = devices.Count == 1 ? Fault.LinkUnknown : Fault.Multiple;
if (state is not { Status: Connection.Unavailable, Confirmed: null, Pending: null, Stale: true }
    || state.Error != expected || (devices.Count == 1 && state.Identity != devices[0]))
    throw new InvalidOperationException("Unexpected state or device topology changed during inventory.");
Console.WriteLine($"Controller: {state.Status} / {state.Error}. No settings confirmed.");
return 0;
