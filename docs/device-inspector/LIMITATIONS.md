# Limitations

- **No raw descriptors.** Windows gives parsed HID capabilities. The order of items, constant fields and some structure are lost.
- **No firmware version.** Reading it needs a vendor command.
- **Interfaces are grouped.** USB Audio control and streaming interfaces appear as one function.
- **Unknown names are withheld.** See [the privacy model](PRIVACY_MODEL.md).
- **Products on a shared USB ID** are named only if the product string matches too. CHU II DSP is one of them.
- **Bluetooth shows what Windows stored at pairing.** It can be old or incomplete, and a device that was never paired is not listed. Whether it is connected is not reported. No GATT characteristics are listed.
- **Bluetooth names** in the catalogue come from the vendor's product list and have not been confirmed on devices. A renamed device is not recognised.
- **HID of Bluetooth devices** is not inspected.
- **Docks and hubs.** If several devices share a Windows container, audio endpoints are left out instead of being guessed.
- **The GM01 Pro headset on a cable** is recognised by a single HID collection that accepts no reports. The size of its reports was never recorded. If it does accept some, it is listed as a device that Luna does not control.
- **A stuck Windows call cannot be stopped.** After five seconds its result is dropped and the thread ends when Windows returns.
- **A report is not proof of support.** It shows interfaces, not the meaning of commands.
