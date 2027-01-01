using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Luna.Core;

namespace Luna.Devices.Moondrop;

public sealed record EndpointLevel(float Scalar, bool Muted, uint Channels);
public sealed record WindowsLevels(EndpointLevel? Playback, EndpointLevel? Microphone);

[SupportedOSPlatform("windows")]
public static class WindowsAudio
{
    public static Task<WindowsLevels> ReadAsync(CancellationToken token, uint? receiver = null) => Task.Run(() =>
    {
        try
        {
            var target = HidInventory.Container(token, receiver);
            var type = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!;
            var enumerator = (Enumerator)Activator.CreateInstance(type)!;
            try
            {
                var levels = new WindowsLevels(Find(enumerator, 0, target, token), Find(enumerator, 1, target, token));
                if (HidInventory.Container(token, receiver) != target) throw new DeviceException(Fault.Removed);
                token.ThrowIfCancellationRequested();
                return levels;
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }
        catch (COMException) { throw new DeviceException(Fault.Read); }
        catch (UnauthorizedAccessException) { throw new DeviceException(Fault.Busy); }
    }, token);

    private static EndpointLevel? Find(Enumerator enumerator, int flow, Guid target, CancellationToken token)
    {
        enumerator.EnumAudioEndpoints(flow, 1, out var endpoints);
        try
        {
            endpoints.Count(out uint count);
            EndpointLevel? result = null;
            for (uint i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                endpoints.Item(i, out var device);
                try
                {
                    if (Container(device) != target) continue;
                    if (result != null) throw new DeviceException(Fault.Multiple);
                    var iid = typeof(Volume).GUID;
                    device.Activate(in iid, 23, 0, out var obj);
                    try
                    {
                        var volume = (Volume)obj;
                        volume.GetMasterVolumeLevelScalar(out float level);
                        volume.GetMute(out bool mute);
                        volume.GetChannelCount(out uint channels);
                        if (!float.IsFinite(level) || level is < 0 or > 1 || channels == 0)
                            throw new DeviceException(Fault.Invalid);
                        result = new(level, mute, channels);
                    }
                    finally { Marshal.ReleaseComObject(obj); }
                }
                finally { Marshal.ReleaseComObject(device); }
            }
            return result;
        }
        finally { Marshal.ReleaseComObject(endpoints); }
    }

    private static Guid? Container(Device device)
    {
        var key = new Key(new("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);
        device.OpenPropertyStore(0, out var properties);
        try
        {
            properties.GetValue(in key, out var value);
            try { return value.Type == 72 && value.Data != 0 ? Marshal.PtrToStructure<Guid>(value.Data) : null; }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(properties); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Key(Guid format, uint id) { public readonly Guid Format = format; public readonly uint Id = id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public nint Data; }
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant value);

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Enumerator { void EnumAudioEndpoints(int flow, uint state, out Collection devices); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Collection { void Count(out uint count); void Item(uint index, out Device device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Device
    {
        void Activate(in Guid iid, uint context, nint args, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
        void OpenPropertyStore(uint access, out Properties properties);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Properties { void SkipCount(); void SkipAt(); void GetValue(in Key key, out Variant value); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Volume
    {
        void SkipRegister(); void SkipUnregister();
        void GetChannelCount(out uint channels);
        void SkipSetDb(); void SkipSetScalar(); void SkipGetDb();
        void GetMasterVolumeLevelScalar(out float level);
        void SkipSetChannelDb(); void SkipSetChannelScalar(); void SkipGetChannelDb(); void SkipGetChannelScalar();
        void SkipSetMute();
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
