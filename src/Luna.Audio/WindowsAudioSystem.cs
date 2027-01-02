using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Luna.Audio;

/// <summary>MMDevice and EndpointVolume. Used from thread pool threads, which belong to the multithreaded apartment that
/// these objects expect. Callbacks only raise an event: Windows forbids waiting and unregistering inside them.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsAudioSystem : IAudioSystem, WindowsAudioSystem.IDeviceEvents
{
    private const uint Active = 1, AllContexts = 23, GuidType = 72;
    private readonly IEnumerator enumerator;
    public event Action? EndpointsChanged;

    public WindowsAudioSystem()
    {
        var type = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!;
        enumerator = (IEnumerator)Activator.CreateInstance(type)!;
        try { enumerator.RegisterEndpointNotificationCallback(this); }
        catch
        {
            Marshal.ReleaseComObject(enumerator);
            throw;
        }
    }

    public void Dispose()
    {
        EndpointsChanged = null;
        try { enumerator.UnregisterEndpointNotificationCallback(this); }
        catch (COMException) { } // The audio service is gone, and the registration with it.
        Marshal.ReleaseComObject(enumerator);
    }

    public IReadOnlyList<(string Id, Guid? Container)> List(AudioFlow flow)
    {
        var found = new List<(string, Guid?)>();
        enumerator.EnumAudioEndpoints((int)flow, Active, out var devices);
        try
        {
            devices.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                devices.Item(i, out var device);
                try
                {
                    device.GetId(out string id);
                    found.Add((id, Container(device)));
                }
                finally { Marshal.ReleaseComObject(device); }
            }
        }
        finally { Marshal.ReleaseComObject(devices); }
        return found;
    }

    private static Guid? Container(IDevice device)
    {
        var key = new Key(new("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2); // PKEY_Device_ContainerId
        device.OpenPropertyStore(0, out var properties);
        try
        {
            properties.GetValue(in key, out var value);
            try { return value.Type == GuidType && value.Data != 0 ? Marshal.PtrToStructure<Guid>(value.Data) : null; }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(properties); }
    }

    public IAudioEndpoint Open(string id)
    {
        enumerator.GetDevice(id, out var device);
        try
        {
            var iid = typeof(IVolume).GUID;
            device.Activate(in iid, AllContexts, 0, out var volume);
            return new Endpoint((IVolume)volume);
        }
        finally { Marshal.ReleaseComObject(device); }
    }

    void IDeviceEvents.OnDeviceStateChanged(string id, uint state) => EndpointsChanged?.Invoke();
    void IDeviceEvents.OnDeviceAdded(string id) => EndpointsChanged?.Invoke();
    void IDeviceEvents.OnDeviceRemoved(string id) => EndpointsChanged?.Invoke();
    // Luna follows a device and not the role that Windows gives it.
    void IDeviceEvents.OnDefaultDeviceChanged(int flow, int role, string? id) { }
    void IDeviceEvents.OnPropertyValueChanged(string id, Key key) { }

    private sealed class Endpoint : IAudioEndpoint, IVolumeEvents
    {
        private readonly IVolume volume;
        public event Action? Changed;

        public Endpoint(IVolume volume)
        {
            this.volume = volume;
            try { volume.RegisterControlChangeNotify(this); }
            catch
            {
                Marshal.ReleaseComObject(volume);
                throw;
            }
        }

        public (float, bool) Read()
        {
            volume.GetMasterVolumeLevelScalar(out float level);
            volume.GetMute(out bool muted);
            return (level, muted);
        }

        public void SetLevel(float level) => volume.SetMasterVolumeLevelScalar(level, 0);
        public void SetMuted(bool muted) => volume.SetMute(muted, 0);
        void IVolumeEvents.OnNotify(nint data) => Changed?.Invoke();

        public void Dispose()
        {
            Changed = null;
            try { volume.UnregisterControlChangeNotify(this); }
            catch (COMException) { } // Already unplugged.
            Marshal.ReleaseComObject(volume);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Key(Guid format, uint id) { public readonly Guid Format = format; public readonly uint Id = id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public nint Data; }
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant value);

    // Members are in the order of mmdeviceapi.h and endpointvolume.h, those after the last used one are left out.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumerator
    {
        void EnumAudioEndpoints(int flow, uint state, out ICollection devices);
        void SkipGetDefaultAudioEndpoint();
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
        void RegisterEndpointNotificationCallback(IDeviceEvents client);
        void UnregisterEndpointNotificationCallback(IDeviceEvents client);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICollection { void GetCount(out uint count); void Item(uint index, out IDevice device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void Activate(in Guid iid, uint context, nint args, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
        void OpenPropertyStore(uint access, out IProperties properties);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IProperties { void SkipCount(); void SkipAt(); void GetValue(in Key key, out Variant value); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVolume
    {
        void RegisterControlChangeNotify(IVolumeEvents client);
        void UnregisterControlChangeNotify(IVolumeEvents client);
        void SkipGetChannelCount();
        void SkipSetMasterVolumeLevel();
        void SetMasterVolumeLevelScalar(float level, nint context);
        void SkipGetMasterVolumeLevel();
        void GetMasterVolumeLevelScalar(out float level);
        void SkipSetChannelVolumeLevel(); void SkipSetChannelVolumeLevelScalar();
        void SkipGetChannelVolumeLevel(); void SkipGetChannelVolumeLevelScalar();
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, nint context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDeviceEvents
    {
        void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, uint state);
        void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
        void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, Key key);
    }
    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVolumeEvents { void OnNotify(nint data); }
}
