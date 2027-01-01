using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Luna.App.Presentation;
using Luna.Core;

namespace Luna.UITests;

// The headset on a USB cable without the dongle: say so and point to the dongle.
internal static class WiredChecks
{
    internal static void Run(Window window, Action<bool, string> check)
    {
        var host = new TestHost();
        host.UsePhysical(new());
        var view = new Dashboard(host);
        window.Width = 1060;
        window.Height = 620;
        window.Content = view;
        void Flush() { view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); view.UpdateLayout(); }
        T Get<T>(string name) where T : FrameworkElement => (T)view.FindName(name);
        void Publish(DeviceState state) { host.Publish(state); Flush(); }
        void Select(string tab)
        {
            var button = Get<RadioButton>(tab);
            button.IsChecked = true;
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Flush();
        }
        static DeviceIdentity Identity(int collections) =>
            new(0x35D8, 0x0133, "Test", "Test", "test", "test", Transport.UsbHid, collections);
        var cable = new DeviceState(Connection.Unavailable, Identity(1), Error: Fault.Wired);
        var bands = new[] { 31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }
            .Select(hz => new Filter(Shape.Peak, hz, 1, 0)).ToArray();
        var dongle = new DeviceState(Connection.Connected, Identity(4), new(true, new(Support.Supported), 83,
            Sound: new("1.5.3", new([.. bands], 0), false, true, new(true, 100, 0), OutputGain.High)), Stale: false);

        check(Words.Keys.Contains("Wired") && Words.Keys.Contains("WiredHelp"), "cable texts exist");
        Flush();
        foreach (var (index, language) in new[] { (0, "en"), (1, "ru"), (2, "zh") })
        {
            Publish(dongle); // Controls are usable before the cable is plugged in.
            Select("SettingsTab");
            Get<ComboBox>("LanguageBox").SelectedIndex = index;
            Flush();
            Publish(cable);
            string title = Words.Get("Wired", language), help = Words.Get("WiredHelp", language);
            bool meaning = language switch
            {
                "en" => help.Contains("cable", StringComparison.OrdinalIgnoreCase) && help.Contains("dongle", StringComparison.OrdinalIgnoreCase),
                "ru" => help.Contains("кабел", StringComparison.OrdinalIgnoreCase) && help.Contains("донгл", StringComparison.OrdinalIgnoreCase),
                _ => Regex.IsMatch(title, @"\p{IsCJKUnifiedIdeographs}") && Regex.IsMatch(help, @"\p{IsCJKUnifiedIdeographs}")
            };
            check(meaning && title != help, language + " help names the cable and the dongle");

            Select("DeviceTab");
            var text = Get<TextBlock>("UnavailableText");
            var line = Get<TextBlock>("UnavailableHelp");
            check(Get<TextBlock>("Status").Text == title, language + " header status");
            check(text.IsVisible && text.Text == title, language + " sound page status");
            check(line.IsVisible && line.Text == help, language + " sound page help");
            check(!Get<BandEditor>("Editor").IsVisible && !Get<ComboBox>("ToneBox").IsVisible, language + " no editor");
            check(new[] { "Enc", "Indicator", "Prompts", "Output", "ImportEq", "ExportEq" }
                .All(name => !Get<Control>(name).IsEnabled), language + " controls disabled");

            Select("SettingsTab");
            var hint = Get<TextBlock>("ReceiverHint");
            check(Get<TextBlock>("ReceiverTitle").Text != Words.Get("Found", language), language + " no receiver claimed");
            check(hint.Visibility == Visibility.Visible && hint.Text == help, language + " settings hint");

            Publish(dongle);
            check(Get<TextBlock>("ReceiverTitle").Text == Words.Get("Found", language) && hint.Text != help &&
                Get<TextBlock>("Status").Text != title && Get<CheckBox>("Indicator").IsEnabled, language + " dongle restores settings");
            Select("DeviceTab");
            check(Get<BandEditor>("Editor").IsVisible && !line.IsVisible, language + " dongle removes the cable hint");
        }
        check(host.Submitted.Count == 0, "cable state sends nothing");
    }
}
