# Device contract v2

Luna.Core is authoritative: Devices.cs, DeviceRegistry.cs, DeviceManager.cs, Contracts.cs and Sound.cs. The composition root supplies one DeviceRegistry to DeviceManager, which gives every device its own DeviceController. A new model is a new backend with an entry in MoondropDevices. Do not put raw packet APIs in the host.

| Type | Contract |
| --- | --- |
| DeviceIdentity | ModelId names the model. InstanceId is unique among attached devices and valid until the device leaves. StableKey recognizes the unit after a restart, for its own settings only. It is a digest, can depend on the USB port and is null if it would be ambiguous. Count is the number of matching Windows collections. VID and PID identify neither a unit nor a connection. No serial number. |
| DeviceSessionId, DeviceTarget | A session number is new for every opened connection. A target is InstanceId plus session. DeviceState.Target is null without a connection. |
| DeviceModel, DeviceAdapter, DeviceRegistry | Immutable list of models with their backends. A device claimed by two models is given to neither. A backend that fails, or reports a foreign ModelId, affects only its own devices. |
| DeviceManager | Any thread. RefreshAsync(false) never touches a device that works, is being connected, is written to or shows a failed change. RefreshAsync() also reads the active device again, unless it is being written to. Select never cancels or redirects work. A removed device is disposed after its write has ended. |
| ManagedDevice | SubmitAsync refuses a change without a target, for another device or for an earlier connection with Fault.Invalid, before anything is sent. After removal it gives Fault.Removed and CheckAsync does nothing. |
| IDeviceInspector, UnknownDevice | Passive description of devices that no adapter claims. There is no way to open one. |
| EqualizerLimits | What the equalizer of a model can hold. TenBand is the GM01 Pro and the format of saved curves. |
| IDeviceBackend | DiscoverAsync returns a bounded-by-OS list. OpenAsync validates one identity and returns a session. Implementations must cope with removal between calls. |
| IDeviceSession | Serialized ReadAsync and ApplyAsync return a typed Reading. Cooperatively observe the cancellation token between native calls. DisposeAsync releases all session resources. No reuse after disposal. |
| DeviceCapabilities | One Support per feature, reported by the session with every reading. Unknown means unconfirmed. Unsupported means the model lacks it. Supported is readable, and writable if the feature has a command. ReadOnly has no verified write. Restricted is readable, but writes are not verified for this firmware. Unavailable did not answer this time. Only Supported allows a change. |
| Reading | Linked is true, false or unknown. BatteryPercent and DemoLevel are nullable integers from 0 through 100. Invalid ranges and unsolicited values fail validation. |
| DeviceState | Immutable snapshot. Only Connected, linked, non-stale Confirmed may be shown as current. Pending is a separate request. LastUpdatedAt timestamps accepted observations in UTC. |
| SetDemoLevel | Simulation only, explicit user action. Controller blocks such writes to hardware even if a backend mistakenly advertises support. No volume semantics. |
| IDashboardHost | UI thread facade. Read current snapshot after Changed. No settings are replayed. Devices lists everything attached, SelectDeviceAsync changes the active one. SubmitAsync needs Change.Target from the State that was on screen when the user acted. Take it before any dialog. VerifyCurveAsync reads the EQ again if it is older than 5 seconds. CurveChanged says that another program changed it. SubmitAsync throws Fault.Changed without writing if that is found only then. |
| ISoundSession | ReadCurveAsync reads only the EQ again and keeps the confirmed Sound instance if it is equal. CheckLinkAsync keeps the confirmed Sound instance unless a reading changed, and then carries over the other values. DesktopHost moves a waiting change to the newer instance only if the setting it changes is the same. SubmitAsync takes one Change built from that instance and returns that Sound with only the changed setting replaced, after reading that setting back. Restored or Uncertain ends the session until a refresh. |
| LocalStore | One process writer. Serialize load and save with a semaphore. No hardware state restoration. Reject future schemas for writing. Schema 3 adds the saved EQ curves, schema 4 the settings of single devices and the chosen one. The first save after an update reads the new file back, keeps the old one as `luna.json.v1`, `.v2` or `.v3` and only then replaces it. Damaged files and files with unreadable curves are kept as `.damaged`. |
| EqualizerApo | Preamp, PK, LSC and HSC with Q, up to ten filters. Nothing is clamped. A line that does not fit is returned in Skipped. |

## State transitions

- Initial Disconnected → Discovering. Refresh with known identity → Reconnecting. Both enter Connecting only with one candidate. None → Disconnected. A controller alone with several candidates → Unavailable / Multiple. DeviceManager never gives it more than one.
- Connecting → Connected on linked and valid readback. Unknown link → Unavailable / LinkUnknown. False → Unavailable / LinkLost. Busy → Unavailable. Missing → Disconnected / Removed.
- Write keeps the prior snapshot with Pending until matching readback. Failure clears Pending, invalidates data and requires refresh. Invalid command, unsupported and concurrent attempts throw DeviceException before submission.
- Any active state → Suspended on sleep. Resume → Discovering. Disposal cancels pending work and ends in Disconnected. Later calls throw ObjectDisposedException.
- A replacement cancels its predecessor. A single asynchronous lane owns the session. Only the current request may publish a completion. Concurrent writes fail fast. There is no slider queue. State notifications can be coalesced by the UI and originate on worker threads.
- Deadline is three seconds per scan or write after entering the lane. Cancellation is cooperative. A blocked native call cannot be forcibly interrupted. External cancellation propagates to the caller. Superseded results are discarded. Timeout, malformed input and backend failure appear as typed faults. Sessions are disposed before re-opening.

Simulator defaults to 76% and level 40. Scenarios cover absence, low and full battery, slow response, timeout, failed reads and writes, unsupported features, simulated detachment and lost link. Select Normal to recover. Profiles are keyed by model and selected manually.
