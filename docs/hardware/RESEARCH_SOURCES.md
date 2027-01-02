# Research sources

Checked on 2027-01-02. Third-party projects were read, not run. None of their code is in Luna.
Commit hashes name exactly what was read.

## Evidence levels

| Status | Meaning |
| --- | --- |
| `VERIFIED_ON_HARDWARE` | A controlled observation by the Luna project on a specific unit |
| `OFFICIAL_DOCUMENTATION` | Published by MOONDROP, including the public script of MOONDROP Hub |
| `SOURCE_CODE_VERIFIED` | Read in the source of an existing implementation. Luna did not try it |
| `COMMUNITY_REPORTED` | Reported by another project or its users |
| `INFERRED` | A reasoned assumption |
| `UNVERIFIED` | Not enough data |
| `CONFLICTING_EVIDENCE` | Sources disagree |
| `NOT_SUPPORTED` | Absence is confirmed |

That a feature exists and that its protocol is known are separate claims and are rated separately.
Another project's hardware test is `COMMUNITY_REPORTED` here, never `VERIFIED_ON_HARDWARE`.

## Official sources

| Source | What it established | Limits |
| --- | --- | --- |
| [MOONDROP Hub](https://hub.moondroplab.com/) | 19 EQ products and one microphone with USB IDs, band counts, slots and report ID | Read from the public page script `index-CWAwIwfA.js`, SHA-256 `59fa9982cc1558f8569fb13c0e1a69565166cd0eddeeb3000ee5411c6df64d0a`. No device was connected to it |
| Product pages: [MAY](https://moondroplab.com/en-products/may), [Dawn Pro](https://moondroplab.com/en-products/dawn-pro), [Dawn Pro 2](https://moondroplab.com/en-products/dawn-pro-2), [Moonriver 2 Ti](https://moondroplab.com/en-products/moonriver2-ti), [Space Travel](https://moondroplab.com/en-products/space-travel), [Space Travel 2](https://moondroplab.com/en-products/space-travel-2), [EDGE](https://moondroplab.com/en-products/edge), [Ultrasonic](https://moondroplab.com/en-products/ultrasonic), [Golden Ages](https://moondroplab.com/en-products/golden-ages), [Golden Ages 2](https://moondroplab.com/en-products/golden-ages-2) | Bluetooth version, codecs, profiles, model numbers | No chipset and no control protocol. No page was found at the guessed addresses for CHU II DSP and Moonriver 3 |
| MOONDROP Link (Android) | Not examined directly. Facts about it come from PairFree's published notes on version 2.28.0c | Luna did not download or decompile the app |

## Open source projects

"Potential" is about facts. Luna is MIT. GPL code cannot be copied into it, and projects without a licence grant nothing.

| Project | Commit | Devices | Transport | Maturity | Licence | Potential for Luna |
| --- | --- | --- | --- | --- | --- | --- |
| [Contour](https://github.com/Chronosauros/contour) | `10c98fce3358` | CHU II DSP, MAY, DUSK, Dawn Pro 2, Echo-A, FreeDSP Mini, Quark2 | USB HID | Active, v2.0.5 on 2027-01-01. Dated hardware runs per device | Apache-2.0 | Highest. The best public evidence for USB products. Code reuse would need the Apache notice |
| [PairFree](https://github.com/Omega-Destroyer/PairFree) | `67877f47ebce` | 45 Bluetooth and 34 USB products by catalogue name | GAIA v3 over SPP and BLE, USB | Active, v0.45.0. Two MOONDROP products tried by owners, the rest marked untested | GPL-3.0 | Facts only. The best protocol notes |
| [eqcaps](https://github.com/potatosalad775/eqcaps) | `1922145ab3d8` | 26 MOONDROP profiles | USB HID, serial | All profiles are drafts without hardware | MIT, data CC0-1.0 | High for Hub families. Its Hub notes predate CHU II DSP support |
| [devicePEQ](https://github.com/jeromeof/devicePEQ) | `f4630d2ef8a7` | KT Micro, Conexant, SPV and EDGE handlers | WebHID, serial | Active | 0BSD | High |
| [HeadsetControl](https://github.com/Sapd/HeadsetControl) | `8607b295be48` | GM01 Pro only | USB HID | Merged in PR 649 and 652, in 4.4.0. Declares Linux only, untested on Windows | GPL-3.0 | Facts only. Confirms the battery, link, LED and prompt commands Luna uses |
| [CHU 2 Studio](https://github.com/jcharvet/chu2-studio) | `367beff4ddf7` | CHU II DSP | USB HID on Windows | v0.2.4. Read, write and commit tested on the author's unit | MIT | High. Proves the control path on Windows |
| [DawnPro GUI](https://github.com/shaypower/DawnPro-GUI) | `d87a2a75b538` | Dawn Pro | USB vendor control transfers | v1.1.0, mock-based tests | MIT | Protocol facts. See the driver problem below |
| [mdrop](https://github.com/frahz/mdrop) | `98d4e36e70ae` | Dawn Pro | USB vendor control transfers | Linux and macOS only | MIT | Second independent implementation of the same commands |
| [mdrop-dawnpro-webusb](https://github.com/nayumin/mdrop-dawnpro-webusb) | `03e1f855dc19` | Dawn Pro | WebUSB | Needs the HID driver replaced by WinUSB on Windows | None stated | Evidence of the driver problem only |
| [USB Dongle Control](https://github.com/Tommy-Geenexus/usb-dongle-control) | `db4dd4fee707` | Dawn 3.5, 4.4, Pro, Moonriver 2 Ti | USB vendor control transfers, Android | Mature | MIT | Links Moonriver 2 Ti to the Dawn family |
| [DawnPro2 Studio](https://github.com/Mexes-GM/dawnpro2-studio) | `fec08ac5db48` | Dawn Pro 2 | USB HID on Windows | One public commit series, unsigned builds | MIT | Useful for a future Dawn Pro 2 adapter |
| [MOONDROP PC](https://github.com/herikk04/moondrop-pc) | `4198d9a719d5` | Space Travel 2 | GAIA over SPP on Windows | v0.3.0. Battery, ANC and EQ on the author's unit | MIT | Highest for Bluetooth. Proves the path on Windows |
| [moondrop-space-travel-linux](https://github.com/shitodcy/moondrop-space-travel-linux) | `2e1c91782631` | Space Travel (first) | GAIA over SPP, channel 1 | Small. EQ presets from a capture | MIT | Good |
| [SpaceTravel-Protocol](https://github.com/pubglite55/SpaceTravel-Protocol) | `fccc40e19f7f` | Space Travel (first) | GAIA over RFCOMM, channel 16 | Notes and a test app. Used app instrumentation | MIT | Cross-check only |
| [FxxkMoondrop](https://github.com/bqj6666/FxxkMoondrop) | `1a4fa3e96654` | Golden Ages, Golden Ages 2, Space Travel 2 and others | GAIA, private 9ECA service | Active, Android | GPL-3.0 | Facts only |
| [MiuixMoondrop](https://github.com/huime180/MiuixMoondrop) | `7ef7b021a582` | EDGE and others | GAIA | Android | GPL-3.0 | Facts only |
| [moondrop-position-dac](https://github.com/tom3k5/moondrop-position-dac) | `f489c673c001` | Position, CHU II DSP, Echo-A | USB HID, Linux | Small | MIT | Cross-check |
| [moondrop-webhid-fix](https://github.com/Rastafaustian/moondrop-webhid-fix) | `bfd7b1eb60eb` | GM01 Pro | WebHID | Small | None stated | Shows that GM01 Pro receivers differ in their report layout |

Also cloned, and not used for any claim here: dongleCTRL, glacier-eq, HyperDrop, PuddingPods, st2u-pods, MoondropControl. LunarLink is an empty repository.

## Naming corrections

- "Moondrop PC" is `herikk04/moondrop-pc`. It is an independent project for Space Travel 2, not a general MOONDROP tool and not official.
- "CHU 2 Studio" and "DawnPro GUI" each support one product.
- HeadsetControl supports one MOONDROP product, the GM01 Pro.
