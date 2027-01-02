# Test report

2027-01-02, Windows 11 build 26300, .NET SDK 11.0.101, branch `feature/device-inspector` on base `5b21c35`.

| Check | Command | Result |
| --- | --- | --- |
| Build, warnings are errors | `dotnet build tests/Luna.InspectionTests -c Release` | Passed, 0 warnings |
| Format | `dotnet format <project> --verify-no-changes` for both projects | Passed |
| Offline tests on synthetic data | `dotnet run --project tests/Luna.InspectionTests -c Release` | 28 of 28 passed |
| One attached GM01 Pro | `dotnet run --project tests/Luna.InspectionTests -c Release -- --inspect` | Completed 5 of 5 times: 194 ms, then 13 to 16 ms. Discovery 155 ms. Identified as supported, schema passed |

The offline tests cover IDs, parsed HID capabilities, discovery, the control layout, the device list for the core, identical and unknown devices, missing data, failures, timeouts, removal, cancellation,
parallel starts, both export formats, the schema, saving, privacy and the absence of device writes.

The run read one receiver passively. Its four collections match [the known layout](../DEVICES.md). The [example report](examples/gm01-pro.example.md)
was read through and holds no names, paths, serial numbers or instance IDs.

## A defect found beside the Inspector

The offline GM01 Pro checks failed in 3 of 5 runs with `Quick switch: writes only 23 ms apart`. `Task.Delay` can end early:
in 300 delays of 27 ms the shortest took 24.4 ms, and of 30 ms 27.7 ms. Curve writes now wait until 25 ms have really passed.
The same check then passed 6 of 6 times. The pause can only become longer. It was not tried on a headset.

## Do the tests notice a mistake?

Seven deliberate mistakes were made in copies of the code.

| Mistake | Noticed by |
| --- | --- |
| Export the local device name | Privacy, unknown device and schema tests |
| Export unlisted service UUIDs | Privacy, Bluetooth, schema and content tests |
| Open the HID collection for reading and writing | Native surface test |
| Add `HidD_SetFeature` | Native surface test |
| Recognise a device by its node number alone | Identical device test |
| Add a property to an export record | The compiler. The key and schema tests are behind it |
| Report `Completed` if the guard stops a report during an inspection | **Nothing.** The guard is tested directly, but the projection gives no way to trigger it from an inspection |

## Not tested

- Bluetooth code in `WindowsPlatform` against real devices. The offline tests replace this class.
- The GM01 Pro headset on a cable, a receiver with another layout, and the longer curve pause on a headset.
- Unplugging during an inspection, sleep, docks, two receivers.
- Time and memory use.
- Any MOONDROP product other than GM01 Pro.
- The schema with a second validator. The tests use a small validator of their own.
