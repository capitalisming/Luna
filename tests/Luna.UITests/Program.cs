using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Luna.App;
using Luna.App.Presentation;
using Luna.Core;

namespace Luna.UITests;

internal sealed class TestHost : IDashboardHost
{
    private static DeviceState Connected() => new(Connection.Connected,
        new(0, 0, "Test", "Test", "sim", "test", Transport.Simulation, 0),
        new(true, new(Support.Supported, Support.Supported), 76, 40), Stale: false);

    public DeviceState State { get; private set; } = Connected();
    public IReadOnlyList<DeviceEntry> Devices { get; set; } = [];
    public List<string> Selected { get; } = [];
    public Task SelectDeviceAsync(string instanceId) { Selected.Add(instanceId); return Task.CompletedTask; }
    public List<(string Id, string? Name, bool? LowBattery)> DeviceSettings { get; } = [];
    public Task ConfigureDeviceAsync(string instanceId, string? name, bool? lowBattery)
    {
        DeviceSettings.Add((instanceId, name, lowBattery));
        return Task.CompletedTask;
    }
    public IReadOnlyList<UnknownDevice> Unknown { get; set; } = [];
    public Luna.Devices.Inspection.IDiagnosticInspector? Diagnostics { get; set; }
    public Func<Task<IReadOnlyList<UnknownDevice>>>? Inspecting { get; set; }
    public Task<IReadOnlyList<UnknownDevice>> InspectAsync() => Inspecting?.Invoke() ?? Task.FromResult(Unknown);
    public bool IsSimulator { get; private set; } = true;
    public Scenario Scenario { get; private set; }
    public Preferences Settings { get; private set; } = new("ru", Theme.Light);
    public bool Dark => Settings.Theme == Theme.Dark;
    public IReadOnlyList<Profile> Profiles { get; private set; } = [];
    public bool StorageError => false;
    public int Commands { get; private set; }
    public int Configurations { get; private set; }
    public event Action? Changed;

    public bool CurveChanged { get; set; }
    public int Verifications { get; private set; }
    public Action? OnVerify, OnSubmit;
    public Task VerifyCurveAsync()
    {
        Verifications++;
        OnVerify?.Invoke();
        return Task.CompletedTask;
    }

    public void Publish(DeviceState next)
    {
        State = next;
        Changed?.Invoke();
    }

    public List<Change> Submitted { get; } = [];
    public Exception? SubmitFailure { get; set; }
    public Curve? Imported { get; set; }
    public string[] Skipped { get; set; } = [];
    public string ImportName { get; set; } = "file";
    public Exception? ImportFailure { get; set; }
    public List<Curve> Exported { get; } = [];

    // Publishing a new state stays with the test: a submit alone confirms nothing.
    public Task SubmitAsync(Change change)
    {
        Submitted.Add(change);
        OnSubmit?.Invoke();
        return SubmitFailure == null ? Task.CompletedTask : Task.FromException(SubmitFailure);
    }

    public Task<ImportedCurve?> ImportCurveAsync() => ImportFailure != null
        ? Task.FromException<ImportedCurve?>(ImportFailure)
        : Task.FromResult(Imported == null ? null : new ImportedCurve(ImportName, Imported, Skipped));

    public IReadOnlyList<SavedCurve> Curves { get; private set; } = [];
    public List<(string Name, Curve Curve)> SavedCalls { get; } = [];
    public List<(Guid Id, string Name)> Renames { get; } = [];
    public List<Guid> Deleted { get; } = [];

    public void Store(params SavedCurve[] curves)
    {
        Curves = curves;
        Changed?.Invoke();
    }

    public Task SaveCurveAsync(string name, Curve curve)
    {
        SavedCalls.Add((name, curve));
        Store([.. Curves.Where(c => !StringComparer.OrdinalIgnoreCase.Equals(c.Name, name.Trim())),
            new(Guid.NewGuid(), name.Trim(), curve, DateTimeOffset.UnixEpoch)]);
        return Task.CompletedTask;
    }

