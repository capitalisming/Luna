# Device coverage

| Backend | What Luna can establish | What remains unknown |
| --- | --- | --- |
| GM01 Pro, `moondrop.gm01-pro` | Passive discovery by default. Opt-in link, battery, firmware, EQ, ENC and limited verified gain adjustment | Charging, general preset control and persistence |
| Simulator, `sim.gm01` | Deterministic test scenarios and a synthetic setting | No observations about a physical headset |

MOONDROP lists the [Gaming Maestro 01 Pro](https://moondroplab.com/en/products/gaming-maestro-01-pro)
and includes GM01 Pro in [Hub](https://hub.moondroplab.com/). Luna is independent.
The hardware identifiers below come from local Windows observations. The product name
in Luna is a model label assigned from that match. Bluetooth, UAC-only paths, other
revisions and other products have no dedicated implementation.

## GM01 Pro · verified desktop transport and application integration

The ordinary Windows operator session identified Col03 via the actual 4B/54 input and output arrays. Never select a collection solely by number or usage pair. Other revisions may differ. The dongle replied on 4B, MI_03, 000C/0001, with 64-byte reports. USB revision 0100 and firmware string 1.5.3 are distinct.

| Function | Evidence on this unit | Implementation and limits |
|---|---|---|
| Link | 31 returned linked before and after EQ | False prevents further queries. Silence stays unknown. |
| Battery | 27 returned 90% twice | Six payload bytes, marker 1, percentage 0–100. Charging unknown. |
| Firmware | 0C returned five ASCII characters, 1.5.3 | Numeric dotted version only. Component ownership unconfirmed. |
| EQ | 09 echoed indexes 0–9 with 11-byte payloads | Compact parameters. All ten filters type 2, Q 179/256, 0 dB initially. |
| Preamp | 23 returned 0 dB | Two-byte signed little-endian value in 1/256 dB. Read only. |
| Dual microphone ENC | 34 returned false | Separate from Windows input mute and headset ANC. No ENC changes. |
| Gain change | Band 5 accepted −1 dB, then 0 dB | Only verified profile and firmware allowed. No save. |
| Hardware presets | No verified enumeration | Hub-derived draft describes custom slot 99 and software curves. Do not treat the online catalog as firmware slots. |
| Nonvolatile storage | No trial | Draft describes separate EQ and offset saves. Both disabled. |
| Other mic controls, ANC, output gain | No local tests | No hardware commands exposed. Windows levels are independent. |

The observed frequencies in Hz were 25, 53, 113, 240, 509, 1082, 2299, 4885, 10378 and 20000. Starting at byte zero including the HID ID, compact band responses place the index at 5, unsigned frequency at 8, signed Q at 10, signed gain at 12 and type at 14. Q and gain divide by 256. Preserve exact values through comparison. Rendering 0.70 must not round-trip into a different raw value. Internal DSP sample rate, shelf behavior and fixed-point arithmetic remain unverified.

### Integration procedure

1. From an integration branch based on main, merge feature/hardware or apply the ordered patch series with git am --3way. Use one route. The series includes stage 1 for a base at 08c0e5d. For a tree already at 548cdea only apply the second commit.
2. Run dotnet build Luna.sln -c Release, dotnet run --project tests/Luna.Tests -c Release and dotnet run --project tests/Luna.HardwareTests -c Release -- --offline. No live writes are part of this procedure.
3. Keep the default MoondropBackend constructor for passive inventory. For explicit live mode the application host can pass MoondropBackend.WithReadOnlyTelemetry() to DeviceController. It returns v1 Reading, never a simulated level. On removal, resume or endpoint change invalidate the old snapshot and refresh. Do not poll from rendering.
4. Use Gm01Telemetry.ReadEqualizerAsync, ReadFirmwareAsync and ReadDualMicEncAsync through an application service. Only one matched receiver is supported. The reader publishes complete snapshots. The host must discard results on session change and close competing control clients.
5. Gm01Equalizer.Set1082HzGainAsync accepts a fresh DspSnapshot and integer gain of −1 or 0 only. It checks firmware, baseline, current readback and full post-write state. The wrapper was tested on a fake stream using the same verified band encoding. No live host call was made. The host must require a deliberate action, pause playback for tests and never replay on reconnect. Mark stale on errors. Do not expose a general slider, automatic compensation or persistence. The application host owns the host and the interface owns presentation. Neither was changed.

### Protocol research

[HeadsetControl PR 649](https://github.com/Sapd/HeadsetControl/pull/649) provides the link and battery semantics. [Chinese Windows report](https://github.com/wushuai0802/myfinder-device-battery/issues/127#issuecomment-6687188223) shows why selecting FF02 by vendor page fails. [Alternative dongle report](https://github.com/Rastafaustian/moondrop-webhid-fix) describes unnumbered firmware, inapplicable to this descriptor. [Hub observations](https://github.com/potatosalad775/eqcaps/blob/7807ea42f5c0694639cf58c7ee52a452cc173479/docs/plans/moondrop.md), [draft GM01 profile](https://github.com/potatosalad775/eqcaps/blob/7807ea42f5c0694639cf58c7ee52a452cc173479/data/profiles/moondrop/moondrop-gm01-pro.json) and [compact transport](https://github.com/potatosalad775/eqcaps/blob/7807ea42f5c0694639cf58c7ee52a452cc173479/packages/device-bridge/src/handlers/moondrop-usb-hid.ts) document a prior web client. [Chinese product review](https://post.smzdm.com/p/a5r0dlvl/) describes EQ and persistence from the user's perspective. These are external observations. A current Hub session was not captured by Luna. No source code was copied.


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

## Stage 1 historical baseline (superseded by stage 2 above) · 2026-12-31

The matrix below records the initial passive-only milestone. See the opening section for current status. The normal application still uses passive discovery. Extended diagnostics are separate from the controller. No application or shared contract changes are required to build this revision.

### Evidence and Hub comparison

The [manufacturer](https://moondroplab.com/en/products/gaming-maestro-01-pro) lists 2.4 GHz, Bluetooth, UAC, analog input, a detachable microphone and a dongle. The [Hub](https://hub.moondroplab.com/) connection screen lists GM01 Pro. No live Hub session, official protocol specification, firmware-specific report map or authoritative EQ range table was available from the [manual index](https://moondroplab.com/en/manual). The [eqcaps inspector](https://potatosalad775.github.io/eqcaps/) classifies the USB profile as draft. [HeadsetControl](https://github.com/Sapd/HeadsetControl) lists Linux support, not Windows verification. Its [device discussion](https://github.com/Sapd/HeadsetControl/issues/647) and [independent battery notes](https://github.com/wushuai0802/myfinder-device-battery/blob/main/docs/compatibility.md) motivate the narrow read experiment. No third-party implementation, binaries or licensed assets were imported. HeadsetControl is GPL-3.0. Review licensing before any future reuse.

A dash means evidence was unavailable. Windows values are snapshots. No claim about equivalence to a specific Hub release follows from them.

| Function | Hub | Vendor | Community | Local observation | Luna | Status |
|---|---|---|---|---|---|---|
| Discovery | listed | model | eqcaps | one receiver candidate | Core v1 | VERIFIED_HARDWARE |
| USB dongle | USB | included | HID | composite USB, mode ambiguous | PnP | PARTIALLY_SUPPORTED |
| Wireless link | — | 2.4 GHz | — | unknown | nullable | UNVERIFIED |
| Identity | model | model | VID/PID | MI_03, rev 0100 | discovery | VERIFIED_HARDWARE |
| Firmware version | — | — | — | unknown | disabled | UNVERIFIED |
| Battery | — | runtime only | command 27 | Busy | test only | COMMUNITY_REPORTED |
| Charging | — | USB-C | ambiguous | unknown | disabled | UNVERIFIED |
| Settings readback | — | — | — | none | disabled | UNVERIFIED |
| Hardware PEQ | EQ entry | online tool | draft | none | preview only | UNVERIFIED |
| Factory presets | — | — | — | none | disabled | UNVERIFIED |
| User presets | — | — | — | none | local model | PARTIALLY_SUPPORTED |
| Frequency | — | — | draft | none | Hz preview | UNVERIFIED |
| Gain | — | — | draft | none | dB preview | UNVERIFIED |
| Q | — | — | draft | none | preview | UNVERIFIED |
| Filter types | — | — | draft | none | seven preview types | UNVERIFIED |
| Preamp | — | — | — | none | preview | UNVERIFIED |
| Microphone | — | detachable | — | mono capture | Windows read | VERIFIED_HARDWARE |
| Mic gain | — | — | — | capture scalar | Windows only | PARTIALLY_SUPPORTED |
| Mic noise reduction | — | — | — | none | disabled | UNVERIFIED |
| Mute | — | — | — | both unmuted | Windows read | VERIFIED_HARDWARE |
| Volume | — | — | — | stereo render | Windows read | VERIFIED_HARDWARE |
| Save to device | — | — | — | none | disabled | UNVERIFIED |
| Restore | — | — | — | none | disabled | UNVERIFIED |
| LED / voice prompts | — | — | HeadsetControl | none | disabled | COMMUNITY_REPORTED |

### USB and HID observations

The existing collection table above comes from PnP. Below are independent Windows parsed capabilities grouped by usage and report shape. This avoids assigning IDs to one of two consumer collections by enumeration order. Lengths are Windows maxima in bytes including ID. Feature count and length are zero for all four. REV_0100 is a USB revision, not a firmware assertion. The raw USB configuration bytes, alternate settings, bus packet sizes and raw report descriptor were not captured.

| Page / usage | Input ID and length | Output ID and length | Interpretation |
|---|---|---|---|
| 000C / 0001 | 01, 3 | none | consumer buttons |
| 000C / 0001 | 4B and 54, 64 | 4B and 54, 64 | each array 63 × 8 bits, sole probe candidate |
| FF02 / 0002 | 02, 64 | 02, 64 | excluded despite vendor page |
| 000B / 0005 | 03, 3 | 03, 3 | telephony buttons, excluded |

Use [HID 1.11](https://www.usb.org/sites/default/files/hid1_11.pdf), [HID capabilities](https://learn.microsoft.com/windows-hardware/drivers/hid/collection-capability) and [Raw Input device info](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-getrawinputdeviceinfow). The latter supplies cached preparsed data by exact path if zero-access opens fail. No raw input subscription is used. WebHID separates the report ID from data. Windows includes it at byte zero. Do not transpose packet offsets.

### Windows audio and contract handoff

WindowsAudio.ReadAsync enumerates active IMMDevice endpoints per direction, compares PKEY_Device_ContainerId to the HID container and reads IAudioEndpointVolume only for a match. No default-device or display-name fallback. Duplicate matches fail with Multiple. An absent direction is null. The container is checked again after reading. A 0..1 scalar is a Windows setting, not dB SPL, a gain in dB or an internal EQ stage. No WASAPI stream, APO, driver, background timer, write or endpoint subscription. See [Core Audio properties](https://learn.microsoft.com/windows/win32/coreaudio/device-properties) and [USB Audio driver guidance](https://learn.microsoft.com/windows-hardware/drivers/audio/usb-2-0-audio-drivers).

The application host can expose endpoint snapshots separately from Reading after reviewing contracts. Keep the preview service behind a Core abstraction for the interface. The host owns invalidation on removal, sleep or endpoint change. Never map EQ to SetDemoLevel. Do not elevate a battery observation to Linked=true without controlled radio loss tests. Existing v1 remains unchanged.

### Parametric EQ preview

Equalizer takes an immutable EqPreset with explicit sample rate. The model follows the [W3C Audio EQ Cookbook](https://www.w3.org/TR/audio-eq-cookbook/). Divide coefficients by a0 and require |a2| < 1 and |a1| < 1+a2. Evaluate (b0+b1 z⁻¹+b2 z⁻²)/(1+a1 z⁻¹+a2 z⁻²) on the unit circle. Sum 20 log10 magnitudes plus preamp. Exact zeros use a plotting floor of −300 dB per section. Bypass is identity.

Preview guardrails only: 8–384 kHz sample rate, 0–32 bands, 1 Hz to Nyquist minus 1 Hz, ±48 dB peak/shelf gain, ±96 dB preamp. Use Q 0.01–100 for peaks, low/high pass, constant-peak band pass and notch. Pass and notch filters require zero gain. Shelves require slope S in (0.001,1] and no Q. Hardware minima, maxima, step sizes, coefficient precision, band count, channel layout, clipping stages and internal rate are all unknown. No hardware quantization or profile import is authorized by these bounds.

Plot returns log Hz and aligned total and per-band dB arrays. Estimate searches a mirrored logarithmic grid including DC, Nyquist and band centers, then refines local peaks numerically. Suggested preamp subtracts max(0, peak + margin) from the current preamp. This estimate can miss narrow extrema and cannot bound transients or intermediate overflow. UI should label preview and advisory compensation explicitly. No audio or settings change takes place.
