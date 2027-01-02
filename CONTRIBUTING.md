# Contributing to Luna

Luna talks to real headphones, so a wrong report can change someone's hardware. Please read the [hardware rules](#hardware-rules) before touching device code. Everything else can be built and tested without a headset.

No code needed: [helping as an owner](docs/COMMUNITY_TESTING.md) explains how to suggest a device, confirm a firmware or send a diagnostic report. Corrections to texts and translations are welcome too. The Chinese texts have not been reviewed by a native speaker.

For a new device or firmware, open an issue with the device form first. Do the same before changing `Contracts.cs` or `IDashboardHost.cs`, since several projects depend on them.

## Build

You need Windows 11 x64 and .NET SDK 11.0.101 or a later patch of the same feature band. Visual Studio is optional. Run from the repository root in PowerShell:

```powershell
dotnet restore Luna.sln
dotnet build Luna.sln -c Release --no-restore
```

Warnings are errors. Offline restore and build server problems are covered in [docs/BUILDING.md](docs/BUILDING.md).

## Test

The tests are console programs that exit nonzero on failure. `dotnet test` does not run them. Build first, then:

```powershell
dotnet run --project tests/Luna.Tests -c Release --no-build
dotnet run --project tests/Luna.Tests -c Release --no-build -- --desktop-boundary src/Luna.App/bin/Release/net11.0-windows/Luna.dll
dotnet run --project tests/Luna.HardwareTests -c Release --no-build -- --offline
dotnet run --project tests/Luna.UITests -c Release --no-build
```

None of these sends anything to a headset. The UI tests need an interactive desktop session. [CI](.github/workflows/windows.yml) runs the same four and then builds the portable package with `tools/Publish.ps1`.

## Simulator

```powershell
dotnet run --project src/Luna.App -c Release --no-build -- --simulator
```

The simulator shows synthetic data and never opens the hardware backend. Exit any running Luna from its tray icon first. Otherwise this command only brings the open window forward.

Use the simulator for UI work. Check every language and both the light and dark theme.

## Code style

[.editorconfig](.editorconfig) sets the formatting. Follow these project conventions:

- Nullable stays on. APIs are PascalCase, locals are camelCase, async methods end in `Async`.
- I/O takes a `CancellationToken`. Nothing blocks the UI thread, and queues are bounded.
- Do not hide faults in empty catches. Report device errors as `DeviceException` with a `Fault`.
- Prefer the .NET base library to a new package.
- `Luna.Core` has no platform dependencies. The simulator and the MOONDROP backend reference only Core. A new model needs a backend and a line in the list of models, see [device contracts](docs/DEVICE_CONTRACTS.md). Presentation uses only `IDashboardHost`, Core, WPF, `Autostart` and `WindowMaterial`.
- Unknown, unsupported, pending and stale are different states. Only a current readback over a live link confirms a setting.
- No telemetry, online features or administrator rights.

## Hardware rules

[docs/HARDWARE_SAFETY.md](docs/HARDWARE_SAFETY.md) is the full policy. In short:

- Never send a guessed report, sweep commands or try unknown registers. Each command needs an official specification or reviewed observations from the device's owner, a place in the per-model allowlist, and offline parser tests.
- Do not add flashing, reset, bootloader entry, volume changes, or profiles that apply themselves.
- A write follows an explicit user action on verified firmware and is read back. Today that means a GM01 Pro on firmware 1.5.3.
- Keep one query outstanding at a time. Batched queries made the test headset stop answering until it was restarted.
- `--offline` is the only `Luna.HardwareTests` mode for CI and scripts. The other modes that reach a device are opt-in: get the owner's consent for that specific test, use one operator and one receiver, and close MOONDROP Hub and other headset software. Keep Luna closed or in the simulator.
- Consent for one trial does not cover repeating it.

Never put serial numbers, device paths, instance IDs or raw packets in issues, pull requests, logs or test fixtures. Model, firmware version and VID:PID are fine.

## Pull requests

Contributions are accepted under the [MIT license](LICENSE) of this project. Do not copy code from projects under other terms.

Keep each pull request to one change. Say what you ran, what you did not, and whether real hardware was involved, with its model and firmware. A passing build or simulator run is not evidence that a device works.

Report security problems through [SECURITY.md](SECURITY.md), not a public issue.
