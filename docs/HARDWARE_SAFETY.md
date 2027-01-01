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
