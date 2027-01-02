using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Luna.Core;

namespace Luna.App.Presentation;

public partial class Dashboard : UserControl
{
    private readonly IDashboardHost host;
    private bool updating, applying;
    private string? failure;
    private string? language;
    private (bool Dark, bool Contrast, int Glass)? palette;
    private DeviceState? previous;
    private Profile[] shown = [];
    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    private string T(string key) => Words.Get(key, host.Settings.Language);
    private CultureInfo Culture => CultureInfo.GetCultureInfo(host.Settings.Language);
    private string ValueText(int value) => value.ToString(Culture);
    private bool CanApply => host.IsSimulator && !applying &&
        host.State is { Status: Connection.Connected, Stale: false, Pending: null,
            Confirmed: { Linked: true, Capabilities.DemoLevel: Support.Supported, DemoLevel: >= 0 and <= 100 } };

    private Sound? Live => !host.IsSimulator && host.State is { Status: Connection.Connected, Stale: false,
        Confirmed: { Linked: true, Sound: { } sound } } ? sound : null;
    private DeviceCapabilities Can => host.State.Confirmed?.Capabilities ?? new();
    private bool Idle => Live != null && !host.State.Saving && !applying;
    private bool CanChange => Idle && Can.Equalizer == Support.Supported;
    // The connection whose values are on screen. Host.State may already belong to another device.
    private DeviceTarget? target;
    private bool ReadOnly => new[] { Can.Equalizer, Can.NoiseReduction, Can.Indicator, Can.Prompts, Can.Gain }.Contains(Support.Restricted);

    private readonly bool diagnostics;
    private bool syncingTone;
    private bool glass;
    // The slider shows its effect at once and saves it after the movement ends.
    private int? tint;
    private readonly DispatcherTimer settle = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private SavedCurve[] curves = [];
    private string? skipped;
    /// <summary>Set only by the installed app. Without it the option stays hidden.</summary>
    internal Autostart? Startup { get; set; }
    /// <summary>Asks a yes or no question: title, text.</summary>
    internal Func<string, string, bool> Confirm { get; set; }

