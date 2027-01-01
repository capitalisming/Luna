# Luna and MOONDROP Hub for the GM01 Pro

Compiled on 2026-12-31. The Luna column describes the current source. "Verified" means tried on one
GM01 Pro with firmware 1.5.3. The Hub column comes from public third-party notes and reviews, listed
below. Hub was not run against the headset for this table, and it may have changed since.

| Feature | Luna | MOONDROP Hub (web) |
| --- | --- | --- |
| Runs as | Native Windows 11 app, offline | Web page in a Chromium browser with WebHID [1, 2] |
| Account | None | A reviewer met an account requirement in the mobile app [3]. Not established for the web page |
| Connection | 2.4 GHz receiver. The USB cable was tried and exposes no usable control channel | 2.4 GHz receiver [1] |
| Ten-band EQ: peak and shelves | Yes, verified | Yes [1] |
| Low-pass, high-pass and bypass filters | No | Not established |
| Presets | Music, Games, Movies, Voice and own profiles, applied when picked. Two verified | Own and gaming curves, written as a custom EQ [1] |
| Preamp | Automatic with 1 dB margin, or typed by hand | Computed by the app, not editable [1] |
| Clipping check | Refuses a curve whose peak exceeds 0 dB | Not established |
| Read back after a write | Yes, restores the old curve on a mismatch | Reads everything back [1]. Restoring is not mentioned |
| Curve files | Own format and Equalizer APO | Not established |
| Changes made by another program | Noticed before a write, replaced only after Apply. See [hardware safety](HARDWARE_SAFETY.md) | Not established |
| Save command after an EQ change | Not sent | Sent [1] |
| Output gain | High and Mid. Verified by a test tool, not from the app | High, Mid, Low [1] |
| Microphone noise reduction (ENC) | On and off. Verified by a test tool, not from the app | On and off [1] |
| Indicator light | On and off, verified | On and off [1] |
| Voice prompts | On and off. Verified by a test tool, not from the app | On, volume, selection [1] |
| Noise cancelling and transparency | No. The headset did not answer this query | Panel exists for the family, depends on product and firmware [1] |
| Battery | Yes, verified, probably in steps of 10% | Yes [1, 2] |
| Firmware update | No, by design | Not established for the web page. A reviewer updated over Bluetooth [3] |
| Tray | Battery, presets and profiles | No, it is a web page |
| Simulator | Yes, for development | No |
| Languages | English, Russian, Chinese | Not established |

Luna does not replace Hub for firmware updates, prompt volume and selection, or low output gain.

## Sources

1. [eqcaps notes](https://github.com/potatosalad775/eqcaps/blob/7807ea42f5c0694639cf58c7ee52a452cc173479/docs/plans/moondrop.md)
   and [GM01 Pro profile](https://github.com/potatosalad775/eqcaps/blob/7807ea42f5c0694639cf58c7ee52a452cc173479/data/profiles/moondrop/moondrop-gm01-pro.json),
   describing the web app 1.8.0. The profile is marked as a draft.
2. [moondrop-webhid-fix](https://github.com/Rastafaustian/moondrop-webhid-fix), a community browser extension.
3. [Pragmatic Audio review](https://www.pragmaticaudio.com/reviews/2026/09/moondrop-gm01-pro/), firmware 1.4.9 and 1.5.1.

MOONDROP is a trademark of its owner. Luna is independent and not endorsed by MOONDROP.
