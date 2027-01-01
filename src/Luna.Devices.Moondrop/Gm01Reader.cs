using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Luna.Core;

namespace Luna.Devices.Moondrop;

public readonly record struct HardwareBand(int Index, int TypeCode, int Hertz, double Q, double GainDb);
public sealed record DspSnapshot(ImmutableArray<HardwareBand> Bands, double PreampDb);

// A read request uses the output pipe. No configuration opcode is exposed.
internal enum QueryKind : byte { Link = 0x31, Battery = 0x27, Band = 9, Preamp = 0x23, Firmware = 12, DualMicEnc = 0x34, Led = 0x28, Prompt = 0x2B, Gain = 0x26, Noise = 0x25 }

internal sealed class Gm01Reader(Stream stream, CancellationToken lifetime, Action<string>? trace)
{
    private const string Lock = @"Local\Luna.GM01.0133.Telemetry";
    private bool queried;
    /// <summary>For the readback after a failed write: replies to queries that timed out can still arrive first.</summary>
    internal bool SkipLate { get; init; }

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FlushQueue(SafeFileHandle handle);

    internal static byte[] Request(QueryKind kind, int index = 0)
    {
        if (!Enum.IsDefined(kind) || (kind == QueryKind.Band ? index is < 0 or > 9 : index != 0))
            throw new DeviceException(Fault.Invalid);
        var data = new byte[64];
        data[0] = 0x4B;
        data[1] = 0x80;
        data[2] = (byte)kind;
        if (kind == QueryKind.Band) { data[3] = 2; data[5] = (byte)index; }
        return data;
    }

    internal static void Check(byte[] data, QueryKind kind, int index = 0)
    {
        if (data.Length != 64 || data[0] != 0x4B || data[1] != 0x80 || data[2] != (byte)kind ||
            !(kind switch
            {
                QueryKind.Gain => data[3] == 1 && data[4] <= 2,
                QueryKind.Noise => data[3] == 1 && data[4] <= 5,
                QueryKind.Prompt => data[3] == 3 && data[4] <= 1 && data[5] <= 100,
                QueryKind.Link or QueryKind.Led or QueryKind.DualMicEnc => data[3] == 1 && data[4] <= 1,
                QueryKind.Battery => data[3] == 6 && data[8] == 1 && data[9] <= 100,
                QueryKind.Band => data[3] == 11 && data[4] == 0 && data[5] == index && index is >= 0 and <= 9,
                QueryKind.Preamp => data[3] == 2,
                QueryKind.Firmware => data[3] is > 0 and <= 60,
                _ => false
            })) throw new DeviceException(Fault.Read);
    }

