using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Luna.Core;

namespace Luna.App.Presentation;

public partial class Headset : Viewbox
{
    public Headset() => InitializeComponent();
}

public partial class Dashboard : UserControl
{
    private readonly IDashboardHost host;
    private bool updating, applying, switching;
    private string? failure;
    private string? language;
    private (bool Dark, bool Contrast)? palette;
    private DeviceState? previous;
    private Profile[] shown = [];
    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    private string T(string key) => Words.Get(key, host.Settings.Language);
    private CultureInfo Culture => CultureInfo.GetCultureInfo(host.Settings.Language);
    private string ValueText(int value) => value.ToString(Culture);
    private bool CanApply => host.IsSimulator && !switching && !applying &&
        host.State is { Status: Connection.Connected, Stale: false, Pending: null,
            Confirmed: { Linked: true, Capabilities.DemoLevel: Support.Supported, DemoLevel: >= 0 and <= 100 } };

    private Sound? Live => !host.IsSimulator && host.State is { Status: Connection.Connected, Stale: false,
        Confirmed: { Linked: true, Sound: { } sound } } ? sound : null;
    private bool CanChange => Live is { Editable: true } && !host.State.Saving && !switching && !applying;

    private readonly bool diagnostics;
    private bool syncingTone;
    private bool glass;

    public Dashboard(IDashboardHost host, bool diagnostics = false)
    {
        this.host = host;
        this.diagnostics = diagnostics;
        InitializeComponent();
        DeviceTab.IsChecked = true;
        Editor.PresetChanged += SyncTone;
        Editor.Submit += async curve => await SubmitAsync(sound => new SetCurve(sound, curve));
        SizeChanged += (_, _) =>
        {
            bool compact = ActualWidth < 790;
            Layout.Margin = new Thickness(compact ? 20 : 36, 0, compact ? 20 : 36, 0);
            bool shortWindow = ActualHeight < 520;
            Brand.Height = shortWindow ? 52 : compact ? 64 : 108;
            Header.Margin = shortWindow ? new Thickness(0, 28, 0, 8) : new Thickness(0, 24, 0, 35);
            Editor.Margin = new Thickness(0, shortWindow ? 10 : 26, 0, 0);
            foreach (RadioButton tab in Tabs.Children) tab.Padding = new Thickness(compact ? 12 : 25, 13, compact ? 12 : 25, 13);
            FitPlot();
        };
        Loaded += (_, _) => { host.Changed += Render; Render(); };
        Unloaded += (_, _) => host.Changed -= Render;
        Render();
    }

    // The device view has one more row and a hint under the plot. Keep both on screen.
    private void FitPlot() => Editor.Plot.Height = Math.Clamp(
        ActualHeight - (ActualHeight < 520 ? 282 : 338) - (host.IsSimulator ? 0 : 74), 130, 690);

    private TrayPanel? trayPanel;

    public TrayPanel CreateTrayPanel(Action open, Action exit)
    {
        trayPanel = new TrayPanel(open, exit);
        Render();
        return trayPanel;
    }

    public void RefreshTrayPanel() => Render();

    private bool choosing;
    private async void ToneOpened(object? sender, EventArgs e)
    {
        choosing = true;
        // Not through RunAsync, which would clear a notice about an earlier failure.
        try { await host.VerifyCurveAsync(); }
        catch (Exception error) when (error is not OutOfMemoryException) { failure = "Failure"; }
        Render();
    }
    // Enter closes the list first and changes the selection right after, within the same input event.
    private void ToneClosed(object? sender, EventArgs e) => Dispatcher.InvokeAsync(
        () => choosing = ToneBox.IsDropDownOpen, System.Windows.Threading.DispatcherPriority.Input);

