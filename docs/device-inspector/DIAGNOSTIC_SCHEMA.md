# Diagnostic schema

The formal definition is [diagnostic-report.schema.json](diagnostic-report.schema.json), JSON Schema 2020-12. This is version 1.

- Every property is always present. `null` means that the value is not available.
- Unknown properties are forbidden.
- IDs are strings such as `0x35D8`: four digits for vendor, product, revision and usages, two for classes and report IDs, eight for units.
- Report lengths are in bytes and include the report ID, as in Windows. `reportSize` is in bits.
- `reportId` `0x00` means that the collection uses no report IDs.
- `unitExponent` is the decoded power of ten, from -8 to 7. `units` is the code from HID 1.11.
- Button items have no sizes or limits, because Windows does not give them in the same way.
- `interfaces[].number` is the first USB interface of a Windows function. Windows joins related audio interfaces, so numbers can be missing.

| Section status | Meaning |
| --- | --- |
| `complete` | Everything this section can hold was read |
| `partial` | Some values or collections are missing |
| `unavailable` | Nothing could be read. See `diagnosticLimitations` |
| `notApplicable` | The section does not fit this kind of device |

`lunaSupport` is `supported` only for products that Luna can control and whose control channel has the expected layout, `research` for products in the catalogue, otherwise `unknown`.
A supported product whose layout could not be read is also `unknown`, with the limitation `controlLayoutNotConfirmed`.

## Versions

Any new, removed or renamed property or enum value raises `schemaVersion`. A reader should refuse versions it does not know. New catalogue models do not change the version.
