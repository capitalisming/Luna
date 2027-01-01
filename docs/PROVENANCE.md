# Provenance

Where Luna's code, artwork and presets come from. Checked on 2026-12-31. This is a technical record,
not legal advice.

## AI participation

Luna was developed with AI assistance under the project owner’s direction.
Countries differ on whether AI-generated material is protected by copyright. In the USA the Copyright
Office holds that [prompts alone are not enough](https://www.copyright.gov/newsnet/2025/1060.html).
The MIT license applies to whatever rights the owner has.

## Code

The projects below were consulted for protocol facts: command numbers, frame layout, value ranges and
pauses. Reading the code and searching for shared token runs found only standard formulas, Windows
interface IDs and common idioms. That cannot rule out a source nobody listed.

| Project | License | Used for |
| --- | --- | --- |
| [HeadsetControl PR 649](https://github.com/Sapd/HeadsetControl/pull/649) | GPL-3.0 | Link and battery queries |
| [eqcaps](https://github.com/potatosalad775/eqcaps) | MIT, data CC0-1.0 | Band frame, controls, Hub's editor limits, the 25 ms pause between bands |
| [myfinder-device-battery](https://github.com/wushuai0802/myfinder-device-battery) | AGPL-3.0 | Notes on choosing the HID collection |
| [moondrop-webhid-fix](https://github.com/Rastafaustian/moondrop-webhid-fix) | None stated | Notes on another dongle variant |
| [devicePEQ](https://github.com/jeromeof/devicePEQ) | 0BSD | Compared only. Luna's documents do not cite it |

Do not copy code from these projects without checking its license first. The filter math follows the
[W3C Audio EQ Cookbook](https://www.w3.org/TR/audio-eq-cookbook/). The loudness weights are the
48 kHz coefficients of ITU-R BS.1770.

## Artwork

| Item | Origin |
| --- | --- |
| 月音 mark, `Brand.xaml` | Concept made with image generation at the owner's request. The owner chose it from several. The selected design was converted to vector paths. The look of MOONDROP's official logo was an inspiration. The crescent arc closely resembles the one in that logo. The owner reviewed this on 2026-12-31 and kept the mark. No font was chosen by hand, and none of 29 font files compared matched |
| `MoonSound.ico`, `TrayDark.ico`, `TrayLight.ico` | Rendered from `Brand.xaml` by `tests/Luna.UITests/BrandAssets.cs` |
| `Luna.ico` | The 0.1.0 icon. Drawn from circles and a star by a script created for Luna on 2026-12-31. The build no longer uses it |
| Ink landscapes in `docs/images/banner-*`, `docs/images/window-*` and `installer/art` | Cut from a concept picture that the owner made with an AI image generator and supplied on 2027-01-01. The lettering, mark and curve were redrawn. The curve is the computed response of the Music preset |
| Luna in `docs/images/window-*` and `docs/images/equalizer-*` | Photographs of the real window on Windows 11 with simulated headset data |
| Interface design | Concept made with image generation for Luna under the owner's direction. Third-party reference pictures are not in the repository |

`Headset.xaml`, a drawing of the headphones from 0.1.0, was removed. Its source could not be
established and nothing used it.

## Presets

Nobody has measured these curves, and they are not MOONDROP's. Only Music was compared by ear.

Games, Movies and Voice start from one published description, the
[Pragmatic Audio review](https://www.pragmaticaudio.com/reviews/2026/09/moondrop-gm01-pro/): a sub-bass
shelf about 5 dB above the reviewer's target and a narrow dip near 3.7 kHz. The preset values were selected on 2026-12-31. The review's own filters, made for other ear pads, are different and were not
used.

| Preset | Reasoning |
| --- | --- |
| Music | Mild lift around 50 Hz and 2 kHz, a small dip near 230 Hz. The original parameter source was not recorded. On 2027-01-01 the owner compared it with a new curve (+2.5 dB at 3.7 kHz, slightly less bass) at the same estimated loudness and kept it |
| Games | Less rumble below 125 Hz, more from 2 to 4 kHz, the range expected to carry footsteps |
| Movies | Some weight below 63 Hz, less at 250 to 500 Hz, more at 2.5 to 3.7 kHz for dialogue |
| Voice | Less outside the speech range, more from 1 to 4 kHz |
