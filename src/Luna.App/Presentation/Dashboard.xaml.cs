using System;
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
    private bool updating, failed, applying, switching;
    private string? language;
    private (bool Dark, bool Contrast)? palette;
    private DeviceState? previous;
    private Profile[] shown = [];
    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    private string T(string key) => Words.Get(key, host.Settings.Language == "ru");
    private CultureInfo Culture => CultureInfo.GetCultureInfo(host.Settings.Language);
    private string ValueText(int value) => value.ToString(Culture);
    private bool CanApply => host.IsSimulator && !switching && !applying &&
        host.State is { Status: Connection.Connected, Stale: false, Pending: null,
            Confirmed: { Linked: true, Capabilities.DemoLevel: Support.Supported, DemoLevel: >= 0 and <= 100 } };

    public Dashboard(IDashboardHost host)
    {
        this.host = host;
        InitializeComponent();
        DeviceTab.IsChecked = true;
        SizeChanged += (_, _) => Editor.Plot.Height = Math.Clamp(ActualHeight - 376, 174, 480);
        Loaded += (_, _) => { host.Changed += Render; Render(); };
        Unloaded += (_, _) => host.Changed -= Render;
        Render();
    }

    private TrayPanel? trayPanel;

    public TrayPanel CreateTrayPanel(Action open, Action exit)
    {
        trayPanel = new TrayPanel(open, exit);
        Render();
        return trayPanel;
    }

    public void RefreshTrayPanel() => Render();

    private void Paint()
    {
        bool dark = host.Dark, hc = SystemParameters.HighContrast;
        if (palette == (dark, hc)) return;
        palette = (dark, hc);
        static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        void Set(string key, string light, string night, Brush accessible) =>
            Resources[key] = hc ? accessible : new SolidColorBrush(ColorOf(dark ? night : light));

        Set("Paper", "#F5F4F0", "#1B1C1E", SystemColors.WindowBrush);
        Set("Panel", "#FCFBF8", "#232527", SystemColors.WindowBrush);
        Set("Edge", "#DAD8D2", "#404244", SystemColors.WindowTextBrush);
        Set("Ink", "#212220", "#F2F0EA", SystemColors.WindowTextBrush);
        Set("Muted", "#60615C", "#B9B9B4", SystemColors.WindowTextBrush);
        Set("Accent", "#B33120", "#FF806B", SystemColors.HighlightBrush);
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
                LanguageBox.ItemsSource = new[] { T("English"), T("Russian") };
                ThemeBox.ItemsSource = Enum.GetNames<Theme>().Select(T).ToArray();
                Choices.ItemsSource = Enum.GetNames<Scenario>().Select(T).ToArray();
            }
            LanguageBox.SelectedIndex = language == "ru" ? 1 : 0;
            ThemeBox.SelectedIndex = (int)settings.Theme;
            Choices.SelectedIndex = (int)host.Scenario;
            Logging.IsChecked = settings.Diagnostics;
            TrayOption.IsChecked = settings.CloseToTray;
            Notice.Visibility = Show(failed || host.StorageError);
            Notice.Text = T(host.StorageError ? "Storage" : "Failure");

            bool sim = host.IsSimulator;
            if (!sim && ProfileTab.IsChecked == true) DeviceTab.IsChecked = true;
            DeviceBar.Visibility = Physical.Visibility = Show(!sim);
            Editor.Visibility = Show(sim);
            Editor.IsEnabled = CanApply;
            Editor.Sync(sim, translated);
            Badge.Visibility = Simulated.Visibility = ProfileTab.Visibility = Show(sim);
            DeviceSection.Text = T(sim ? "Control" : "Connection");
            var state = host.State;
            var reading = state.Confirmed;
            bool current = !state.Stale && state.Status == Connection.Connected && reading?.Linked == true;
            string message = state switch
            {
                { Error: not Fault.None } => T(state.Error.ToString()),
                { Status: Connection.Connected, Stale: true } => T("Stale"),
                { Status: Connection.Connected } when !current => T("LinkUnknown"),
                _ => T(state.Status.ToString())
            };
            Status.Text = message;
            Signal.Fill = SystemParameters.HighContrast ? SystemColors.WindowTextBrush :
                new SolidColorBrush(current && state.Error == Fault.None ? Color.FromRgb(62, 146, 115) : Color.FromRgb(168, 133, 75));
            bool present = state.Identity != null;
            ReceiverTitle.Text = present ? T("Found") :
                state.Status == Connection.Disconnected ? T("NotFound") : message;
            ReceiverHint.Text = present ? T("Passive") : T("PlugIn");
            ReceiverHint.Visibility = Show(present || state.Status == Connection.Disconnected);
            LaunchButton.IsEnabled = LeaveButton.IsEnabled = !switching && !applying && state.Status != Connection.Suspended;
            RefreshButton.IsEnabled = !switching && !applying && state.Status is not
                (Connection.Discovering or Connection.Connecting or Connection.Reconnecting or Connection.Suspended);
            Charge.Visibility = Visibility.Collapsed;
            if (current && reading is { Capabilities.Battery: Support.Supported, BatteryPercent: int percent and >= 0 and <= 100 })
            {
                Charge.Visibility = Visibility.Visible;
                Percent.Text = T("Battery") + "  " + (percent / 100.0).ToString("P0", Culture);
                Cell.Width = 21 * percent / 100d;
            }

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

    private async Task RunAsync(Func<Task> operation)
    {
        failed = false;
        try { await operation(); }
        catch (OperationCanceledException) { /* Replaced session or shutdown. */ }
        catch (Exception error) when (error is not OutOfMemoryException) { failed = true; }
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
        await RunAsync(() => host.ConfigureAsync(new(LanguageBox.SelectedIndex == 1 ? "ru" : "en",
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
        if (!failed && !host.StorageError) ProfileName.Clear();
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
