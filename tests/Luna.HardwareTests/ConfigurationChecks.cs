using System.Buffers.Binary;
using Luna.Core;
using Luna.Devices.Moondrop;

internal static class ConfigurationChecks
{
    internal sealed class Device : MemoryStream
    {
        internal DspSnapshot Snapshot = ProfileTrial.Flat;
        internal bool Led = true, Enc;
        internal int Writes, FailAt = -1;
        // FailAfter: the write takes effect and then reports an error.
        internal int FailAfter = -1;
        internal List<DspSnapshot> States = []; // The equalizer after every accepted write.
        internal Func<byte, bool>? GarbleIf;
        internal Func<byte, int, bool>? IgnoreIf; // A write the headset accepts and drops.
        internal List<(string Op, long Time)> Log = []; // W or R, command and band index.
        internal int Overlaps; // Frames sent while a reply was still unread.
        internal bool IgnoreSwitch;
        internal bool Gone;
        internal bool Linked = true;
        internal string Firmware = "1.5.3";
        internal byte Battery = 83;
        // A command in Garbled gets a malformed reply. Its real reply could still arrive on that handle.
        internal HashSet<byte> Garbled = [];
        internal bool LateReplyPossible;
        internal int QueriesAfterFailure;
        internal byte Prompt = 1, Gain;
        private byte[]? pending;
        private static short Fixed(double value) => checked((short)(value * 256));
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            byte[] f = input.ToArray();
            if (f.Length != 64 || f[0] != 75) throw new InvalidOperationException();
            if (pending != null)
            {
                Overlaps++;
                throw new InvalidOperationException("Query while a reply is outstanding");
            }
            int i = f[5];
            Log.Add(((f[1] == 1 ? "W" : "R") + f[2] + (f[2] == 9 ? "." + i : ""), System.Diagnostics.Stopwatch.GetTimestamp()));
            if (f[1] == 1)
            {
                Writes++;
                if (Gone) throw new IOException("Disconnected");
                if (FailAt == Writes) throw new IOException("Injected interruption");
                if (IgnoreIf?.Invoke(f[2], i) == true) return ValueTask.CompletedTask;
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
                States.Add(Snapshot);
                if (FailAfter == Writes) throw new IOException("Injected late interruption");
                return ValueTask.CompletedTask;
            }
            if (f[1] != 128) throw new InvalidOperationException();
            if (LateReplyPossible) QueriesAfterFailure++;
            switch (f[2])
            {
                case 49: f[3] = 1; f[4] = (byte)(Linked ? 1 : 0); break;
                case 39: f[3] = 6; f[8] = 1; f[9] = Battery; break;
                case 12: f[3] = (byte)System.Text.Encoding.ASCII.GetBytes(Firmware, f.AsSpan(4)); break;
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
            if (Garbled.Contains(f[2]) || GarbleIf?.Invoke(f[2]) == true) { f[3] = 0; LateReplyPossible = true; }
            pending = f;
            return ValueTask.CompletedTask;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> output, CancellationToken token = default)
        {
            await Task.Yield(); // A real reply is not instant, so a second query could overtake it.
            pending!.CopyTo(output);
            pending = null;
            return 64;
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
