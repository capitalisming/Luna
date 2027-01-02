# Local distribution

For Windows x64, run `./tools/Publish.ps1` in PowerShell from a checkout without local changes. It fails if a Luna file contains a local path. This builds a fresh portable folder with precompiled code, adds the licences and notices of .NET, WPF and Windows Forms and emits `LunaSetup.exe` and a ZIP of the same folder under artifacts, each with its SHA-256. The README and other texts in the ZIP link to the tag `v<version>` on GitHub, so create that tag for a release. Use a clean artifacts destination for each release. The .NET and Windows Desktop win-x64 runtime packs must be installed or restorable. No SDK, browser, runtime installer or Internet is required on the destination. The app and the installer are unsigned. It installs no driver or service. The only registration is the optional start with Windows, see WINDOWS_INTEGRATION.

| Choice | Install, dependency and update tradeoffs |
| --- | --- |
| Installer, Inno Setup | Recommended download. Same files as the ZIP, for the current user only. See below. |
| Portable self-contained ZIP | Selected for use without installation. Larger download and extraction. Bundled runtime requires a new build for security updates. Win32 APIs available under user privileges. Replace the extracted folder after exiting. |
| Framework-dependent ZIP | Smaller app files. Needs .NET 11 Windows Desktop x64 runtime on destination, serviced separately. Use dotnet publish with --self-contained false. |
| MSIX | Signed package and trusted certificate or Store path required for distribution. Cleaner uninstall and managed updates. Validate package identity, data location and startup behavior before adoption. |
| MSI | Installer authoring and rollback maintenance. Useful for managed deployment. Consider signing. No current need for system-wide changes. |
| Unpackaged WinUI | Would introduce Windows App SDK deployment or additional bundled runtime. See TECH_STACK. |

ReadyToRun is on: in five paired simulator starts the median time to ready fell from 560 to 512 ms for 1 MiB more on disk. That was one manual comparison on the development PC. Native AOT, single-file extraction and trimming are disabled pending compatibility and cost tests. No updater. GitHub Releases would host signed assets, notices, checksums and limitations after owner approval.

## Installer

Install Inno Setup 6.7.3 or later once: `winget install --id JRSoftware.InnoSetup --exact --scope user`.
`installer/Luna.iss` installs into `%LOCALAPPDATA%\Programs\Luna` without administrator rights, adds a Start menu shortcut and,
if chosen, one on the desktop. The language follows Windows. Never change its `AppId`, updates depend on it.

- An update asks Windows to close a running Luna, which first finishes a write to the headset. Old DLL files are removed.
- A portable copy that runs from another folder blocks the installation until it is closed.
- Uninstalling removes the autostart entry only if it belongs to the installed copy. Settings in `%LOCALAPPDATA%\Luna` stay.
- The name `LunaSetup.exe` has no version, so that the link to the latest release never changes.

`tools/Test-Setup.ps1` installs, updates and removes Luna for real and runs in CI. With `-Previous` it also updates from the setup of an older release, in CI the published 0.3.0. On a PC with Luna it refuses to start.
To look at the window without installing anything, pass `/DPreview /DVersion=0.0.0` to ISCC, and `/DDpi=192` for another scale.

## License

Luna is under the [MIT license](../LICENSE). The script adds it to the package with the [third-party notices](../THIRD-PARTY-NOTICES.md)
and the texts in `licenses`, which come from .NET 11.0.1. Compare them after a runtime update.

[Microsoft deployment overview](https://learn.microsoft.com/dotnet/core/deploying/)