    private async Task<byte[]> ReadAsync(QueryKind kind, int index = 0)
    {
        if (queried) await Task.Delay(15, lifetime).ConfigureAwait(false);
        queried = true;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        var token = limit.Token;
        trace?.Invoke($"Reading {kind} ({index})");
        var request = Request(kind, index);
        var data = new byte[64];
        token.ThrowIfCancellationRequested();
        await stream.WriteAsync(request, token).ConfigureAwait(false);
        for (int stale = 0; ; stale++)
        {
            int length = await stream.ReadAsync(data, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (length != 64) throw new DeviceException(Fault.Read);
            if (!SkipLate || stale == 2 || data[0] != 0x4B || data[1] != 0x80 ||
                (data[2] == (byte)kind && (kind != QueryKind.Band || data[5] == index))) break;
        }
        trace?.Invoke($"Reply matched command={data[2] == (byte)kind}, declared length={data[3]}");
        Check(data, kind, index);
        return data;
    }

    internal static HardwareBand DecodeBand(byte[] bytes, int index)
    {
        Check(bytes, QueryKind.Band, index);
        int type = bytes[14];
        int hz = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8));
        double q = Fixed(bytes, 10), gain = Fixed(bytes, 12);
        if (type > 5 || (type != 0 && (hz is < 10 or > 24000 || q <= 0)))
            throw new DeviceException(Fault.Read);
        return new(index, type, hz, q, gain);
    }

    private static double Fixed(byte[] bytes, int offset) =>
        BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(offset)) / 256d;

    internal async Task<bool> LinkedAsync() => (await ReadAsync(QueryKind.Link).ConfigureAwait(false))[4] == 1;

    internal async Task RequireLinkAsync()
    {
        if (!await LinkedAsync().ConfigureAwait(false)) throw new DeviceException(Fault.LinkLost);
    }

    internal async Task<Reading> StatusAsync()
    {
        if (!await LinkedAsync().ConfigureAwait(false)) return new Reading(false, new DeviceCapabilities());
        int level = (await ReadAsync(QueryKind.Battery).ConfigureAwait(false))[9];
        return new Reading(true, new DeviceCapabilities(Support.Supported), level);
    }

    internal Task<byte[]> ControlBatteryAsync() => ReadAsync(QueryKind.Battery);

    internal async Task<int> BatteryAsync() =>
        (await StatusAsync().ConfigureAwait(false)).BatteryPercent ?? throw new DeviceException(Fault.LinkLost);

    internal async Task<HardwareBand> SingleBandAsync(int index) =>
        DecodeBand(await ReadAsync(QueryKind.Band, index).ConfigureAwait(false), index);

    internal async Task<double> PreampAsync() => Fixed(await ReadAsync(QueryKind.Preamp).ConfigureAwait(false), 4);

    internal async Task<ImmutableArray<HardwareBand>> BandsAsync()
    {
        await RequireLinkAsync().ConfigureAwait(false);
        var bands = ImmutableArray.CreateBuilder<HardwareBand>(10);
        for (int i = 0; i < 10; i++)
            bands.Add(await SingleBandAsync(i).ConfigureAwait(false));
        return bands.MoveToImmutable();
    }

    internal async Task<DspSnapshot> DspAsync()
    {
        var bands = await BandsAsync().ConfigureAwait(false);
        double preamp = await PreampAsync().ConfigureAwait(false);
        await RequireLinkAsync().ConfigureAwait(false);
        return new(bands, preamp);
    }

    internal async Task<string> FirmwareAsync()
    {
        await RequireLinkAsync().ConfigureAwait(false);
        var data = await ReadAsync(QueryKind.Firmware).ConfigureAwait(false);
        var version = System.Text.Encoding.ASCII.GetString(data, 4, data[3]).Replace("\0", "");
        if (version.Split('.').Any(s => s.Length == 0 || !s.All(char.IsAsciiDigit)))
            throw new DeviceException(Fault.Read);
        return version;
    }

    internal async Task<byte[]> ControlAsync(QueryKind kind)
    {
        if (kind is not (QueryKind.DualMicEnc or QueryKind.Led or QueryKind.Noise or QueryKind.Prompt or QueryKind.Gain))
            throw new DeviceException(Fault.Invalid);
        await RequireLinkAsync().ConfigureAwait(false);
        return await ReadAsync(kind).ConfigureAwait(false);
    }

    internal async Task<bool> EncAsync()
    {
        await RequireLinkAsync().ConfigureAwait(false);
        return (await ReadAsync(QueryKind.DualMicEnc).ConfigureAwait(false))[4] == 1;
    }

    internal static Task<T> RunAsync<T>(Func<Gm01Reader, Task<T>> operation, CancellationToken token,
        Action<string>? trace = null) => WithTransportAsync((s, ct) => operation(new(s, ct, trace)), token, trace);

    internal static Task<T> WithTransportAsync<T>(Func<Stream, CancellationToken, Task<T>> operation, CancellationToken token,
        Action<string>? trace = null) => WithReceiverAsync((s, _, ct) => operation(s, ct), token, trace);

    internal static async Task<T> WithReceiverAsync<T>(Func<Stream, Guid, CancellationToken, Task<T>> operation, CancellationToken token,
        Action<string>? trace = null, uint? receiver = null)
    {
        if (!OperatingSystem.IsWindows()) throw new DeviceException(Fault.Unsupported);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        var ct = deadline.Token;
        try
        {
            var all = await Task.Run(() => HidInventory.Inspect(ct), ct).ConfigureAwait(false);
            var selected = all[BatteryProbe.Select(all.Select(c => c.Descriptor).ToArray(), all.Select(c => c.Parent).ToArray(), receiver)];
            // One query at a time per receiver, in every process. Also the only guard inside this one.
            using var held = Hold(LockNames(selected.Parent, all.CountBy(c => c.Parent)));
            ct.ThrowIfCancellationRequested();
            using var handle = selected.TryOpen(0xc0000000, 3, true, out int error);
            trace?.Invoke($"{selected.Number} shared duplex Win32={error}");
            if (handle.IsInvalid) throw new DeviceException(MapError(error));
            if (Layout.Inspect(handle) != BatteryProbe.Allowed) throw new DeviceException(Fault.Invalid);
            await using var io = new FileStream(handle, FileAccess.ReadWrite, 1, true);
            if (!HidD_FlushQueue(handle))
            {
                int code = Marshal.GetLastPInvokeError();
                trace?.Invoke($"Flush Win32={code}");
                throw new DeviceException(Fault.Read);
            }
            // The outcome of a write counts even if the deadline has just passed.
            return await operation(io, selected.Container, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new DeviceException(Fault.Timeout); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            trace?.Invoke($"I/O HRESULT=0x{ex.HResult:X8}");
            throw new DeviceException(MapError(ex.HResult & 65535));
        }
    }

    /// <summary>The name of the receiver stays the same when others come and go. A lone receiver also takes the name that
    /// Luna 0.3.0 uses, so the two never query it at once. 0.3.0 refuses to work with several receivers.</summary>
    internal static string[] LockNames(uint receiver, IEnumerable<KeyValuePair<uint, int>> found)
    {
        string own = $"{Lock}.{receiver:X}";
        return MoondropBackend.Receivers(found).Count() > 1 ? [own] : [own, Lock];
    }

    /// <summary>Takes all names or none. Never waits.</summary>
    internal static IDisposable Hold(string[] names)
    {
        var taken = new Held();
        try
        {
            foreach (string name in names) taken.Take(name);
            return taken;
        }
        catch
        {
            taken.Dispose();
            throw;
        }
    }

    private sealed class Held : IDisposable
    {
        private readonly Stack<Semaphore> all = [];

        internal void Take(string name)
        {
            var next = new Semaphore(1, 1, name);
            if (!next.WaitOne(0))
            {
                next.Dispose();
                throw new DeviceException(Fault.Busy);
            }
            all.Push(next);
        }

        public void Dispose()
        {
            while (all.TryPop(out var last))
            {
                last.Release();
                last.Dispose();
            }
        }
    }

    internal static Fault MapError(int code) => code switch
    {
        5 => Fault.Denied,
        32 or 33 => Fault.Busy,
        2 or 1167 => Fault.Removed,
        _ => Fault.Read
    };
}
