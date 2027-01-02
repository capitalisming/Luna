using System.Collections.Immutable;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Luna.Core;
using Luna.Devices.Inspection;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// The report page over a fake inspector, and the name and battery notice of one device.
internal static class DiagnosticsUiChecks
{
    internal class Inspector : IDiagnosticInspector
    {
        public ImmutableArray<InspectionTarget> Targets { get; set; } =
            [new(1, "Jane's earphones", null, DeviceCategory.Unknown, LinkType.Bluetooth, null, null, 1),
             new(2, "USB DAC", "Example DAC", DeviceCategory.UsbDac, LinkType.Usb, 0x1234, 0x5678, 2)];
        public Func<InspectionTarget, CancellationToken, Task<InspectionResult>> Inspect { get; set; } = (_, _) =>
            Task.FromResult(new InspectionResult(InspectionState.PartiallyCompleted, Report()));
        public int Searches { get; private set; }
        public Task<ImmutableArray<InspectionTarget>> DiscoverAsync(CancellationToken token) { Searches++; return Task.FromResult(Targets); }
        public Task<InspectionResult> InspectAsync(InspectionTarget target, IProgress<InspectionProgress>? progress, CancellationToken token) => Inspect(target, token);
    }

    // Only the inspector may make a report, so that none skips the privacy check. A test has to go around that.
    private static PreparedReport Create(DiagnosticReport report) => (PreparedReport)typeof(PreparedReport)
        .GetMethod("Create", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [report])!;

    internal static PreparedReport Report(params Limitation[] reasons) => Create(new(1, "0.4.0", DataOrigin.Synthetic,
        new(null, null, DeviceCategory.Unknown, LinkType.Usb, Identification.None, SupportStatus.Unknown),
        new(SectionStatus.Complete, "0x1234", "0x5678", null, null, null, null, [new(0, "0x01", "0x01", "0x00")]),
        new(SectionStatus.Unavailable, []), new(SectionStatus.NotApplicable, null, null, [], null),
        new(SectionStatus.Complete, true, [new(EndpointDirection.Playback, EndpointState.Active, EndpointForm.Headphones)]),
        new(SectionStatus.Unavailable, []),
        [.. (reasons.Length > 0 ? reasons : [Limitation.ModelNotIdentified]).Select(r => new LimitationEntry(ReportSection.Device, r)),
            new(ReportSection.Hid, Limitation.AccessDenied)], []));

    private static Button[] Rows(Ui ui) => Ui.Buttons(ui.Get<StackPanel>("UnknownList"));

    private static (Ui, Inspector) Open(Window window, string language = "en")
    {
        var inspector = new Inspector();
        var ui = new Ui(window, language);
        ui.Host.Diagnostics = inspector;
        var name = ui.Get<Button>("DeviceName");
        ui.Click(name);
        name.ContextMenu!.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        name.ContextMenu.IsOpen = false;
        ui.Flush();
        ui.Click(ui.Get<Button>("InspectButton"));
        return (ui, inspector);
    }

    internal static void Run(Window window, Action<bool, string> check)
    {
        void Case(string name, Action body) => Cases.Run(check, "diagnostics: " + name, () =>
        {
            // Real clicks run inside the dispatcher, which brings awaited work back to its thread.
            var before = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(window.Dispatcher));
            try { body(); }
            finally { SynchronizationContext.SetSynchronizationContext(before); }
        }).GetAwaiter().GetResult();

