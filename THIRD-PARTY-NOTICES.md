# Third-party components

The portable package of Luna contains the .NET 11 runtime with WPF and Windows Forms. These files belong to
Microsoft and others and keep their own terms. Any licence of Luna covers only Luna's own files: `Luna*`, the documents and the pictures.

| Files in the package | Terms |
| --- | --- |
| `coreclr.dll`, `Microsoft.DiaSymReader.Native.amd64.dll`, `wpfgfx_cor3.dll`, `PresentationNative_cor3.dll`, `vcruntime140_cor3.dll` | [.NET Library License](https://dotnet.microsoft.com/en-us/dotnet_library_license.htm), copy in `Microsoft.NET-Library-LICENSE.txt` |
| `D3DCompiler_47_cor3.dll` | [Windows SDK License](https://learn.microsoft.com/en-us/legal/windows-sdk/license) |
| All other files of .NET, WPF and Windows Forms | MIT, copies in the files starting with `Microsoft.` |

This list follows [Microsoft's licence information for Windows](https://github.com/dotnet/core/blob/main/license-information-windows.md).
Notices of components inside .NET, [WPF](https://github.com/dotnet/wpf/blob/v11.0.1/THIRD-PARTY-NOTICES.TXT) and
[Windows Forms](https://github.com/dotnet/winforms/blob/v11.0.1/THIRD-PARTY-NOTICES.TXT) are in the package or behind these links.

Luna uses no other libraries. The protocol notes that helped to understand the headset are credited in
[DEVICES.md](docs/DEVICES.md).
