# Luna Device Diagnostic Report

> Synthetic test data. This is not a real device.

## Device Overview

Status: partial

| Field | Value |
| --- | --- |
| schemaVersion | 1 |
| lunaVersion | 0.4.0 |
| origin | synthetic |
| manufacturer | unavailable |
| model | unavailable |
| category | unknown |
| transport | usb |
| identifiedBy | none |
| lunaSupport | unknown |

## USB Information

Status: complete

| Field | Value |
| --- | --- |
| vendorId | 0x1234 |
| productId | 0x5678 |
| revision | 0x0100 |
| deviceClass | 0x00 |
| deviceSubclass | 0x00 |
| deviceProtocol | 0x00 |

### interfaces

| number | interfaceClass | interfaceSubclass | interfaceProtocol |
| --- | --- | --- | --- |
| 0 | 0x01 | 0x01 | 0x00 |
| 3 | 0x03 | 0x00 | 0x00 |

## HID Collections

Status: complete

### collections

| # | interfaceNumber | usagePage | usageId | inputReportLength | outputReportLength | featureReportLength |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 3 | 0x000C | 0x0001 | 3 | 0 | 0 |
| 2 | 3 | 0x000C | 0x0001 | 64 | 64 | 0 |

### items

| # | direction | kind | reportId | usagePage | usageMinimum | usageMaximum | reportSize | reportCount | logicalMinimum | logicalMaximum | physicalMinimum | physicalMaximum | units | unitExponent |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | input | buttons | 0x01 | 0x000C | 0x00B5 | 0x00B6 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | values | 0x4B | 0xFF01 | 0x0000 | 0x0000 | 8 | 63 | 0 | 255 | 0 | 0 | 0x00000000 | 0 |
| 2 | input | values | 0x54 | 0xFF01 | 0x0000 | 0x0000 | 8 | 63 | 0 | 255 | 0 | 0 | 0x00000000 | 0 |
| 2 | output | values | 0x4B | 0xFF01 | 0x0000 | 0x0000 | 8 | 63 | 0 | 255 | 0 | 0 | 0x00000000 | 0 |
| 2 | output | values | 0x54 | 0xFF01 | 0x0000 | 0x0000 | 8 | 63 | 0 | 255 | 0 | 0 | 0x00000000 | 0 |

## Bluetooth Information

Status: notApplicable

## Audio Capabilities

Status: complete

| Field | Value |
| --- | --- |
| usbAudioClass | true |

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
| usb | interfacesGroupedByWindows |
| hid | parsedCapabilitiesOnly |
| firmware | firmwareNotRead |

## Diagnostic Notes

| section | source |
| --- | --- |
| usb | windowsPnpProperties |
| hid | windowsHidParser |
| audio | windowsAudioEndpoints |

Read from Windows only. Nothing was sent to the device.
