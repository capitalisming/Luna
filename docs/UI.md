# Dashboard

The WPF dashboard consumes IDashboardHost on the dispatcher. The host owns the window,
persistence, current session and theme preference. Dashboard uses an immutable DeviceState
and rebuilds visible content on Changed. It subscribes on Loaded and detaches on Unloaded.

## Modes and commands

- Inventory displays USB presence separately from the headset link. Unknown link, battery and
  controls remain unconfirmed. Start simulator opens an isolated software session.
- Simulator shows a persistent badge. The test slider edits a draft. Only Apply sends it to
  the simulator. Pending requests disable editing. A stale snapshot hides battery information.
- Profiles exist only in simulation. Saving stores a named level without applying it.
  Deletion and replacement require confirmation. A matching model and live session are
  required for explicit application. Exit simulator clears the profile UI and returns to inventory.
- Settings changes language, appearance, close behavior and local diagnostics. The shell
  handles tray actions and exports the log.

## Resources and accessibility

Use one key per concept in Words.cs with both English and Russian values. Use DynamicResource
for XAML text and T(key) for generated rows and state messages. Keep enum names synchronized
with resource keys. The dashboard formats percentages using the selected language.
The Paper, Panel, Edge, Ink, Muted, Accent and Warning brushes follow the host palette.
High Contrast switches to system brushes and hides the decorative headset. Status uses a text
label and a colored dot. Sliders and combo boxes have automation names. The device page scrolls
at small sizes. The headset is an original vector illustration, not a photograph of the device.

## Verification

On an interactive Windows desktop run

    dotnet run --project tests/Luna.UITests -c Release

This executable creates an offscreen WPF window with an in-memory host. It exercises actual
controls, renders layouts to in-memory bitmaps, checks state and localized text, and returns
nonzero on failure. No USB access, user profile data, screenshots on disk or network required.
The checks do not compare pixels or test native dialogs. Manually verify keyboard navigation,
screen reader announcements, High Contrast, system theme changes, 100–200% scaling, monitor
transitions, replacement and deletion dialogs before a public release.