        foreach (var language in Preferences.Languages)
            Case(language + ": the preview is exactly the file, and local names stay out of it", () =>
            {
                var (ui, _) = Open(window, language);
                Require(Rows(ui).Length == 2, "rows");
                ui.Click(Rows(ui)[0]);
                Require(ui.Get<TextBlock>("InspectStatus").Text == ui.Word("InspectPartiallyCompleted"), "status");
                var folder = System.IO.Directory.CreateTempSubdirectory("luna-report-");
                try
                {
                    foreach (int format in new[] { 0, 1 })
                    {
                        ui.Get<ComboBox>("ReportFormat").SelectedIndex = format;
                        string file = System.IO.Path.Combine(folder.FullName, "r" + format);
                        ui.View.PickReportFile = _ => file;
                        ui.Click(ui.Get<Button>("ReportSave"));
                        for (int i = 0; i < 100 && ui.Get<TextBlock>("ReportResult").Text.Length == 0; i++) { Thread.Sleep(10); ui.Flush(); }
                        Require(ui.Get<TextBlock>("ReportResult").Text == ui.Word("InspectSaved"), "not saved");
                        string text = System.IO.File.ReadAllText(file);
                        Require(text == ui.Get<TextBox>("ReportText").Text && text.Length > 100, "the file differs from the preview");
                        Require(!text.Contains("Jane"), "a local name is in the file");
                        ui.Get<TextBlock>("ReportResult").Text = "";
                    }
                }
                finally { folder.Delete(true); }
            });
        Case("every known field, section, status and limitation is translated, an unknown one shows its key", () =>
        {
            var report = Report();
            var keys = report.Sections.SelectMany(s => s.Rows.Select(r => r.Field).Concat(s.Tables.Select(t => t.Field))).Select(f => "F." + f)
                .Concat(Enum.GetNames<Limitation>().Select(n => "L." + n)).Concat(Enum.GetNames<ReportSection>().Select(n => "R." + n))
                .Concat(Enum.GetNames<SectionStatus>().Select(n => "S." + n))
                .Concat(new[] { "collections", "items", "knownServices", "versionsKnownToLuna", "classic", "lowEnergy", "unlistedServiceCount" }.Select(f => "F." + f));
            var missing = keys.Where(k => App.Presentation.Words.Find(k, "en") == null).ToArray();
            Require(missing.Length == 0, string.Join(", ", missing));
            var (ui, inspector) = Open(window);
            inspector.Inspect = (_, _) => Task.FromResult(new InspectionResult(InspectionState.Completed,
                Report(Limitation.ControlLayoutDiffers, Limitation.ControlLayoutNotConfirmed)));
            ui.Click(Rows(ui)[0]);
            string notes = ui.Get<TextBlock>("ReportNotes").Text;
            Require(notes.Contains(ui.Word("L.ControlLayoutDiffers")) && notes.Contains(ui.Word("L.ControlLayoutNotConfirmed")) &&
                ui.View.Named("L.", DayOfWeek.Monday) == "monday", notes);
        });
        Case("cancelling and leaving stop the inspection and show nothing late", () =>
        {
            var (ui, inspector) = Open(window);
            CancellationToken seen = default;
            var gate = new TaskCompletionSource<InspectionResult>();
            inspector.Inspect = (_, token) => { seen = token; return gate.Task; };
            ui.Click(Rows(ui)[0]);
            Require(ui.Get<Button>("InspectCancel").IsVisible && !ui.Get<Button>("InspectButton").IsEnabled, "not running");
            ui.Click(ui.Get<Button>("InspectCancel"));
            Require(seen.IsCancellationRequested, "not cancelled");
            gate.SetResult(new(InspectionState.Cancelled, null));
            ui.Flush();
            Require(ui.Get<TextBlock>("InspectStatus").Text == ui.Word("InspectCancelled") && ui.Get<Button>("InspectButton").IsEnabled, "status after cancel");
            gate = new();
            ui.Click(Rows(ui)[0]);
            ui.Select("SettingsTab");
            Require(seen.IsCancellationRequested, "leaving did not cancel");
            gate.SetResult(new(InspectionState.Completed, Report()));
            ui.Flush();
            Require(ui.Get<TextBlock>("InspectStatus").Text == "" && ui.Get<StackPanel>("ReportPanel").Visibility == Visibility.Collapsed, "a late result is shown");
        });
        Case("a device that goes away and a failure are reported", () =>
        {
            var (ui, inspector) = Open(window);
            foreach (var (state, word) in new[] { (InspectionState.DeviceDisconnected, "InspectDeviceDisconnected"), (InspectionState.Failed, "InspectFailed"), (InspectionState.Unsupported, "InspectUnsupported") })
            {
                inspector.Inspect = (_, _) => Task.FromResult(new InspectionResult(state, null));
                ui.Click(Rows(ui)[0]);
                Require(ui.Get<TextBlock>("InspectStatus").Text == ui.Word(word) && !ui.Get<StackPanel>("ReportPanel").IsVisible, state.ToString());
            }
        });
        Case("the report page fits the smallest window in every language", () =>
        {
            foreach (var language in Preferences.Languages)
            {
                var (ui, _) = Open(window, language);
                window.Width = 640;
                window.Height = 470;
                ui.Click(Rows(ui)[0]);
                ui.Click(ui.Get<Button>("ReportMore"));
                var page = ui.Get<StackPanel>("InspectorPage");
                foreach (var item in Ui.Inside(page).OfType<FrameworkElement>().Where(e => e.IsVisible && e is Button or TextBlock or TextBox))
                {
                    double right = item.TransformToAncestor(page).TransformBounds(new Rect(item.RenderSize)).Right;
                    Require(right <= page.ActualWidth + .5, $"{language}: {item.Name} ends at {right:F0} of {page.ActualWidth:F0}");
                }
            }
        });

