# Local distribution

For Windows x64, run `./tools/Publish.ps1` in PowerShell from a checkout without local changes. It fails if a Luna file contains a local path, and writes the SHA-256 next to the ZIP. This builds a fresh portable folder with precompiled code, adds the licences and notices of .NET, WPF and Windows Forms and emits a ZIP under artifacts. The README and other texts in the ZIP link to the tag `v<version>` on GitHub, so create that tag for a release. Use a clean artifacts destination for each release. The .NET and Windows Desktop win-x64 runtime packs must be installed or restorable. No SDK, browser, runtime installer or Internet is required on the destination. Extract everything and open Luna.exe. The app is unsigned. It installs no driver or service. The only registration is the optional start with Windows, see WINDOWS_INTEGRATION.

| Choice | Install, dependency and update tradeoffs |
| --- | --- |
| Portable self-contained ZIP | Selected for offline setup. Larger download and extraction. Bundled runtime requires a new build for security updates. Win32 APIs available under user privileges. Replace the extracted folder after exiting. |
| Framework-dependent ZIP | Smaller app files. Needs .NET 11 Windows Desktop x64 runtime on destination, serviced separately. Use dotnet publish with --self-contained false. |
| MSIX | Signed package and trusted certificate or Store path required for distribution. Cleaner uninstall and managed updates. Validate package identity, data location and startup behavior before adoption. |
| MSI | Installer authoring and rollback maintenance. Useful for managed deployment. Consider signing. No current need for system-wide changes. |
| Unpackaged WinUI | Would introduce Windows App SDK deployment or additional bundled runtime. See TECH_STACK. |

ReadyToRun is on: in five paired simulator starts the median time to ready fell from 560 to 512 ms for 1 MiB more on disk. That was one manual comparison on the development PC. Native AOT, single-file extraction and trimming are disabled pending compatibility and cost tests. No updater. GitHub Releases would host signed assets, notices, checksums and limitations after owner approval.

## License decision for the owner

[MIT](https://choosealicense.com/licenses/mit/) is a short permissive choice with notice retention.
[Apache-2.0](https://choosealicense.com/licenses/apache-2.0/) adds express patent terms and change notice requirements.
[GPL-3.0](https://choosealicense.com/licenses/gpl-3.0/) requires corresponding source and reciprocal terms when distributing covered derivative works. Choose before public release. No license was applied to Luna.

[Microsoft deployment overview](https://learn.microsoft.com/dotnet/core/deploying/)