    private void ToneChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncingTone || updating) return;
        // A choice from the open list applies at once. The wheel or arrow keys on the closed box only stage a draft.
        Editor.SelectPreset(ToneBox.SelectedIndex);
        if (choosing && !host.CurveChanged) Editor.ApplyPreset();
    }

    private void SyncTone()
    {
        syncingTone = true;
        ToneBox.SelectedIndex = Editor.PresetIndex;
        syncingTone = false;
    }

    internal void UseGlass(bool enabled)
    {
        if (glass == enabled) return;
        glass = enabled;
        palette = null;
        Paint();
    }

    private void Paint()
    {
        bool dark = host.Dark, hc = SystemParameters.HighContrast;
        if (palette == (dark, hc)) return;
        palette = (dark, hc);
        static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        void Set(string key, string light, string night, Brush accessible) =>
            Resources[key] = hc ? accessible : new SolidColorBrush(ColorOf(dark ? night : light));

        Set("Paper", glass ? "#91F9F9F8" : "#F5F4F0", glass ? "#94141516" : "#1B1C1E", SystemColors.WindowBrush);
        Set("Hover", "#11000000", "#19FFFFFF", SystemColors.ControlBrush);
        Set("Panel", "#FCFBF8", "#232527", SystemColors.WindowBrush);
        Set("Edge", "#35000000", "#40FFFFFF", SystemColors.WindowTextBrush);
        Set("Ink", "#212220", "#F2F0EA", SystemColors.WindowTextBrush);
        Set("Muted", "#50514F", "#D0D0CC", SystemColors.WindowTextBrush);
        Set("Accent", "#CB421F", "#FF806B", SystemColors.HighlightBrush);
        Set("Tag", "#F5E5DD", "#422C29", SystemColors.WindowBrush);
        Set("Warning", "#97321D", "#FFAC98", SystemColors.WindowTextBrush);
        Editor.RefreshTheme();
    }

    private void Render()
    {
        updating = true;
        try
        {
            Paint();
            var settings = host.Settings;
            bool translated = language != settings.Language;
            if (translated)
            {
                language = settings.Language;
                Language = XmlLanguage.GetLanguage(language);
                foreach (var key in Words.Keys) Resources[key] = T(key);
                ToneBox.ItemsSource = BandEditor.PresetNames.Select(name => new ComboBoxItem { Content = T(name) })
                    .Append(new ComboBoxItem { Content = T("Custom"), IsEnabled = false }).ToArray();
                LanguageBox.ItemsSource = new[] { T("English"), T("Russian"), T("Chinese") };
                Output.ItemsSource = new[] { new ComboBoxItem { Content = T("GainHigh") },
                    new ComboBoxItem { Content = T("GainMid") }, new ComboBoxItem { Content = T("GainLow"), IsEnabled = false } };
                ThemeBox.ItemsSource = Enum.GetNames<Theme>().Select(T).ToArray();
                Choices.ItemsSource = Enum.GetNames<Scenario>().Select(T).ToArray();
            }
            LanguageBox.SelectedIndex = Preferences.Languages.IndexOf(settings.Language);
            ThemeBox.SelectedIndex = (int)settings.Theme;
            Choices.SelectedIndex = (int)host.Scenario;
            Logging.IsChecked = settings.Diagnostics;
            TrayOption.IsChecked = settings.CloseToTray;
            Notice.Text = string.Join("\n", Notices());
            Notice.Visibility = Show(Notice.Text.Length > 0);

            bool sim = host.IsSimulator;
            var sound = Live;
            bool hasEq = sound?.Eq != null;
            if (!sim && !hasEq && ProfileTab.IsChecked == true) DeviceTab.IsChecked = true;
            DeviceBar.Visibility = Physical.Visibility = Show(!sim);
            Editor.IsEnabled = sim ? CanApply : CanChange && hasEq;
            Editor.Visibility = Show(sim || hasEq);
            Badge.Visibility = Show(sim);
            FitPlot();
            Editor.Sync(sim, translated);
            if (!sim) Editor.LoadHardware(sound?.Eq, translated);
            SyncTone();
            LeaveButton.Visibility = DemoProfiles.Visibility = Show(sim);
            JsonProfiles.Visibility = Show(!sim);
            ProfileTab.Visibility = Show(sim || hasEq);
            ToneBox.Visibility = Editor.Visibility;
            ToneBox.IsEnabled = Editor.IsEnabled;
            Simulated.Visibility = Show(sim && diagnostics);
            DeviceSection.Text = T(sim ? "Control" : "Connection");
            var state = host.State;
            var reading = state.Confirmed;
            bool current = !state.Stale && state.Status == Connection.Connected && reading?.Linked == true;
            string message = state switch
            {
                { Error: not Fault.None } => T(state.Error.ToString()),
                { Saving: true } => T("Saving"),
                { Status: Connection.Connected, Stale: true } => T("Stale"),
                { Status: Connection.Connected } when !current => T("LinkUnknown"),
                _ => T(state.Status.ToString())
            };
            Status.Text = message;
            Signal.Fill = SystemParameters.HighContrast ? SystemColors.WindowTextBrush :
                new SolidColorBrush(current && state.Error == Fault.None ? Color.FromRgb(62, 146, 115) : Color.FromRgb(168, 133, 75));
            bool present = state.Identity != null;
            bool wired = state.Error == Fault.Wired;
            ReceiverTitle.Text = wired ? message : present ? T("Found") :
                state.Status == Connection.Disconnected ? T("NotFound") : message;
            ReceiverHint.Text = T(wired ? "WiredHelp" : !present ? "PlugIn" : current ? "ReceiverLinked" : "Passive");
            ReceiverHint.Visibility = Show(present || state.Status == Connection.Disconnected);
            LaunchButton.IsEnabled = LeaveButton.IsEnabled = !switching && !applying && state.Status != Connection.Suspended;
            RefreshButton.IsEnabled = Retry.IsEnabled = !switching && !applying && !state.Saving && state.Status is not
                (Connection.Discovering or Connection.Connecting or Connection.Reconnecting or Connection.Suspended);
            Charge.Visibility = Visibility.Collapsed;
            if (current && reading is { Capabilities.Battery: Support.Supported, BatteryPercent: int percent and >= 0 and <= 100 })
            {
                Charge.Visibility = Visibility.Visible;
                Percent.Text = (percent / 100.0).ToString("P0", Culture);
                Cell.Width = 21 * percent / 100d;
            }

            RenderSound(sound, state.Endpoints, message);
            trayPanel?.Update(this, sim);
            if (!ReferenceEquals(state, previous))
            {
                Level.Value = current ? reading!.DemoLevel ?? 0 : 0;
                previous = state;
            }
            ConfirmedText.Text = state.Pending is { } pending ? T("Pending") + " · " + ValueText(pending.Value) :
                reading?.Capabilities.DemoLevel == Support.Unsupported ? T("Unsupported") :
                current && reading?.DemoLevel is int level ? T("Confirmed") + " · " + ValueText(level) : T("UnavailableLevel");
            Level.IsEnabled = CanApply;
            LevelLabel.Text = current && reading?.DemoLevel != null ? ValueText((int)Level.Value) : "—";
            ApplyButton.IsEnabled = CanApply && Level.Value != reading?.DemoLevel;
            Choices.IsEnabled = !switching && !applying && state.Pending == null;
            if (sim) RenderProfiles(translated);
            else if (shown.Length != 0)
            {
                SavedProfiles.Children.Clear();
                shown = [];
            }
        }
        finally { updating = false; }
    }

    private IEnumerable<string> Notices()
    {
        if (host.StorageError) yield return T("Storage");
        if (host.CurveChanged) yield return T("CurveChanged");
        if (failure != null) yield return T(failure);
    }

    private void RenderSound(Sound? sound, Sound? endpoints, string message)
    {
        bool sim = host.IsSimulator;
        var state = host.State;
        UnavailablePanel.Visibility = Show(!sim && sound?.Eq == null);
        UnavailableText.Text = sound != null ? T("EqUnavailable") : message;
        string? help = state.Error switch
        {
            Fault.LinkLost or Fault.LinkUnknown => "LinkHelp",
            Fault.Denied or Fault.Busy => "AccessHelp",
            Fault.Restored => "RestoredHelp",
            Fault.Invalid => "ChangedHelp",
            Fault.Uncertain => "UncertainHelp",
            Fault.Wired => "WiredHelp",
            _ => state.Status == Connection.Disconnected ? "PlugIn" : null
        };
        UnavailableHelp.Visibility = Show(help != null);
        UnavailableHelp.Text = help == null ? "" : T(help);

        // Controls always show the confirmed value. A click becomes visible only after readback.
        Enc.IsChecked = sound?.Enc == true;
        Indicator.IsChecked = sound?.Led == true;
        Prompts.IsChecked = sound?.Prompts?.Enabled == true;
        Output.SelectedIndex = sound?.Gain is { } gain ? (int)gain : -1;
        Enc.IsEnabled = CanChange && sound?.Enc != null;
        Indicator.IsEnabled = CanChange && sound?.Led != null;
        Prompts.IsEnabled = CanChange && sound?.Prompts != null;
        Output.IsEnabled = CanChange && sound?.Gain is OutputGain.High or OutputGain.Mid;
        ImportEq.IsEnabled = Editor.IsEnabled;
        ExportEq.IsEnabled = sound?.Eq != null;

        MicInfo.Text = T(sim ? "MicDemo" : sound == null ? "MicOffline" : sound.Enc == null ? "MicUnknown" : "MicHelp");
        Firmware.Text = sound == null ? "" : T("FirmwareLabel") + " " + (sound.Firmware ?? "—") +
            (sound.Editable ? "" : " · " + T("ReadOnlyFirmware"));
        Firmware.Visibility = Show(sound != null);
        ShowLevel(Playback, "PlaybackLevel", (sound ?? endpoints)?.Playback);
        ShowLevel(MicLevel, "MicrophoneLevel", (sound ?? endpoints)?.Microphone);
    }

    private void ShowLevel(TextBlock block, string label, AudioLevel? level)
    {
        block.Visibility = Show(level != null);
        block.Text = level == null ? "" : T(label) + " " + level.Scalar.ToString("P0", Culture) +
            (level.Muted ? " · " + T("SoundMuted") : "");
    }

    private void RenderProfiles(bool translated)
    {
        SavedLevel.Text = ValueText((int)Preset.Value);
        SaveButton.IsEnabled = ValidName();
        NoProfiles.Visibility = Show(host.Profiles.Count == 0);
        if (translated || !shown.SequenceEqual(host.Profiles))
        {
            shown = host.Profiles.ToArray();
            SavedProfiles.Children.Clear();
            foreach (var profile in shown)
            {
                var row = new DockPanel();
                var delete = new Button { Content = T("Delete"), Margin = new(8, 0, 0, 0) };
                var apply = new Button { Content = T("Apply"), Tag = profile };
                AutomationProperties.SetName(delete, T("Delete") + " " + profile.Name);
                AutomationProperties.SetName(apply, T("Apply") + " " + profile.Name);
                delete.Click += async (_, _) =>
                {
                    if (MessageBox.Show(Window.GetWindow(this), T("ConfirmDelete"), profile.Name,
                        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                        await RunAsync(() => host.DeleteProfileAsync(profile.Id));
                };
                apply.Click += async (_, _) =>
                {
                    if (host.State.Identity?.ModelId == profile.ModelId)
                    {
                        DeviceTab.IsChecked = true;
                        await ApplyAsync(profile.DemoLevel);
                    }
                };
                DockPanel.SetDock(delete, Dock.Right);
                DockPanel.SetDock(apply, Dock.Right);
                row.Children.Add(delete);
                row.Children.Add(apply);
                row.Children.Add(new TextBlock
                {
                    Text = profile.Name + "  ·  " + ValueText(profile.DemoLevel),
                    TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
                });
                SavedProfiles.Children.Add(new Border { Style = (Style)Resources["Box"], Child = row });
            }
        }
        foreach (Border card in SavedProfiles.Children)
        {
            var apply = (Button)((DockPanel)card.Child).Children[1];
            apply.IsEnabled = CanApply && host.State.Identity?.ModelId == ((Profile)apply.Tag).ModelId;
        }
    }

    private async Task RunAsync(Func<Task> operation, string onError = "Failure")
    {
        failure = null;
        try { await operation(); }
        catch (OperationCanceledException) { /* Replaced session or shutdown. */ }
        catch (Exception error) when (error is not OutOfMemoryException) { failure = onError; }
        Render();
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        DevicePage.Visibility = Show(sender == DeviceTab);
        MicPage.Visibility = Show(sender == MicTab);
        ProfilesPage.Visibility = Show(sender == ProfileTab);
        SettingsPage.Visibility = Show(sender == SettingsTab);
        if (sender == ProfileTab) Preset.Value = Level.Value;
        Scroller.ScrollToHome();
    }

    private async void SettingsChanged(object sender, RoutedEventArgs e)
    {
        if (updating) return;
        await RunAsync(() => host.ConfigureAsync(new(Preferences.Languages[LanguageBox.SelectedIndex],
            (Theme)ThemeBox.SelectedIndex, TrayOption.IsChecked == true, Logging.IsChecked == true)));
    }

    private async void ScenarioChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!updating && host.IsSimulator && Choices.SelectedIndex >= 0)
            await RunAsync(() => host.SimulateAsync((Scenario)Choices.SelectedIndex));
    }

    private void LevelChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updating) return;
        LevelLabel.Text = ValueText((int)e.NewValue);
        ApplyButton.IsEnabled = CanApply && e.NewValue != host.State.Confirmed?.DemoLevel;
    }

    private void PresetChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        SavedLevel.Text = ValueText((int)e.NewValue);

    private async Task ApplyAsync(int level)
    {
        if (!CanApply) return;
        applying = true;
        try { await RunAsync(() => host.ApplyAsync(level)); }
        finally
        {
            applying = false;
            previous = null;
            Render();
        }
    }

    private async Task SubmitAsync(Func<Sound, Change> create)
    {
        if (!CanChange || Live is not { } sound)
        {
            Render();
            return;
        }
        applying = true;
        Render();
        bool interrupted = false;
        try
        {
            await RunAsync(async () =>
            {
                var change = create(sound);
                try { await host.SubmitAsync(change); }
                catch (DeviceException e) when (e.Fault == Fault.Changed && change is SetCurve wanted)
                {
                    // Show the curve found in the headset first, then offer the wanted one as a draft.
                    Render();
                    Editor.Stage(wanted.Value);
                }
                catch (DeviceException e) when (e.Fault is Fault.Restored or Fault.Uncertain) { interrupted = true; }
            });
            if (interrupted) failure = "Interrupted";
        }
        finally
        {
            applying = false;
            Render();
        }
    }

    // UI Automation toggles a check box without a Click event, so listen to the value itself.
    private async void ControlToggled(object sender, RoutedEventArgs e)
    {
        if (updating) return;
        bool value = ((CheckBox)sender).IsChecked == true;
        await SubmitAsync(sound => sender == Enc ? new SetEnc(sound, value) :
            sender == Indicator ? new SetLed(sound, value) : new SetVoice(sound, value));
    }

    private async void OutputChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating || Output.SelectedIndex < 0) return;
        var next = (OutputGain)Output.SelectedIndex;
        if (next == Live?.Gain) return;
        if (next == OutputGain.High && MessageBox.Show(Window.GetWindow(this), T("ConfirmGain"), T("GainLabel"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            Render();
            return;
        }
        await SubmitAsync(sound => new SetGain(sound, next));
    }

    private async void ProfileFile(object sender, RoutedEventArgs e)
    {
        if (sender == ExportEq)
        {
            if (Live?.Eq != null) await RunAsync(() => host.ExportCurveAsync(Editor.ToCurve()));
            return;
        }
        await RunAsync(async () =>
        {
            if (await host.ImportCurveAsync() is not { } curve) return;
            if (!CanChange || Live?.Eq == null) throw new DeviceException(Fault.Busy);
            Editor.Stage(curve);
            DeviceTab.IsChecked = true;
        }, "ImportFailed");
    }

    private bool IsReplacement() => host.Profiles.Any(p =>
        StringComparer.OrdinalIgnoreCase.Equals(p.Name, ProfileName.Text.Trim()));
    private bool ValidName() => host.IsSimulator && !string.IsNullOrWhiteSpace(ProfileName.Text)
        && !ProfileName.Text.Any(char.IsControl) && (host.Profiles.Count < 128 || IsReplacement());

    private void NameChanged(object sender, TextChangedEventArgs e) => SaveButton.IsEnabled = ValidName();

    private async void SaveClicked(object sender, RoutedEventArgs e)
    {
        if (!ValidName()) return;
        if (IsReplacement() && MessageBox.Show(Window.GetWindow(this), T("ConfirmReplace"), ProfileName.Text.Trim(),
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        SaveButton.IsEnabled = false;
        await RunAsync(() => host.SaveProfileAsync(ProfileName.Text.Trim(), (int)Preset.Value));
        if (failure == null && !host.StorageError) ProfileName.Clear();
    }

    private async void SwitchClicked(object sender, RoutedEventArgs e)
    {
        if (switching || applying) return;
        switching = true;
        ProfileName.Clear();
        DeviceTab.IsChecked = true;
        Scroller.ScrollToHome();
        Render();
        try { await RunAsync(host.SwitchModeAsync); }
        finally
        {
            switching = false;
            previous = null;
            Render();
        }
    }

    private async void ApplyClicked(object sender, RoutedEventArgs e) => await ApplyAsync((int)Level.Value);
    private async void RefreshClicked(object sender, RoutedEventArgs e) => await RunAsync(host.RefreshAsync);
    private async void ExportClicked(object sender, RoutedEventArgs e) => await RunAsync(host.ExportAsync);
}
