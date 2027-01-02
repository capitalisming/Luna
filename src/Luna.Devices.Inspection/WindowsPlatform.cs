using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Luna.InspectionTests")]

namespace Luna.Devices.Inspection;

/// <summary>Plug and Play properties, parsed HID capabilities and audio endpoint properties. The tests pin the list of
/// native functions below: none of them sends a report, changes a setting or contacts a Bluetooth device.</summary>
internal sealed class WindowsPlatform : IReadOnlyPlatform
{
    private const int MaxNodes = 8192, MaxCollections = 32, MaxItems = 256;
    private static readonly Guid ThisComputer = new("00000000-0000-0000-ffff-ffffffffffff");
    private static readonly Guid DeviceProperties = new("a45c254e-df1c-4efd-8020-67d146a850e0");
    private static readonly PropertyKey HardwareIdList = new(DeviceProperties, 3), CompatibleIdList = new(DeviceProperties, 4),
        FriendlyName = new(DeviceProperties, 14), ContainerId = new(new("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2),
        BusDescription = new(new("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), 4), FormFactor = new(new("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0);

    private sealed record Node(uint Id, string[] Hardware, Guid Container);

    public ImmutableArray<RawDevice> Scan(CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) throw new SectionException(Limitation.WindowsError);
        var usb = Nodes("USB", token);
        var hid = Nodes("HID", token);
        var classic = Nodes("BTHENUM", token);
        var low = Nodes("BTHLE", token).Concat(Nodes("BTHLEDEVICE", token)).ToList();
        var result = ImmutableArray.CreateBuilder<RawDevice>();

        var functions = usb.Select(n => (Node: n, Ids: HardwareIds.Usb(n.Hardware))).Where(n => n.Ids is not null).ToArray();
        var roots = functions.Where(n => n.Ids!.Interface is null).ToArray();
        foreach (var (node, ids) in roots)
        {
            token.ThrowIfCancellationRequested();
            var interfaces = functions.Where(f => f.Ids!.Interface is not null && Parent(f.Node.Id) == node.Id)
                .Select(f => new RawInterface(f.Node.Id, f.Ids!.Interface, HardwareIds.Class(Strings(f.Node.Id, CompatibleIdList)))).ToImmutableArray();
            var collections = ImmutableDictionary.CreateBuilder<uint, byte?>();
            foreach (var child in hid)
            {
                uint? parent = Parent(child.Id);
                if (parent == node.Id) collections[child.Id] = null;
                else if (interfaces.FirstOrDefault(i => i.Node == parent) is { } owner) collections[child.Id] = owner.Number;
            }
            result.Add(new(LinkType.Usb, node.Id, node.Container, Text(node.Id, BusDescription) ?? Text(node.Id, FriendlyName) ?? "USB",
                ids, HardwareIds.Class(Strings(node.Id, CompatibleIdList)), interfaces, collections.ToImmutable(), false, false, [],
                Unusable(node.Container) || roots.Count(r => r.Node.Container == node.Container) > 1));
        }

        foreach (var group in classic.Concat(low).Where(n => !Unusable(n.Container)).GroupBy(n => n.Container))
        {
            token.ThrowIfCancellationRequested();
            var services = group.Select(n => HardwareIds.Service(n.Hardware)).OfType<Guid>().Distinct().ToImmutableArray();
            var device = group.Where(n => HardwareIds.Service(n.Hardware) is null).OrderBy(n => n.Id).FirstOrDefault() ?? group.MinBy(n => n.Id)!;
            result.Add(new(LinkType.Bluetooth, device.Id, group.Key, Text(device.Id, FriendlyName) ?? "Bluetooth", null, null, [],
                ImmutableDictionary<uint, byte?>.Empty, classic.Any(n => n.Container == group.Key), low.Any(n => n.Container == group.Key), services,
                roots.Any(r => r.Node.Container == group.Key)));
        }
        return result.ToImmutable();
    }

    private static bool Unusable(Guid container) => container == Guid.Empty || container == ThisComputer;

    private static List<Node> Nodes(string enumerator, CancellationToken token)
    {
        using var set = SetupDiGetClassDevsW(0, enumerator, 0, 0x02 | 0x04); // DIGCF_PRESENT | DIGCF_ALLCLASSES
        if (set.IsInvalid) throw Error(Marshal.GetLastPInvokeError());
        var nodes = new List<Node>();
        for (uint i = 0; ; i++)
        {
            token.ThrowIfCancellationRequested();
            if (i == MaxNodes) throw new SectionException(Limitation.TooMuchData);
            var info = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() };
            if (!SetupDiEnumDeviceInfo(set, i, ref info))
            {
                int error = Marshal.GetLastPInvokeError();
                return error == 259 ? nodes : throw Error(error); // ERROR_NO_MORE_ITEMS
            }
            nodes.Add(new(info.Instance, Strings(info.Instance, HardwareIdList),
                Property(info.Instance, ContainerId, 0x0D) is { Length: 16 } id ? new Guid(id) : Guid.Empty));
        }
    }

    private static uint? Parent(uint node) => CM_Get_Parent(out uint parent, node, 0) == 0 ? parent : null;

    private static string[] Strings(uint node, PropertyKey key) =>
        Property(node, key, 0x2012) is { } data ? Encoding.Unicode.GetString(data).Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];

