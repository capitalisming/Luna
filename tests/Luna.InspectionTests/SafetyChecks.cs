using System.Reflection;
using System.Runtime.InteropServices;
using Luna.Devices.Inspection;

// P0. The Inspector must be unable to change or contact a device.
internal static class SafetyChecks
{
    private const string Native = "CM_Get_DevNode_PropertyW CM_Get_Parent CreateFileW HidD_FreePreparsedData HidD_GetHidGuid HidD_GetPreparsedData " +
        "HidP_GetButtonCaps HidP_GetCaps HidP_GetValueCaps PropVariantClear SetupDiDestroyDeviceInfoList SetupDiEnumDeviceInfo " +
        "SetupDiEnumDeviceInterfaces SetupDiGetClassDevsW SetupDiGetDeviceInterfaceDetailW";
    private const string Com = "IMMDevice.GetState IMMDevice.OpenPropertyStore IMMDevice.SkipActivate IMMDevice.SkipGetId IMMDeviceCollection.GetCount " +
        "IMMDeviceCollection.Item IMMDeviceEnumerator.EnumAudioEndpoints IPropertyStore.GetValue IPropertyStore.SkipGetAt IPropertyStore.SkipGetCount";

    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    internal static void NativeSurface()
    {
        var assembly = typeof(DeviceInspector).Assembly;
        var types = assembly.GetTypes();
        var methods = types.SelectMany(t => t.GetMethods(All)).ToArray();
        Expect.Equal(Native, string.Join(' ', methods.Where(m => m.Attributes.HasFlag(MethodAttributes.PinvokeImpl)).Select(m => m.Name).Distinct().Order(StringComparer.Ordinal)), "native functions");
        Expect.Equal(Com, string.Join(' ', types.Where(t => t.IsImport).SelectMany(t => t.GetMethods(All).Select(m => $"{t.Name}.{m.Name}")).Order(StringComparer.Ordinal)), "COM methods");

        // ldc.i4 with GENERIC_READ, GENERIC_WRITE or both would be a handle that can carry reports.
        foreach (var method in methods)
            if (method.GetMethodBody()?.GetILAsByteArray() is { } il)
                foreach (uint access in new[] { 0x80000000u, 0x40000000u, 0xC0000000u })
                    Expect.True(il.AsSpan().IndexOf((byte[])[0x20, .. BitConverter.GetBytes(access)]) < 0, $"{method.Name} asks for device access");

        var references = assembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();
        Expect.True(references.All(r => r.StartsWith("System.", StringComparison.Ordinal) || r is "Microsoft.Win32.Primitives" or "Luna.Core"), "only the base library and Core are referenced: " + string.Join(' ', references));
        Expect.True(!references.Any(r => r.Contains("Net.", StringComparison.Ordinal) || r.Contains("Process", StringComparison.Ordinal) || r.Contains("Registry", StringComparison.Ordinal)), "network, processes or registry");
        Expect.Equal("ReadAudio ReadHid Scan", string.Join(' ', typeof(IReadOnlyPlatform).GetMethods().Select(m => m.Name).Order(StringComparer.Ordinal)), "platform operations");
    }

    internal static async Task OperationsAsync()
    {
        foreach (var device in new[] { Samples.Usb(), Samples.Usb(0x1234, 0x5678, "Some DAC"), Samples.Usb(0x35D8, 0x1497, "MAY") })
        {
            var platform = new FakePlatform(device);
            for (int run = 1; run <= 2; run++)
            {
                platform.Operations.Clear();
                await platform.InspectAsync();
                Expect.Equal("Scan Scan ReadHid ReadAudio Scan", string.Join(' ', platform.Operations), $"run {run}");
            }
        }
        var earbuds = new FakePlatform(Samples.Bluetooth(services: Samples.Gaia));
        await earbuds.InspectAsync();
        Expect.Equal("Scan Scan ReadAudio Scan", string.Join(' ', earbuds.Operations), "Bluetooth");
    }
}
