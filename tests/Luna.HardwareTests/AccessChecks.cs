using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Runtime.Versioning;
using Luna.Core;
using Luna.Devices.Moondrop;

[SupportedOSPlatform("windows")]
internal static class AccessChecks
{
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(nint token, int kind, out int value, int size, out int returned);

    internal static void Run(CancellationToken token)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (GetTokenInformation(identity.Token, 29, out int isolated, 4, out _))
            Console.WriteLine($"TokenIsAppContainer={isolated}");
        var all = HidInventory.Inspect(token);
        var selected = all[BatteryProbe.Select(all.Select(c => c.Descriptor).ToArray())];
        Console.WriteLine($"Selected {selected.Number} {selected.Descriptor}");
        foreach (var (name, access, share, asyncIo) in new (string, uint, uint, bool)[] {
            ("metadata shared",0,3,false), ("read shared",0x80000000,3,true),
            ("read exclusive",0x80000000,0,true), ("duplex exclusive",0xc0000000,0,true),
            ("duplex shared",0xc0000000,3,true), ("duplex shared sync",0xc0000000,3,false),
            ("metadata reopened",0,3,false) })
        {
            token.ThrowIfCancellationRequested();
            using var h = selected.TryOpen(access, share, asyncIo, out int error);
            Console.WriteLine($"CreateFileW {name}: Win32={error}");
            if (!h.IsInvalid && Layout.Inspect(h) != BatteryProbe.Allowed)
                throw new DeviceException(Fault.Invalid);
        }
        try
        {
            using var old = selected.OpenExclusive();
            Console.WriteLine($"File.OpenHandle exclusive: layout match={Layout.Inspect(old) == BatteryProbe.Allowed}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"File.OpenHandle exclusive: HRESULT=0x{ex.HResult:X8}");
        }
        Console.WriteLine("Open tests only. No reports sent.");
    }
}
