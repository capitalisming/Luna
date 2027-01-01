using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Luna.App.Presentation;

// A portable copy may run from a download folder. Never load a system library from there.
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

namespace Luna.App;

internal static class WindowMaterial
{
    private const int DarkMode = 20, SystemBackdrop = 38, DesktopAcrylic = 3, None = 1;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, in int value, int length);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int length);

    /// <summary>Rounded corners for a window without a frame. Windows 10 ignores it.</summary>
    internal static void Round(nint handle)
    {
        const int corners = 33;
        int round = 2;
        DwmSetWindowAttribute(handle, corners, in round, sizeof(int));
    }

    internal static void Attach(Window window, Dashboard view, DesktopHost host)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621)) return;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 32, GlassFrameThickness = new Thickness(-1),
            ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
            UseAeroCaptionButtons = true, CornerRadius = new CornerRadius(0)
        });
        window.SourceInitialized += (_, _) =>
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)!;
            void Apply()
            {
                if (source.IsDisposed) return;
                // DWM accepts the material even while Windows shows a solid colour instead.
                bool supported = !SystemParameters.HighContrast && SystemParameters.IsGlassEnabled &&
                    DesktopHost.Personalization("EnableTransparency");
                int kind = supported ? DesktopAcrylic : None;
                int dark = host.Dark ? 1 : 0;
                DwmSetWindowAttribute(source.Handle, DarkMode, in dark, sizeof(int));
                bool active = DwmSetWindowAttribute(source.Handle, SystemBackdrop, in kind, sizeof(int)) == 0
                    && supported && DwmGetWindowAttribute(source.Handle, SystemBackdrop, out int actual, sizeof(int)) == 0
                    && actual == DesktopAcrylic;
                window.Background = Brushes.Transparent;
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
                view.UseGlass(active);
            }
            window.ContentRendered += (_, _) => Apply();
            window.Activated += (_, _) => Apply();
            window.StateChanged += (_, _) => Apply();
            source.AddHook((nint hwnd, int message, nint wParam, nint lParam, ref bool handled) =>
            {
                if (message is 0x1A or 0x31E or 0x320) window.Dispatcher.InvokeAsync(Apply);
                return 0;
            });
            host.AppearanceChanged += Apply;
            window.Closed += (_, _) => host.AppearanceChanged -= Apply;
            Apply();
        };
    }
}
