# Hardware safety

## Current boundary

Since 0.2.0 the desktop uses `LiveBackend`. On launch, refresh, resume and USB changes it
sends the allowlisted queries as HID output reports: link, battery, firmware, EQ, ENC,
indicator, prompts and gain. While connected it repeats the link and battery queries every
8 seconds, or every 25 seconds when the window is hidden, plus one setting that could not be
read before. Other settings changed by another program appear after a manual refresh. It never changes system audio.

A write needs an explicit user action, firmware 1.5.3 and a confirmed snapshot of the same
receiver. ENC, indicator, prompts and gain are re-read first and must be unchanged. The EQ is
read again when the preset list opens, and before a write if the last reading is older than 5 seconds,
which can add 1 to 2 seconds. If another program changed it, nothing is written: Luna says so and
replaces that curve only after Apply. The headset has no lock, so a change made within those 5 seconds
is caught only if it touches the preamp. Otherwise all ten bands are overwritten.
A lowered preamp is read back before any band is written. EQ writes also need enough preamp headroom: the peak of the whole response
may not exceed 0 dB at 44.1, 48 or 96 kHz, with a shelf's Q read either as slope or as Q. The headset
can lose a frame without telling, so while bands change the preamp stays low enough for any mix of old
and new ones. It rises only after all ten were read back, about a second later, and stays low if the
outcome is uncertain.
The readback after a restore skips late replies to earlier queries. If sleep or sign-out interrupts a write, Luna first
finishes or rolls back, for up to 10 seconds, and reports an incomplete result. Every write is read back and
rolled back on a mismatch. Nothing is retried, replayed on reconnect or saved to flash.

Desktop trial on 2026-12-31, one GM01 Pro, firmware 1.5.3, with the owner's consent for each
change: full read, indicator off (confirmed by readback and by the owner), 2299 Hz band from 0
to -1 dB and back. A separate --dsp-read then returned the original flat curve. That read made
Luna report Busy, and it reconnected by itself.

Later the same day the Games preset (ten bands, preamp -5.098 dB) was applied and the flat curve
restored during music, both confirmed by readback. The owner heard a change. The estimated level
also differs by about 4 dB, so this does not prove that each band acts as drawn. Not exercised
by these trials: ENC, prompts, gain, rollback, receiver removal and sleep.

Timing trial, same day and unit. A query takes about 0.1 s to answer whatever the pause before it.
Sending several queries before reading the replies lost and reordered them, then EQ queries timed
out until the owner restarted the headset and the receiver. Keep exactly one query outstanding.
Eight curve writes between Games and flat with 60, 40 and 25 ms between frames read back exactly.
One full read each with 60, 30, 15, 5 and 0 ms between sequential queries matched, repeated once.
Luna waits 15 ms. At 25 ms the eleven frames took about 0.35 s. The final code then switched Games and flat four times:
the last frame left after 0.57 to 0.75 s and the readback finished after 2.0 to 2.2 s. After the restart the headset still held the preset's
band frequencies although Luna sends no save command, so the EQ survived a power cycle once.

Read-only trial of 0.3.0 on 2027-01-01, same unit, with the owner's consent. Firmware, ENC, all ten bands and the
preamp were identical before and after it. Times are from Luna's log.

| Event | Result |
| --- | --- |
| First connection | 2.9 s after the start |
| Receiver removed for about 30 s | Noticed at once, connected 2.8 s after Windows saw it again |
| Headset switched off and on | Link loss noticed, connected again by itself after 30 s |
| Cable to the same PC beside the receiver | The headset left the radio link. After the cable was removed the link came back, but the first read returned no EQ. A later check read it |
| Windows sleep (S3) for 50 s with Luna in the tray | Connected 2.8 s after waking |

Since then Luna names the cable as the reason. The owner confirmed that on the same day: started with cable and receiver
connected, Luna said so after 0.6 s and connected 5.5 s after the cable was gone. Luna also repeats an incomplete read
sooner now. That has only been tested in software, because this time the first read was complete.

