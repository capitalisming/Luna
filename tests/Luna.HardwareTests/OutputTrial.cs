using Luna.Core;
using Luna.Devices.Moondrop;

internal static class OutputTrial
{
    internal static async Task<int> RunAsync()
    {
        Console.WriteLine("Headset OFF your ears, playback and calls stopped, Hub closed. Keep USB connected.");
        Console.WriteLine("Prompts on -> off -> on (level 100, voice 0 unchanged). Gain High -> Mid -> High. No save.");
        Console.WriteLine("Type OUTPUT for one cycle. Enter cancels.");
        if (Console.IsInputRedirected || Console.ReadLine() != "OUTPUT") return 77;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        void Cancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; stop.Cancel(); }
        Console.CancelKeyPress += Cancel;
        try
        {
            await Gm01Reader.WithTransportAsync(async (io, ct) =>
            {
                if (await Gm01Configuration.FeatureAsync(io, QueryKind.Prompt, [1, 100, 0], 0, true, ct, Console.WriteLine) != UpdateResult.Restored)
                    throw new DeviceException(Fault.Write);
                await Task.Delay(120, ct);
                if (await Gm01Configuration.FeatureAsync(io, QueryKind.Gain, [0], 1, true, ct, Console.WriteLine) != UpdateResult.Restored)
                    throw new DeviceException(Fault.Write);
                return true;
            }, stop.Token);
            await Task.Delay(120, stop.Token);
            var prompts = await Gm01Controls.ReadPromptsAsync(stop.Token);
            await Task.Delay(120, stop.Token);
            var gain = await Gm01Controls.ReadGainAsync(stop.Token);
            if (prompts != new PromptSettings(true, 100, 0) || gain != Gm01Gain.High)
                throw new DeviceException(Fault.Read);
            Console.WriteLine($"PASS: {prompts}, gain={gain}. Both restored.");
            return 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Console.WriteLine($"STOP: {(e is DeviceException d ? d.Fault.ToString() : e.GetType().Name)}. Do not repeat. Verify controls before playback.");
            return 1;
        }
        finally { Console.CancelKeyPress -= Cancel; }
    }
}
