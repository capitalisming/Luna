# Luna architecture

## Compile-time dependencies

| Assembly | Direct project references | Responsibility |
| --- | --- | --- |
| Luna.Core | None | Typed contracts, local JSON, validation, session controller |
| Luna.Simulator | Core | Deterministic software backend |
| Luna.Devices.Moondrop | Core | Windows inventory and logical device session |
| Luna.App | Core, Simulator, Devices.Moondrop | Windows composition root, tray, settings, presentation |
| Luna.Tests | Core, Simulator | Software checks |
| Luna.HardwareTests | Core, Devices.Moondrop | Explicit passive inventory |
| Luna.UITests | App, Core | Offscreen dashboard on a mock host |

The graph is acyclic. Windows integration lives in App and the hardware backend. Core does not import WPF, Win32 or device-specific packets.

## Control and data flow

Program selects a backend on startup. DesktopHost holds exactly one controller. Switching mode unsubscribes and disposes the previous controller, then creates a new one. The simulator is never selected silently when a receiver is missing.

Dashboard → IDashboardHost → DeviceController → IDeviceBackend → IDeviceSession.
A state change posts to WPF Dispatcher. The host reads the newest immutable snapshot, updates the tray and notifies a visible Dashboard. A hidden dashboard skips rendering. Profiles remain local, separate from confirmed state. No hardware protocol exists in presentation.

## Extension points

Add a model-specific recognizer inside the hardware assembly. Establish discovery identity and verified capabilities before introducing a command. Update the v1 contract through its owner, add simulated evidence, offline tests and a separate opt-in hardware check. See [contract](DEVICE_CONTRACTS.md), [safety](HARDWARE_SAFETY.md) and [decisions](adr/).