EQ persistence trial of 0.3.0 on 2027-01-01, same unit, with the owner's consent. The owner applied Games in the window,
then switched the headset off and on three times within a minute. Luna reconnected by itself each time and showed Games,
which needs an exact match of all ten bands and the preamp. The original curve then came back from a file. A separate
read matched the one before the trial exactly. Luna sends no save command, so the headset keeps the curve by itself.
Not tried: a long time without power and an empty battery.

Control trial of 0.3.0 on 2027-01-01, same unit, with the owner's consent. In the window the owner switched ENC and voice
prompts on and off, and the gain from High to Mid and back with the headphones off the head. Luna moves a control only
after readback, and the owner reported that each one moved. A separate read before and after the trial gave the same ENC,
indicator, prompts, gain, EQ and preamp. Neither the effect of ENC on a recording nor the level difference between the
gains was measured.

Trial of 0.4.0 on 2027-01-02, same unit, firmware 1.5.3, with the owner's consent. A test program used the same DeviceManager and
session as the app. It read everything in 2.7 s, set the 31 Hz band from 0 to -0.5 dB in 2.4 s and restored the flat curve in 2.4 s,
both confirmed by readback. A new connection then read every setting as before. The packaged window connected three times and came back
after a simulated sleep message, reading only. Not tried: two receivers, unplugging during use, real sleep, and the other settings.

The same trial was repeated that evening after the handling of cancelled changes and replaced units was corrected: the change took
2.3 s, the way back 2.1 s, and a new connection read every setting as before. The packaged window connected three times out of three.

Interrupted write of 0.3.0 on 2027-01-01, same unit, with the owner's consent, tried once. The receiver was removed right
after Games was chosen. Luna reported an unknown result 42 ms after Windows lost the receiver. It kept that message and
repeated nothing while the receiver was back for 22 s and removed again. After Refresh the headset held the complete
Games curve, so the removal probably fell into the readback. The original curve was then applied from a file, and a
separate read matched it, ENC, indicator, prompts and gain exactly. A curve that is only half written has not been seen
on hardware. Those cases and the rollback are covered by the simulated faults only.

Use one Windows user session at a time. With fast user switching two copies of Luna can run in two
sessions, and nothing serializes their queries.

`MoondropBackend` stays passive: PnP metadata only, `ApplyAsync` rejects all settings.
`--simulator` never opens the hardware backend.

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

This inventory check does not exercise unplugging, radio loss or sleep. One session covered them once, see the
read-only trial above. Two receivers at the same time have only been simulated. Each operation opens the receiver it was made for by its USB interface and never falls back to another one. See [device coverage](DEVICES.md).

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

[Win32 errors](https://learn.microsoft.com/windows/win32/debug/system-error-codes--0-499-) distinguish permission denial (5) from sharing violation (32). The harness was access restricted. In desktop PowerShell the exclusive mode conflicted with an existing open. These measurements do not identify its owner. No evidence required blaming Hub, closing other processes forcibly, elevating permissions or changing drivers. The selected collection was correct. A normal [shared open](https://learn.microsoft.com/windows/win32/api/fileapi/nf-fileapi-createfilew) succeeded with asynchronous I/O. Error 5 is reported as Denied. Error 32 remains Busy.

### Operational boundary

One authorized operator, one receiver, Hub and other configuration tools closed. Shared read/write access is necessary because even a query uses an output report. Check a unique matching layout, container and USB parent, then revalidate the opened handle. A Windows session semaphore per receiver serializes Luna clients, also inside one process. A lone receiver also takes the name used by 0.3.0. They cannot exclude independent third-party clients. Flush pending input on this handle before the operation. Check report ID, operation, command, length, index and value ranges. No transaction nonce is known. A delayed identical reply cannot be excluded completely. Abort malformed or unrelated replies without resending. Each query has a two-second deadline and the operation has twelve seconds. Synchronous OS calls may outlast cancellation. Dispose the stream and handle on every exit. The desktop polls link and battery as described above.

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
