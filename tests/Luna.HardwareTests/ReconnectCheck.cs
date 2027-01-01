using Luna.Core;
using Luna.Devices.Moondrop;

internal static class ReconnectCheck
{
    internal static async Task<int> RunAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct = deadline.Token;
        var backend = MoondropBackend.WithReadOnlyTelemetry();
        await using var controller = new DeviceController(backend);
        async Task WaitAsync(bool present)
        {
            int stable = 0;
            while (stable < 3)
            {
                await Task.Delay(400, ct);
                var devices = await backend.DiscoverAsync(ct);
                if (devices.Count > 1) throw new DeviceException(Fault.Multiple);
                bool matches = present ? devices.Count == 1 && devices[0].CollectionCount == 4 : devices.Count == 0;
                stable = matches ? stable + 1 : 0;
            }
        }

        async Task<DspSnapshot> CaptureAsync()
        {
            await controller.RefreshAsync(ct);
            var state = controller.State;
            Console.WriteLine($"Controller={state.Status} fault={state.Error} stale={state.Stale} battery={state.Confirmed?.BatteryPercent}");
            if (state is not { Status: Connection.Connected, Stale: false, Confirmed.Linked: true })
                throw new DeviceException(state.Error == Fault.None ? Fault.Read : state.Error);
            return await Gm01Telemetry.ReadEqualizerAsync(ct);
        }

        try
        {
            var before = await CaptureAsync();
            Console.WriteLine("UNPLUG the dongle now. Wait for REINSERT.");
            await WaitAsync(false);
            await controller.RefreshAsync(ct);
            if (controller.State is not { Status: Connection.Disconnected, Confirmed: null, Stale: true })
                throw new DeviceException(Fault.Invalid);
            Console.WriteLine("Disconnected. Old data cleared. REINSERT the same dongle now.");
            await WaitAsync(true);
            Console.WriteLine("USB detected. Waiting 10 seconds for the radio link.");
            await Task.Delay(10000, ct);
            var after = await CaptureAsync();
            bool same = before.PreampDb == after.PreampDb && before.Bands.SequenceEqual(after.Bands);
            Console.WriteLine($"Reconnected. Ten bands and preamp unchanged={same}");
            return same ? 0 : 1;
        }
        catch (DeviceException e) { Console.WriteLine($"Reconnect stopped: {e.Fault}"); return 1; }
        catch (OperationCanceledException) { Console.WriteLine("Reconnect timed out."); return 1; }
    }
}
