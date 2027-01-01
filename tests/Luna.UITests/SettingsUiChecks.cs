using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text.RegularExpressions;
using Luna.App;
using Luna.App.Presentation;
using Luna.Core;
using Microsoft.Win32;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// The battery alert, autostart under a throwaway registry key, and the everyday Settings page.
internal static class SettingsUiChecks
{
    private const string Exe = @"C:\Program Files\Luna 月音\Luna.exe";
    private const string Command = "\"" + Exe + "\" --tray";

    // Never the real Run key. Everything lives under HKCU\Software\Luna.Tests.<guid>.
    private sealed class Keys : IDisposable
    {
        private readonly string root = @"Software\Luna.Tests." + Guid.NewGuid().ToString("N");
        private string Run => root + @"\Run";
        private string Approved => root + @"\StartupApproved";
        public Keys() => Registry.CurrentUser.CreateSubKey(Run).Dispose();
        public Autostart Autostart() => new(Run, Approved, Exe);
        private object? Get(string path, string name)
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            return key?.GetValue(name);
        }
        private static void Set(string path, string name, object value)
        {
            using var key = Registry.CurrentUser.CreateSubKey(path);
            key.SetValue(name, value);
        }
        public string? Value(string name = "Luna") => Get(Run, name) as string;
        public byte[]? Mark(string name = "Luna") => Get(Approved, name) as byte[];
        public void Write(string command, string name = "Luna") => Set(Run, name, command);
        public void Allow(byte[] mark, string name = "Luna") => Set(Approved, name, mark);
        public static byte[] State(byte first) => [first, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(root, false);
    }

