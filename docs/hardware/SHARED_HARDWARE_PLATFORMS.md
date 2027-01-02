# Shared hardware platforms

Do MOONDROP products share control protocols? Yes, in families. The vendor ID, the report ID and the report
length do not tell which family a product belongs to. See [sources](RESEARCH_SOURCES.md) for the references.

## Four levels of compatibility

1. **Transport:** the same operating system path, for example HID output and input reports.
2. **Report:** the same report IDs and lengths.
3. **Protocol:** the same commands with the same meaning.
4. **Feature:** the same ranges, slots, saving behaviour and side effects.

Only level 3 with evidence for the exact model may lead to an adapter, and level 4 has to be shown per model.

## USB families

| Family | Products with IDs | Transport | Frame | Evidence |
| --- | --- | --- | --- | --- |
| A. SPV main | 35D8: Rays 011B, Marigold 011C, Dawn Pro 2 011D, AG Rays 011E, DHA15 0120, Position 0123, INN Deco75-DH 012A, Deco Audio System 012B, BLUE ROSE 0131, Moonriver 3 43DA, FreeDSP Pro 98D3, FreeDSP Mini 98D4, E.S. combo 98D5 | HID reports 4B, 64 bytes | `op, command, length, data`. Bands carry coefficients and parameters, then an apply command | IDs and band counts `OFFICIAL_DOCUMENTATION` (Hub). Frames `SOURCE_CODE_VERIFIED` (eqcaps, PairFree) |
| B. SPV headset | 35D8: Gaming Maestro 012D, **GM01 Pro 0133** | As A, behind a radio link | As A, but bands carry parameters only, no apply, slot 99, link query first | GM01 Pro commands `VERIFIED_ON_HARDWARE`. Gaming Maestro `SOURCE_CODE_VERIFIED` |
| B2. SPV variants | 35D8: MM3A 012E (8 bands, slot 63), Echo-BP 0F05 (32 bands, own frame and commit) | As A | Own band frames | `SOURCE_CODE_VERIFIED` |
| C. KT Micro | 31B2: CHU II DSP 0113, CDSP. 35D8: Old Fashioned 0122 | HID report 4B, **10 data bytes** | `register, 0, 0, 0, command, 0, value` | CHU II DSP `COMMUNITY_REPORTED` on hardware by two projects |
| D. Synopsys / Conexant | 35D8: FreeDSP 1496, MAY 1497, DUSK 1499, Echo-B 149B | HID report **01**, 61 data bytes, through SET_REPORT and GET_REPORT only | 10-byte header, then 32-bit words | `COMMUNITY_REPORTED` on DUSK and MAY |
| E. Comtrue | 2FC6: Dawn 4.4 F067, Dawn 3.5 F068, Dawn Pro F06A, Moonriver 2 Ti F06B | **Vendor control transfers** on endpoint 0, requests A0 and A1 | `C0 A5 command`, 7 bytes | Dawn Pro `SOURCE_CODE_VERIFIED` in several projects |

The 31B2 vendor ID belongs to the chip maker and 0113 is also used by other brands, for example the Kiwi Ears AD1 Pro.
The product name string is needed to tell them apart. Echo-A (3302:12C5) and Quark2 (3302:12DB) are on the WalkPlay vendor ID.

## Bluetooth families

| Family | Products | Path | Evidence |
| --- | --- | --- | --- |
| GAIA v3, vendor 001D | Space Travel, Space Travel 2, EDGE, Golden Ages, Golden Ages 2, Pudding and most of the catalogue | Serial port profile over Bluetooth Classic, or the GATT service `00001100-d102-11e1-9b23-00025b00a5a5` | `SOURCE_CODE_VERIFIED`. Space Travel 2 `COMMUNITY_REPORTED` on hardware on Windows |
| Private service `9eca0000-7f3a-4f32-9a38-a91b2c6e0100` | MM3A speaker, also seen on Space Travel 2 | GATT, frames begin with A5 | `SOURCE_CODE_VERIFIED` |

GAIA was designed by Qualcomm, but most of these earbuds are labelled `bluetrum` in the vendor's catalogue.
The protocol therefore says nothing about the chip. Specific chip numbers in circulation, such as BT8932F for Space Travel 2
and BT8952F for Ultrasonic, come from community projects only.

The GAIA feature list read from a connected device decides what it supports. Feature numbers are shared, but
their contents differ: noise control is feature 8 on Space Travel 2 and features 32 or 33 on other products, and the gain order is
reversed between models.

## Traps found

| Looks the same | Is not the same |
| --- | --- |
| Report 4B on GM01 Pro and CHU II DSP | 63 data bytes of SPV against 10 data bytes of KT Micro |
| Vendor 35D8 on GM01 Pro and MAY | Report 4B against report 01 with a different transport |
| Report 4B, 64 bytes, on Dawn Pro 2 and GM01 Pro | Different band frame, slot, apply step and band count |
| "Dawn Pro" and "Dawn Pro 2" | Different vendor IDs, chips, transports and features |
| "Moonriver 2 Ti" and "Moonriver 3" | Comtrue without a known EQ path against SPV with eight bands |
| Usage page FF02 | On the GM01 Pro receiver it is *not* the control collection. In the variant described by moondrop-webhid-fix it is |

The last row matters for GM01 Pro too: receivers with the same 35D8:0133 exist with a different report layout.
Luna already refuses a layout it does not know. A diagnostic report shows which one an owner has.

## Reusing the GM01 Pro transport

| Part of `Luna.Devices.Moondrop` | Level | Reuse |
| --- | --- | --- |
| SetupAPI and CfgMgr enumeration, grouping by USB parent, capability parsing (`HidInventory`, `Layout`, `RawInventory`) | Generic USB HID | Yes, after the fixed `35D8:0133` checks become parameters. `Layout.Inspect`, `RawInventory.Lookup` and `IsTarget` have them built in |
| Shared open, queue flush, per-request and total deadlines, cancellation, error mapping (`Gm01Reader.WithReceiverAsync`, `MapError`) | Generic USB HID | Yes, with the report length and semaphore name as parameters |
| One request outstanding, skipping late replies | SPV practice | Yes for A and B |
| `4B, 80 or 01, command, length`, signed Q8.8 little-endian numbers | SPV protocol | Yes for A and B, per command and only with evidence |
| Link query before each operation, 14-byte band frame, ten bands | GM01 Pro and Gaming Maestro | Family B only |
| ENC, LED, prompts, gain, firmware 1.5.3 gate | GM01 Pro | No |

Families C and D need their own codecs. D also needs `HidD_SetOutputReport` and `HidD_GetInputReport` instead of a stream.
Family E does not fit the HID transport at all.
