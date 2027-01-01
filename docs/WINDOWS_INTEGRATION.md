# Windows shell

A local named mutex limits ordinary launches to one process per Windows session. A named auto-reset event and thread pool wait restore the first window. A second invocation does not change the active backend. Diagnostic launches share a separate probe mutex and isolated data. Confirmed hardware writes would also require exclusive OS access across sessions.

- The native WPF frame uses PerMonitorV2 and a standard title bar. Remember normal bounds in physical pixels and clamp to the nearest work area on startup or display change. Test mixed DPI manually.
- System, light and dark use WPF Fluent ThemeMode. WM_SETTINGCHANGE and WM_THEMECHANGED refresh the palette. The dashboard uses opaque panels and system colors in high contrast. No forced acrylic, custom transparent window or dependency on a specific Mica build. Desktop effects are left to Windows and WPF.
- Closing hides by default. Minimize is standard Windows minimize. A tray click restores the same window. Right-click opens a small Luna panel with the status, presets, saved profiles, Open and Exit. It is created on first use and hides when it loses focus. TaskbarCreated triggers icon registration again. Exit tears down the timer, activation registration, tray, session, settings and log. At logoff Luna waits up to 10 seconds for a write to finish or roll back.
- Start with Windows is off by default. It writes one `Luna` value to the Run key of the current user, with `--tray`. Turning it off removes the value. The setting shows if the value points to another folder or if Windows blocked it.
- A tray notification reports 20 and 10 % battery once per discharge and can be turned off.
- WM_DEVICECHANGE coalesces bursts over 280 ms. WM_POWERBROADCAST suspend invalidates the session. Resume performs fresh discovery, without replay. The hidden window still receives broadcasts and suppresses dashboard notifications.
- The bounded log queue holds 128 records. Event codes rotate near 256 KiB and keep one previous file. Diagnostic mode adds transitions. Export copies the current file via a user-chosen save dialog. An abrupt shutdown can lose buffered records.
- Strings live in Presentation/Words.cs for both the dashboard and tray. WPF does not need WinUI PRI or .resw. Local JSON and logs use the current user's application directory. Simulator and hardware use different model IDs.

[Taskbar](https://learn.microsoft.com/windows/win32/shell/taskbar) · [Device notifications](https://learn.microsoft.com/windows/win32/devio/dbt-devnodes-changed) · [Power](https://learn.microsoft.com/windows/win32/power/pbt-apmresumeautomatic) · [DPI](https://learn.microsoft.com/windows/win32/hidpi/high-dpi-desktop-application-development-on-windows)
