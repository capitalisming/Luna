# Privacy model

A report must not identify a person, a PC or a single unit. It is built from an allowlist. Nothing is collected first and removed later.

## Barriers

1. **Collection.** Luna does not ask Windows for instance IDs or serial numbers. Three kinds of text can still contain one: the HID interface path, which exists only inside
   the function that opens it, hardware IDs, from which only numbers and service UUIDs are taken, and local names.
2. **Projection.** `ReportProjection` copies values one by one. A new internal field stays out.
3. **Closed vocabulary.** `ReportGuard` walks the finished report. A string must be a hexadecimal ID, a Luna version, or a word from Luna's own catalogue and service list. Anything else stops the export.
4. **Tests.** They put invented secrets into names, containers, services and error messages, and check JSON, Markdown, preview and messages. They also pin the list of keys and types.

Because of the third barrier a product name that Luna does not know is *not* exported, even if it looks harmless. Product strings come from
the device or from its owner: a Bluetooth name such as "Jane's headphones" is personal. The owner can add the model to the issue by hand.

## Exported

| Section | Values |
| --- | --- |
| Report | Schema version, Luna version, hardware or synthetic origin |
| Device | Manufacturer, model and category from Luna's catalogue, link type, how it was identified, support status |
| USB | Vendor ID, product ID, revision, class codes, interface numbers |
| HID | Interface number, usage page and usage, report lengths, and per item: direction, kind, report ID, usages, sizes, counts, limits, units |
| Bluetooth | Classic and LE flags, listed service UUIDs with names, the number of other services |
| Audio | Direction, state and form of its endpoints, USB Audio Class flag |
| Firmware | Versions that Luna's catalogue knows. Never the version of this unit |
| Notes | Limitations and sources, as fixed words |

## Left out on purpose

| Data | Reason |
| --- | --- |
| Serial numbers, Bluetooth and MAC addresses, instance, container and endpoint IDs, device paths | Identify one unit or PC. Hashes of them would too |
| Device, user and computer names | Personal |
| Unlisted Bluetooth services | A random UUID could belong to one unit. Only the count is given |
| Raw descriptors and vendor-specific data | Cannot be checked reliably |
| Error texts and stack traces | Can contain paths |
| Volume, mute, default device, audio format | Settings of the user |
| Windows version, time of the report, other hardware | Not needed for a device adapter |

The listed Bluetooth services include three vendor UUIDs: two for GAIA and one for MOONDROP's own service. They are published and the same in every unit.

## Remaining risk

A rare product with an unusual set of interfaces can be recognised as that product. That is the purpose of the report. The issue itself shows the GitHub name of its author.

## Adding a field

Say why an adapter needs it, show that it is equal for all units of a product, then change `Report.cs`, the projection, the preview, the schema, the key list in the tests and this table.
