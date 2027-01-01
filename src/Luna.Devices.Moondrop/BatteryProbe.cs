using Luna.Core;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace Luna.Devices.Moondrop;

internal static class BatteryProbe
{
    private const string Reports = "64 [4B:8x63,54:8x63]";
    internal static readonly Layout Allowed = new(12, 1, 0x100, Reports, Reports, "0 []");
    private static readonly SemaphoreSlim Gate = new(1, 1);

    internal static int Select(IReadOnlyList<Layout> descriptors)
    {
        var matches = Enumerable.Range(0, descriptors.Count).Where(i => descriptors[i] == Allowed).ToArray();
        if (matches.Length > 1) throw new DeviceException(Fault.Multiple);
        if (matches.Length != 1 || descriptors.Count != 4) throw new DeviceException(Fault.Unsupported);
        return matches[0];
    }

    internal static byte[] Query()
    {
        var bytes = new byte[64];
        bytes[0] = 0x4B;
        bytes[1] = 0x80;
        bytes[2] = 0x27;
        return bytes;
    }

    internal static int Decode(ReadOnlySpan<byte> response)
    {
        if (response.Length != 64 || response[0] != 0x4B || response[1] != 0x80 ||
            response[2] != 0x27 || response[3] != 6 || response[8] != 1 || response[9] > 100)
            throw new DeviceException(Fault.Read);
        return response[9];
    }

    [DllImport("hid.dll")]
    private static extern bool HidD_FlushQueue(SafeFileHandle handle);

    internal static async Task<int> ExchangeAsync(Stream stream, CancellationToken ct)
    {
        var reply = new byte[64];
        ct.ThrowIfCancellationRequested();
        try { await stream.WriteAsync(Query(), ct).ConfigureAwait(false); }
        catch (IOException ex) when ((ex.HResult & 65535) != 1167) { throw new DeviceException(Fault.Write); }
        int length = await stream.ReadAsync(reply, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return Decode(reply.AsSpan(0, length));
    }

    // Explicit operator test only. A sample cannot establish an ongoing RF link.
    internal static async Task<int> OnceAsync(CancellationToken token)
    {
        if (!await Gate.WaitAsync(0, token).ConfigureAwait(false)) throw new DeviceException(Fault.Busy);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));

        try
        {
            var ct = deadline.Token;
            var all = await Task.Run(() => HidInventory.Inspect(ct), ct).ConfigureAwait(false);
            var selected = all[Select(all.Select(c => c.Descriptor).ToArray())];
            ct.ThrowIfCancellationRequested();
            using var handle = selected.OpenExclusive();
            if (Layout.Inspect(handle) != Allowed) throw new DeviceException(Fault.Invalid);
            await using var stream = new FileStream(handle, FileAccess.ReadWrite, 1, true);
            if (!HidD_FlushQueue(handle)) throw new DeviceException(Fault.Read);
            return await ExchangeAsync(stream, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new DeviceException(Fault.Timeout); }
        catch (UnauthorizedAccessException) { throw new DeviceException(Fault.Busy); }
        catch (IOException ex)
        {
            throw new DeviceException((ex.HResult & 65535) switch
            {
                5 or 32 => Fault.Busy,
                2 or 1167 => Fault.Removed,
                _ => Fault.Read
            });
        }
        finally { Gate.Release(); }
    }
}
