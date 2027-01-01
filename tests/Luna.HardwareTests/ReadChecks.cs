using Luna.Core;
using Luna.Devices.Moondrop;

internal static class ReadChecks
{
    private sealed class Receiver(bool linked = true, int badIndex = -1, CancellationTokenSource? expire = null) : MemoryStream
    {
        internal int Count { get; private set; }
        internal bool Short { get; init; }
        private byte[]? pending;
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            var data = bytes.ToArray();
            if (pending != null || data.Length != 64 || data[0] != 75 || data[1] != 128 ||
                data[3] != (data[2] == 9 ? 2 : 0) || data[4] != 0 ||
                (data[2] == 9 ? data[5] > 9 : data[5] != 0) || data.Skip(6).Any(b => b != 0))
                throw new InvalidOperationException("Unexpected output");
            Count++;
            pending = data;
            return ValueTask.CompletedTask;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> output, CancellationToken token = default)
        {
            var data = pending ?? throw new InvalidOperationException();
            pending = null;
            switch (data[2])
            {
                case 49: data[3] = 1; data[4] = (byte)(linked ? 1 : 0); break;
                case 39: data[3] = 6; data[8] = 1; data[9] = 51; break;
                case 9:
                    if (data[5] == badIndex) data[5]++;
                    data[3] = 11; data[8] = 232; data[9] = 3;
                    data[10] = 128; data[11] = 1; data[12] = 128; data[13] = 253;
                    data[14] = 2; break;
                case 35: data[3] = 2; data[5] = 252; break;
                case 12: data[3] = 3; "1.2"u8.CopyTo(data.AsSpan(4)); break;
                case 52: data[3] = 1; data[4] = 1; break;
                default: throw new InvalidOperationException("Unexpected command");
            }
            data.CopyTo(output);
            expire?.Cancel();
            return ValueTask.FromResult(Short ? 12 : 64);
        }
    }

    internal static async Task RunAsync()
    {
        if (Gm01Reader.MapError(5) == Fault.Busy || Gm01Reader.MapError(32) != Fault.Busy ||
            Gm01Reader.MapError(1167) != Fault.Removed) throw new InvalidOperationException();
        using var device = new Receiver();
        var reader = new Gm01Reader(device, default, null);
        if (await reader.BatteryAsync() != 51 || device.Count != 2) throw new InvalidOperationException();
        var dsp = await reader.DspAsync();
        if (dsp.Bands.Length != 10 || dsp.PreampDb != -4 || device.Count != 15) throw new InvalidOperationException();
        for (int i = 0; i < 10; i++)
            if (dsp.Bands[i] != new HardwareBand(i, 2, 1000, 1.5, -2.5)) throw new InvalidOperationException();
        if (await reader.FirmwareAsync() != "1.2" || !await reader.EncAsync()) throw new InvalidOperationException();
        using var lost = new Receiver(false);
        using var wrong = new Receiver(badIndex: 1);
        using var truncated = new Receiver { Short = true };
        foreach (var test in new[] { lost, wrong, truncated })
        {
            try { await new Gm01Reader(test, default, null).DspAsync(); throw new InvalidOperationException(); }
            catch (DeviceException ex) when (ex.Fault == (test == lost ? Fault.LinkLost : Fault.Read)) { }
        }
        if (lost.Count != 1 || wrong.Count != 3 || truncated.Count != 1) throw new InvalidOperationException();
        using var cancel = new CancellationTokenSource();
        using var delayed = new Receiver(expire: cancel);
        for (int i = 0; i < 2; i++)
        {
            try { await new Gm01Reader(delayed, cancel.Token, null).BatteryAsync(); throw new InvalidOperationException(); }
            catch (OperationCanceledException) when (delayed.Count == 1) { }
        }
        Console.WriteLine("GM01 link, battery, DSP, firmware, ENC, mismatched replies and cancellation passed.");
    }
}
