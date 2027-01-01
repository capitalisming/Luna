using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Luna.Core;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Luna.HardwareTests")]
namespace Luna.Devices.Moondrop;

internal sealed record Layout(ushort Page, ushort Usage, ushort Revision, string Input, string Output, string Feature)
{
    internal static Layout Inspect(SafeFileHandle handle)
    {
        var attr = new int[3] { 12, 0, 0 };
        if (!HidD_GetAttributes(handle, attr) || attr[1] != 0x013335D8)
            throw new DeviceException(Fault.Invalid);
        if (!HidD_GetPreparsedData(handle, out var data)) throw new DeviceException(Fault.Read);
        try { return Parse(data, (ushort)attr[2]); }
        finally { HidD_FreePreparsedData(data); }
    }

    internal static Layout Parse(nint data, ushort revision)
    {
        var caps = new ushort[32];
        if (HidP_GetCaps(data, caps) != 0x110000) throw new DeviceException(Fault.Read);
        string Reports(int direction)
        {
            var items = new List<string>();
            for (int kind = 0; kind < 2; ++kind)
            {
                ushort count = caps[23 + direction * 3 + kind];
                if (count == 0) continue;
                if (count > 512) throw new DeviceException(Fault.Invalid);
                // HIDP_BUTTON_CAPS and HIDP_VALUE_CAPS both occupy 72 bytes on Windows.
                var bytes = new byte[72 * count];
                var status = kind == 0 ? HidP_GetButtonCaps(direction, bytes, ref count, data)
                                       : HidP_GetValueCaps(direction, bytes, ref count, data);
                if (status != 0x110000 || count * 72 != bytes.Length) throw new DeviceException(Fault.Read);
                for (int i = 0; i < bytes.Length; i += 72)
                {
                    var id = bytes[i + 2].ToString("X2");
                    items.Add(kind == 0 ? id + ":buttons" :
                        $"{id}:{BitConverter.ToUInt16(bytes, i + 18)}x{BitConverter.ToUInt16(bytes, i + 20)}");
                }
            }
            items.Sort(StringComparer.Ordinal);
            return $"{caps[direction + 2]} [{string.Join(",", items)}]";
        }
        return new(caps[1], caps[0], revision, Reports(0), Reports(1), Reports(2));
    }

    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetAttributes(SafeFileHandle file, [In, Out] int[] attributes);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetPreparsedData(SafeFileHandle file, out nint data);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_FreePreparsedData(nint data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(nint data, [Out] ushort[] caps);
    [DllImport("hid.dll")] private static extern int HidP_GetValueCaps(int type, [Out] byte[] caps, ref ushort count, nint data);
    [DllImport("hid.dll")] private static extern int HidP_GetButtonCaps(int type, [Out] byte[] caps, ref ushort count, nint data);
}

internal sealed class CollectionInfo(string path, Guid container, Layout layout, uint parent)
{
    internal string Number
    {
        get
        {
            int i = path.IndexOf("&col", StringComparison.OrdinalIgnoreCase);
            return i >= 0 && path.Length >= i + 6 && char.IsAsciiHexDigit(path[i + 4]) && char.IsAsciiHexDigit(path[i + 5])
                ? "Col" + path.Substring(i + 4, 2) : "unknown";
        }
    }

    internal SafeFileHandle TryOpen(uint access, uint share, bool asyncIo, out int error)
    {
        var handle = HidInventory.CreateFileW(path, access, share, 0, 3, asyncIo ? 0x40000000u : 0u, 0);
        error = handle.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
        return handle;
    }

    internal Guid Container => container;
    internal uint Parent => parent;
    internal Layout Descriptor => layout;
    internal SafeFileHandle OpenExclusive() => File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite,
        FileShare.None, FileOptions.Asynchronous);
}

internal static partial class HidInventory
{
    internal static List<CollectionInfo> Inspect(CancellationToken token)
    {
        var result = new List<CollectionInfo>();
        var scan = Scan(token, result);
        if (scan.Count == 0) throw new DeviceException(Fault.Removed);
        if (result.GroupBy(c => c.Parent).Any(g => g.Select(c => c.Container).Distinct().Count() != 1))
            throw new DeviceException(Fault.Multiple);
        return result;
    }

    /// <summary>The Windows device that owns the audio endpoints: the receiver, or the headset on a cable.</summary>
    internal static Guid Container(CancellationToken token)
    {
        var all = Inspect(token);
        var kept = MoondropBackend.Receivers(all.CountBy(c => c.Parent)).ToArray();
        return kept.Length == 1 ? all.First(c => c.Parent == kept[0].Key).Container : throw new DeviceException(Fault.Multiple);
    }

    private static CollectionInfo Describe(InfoSet set, ref DeviceInfo info, in Guid hid, uint parent)
    {
        var key = new PropertyKey(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);
        var guid = new byte[16];
        uint size = 16;
        CheckResult(CM_Get_DevNode_PropertyW(info.Instance, in key, out var type, guid, ref size, 0));
        if (size != 16 || type != 13 || new Guid(guid) == Guid.Empty) throw new DeviceException(Fault.Invalid);
        var iface = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() };
        if (!SetupDiEnumDeviceInterfaces(set, ref info, in hid, 0, ref iface)) throw LastError(Marshal.GetLastPInvokeError());
        var detail = new byte[8192];
        detail[0] = (byte)(IntPtr.Size == 8 ? 8 : 6);
        if (!SetupDiGetDeviceInterfaceDetailW(set, ref iface, detail, (uint)detail.Length, out uint len, 0))
            throw LastError(Marshal.GetLastPInvokeError());
        if (len < 8 || len > detail.Length) throw new DeviceException(Fault.Invalid);
        string path = System.Text.Encoding.Unicode.GetString(detail, 4, (int)len - 4).TrimEnd('\0');
        using var handle = CreateFileW(path, 0, 3, 0, 3, 0, 0);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            if (error == 5) return new(path, new Guid(guid), RawInventory.Lookup(path), parent);
            throw LastError(error);
        }
        return new(path, new Guid(guid), Layout.Inspect(handle), parent);
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(InfoSet set, ref DeviceInfo info, in Guid hid, uint index, ref DeviceInfo iface);
    [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(InfoSet set, ref DeviceInfo iface, [In, Out] byte[] data, uint length, out uint needed, nint info);
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true, CharSet = CharSet.Unicode)]
    internal static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint mode, uint flags, nint template);
}
