# GM01 Pro · application integration review

Historical review of the merge before 0.2.0. The desktop is no longer passive. See [current boundary](HARDWARE_SAFETY.md).

No change to Core contracts or device command permissions is needed for this merge. See [evidence](DEVICES.md) and [operator limits](HARDWARE_SAFETY.md).

## What is actually enabled

| Surface | Status |
| --- | --- |
| Luna desktop | Passive PnP discovery. One USB device can expose multiple collections. Link and battery remain unknown in this mode. |
| Simulator | Separate software session. The demo parameter and profiles cannot reach the real headset. |
| Hardware module | Includes validated report parsing, optional status reads, firmware and DSP reads, PEQ preview, local preset conversion and single-use edit sessions. No direct calls from presentation. |
| Hardware tests | Only --offline runs in CI. It exercises software fixtures and in-memory streams. Live tools and reversible operator trials remain separate. |

The hardware engineer recorded tests for firmware 1.5.3, including one physical reconnect, ten PEQ bands, preamp, microphone ENC, indicator, prompts and High/Mid gain. These are reports from the earlier operator session. This merge performed no live HID transactions. The reported 90% is historical. Headphone noise mode timed out and remains unknown. ENC is a separate microphone control.

## Review before enabling a live interface

1. Even a one-shot status query sends a HID output report. Treat it separately from passive discovery. Require an explicit policy change and a coordinated operator session. Retain the passive default and do not activate from launch, refresh, resume or hot plug.
2. Route future controls through the application host. Do not expose raw transport, container identifiers or device-specific protocol classes in Dashboard. Respect device capabilities and firmware limits. A profile import or slider move must never send a command.
3. Use one receiver-bound Gm01EditSession per deliberate change. The older Set1082HzGainAsync path does not bind a prior capture to a receiver. Keep it out of the host. On removal, suspend, mode change or shutdown cancel and invalidate the editor. A shared Windows handle is not exclusive against other tools.
4. The three-second status timeout is unsuitable for a full update. The reader can take twelve seconds plus an independent recovery interval. WithReceiverAsync checks cancellation after the callback. A cancellation can mask an already returned recovery result. Treat interruptions after submission as unknown, clear confirmed values and require fresh readback. Never retry automatically.
5. Applied and Unchanged are the only successful outcomes. Restored means the requested change failed. Uncertain is not proof of rollback. Do not enable new gain modes, onboard save, firmware changes or noise mode writes based on this handoff.
6. Before changing the desktop boundary check, test identity swaps, cancellation during recovery, timeouts, multiple receivers and stale snapshots offline. Repeat controlled physical validation only with fresh authorization.
