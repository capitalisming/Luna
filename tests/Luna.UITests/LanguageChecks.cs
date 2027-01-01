using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Luna.App.Presentation;
using Luna.Core;

namespace Luna.UITests;

internal static class LanguageChecks
{
    private static bool Chinese(string text) => Regex.IsMatch(text, @"\p{IsCJKUnifiedIdeographs}");
    private static bool Cyrillic(string text) => Regex.IsMatch(text, @"\p{IsCyrillic}");

    // Names and units that stay Latin in a Chinese interface.
    private static bool Untranslated(string text) => !Chinese(text) && Regex.IsMatch(Regex.Replace(text,
        @"MOONDROP|GM01|Pro\b|Luna|USB|Windows|ENC|LED|JSON|EQ|kHz|Hz|dB", ""), @"[A-Za-z]{2}|\p{IsCyrillic}");

    private static IEnumerable<string> VisibleText(DependencyObject root)
    {
        if (root is UIElement { Visibility: not Visibility.Visible }) yield break;
        if (root is TextBlock text && !text.FontFamily.Source.Contains("Icons"))
        {
            var value = text.Text;
            if (!string.IsNullOrWhiteSpace(value)) yield return value;
        }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var value in VisibleText(VisualTreeHelper.GetChild(root, i))) yield return value;
    }

    private static Curve Flat(double gain = 0) => new([.. new[] { 31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }
        .Select(hz => new Filter(Shape.Peak, hz, 1, hz == 2000 ? gain : 0))], 0);

    private static DeviceState Connected(Curve curve) => new(Connection.Connected,
        new(0x35D8, 0x0133, "Test", "Test", "test", "test", Transport.UsbHid, 4),
        new(true, new(Support.Supported), 83, Sound: new("1.5.3", curve, false, true, new(true, 100, 0), OutputGain.High,
            new AudioLevel(0.5f, false), new AudioLevel(0.25f, true))), Stale: false);

    private static void Dictionary(Action<bool, string> check)
    {
        var bad = new List<string>();
        foreach (var key in Words.Keys)
        {
            var texts = new[] { "en", "ru", "zh" }.Select(language => Words.Get(key, language)).ToArray();
            var holes = texts.Select(t => string.Join(",", Regex.Matches(t, @"\{[^}]*\}").Select(m => m.Value))).ToArray();
            if (string.IsNullOrWhiteSpace(texts[2])) bad.Add(key + " has no Chinese text");
            if (key != "Russian" && Cyrillic(texts[2])) bad.Add(key + " has Cyrillic in Chinese");
            if (holes.Any(h => h.Length > 0) && holes.Any(h => h != "{0}")) bad.Add(key + " placeholders differ");
        }
        check(bad.Count == 0, "every word has a Chinese text with the same placeholders: " + string.Join("; ", bad));
    }

    internal static void Run(Window window, Action<bool, string> check)
    {
        Dictionary(check);
        var host = new TestHost();
        var view = new Dashboard(host, diagnostics: true);
        window.Width = 1060;
        window.Height = 620;
        window.Content = view;
        void Flush() { view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); view.UpdateLayout(); }
        Flush();
        T Get<T>(string name) where T : FrameworkElement => (T)view.FindName(name);
        var editor = Get<BandEditor>("Editor");
        T Field<T>(string name) where T : FrameworkElement => (T)editor.FindName(name);
        var box = Get<ComboBox>("LanguageBox");
        void Select(string tab) { Get<RadioButton>(tab).IsChecked = true; Flush(); }
        void Publish(DeviceState state) { host.Publish(state); Flush(); }
        void Language(int index) { Select("SettingsTab"); box.SelectedIndex = index; Flush(); }
        void Enter(string name, string value)
        {
            var field = Field<TextBox>(name);
            field.Text = value;
            field.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, field, editor)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Flush();
        }

        Select("SettingsTab");
        var items = box.Items.Cast<object>().Select(i => i is ContentControl c ? c.Content?.ToString() ?? "" : i.ToString()!).ToArray();
        check(items is ["English", "Русский", var third] && Chinese(third), "language list: English, Russian, Chinese");
        int saved = host.Configurations;
        Language(2);
        check(host.Configurations == saved + 1 && host.Settings.Language == "zh" && box.SelectedIndex == 2,
            "choosing Chinese saves it once");

        void Page(string tab, string situation)
        {
            Select(tab);
            var texts = VisibleText(view).ToArray();
            var foreign = texts.Where(Untranslated).Distinct().ToArray();
            check(texts.Any(Chinese) && foreign.Length == 0, $"{situation}, {tab} is Chinese: {string.Join(" | ", foreign)}");
        }
        void Pages(string situation)
        {
            foreach (var tab in new[] { "DeviceTab", "MicTab", "ProfileTab", "SettingsTab" })
                if (Get<RadioButton>(tab).IsVisible) Page(tab, situation);
        }
        Get<Expander>("Simulated").IsExpanded = true;
        Pages("simulator");

        host.UsePhysical(Connected(Flat(-1)));
        Flush();
        Pages("headset");
        Select("DeviceTab");
        if (Field<FrameworkElement>("AutoPreamp") is CheckBox auto && auto.IsChecked == true)
        {
            auto.IsChecked = false;
            auto.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }
        Enter("Gain", "3");
        check(Field<TextBlock>("Error").IsVisible, "headroom message shown");
        Page("DeviceTab", "headroom warning");
        foreach (var (status, fault) in new[] { (Connection.Faulted, Fault.Uncertain), (Connection.Unavailable, Fault.LinkLost),
            (Connection.Faulted, Fault.Restored), (Connection.Unavailable, Fault.Denied) })
        {
            Publish(new(status, Connected(Flat()).Identity, Error: fault));
            Page("DeviceTab", fault.ToString());
        }
        Publish(new());
        Pages("disconnected");

        // The draft survives every language.
        Publish(Connected(Flat(-3)));
        Publish(Connected(Flat(-1)));
        Select("DeviceTab");
        Enter("Gain", "-2");
        host.Submitted.Clear();
        foreach (var index in new[] { 0, 1, 2 })
        {
            Language(index);
            Select("DeviceTab");
            check(host.Settings.Language == new[] { "en", "ru", "zh" }[index] &&
                Field<TextBox>("Gain").Text.Replace(',', '.').StartsWith("-2") && Field<Button>("Remember").IsEnabled &&
                Field<Button>("Undo").IsEnabled && host.Submitted.Count == 0, $"draft survives language {index}");
        }
    }
}
