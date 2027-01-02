# Luna 月音 · Desktop UI

Run the WPF application with --simulator for the Studio demonstration. It never
edits hardware. Normal startup reads the headset and shows its confirmed curve.
Without a readable curve the page explains why instead of showing a preview. The
header marks the demo and only shows fresh linked battery readings. Device details live under Settings. Only --simulator starts the simulator. The scenario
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
appears when that snapshot differs from the current state. Exit clears the snapshot. Demo profiles store only a simulator level.
No automatic application or volume writes.

On the device, picking a preset from the open list applies it at once. The wheel and arrow keys on
the closed list only stage a draft, and so does a preset that would be more than 6 dB louder.
Apply sends the whole draft and shows the confirmed result. An equal
readback or a short link loss keeps the draft, a different device curve replaces it.
Auto keeps the preamp 1 dB below the highest peak of the curve (less for tiny boosts). It is on
for presets and Reset, and for a loaded curve whose preamp already matches. Typing a preamp turns
it off. During a drag the plot shifts only after release. A hint shows how many dB louder the
draft is than the current curve: K-weighted pink noise, an estimate, not a measurement. Switches show the confirmed value
until a readback changes it. High gain asks for confirmation. Profiles keep the
user's own curves under a name. They follow the presets in the list and in the tray panel and are
applied by the same rules. Luna and Equalizer APO files can be opened and saved. Opening one only
stages a draft and lists the lines that do not fit the headset.

When Windows shows the headset on a USB cable instead of the receiver, Luna says so and asks to
switch to the dongle. It says the same when the dongle is plugged in too, because the headset leaves the radio link
while it is on the cable.

## Devices

The device name opens a menu with every attached device: connection type, state, battery if it is current, and a dot for the active one.
Choosing one selects it in the host. A draft stays with its device and is dropped by a switch. The name and the battery notice
of a device are under Settings. They need a StableKey.

Rows and tabs follow DeviceCapabilities, never the model name. Unsupported hides a row. Any other state keeps it, disabled unless
Supported, and a value that was not read says so. The ranges of the editor come from EqualizerLimits.

The last entry of the menu leads to the report page. It lists devices through IDiagnosticInspector, inspects the one that the user picks,
and shows the exact text of the file before it is saved. Names from Windows appear in the list only. The GitHub form opens on a click
and its address says nothing about the device. Keys without a translation are shown as they are.

## Shared styles

| Resource | Use |
| --- | --- |
| Paper, Panel, Float | Window tint, solid surfaces, the device menu |
| Ink, Muted, Accent, Warning | Text, secondary text, selection and keyboard focus, problems |
| Line, Edge | Hairline between rows, outline of popups |
| Heading 26 Light, Hint 13 | The title of a page, explanations |

A switch that is off is hollow, one that is on is filled. Hover changes the outline only, so it cannot be taken for a state.

## Rendering

PreviewResponse adapts the unmodified Equalizer.cs from the hardware module.
The display uses ten peak filters at a nominal 48 kHz, 20 Hz–20 kHz, ±6 dB and
Q 0.1–10. These are preview limits. The line samples the cascade on a log grid
including all marker frequencies. Each dot tracks the total response. Its label
and numeric strip report its own filter gain. Dragging subtracts the response
of the remaining filters. The display range expands to fit overlapping peaks.
Presets are No EQ, Music, Games, Movies and Voice. They are starting points, mostly from a published
review, not measurements or factory EQ, and only Music was compared by ear. See [provenance](PROVENANCE.md). On the device a curve
without gain or preamp counts as No EQ at any frequencies.
Languages are English, Russian and Simplified Chinese. A native speaker has not reviewed the latter.

While a draft differs from the device, the confirmed curve stays visible as a faint line with a label.

A new preset, undo or readback moves the drawn curve to the new one in 170 ms, and a page fades in for the
same time. Single edits are not animated. Motion follows the Windows setting for animation effects.
Questions open Prompt, Luna's own window, where Enter and Escape refuse. Scroll bars, tool tips and
menus are styled in Controls.xaml. Only the file dialogs and the startup failure message come from Windows.

WindowMaterial uses WindowChrome and DWM system backdrop type 3 on Windows 11
build 22621 and later. A translucent tint keeps the plot legible. The transparency setting changes
its opacity from solid down to 30 %. The dashboard
uses solid paper on earlier builds, in high contrast or when the API fails.
Windows can suspend transparency according to desktop and accessibility settings.
The mark and compact icon variants are in Brand.xaml. Controls.xaml owns the
borderless templates, keyboard focus, switches and text editing surfaces.

## Verification

Run dotnet run --project tests/Luna.UITests -c Release on Windows. Set
LUNA_UI_CAPTURE=1 for offscreen control PNGs and multi-size ICO verification.
The app's --simulator --smoke run exercises suspend/resume and ten tray restores.
Run Luna.UITests --gallery <folder> for pictures of the real window with synthetic devices. Use a fresh working directory for each smoke run. RenderTargetBitmap excludes
DWM materials. Check the actual desktop window to assess the glass.

Reviewed both themes at 150% desktop scaling (1590 × 930 physical pixels),
plus compact 640 × 470 WPF layout, English and Russian. For 0.3.0 all pages were rendered offscreen in
three languages and both themes, enlarged to 100, 125, 150 and 200 %, and looked through. That does not replace
a real change of the Windows scale. LayoutChecks looks for clipped or overlapping controls at three window sizes. Multi-monitor transitions, screen reader narration,
real high contrast and hardware response remain unverified.

Dashboard.CreateTrayPanel(open, exit) returns the tray panel and TrayPopup shows it.
RefreshTrayPanel updates it while the main window is hidden.
