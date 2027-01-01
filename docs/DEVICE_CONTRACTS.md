# Device contract v1

Luna.Core/Contracts.cs is authoritative. The composition root supplies one backend to DeviceController. New models must be matched inside hardware discovery or supplied by a new backend. Do not put raw packet APIs in the host.

| Type | Contract |
| --- | --- |
| DeviceIdentity | ModelId groups compatible profiles. InstanceId is an ephemeral connection identity. Count is the number of matching Windows collections. No serial number. |
| IDeviceBackend | DiscoverAsync returns a bounded-by-OS list. OpenAsync validates one identity and returns a session. Implementations must cope with removal between calls. |
| IDeviceSession | Serialized ReadAsync and ApplyAsync return a typed Reading. Cooperatively observe the cancellation token between native calls. DisposeAsync releases all session resources. No reuse after disposal. |
| DeviceCapabilities | Unknown means unconfirmed. Unsupported means explicitly unavailable. Supported alone does not supply a value. |
| Reading | Linked is true, false or unknown. BatteryPercent and DemoLevel are nullable integers from 0 through 100. Invalid ranges and unsolicited values fail validation. |
| DeviceState | Immutable snapshot. Only Connected, linked, non-stale Confirmed may be shown as current. Pending is a separate request. LastUpdatedAt timestamps accepted observations in UTC. |
| SetDemoLevel | Simulation only, explicit user action. Controller blocks physical writes even if a backend mistakenly advertises support. No volume semantics. |
| IDashboardHost | UI thread facade. Read current snapshot after Changed. No settings are replayed. VerifyCurveAsync reads the EQ again if it is older than 5 seconds. CurveChanged says that another program changed it. SubmitAsync throws Fault.Changed without writing if that is found only then. |
| ISoundSession | ReadCurveAsync reads only the EQ again and keeps the confirmed Sound instance if it is equal. CheckLinkAsync keeps the confirmed Sound instance unless a reading changed, and then carries over the other values. DesktopHost moves a waiting change to the newer instance only if the setting it changes is the same. SubmitAsync takes one Change built from that instance and returns that Sound with only the changed setting replaced, after reading that setting back. Restored or Uncertain ends the session until a refresh. |
| LocalStore | One process writer. Serialize load and save with a semaphore. No hardware state restoration. Reject future schemas for writing. Schema 3 adds the saved EQ curves. The first save after an update keeps the old file as `luna.json.v1` or `.v2`. Damaged files and files with unreadable curves are kept as `.damaged`. |
| EqualizerApo | Preamp, PK, LSC and HSC with Q, up to ten filters. Nothing is clamped. A line that does not fit is returned in Skipped. |

## State transitions

- Initial Disconnected → Discovering. Refresh with known identity → Reconnecting. Both enter Connecting only with one candidate. None → Disconnected. Multiple → Unavailable / Multiple.
- Connecting → Connected on linked and valid readback. Unknown link → Unavailable / LinkUnknown. False → Unavailable / LinkLost. Busy → Unavailable. Missing → Disconnected / Removed.
- Write keeps the prior snapshot with Pending until matching readback. Failure clears Pending, invalidates data and requires refresh. Invalid command, unsupported and concurrent attempts throw DeviceException before submission.
- Any active state → Suspended on sleep. Resume → Discovering. Disposal cancels pending work and ends in Disconnected. Later calls throw ObjectDisposedException.
- A replacement cancels its predecessor. A single asynchronous lane owns the session. Only the current request may publish a completion. Concurrent writes fail fast. There is no slider queue. State notifications can be coalesced by the UI and originate on worker threads.
- Deadline is three seconds per scan or write after entering the lane. Cancellation is cooperative. A blocked native call cannot be forcibly interrupted. External cancellation propagates to the caller. Superseded results are discarded. Timeout, malformed input and backend failure appear as typed faults. Sessions are disposed before re-opening.

Simulator defaults to 76% and level 40. Scenarios cover absence, low and full battery, slow response, timeout, failed reads and writes, unsupported features, simulated detachment and lost link. Select Normal to recover. Profiles are keyed by model and selected manually.
