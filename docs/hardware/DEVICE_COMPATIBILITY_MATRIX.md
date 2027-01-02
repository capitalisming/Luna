# Device compatibility matrix

Checked on 2027-01-02. **Luna supports one product, the GM01 Pro on firmware 1.5.3.** All other rows are research.
Status words are defined in [research sources](RESEARCH_SOURCES.md).

`AVAILABLE`: the product has it. `UNAVAILABLE`: it does not. `UNKNOWN`: no reliable data. `NOT_APPLICABLE`: the question does not fit the product.
"Open protocol" means that a public implementation or description exists. It does not mean that Luna may use it.

| Product | Control transport | VID:PID | EQ | Battery | ANC / ENC | Open protocol | Windows | Tried by Luna | Outlook |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| GM01 Pro | USB HID through the 2.4 GHz receiver | 35D8:0133 | AVAILABLE, 10 bands | AVAILABLE | ANC UNKNOWN, ENC AVAILABLE | AVAILABLE, `VERIFIED_ON_HARDWARE` | AVAILABLE | Yes | Supported |
| CHU II DSP | USB HID | 31B2:0113, name "Chu2 DSP" | AVAILABLE, 5 bands | NOT_APPLICABLE | NOT_APPLICABLE | AVAILABLE, `COMMUNITY_REPORTED` | AVAILABLE, `COMMUNITY_REPORTED`, sources conflict on the driver | No | Near |
| Dawn Pro | USB vendor control transfers | 2FC6:F06A | `CONFLICTING_EVIDENCE` | NOT_APPLICABLE | NOT_APPLICABLE | AVAILABLE, `SOURCE_CODE_VERIFIED` | Needs a replaced driver | No | Postpone |
| Dawn Pro 2 | USB HID | 35D8:011D, name "DAWN PRO2" | AVAILABLE, 8 bands | NOT_APPLICABLE | NOT_APPLICABLE | AVAILABLE, `COMMUNITY_REPORTED` | AVAILABLE, `COMMUNITY_REPORTED` | No | Near |
| MAY | USB HID, SET_REPORT and GET_REPORT | 35D8:1497 | AVAILABLE, 9 bands | NOT_APPLICABLE | NOT_APPLICABLE | AVAILABLE, `COMMUNITY_REPORTED` | UNKNOWN | No | Needs a unit |
| Space Travel | Bluetooth Classic serial | NOT_APPLICABLE | AVAILABLE, presets | AVAILABLE, protocol `INFERRED` | ANC UNKNOWN, ENC UNKNOWN | AVAILABLE, `COMMUNITY_REPORTED` | UNKNOWN | No | Needs a unit |
| Space Travel 2 | Bluetooth Classic serial or BLE | NOT_APPLICABLE | AVAILABLE, 5 bands | AVAILABLE | ANC AVAILABLE, ENC UNKNOWN | AVAILABLE, `COMMUNITY_REPORTED` | AVAILABLE, `COMMUNITY_REPORTED` | No | Best over Bluetooth |
| EDGE | Bluetooth Classic serial or BLE | NOT_APPLICABLE | AVAILABLE, 5 bands | AVAILABLE | AVAILABLE, both `OFFICIAL_DOCUMENTATION` | AVAILABLE, `SOURCE_CODE_VERIFIED` | UNKNOWN | No | After Space Travel 2 |
| Ultrasonic | Bluetooth, GAIA assumed | NOT_APPLICABLE | 5 bands in the vendor's catalogue | AVAILABLE, protocol `INFERRED` | UNKNOWN | UNKNOWN | UNKNOWN | No | Postpone |
| Golden Ages | Bluetooth, GAIA | NOT_APPLICABLE | 5 bands in the vendor's catalogue | AVAILABLE, protocol `COMMUNITY_REPORTED` | ANC AVAILABLE, ENC UNKNOWN | AVAILABLE, `COMMUNITY_REPORTED` | UNKNOWN | No | After Space Travel 2 |
| Golden Ages 2 | Bluetooth, GAIA | NOT_APPLICABLE | 5 bands in the vendor's catalogue | AVAILABLE | ANC AVAILABLE, ENC UNKNOWN | AVAILABLE, `COMMUNITY_REPORTED` | UNKNOWN | No | After Space Travel 2 |
| Moonriver 2 Ti | USB vendor control transfers | 2FC6:F06B | `CONFLICTING_EVIDENCE` | NOT_APPLICABLE | NOT_APPLICABLE | AVAILABLE, `SOURCE_CODE_VERIFIED` | Driver problem `INFERRED` from Dawn Pro | No | Postpone |
| Moonriver 3 | USB HID | 35D8:43DA | AVAILABLE, 8 bands | NOT_APPLICABLE | NOT_APPLICABLE | AVAILABLE, `SOURCE_CODE_VERIFIED` | AVAILABLE through Hub, `OFFICIAL_DOCUMENTATION` | No | After Dawn Pro 2 |
| Gaming Maestro | USB HID through a receiver | 35D8:012D | AVAILABLE, 10 bands | AVAILABLE | UNKNOWN | AVAILABLE, `SOURCE_CODE_VERIFIED` | AVAILABLE through Hub, `OFFICIAL_DOCUMENTATION` | No | Near, closest to GM01 Pro |

## Updating a row

Change a row only with a source that can be checked, and add it to [research sources](RESEARCH_SOURCES.md) with its version or commit and the date.
Keep an unknown value as `UNKNOWN`. Different revisions or different USB IDs get separate rows, even under the same name.
A Device Inspector report proves which interfaces a unit has. It does not prove that any command works.
