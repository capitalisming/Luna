# Equalizer, files, volume and hot keys

`src/Luna.Audio` depends only on Luna.Core and knows no device commands. Nothing in it writes to a headset.

## Four states of a curve

| State | Type | Meaning |
| --- | --- | --- |
| Source | `EqProfile` | What a file or the user says. Any number of filters, seven types, filters can be off |
| Draft | `CurveEditor.Current` | Side A or B, edited locally, with 64 steps of undo |
| Fitted | `EqFit.Curve` | What a device can hold, with every change listed in `Deviations` |
| Confirmed | `Sound.Eq` | Read back from the device |

Switching between A and B changes only what is shown and edited. A live comparison on the headset is not offered:
how often it may be written to, and whether a curve is stored in flash, is not known. A side is applied like any other
curve, by an explicit action through the host.

## Filter math

Peaks, shelves, low, high and band pass and notch follow the [Audio EQ Cookbook](https://www.w3.org/TR/audio-eq-cookbook/).
`tests/Luna.AudioTests` compares them with SciPy, which transforms the analog prototypes itself, in 353 curves from 8 to
384 kHz, and with 20,000 random filters. The largest error is 5.5e-8 dB, the tests allow 1e-6 dB. One step of the GM01 Pro
is 0.004 dB. To write the reference again, run `python tests/Luna.AudioTests/reference/generate.py`.

This proves the math and not the sound of a headset. Nobody has measured the response of a GM01 Pro. Not known are its
sample rate and **how it reads the Q of a shelf**:

- Equalizer APO and AutoEq mean the ordinary Q.
- The plot in Luna treats the number as the cookbook's slope S. For Q 0.7 the two differ by up to 0.5 dB at +6 dB, 1.0 dB at
  +12 dB and 1.6 dB at −18 dB. Around Q 0.5 they nearly agree.
- The clipping check covers both readings at 44.1, 48 and 96 kHz. `EqFit.Differences` reports both.

To settle it, play a sweep through the headset with one low shelf (1 kHz, +12 dB, Q 1, preamp −14 dB) and with a flat
curve at the same preamp, record both with a fixed microphone and subtract. With the ordinary Q the difference overshoots
12 dB in the bass. With the slope it never does.

`CurveMath.Headroom` finds the highest level between plotted points too, and suggests a preamp. It concerns steady tones.
Real sound can clip below 0 dB, and a device can have headroom of its own.

## Equalizer APO and AutoEq files

| Line | Read | On the GM01 Pro |
| --- | --- | --- |
| `Preamp` | Yes, several add up | −96 to 0 dB |
| `PK`, `PEQ`, `Modal` with Q | Yes | Yes |
| `LSC`, `HSC` with Q | Yes | Yes, Q up to 1 |
| `LSC x dB`, `HSC x dB`, `LS`, `HS` | Yes, as a slope | Left out |
| `LP`, `LPQ`, `HP`, `HPQ`, `BP`, `NO` | Yes | Left out |
| `OFF` | Yes, kept as switched off | Flat |
| `BW Oct`, `LS 6dB`, `LS 12dB`, `AP`, `IIR` | Listed | Left out |
| `Channel`, `Device`, `Stage`, `If` | Listed. Lines after it are still read, although they were meant for a part | |
| `Include`, `Convolution`, `VSTPlugin` | Listed, never opened | |
| `GraphicEQ`, `Copy`, `Delay`, `Eval` and others | Listed, never run | |

- Numbers do not depend on the language of Windows. A comma is a decimal mark. A frequency with exactly three decimals
  means thousands, `1.000` is 1 kHz, as in Equalizer APO.
- Nothing is clamped or turned into another filter. A filter out of range is left out and listed.
- At most 64 KiB and 500 characters per line.
- `Format(Curve)` loses nothing that the GM01 Pro can hold except flat bands. `Format(ApoDocument)` keeps every filter.

## Windows volume and hot keys

`DeviceVolume` finds the endpoints through the Windows container id of the device, never by name or default device. With
no endpoint or several it changes nothing. It listens to Windows instead of polling. `HotKeys` uses RegisterHotKey and
registers nothing until the user sets a combination. There is no keyboard hook.

## Speed

Ryzen with 12 threads, Windows 11 build 26300, .NET 11.0.1, Release, 2000 samples at high priority on 2027-01-02, while other
builds were running. Repeat with `dotnet run -c Release --project tests/Luna.AudioTests -- --bench`.

| Case | P50 | P95 |
| --- | --- | --- |
| 10 bands, 512 points | 0.33 ms | 0.37 ms |
| 10 bands, 2048 points | 0.81 ms | 1.46 ms |
| A, B and their difference, 512 points | 0.59 ms | 0.63 ms |
| Headroom over 3 rates and 2 shelf readings | 17.6 ms | 19.4 ms |
| Import of 10 filters with comparison | 0.82 ms | 0.86 ms |
| Import of 64 KiB | 2.7 ms | 3.6 ms |
