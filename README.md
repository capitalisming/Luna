<div align="center">

# Luna 月音

**The MOONDROP GM01 Pro, at home on your desktop.**

A native Windows app for the headset's own equalizer, microphone and battery.
No browser tab, no account, no internet connection.

[Install](#install) · [What it does](#what-it-does) · [Supported devices](#supported-devices) · [How it stays safe](#how-it-stays-safe) · [Русский](README.ru.md)

<img src="docs/images/hero.png" width="840" alt="Luna in the dark and light theme: a ten-band equalizer curve for the GM01 Pro, connection and battery">

</div>

Luna writes the equalizer into the headset itself. The sound stays the same in every game and app,
and nothing has to run in the background to process audio.

> Luna is an independent project. It is not affiliated with or endorsed by MOONDROP.

## What it does

<img src="docs/images/presets.gif" width="700" alt="The curve moves as presets change from Music to Games, Movies, Voice and No EQ">

- **Shape the sound by hand.** Ten bands with peak and shelf filters. Drag a point, scroll for its width, or type a value. Undo is always there.
- **Switch in one click.** Presets for music, games, movies and voice, plus your own profiles, from the window or the tray.
- **Bring your curves.** Open and save [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) files. Luna lists every line that does not fit the headset.
- **No clipping.** The preamp follows the curve, and Luna refuses a curve that would exceed full scale.
- **See the battery.** In the window, in the tray, and a notice at 20 and 10 %.
- **Set the microphone and the headset.** Noise reduction (ENC), voice prompts, indicator light and output gain.

<img src="docs/images/profiles.png" width="840" alt="Saved profiles in the window and in the tray panel">

Light and dark themes. English, Russian and Simplified Chinese.

## Supported devices

| Device | Firmware | Status |
| --- | --- | --- |
| GM01 Pro, 2.4 GHz receiver | 1.5.3 | Full control. Tried on one headset |
| GM01 Pro, 2.4 GHz receiver | other versions | View only, until someone verifies them |
| GM01 Pro, USB cable | any | Not controllable. Luna tells you to switch to the receiver |
| GM01 Pro, Bluetooth | any | Not supported, not tried |
| Other MOONDROP devices | | Not supported. [Tell us about yours](CONTRIBUTING.md) |

You need Windows 11 x64. The see-through window needs version 22H2 or later.

## Install

1. Download `Luna-0.3.0-win-x64.zip` from [Releases](https://github.com/capitalisming/Luna/releases) and extract the whole folder.
2. Plug in the receiver, turn on the headset and close other headset software.
3. Run `Luna.exe`.

It needs neither .NET nor administrator rights. The app is not signed, so SmartScreen may warn on the first
start. Compare the archive with the published SHA-256 before you allow it:

```powershell
Get-FileHash .\Luna-0.3.0-win-x64.zip -Algorithm SHA256
```

To uninstall, turn off "Start with Windows", exit Luna from the tray and delete the folder. Settings are in
`%LOCALAPPDATA%\Luna`.

## How it stays safe

Luna talks to real hardware, so it is careful by design:

- It changes something only after you click, and only on firmware it was tried on.
- It reads every change back. If the result differs, it restores the previous values.
- It notices when another program changed the equalizer and asks before replacing that.
- It never updates firmware, resets the headset or changes the Windows volume.
- It makes no network connections. Logs stay on your PC and contain no serial numbers.

2805 simulated failures, from lost frames to a receiver pulled in the middle of a write, run on every push.
What was and was not tried on a real headset is listed in [hardware safety](docs/HARDWARE_SAFETY.md).

## Known limits

- One headset and one firmware version have been tried so far.
- Presets are starting points, not measurements. [Provenance](docs/PROVENANCE.md) explains each one.
- Firmware updates, prompt volume and low output gain still need [MOONDROP Hub](docs/HUB_COMPARISON.md).
- Use one Windows user session at a time.
- A native speaker has not reviewed the Chinese texts yet.

## Build it yourself

With the .NET SDK version from [global.json](global.json):

```powershell
dotnet build Luna.sln -c Release
dotnet run --project src/Luna.App -c Release -- --simulator
```

The simulator needs no headset. More in [building](docs/BUILDING.md), [architecture](docs/ARCHITECTURE.md)
and [contributing](CONTRIBUTING.md). Found a bug or have another device? [Open an issue](https://github.com/capitalisming/Luna/issues/new/choose).

## License

[MIT](LICENSE). The package also contains Microsoft files under other terms, see [third-party notices](THIRD-PARTY-NOTICES.md).
