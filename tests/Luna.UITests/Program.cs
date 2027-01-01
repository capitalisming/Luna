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
    public bool IsSimulator { get; private set; } = true;
    public Scenario Scenario { get; private set; }
    public Preferences Settings { get; private set; } = new("ru", Theme.Light);
    public bool Dark => Settings.Theme == Theme.Dark;
    public IReadOnlyList<Profile> Profiles { get; private set; } = [];
    public bool StorageError => false;
    public int Commands { get; private set; }
    public event Action? Changed;

    public void Publish(DeviceState next)
    {
        State = next;
        Changed?.Invoke();
    }

    public Task RefreshAsync()
    {
        Changed?.Invoke();
        return Task.CompletedTask;
    }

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

    public Task ConfigureAsync(Preferences settings)
    {
        Settings = settings;
        return RefreshAsync();
    }

    public Task DeleteProfileAsync(Guid id) => throw new NotSupportedException();
    public Task ExportAsync() => throw new NotSupportedException();
}

internal static class Program
{
    [STAThread]
    public static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var host = new TestHost();
        var view = new Dashboard(host);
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
        void Paint()
        {
            view.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(view);
        }

        try
        {
#pragma warning disable WPF0001
            window.ThemeMode = ThemeMode.Light;
            window.Show();
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Paint();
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
            Click("LeaveButton");
            Check(!host.IsSimulator && Get<StackPanel>("Physical").IsVisible && !Get<RadioButton>("ProfileTab").IsVisible, "inventory mode");
            Check(!Get<StackPanel>("Charge").IsVisible && !Get<Slider>("Level").IsVisible, "no invented hardware state");
            Select("SettingsTab");
            Get<ComboBox>("LanguageBox").SelectedIndex = 0;
            Get<ComboBox>("ThemeBox").SelectedIndex = (int)Theme.Dark;
            window.ThemeMode = ThemeMode.Dark;
#pragma warning restore WPF0001
            Paint();
            Check(host.Settings.Language == "en" && Get<TextBlock>("Status").Text == "Headset link unknown", "English localization");
            Check(host.Dark && (SystemParameters.HighContrast || ((SolidColorBrush)view.Resources["Paper"]).Color != paper), "dark palette");
            Get<ComboBox>("ThemeBox").SelectedIndex = (int)Theme.System;
            Check(host.Settings.Theme == Theme.System, "system preference");
            Select("DeviceTab");
            window.Width = 640;
            window.Height = 470;
            Paint();
            Click("LaunchButton");
            Check(host.IsSimulator && host.Commands == 2 && Get<Border>("Badge").IsVisible, "no automatic profile");
            Select("ProfileTab");
            Paint();
            Check(ProfileAction().Content.Equals("Apply"), "profile translated after switch");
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
