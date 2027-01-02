# Validation

Build Luna.sln in Release first. Tests are executable projects with nonzero failure codes.

| Scope | Command | Result on development host |
| --- | --- | --- |
| Core and integration | dotnet run --project tests/Luna.Tests -c Release --no-build | 283 checks passed |
| Hardware protocol fixtures | dotnet run --project tests/Luna.HardwareTests -c Release --no-build -- --offline | Software only, no receiver needed |
| Desktop hardware references | dotnet run --project tests/Luna.Tests -c Release --no-build -- --desktop-boundary src/Luna.App/bin/Release/net11.0-windows/Luna.dll | Only MoondropDevices.Registry, SoundProfiles and response math may be referenced |
| Offscreen WPF controls, interactive desktop | dotnet run --project tests/Luna.UITests -c Release --no-build | 670 checks passed |
| Simulator shell | Luna.exe --smoke --simulator | Connected, level readback, local profile, detach, reconnect, theme and language switch |
| Absence | Luna.exe --smoke --simulator --absent | Disconnected, no battery |
| Live shell, queries the headset | Luna.exe --smoke | Six runs of 0.4.0 connected and only read, see HARDWARE_SAFETY.md |
| Opt-in PnP test | dotnet run --project tests/Luna.HardwareTests -c Release --no-build -- --inventory | One matching interface and four collections. Exit 77 means skipped |

The UI checks can share the work: start four processes with `-- --part 1/4` to `-- --part 4/4`. Together they run every group, and each repeats the opening checks. Pacing and animation checks measure real time, so confirm a failure on a busy machine with that part alone.

Run the last two only in a coordinated hardware test window. Normal CI sends no reports and runs software checks only. The desktop metadata check detects direct API references. It does not prove backend internals safe. No real command tests are enabled. See HARDWARE_SAFETY.md.

Use the absolute path to Luna.exe from a fresh writable working directory for each diagnostic run. Wait for the process to exit. The probe writes to LunaProbe in that directory, including report.txt and two PNG renders in smoke mode. Exit 3 means another probe is already active in the same directory. All three shell smoke runs checked a secondary process restoring the first, ten actual WPF close-to-tray and restore cycles, and synthetic suspend and resume messages sent only to Luna's own window. These are not physical sleep, USB unplug or real Explorer restart tests.

Before a release verify on an interactive desktop with ordinary user privileges

1. Start with the USB receiver removed. Attach and detach it. Check for exactly one entry, no phantom battery and no replay.
2. Sleep, resume and reconnect while the window is hidden. Repeat after a real Explorer restart. Confirm one working icon and test each menu item.
3. Check multiple monitors, 100–200% scaling, removal of a monitor, system theme transitions, high contrast, Narrator and keyboard activation.
4. Check log export, storage failure, close preference, sign-out and restart. Run the long idle and resource checks in PERFORMANCE.md.
5. Review the protocol allowlist before any new hardware test. Every trial that writes needs the owner's consent.
