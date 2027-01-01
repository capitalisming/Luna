using Luna.Core;
using Luna.Devices.Moondrop;
using System.Buffers.Binary;

internal static class BandTrial
{
    private static readonly int[] Frequencies = [25, 53, 113, 240, 509, 1082, 2299, 4885, 10378, 20000];

    private static bool Baseline(DspSnapshot snapshot) =>
        snapshot.PreampDb == 0 && snapshot.Bands.Length == 10 &&
        snapshot.Bands.Select((band, i) => band == new HardwareBand(i, 2, Frequencies[i], 179d / 256, 0)).All(b => b);

    internal static async Task<bool> ExecuteAsync(Stream stream, CancellationToken token, Action<string> log)
    {
        var reader = new Gm01Reader(stream, token, null);
        if (await reader.FirmwareAsync() != "1.5.3") throw new DeviceException(Fault.Unsupported);
        var initial = await reader.DspAsync();
        if (!Baseline(initial)) throw new DeviceException(Fault.Invalid);
        log("All ten bands and preamp match the approved baseline.");
        await Task.Delay(80, token);
        token.ThrowIfCancellationRequested();
        bool observed;
        try
        {
            await Gm01Equalizer.SendVerifiedBandAsync(stream, -1, token);
            var sample = await reader.SingleBandAsync(5);
            observed = sample == (initial.Bands[5] with { GainDb = -1 });
            log($"1082 Hz readback: {sample.GainDb} dB. Exact match={observed}");
        }
        finally
        {
            // Keep the same handle. Never resolve a replacement dongle for rollback.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            await Task.Delay(80, cleanup.Token);
            await Gm01Equalizer.SendVerifiedBandAsync(stream, 0, cleanup.Token);
            var final = await new Gm01Reader(stream, cleanup.Token, null).DspAsync();
            if (!Baseline(final)) throw new DeviceException(Fault.Read);
            log("RESTORED: ten bands and preamp identical to baseline.");
        }
        return observed;
    }

    internal static async Task<int> OperatorAsync()
    {
        Console.WriteLine("Closed Hub, paused sound, verified flat EQ? 1082 Hz: 0 -> -1 -> 0 dB. No save.");
        Console.WriteLine("Keep USB connected. Type TRIAL to confirm this single run.");
        if (Console.IsInputRedirected || Console.ReadLine() != "TRIAL") return 77;
        using var stop = new CancellationTokenSource();
        void Cancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; stop.Cancel(); }
        Console.CancelKeyPress += Cancel;
        try
        {
            bool ok = await Gm01Reader.WithTransportAsync((s, ct) => ExecuteAsync(s, ct, Console.WriteLine), stop.Token, Console.WriteLine);
            Console.WriteLine(ok ? "Change and restoration verified." : "Change unconfirmed. Do not repeat.");
            return ok ? 0 : 1;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Console.WriteLine($"Trial stopped: {(e is DeviceException d ? d.Fault.ToString() : e.GetType().Name)}");
            Console.WriteLine("Do not retry. If RESTORED is absent, verify EQ before playback. Original 1082 Hz gain: 0 dB.");
            return 1;
        }
        finally { Console.CancelKeyPress -= Cancel; }
    }

    private sealed class SimulatedDsp(bool failRead, bool wrongBaseline, bool unsupported = false) : MemoryStream
    {
        private byte[]? reply;
        internal int Changes { get; private set; }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            var data = buffer.ToArray();
            if (data[1] == 1)
            {
                if (++Changes > 2 || !data.Take(15).SequenceEqual(new byte[] {75,1,9,11,0,5,0,0,58,4,179,0,0,
                    Changes == 1 ? (byte)255 : (byte)0,2}) || data.Skip(15).Any(b => b != 0))
                    throw new InvalidOperationException();
                return ValueTask.CompletedTask;
            }
            switch (data[2])
            {
                case 12:
                    data[3] = 5;
                    "1.5.3"u8.CopyTo(data.AsSpan(4));
                    if (unsupported) data[8] = 52;
                    break;
                case 49: data[3] = 1; data[4] = 1; break;
                case 35: data[3] = 2; break;
                case 9:
                    data[3] = 11;
                    BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8), (ushort)Frequencies[data[5]]);
                    data[10] = 179; data[14] = 2;
                    if (wrongBaseline) data[10] = 180;
                    if (Changes == 1 && data[5] == 5) data[13] = 255;
                    if (Changes == 1 && failRead) data[3] = 0;
                    break;
                default: throw new InvalidOperationException();
            }
            reply = data;
            return ValueTask.CompletedTask;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> output, CancellationToken ct = default)
        {
            reply!.CopyTo(output);
            reply = null;
            return ValueTask.FromResult(64);
        }
    }

    internal static async Task TestAsync()
    {
        for (int i = 0; i < 3; i++)
        {
            using var model = new SimulatedDsp(i == 1, i == 2);
            try
            {
                if (!await ExecuteAsync(model, default, _ => { }) || i != 0) throw new InvalidOperationException();
            }
            catch (DeviceException ex) when ((i == 1 && ex.Fault == Fault.Read) || (i == 2 && ex.Fault == Fault.Invalid)) { }
            if (model.Changes != (i == 2 ? 0 : 2)) throw new InvalidOperationException();
        }
        using var simulated = new SimulatedDsp(false, false);
        var original = await new Gm01Reader(simulated, default, null).DspAsync();
        using var unknown = new SimulatedDsp(false, false, true);
        try { await Gm01Equalizer.ChangeAsync(unknown, original, -1, default); throw new InvalidOperationException(); }
        catch (DeviceException e) when (e.Fault == Fault.Unsupported && unknown.Changes == 0) { }
        var lowered = await Gm01Equalizer.ChangeAsync(simulated, original, -1, default);
        if (lowered.Bands[5].GainDb != -1 || simulated.Changes != 1) throw new InvalidOperationException();
        try { await Gm01Equalizer.ChangeAsync(simulated, original, 0, default); throw new InvalidOperationException(); }
        catch (DeviceException e) when (e.Fault == Fault.Invalid) { }
        try { await Gm01Equalizer.ChangeAsync(simulated, lowered, 1, default); throw new InvalidOperationException(); }
        catch (DeviceException e) when (e.Fault == Fault.Invalid) { }
        await Gm01Equalizer.ChangeAsync(simulated, lowered, -1, default);
        var restored = await Gm01Equalizer.ChangeAsync(simulated, lowered, 0, default);
        if (!Baseline(restored) || simulated.Changes != 2) throw new InvalidOperationException();
        Console.WriteLine("Trial baseline guard, verified change and rollback after bad read passed.");
    }
}
