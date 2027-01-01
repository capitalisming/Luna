using System.Diagnostics;
using Luna.Core;
using Luna.Devices.Moondrop;

if (args is ["--output-trial"] && OperatingSystem.IsWindows()) return await OutputTrial.RunAsync();
if (args is ["--profile-trial"] && OperatingSystem.IsWindows()) return await ProfileTrial.RunAsync();
if (args is ["--faults"]) { await FaultChecks.RunAsync(); return 0; }
if (args is ["--curve"]) { await CurveChecks.RunAsync(); return 0; }
if (args is ["--profile-tests"]) { await ConfigurationChecks.RunAsync(); return 0; }

if (args is ["--controls"] && OperatingSystem.IsWindows())
{
    try { return await ControlReport.RunAsync(); }
    catch (DeviceException e) { Console.WriteLine($"Stopped: {e.Fault}"); return 1; }
    catch (OperationCanceledException) { Console.WriteLine("Timed out"); return 1; }
}

if (args is ["--reconnect"] && OperatingSystem.IsWindows()) return await ReconnectCheck.RunAsync();

if (args is ["--status"] && OperatingSystem.IsWindows())
{
    await using var live = new DeviceController(MoondropBackend.WithReadOnlyTelemetry());
    await live.RefreshAsync(CancellationToken.None);
    var snapshot = live.State;
    Console.WriteLine($"Controller={snapshot.Status}, fault={snapshot.Error}, stale={snapshot.Stale}, battery={snapshot.Confirmed?.BatteryPercent}");
    return snapshot is { Status: Connection.Connected, Stale: false, Confirmed.BatteryPercent: >= 0 and <= 100 } ? 0 : 1;
}

if (args is ["--trial-1082"] && OperatingSystem.IsWindows()) return await BandTrial.OperatorAsync();

if (args is ["--dsp-read"] or ["--firmware"] or ["--enc"] or ["--link"])
{
    if (!OperatingSystem.IsWindows()) return 77;
    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    try
    {
        switch (args[0])
        {
            case "--link":
                Console.WriteLine($"Linked={await Gm01Reader.RunAsync(r => r.LinkedAsync(), stop.Token, Console.WriteLine)}");
                break;
            case "--firmware":
                Console.WriteLine($"Firmware={await Gm01Reader.RunAsync(r => r.FirmwareAsync(), stop.Token, Console.WriteLine)}");
                break;
            case "--enc":
                Console.WriteLine($"Dual mic ENC={await Gm01Reader.RunAsync(r => r.EncAsync(), stop.Token, Console.WriteLine)}");
                break;
            case "--dsp-read":
                var snapshot = await Gm01Reader.RunAsync(r => r.DspAsync(), stop.Token, Console.WriteLine);
                foreach (var band in snapshot.Bands) Console.WriteLine(band);
                Console.WriteLine($"Preamp={snapshot.PreampDb} dB");
                break;
        }
        return 0;
    }
    catch (DeviceException ex) { Console.WriteLine($"Read stopped: {ex.Fault}"); return 1; }
}

if (args is ["--access"] && OperatingSystem.IsWindows())
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    try { AccessChecks.Run(timeout.Token); return 0; }
    catch (DeviceException ex) { Console.WriteLine($"Access test stopped: {ex.Fault}"); return 1; }
}

if (args is ["--offline"] or ["--battery-once"])
{
    ProtocolChecks.Run();

    if (args[0] == "--offline")
    {
        // These run beside the older checks and end before the pacing check, which needs a quiet process.
        var faults = Task.Run(FaultChecks.RunAsync);
        var curves = Task.Run(CurveChecks.RunAsync);
        await ConfigurationChecks.RunAsync(); await ReadChecks.RunAsync(); await BandTrial.TestAsync(); AudioChecks.Run(); await LiveSessionChecks.RunAsync(); await PreampChecks.RunAsync();
        await Task.WhenAll(faults, curves);
        await QuickSwitchChecks.RunAsync(); await UnsupportedDeviceChecks.RunAsync();
        return 0;
    }
    if (!OperatingSystem.IsWindows()) return 77;
    try
    {
        Console.WriteLine($"Single battery observation: {await BatteryProbe.OnceAsync(CancellationToken.None, Console.WriteLine)}%");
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
