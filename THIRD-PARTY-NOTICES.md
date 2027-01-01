# Third-party components

Both packages of Luna contain the .NET 11 runtime with WPF and Windows Forms. These files belong to
Microsoft and others and keep their own terms. The [MIT license](LICENSE) of Luna
covers only Luna's own files: `Luna*`, the documents and the pictures.

| Files in the package | Terms |
| --- | --- |
| `coreclr.dll`, `Microsoft.DiaSymReader.Native.amd64.dll`, `wpfgfx_cor3.dll`, `PresentationNative_cor3.dll`, `vcruntime140_cor3.dll` | [.NET Library License](https://dotnet.microsoft.com/en-us/dotnet_library_license.htm), [copy](licenses/dotnet-library-license.txt) |
| `D3DCompiler_47_cor3.dll` | [Windows SDK License](https://learn.microsoft.com/en-us/legal/windows-sdk/license) |
| All other files of .NET, WPF and Windows Forms | MIT, copies in the files starting with `Microsoft.` |

This list follows [Microsoft's licence information for Windows](https://github.com/dotnet/core/blob/main/license-information-windows.md).
Notices of components inside .NET come with the package. Those of [WPF](licenses/wpf-third-party-notices.txt) and
[Windows Forms](licenses/winforms-third-party-notices.txt) are in `licenses`. Passing the package on means accepting
these terms for the Microsoft files.

LunaSetup.exe and the uninstaller `unins000.exe` are made with [Inno Setup](https://jrsoftware.org/isinfo.php), Copyright (C) 1997-2026
Jordan Russell, portions Copyright (C) 2000-2026 Martijn Laan, under the [Inno Setup License](https://jrsoftware.org/files/is/license.txt).
Its Chinese texts in `installer/ChineseSimplified.isl` are maintained by Zhenghan Yang.

Luna uses no other libraries. The protocol notes that helped to understand the headset are credited in
[DEVICES.md](docs/DEVICES.md), the origin of Luna's own parts in [PROVENANCE.md](docs/PROVENANCE.md).
MOONDROP is a trademark of its owner. Luna is not endorsed by MOONDROP or Microsoft.
