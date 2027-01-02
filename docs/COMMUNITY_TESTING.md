# Helping as an owner

Luna controls one model, the GM01 Pro, because the project has one headset. Owners of other MOONDROP devices can help without
writing code. Nothing here promises support for a model or a date.

The same in short: [English](https://lunaeq.app/contribute/), [Русский](https://lunaeq.app/ru/contribute/), [中文](https://lunaeq.app/zh/contribute/).

## Ways to help

| You want to | Use |
| --- | --- |
| Suggest a device | [Device form](https://github.com/capitalisming/Luna/issues/new?template=device.yml), after a look at the [device list](https://lunaeq.app/devices/) |
| Say how a GM01 Pro firmware or receiver behaves | The same form. Reports from a second and third headset matter most |
| Send a diagnostic report, Luna 0.4.0 or later | [Report form](https://github.com/capitalisming/Luna/issues/new?template=inspector.yml) |
| Take part in an agreed check | Choose it in the device form |
| Report a bug | [Bug form](https://github.com/capitalisming/Luna/issues/new?template=bug.yml) |
| Correct a text or translation | A pull request, see [contributing](../CONTRIBUTING.md) |

## GM01 Pro receivers

Luna was tried with one receiver. Owners of other tools describe a second kind with the same USB ID, 35D8:0133, and its control
channel on USB interface 4 instead of 3, also with firmware 1.5.3
([report 1](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3610), [report 2](https://github.com/qu1ncky/BatteryTray/issues/51)).
Luna looks only at interface 3, so it is not expected to work there. The project has no such receiver to confirm it.

To see which one you have, open Device Manager, find the receiver's HID devices, then Properties, Details, Hardware Ids. `MI_03` and
`MI_04` are the interface numbers. Mention in the form which of them you see. Do not copy the device instance path.

## Diagnostic reports

Device Inspector is part of Luna 0.4.0 and is not in 0.3.0.

1. Install the current Luna. Close MOONDROP Hub and connect the device as usual.
2. Press the device name at the top left (or **No device**), then **Device not listed?** and **Look for devices**.
3. Press **Check** next to your device. Read the report, then press **Save report**. Markdown and JSON are available.
4. Attach it to the report form and add the model name yourself.

Luna reads what Windows already knows. It sends nothing to the device, changes no setting and uploads nothing.

| In the report | Not in the report |
| --- | --- |
| Model and category, if Luna's catalogue knows them | Serial numbers, Bluetooth and MAC addresses |
| USB vendor and product ID, revision, interfaces | Device instance paths and file paths |
| Layout of HID reports | Names of the device, user and computer |
| Known Bluetooth services, number of others | Volume, default device and other sound settings |
| Form of the audio endpoints, Luna version | Windows version, time of the report |

If you find something private in a report, do not post it. Say only which field it was in, or use the
[private report](https://github.com/capitalisming/Luna/security/advisories/new).

## Safety

- Do not send unknown commands, sweep registers or flash firmware to collect data for Luna.
- A check on your device starts only after you agree to that specific step. It begins with reading. You can stop at any time.
- Close MOONDROP Hub and other headset programs first. Two programs can overwrite each other's settings.
- Issues are public. Leave out serial numbers, MAC addresses, email addresses, file paths and raw packets, also in screenshots.

The full policy is in [hardware safety](HARDWARE_SAFETY.md).

## Reporting a bug

Give the steps, the Luna and Windows versions, and the model with its firmware. In Luna, **Settings → Export log** saves the log. Paste only
the lines from around the problem, not the whole file.

## What happens with your answer

It is compared with public sources. If the device looks feasible, the next step is reading settings on a real unit. Luna changes settings
on a model only after every change can be read back and undone. Some devices will not get that far.
