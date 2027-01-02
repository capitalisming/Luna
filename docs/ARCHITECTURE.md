# Luna architecture

## Compile-time dependencies

| Assembly | Direct project references | Responsibility |
| --- | --- | --- |
| Luna.Core | None | Typed contracts, model registry, device manager, session controller, local JSON, validation |
| Luna.Simulator | Core | Deterministic software backend |
| Luna.Devices.Moondrop | Core | Windows inventory and logical device session |
| Luna.App | Core, Simulator, Devices.Moondrop | Windows composition root, tray, settings, presentation |
| Luna.Tests | Core, Simulator | Software checks |
| Luna.HardwareTests | Core, Devices.Moondrop | Explicit passive inventory |
| Luna.UITests | App, Core | Offscreen dashboard on a mock host |

The graph is acyclic. Windows integration lives in App and the hardware backend. Core does not import WPF, Win32 or device-specific packets.

## Control and data flow

Program selects one DeviceRegistry on startup and DesktopHost keeps one DeviceManager for it. The simulator runs only with `--simulator` and is never selected when a receiver is missing.

Dashboard → IDashboardHost → DeviceManager → ManagedDevice → DeviceController → IDeviceBackend → IDeviceSession.

DeviceManager owns one ManagedDevice per attached device. Each has its own DeviceController with its own lane, session and state, so devices work in parallel and a fault stays with its device. The manager only searches, adds, removes and remembers the active device. Commands go to a ManagedDevice, and every change names the connection it was made for. Only the active device is polled. Others are looked at on a USB change, after sleep and when selected.

A state change posts to WPF Dispatcher. The host reads the newest immutable snapshot, updates the tray and notifies a visible Dashboard. A hidden dashboard skips rendering. Profiles remain local, separate from confirmed state. No hardware protocol exists in presentation.

## Extension points

Add a backend inside the hardware assembly and one line in `MoondropDevices`. The host, the dashboard, the tray and the settings file need no change for a model with known features. Establish discovery identity and verified capabilities before introducing a command. Update the contract through its owner, add simulated evidence, offline tests and a separate opt-in hardware check. See [contract](DEVICE_CONTRACTS.md), [safety](HARDWARE_SAFETY.md) and [decisions](adr/).
