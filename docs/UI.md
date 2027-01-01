# Luna dashboard

WPF on the UI dispatcher. Dashboard reads IDashboardHost.State on Changed and detaches
on Unloaded. No new dependencies, persistence, hardware calls or timers. Inventory
shows receiver detection separately from radio link. Stale and unknown readings hide
the battery. The simulator badge stays visible across tabs.

## Presentation

Brand.xaml contains a hand-traced 月音 master and an optically adjusted compact mark.
Use Ink for the mark, Paper for the solid background, Muted for technical annotations,
Edge for separators and Accent for focus and selection. High contrast uses system
brushes. The host owns the system theme. Segoe UI Variable at 14 DIP and Consolas
for values. Static transitions respect reduced motion. The graph scales with the
viewport and the parameter strip wraps at minimum width.

## Interaction

In the simulator, drag a marker or select its number. The axes use log frequency
20–20000 Hz and linear gain ±6 dB. These are demonstration bounds only. Arrows
adjust 1 Hz or 0.1 dB, Shift multiplies by ten. Wheel over the selected marker
changes Q by 0.1. Enter commits a field, Escape cancels a field or drag. Both
decimal separators work. Ctrl+Z, Ctrl+Y and Ctrl+Shift+Z operate on up to 64
changes. A drag records one entry. Reset and restore are reversible. Keep draft
replaces a single in-memory snapshot. Leaving simulation clears it and history.
The dotted line is the zero reference. Markers represent draft parameters only.

Simulator controls expand below the editor. Apply and saved profiles affect only
the test level. No EQ applies automatically. Profile replacement and deletion
require confirmation. Settings retain language, appearance, tray and log controls.

## Integration requests for the application host

- Keep v1 clients working with optional immutable EQ capabilities, normalized bands,
  preamp, preset and response samples in Core. Expose preview through IDashboardHost
  backed by the hardware equalizer. Presentation must never reference the adapter.
  Provide cancellable explicit apply with readback and independent microphone,
  volume and charging capabilities. No synthetic response, audio controls, automatic
  profile changes or hardware writes are enabled in this revision.
- Have the shell create one Dashboard.CreateTrayPanel(open, exit) and call
  RefreshTrayPanel before showing and on hidden-window status changes. The shell
  still owns positioning, dismissal, DPI, lifecycle and taskbar recovery. The
  existing menu remains in use until wired. Use Presentation/MoonSound.ico for
  the executable and TrayDark.ico (white) or TrayLight.ico (black) per taskbar.
- For Windows 11 build 22621+ evaluate DWMWA_SYSTEMBACKDROP_TYPE in the HWND owner.
  MAINWINDOW gives Mica, TRANSIENTWINDOW gives Desktop Acrylic for flyouts.
  See https://learn.microsoft.com/windows/win32/api/dwmapi/ne-dwmapi-dwm_systembackdrop_type
  Agree on a host flag for actual backdrop availability before making Paper translucent.
  Use solid fallback for unsupported systems, disabled effects and high contrast.
  No live blur or intensity slider is claimed here.

## Verification

Run dotnet run --project tests/Luna.UITests -c Release on Windows. With LUNA_UI_CAPTURE=1
the test also exports PNGs and validates 11 ICO sizes from 16 to 256 in the test
binary directory. Without it, captures stay in memory. Use a clean working directory
for the shell smoke run with --simulator --smoke.

Release checks cover drafts, snapshot/undo, invalid input, stale data, tray callbacks,
profiles and settings. Simulator smoke exercises suspend/resume and ten window
restores. Observed WPF bitmap renders in one run took 7.9 ms (RU light, 885×662)
and 10 ms (EN dark, 1106×828). These are single software captures, not frame rates.
640×470 window checked with scrolling. 125% and 200% bitmap output scales do not
verify real monitor DPI changes. Manual pointer capture, assistive technology,
high contrast, tray placement and desktop background transitions remain unverified.
