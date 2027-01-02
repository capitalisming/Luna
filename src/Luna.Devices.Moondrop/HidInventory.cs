using System.Runtime.InteropServices;
using System.Text;
using Luna.Core;
using Microsoft.Win32.SafeHandles;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Luna.Devices.Moondrop;

internal static partial class HidInventory
{
    // Only the observed USB interface is recognized. Never infer capabilities from a usage page.
    private const string HidId = @"HID\VID_35D8&PID_0133&MI_03";
    private const string ParentId = @"USB\VID_35D8&PID_0133&MI_03";
    private const uint PresentInterfaces = 0x02 | 0x10; // DIGCF_PRESENT | DIGCF_DEVICEINTERFACE
    private const int NoMoreItems = 259;
    private const uint StringList = 0x2012;
    private const uint BufferSmall = 0x1A;
    private const uint NoSuchValue = 0x25;
    private static readonly PropertyKey ContainerId = new(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);
    private static readonly PropertyKey HardwareIds = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 3);

    // Every top-level HID collection has its own devnode. Group by their common USB
    // interface parent. A DEVINST is ephemeral, never a serial or a persisted profile key.
    internal static Dictionary<uint, int> Scan(CancellationToken token, List<CollectionInfo>? details = null)
    {
        token.ThrowIfCancellationRequested();
        HidD_GetHidGuid(out Guid hid);
        using var set = SetupDiGetClassDevsW(in hid, 0, 0, PresentInterfaces);
        if (set.IsInvalid) throw LastError(Marshal.GetLastPInvokeError());
        var counts = new Dictionary<uint, int>();
        var buffer = new byte[1024];
        for (uint i = 0; ; i++)
        {
            token.ThrowIfCancellationRequested();
            var info = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() };
            if (!SetupDiEnumDeviceInfo(set, i, ref info))
            {
                int error = Marshal.GetLastPInvokeError();
                if (error == NoMoreItems) return counts;
                throw LastError(error);
            }

            if (!ReadIds(info.Instance, ref buffer).Any(IsTarget)) continue;
            var result = CM_Get_Parent(out uint parent, info.Instance, 0);
            if (Removed(result)) continue;
            CheckResult(result);
            if (ReadIds(parent, ref buffer).Contains(ParentId, StringComparer.OrdinalIgnoreCase))
            {
                counts[parent] = counts.GetValueOrDefault(parent) + 1;
                details?.Add(Describe(set, ref info, in hid, parent));
            }
        }
    }

    /// <summary>The physical device that a node belongs to, as Windows groups it.</summary>
    internal static Guid ContainerOf(uint node) => FindContainer(node) ?? throw new DeviceException(Fault.Read);

    /// <summary>Null if the node no longer exists.</summary>
    internal static Guid? FindContainer(uint node)
    {
        var guid = new byte[16];
        uint size = 16;
        var result = CM_Get_DevNode_PropertyW(node, in ContainerId, out var type, guid, ref size, 0);
        if (Removed(result)) return null;
        CheckResult(result);
        return size == 16 && type == 13 && new Guid(guid) is var id && id != Guid.Empty ? id : throw new DeviceException(Fault.Invalid);
    }

    private static bool IsTarget(string id)
    {
        if (!id.StartsWith(HidId, StringComparison.OrdinalIgnoreCase)) return false;
        var suffix = id.AsSpan(HidId.Length);
        return suffix.IsEmpty || (suffix.Length == 6 && suffix.StartsWith("&Col", StringComparison.OrdinalIgnoreCase)
            && char.IsAsciiHexDigit(suffix[4]) && char.IsAsciiHexDigit(suffix[5]));
    }

    private static string[] ReadIds(uint node, ref byte[] buffer)
    {
        uint bytes = (uint)buffer.Length;
        var result = CM_Get_DevNode_PropertyW(node, in HardwareIds, out uint type, buffer, ref bytes, 0);
        if (result == BufferSmall && bytes <= 65536)
        {
            buffer = new byte[bytes];
            result = CM_Get_DevNode_PropertyW(node, in HardwareIds, out type, buffer, ref bytes, 0);
        }
        if (Removed(result) || result == NoSuchValue) return [];
        CheckResult(result);
        if (type != StringList || bytes < 4 || bytes > buffer.Length || bytes % 2 != 0)
            throw new DeviceException(Fault.Read);
        return Encoding.Unicode.GetString(buffer, 0, (int)bytes).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool Removed(uint result) => result is 0x05 or 0x0D; // invalid / no such devnode

    private static void CheckResult(uint result)
    {
        if (result != 0) throw new DeviceException(Fault.Read);
    }

    private static DeviceException LastError(int error) => new(Gm01Reader.MapError(error));

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo
    {
        public uint Size;
        public Guid ClassGuid;
        public uint Instance;
        public nuint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid format, uint id)
    {
        public readonly Guid Format = format;
        public readonly uint Id = id;
    }

    private sealed class InfoSet() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => SetupDiDestroyDeviceInfoList(handle);
    }

    [DllImport("hid.dll", ExactSpelling = true)]
    private static extern void HidD_GetHidGuid(out Guid guid);

    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    private static extern InfoSet SetupDiGetClassDevsW(in Guid guid, nint enumerator, nint owner, uint flags);

    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(InfoSet set, uint index, ref DeviceInfo info);

    [DllImport("setupapi.dll", ExactSpelling = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(nint handle);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_Parent(out uint parent, uint child, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node, in PropertyKey key, out uint type,
        [Out] byte[] data, ref uint bytes, uint flags);
}
