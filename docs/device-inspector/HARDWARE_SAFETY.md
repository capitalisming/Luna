# Inspector hardware safety

The general [hardware rules](../HARDWARE_SAFETY.md) apply. The Inspector is stricter: it sends no report at all, not even a known query.

| It does | It does not |
| --- | --- |
| Read Plug and Play properties | Send output or feature reports, or read input reports |
| Open a HID collection **without read or write access** to get its parsed capabilities | Open a device for reading or writing |
| Read the container, state and form of audio endpoints | Activate an endpoint, read or change volume, mute or the default device, capture or play audio |
| List Bluetooth services that Windows stored | Connect, pair, scan, or read and write GATT |
| | Use vendor commands, firmware functions or other drivers |

Windows refuses reports through a handle without access rights, so this does not depend on Luna's code alone.

The tests pin every native function and COM method in the assembly, and fail if a method contains the access flags for reading or writing.
A recording platform confirms the order of operations for known, unknown and related devices. These checks were themselves tested by adding a forbidden function and an access flag to a copy. Both were caught.

Limits of this evidence: the tests show what the assembly can call. No USB traffic was recorded. Windows itself may talk to a device when a handle is opened, for example to wake it.
