# Short Release measurements

## 0.4.0 against 0.3.0

Self-contained packages in the simulator on the development PC, 14 alternating pairs with `benchmarks/Startup.ps1`. The PC was not idle
(median load 35 to 39 %). The 0.3.0 package was a local build.

| Median | 0.3.0 | 0.4.0 |
| --- | --- | --- |
| Process start to ready | 707.6 ms | 717.5 ms |
| Private memory in the tray | 91.9 MiB | 84.6 MiB |
| Working set in the tray | 140.4 MiB | 133.2 MiB |

Within pairs, 0.4.0 was faster in 8 of 14 (median difference -11.8 ms, range -65 to +74), so this shows no difference in start-up.
The memory went down because all texts of the window are now set in one step. A live headset was not measured.

## 0.3.0 against 0.2.0

Same machine as below, simulator, warm cache, three alternating runs each on 2026-12-31. Medians:

| Metric | 0.2.0 | 0.3.0 |
| --- | ---: | ---: |
| Process start to ready, ms | 611.8 | 621.9 |
| Visible private bytes, MiB | 87.27 | 86.92 |
| Tray private bytes, MiB | 86.80 | 86.44 |
| Visible and tray CPU, % | 0.00 | 0.00 |
| Handles | 969 | 969 |

One 0.3.0 run showed 0.035 % CPU in the tray. The runs are in `benchmarks/results.csv`.
The portable build is precompiled, which this table does not include. See [packaging](PACKAGING.md) for that comparison.
A temporary build that opened and hid the window 500 times ended with 997 handles and a 3.9 MiB managed heap. Private bytes rose to
138 MiB at first and settled at 115 MiB. `Measure.ps1` repeats this with 100 openings. The packaged build ran for 25 minutes with 100 slower
openings: 88 MiB before them, 131 MiB after them and no change in the next ten minutes. 0.2.0 grows the same way.
The simulator does not poll a headset, so none of these figures include that work.

With the headset, 2026-12-31 and 2027-01-01: 0.2.0 used 24.4 s of CPU time in 4.75 hours, 0.012 % of all 12 logical
processors, and ended with 153 MiB private and 1696 handles. 0.3.0 used 0.006 % in the tray over
90 s, with 158 MiB private and about 1390 handles. That sample is too short for a conclusion.
Not measured yet: a cold start after a reboot and an eight-hour run with a headset.

## Before 0.2.0

Windows 11 26H2 build 26300.10251, Ryzen 5 5600, 12 logical processors, approximately 16 GiB available to the runtime. .NET SDK 11.0.101, runtime 11.0.1, WPF, framework-dependent x64 Release, no Windows App SDK. USB 35D8:0133 present with four collections. The runs used dark Russian UI, fresh probe data and a warm OS file cache. No reboot or cache flush. The main window is shown without activation. Results concern this machine and this build configuration only.

Run `./benchmarks/Measure.ps1 -Count 3`. Each process settles for 1.5 s, samples the visible window for 15 s, hides it, settles for 1.5 s and samples the tray for another 15 s. CPU is process CPU delta divided by elapsed time and logical processor count. Zero indicates no measurable increment. Memory, threads and handles are point samples at the end of each interval. Managed bytes use GC.GetTotalMemory(false).

## Observed medians, three launches per group

| Metric | Initial integrated shell | Follow-up | Difference |
| --- | ---: | ---: | ---: |
| Cold start | unmeasured | unmeasured | — |
| Process start to idle, ms | 627.8 | 518.5 | −109.3 |
| Main to Window.Show return, ms | 514.8 | 432.3 | −82.5 |
| Main to dispatcher idle after scan, ms | 524.8 | 441.4 | −83.4 |
| Discovery and logical readback, ms | 27.6 | 31.1 | +3.5 |
| Visible working set, MiB | 164.57 | 122.66 | −41.91 |
| Visible private bytes, MiB | 96.90 | 73.96 | −22.94 |
| Visible managed estimate, MiB | 10.13 | 9.64 | −0.49 |
| Visible CPU, % | 0.9194 | 0.0000 | −0.9194 pp |
| Tray CPU, % | 0.0000 | 0.0087 | +0.0087 pp |
| Tray working set, MiB | 158.82 | 122.52 | −36.30 |
| Tray private bytes, MiB | 92.23 | 72.98 | −19.25 |
| Visible threads | 23 | 20 | −3 |
| Visible handles | 1028 | 967 | −61 |
| Dispatcher input priority callback, ms | 0.184 | 0.195 | +0.011 |

Follow-up deferred tray menu creation, removed redundant state notifications and included the mode switch. Scan timing also changed from a continuation to an awaited operation. The groups were run in different sessions, with background build load and different cache conditions. Initial visible CPU spanned 0.1389–1.7694% and working set 137.91–195.23 MiB. Do not attribute differences to one optimization or extrapolate sustained load. Follow-up visible CPU ranged from 0 to 0.0087%, tray from 0 to 0.0174%. The follow-up excludes later smoke-test instrumentation, an Explorer recovery hook and a profile translation fix. Raw observations are in benchmarks/results.csv.

A later smoke run measured 66.27 ms from simulator Apply to dispatcher idle, including the intentional 60 ms delay. Simulated absence reached idle at 518.0 ms from process start in one trial. Real USB removal was not attempted. Ten hide / show cycles, synthetic suspend / resume and simulated connection loss passed. Show return is not compositor presentation. Idle and dispatcher callbacks are proxies, not end-to-end click or pixel latency.

## Provisional regression checks

On this machine investigate a median warm process-to-idle over 800 ms, passive discovery over 100 ms, visible private bytes above 120 MiB, or tray CPU above 0.1% over a five-minute idle window. These are local diagnostic thresholds, not guarantees. No five-minute or overnight soak has been certified. Before release repeat after reboot, record WPR/WPA CPU, wakeups, first frame and input traces, compare the actual portable build and inspect handle growth after 100 cycles. No Native AOT, trimming or forced garbage collection.
