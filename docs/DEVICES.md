# Device coverage

| Backend | What Luna can establish | What remains unknown |
| --- | --- | --- |
| GM01 Pro, `moondrop.gm01-pro` | Windows exposes matching USB HID collections | Radio link, headset power, battery, firmware, profiles and audio controls |
| Simulator, `sim.gm01` | Deterministic test scenarios and a synthetic setting | No observations about a physical headset |

MOONDROP lists the [Gaming Maestro 01 Pro](https://moondroplab.com/en/products/gaming-maestro-01-pro)
and includes GM01 Pro in [Hub](https://hub.moondroplab.com/). Luna is independent.
The hardware identifiers below come from local Windows observations. The product name
in Luna is a model label assigned from that match. Bluetooth, UAC-only paths, other
revisions and other products have no dedicated implementation.

## Observed Windows configuration

On 2026-12-31 Windows 11 build 26300 exposed one composite USB device `35D8:0133`.
PnPUtil identified `MI_00` as MOONDROP GM01 Pro audio and `MI_03` as HID.
The following top-level collections were present under `MI_03`. Values are hexadecimal.

| Collection | Usage page | Usage |
| --- | --- | --- |
| Col01 | 000C | 0001 |
| Col02 | FF02 | 0002 |
| Col03 | 000C | 0001 |
| Col04 | 000B | 0005 |

The Release inventory test independently counted one matching USB HID interface with
four collections. The controller returned `Unavailable / LinkUnknown` and no settings.
A vendor-defined usage page alone does not establish which collection, command or
report format is safe. This snapshot cannot distinguish wireless from wired operation.

## How discovery works

1. `HidD_GetHidGuid` supplies the HID class GUID. [SetupDiGetClassDevsW](https://learn.microsoft.com/windows/win32/api/setupapi/nf-setupapi-setupdigetclassdevsw)
   filters for present interfaces. `SetupDiEnumDeviceInfo` visits the associated device nodes.
2. [CM_Get_DevNode_PropertyW](https://learn.microsoft.com/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_get_devnode_propertyw)
   reads hardware IDs as a bounded list of Unicode strings. Only the observed VID, PID
   and interface with an optional two-digit collection suffix match. See Microsoft's
   [HIDClass hardware IDs](https://learn.microsoft.com/windows-hardware/drivers/hid/hidclass-hardware-ids-for-top-level-collections).
3. [CM_Get_Parent](https://learn.microsoft.com/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_get_parent)
   identifies the common USB interface parent. Its hardware ID must also match.
   Each distinct matching parent becomes one candidate. The current model has a single
   recognized interface, so four collections do not produce four candidates.
   `InstanceId` uses a temporary devnode number. Windows may reuse or change it.
   Never save it, use it as a security boundary or restore a profile from it.
4. `OpenAsync` creates an in-memory session. `ReadAsync` checks the PnP snapshot again.
   A changed or missing entry yields `Removed`. More than one initial candidate yields
   `Multiple` in the controller. The session reports `Linked = null` and unknown capabilities.
   Each scan frees its SetupAPI information set through a SafeHandle. Cancellation takes
   effect between enumeration calls, including cleanup after a canceled operation.

Future models need their own verified ID and transport rules. If a model uses multiple
interfaces, group them by a validated physical parent or container before offering a
candidate. Keep the protocol and any native handles inside the hardware backend.
See [hardware safety](HARDWARE_SAFETY.md) before extending this module.