    private static string? Text(uint node, PropertyKey key) =>
        Property(node, key, 0x12) is { } data && Encoding.Unicode.GetString(data).TrimEnd('\0') is { Length: > 0 } text ? text : null;

    // A missing property and a node that has just gone both mean "not known". A new scan shows a removal.
    private static byte[]? Property(uint node, PropertyKey key, uint expected)
    {
        uint size = 1024;
        var data = new byte[size];
        uint result = CM_Get_DevNode_PropertyW(node, in key, out uint type, data, ref size, 0);
        if (result == 0x1A && size <= 65536) // CR_BUFFER_SMALL
        {
            data = new byte[size];
            result = CM_Get_DevNode_PropertyW(node, in key, out type, data, ref size, 0);
        }
        return result == 0 && type == expected && size <= data.Length ? data[..(int)size] : null;
    }

    public Partial<RawCollection> ReadHid(RawDevice device, CancellationToken token)
    {
        HidD_GetHidGuid(out var hid);
        using var set = SetupDiGetClassDevsW(in hid, 0, 0, 0x02 | 0x10); // DIGCF_PRESENT | DIGCF_DEVICEINTERFACE
        if (set.IsInvalid) throw Error(Marshal.GetLastPInvokeError());
        var collections = ImmutableArray.CreateBuilder<RawCollection>();
        var problems = ImmutableArray.CreateBuilder<Limitation>();
        int seen = 0;
        for (uint i = 0; i < MaxNodes; i++)
        {
            token.ThrowIfCancellationRequested();
            var info = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() };
            if (!SetupDiEnumDeviceInfo(set, i, ref info))
            {
                int error = Marshal.GetLastPInvokeError();
                if (error != 259) problems.Add(Error(error).Reason);
                break;
            }
            if (!device.HidNodes.TryGetValue(info.Instance, out byte? number)) continue;
            if (++seen > MaxCollections) { problems.Add(Limitation.TooMuchData); break; }
            try
            {
                using var handle = OpenForMetadata(set, ref info, in hid);
                if (!HidD_GetPreparsedData(handle, out nint data)) throw Error(Marshal.GetLastPInvokeError());
                try { collections.Add(Parse(data, number)); }
                finally { HidD_FreePreparsedData(data); }
            }
            catch (SectionException e) { problems.Add(e.Reason); }
        }
        if (seen < device.HidNodes.Count) problems.Add(Limitation.InterfaceUnavailable);
        return new(collections.ToImmutable(), [.. problems.Distinct()]);
    }

    /// <summary>Opens with no access rights, so Windows itself refuses any report through this handle.</summary>
    private static SafeFileHandle OpenForMetadata(InfoSet set, ref DeviceInfo info, in Guid hid)
    {
        var link = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() };
        if (!SetupDiEnumDeviceInterfaces(set, ref info, in hid, 0, ref link)) throw Error(Marshal.GetLastPInvokeError());
        var detail = new byte[8192];
        detail[0] = (byte)(IntPtr.Size == 8 ? 8 : 6);
        if (!SetupDiGetDeviceInterfaceDetailW(set, ref link, detail, (uint)detail.Length, out uint length, 0)) throw Error(Marshal.GetLastPInvokeError());
        if (length < 8 || length > detail.Length) throw new SectionException(Limitation.InvalidData);
        var handle = CreateFileW(Encoding.Unicode.GetString(detail, 4, (int)length - 4).TrimEnd('\0'), 0, 3, 0, 3, 0, 0);
        if (!handle.IsInvalid) return handle;
        int error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw Error(error);
    }

    private static RawCollection Parse(nint data, byte? number)
    {
        var caps = new ushort[32]; // HIDP_CAPS
        if (HidP_GetCaps(data, caps) != 0x110000) throw new SectionException(Limitation.InvalidData);
        var items = ImmutableArray.CreateBuilder<RawItem>();
        for (int direction = 0; direction < 3; direction++)
            for (int kind = 0; kind < 2; kind++)
            {
                ushort count = caps[23 + direction * 3 + kind];
                if (count == 0) continue;
                if (items.Count + count > MaxItems) throw new SectionException(Limitation.TooMuchData);
                var bytes = new byte[72 * count]; // HIDP_BUTTON_CAPS and HIDP_VALUE_CAPS have the same size
                int status = kind == 0 ? HidP_GetButtonCaps(direction, bytes, ref count, data) : HidP_GetValueCaps(direction, bytes, ref count, data);
                if (status != 0x110000 || count * 72 > bytes.Length) throw new SectionException(Limitation.InvalidData);
                for (int i = 0; i < count; i++)
                    items.Add(Item((ReportDirection)direction, (ReportItemKind)kind, bytes.AsSpan(i * 72, 72)));
            }
        return new(number, caps[1], caps[0], caps[2], caps[3], caps[4], items.ToImmutable());
    }

    internal static RawItem Item(ReportDirection direction, ReportItemKind kind, ReadOnlySpan<byte> caps)
    {
        ushort page = MemoryMarshal.Read<ushort>(caps), first = MemoryMarshal.Read<ushort>(caps[56..]);
        ushort last = caps[12] != 0 ? MemoryMarshal.Read<ushort>(caps[58..]) : first; // IsRange
        return kind == ReportItemKind.Buttons ? new(direction, kind, caps[2], page, first, last) :
            new(direction, kind, caps[2], page, first, last, MemoryMarshal.Read<ushort>(caps[18..]), MemoryMarshal.Read<ushort>(caps[20..]),
                MemoryMarshal.Read<int>(caps[40..]), MemoryMarshal.Read<int>(caps[44..]), MemoryMarshal.Read<int>(caps[48..]),
                MemoryMarshal.Read<int>(caps[52..]), MemoryMarshal.Read<uint>(caps[36..]), MemoryMarshal.Read<uint>(caps[32..]));
    }

    public Partial<RawEndpoint> ReadAudio(RawDevice device, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) throw new SectionException(Limitation.WindowsError);
        var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!)!;
        var result = ImmutableArray.CreateBuilder<RawEndpoint>();
        try
        {
            for (int flow = 0; flow < 2; flow++)
            {
                enumerator.EnumAudioEndpoints(flow, 0xF, out var endpoints); // every state
                try
                {
                    endpoints.GetCount(out uint count);
                    for (uint i = 0; i < count; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        endpoints.Item(i, out var endpoint);
                        try
                        {
                            endpoint.OpenPropertyStore(0, out var store); // STGM_READ
                            try
                            {
                                if (Read(store, ContainerId, v => v.Type == 72 && v.Data != 0 ? Marshal.PtrToStructure<Guid>(v.Data) : Guid.Empty) != device.Container) continue;
                                endpoint.GetState(out uint state);
                                result.Add(new((EndpointDirection)flow, state switch
                                {
                                    1 => EndpointState.Active,
                                    2 => EndpointState.Disabled,
                                    4 => EndpointState.NotPresent,
                                    _ => EndpointState.Unplugged
                                },
                                    Read(store, FormFactor, v => v.Type == 19 ? (uint)v.Data : uint.MaxValue)));
                            }
                            finally { Marshal.ReleaseComObject(store); }
                        }
                        finally { Marshal.ReleaseComObject(endpoint); }
                    }
                }
                finally { Marshal.ReleaseComObject(endpoints); }
            }
        }
        finally { Marshal.ReleaseComObject(enumerator); }
        return new(result.ToImmutable(), []);
    }

    private static T Read<T>(IPropertyStore store, PropertyKey key, Func<Variant, T> convert)
    {
        store.GetValue(in key, out var value);
        try { return convert(value); }
        finally { PropVariantClear(ref value); }
    }

    private static SectionException Error(int code) => new(code switch
    {
        5 => Limitation.AccessDenied,
        32 or 33 => Limitation.InUse,
        2 or 3 or 259 => Limitation.InterfaceUnavailable,
        1167 => Limitation.DeviceDisconnected,
        _ => Limitation.WindowsError
    });

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo { public uint Size; public Guid ClassGuid; public uint Instance; public nuint Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid format, uint id) { public readonly Guid Format = format; public readonly uint Id = id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public nint Data; }

    private sealed class InfoSet() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => SetupDiDestroyDeviceInfoList(handle);
    }

    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern InfoSet SetupDiGetClassDevsW(nint none, string enumerator, nint owner, uint flags);
    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    private static extern InfoSet SetupDiGetClassDevsW(in Guid guid, nint enumerator, nint owner, uint flags);
    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(InfoSet set, uint index, ref DeviceInfo info);
    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(InfoSet set, ref DeviceInfo info, in Guid hid, uint index, ref DeviceInfo link);
    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(InfoSet set, ref DeviceInfo link, [In, Out] byte[] data, uint length, out uint needed, nint info);
    [DllImport("setupapi.dll", ExactSpelling = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(nint handle);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_Parent(out uint parent, uint child, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node, in PropertyKey key, out uint type, [Out] byte[] data, ref uint bytes, uint flags);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint mode, uint flags, nint template);
    [DllImport("hid.dll", ExactSpelling = true)] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle file, out nint data);
    [DllImport("hid.dll", ExactSpelling = true)][return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_FreePreparsedData(nint data);
    [DllImport("hid.dll", ExactSpelling = true)] private static extern int HidP_GetCaps(nint data, [Out] ushort[] caps);
    [DllImport("hid.dll", ExactSpelling = true)] private static extern int HidP_GetValueCaps(int type, [Out] byte[] caps, ref ushort count, nint data);
    [DllImport("hid.dll", ExactSpelling = true)] private static extern int HidP_GetButtonCaps(int type, [Out] byte[] caps, ref ushort count, nint data);
    [DllImport("ole32.dll", ExactSpelling = true)] private static extern int PropVariantClear(ref Variant value);

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator { void EnumAudioEndpoints(int flow, uint states, out IMMDeviceCollection endpoints); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection { void GetCount(out uint count); void Item(uint index, out IMMDevice endpoint); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void SkipActivate();
        void OpenPropertyStore(uint access, out IPropertyStore store);
        void SkipGetId();
        void GetState(out uint state);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore { void SkipGetCount(); void SkipGetAt(); void GetValue(in PropertyKey key, out Variant value); }
}
