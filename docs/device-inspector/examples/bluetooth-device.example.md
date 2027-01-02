# Luna Device Diagnostic Report

> Synthetic test data. This is not a real device.

## Device Overview

Status: partial

| Field | Value |
| --- | --- |
| schemaVersion | 1 |
| lunaVersion | 0.3.0 |
| origin | synthetic |
| manufacturer | unavailable |
| model | unavailable |
| category | unknown |
| transport | bluetooth |
| identifiedBy | none |
| lunaSupport | unknown |

## USB Information

Status: notApplicable

## HID Collections

Status: notApplicable

## Bluetooth Information

Status: partial

| Field | Value |
| --- | --- |
| classic | true |
| lowEnergy | true |
| unlistedServiceCount | 1 |

### knownServices

| uuid | name |
| --- | --- |
| 00001101-0000-1000-8000-00805f9b34fb | Serial Port |
| 0000110b-0000-1000-8000-00805f9b34fb | Audio Sink |
| 0000111e-0000-1000-8000-00805f9b34fb | Hands-Free |
| 0000180f-0000-1000-8000-00805f9b34fb | Battery |

## Audio Capabilities

Status: complete

| Field | Value |
| --- | --- |
| usbAudioClass | unavailable |

### endpoints

| direction | state | form |
| --- | --- | --- |
| playback | active | headphones |

## Firmware Compatibility

Status: unavailable

## Known Limitations

| section | reason |
| --- | --- |
| device | modelNotIdentified |
| bluetooth | servicesFromWindowsCache |
| firmware | firmwareNotRead |

## Diagnostic Notes

| section | source |
| --- | --- |
| bluetooth | windowsPnpProperties |
| audio | windowsAudioEndpoints |

Read from Windows only. Nothing was sent to the device.
