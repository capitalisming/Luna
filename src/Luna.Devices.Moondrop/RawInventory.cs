using System.Runtime.InteropServices;
using Luna.Core;

namespace Luna.Devices.Moondrop;

// Read only OS-cached capabilities. No registration or input capture.
internal static class RawInventory
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Entry { public nint Handle; public uint Type; }

    [DllImport("user32.dll")]
    private static extern uint GetRawInputDeviceList([Out] Entry[]? items, ref uint count, uint stride);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetRawInputDeviceInfoW(nint handle, uint command, nint data, ref uint length);

    internal static Layout Lookup(string path)
    {
        uint count = 0, stride = (uint)Marshal.SizeOf<Entry>();
        if (GetRawInputDeviceList(null, ref count, stride) != 0 || count > 4096)
            throw new DeviceException(Fault.Read);
        var entries = new Entry[count];
        var n = GetRawInputDeviceList(entries, ref count, stride);
        if (n > entries.Length) throw new DeviceException(Fault.Read);
        var buffer = Marshal.AllocHGlobal(65536);
        try
        {
            foreach (var entry in entries.Take((int)n))
            {
                if (entry.Type != 2) continue;
                uint len = 32768;
                var chars = GetRawInputDeviceInfoW(entry.Handle, 0x20000007, buffer, ref len);
                if (chars is 0 or > 32768 ||
                    !path.Equals(Marshal.PtrToStringUni(buffer, (int)chars)?.TrimEnd('\0'), StringComparison.OrdinalIgnoreCase)) continue;
                len = 32;
                Marshal.WriteInt32(buffer, 32);
                if (GetRawInputDeviceInfoW(entry.Handle, 0x2000000b, buffer, ref len) != 32 ||
                    Marshal.ReadInt32(buffer, 8) != 0x35d8 || Marshal.ReadInt32(buffer, 12) != 0x0133)
                    throw new DeviceException(Fault.Invalid);
                var revision = (ushort)Marshal.ReadInt32(buffer, 16);
                len = 65536;
                if (GetRawInputDeviceInfoW(entry.Handle, 0x20000005, buffer, ref len) is 0 or > 65536)
                    throw new DeviceException(Fault.Read);
                return Layout.Parse(buffer, revision);
            }
            throw new DeviceException(Fault.Busy);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}
