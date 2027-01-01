# Hardware safety

## Current boundary

The production backend reads Windows PnP metadata only. The application never opens
a HID collection, sends an output report, requests a feature report or changes system
audio. `ApplyAsync` rejects all settings. A USB match provides no authorization to
send a command. The simulator has its own model and transport.

Run the optional inventory check from the repository root with a stable USB configuration.
Use an agreed test window, leave the UI in simulator mode, and confirm the target is present
before interpreting a result. This check needs no administrator privileges, device handle,
exclusive HID access, registry edit, driver installation or browser.

```powershell
dotnet run --project tests/Luna.HardwareTests -c Release -- --inventory
```

Exit code 0 means inventory, logical session and controller checks passed. Code 77
means skipped (flag missing, non-Windows host or no matching interface). Other nonzero
codes indicate an error or a change during the scan. Output includes counts and shared
model IDs only. Redact raw PnP output, serials, device paths and identifiers from reports.

## Before implementing any device I/O

1. Identify the exact model, revision, transport, collection, usage pair, direction,
   report IDs and lengths. Verify the semantics with official specifications or reviewed
   observations supplied by the device owner. Reject ambiguous matches. No guessed
   reports, trial sequences, sweeps or fallback to another collection.
2. Document a per-model allowlist. Add offline parser tests against sanitized samples
   covering malformed, stale, unrelated, missing and out-of-range responses. Never infer
   a fresh value from silence, transport presence or a successful write alone.
3. Separate status reads from changes and require explicit opt-in for each test group.
   Coordinate one operator and exclusive access to the verified interface. Stop if another
   process owns it. Keep hardware I/O out of CI. The passive check above exercises no I/O
   against a HID handle.
4. Serialize requests. Bound time and size. Cancel on removal, suspend or session change.
   Close native handles after pending operations finish. Drop late responses and stale state.
5. Keep settings disabled until device support, safe ranges and readback are verified.
   Never raise volume automatically or apply a profile at reconnect. Keep resets, flashing,
   bootloader entry, raw packet consoles and unknown registers outside this application.

Physical unplug/replug, radio loss, simultaneous receivers and hardware sleep/resume have
not been exercised in this inventory check. Verify them in a controlled session before
claiming hardware reliability. See [device coverage](DEVICES.md).

## Operator diagnostics and test report · 2026-12-31

The flags below belong to Luna.HardwareTests. Run from the solution root using dotnet run --project tests/Luna.HardwareTests -c Release -- followed by exactly one flag.

| Flag | Scope | Result |
|---|---|---|
| --offline | Synthetic reports, mock stream, filters, response benchmark | Passed without device I/O |
| --inventory | PnP only | One candidate, four collections, LinkUnknown, 24.8 and 63.4 ms in two runs |
| --descriptors | Explicit metadata inspection | Direct open denied, Windows Raw Input capabilities available for all four |
| --audio | Explicit read of matching Windows endpoint levels | Stereo 52%, mono mic 92%, both unmuted |
| --battery-once | Exclusive operator experiment, no automatic retry | One authorized attempt ended Busy. No valid sample |

### Narrow allowlist

The battery probe is internal to diagnostics. Require fresh operator consent for a new attempt, one known GM01 Pro receiver, the application in simulator mode or closed and Hub and other clients closed. No administrator rights requested. Denial or sharing violation maps to Busy. The previous result does not identify which process or security boundary prevented access. Do not relax sharing or try another collection.

Only MI_03, revision 0100, one parent, one container, four collections and a unique 000C/0001 matching both 64-byte arrays under IDs 4B and 54 are eligible. Revalidate the exclusive handle and clear its pending input queue. The sole request uses ID 4B, family 80, battery command 27 and zero payload length with zero padding. No feature traffic or setting command. Accept one 64-byte input with the same ID, family and command, six payload bytes, marker 1 at offset 8 and percentage 0..100 at offset 9. Offsets include ID. Other bytes have unknown semantics. Do not infer charging or offline status. This is community evidence, not local readback. There is no proven nonce. Queue clearing cannot rule out every delayed response.

One operation at a time, two-second cooperative deadline, no retry, no raw logging. Synchronous OS calls may outlast cancellation. Treat every error as an unknown reading. The queue-clear refinement and final transport exchange were tested offline only after the single attempt. No extra device request was made.

### Validation and remaining work

Windows 11, SDK 11.0.101, Release x64 host. Clean build and 37 Core tests. Synthetic checks covered malformed headers, lengths, marker, percentage, ambiguous selection, wrong revision, missing output, cancellation before dispatch and after response, short reads and single submission. DSP tests covered 44.1/48/96/192 kHz, pass filters, notch, shelves, Q limits, disabled bands, overlap, preamp and independent impulse DFT. Three warm 100-plot runs with 10 active peaks and 512 samples averaged 0.47–0.63 ms per plot, 49,712 managed bytes per plot. Reuse results on unchanged input. No background polling.

No settings changed, no restoration required. The next controlled test is a fresh one-shot charge read in a Windows session with HID access, followed in separate windows by Hub comparison and a headset-off control. Never run both clients concurrently. Identify a reliable live-link discriminator before changing production support. Hotplug, multiple physical receivers, radio loss, suspend, long-run CPU, power draw, firmware differences, DSP write/readback and Hub parity remain unverified. No firmware, reset, playback, recording or volume experiments were performed.
