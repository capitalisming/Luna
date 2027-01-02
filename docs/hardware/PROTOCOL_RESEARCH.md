# Protocol research

Facts for future adapters, in Luna's own words. **Nothing here is permission to send a command.** The rules in
[hardware safety](../HARDWARE_SAFETY.md) apply, and Device Inspector sends none of it.
Rows describe what other implementations do. Only GM01 Pro was tried by Luna.

## EQ formats

| Product | Bands | Filters | Frequency | Gain | Q | Number format | Preamp | Saving | Evidence |
| --- | ---: | --- | --- | --- | --- | --- | --- | --- | --- |
| GM01 Pro | 10 | Peak, low and high shelf used by Luna. Low-pass and high-pass codes exist | 20 to 20000 Hz in Luna | -18 to +12 dB in Luna | 0.1 to 10 in Luna | u16 Hz, signed 1/256 for gain and Q | Yes, signed 1/256 dB | Survived power cycles without a save command | `VERIFIED_ON_HARDWARE` for the values tried. The limits are software limits |
| Dawn Pro 2, Moonriver 3 | 8 | Peak, shelves, low-pass, high-pass | 20 to 20000 Hz | -18 to +12 dB | 0.1 to 10 | As above plus Q2.30 coefficients at 96 kHz | Yes | Explicit save | Band count `OFFICIAL_DOCUMENTATION`, rest `SOURCE_CODE_VERIFIED` |
| CHU II DSP | 5 | Peak 0, low shelf 3, high shelf 4 | 10 to 20000 Hz | -12 to +12 dB. Link is reported to offer -12 to +3 dB | 0.1 to 10 | Two register writes per band | No register. A separate global gain exists | Commit restarts the cable for about 1 to 1.5 s | `COMMUNITY_REPORTED` |
| MAY, DUSK | 9 | Peak 0, low shelf 1, high shelf 2 | 20 to 20000 Hz on DUSK | ±12 dB on DUSK. The stored label is whole dB | 0.2 to 10 on DUSK | Coefficients for five sample rates, scaled by 2^22, plus a label | None | Commit restarts DUSK. Not known for MAY | DUSK `COMMUNITY_REPORTED`. MAY: two bands written once |
| Dawn Pro, Moonriver 2 Ti | — | No EQ in any implementation read. The vendor's catalogue lists 5 bands for both | — | — | — | — | — | — | `CONFLICTING_EVIDENCE` |
| Space Travel 2 | 5 | Type byte present. Peak is used | 20 to 20000 Hz | Reported as ±12 dB for the family | 0.1 to 10 | Big-endian: Hz, Q × 4096, type, dB × 60 | Master gain field | Own preset | `COMMUNITY_REPORTED` |
| Space Travel | 5 per catalogue | Presets 0 Reference, 1 Basshead, 2 Monitor | — | — | — | Preset byte | — | — | Presets `COMMUNITY_REPORTED`, bands `UNVERIFIED` |
| EDGE | 5 | Only peak is sent by the known handler | 20 to 20000 Hz | ±12 dB | 0.1 to 10 | Big-endian as above | None in the handler | — | `SOURCE_CODE_VERIFIED` |
| Ultrasonic, Golden Ages | 5 per catalogue | — | — | — | — | Assumed as Space Travel 2 | — | — | `INFERRED` |

Notes for the DSP engine:

- A shelf's Q is not one thing. Contour treats it as slope on DUSK and MAY and as Q on CHU II DSP and Dawn Pro 2, while
  eqcaps describes Hub's shelves as slope. Keep the interpretation a property of the model.
- CHU II DSP plays its register values at 48 kHz according to Contour's measurement. The same chip in another product is reported to
  use a 24 kHz design rate. Do not carry a design rate over by chip name.
- On MAY and DUSK the coefficients make the sound and cannot be read back. A readback proves the label only.

## CHU II DSP, 31B2:0113, interface 3

Report 4B, ten data bytes each way: `register, 0, 0, 0, command, 0, value (4)`. Replies echo the register and command.
Contour and CHU 2 Studio name command 52h for reading.

Two sources disagree about Windows. The older protocol notes in CHU 2 Studio say that Windows publishes no usable HID interface for it,
so the driver has to be replaced. The README of the same commit says that no driver is needed and hidapi reaches it. Contour and the current MOONDROP Hub
also use plain HID. Status: `CONFLICTING_EVIDENCE`, most likely settled in favour of shared HID. One Device Inspector report from an owner answers it.

## MAY, 35D8:1497, interface 3

Report 01 on the consumer page, 61 data bytes. Requests go through SET_REPORT and the answer is fetched with GET_REPORT, not through the interrupt pipe.
Contour has two read-only reports and one successful write of two bands from owners. Preset names are known, their curves are not.

## Dawn Pro, 2FC6:F06A

Volume, gain, DAC filter and indicator through vendor control transfers: write request A0, read request A1, index 09A0h, seven bytes starting with `C0 A5`.
Two independent implementations agree. Windows offers user programs no vendor control transfers through the HID driver, and both Windows
solutions found replace the driver of interface 2 with WinUSB. Luna does not replace drivers, so this is a blocker and not a detail.

## GAIA v3 on earbuds

Over the serial profile: `FF, version, flags, length, vendor 001D, command, data`. The command packs the feature into bits 15 to 9, the type into 8 and 7 and the
number into the rest. Over BLE the first four bytes are left out.

| Space Travel 2, as reported by MOONDROP PC | Feature | Command |
| --- | ---: | --- |
| Supported features | 0 | 1 |
| Battery of each side | 13 | 1 |
| Read noise mode: 0 off, 1 ANC, 2 transparency | 8 | 3 |
| Set noise mode: a bit mask 1, 2, 4 | 8 | 4, not acknowledged, read again to confirm |
| EQ state, presets, active preset, band count, bands | 5 | 0, 1, 2, 4, 5 |

Open points: the two Space Travel projects report different RFCOMM channels (1 and 16), so a channel must come from service discovery.
The author of MOONDROP PC reports that noise control did not work through the phone-side acknowledgement, only through reading back.

## Never to be sent by Luna

Flash clear, factory reset, firmware upgrade, bootloader entry and any command seen only as a constant in a vendor application.
Reading is not always harmless: PairFree documents a vendor library call named as a read that first writes default EQ values.
