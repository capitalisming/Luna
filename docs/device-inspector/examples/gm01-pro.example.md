# Luna Device Diagnostic Report

## Device Overview

Status: complete

| Field | Value |
| --- | --- |
| schemaVersion | 1 |
| lunaVersion | 0.3.0 |
| origin | hardware |
| manufacturer | MOONDROP |
| model | GM01 Pro |
| category | headset |
| transport | usb |
| identifiedBy | usbId |
| lunaSupport | supported |

## USB Information

Status: complete

| Field | Value |
| --- | --- |
| vendorId | 0x35D8 |
| productId | 0x0133 |
| revision | 0x0100 |
| deviceClass | 0x00 |
| deviceSubclass | 0x00 |
| deviceProtocol | 0x00 |

### interfaces

| number | interfaceClass | interfaceSubclass | interfaceProtocol |
| --- | --- | --- | --- |
| 0 | 0x01 | 0x02 | 0x00 |
| 3 | 0x03 | 0x00 | 0x00 |

## HID Collections

Status: complete

### collections

| # | interfaceNumber | usagePage | usageId | inputReportLength | outputReportLength | featureReportLength |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 3 | 0x000B | 0x0005 | 3 | 3 | 0 |
| 2 | 3 | 0x000C | 0x0001 | 3 | 0 | 0 |
| 3 | 3 | 0x000C | 0x0001 | 64 | 64 | 0 |
| 4 | 3 | 0xFF02 | 0x0002 | 64 | 64 | 0 |

### items

| # | direction | kind | reportId | usagePage | usageMinimum | usageMaximum | reportSize | reportCount | logicalMinimum | logicalMaximum | physicalMinimum | physicalMaximum | units | unitExponent |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | input | buttons | 0x03 | 0x000B | 0x0024 | 0x0024 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 1 | input | buttons | 0x03 | 0x000B | 0x0021 | 0x0021 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 1 | input | buttons | 0x03 | 0x000B | 0x002F | 0x002F | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 1 | input | buttons | 0x03 | 0x000B | 0x0097 | 0x0097 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 1 | input | buttons | 0x03 | 0x000B | 0x0020 | 0x0020 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 1 | input | buttons | 0x03 | 0x0009 | 0x0007 | 0x0007 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 1 | output | buttons | 0x03 | 0x0008 | 0x0021 | 0x0021 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 1 | output | buttons | 0x03 | 0x0008 | 0x0020 | 0x0020 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 1 | output | buttons | 0x03 | 0x0008 | 0x0018 | 0x0018 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 1 | output | buttons | 0x03 | 0x0008 | 0x0009 | 0x0009 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 1 | output | buttons | 0x03 | 0x0008 | 0x001E | 0x001E | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 1 | output | buttons | 0x03 | 0x0008 | 0x0017 | 0x0017 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 1 | output | buttons | 0x03 | 0x000B | 0x009E | 0x009E | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00B1 | 0x00B1 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00B0 | 0x00B0 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x0151 | 0x0151 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x0150 | 0x0150 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00E0 | 0x00E0 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00CC | 0x00CC | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00CB | 0x00CB | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00CA | 0x00CA | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00B7 | 0x00B7 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00B3 | 0x00B3 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00B6 | 0x00B6 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00B5 | 0x00B5 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00CD | 0x00CD | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00E2 | 0x00E2 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00EA | 0x00EA | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 2 | input | buttons | 0x01 | 0x000C | 0x00E9 | 0x00E9 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 3 | input | values | 0x4B | 0x000C | 0x0001 | 0x0001 | 8 | 63 | 0 | 255 | 0 | 0 | 0x00000000 | 0 |
| 3 | input | values | 0x54 | 0x000C | 0x0003 | 0x0003 | 8 | 63 | 0 | 255 | 0 | 0 | 0x00000000 | 0 |
| 3 | output | values | 0x4B | 0x000C | 0x0002 | 0x0002 | 8 | 63 | 0 | 255 | 0 | 0 | 0x00000000 | 0 |
| 3 | output | values | 0x54 | 0x000C | 0x0004 | 0x0004 | 8 | 63 | 0 | 255 | 0 | 0 | 0x00000000 | 0 |
| 4 | input | buttons | 0x02 | 0xFF02 | 0x0003 | 0x0003 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |
| 4 | output | buttons | 0x02 | 0xFF02 | 0x0004 | 0x0004 | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable | unavailable |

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
| playback | active | speakers |
| recording | active | microphone |

## Firmware Compatibility

Status: unavailable

### versionsKnownToLuna

| version |
| --- |
| 1.5.3 |

## Known Limitations

| section | reason |
| --- | --- |
| usb | interfacesGroupedByWindows |
| hid | parsedCapabilitiesOnly |
| firmware | firmwareNotRead |

## Diagnostic Notes

| section | source |
| --- | --- |
| device | lunaCatalog |
| usb | windowsPnpProperties |
| hid | windowsHidParser |
| audio | windowsAudioEndpoints |

Read from Windows only. Nothing was sent to the device.
