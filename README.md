<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/banner-dark.webp">
  <img src="docs/images/banner-light.webp" width="100%" alt="Luna 月音 for MOONDROP GM01 Pro: a pine branch over misty mountains, painted in ink">
</picture>

# Your sound. Your way.

An offline, ten-band parametric equalizer for the MOONDROP GM01 Pro (GM-01 Pro) headset.

[<picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/download-dark.png"><img src="docs/images/download-light.png" width="300" alt="Download for Windows"></picture>](https://github.com/capitalisming/Luna/releases/latest/download/LunaSetup.exe)

Free · Windows 11 · no administrator rights

[Luna](https://lunaeq.app/) · [Setup and EQ guide](https://lunaeq.app/guide/) · [Devices](https://lunaeq.app/devices/) · [Русский](README.ru.md)

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/window-dark.webp">
  <img src="docs/images/window-light.webp" width="100%" alt="The Luna window over an ink landscape that shows through softly: ten-band equalizer, connection and battery">
</picture>

</div>

## Hear the difference, keep it everywhere

MOONDROP Hub does this on a web page. Luna does it in a native Windows window, offline,
and writes the equalizer into the headset itself. Every game and every app sounds the way you chose,
even after you close Luna.

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/equalizer-dark.webp">
  <img src="docs/images/equalizer-light.webp" width="100%" alt="The curve moves from Music to Games, Movies, Voice and No EQ">
</picture>

</div>

- **Presets.** Music, games, movies and voice, one click away in the window and next to the clock.
- **Your own curve.** Ten bands. Drag a point, scroll for its width or type a value. Save it as a profile.
- **Room for every boost.** Luna lowers the overall level just enough to fit the curve.
- **Battery.** Always in view, with a notice at 20 and 10 %.
- **Microphone and headset.** Noise reduction, voice prompts, indicator light and output gain.
- **Quiet by nature.** No account, no browser, no internet connection.

Light and dark. English, Russian and Chinese.

## Will it work with my headset?

| Headset | Works? |
| --- | --- |
| **GM01 Pro with the USB receiver**, firmware 1.5.3 | Yes, everything works |
| GM01 Pro with the USB receiver, other firmware | Shows the settings, does not change them |
| GM01 Pro over USB cable or Bluetooth | No, plug in the receiver |
| GM01 Pro with a receiver that Windows shows differently | Not yet, see below |
| Other MOONDROP devices | Not yet. [See what has been studied](https://lunaeq.app/devices/) |

So far Luna has been tried on one headset. Other owners report a second kind of GM01 Pro receiver, with the same name and USB ID
but another set of interfaces. Luna does not work with it yet.

You can help without writing code: [suggest a device, confirm a firmware or report a problem](docs/COMMUNITY_TESTING.md).

## Install

1. [Download LunaSetup.exe](https://github.com/capitalisming/Luna/releases/latest/download/LunaSetup.exe) and open it.
2. Press **Install**.
3. Close MOONDROP Hub and other headset apps, plug in the receiver and turn on the headset.

Windows may say that it protected your PC, because Luna has no paid signature yet. If you downloaded it from this
page, choose **More info**, then **Run anyway**.

Update by running a newer LunaSetup.exe, your profiles stay. Remove Luna in Windows Settings under Apps.

> Luna is an independent project. It is not affiliated with or endorsed by MOONDROP.

---

<details>
<summary><b>Portable version and checksums</b></summary>

<br>

[Releases](https://github.com/capitalisming/Luna/releases) also have `Luna-0.4.0-win-x64.zip`, which needs no installation. Extract the whole folder and run
`Luna.exe`. To remove it, turn off "Start with Windows", exit Luna from the tray and delete the folder.

Each file has a published SHA-256 next to it. Compare it with yours:

```powershell
Get-FileHash .\LunaSetup.exe -Algorithm SHA256
```

Both versions keep settings and profiles in `%LOCALAPPDATA%\Luna`. Removing Luna leaves them there, delete that folder
to forget everything. .NET is included, so nothing else is downloaded.

</details>

<details>
<summary><b>How Luna protects the headset</b></summary>

<br>

- It changes something only after you click, and only on firmware it was tried on.
- It reads every change back. If the result differs, it restores the previous values.
- It notices when another program changed the equalizer and asks before replacing that.
- It never updates firmware, resets the headset or changes the Windows volume.
- Logs stay on your PC and contain no serial numbers.

2805 simulated failures, from lost frames to a receiver pulled in the middle of a write, run on every push.
What was and was not tried on a real headset is listed in [hardware safety](docs/HARDWARE_SAFETY.md).

</details>

<details>
<summary><b>Known limits</b></summary>

<br>

- One headset, one receiver and one firmware version have been tried so far. Several devices at once were tried only in the simulator.
- Presets are starting points, not measurements. [Provenance](docs/PROVENANCE.md) explains each one.
- Firmware updates, prompt volume and low output gain still need [MOONDROP Hub](docs/HUB_COMPARISON.md).
- [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) files open and save. Luna lists every line that does not fit the headset.
- The see-through window needs Windows 11 22H2 or later, x64.
- Use one Windows user session at a time.
- A native speaker has not reviewed the Chinese texts yet.

</details>

<details>
<summary><b>Build from source</b></summary>

<br>

With the .NET SDK version from [global.json](global.json):

```powershell
dotnet build Luna.sln -c Release
dotnet run --project src/Luna.App -c Release -- --simulator
```

The simulator needs no headset. More in [building](docs/BUILDING.md), [packaging](docs/PACKAGING.md),
[architecture](docs/ARCHITECTURE.md) and [contributing](CONTRIBUTING.md).

</details>

<details>
<summary><b>License and origin</b></summary>

<br>

[MIT](LICENSE). The package also contains Microsoft files under other terms, see [third-party notices](THIRD-PARTY-NOTICES.md).
</details>

<div align="center">

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/mark-dark.png">
  <img src="docs/images/mark-light.png" width="120" alt="月音">
</picture>

Something wrong? [Tell us](https://github.com/capitalisming/Luna/issues/new/choose)

</div>
