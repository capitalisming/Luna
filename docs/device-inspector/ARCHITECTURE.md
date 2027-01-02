# Device Inspector

Device Inspector helps owners of other MOONDROP products describe their hardware to the project. The owner picks one device,
Luna reads what Windows already knows about it, shows the report and saves it where the owner chooses. Nothing is uploaded.

Status: the backend exists in `src/Luna.Devices.Inspection`. It is not connected to the application yet but is built with `Luna.sln`.

```text
DiscoverAsync ─ InspectionTarget (local picker data, never exported)
InspectAsync  ─ IReadOnlyPlatform: Scan, ReadHid, ReadAudio   internal raw data
              ─ ReportProjection                              copies allowed values one by one
              ─ ReportGuard                                   checks the finished report
              ─ PreparedReport                                preview, JSON and Markdown from one object
SaveAsync     ─ writes exactly the text that the preview holds
```

| File | Role |
| --- | --- |
| `Contracts.cs` | What the application and the interface use |
| `Report.cs` | The export allowlist |
| `Platform.cs`, `WindowsPlatform.cs` | Internal data and the only code that calls Windows |
| `Identifiers.cs` | Parses hardware IDs into numbers. Fixed list of Bluetooth services |
| `ReportProjection.cs`, `ReportGuard.cs` | Build and check a report |
| `PreparedReport.cs` | Preview, both formats, saving |
| `KnownDevices.cs`, `known-devices.json` | Research catalogue |

The assembly references only `Luna.Core` and no packages. It does not use `DeviceIdentity`, whose `InstanceId` and `StableKey` must not reach a report.

`DeviceInspector` has two roles. `IDiagnosticInspector` makes a report about one chosen device. `Luna.Core.IDeviceInspector` lists attached
audio devices that Luna does not control, for `DeviceRegistry`. The list does not change the keys of an open picker.

## Inspection

1. Discovery lists known MOONDROP products, other USB devices with an audio interface, products with a MOONDROP-related vendor ID and paired Bluetooth audio devices.
   USB interfaces belong to a device if Windows names it as their parent. Bluetooth nodes are joined by their Windows container.
2. The chosen device is looked up in a new scan before and after reading, because Windows reuses device node numbers.
3. HID and audio are read separately. A failure or a five-second timeout in one leaves the other and the USB data intact.
4. One operation runs at a time in one inspector. A second one returns `AlreadyRunning`.

| State | Meaning | Report |
| --- | --- | --- |
| `Ready`, `Inspecting` | For the interface, before and during a run. Never returned | — |
| `Completed` | Every section that applies was read. Only USB devices can reach it | Yes |
| `PartiallyCompleted` | Something is missing. The limitations say what. Normal for Bluetooth | Yes |
| `Unsupported` | Windows holds nothing useful about the device | Yes |
| `DeviceDisconnected` | The device went away | If reading had begun |
| `Cancelled` | The user stopped it | No |
| `Failed` | See `InspectionFault` | No |

## Notes for the interface

- Call `DiscoverAsync` when the page opens and on request, not on a timer.
- `LocalName` can contain a name that the owner typed in Windows. Show it in the picker only. `Number` separates devices that look the same.
- Show `PreparedReport.Sections`, and offer `Json` and `Markdown` as the exact file contents. `Field`, limitations and states are keys for translation. Files are always in English.
- A null preview value means unavailable. `NotApplicable` means that the question does not fit the device. Show them differently.
- `KnownModel` and `SupportStatus.Research` do not mean that Luna can control the device. Only `Supported` does.
- Progress goes from 0 to 3 and is reported from a worker thread unless `Progress<T>` was created on the UI thread.

## Catalogue and supported devices

`known-devices.json` holds research facts: IDs, names, a control family, evidence, sources and the date. It contains no commands.
Support comes only from a verified adapter in `Luna.Devices.Moondrop`. A test fails if an entry claims support without hardware evidence.

The IDs alone do not make a device supported. A GM01 Pro must also have revision 0100, four HID collections on one interface and exactly one
control collection with reports 4B and 54, as `BatteryProbe` requires. With another layout the report says `research` with the limitation
`controlLayoutDiffers`, and the device stays in the list of devices that Luna does not control.
The headset itself on a USB cable gets the same report but is not listed: the adapter already explains it.
If the layout could not be read, the report says `unknown` with `controlLayoutNotConfirmed`, and the device is not listed: a failed read proves nothing.
The rule is written in both assemblies. Change `BatteryProbe.Allowed` and `ReportProjection.HasKnownLayout` together.
