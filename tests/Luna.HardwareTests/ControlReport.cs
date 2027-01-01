using Luna.Core;
using Luna.Devices.Moondrop;

internal static class ControlReport
{
    internal static async Task<int> RunAsync()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = stop.Token;
        if (await Gm01Telemetry.ReadFirmwareAsync(token) != "1.5.3") return 77;
        int errors = 0;
        async Task ShowAsync<T>(string name, Func<CancellationToken, Task<T>> read)
        {
            await Task.Delay(100, token);
            try { Console.WriteLine($"{name} = {await read(token)}"); }
            catch (DeviceException e) when (e.Fault is Fault.Read or Fault.Timeout)
            {
                errors++;
                Console.WriteLine($"{name} unavailable ({e.Fault})");
            }
        }
        await ShowAsync("Dual mic ENC", Gm01Telemetry.ReadDualMicEncAsync);
        await ShowAsync("LED", ct => Gm01Controls.ReadSwitchAsync(Gm01Switch.Indicator, ct));
        await ShowAsync("Prompts", Gm01Controls.ReadPromptsAsync);
        await ShowAsync("Gain", Gm01Controls.ReadGainAsync);
        await ShowAsync("Noise mode", Gm01Controls.ReadNoiseModeAsync);
        return errors == 0 ? 0 : 1;
    }
}