        (Ui, DeviceState) Named(string? key)
        {
            var ui = new Ui(window);
            var state = ui.Host.State with { Identity = ui.Host.State.Identity! with { StableKey = key } };
            ui.Host.Devices = [new("test", "Desk", new("m", "M", "Model", DeviceKind.Headset), state, true, new("key", "m", "Desk", false))];
            ui.Publish(state);
            ui.Select("SettingsTab");
            return (ui, state);
        }
        void Type(Ui ui, string text)
        {
            var box = ui.Get<TextBox>("DeviceTitle");
            box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, ui.View, box) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
            box.Text = text;
        }
        Case("the name and the notice of one device are saved without losing each other", () =>
        {
            var (ui, _) = Named("key");
            Type(ui, " Studio ");
            ui.Publish(ui.Host.State with { });
            Require(ui.Get<TextBox>("DeviceTitle").Text == " Studio ", "an update overwrote the typing");
            ui.Key(ui.Get<TextBox>("DeviceTitle"), Key.Enter);
            Require(ui.Host.DeviceSettings is [("test", "Studio", false)], string.Join(";", ui.Host.DeviceSettings));
            Type(ui, "Other");
            ui.Key(ui.Get<TextBox>("DeviceTitle"), Key.Escape);
            Require(ui.Host.DeviceSettings.Count == 1 && ui.Get<TextBox>("DeviceTitle").Text == "Desk", "Escape saved");
            Type(ui, "Model");
            ui.Key(ui.Get<TextBox>("DeviceTitle"), Key.Enter);
            Require(ui.Host.DeviceSettings[^1] == ("test", null, false), "the model name was stored");
            ui.Toggle(ui.Get<CheckBox>("DeviceAlert"));
            Require(ui.Host.DeviceSettings[^1] == ("test", "Desk", true), ui.Host.DeviceSettings[^1].ToString());
        });
        Case("a name typed for one device never goes to the next", () =>
        {
            var (ui, state) = Named("key");
            Type(ui, "Studio");
            ui.Host.Devices = [new("other", "B", new("m", "M", "Model", DeviceKind.Headset), state, true, null)];
            ui.Publish(state with { });
            ui.Key(ui.Get<TextBox>("DeviceTitle"), Key.Enter);
            Require(ui.Host.DeviceSettings.Count == 0 && ui.Get<TextBox>("DeviceTitle").Text == "B", "saved for B");
        });
        Case("a device that cannot be recognized again has no name to edit", () =>
        {
            var (ui, _) = Named(null);
            Require(!ui.Get<TextBox>("DeviceTitle").IsEnabled && ui.Get<TextBlock>("NameHint").IsVisible && !ui.Get<Border>("AlertRow").IsVisible, "editable");
        });
        Case("a device that shares its key has no name to edit", () =>
        {
            var (ui, state) = Named("key");
            Require(ui.Get<TextBox>("DeviceTitle").IsEnabled, "alone");
            ui.Host.Devices = [ui.Host.Devices[0] with { KeyShared = true }];
            ui.Publish(state);
            Require(!ui.Get<TextBox>("DeviceTitle").IsEnabled && ui.Get<TextBlock>("NameHint").IsVisible && !ui.Get<Border>("AlertRow").IsVisible, "editable");
        });
        Case("a device without an equalizer can still be refreshed after a fault", () =>
        {
            var ui = new Ui(window);
            var state = ui.Host.State with { Confirmed = new(true, new(Equalizer: Support.Unsupported), Sound: Ui.Headset(Ui.Make()) with { Eq = null }) };
            ui.Publish(state);
            Require(!ui.Get<Button>("Retry").IsVisible, "nothing to retry");
            ui.Publish(state with { Status = Connection.Unavailable, Error = Fault.LinkLost, Stale = true });
            Require(ui.Get<Button>("Retry").IsVisible, "no way to refresh");
        });
        Case("redrawing a dragged curve takes less than a frame", () =>
        {
            var ui = new Ui(window);
            var gain = ui.Field<TextBox>("Gain");
            var times = new List<double>();
            for (int i = 0; i < 40; i++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                ui.Editor.Stage(Ui.Make(-3 - i / 10d));
                times.Add(clock.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            Console.WriteLine($"curve update median {times[20]:F1} ms, worst {times[^1]:F1} ms");
            Require(times[20] < 16, $"{times[20]:F1} ms");
        });
    }
}
