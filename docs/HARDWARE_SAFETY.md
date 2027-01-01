# Hardware safety

## Current boundary

The default backend reads Windows PnP metadata only. The default app composition never opens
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
   Coordinate one operator and a single control client with shared OS access. Stop if another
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

## Shared HID access and experiments · 2026-12-31

### Resolving Busy

The same --access executable examined the same MI_03 Col03 collection on Windows. Each open is scoped to one iteration and closed before the next. The original File.OpenHandle call was repeated independently of CreateFileW. The probe performs no report I/O.

| Open mode | AppContainer token 1 | Ordinary desktop token 0 |
|---|---:|---:|
| Metadata only, shared, first and last | 5 | 0 |
| Read, shared | 5 | 0 |
| Read, exclusive | 5 | 32 |
| Duplex, exclusive | 5 | 32 |
| Duplex, shared, asynchronous and synchronous | 5 | 0 |
| Original .NET exclusive open, HRESULT | 0x80070005 | 0x80070020 |

[Win32 errors](https://learn.microsoft.com/windows/win32/debug/system-error-codes--0-499-) distinguish permission denial (5) from sharing violation (32). The harness was access restricted. In desktop PowerShell the exclusive mode conflicted with an existing open. These measurements do not identify its owner. No evidence required blaming Hub, closing other processes forcibly, elevating permissions or changing drivers. The selected collection was correct. A normal [shared open](https://learn.microsoft.com/windows/win32/api/fileapi/nf-fileapi-createfilew) succeeded with asynchronous I/O. The v1 fault enum has no permission-denied member, so error 5 becomes Read with the numeric code available in diagnostics. Error 32 remains Busy.

### Operational boundary

One authorized operator, one receiver, Hub and other configuration tools closed. Shared read/write access is necessary because even a query uses an output report. Check a unique matching layout, container and USB parent, then revalidate the opened handle. A process gate and Windows session semaphore serialize Luna clients. They cannot exclude independent third-party clients. Flush pending input on this handle before the operation. Check report ID, operation, command, length, index and value ranges. No transaction nonce is known. A delayed identical reply cannot be excluded completely. Abort malformed or unrelated replies without resending. Each query has a two-second deadline and the operation has twelve seconds. Synchronous OS calls may outlast cancellation. Dispose the stream and handle on every exit. No automatic polling.

Run the hardware test DLL in standard desktop PowerShell. Do not use admin rights. Only --offline belongs in automated testing. The following are separate operator actions.

| Flag | Scope |
|---|---|
| --access | Open/close matrix with raw error codes, no reports |
| --inventory / --descriptors / --audio | Passive PnP / parsed capabilities / endpoint scalar and mute read |
| --link / --battery-once / --status | Radio / one battery read gated by radio / opt-in DeviceController |
| --firmware / --enc | Version / dual microphone noise reduction flag |
| --dsp-read | Link, ten bands, preamp and final link check |
| --reconnect | Compare snapshots across actual removal and insertion using the same controller. Stop audio first. Follow UNPLUG and REINSERT. The test needs a stable absence, then waits ten seconds for link recovery. |
| --trial-1082 | Separate, interactive, one-time consent required. Already completed on the reference unit. Never include in unattended tests. |

### Controlled EQ experiment

The operator approved exactly one temporary cut with rollback. Full flat profile checked before the change. At 1082 Hz, index 5, gain went from 0 to −1 dB. A separate read returned an exact match. After writing 0 dB back, all ten bands and preamp equalled the original. A subsequent independent full read also matched. No save, reset, slot selection, firmware update, system volume change, microphone recording or playback initiated. This proves parameter readback, not acoustic response, durability or safety across all firmware.

The trial restores on the original open handle in a finally block with its own deadline. A disconnected receiver, closed process or power loss can interrupt rollback. Never reacquire a different device to restore. If restoration is uncertain, stop playback, read settings again and compare against the original. Do not replay writes automatically. The interactive trial is separate from the host API, which intentionally retains a user-requested setting upon success. Any post-write error leaves state uncertain until another read.

### Physical reconnect check (one successful cycle)

The operator ran --reconnect on the reference GM01 Pro. Before removal the controller reported Connected, no fault, fresh data and 90% battery. With the dongle unplugged the same controller entered Disconnected and cleared the confirmed reading. After reinsertion, USB detection and a fixed ten-second wait, the controller again reported Connected, no fault, fresh data and 90% battery. All ten bands and preamp matched the pre-removal snapshot exactly.

This read-only check used an explicit refresh in the test harness. The wait is not a measurement of recovery latency. Automatic UI recovery, repeated cycles and persistence of a modified EQ remain unverified.

### Extended operator cycle, firmware 1.5.3

Only after the operator approved the test and confirmed CHECK, the profile trial used the original flat ten-band EQ, Q 179/256 and zero preamp as a precondition. All bands were cut by 0.5 or 1 dB, with low and high shelves at the edges. The sixth center was changed from 1082 Hz to 1100 Hz with Q 0.75. Preamp was lowered to -2 dB first. All ten parameter sets and preamp matched the temporary target. Reverse-order rollback restored the baseline. ENC and LED each changed and were independently restored. A final independent read confirmed flat EQ. The operator ran the cycle once. Do not repeat it under the earlier consent.

Only an explicit operator window permits live tests. --controls is read-only and may time out on Noise. --profile-tests is offline. --profile-trial and --output-trial are interactive diagnostics requiring separate approval, stopped playback and calls, simulator or closed UI, closed Hub and a stable USB connection. Remove headphones for output tests. No persistence commands. Never include live tests in automation. On any unconfirmed rollback, stop and check manually. Do not reconnect and replay automatically.

### Output trial on firmware 1.5.3

The separately authorized OUTPUT cycle passed. Disabling prompts returned the expected value. Restoration and an independent read confirmed enabled, level 100, voice 0. The gain selector returned Mid after changing from High. Restoration and an independent read confirmed High. The run did not issue a persistent save. Do not repeat under this approval. Noise mode queries timed out in repeated independent reads, so the control remains unavailable for writes.

### Verification and limitations

Offline tests exercise malformed headers, ID, lengths, invalid percentages, index mismatch, link loss, cancellation, quantization, unchanged and stale profiles, wrong firmware, a failed verification followed by rollback and readback after explicit changes. Neither simulated tests nor a successful build establish physical compatibility. No overnight test, multiple-dongle test, sleep/resume, acoustic measurement, disabled-link control or flash endurance test was conducted.
