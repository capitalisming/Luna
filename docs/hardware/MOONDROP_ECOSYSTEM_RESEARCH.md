# MOONDROP ecosystem research

State of public knowledge on 2027-01-02. References are in [research sources](RESEARCH_SOURCES.md), status words too.
The table of functions is in the [matrix](DEVICE_COMPATIBILITY_MATRIX.md), EQ formats in [protocol research](PROTOCOL_RESEARCH.md).

## Official software

| | MOONDROP Hub | MOONDROP Link |
| --- | --- | --- |
| Runs on | Chromium browsers, WebHID | Android and iOS |
| Products | 19 USB products with EQ, and the CM1 microphone | 55 Bluetooth and 34 USB entries in its public catalogue, as captured by PairFree on 2026-12-03 |
| Matches a product by | Vendor and product ID | Name and capability queries |
| Control | HID report 4B | GAIA over serial or BLE, a private BLE service, and several USB routes |
| Evidence | `OFFICIAL_DOCUMENTATION`, page script read | `SOURCE_CODE_VERIFIED` through PairFree's notes. Luna did not examine the app |

Hub's list on 2027-01-02: Rays, AG Rays, FreeDSP Pro, FreeDSP Mini, Dawn Pro 2, Marigold, **CHU II DSP**, Old Fashioned, Moonriver 3, E.S. combo, DHA15,
INN Deco75-DH Audio, Deco Audio System, MM3A, Gaming Maestro, GM01 Pro, Echo-BP, Position, BLUE ROSE.
Notes by eqcaps from November 2026 say that CHU II DSP is missing. It is there now.

Not in Hub: MAY, DUSK, Echo-A, Dawn Pro, Moonriver 2 Ti and every Bluetooth product.

## Profiles of the priority products

Release years are left out because no official source for them was checked.
"Chip" in the vendor's catalogue is a label that routes the app, not a part number.

### CHU II DSP
- In-ear with a DSP cable. Hub and Link. 31B2:0113, name "Chu2 DSP", maker string "KTMicro". USB audio out, mono microphone, HID on interface 3.
- Chip: KT Micro, reported as KT0211L by Contour and as KT0210 class by CHU 2 Studio. `CONFLICTING_EVIDENCE` on the exact part.
- Firmware text "1.0." was read from one unit by Contour. No list of revisions exists.
- No battery, ANC or LED function is known. Commit restarts the cable.
- Unknown: how the HID collections appear in Windows on different units.

### Dawn Pro
- USB DAC and amplifier. Link. 2FC6:F06A. Official firmware and a USB audio driver are offered for download.
- DAC reported as CS43131 by community projects. Controller family Comtrue according to the vendor's catalogue label "comture".
- Volume, gain, five DAC filters and the indicator are controlled. An EQ is listed by the catalogue and absent from every implementation read.
- Problem: vendor control transfers need a replaced driver on Windows.

### Dawn Pro 2
- A different product, 35D8:011D. Hub and Link. HID on interface 0, eight bands, explicit save.
- Firmware 1.5 was seen by Contour. The unit's EQ can be switched off with its buttons, so a correct readback does not prove that it is heard.

### MAY
- In-ear with a hybrid driver and a DSP cable. Link, not Hub. 35D8:1497, name "MAY", HID on interface 3.
- Synopsys or Conexant family, the same report layout as DUSK. Nine bands and five named presets.
- Unknown: the behaviour on Windows, whether saving restarts it, accepted ranges.

### Space Travel
- True wireless earbuds, Bluetooth 5.3, SBC and AAC. Link. Catalogue label "bluetrum".
- EQ preset selection through GAIA is documented from a capture. ANC is not in the official specification text that was checked.
- Unknown: noise control, band editing, the chip.

### Space Travel 2
- MD-TWS-046, Bluetooth 6.0, SBC and AAC, feedforward ANC, EQ. Link. The Ultra is a separate product.
- Battery, noise control, presets and five bands are implemented on Windows by MOONDROP PC.
- Chip BT8932F is a community statement. PANDAER Space Travel 2 is a separate catalogue entry.

### EDGE
- Over-ear headphone, Bluetooth 5.4, SBC, AAC and LDAC, hybrid ANC, two-microphone ENC. Link. EDGE 2 is a separate product.
- Noise control and a five-band EQ over the serial profile are described by two unrelated projects. One battery value instead of two sides.

### Ultrasonic
- True wireless earbuds, Bluetooth 5.3, SBC, AAC, LC3 and LDAC. Link. MOONDROP advertises a low-latency game mode.
- No implementation tested on a unit was found. Chip BT8952F is a community statement.

### Golden Ages
- True wireless earbuds, Bluetooth 5.3, SBC, AAC, LDAC and LC3. Link. Golden Ages 2 is MD-TWS-039 with Bluetooth 6.0 and also LHDC.
- FxxkMoondrop reports both as working on real units on Android. PairFree calls both untested.
- Noise control values were published for Golden Ages 2 only.

### Moonriver
- A name for unrelated products. **Moonriver 2 Ti**: 2FC6:F06B, two CS43198, the Dawn Pro control scheme. **Moonriver 3**: 35D8:43DA, in Hub, eight bands.

### Also promising
- **Gaming Maestro**, 35D8:012D: Hub gives it the same band count, slot, link check and configuration group as GM01 Pro. The closest relative of the supported product.
- **DUSK**, 35D8:1499: the best documented product of the MAY family.
- **Position, Rays, Marigold, DHA15, FreeDSP Pro and Mini**: the same family as Dawn Pro 2. One well-tested codec could serve them after a check of each model.

## Limits of this research

- Only GM01 Pro is on hand. Every other statement rests on reading.
- Several projects cite each other or the same app, so their agreement is not always independent.
- Hub's page script shows what Hub expects, not what a device does.
- Popularity was not measured.
