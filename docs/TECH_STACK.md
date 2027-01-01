# Technology selection

The empty working directory had no Git checkout, previous implementation or pending tracked edits. The machine reported Windows 11 26H2 26300.10251, VS 18 Community, SDK bin 10.0.26100.0, .NET SDK 10.0.201 and 11.0.101, Windows Desktop 10.0.5 and 11.0.1, Git, WPR and WPA. No dotnet-counters or dotnet-trace on PATH. App package and CIM inventory was denied. PnPUtil and SetupAPI worked.

No Microsoft.WindowsAppSDK NuGet package was found locally or in the VS installation. api.nuget.org failed DNS resolution. That does not imply Windows App Runtime is absent. Restore and compilation of WinUI 3 could not be verified. The full win-x64 runtime pack was cached for .NET 11.0.1. SDK 11.0.101 with WPF built and ran both UI and hardware inventory entirely offline.

## Comparison for this project

| Option | RAM, cold start, idle | Windows 11 and materials | Tray, HID | Development, stability, packaging and updates |
| --- | --- | --- | --- | --- |
| WinUI 3 / C# | XAML and Windows App SDK startup cost unmeasured. Event-driven idle possible | Fluent, native Mica and Acrylic | Win32 interop | Strong modern UI fit, additional SDK and runtime deployment, unavailable offline here |
| WPF / C# | Managed runtime and composition. See measured values in PERFORMANCE | XAML, Fluent ThemeMode, native title bar, opaque content | NotifyIcon and SetupAPI | Established designer and BCL. Framework-dependent output compact, portable runtime larger. Rebuild portable for patches |
| Win32 / C++ | No managed runtime, explicit render loop. No measurements | DWM and custom controls | Direct APIs | Small distribution potential, explicit lifetime, DPI, accessibility and localization work, native dependency updates |
| Win32 / C# | Managed startup plus manual layout. No measurements | Direct DWM interop | Direct P/Invoke | More interop and testing than WPF, same .NET deployment choices |
| Windows Forms | Managed controls. No measurements | Native controls, more custom layout and theming | Built-in NotifyIcon, P/Invoke | Stable tooling, similar runtime, less suitable for scalable vector layouts |
| Avalonia | Separate rendering stack. No measurements | Own control templates, platform-specific effects | Platform adapter needed for HID | Cross-platform benefits unnecessary here, extra renderer packages and updates |

Only WPF is benchmarked. None of these stacks requires an idle polling loop. There is no claimed ranking by speed. WinUI remains a candidate if SDK availability and measured user benefit justify a rewrite of the presentation host. The HAL would stay unchanged.

## Primary references

- [Windows desktop choices](https://learn.microsoft.com/windows/apps/) and [Win32](https://learn.microsoft.com/windows/win32/)
- [.NET](https://learn.microsoft.com/dotnet/) and [WPF release changes](https://learn.microsoft.com/dotnet/desktop/wpf/whats-new/)
- [Windows App SDK](https://learn.microsoft.com/windows/apps/windows-app-sdk/), [channels](https://learn.microsoft.com/windows/apps/windows-app-sdk/release-channels), [Microsoft samples](https://github.com/microsoft/WindowsAppSDK-Samples) and [unpackaged deployment](https://learn.microsoft.com/windows/apps/package-and-deploy/unpackage-winui-app)
- [WPF ThemeMode](https://learn.microsoft.com/dotnet/api/system.windows.thememode) and [system backdrops](https://learn.microsoft.com/windows/win32/api/dwmapi/ne-dwmapi-dwm_systembackdrop_type)