    private static IEnumerable<string> VisibleText(DependencyObject root)
    {
        if (root is UIElement { Visibility: not Visibility.Visible }) yield break;
        if (root is TextBlock text) yield return text.Text;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var value in VisibleText(VisualTreeHelper.GetChild(root, i))) yield return value;
    }

    internal static void Run(Window window, Action<bool, string> check)
    {
        void Case(string name, Action body) => Cases.Run(check, name, body).GetAwaiter().GetResult();

        foreach (var (name, levels, alerts) in new (string, int?[], int?[])[]
        {
            ("warns once at 20 and once at 10", [50, 21, 20, 20, 15, 11, 10, 9, 0], [null, null, 20, null, null, null, 10, null, null]),
            ("falls straight past a threshold", [50, 19, 5], [null, 20, 10]),
            ("starts at 15", [15, 15, 14], [20, null, null]),
            ("gives only 10 when both are crossed at once", [80, 8, 15, 7], [null, 10, null, null]),
            ("starts at 0", [0, 0], [10, null]),
            ("is armed again only from 30", [20, 29, 20, 10, 29, 10, 30, 20, 10], [20, null, null, 10, null, null, null, 20, 10]),
            ("is armed again for both at once", [10, 100, 10], [10, null, 10]),
            ("ignores an unknown level", [null, 20, null, 20, null], [null, 20, null, null, null])
        })
            Case("battery alert " + name, () =>
            {
                var alert = new BatteryAlert();
                var got = levels.Select(alert.Next).ToArray();
                Require(got.SequenceEqual(alerts), "got " + string.Join(",", got.Select(x => x?.ToString() ?? "-")));
            });

        void Auto(string name, Action<Keys, Autostart> body) => Case("autostart " + name, () =>
        {
            using var keys = new Keys();
            keys.Write("other.exe", "Other");
            keys.Allow(Keys.State(3), "Other");
            body(keys, keys.Autostart());
            Require(keys.Value("Other") == "other.exe" && keys.Mark("Other")?.SequenceEqual(Keys.State(3)) == true,
                "another program's value was touched");
        });
        Auto("is Off without a value", (_, auto) => Require(auto.State == AutostartState.Off, auto.State.ToString()));
        Auto("Set(true) writes the quoted command with --tray", (keys, auto) =>
        {
            auto.Set(true);
            Require(keys.Value() == Command && auto.State == AutostartState.On, $"{keys.Value()} {auto.State}");
        });
        Auto("Set(false) removes only Luna, twice without error", (keys, auto) =>
        {
            keys.Write(Command);
            auto.Set(false);
            auto.Set(false);
            Require(keys.Value() == null && auto.State == AutostartState.Off, $"{keys.Value()} {auto.State}");
        });
        Auto("is Moved for another file and Set(true) repairs it", (keys, auto) =>
        {
            keys.Write("\"C:\\Old\\Luna.exe\" --tray");
            Require(auto.State == AutostartState.Moved, auto.State.ToString());
            auto.Set(true);
            Require(keys.Value() == Command && auto.State == AutostartState.On, $"{keys.Value()} {auto.State}");
        });
        Auto("ignores the case of the path", (keys, auto) =>
        {
            keys.Write(Command.ToUpperInvariant().Replace("--TRAY", "--tray"));
            Require(auto.State == AutostartState.On, auto.State.ToString());
        });
        foreach (byte first in new byte[] { 1, 3 })
            Auto($"is Blocked for mark {first} and Set(true) removes the mark", (keys, auto) =>
            {
                keys.Write(Command);
                keys.Allow(Keys.State(first));
                Require(auto.State == AutostartState.Blocked, auto.State.ToString());
                auto.Set(true);
                Require(keys.Mark() == null && keys.Value() == Command && auto.State == AutostartState.On, auto.State.ToString());
            });
        foreach (var (kind, mark) in new[] { ("2", Keys.State(2)), ("6", Keys.State(6)), ("empty", Array.Empty<byte>()) })
            Auto($"is On with an {kind} mark", (keys, auto) =>
            {
                keys.Write(Command);
                keys.Allow(mark);
                Require(auto.State == AutostartState.On, auto.State.ToString());
            });

        Case("settings: autostart is hidden without Startup", () =>
        {
            var ui = new Ui(window);
            ui.Select("SettingsTab");
            Require(!ui.Get<CheckBox>("StartupOption").IsVisible && !ui.Get<TextBlock>("StartupHint").IsVisible, "shown");
        });
        Case("settings: autostart states", () =>
        {
            using var keys = new Keys();
            CheckBox Open(out Ui ui)
            {
                ui = new Ui(window, setup: view => view.Startup = keys.Autostart());
                ui.Select("SettingsTab");
                var box = ui.Get<CheckBox>("StartupOption");
                Require(box.IsVisible && box.IsEnabled, "option not shown");
                return box;
            }
            bool Hint(Ui ui, string? key)
            {
                var hint = ui.Get<TextBlock>("StartupHint");
                return key == null ? !hint.IsVisible || hint.Text.Length == 0 :
                    Words.Keys.Contains(key) && hint.IsVisible && hint.Text == ui.Word(key);
            }
            void Translated(Ui ui, string key)
            {
                foreach (var language in new[] { "ru", "zh", "en" })
                {
                    ui.Host.ConfigureAsync(ui.Host.Settings with { Language = language });
                    ui.Flush();
                    Require(Hint(ui, key), $"{key} in {language}");
                }
            }
            var option = Open(out var page);
            Require(option.IsChecked == false && Hint(page, null) && keys.Value() == null, "Off");
            page.Toggle(option);
            Require(keys.Value() == Command && option.IsChecked == true, "checking did not enable");
            page.Toggle(option);
            Require(keys.Value() == null && option.IsChecked == false, "unchecking did not disable");
            keys.Write("\"C:\\Old\\Luna.exe\" --tray");
            option = Open(out page);
            Require(option.IsChecked == false && Hint(page, "StartupMoved"), "Moved");
            Translated(page, "StartupMoved");
            Require(keys.Value()!.Contains("Old"), "showing the page rewrote the command");
            page.Toggle(option);
            Require(keys.Value() == Command && option.IsChecked == true && Hint(page, null), "Moved not repaired");
            keys.Allow(Keys.State(3));
            option = Open(out page);
            Require(option.IsChecked == false && Hint(page, "StartupBlocked"), "Blocked");
            Translated(page, "StartupBlocked");
            Require(keys.Mark() != null, "showing the page removed the mark");
            page.Toggle(option);
            Require(keys.Mark() == null && option.IsChecked == true && Hint(page, null), "Blocked not repaired");
        });

        Case("settings: low battery option shows and saves the preference", () =>
        {
            var ui = new Ui(window);
            ui.Select("SettingsTab");
            var box = ui.Get<CheckBox>("BatteryOption");
            Require(box.IsVisible && box.IsChecked == true, "not on by default");
            var before = ui.Host.Settings;
            foreach (var value in new[] { false, true })
            {
                int count = ui.Host.Configurations;
                ui.Toggle(box);
                Require(ui.Host.Settings == before with { LowBattery = value } && ui.Host.Configurations == count + 1 &&
                    box.IsChecked == value, $"toggle to {value}");
            }
        });
        Case("settings: other choices keep LowBattery off", () =>
        {
            var ui = new Ui(window);
            ui.Host.ConfigureAsync(ui.Host.Settings with { LowBattery = false });
            ui.Flush();
            ui.Select("SettingsTab");
            ui.Get<ComboBox>("LanguageBox").SelectedIndex = 2;
            ui.Flush();
            ui.Toggle(ui.Get<CheckBox>("TrayOption"));
            Require(ui.Host.Settings is { Language: "zh", CloseToTray: false, LowBattery: false }, ui.Host.Settings.ToString());
        });

        Case("everyday interface: no mode switch in the host or the window", () =>
        {
            Require(typeof(IDashboardHost).GetMethod("SwitchModeAsync") == null, "IDashboardHost.SwitchModeAsync exists");
            var ui = new Ui(window);
            Require(ui.View.FindName("LaunchButton") == null && ui.View.FindName("LeaveButton") == null, "buttons exist");
        });
        Case("everyday interface: Settings says nothing about a simulator", () =>
        {
            var ui = new Ui(window);
            ui.Select("SettingsTab");
            foreach (var language in new[] { "en", "ru", "zh" })
            {
                ui.Host.ConfigureAsync(ui.Host.Settings with { Language = language });
                foreach (var state in new[] { Ui.Connected(ui.Sound), new DeviceState() })
                {
                    ui.Publish(state);
                    var found = VisibleText(ui.Get<StackPanel>("SettingsPage"))
                        .Where(t => Regex.IsMatch(t, "simulat|симулят|模拟", RegexOptions.IgnoreCase)).ToArray();
                    Require(found.Length == 0, language + ": " + string.Join(" | ", found));
                }
            }
        });
    }
}