    // Refuses like the real host: an invalid name or one used by another curve.
    public Task RenameCurveAsync(Guid id, string name)
    {
        Renames.Add((id, name));
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 64 || name.Any(char.IsControl) ||
            Curves.Any(c => c.Id != id && StringComparer.OrdinalIgnoreCase.Equals(c.Name, name.Trim())))
            return Task.FromException(new DeviceException(Fault.Invalid));
        Store([.. Curves.Select(c => c.Id == id ? c with { Name = name.Trim() } : c)]);
        return Task.CompletedTask;
    }

    public Task DeleteCurveAsync(Guid id)
    {
        Deleted.Add(id);
        Store([.. Curves.Where(c => c.Id != id)]);
        return Task.CompletedTask;
    }

    public Task ExportCurveAsync(Curve curve)
    {
        Exported.Add(curve);
        return Task.CompletedTask;
    }

    public void UsePhysical(DeviceState state)
    {
        IsSimulator = false;
        Publish(state);
    }
    public Task RefreshAsync()
    {
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    // Test only: the application picks its mode at start, the checks switch this fake at will.
    public Task SwitchModeAsync()
    {
        IsSimulator = !IsSimulator;
        Publish(IsSimulator ? Connected() : new(Connection.Unavailable,
            new(0, 0, "Test", "Test", "test", "test", Transport.UsbHid, 4), Error: Fault.LinkUnknown));
        return Task.CompletedTask;
    }

    public Task SimulateAsync(Scenario scenario)
    {
        Scenario = scenario;
        Publish(scenario == Scenario.Absent ? new() : Connected());
        return Task.CompletedTask;
    }

    public Task ApplyAsync(int level)
    {
        Commands++;
        Publish(State with { Confirmed = State.Confirmed! with { DemoLevel = level } });
        return Task.CompletedTask;
    }

    public Task SaveProfileAsync(string name, int level)
    {
        Profiles = [new(Guid.NewGuid(), name, "sim", level, DateTimeOffset.UnixEpoch), ..Profiles];
        return RefreshAsync();
    }

    // Set to keep a write of the settings running.
    public Task? Saving { get; set; }
    public Task ConfigureAsync(Preferences settings)
    {
        Configurations++;
        Settings = settings;
        RefreshAsync();
        return Saving ?? Task.CompletedTask;
    }

    public Task DeleteProfileAsync(Guid id) => throw new NotSupportedException();
    public Task ExportAsync() => throw new NotSupportedException();
}

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // --part 2/4 runs every fourth group, so that four processes can share the work. Without it everything runs.
        int part = 1, parts = 1;
        if (args is ["--gallery", var folder, ..]) return Gallery.Run(folder, args.ElementAtOrDefault(2) ?? "");
        if (args is ["--part", var share])
        {
            if (share.Split('/') is not [var a, var b] || !int.TryParse(a, out part) || !int.TryParse(b, out parts) || part < 1 || part > parts) return 2;
        }
        else if (args.Length > 0) return 2;
        // Takes a few seconds, so it runs beside the other checks.
        var hidden = part == 1 ? HiddenStartCheck.Start() : null;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var host = new TestHost();
        var view = new Dashboard(host, diagnostics: true);
        var window = new Window
        {
            Content = view, ShowInTaskbar = false, ShowActivated = false, Width = 900, Height = 700,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = SystemParameters.VirtualScreenLeft - 1500
        };

        T Get<T>(string name) where T : FrameworkElement => (T)view.FindName(name);
        void Select(string tab) => Get<RadioButton>(tab).IsChecked = true;
        void Click(string name)
        {
            var button = Get<Button>(name);
            if (!button.IsEnabled || !button.IsVisible) throw new InvalidOperationException(name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Button ProfileAction()
        {
            var card = (Border)Get<StackPanel>("SavedProfiles").Children[0];
            return ((DockPanel)card.Child).Children.OfType<Button>().Single(b => b.Tag is Profile);
        }
        int passed = 0;
        void Check(bool valid, string name)
        {
            if (!valid) throw new InvalidOperationException(name);
            Console.WriteLine($"PASS {++passed}: {name}");
        }
        void Paint(string? file = null, double scale = 1)
        {
            view.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)(view.ActualWidth * scale), (int)(view.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            bitmap.Render(view);
            timer.Stop();
            if (file == null) return;
            Console.WriteLine($"{file} {bitmap.PixelWidth}x{bitmap.PixelHeight} render {timer.Elapsed.TotalMilliseconds:F1} ms");
            if (Environment.GetEnvironmentVariable("LUNA_UI_CAPTURE") != "1") return;
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = System.IO.File.Create(System.IO.Path.Combine(AppContext.BaseDirectory, file + ".png"));
            png.Save(stream);
        }

        try
        {
#pragma warning disable WPF0001
            window.ThemeMode = ThemeMode.Light;
            window.Show();
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Paint();
            if (Environment.GetEnvironmentVariable("LUNA_UI_CAPTURE") == "1") BrandAssets.Export(view);
            int opens = 0, exits = 0;
            var tray = view.CreateTrayPanel(() => opens++, () => exits++);
            ((Button)tray.FindName("OpenButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(opens == 1 && exits == 0 && ((TextBlock)tray.FindName("BatteryText")).Text.Contains("76"), "tray routing and battery");
            var editor = Get<BandEditor>("Editor");
            T Field<T>(string name) where T : FrameworkElement => (T)editor.FindName(name);
            void Press(string name) => Field<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Enter(string name, string value)
            {
                var field = Field<TextBox>(name);
                field.Text = value;
                field.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(
                    System.Windows.Input.Keyboard.PrimaryDevice, 0, field, editor)
                    { RoutedEvent = System.Windows.Input.Keyboard.LostKeyboardFocusEvent });
            }
            var plot = Field<BandPlot>("Plot");
            Check(plot.BandCount == 10 && editor.FindName("Selector") == null, "direct selection of ten markers");
            void GraphKey(System.Windows.Input.Key key)
            {
                plot.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(plot), 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent });
            }
            GraphKey(System.Windows.Input.Key.Right);
            Check(plot.SelectedBand == 8 && Field<TextBox>("Frequency").Text == "4100", "right selects adjacent point");
            GraphKey(System.Windows.Input.Key.Left);
            Check(plot.SelectedBand == 7 && Field<TextBox>("Frequency").Text == "2000", "left restores selection");
            Check(Math.Abs(plot.ResponseAt(2000) - 2.5) < .6, "studio response");
            Get<ComboBox>("ToneBox").SelectedIndex = 0;
            Check(Math.Abs(plot.ResponseAt(2000)) < 1e-8, "neutral response");
            Enter("Gain", "2,5");
            Enter("Q", "1.4");
            Check(Math.Abs(plot.ResponseAt(2000) - 2.5) < 1e-8, "peak centre equals gain");
            GraphKey(System.Windows.Input.Key.Space);
            Check(Math.Abs(plot.ResponseAt(2000)) < 1e-8, "space bypasses filter");
            GraphKey(System.Windows.Input.Key.Space);
            Press("Undo");
            Press("Undo");
            Check(plot.ResponseAt(1800) > plot.ResponseAt(500), "peak flanks");
            Paint("ru-light");
            Check(Field<TextBox>("Gain").Text == "+2,5" && Field<TextBox>("Q").Text == "1,40", "localized values");
            Enter("Frequency", "20001");
            Check(Field<TextBlock>("Error").IsVisible && Field<TextBox>("Frequency").Text == "2000", "invalid frequency rejected");
            Press("Undo");
            Check(Field<TextBox>("Q").Text == "1,00", "undo quality");
            Press("Redo");
            Check(Field<TextBox>("Q").Text == "1,40", "redo quality");
            Press("Remember");
            Press("Reset");
            Check(!Field<Button>("Reset").IsEnabled && host.Commands == 0, "reset draft only");
            Press("Undo");
            Check(Field<TextBox>("Gain").Text == "+2,5", "undo reset");
            Enter("Gain", "1");
            Press("Recall");
            Check(Field<TextBox>("Gain").Text == "+2,5" && host.Commands == 0, "restore snapshot locally");
            Get<Expander>("Simulated").IsExpanded = true;
            Paint();
            Select("MicTab");
            Paint("mic");
            Check(Get<StackPanel>("MicPage").IsVisible && !editor.IsVisible, "microphone page");
            Select("DeviceTab");
            var paper = ((SolidColorBrush)view.Resources["Paper"]).Color;
            Check(Get<TextBlock>("Status").Text == "Подключено" && Get<Border>("Badge").IsVisible, "Russian simulator");
            Check(Get<TextBlock>("Percent").Text.Contains("76"), "battery");
            Get<Slider>("Level").Value = 87;
            Check(host.Commands == 0 && host.State.Confirmed?.DemoLevel == 40, "draft only");
            Click("ApplyButton");
            Check(host.State.Confirmed?.DemoLevel == 87 && host.Commands == 1, "explicit apply");

            var confirmed = host.State;
            host.Publish(confirmed with { Pending = new(15) });
            Check(!Get<Slider>("Level").IsEnabled && Get<TextBlock>("ConfirmedText").Text.Contains("15"), "pending");
            host.Publish(confirmed with { Stale = true });
            Check(!Get<Slider>("Level").IsEnabled && !Get<StackPanel>("Charge").IsVisible, "stale");
            Check(((TextBlock)tray.FindName("BatteryText")).Text.Length == 0 && !editor.IsEnabled, "stale disables EQ and clears tray");
            host.Publish(confirmed);
            Select("ProfileTab");
            Get<TextBox>("ProfileName").Text = "   ";
            Check(!Get<Button>("SaveButton").IsEnabled, "blank profile");
            Get<TextBox>("ProfileName").Text = " Night ";
            Get<Slider>("Preset").Value = 32;
            Click("SaveButton");
            Paint();
            Check(host.Profiles.Single() is { Name: "Night", DemoLevel: 32 } && host.Commands == 1, "save without application");
            var apply = ProfileAction();
            Check(apply.IsEnabled && apply.IsVisible, "matching profile enabled");
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(host.State.Confirmed?.DemoLevel == 32 && host.Commands == 2 && Get<RadioButton>("DeviceTab").IsChecked == true, "apply profile");
            Get<ComboBox>("Choices").SelectedIndex = (int)Scenario.Absent;
            Check(host.Scenario == Scenario.Absent && !Get<Slider>("Level").IsEnabled, "detached");
            Select("ProfileTab");
            Check(!ProfileAction().IsEnabled, "profile disabled while absent");
            Select("DeviceTab");
            Select("SettingsTab");
            host.SwitchModeAsync();
            Select("DeviceTab");
            Paint("offline");
            Check(!editor.IsVisible && !editor.IsEnabled && view.FindName("LaunchButton") == null, "no offline EQ on physical device");
            Select("SettingsTab");
            Check(!host.IsSimulator && Get<StackPanel>("Physical").IsVisible && !Get<RadioButton>("ProfileTab").IsVisible, "inventory mode");
            Check(!Get<StackPanel>("Charge").IsVisible && !Get<Slider>("Level").IsVisible, "no invented hardware state");
            Select("SettingsTab");
            Get<ComboBox>("LanguageBox").SelectedIndex = 0;
            Get<ComboBox>("ThemeBox").SelectedIndex = (int)Theme.Dark;
            window.ThemeMode = ThemeMode.Dark;

            Paint("settings");
            Check(host.Settings.Language == "en" && Get<TextBlock>("Status").Text == "Headset link unknown", "English localization");
            Check(host.Dark && (SystemParameters.HighContrast || ((SolidColorBrush)view.Resources["Paper"]).Color != paper), "dark palette");
            Select("DeviceTab");
            Select("SettingsTab");
            host.SwitchModeAsync();
            Get<Expander>("Simulated").IsExpanded = false;
            Paint("en-dark", 1.25);
            Get<Expander>("Simulated").IsExpanded = true;
            Paint();
            Check(Field<TextBlock>("SaveLabel").Text == "Save", "fresh session has no saved snapshot");
            Check(!Field<Button>("Undo").IsEnabled && Field<TextBox>("Gain").Text == "+2.5", "clear history across sessions");
            Select("SettingsTab");
            host.SwitchModeAsync();
            Select("SettingsTab");
            Get<ComboBox>("ThemeBox").SelectedIndex = (int)Theme.System;
            Check(host.Settings.Theme == Theme.System, "system preference");
            Select("DeviceTab");
            window.Width = 640;
            window.Height = 470;
            Paint();
            Select("SettingsTab");
            host.SwitchModeAsync();
            Select("DeviceTab");
            window.ThemeMode = ThemeMode.Light;
#pragma warning restore WPF0001
            Get<Expander>("Simulated").IsExpanded = false;
            Paint("narrow", 2);
            Check(host.IsSimulator && host.Commands == 2 && Get<Border>("Badge").IsVisible, "no automatic profile");
            Select("ProfileTab");
            Paint("profiles");
            Check(ProfileAction().Content.Equals("Apply"), "profile translated after switch");
            Action[] groups =
            [
                () => PhysicalChecks.Run(window, Check),
                () => DesktopHostChecks.Run(Check),
                () => PreampChecks.Run(window, Check),
                () => PresetChecks.Run(window, Check),
                () => LanguageChecks.Run(window, Check),
                () => TabChecks.Run(window, Check),
                () => QuickPresetChecks.Run(window, Check),
                () => WiredChecks.Run(window, Check),
                () => CableHostChecks.Run(window, Check),
                () => InstanceChecks.Run(Check),
                () => CurveGuardChecks.Run(window, Check),
                () => SettingsUiChecks.Run(window, Check),
                () => HostCurveChecks.Run(Check),
                () => ProfileUiChecks.Run(window, Check),
                () => TrayChecks.Run(window, Check),
                () => AppearanceChecks.Run(window, Check),
                () => LayoutChecks.Run(window, Check),
                () => Stage3RegressionChecks.Run(window, Check),
                () => DeviceSwitchChecks.Run(window, Check),
                () => DeviceMenuChecks.Run(window, Check),
                () => CapabilityUiChecks.Run(window, Check),
                () => DiagnosticsUiChecks.Run(window, Check),
            ];
            for (int i = part - 1; i < groups.Length; i += parts)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                groups[i]();
                Console.WriteLine($"Group {i + 1} of {groups.Length} took {clock.Elapsed.TotalSeconds:F1} s");
            }
            if (hidden != null) HiddenStartCheck.Finish(hidden, Check);
            Check(Cases.Failed.Count == 0, $"{Cases.Failed.Count} checks failed, first: {Cases.Failed.FirstOrDefault()}");
            Console.WriteLine($"All {passed} UI checks passed.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
        finally
        {
            window.Close();
            app.Shutdown();
        }
    }
}