    public Dashboard(IDashboardHost host, bool diagnostics = false)
    {
        this.host = host;
        this.diagnostics = diagnostics;
        InitializeComponent();
        DeviceTab.IsChecked = true;
        Confirm = (title, text) => new Prompt(this, title, text).ShowDialog() == true;
        settle.Tick += async (_, _) =>
        {
            settle.Stop();
            await SaveSettingsAsync();
            // The slider may have moved again while the last value was written.
            if (!settle.IsEnabled) tint = null;
            Render();
        };
        Editor.PresetChanged += SyncTone;
        Editor.Submit += async curve => await SubmitAsync(sound => new SetCurve(sound, curve));
        SizeChanged += (_, _) =>
        {
            bool compact = ActualWidth < 790;
            DeviceLabel.MaxWidth = compact ? 190 : 380;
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
        ActualHeight - (ActualHeight < 520 ? 282 : 338) - (host.IsSimulator ? 0 : 74) - NoticeArea.ActualHeight, 130, 690);

    private void NoticeResized(object sender, SizeChangedEventArgs e) => FitPlot();

    private TrayPanel? trayPanel;

    public TrayPanel CreateTrayPanel(Action open, Action exit)
    {
        trayPanel = new TrayPanel(open, exit, index => ChooseFromTrayAsync(index, open), VerifyAsync);
        Render();
        return trayPanel;
    }

    public void RefreshTrayPanel() => Render();

    private bool choosing;
    private async void ToneOpened(object? sender, EventArgs e)
    {
        choosing = true;
        await VerifyAsync();
    }

    private async Task VerifyAsync()
    {
        // Not through RunAsync, which would clear a notice about an earlier failure.
        try { await host.VerifyCurveAsync(); }
        catch (Exception error) when (error is not OutOfMemoryException) { failure = "Failure"; }
        Render();
    }
    // Enter closes the list first and changes the selection right after, within the same input event.
    private void ToneClosed(object? sender, EventArgs e) => Dispatcher.InvokeAsync(
        () => choosing = ToneBox.IsDropDownOpen, DispatcherPriority.Input);

    private async void ToneChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncingTone || updating) return;
        // A choice from the open list applies at once. The wheel or arrow keys on the closed box only stage a draft.
        await ChooseAsync(ToneBox.SelectedIndex, choosing);
    }

    // Presets come first, then the user's curves, then the disabled entry for any other curve.
    private int Tones => BandEditor.PresetNames.Length + curves.Length;
    private int ToneOf(Curve curve)
    {
        int preset = BandEditor.PresetOf(curve);
        if (preset >= 0) return preset;
        int own = Array.FindIndex(curves, c => c.Curve == curve);
        return own >= 0 ? BandEditor.PresetNames.Length + own : Tones;
    }

    /// <summary>Puts a tone into the editor and applies it if nothing needs the user's attention first.</summary>
    private async Task<bool> ChooseAsync(int index, bool apply)
    {
        if (index < 0 || index >= Tones) return false;
        if (index < BandEditor.PresetNames.Length) Editor.SelectPreset(index);
        else Editor.Stage(curves[index - BandEditor.PresetNames.Length].Curve);
        if (!apply || host.CurveChanged || Editor.Ready() is not { } curve) return false;
        await SubmitAsync(sound => new SetCurve(sound, curve));
        return failure == null && !host.CurveChanged;
    }

    private async Task ChooseFromTrayAsync(int index, Action open)
    {
        if (!CanChange || Live?.Eq is not { } current) return;
        // The headset may hold this curve under another name, for example as a preset.
        bool same = ToneOf(current) == index || curves.ElementAtOrDefault(index - BandEditor.PresetNames.Length)?.Curve == current;
        if (same && !host.CurveChanged) return;
        if (!await ChooseAsync(index, true))
        {
            DeviceTab.IsChecked = true;
            open();
        }
    }

    private void SyncTone()
    {
        syncingTone = true;
        ToneBox.SelectedIndex = !host.IsSimulator ? ToneOf(Editor.ToCurve()) : Editor.DemoPreset is >= 0 and var preset ? preset : Tones;
        syncingTone = false;
    }

    internal void UseGlass(bool enabled)
    {
        if (glass == enabled) return;
        glass = enabled;
        Render();
    }

    private ResourceDictionary? words;

    private void Paint()
    {
        bool dark = host.Dark, hc = SystemParameters.HighContrast;
        int through = glass && !hc ? tint ?? host.Settings.Transparency : 0;
        if (palette == (dark, hc, through)) return;
        palette = (dark, hc, through);
        static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        void Set(string key, string light, string night, Brush accessible) =>
            Resources[key] = hc ? accessible : new SolidColorBrush(ColorOf(dark ? night : light));

        // Even the clearest setting keeps enough tint for the text to stay readable.
        string alpha = ((int)Math.Round(255 * (1 - .7 * through / 100))).ToString("X2", CultureInfo.InvariantCulture);
        Set("Paper", through > 0 ? $"#{alpha}F9F9F8" : "#F5F4F0", through > 0 ? $"#{alpha}141516" : "#1B1C1E", SystemColors.WindowBrush);
        Set("Hover", "#11000000", "#19FFFFFF", SystemColors.ControlBrush);
        Set("Panel", "#FCFBF8", "#232527", SystemColors.WindowBrush);
        Set("Float", "#F2FCFBF8", "#F2232527", SystemColors.WindowBrush);
        Set("Edge", "#35000000", "#40FFFFFF", SystemColors.WindowTextBrush);
        Set("Line", "#1C000000", "#24FFFFFF", SystemColors.WindowTextBrush);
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
                // In one step: every change of Resources makes WPF walk through the whole window.
                var next = new ResourceDictionary();
                foreach (var key in Words.Keys) next[key] = T(key);
                if (words == null) Resources.MergedDictionaries.Add(next);
                else Resources.MergedDictionaries[Resources.MergedDictionaries.IndexOf(words)] = next;
                words = next;
                LanguageBox.ItemsSource = new[] { T("English"), T("Russian"), T("Chinese") };
                Output.ItemsSource = new[] { new ComboBoxItem { Content = T("GainHigh") },
                    new ComboBoxItem { Content = T("GainMid") }, new ComboBoxItem { Content = T("GainLow"), IsEnabled = false } };
                ThemeBox.ItemsSource = Enum.GetNames<Theme>().Select(T).ToArray();
                Choices.ItemsSource = Enum.GetNames<Scenario>().Select(T).ToArray();
            }
            var own = host.IsSimulator ? [] : host.Curves.OrderBy(c => c.Name, StringComparer.Create(Culture, true)).ToArray();
            if (translated || !own.SequenceEqual(curves))
            {
                curves = own;
                ToneBox.ItemsSource = ToneNames().Select(name => new ComboBoxItem { Content = name })
                    .Append(new ComboBoxItem { Content = T("Custom"), IsEnabled = false }).ToArray();
                ListCurves();
            }
            LanguageBox.SelectedIndex = Preferences.Languages.IndexOf(settings.Language);
            ThemeBox.SelectedIndex = (int)settings.Theme;
            Choices.SelectedIndex = (int)host.Scenario;
            Logging.IsChecked = settings.Diagnostics;
            TrayOption.IsChecked = settings.CloseToTray;
            BatteryOption.IsChecked = settings.LowBattery;
            if (tint == null) TransparencyOption.Value = settings.Transparency;
            TransparencyOption.IsEnabled = glass;
            TransparencyHint.Visibility = Show(!glass);
            var startup = Startup?.State;
            StartupBox.Visibility = Show(startup != null);
            StartupOption.IsChecked = startup == AutostartState.On;
            StartupHint.Visibility = Show(startup is AutostartState.Moved or AutostartState.Blocked);
            StartupHint.Text = T(startup == AutostartState.Moved ? "StartupMoved" : "StartupBlocked");
            Notice.Text = string.Join("\n", Notices());
            Notice.Visibility = Show(Notice.Text.Length > 0);

            bool sim = host.IsSimulator;
            var sound = Live;
            target = host.State.Target;
            bool hasEq = sound?.Eq != null;
            ShowDevices();
            ShowDeviceSettings();
            if (translated) TranslateInspector();
            bool hasMic = sim || Can.NoiseReduction != Support.Unsupported || (sound?.Microphone ?? host.State.Endpoints?.Microphone) != null;
            if (!sim && !hasEq && ProfileTab.IsChecked == true || !hasMic && MicTab.IsChecked == true) DeviceTab.IsChecked = true;
            MicTab.Visibility = Show(hasMic);
            Editor.Limits = Shown?.Model.Equalizer ?? EqualizerLimits.TenBand;
            DeviceBar.Visibility = Physical.Visibility = Show(!sim);
            Editor.IsEnabled = sim ? CanApply : CanChange && hasEq;
            Editor.Visibility = Show(sim || hasEq);
            Badge.Visibility = Show(sim);
            FitPlot();
            Editor.Sync(sim, translated);
            if (!sim) Editor.LoadHardware(sound?.Eq, translated,
                host.State.Identity is { } unit ? unit.InstanceId + " " + unit.StableKey : null);
            SyncTone();
            DemoProfiles.Visibility = Show(sim);
            JsonProfiles.Visibility = Show(!sim);
            ProfileTab.Visibility = Show(sim || hasEq);
            ToneBox.Visibility = Editor.Visibility;
            ToneBox.IsEnabled = Editor.IsEnabled;
            Simulated.Visibility = Show(sim && diagnostics);
            DeviceSection.Text = T(sim ? "Control" : "Connection");
            var state = host.State;
            var reading = state.Confirmed;
            bool current = !state.Stale && state.Status == Connection.Connected && reading?.Linked == true;
            string message = MessageOf(state);
            Status.Text = message;
            Signal.Fill = SystemParameters.HighContrast ? SystemColors.WindowTextBrush :
                new SolidColorBrush(current && state.Error == Fault.None ? Color.FromRgb(62, 146, 115) : Color.FromRgb(168, 133, 75));
            bool present = state.Identity != null;
            bool wired = state.Error == Fault.Wired;
            ReceiverTitle.Text = wired ? message : present ? T("Found") :
                state.Status == Connection.Disconnected ? T("NotFound") : message;
            ReceiverHint.Text = T(wired ? "WiredHelp" : !present ? "PlugIn" : current ? "ReceiverLinked" : "Passive");
            ReceiverHint.Visibility = Show(present || state.Status == Connection.Disconnected);
            RefreshButton.IsEnabled = Retry.IsEnabled = !applying && !state.Saving && state.Status is not
                (Connection.Discovering or Connection.Connecting or Connection.Reconnecting or Connection.Suspended);
            Charge.Visibility = Visibility.Collapsed;
            if (current && reading is { Capabilities.Battery: Support.Supported, BatteryPercent: int percent and >= 0 and <= 100 })
            {
                Charge.Visibility = Visibility.Visible;
                Percent.Text = (percent / 100.0).ToString("P0", Culture);
                Cell.Width = 21 * percent / 100d;
            }

            RenderSound(sound, state.Endpoints, message);
            trayPanel?.Update(this, sim, sim ? [] : ToneNames(), sound?.Eq is { } confirmed ? ToneOf(confirmed) : -1, CanChange && hasEq);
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
            Choices.IsEnabled = !applying && state.Pending == null;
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
        if (failure == "ImportSkipped" && skipped != null) yield return skipped;
    }

    private void RenderSound(Sound? sound, Sound? endpoints, string message)
    {
        bool sim = host.IsSimulator;
        var state = host.State;
        UnavailablePanel.Visibility = Show(!sim && sound?.Eq == null);
        // After a fault the last capabilities are still there, and a refresh has to stay possible.
        bool none = sound != null && Can.Equalizer == Support.Unsupported;
        UnavailableText.Text = sound == null ? message : T(none ? "NoEqualizer" : "EqUnavailable");
        Retry.Visibility = Show(!none);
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
        NotListed.Visibility = Show(state.Identity == null && CanInspect);
        UnavailableHelp.Visibility = Show(help != null);
        UnavailableHelp.Text = help == null ? "" : T(help);

        // Controls always show the confirmed value. A click becomes visible only after readback.
        Enc.IsChecked = sound?.Enc == true;
        Indicator.IsChecked = sound?.Led == true;
        Prompts.IsChecked = sound?.Prompts?.Enabled == true;
        Output.SelectedIndex = sound?.Gain is { } gain ? (int)gain : -1;
        void Row(Border row, CheckBox box, string label, Support support, object? value)
        {
            row.Visibility = Show(support != Support.Unsupported);
            // An unread switch looks like one that is off.
            box.Content = T(label) + (sound != null && value == null ? " · " + T("NotReported") : "");
        }
        Row(EncRow, Enc, "EncLabel", Can.NoiseReduction, sound?.Enc);
        Row(IndicatorRow, Indicator, "IndicatorLabel", Can.Indicator, sound?.Led);
        Row(PromptsRow, Prompts, "PromptsLabel", Can.Prompts, sound?.Prompts);
        GainRow.Visibility = Show(Can.Gain != Support.Unsupported);
        NoiseHint.Visibility = Show(Shown?.Model.Kind is null or DeviceKind.Headset);
        Enc.IsEnabled = Idle && Can.NoiseReduction == Support.Supported;
        Indicator.IsEnabled = Idle && Can.Indicator == Support.Supported;
        Prompts.IsEnabled = Idle && Can.Prompts == Support.Supported;
        Output.IsEnabled = Idle && Can.Gain == Support.Supported;
        ImportEq.IsEnabled = Editor.IsEnabled;
        ExportEq.IsEnabled = sound?.Eq != null;
        SaveCurve.IsEnabled = CanSaveCurve();
        foreach (var row in CurveList.Children.OfType<Border>())
            ((DockPanel)row.Child).Children.OfType<Button>().Last().IsEnabled = Editor.IsEnabled;

        MicInfo.Text = T(sim ? "MicDemo" : sound == null ? "MicOffline" : Can.NoiseReduction == Support.Unsupported ? "MicWindows" : sound.Enc == null ? "MicUnknown" : "MicHelp");
        Firmware.Text = sound == null ? "" : T("FirmwareLabel") + " " + (sound.Firmware ?? "—") +
            (ReadOnly ? " · " + T("ReadOnlyFirmware") : "");
        Firmware.Visibility = Show(sound != null);
        ShowLevel(Playback, "PlaybackLevel", sound?.Playback ?? endpoints?.Playback);
        ShowLevel(MicLevel, "MicrophoneLevel", sound?.Microphone ?? endpoints?.Microphone);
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
                    if (Confirm(profile.Name, T("ConfirmDelete")))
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
        foreach (var (tab, page) in new[] { (DeviceTab, DevicePage), (MicTab, MicPage), (ProfileTab, ProfilesPage), (SettingsTab, SettingsPage) })
        {
            page.Visibility = Show(sender == tab);
            if (sender == tab) Motion.Run(page, OpacityProperty);
        }
        LeaveInspector();
        if (sender == ProfileTab) Preset.Value = Level.Value;
        Scroller.ScrollToHome();
    }

    private async void SettingsChanged(object sender, RoutedEventArgs e)
    {
        if (!updating) await SaveSettingsAsync();
    }

    private void TransparencyChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updating) return;
        tint = (int)e.NewValue;
        Paint();
        settle.Stop();
        settle.Start();
    }

    /// <summary>Call before exit. Hands over a slider value that still waits for the end of the movement.</summary>
    internal void Flush()
    {
        if (!settle.IsEnabled) return;
        settle.Stop();
        _ = SaveSettingsAsync();
    }

    private async Task SaveSettingsAsync()
    {
        await RunAsync(() => host.ConfigureAsync(new(Preferences.Languages[LanguageBox.SelectedIndex],
            (Theme)ThemeBox.SelectedIndex, TrayOption.IsChecked == true, Logging.IsChecked == true, BatteryOption.IsChecked == true,
            (int)TransparencyOption.Value)));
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

    private Task SubmitAsync(Func<Sound, Change> create) => SubmitAsync(create, target);

    private async Task SubmitAsync(Func<Sound, Change> create, DeviceTarget? target)
    {
        if (!Idle || Live is not { } sound || create(sound) with { Target = target } is not { } change ||
            change.In(Can) != Support.Supported)
        {
            Render();
            return;
        }
        applying = true;
        Render();
        string? interrupted = null;
        try
        {
            await RunAsync(async () =>
            {
                try { await host.SubmitAsync(change); }
                catch (DeviceException e) when (e.Fault == Fault.Changed && change is SetCurve wanted)
                {
                    // Show the curve found in the headset first, then offer the wanted one as a draft.
                    Render();
                    if (change.Target?.InstanceId == this.target?.InstanceId) Editor.Stage(wanted.Value);
                }
                catch (DeviceException e) when (e.Fault is Fault.Restored or Fault.Uncertain) { interrupted = "Interrupted"; }
                catch (OperationCanceledException) { interrupted = "NotSent"; }
            });
            failure ??= interrupted;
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
        // The question lets other events through, so the answer counts only for the device it was asked about.
        var asked = target;
        if (next == OutputGain.High && !Confirm(T("GainLabel"), T("ConfirmGain")))
        {
            Render();
            return;
        }
        await SubmitAsync(sound => new SetGain(sound, next), asked);
    }

    private async void ProfileFile(object sender, RoutedEventArgs e)
    {
        if (sender == ExportEq)
        {
            if (Live?.Eq != null) await RunAsync(() => host.ExportCurveAsync(Editor.ToCurve()));
            return;
        }
        ImportedCurve? file = null;
        await RunAsync(async () =>
        {
            file = await host.ImportCurveAsync();
            if (file == null) return;
            if (!CanChange || Live?.Eq == null) throw new DeviceException(Fault.Busy);
            Editor.Stage(file.Curve);
            CurveName.Text = file.Name;
            DeviceTab.IsChecked = true;
        }, "ImportFailed");
        if (failure != null || file is not { Skipped.Count: > 0 }) return;
        failure = "ImportSkipped";
        skipped = string.Join("\n", file.Skipped);
        Render();
    }

    private IEnumerable<string> ToneNames() => BandEditor.PresetNames.Select(T).Concat(curves.Select(c => c.Name));

    private void ListCurves()
    {
        CurveList.Children.Clear();
        foreach (var curve in curves)
        {
            var row = new DockPanel();
            Button Add(string key, Func<Task> action)
            {
                var button = new Button { Content = T(key), Margin = new(8, 0, 0, 0) };
                AutomationProperties.SetName(button, T(key) + " " + curve.Name);
                button.Click += async (_, _) => await action();
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
                return button;
            }
            Add("Delete", async () =>
            {
                if (Confirm(curve.Name, T("ConfirmDelete"))) await RunAsync(() => host.DeleteCurveAsync(curve.Id));
            });
            Add("Rename", () => { Rename(row, curve); return Task.CompletedTask; });
            Add("Apply", async () =>
            {
                DeviceTab.IsChecked = true;
                await ChooseAsync(BandEditor.PresetNames.Length + Array.IndexOf(curves, curve), true);
            });
            row.Children.Add(new TextBlock { Text = curve.Name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            CurveList.Children.Add(new Border { Style = (Style)Resources["Box"], Child = row });
        }
    }

    private void Rename(DockPanel row, SavedCurve curve)
    {
        if (row.Children[^1] is TextBox) return;
        var label = row.Children[^1];
        var box = new TextBox { Text = curve.Name, MaxLength = 64 };
        box.SetResourceReference(BackgroundProperty, "Hover");
        AutomationProperties.SetName(box, T("ProfileName") + " " + curve.Name);
        void Close()
        {
            if (row.Children[^1] != box) return;
            row.Children.Remove(box);
            row.Children.Add(label);
        }
        box.LostKeyboardFocus += (_, e) => { if (!BandEditor.IsMenu(e.NewFocus)) Close(); };
        box.KeyDown += async (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            string name = box.Text;
            Close();
            if (e.Key == Key.Enter) await RunAsync(() => host.RenameCurveAsync(curve.Id, name), "NameTaken");
        };
        row.Children.Remove(label);
        row.Children.Add(box);
        box.Focus();
        box.SelectAll();
    }

    private SavedCurve? Namesake() => host.Curves.FirstOrDefault(c =>
        StringComparer.OrdinalIgnoreCase.Equals(c.Name, CurveName.Text.Trim()));
    private bool CanSaveCurve() => Live?.Eq != null && !string.IsNullOrWhiteSpace(CurveName.Text) && CurveName.Text.Trim().Length <= 64 &&
        !CurveName.Text.Any(char.IsControl) && (host.Curves.Count < LocalStore.Limit || Namesake() != null);

    private void CurveNameChanged(object sender, TextChangedEventArgs e) => SaveCurve.IsEnabled = CanSaveCurve();

    private async void SaveCurveClicked(object sender, RoutedEventArgs e)
    {
        if (!CanSaveCurve() || Namesake() is { } old && !Confirm(old.Name, T("ConfirmReplace"))) return;
        await RunAsync(() => host.SaveCurveAsync(CurveName.Text.Trim(), Editor.ToCurve()));
        if (failure == null && !host.StorageError) CurveName.Clear();
    }

    private async void StartupToggled(object sender, RoutedEventArgs e)
    {
        if (updating || Startup is not { } startup) return;
        bool on = StartupOption.IsChecked == true;
        await RunAsync(() => { startup.Set(on); return Task.CompletedTask; });
    }

    private bool IsReplacement() => host.Profiles.Any(p =>
        StringComparer.OrdinalIgnoreCase.Equals(p.Name, ProfileName.Text.Trim()));
    private bool ValidName() => host.IsSimulator && !string.IsNullOrWhiteSpace(ProfileName.Text)
        && !ProfileName.Text.Any(char.IsControl) && (host.Profiles.Count < 128 || IsReplacement());

    private void NameChanged(object sender, TextChangedEventArgs e) => SaveButton.IsEnabled = ValidName();

    private async void SaveClicked(object sender, RoutedEventArgs e)
    {
        if (!ValidName()) return;
        if (IsReplacement() && !Confirm(ProfileName.Text.Trim(), T("ConfirmReplace"))) return;
        SaveButton.IsEnabled = false;
        await RunAsync(() => host.SaveProfileAsync(ProfileName.Text.Trim(), (int)Preset.Value));
        if (failure == null && !host.StorageError) ProfileName.Clear();
    }

    private async void ApplyClicked(object sender, RoutedEventArgs e) => await ApplyAsync((int)Level.Value);
    private async void RefreshClicked(object sender, RoutedEventArgs e) => await RunAsync(host.RefreshAsync);
    private async void ExportClicked(object sender, RoutedEventArgs e) => await RunAsync(host.ExportAsync);
}
