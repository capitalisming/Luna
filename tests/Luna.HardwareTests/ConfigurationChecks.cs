using System.Buffers.Binary;
using Luna.Core;
using Luna.Devices.Moondrop;

internal static class ConfigurationChecks
{
    private sealed class Device : MemoryStream
    {
        internal DspSnapshot Snapshot = ProfileTrial.Flat;
        internal bool Led = true, Enc;
        internal int Writes, FailAt = -1;
        internal bool IgnoreSwitch;
        internal bool Gone;
        internal byte Prompt = 1, Gain;
        private byte[]? pending;
        private static short Fixed(double value) => checked((short)(value * 256));
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            byte[] f = input.ToArray();
            if (f.Length != 64 || f[0] != 75 || pending != null) throw new InvalidOperationException();
            int i = f[5];
            if (f[1] == 1)
            {
                Writes++;
                if (Gone) throw new IOException("Disconnected");
                if (FailAt == Writes) throw new IOException("Injected interruption");
                switch (f[2])
                {
                    case 9 when f[3] == 11 && i < 10 && f[4] == 0 && f[6] == 0 && f[7] == 0:
                        if (f.Skip(15).Any(x => x != 0)) throw new InvalidOperationException();
                        var b = new HardwareBand(i, f[14], BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(8)),
                            BinaryPrimitives.ReadInt16LittleEndian(f.AsSpan(10)) / 256d,
                            BinaryPrimitives.ReadInt16LittleEndian(f.AsSpan(12)) / 256d);
                        Snapshot = Snapshot with { Bands = Snapshot.Bands.SetItem(i, b) };
                        break;
                    case 35 when f[3] == 2:
                        Snapshot = Snapshot with { PreampDb = BinaryPrimitives.ReadInt16LittleEndian(f.AsSpan(4)) / 256d };
                        break;
                    case 43 when f[3] == 3 && f[4] <= 1 && f[5] == 100 && f[6] == 0: Prompt = f[4]; break;
                    case 38 when f[3] == 1 && f[4] <= 1: Gain = f[4]; break;
                    case 40 when f[3] == 1 && f[4] <= 1: if (!IgnoreSwitch) Led = f[4] == 1; break;
                    case 52 when f[3] == 1 && f[4] <= 1: if (!IgnoreSwitch) Enc = f[4] == 1; break;
                    default: throw new InvalidOperationException("Disallowed write");
                }
                return ValueTask.CompletedTask;
            }
            if (f[1] != 128) throw new InvalidOperationException();
            switch (f[2])
            {
                case 49: f[3] = 1; f[4] = 1; break;
                case 12: f[3] = 5; "1.5.3"u8.CopyTo(f.AsSpan(4)); break;
                case 9:
                    var band = Snapshot.Bands[i];
                    f[3] = 11;
                    BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(8), (ushort)band.Hertz);
                    BinaryPrimitives.WriteInt16LittleEndian(f.AsSpan(10), Fixed(band.Q));
                    BinaryPrimitives.WriteInt16LittleEndian(f.AsSpan(12), Fixed(band.GainDb));
                    f[14] = (byte)band.TypeCode;
                    break;
                case 35: f[3] = 2; BinaryPrimitives.WriteInt16LittleEndian(f.AsSpan(4), Fixed(Snapshot.PreampDb)); break;
                case 43: f[3] = 3; f[4] = Prompt; f[5] = 100; f[6] = 0; break;
                case 38: f[3] = 1; f[4] = Gain; break;
                case 40: f[3] = 1; f[4] = (byte)(Led ? 1 : 0); break;
                case 52: f[3] = 1; f[4] = (byte)(Enc ? 1 : 0); break;
                default: throw new InvalidOperationException("Unexpected read");
            }
            pending = f;
            return ValueTask.CompletedTask;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> output, CancellationToken token = default)
        {
            pending!.CopyTo(output);
            pending = null;
            return ValueTask.FromResult(64);
        }
    }

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Profile test failed");
    }

    private static void Reject(Action action)
    {
        try { action(); } catch (DeviceException e) when (e.Fault == Fault.Invalid) { return; }
        throw new InvalidOperationException("Invalid input accepted");
    }

    internal static async Task RunAsync()
    {
        var a = ProfileTrial.Flat;
        var b = ProfileTrial.Test;
        string json = Gm01Profiles.Export("Test", b);
        Require(Gm01Profiles.Same(Gm01Profiles.Import(json).Equalizer, b));
        Reject(() => Gm01Profiles.Import(json.Replace("gm01-pro", "other")));
        Reject(() => Gm01Profiles.Import("{"));
        Reject(() => Gm01Profiles.Import(json.Insert(1, "\"Schema\":1,")));
        Reject(() => Gm01Profiles.Normalize(b with { PreampDb = double.NaN }));
        Reject(() => Gm01Profiles.Normalize(b with { Bands = b.Bands.RemoveAt(0) }));
        Reject(() => Gm01Profiles.Normalize(b with { Bands = b.Bands.SetItem(2, b.Bands[1]) }));
        Require(Gm01Profiles.Grid(0.7, 0.1, 10) == 179d / 256);
        Require(!Gm01Profiles.Preview(b, 48000).Estimate().Risk);
        using var device = new Device();
        Require(await Gm01Configuration.ApplyCoreAsync(device, a, b, true, default) == UpdateResult.Restored);
        Require(device.Writes == 22 && Gm01Profiles.Same(a, device.Snapshot));
        foreach (var kind in Enum.GetValues<Gm01Switch>())
            Require(await Gm01Configuration.SwitchCoreAsync(device, kind, null, null, true, default) == UpdateResult.Restored);
        Require(!device.Enc && device.Led && device.Writes == 26);
        using var broken = new Device { FailAt = 5 };
        Require(await Gm01Configuration.ApplyCoreAsync(broken, a, b, false, default) == UpdateResult.Restored);
        Require(Gm01Profiles.Same(a, broken.Snapshot));
        Require(await Gm01Configuration.FeatureAsync(device, QueryKind.Prompt, [1, 100, 0], 0, true, default) == UpdateResult.Restored);
        Require(await Gm01Configuration.FeatureAsync(device, QueryKind.Gain, [0], 1, true, default) == UpdateResult.Restored);
        Require(device.Gain == 0 && device.Prompt == 1 && device.Writes == 30);
        try { await Gm01Configuration.FeatureAsync(device, QueryKind.Prompt, [1, 50, 0], 0, false, default); throw new InvalidOperationException(); }
        catch (DeviceException e) when (e.Fault == Fault.Invalid && device.Writes == 30) { }
        using var ignored = new Device { IgnoreSwitch = true };
        Require(await Gm01Configuration.SwitchCoreAsync(ignored, Gm01Switch.Indicator, true, false, false, default) == UpdateResult.Restored);
        Require(ignored.Led);
        using var live = new Device();
        var cut = a with { Bands = a.Bands.SetItem(4, a.Bands[4] with { GainDb = -0.5 }) };
        Require(await Gm01Configuration.ApplyCoreAsync(live, a, cut, false, default) == UpdateResult.Applied);
        Require(live.Writes == 1 && Gm01Profiles.Same(cut, live.Snapshot));
        Require(await Gm01Configuration.ApplyCoreAsync(live, cut, cut, false, default) == UpdateResult.Unchanged);
        try { await Gm01Configuration.ApplyCoreAsync(live, a, b, false, default); throw new InvalidOperationException(); }
        catch (DeviceException e) when (e.Fault == Fault.Invalid && live.Writes == 1) { }
        var boost = a with { Bands = a.Bands.SetItem(4, a.Bands[4] with { GainDb = 1 }) };
        try { await Gm01Configuration.ApplyCoreAsync(live, cut, boost, false, default); throw new InvalidOperationException(); }
        catch (DeviceException e) when (e.Fault == Fault.Invalid && live.Writes == 1) { }
        using var gone = new Device { Gone = true };
        Require(await Gm01Configuration.ApplyCoreAsync(gone, a, cut, false, default) == UpdateResult.Uncertain);
        Console.WriteLine("Profile JSON, ten-band trial, ENC, LED, interruption and readback guards passed.");
    }
}
