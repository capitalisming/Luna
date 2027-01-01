# Luna 月音 · Desktop UI

Run the WPF application with --simulator for the Studio demonstration. Normal
startup is passive inventory with an offline Flat preview. Neither edits hardware.
The header distinguishes demo from preview and only shows fresh linked battery
readings. Device details and the mode switch live under Settings. The scenario
expander is enabled only in the UI test harness.

## Interaction

Select a point or focus the graph with Tab. Left and Right change the selected
band, Home and End jump to the first and last. Up and Down change gain by 0.1 dB.
Ctrl+Left and Ctrl+Right adjust frequency by 1 Hz. Shift multiplies the adjustment
by ten. Space bypasses a band. Wheel over the selected point adjusts Q by 0.1.
Click a value to edit, or hit Enter from the plot for frequency. Decimal point
and comma work in both languages. Enter commits, Escape cancels a field or drag.

Reset returns to Flat. Undo and redo cover up to 64 changes, including preset
changes. A drag records one entry. Save keeps one snapshot in memory. Restore
appears when that snapshot differs from the current state. Mode changes and
exit clear the snapshot. Existing local profiles store only a simulator level.
No automatic application, microphone commands or volume writes.

## Rendering

PreviewResponse adapts the unmodified Equalizer.cs from the hardware module.
The display uses ten peak filters at a nominal 48 kHz, 20 Hz–20 kHz, ±6 dB and
Q 0.1–10. These are preview limits. The line samples the cascade on a log grid
including all marker frequencies. Each dot tracks the total response. Its label
and numeric strip report its own filter gain. Dragging subtracts the response
of the remaining filters. The display range expands to fit overlapping peaks.
The Studio preset is an original demonstration, not a measurement or factory EQ.

WindowMaterial uses WindowChrome and DWM system backdrop type 3 on Windows 11
build 22621 and later. A translucent tint keeps the plot legible. The dashboard
uses solid paper on earlier builds, in high contrast or when the API fails.
Windows can suspend transparency according to desktop and accessibility settings.
The mark and compact icon variants are in Brand.xaml. Controls.xaml owns the
borderless templates, keyboard focus, switches and text editing surfaces.

## Verification

Run dotnet run --project tests/Luna.UITests -c Release on Windows. Set
LUNA_UI_CAPTURE=1 for offscreen control PNGs and multi-size ICO verification.
The app's --simulator --smoke run exercises suspend/resume and ten tray restores.
Use a fresh working directory for each smoke run. RenderTargetBitmap excludes
DWM materials. Check the actual desktop window to assess the glass.

Reviewed both themes at 150% desktop scaling (1590 × 930 physical pixels),
plus compact 640 × 470 WPF layout, English and Russian. Compared with the supplied
reference and corrected dropdown overlap, tooltip obstruction, background contrast
and narrow toolbar spacing. Multi-monitor transitions, screen reader narration,
real high contrast and hardware response remain unverified.

For shell integration, Dashboard.CreateTrayPanel(open, exit) returns the optional
tray surface. RefreshTrayPanel updates it while the window is hidden. The existing
shell menu remains active.
