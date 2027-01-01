using Luna.Core;
using Luna.Devices.Moondrop;
using System.Collections.Immutable;

internal static class ProfileTrial
{
    internal static readonly DspSnapshot Flat = new(new[] { 25, 53, 113, 240, 509, 1082, 2299, 4885, 10378, 20000 }
        .Select((hz, i) => new HardwareBand(i, 2, hz, 179d / 256, 0)).ToImmutableArray(), 0);
    internal static readonly DspSnapshot Test = new(Flat.Bands.Select(b => b with
    {
        TypeCode = b.Index switch { 0 => 1, 9 => 3, _ => 2 },
        Hertz = b.Index == 5 ? 1100 : b.Hertz,
        Q = b.Index == 5 ? 0.75 : b.Q,
        GainDb = b.Index % 2 == 0 ? -0.5 : -1
    }).ToImmutableArray(), -2);

    internal static async Task<int> RunAsync()
    {
        Console.WriteLine("GM01 1.5.3. Stop audio and calls. Close Hub. Leave USB connected.");
        Console.WriteLine("One EQ cut trial, then ENC and LED separately. Each restored before continuing. No save.");
        Console.WriteLine("Type CHECK to proceed or press Enter to skip.");
        if (Console.IsInputRedirected || Console.ReadLine() != "CHECK") return 77;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        void Cancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; stop.Cancel(); }
        Console.CancelKeyPress += Cancel;
        try
        {
            var token = stop.Token;
            var eq = await Gm01Reader.WithTransportAsync((s, ct) =>
                Gm01Configuration.ApplyCoreAsync(s, Flat, Test, true, ct, Console.WriteLine), token);
            if (eq != UpdateResult.Restored) throw new DeviceException(Fault.Write);
            foreach (var control in new[] { Gm01Switch.DualMicEnc, Gm01Switch.Indicator })
            {
                await Task.Delay(200, token);
                var result = await Gm01Reader.WithTransportAsync((s, ct) =>
                    Gm01Configuration.SwitchCoreAsync(s, control, null, null, true, ct, Console.WriteLine), token);
                if (result != UpdateResult.Restored) throw new DeviceException(Fault.Write);
            }
            await Task.Delay(200, token);
            if (!Gm01Profiles.Same(await Gm01Telemetry.ReadEqualizerAsync(token), Flat))
                throw new DeviceException(Fault.Read);
            Console.WriteLine("PASS: EQ, preamp, dual mic ENC and LED restored. Final EQ is flat.");
            return 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Console.WriteLine($"STOP: {(e is DeviceException d ? d.Fault.ToString() : e.GetType().Name)}. Do not repeat.");
            Console.WriteLine("Verify original settings before playback if restoration was not confirmed.");
            return 1;
        }
        finally { Console.CancelKeyPress -= Cancel; }
    }
}
