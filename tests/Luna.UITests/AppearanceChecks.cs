using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Luna.App.Presentation;
using Luna.Core;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// Window transparency, motion, Luna's own confirmation window and the shared control styles.
internal static class AppearanceChecks
{
    private static readonly string[] Languages = ["en", "ru", "zh"];
    private static readonly double[] Grid = [20, 31, 63, 100, 125, 250, 500, 1000, 2000, 3700, 4000, 8000, 16000, 20000];

    // Runs the dispatcher, with its timers and animation clocks, until done or the time is up.
    private static void Pump(int milliseconds, Func<bool>? done = null)
    {
        var frame = new DispatcherFrame();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) =>
        {
            if (watch.ElapsedMilliseconds >= milliseconds || done?.Invoke() == true) frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var next in Visuals(child)) yield return next;
        }
    }

    private static int Alpha(Ui ui)
    {
        var paper = ui.View.Resources["Paper"] as SolidColorBrush ?? throw new InvalidOperationException("Paper is not a solid brush");
        return (int)Math.Round(paper.Color.A * paper.Opacity);
    }

    private static double Expected(int transparency) =>
        SystemParameters.HighContrast ? 255 : 255 * (1 - 0.7 * transparency / 100);

    private static Slider Transparency(Ui ui) => ui.Get<Slider>("TransparencyOption");

    private static Ui Settings(Window window, int transparency = 60, bool glass = true, Theme theme = Theme.Light)
    {
        var ui = new Ui(window);
        ui.Host.ConfigureAsync(ui.Host.Settings with { Transparency = transparency, Theme = theme });
        ui.Host.Publish(ui.Host.State);
        ui.Flush();
        ui.View.UseGlass(glass);
        ui.Select("SettingsTab");
        return ui;
    }

    internal static void Run(Window window, Action<bool, string> check)
    {
        void Case(string name, Action body) => Cases.Run(check, "appearance: " + name, body).GetAwaiter().GetResult();

        var original = Motion.Enabled;
        Case("Motion follows the Windows animation setting by default", () =>
            Require(original() == SystemParameters.ClientAreaAnimation, $"{original()} while Windows says {SystemParameters.ClientAreaAnimation}"));
        try
        {
            TransparencyCases(Case, window);
            PageCases(Case, window);
            CurveCases(Case, window);
        }
        finally { Motion.Enabled = original; }
        PromptCases(Case, window);
        StyleCases(Case, window);
    }

    private static void TransparencyCases(Action<string, Action> Case, Window window)
    {
        Case("the transparency slider shows the saved value from 0 to 100 without saving it again", () =>
        {
            var ui = Settings(window, transparency: 25);
            var slider = Transparency(ui);
            int saves = ui.Host.Configurations;
            Pump(50);
            Require(slider.IsVisible && slider is { Minimum: 0, Maximum: 100, Value: 25 },
                $"visible {slider.IsVisible}, {slider.Minimum}..{slider.Maximum}, value {slider.Value}");
            Require(ui.Host.Configurations == saves && ui.Host.Settings.Transparency == 25, "showing the value saved it");
        });
        Case("without glass the slider is disabled with a translated hint, with glass it is enabled", () =>
        {
            Require(new[] { "TransparencyOff" }.All(Words.Keys.Contains), "no text TransparencyOff");
            var ui = Settings(window, glass: false);
            var slider = Transparency(ui);
            var hint = ui.Get<TextBlock>("TransparencyHint");
            foreach (var language in Languages)
            {
                ui.Host.ConfigureAsync(ui.Host.Settings with { Language = language });
                ui.Flush();
                Require(!slider.IsEnabled && hint.IsVisible && hint.Text == ui.Word("TransparencyOff"),
                    $"{language}, no glass: enabled {slider.IsEnabled}, hint '{hint.Text}' visible {hint.IsVisible}");
            }
            foreach (bool glass in new[] { true, false, true })
            {
                ui.View.UseGlass(glass);
                ui.Flush();
                Require(slider.IsEnabled == glass && hint.IsVisible != glass, $"glass {glass}: enabled {slider.IsEnabled}, hint {hint.IsVisible}");
            }
        });
        Case("Paper alpha follows the transparency in both themes and is opaque without glass", () =>
        {
            var wrong = new List<string>();
            var ui = Settings(window);
            foreach (var theme in new[] { Theme.Light, Theme.Dark })
                foreach (int value in new[] { 0, 30, 60, 100 })
                {
                    ui.Host.ConfigureAsync(ui.Host.Settings with { Transparency = value, Theme = theme });
                    ui.View.UseGlass(true);
                    ui.Flush();
                    if (Math.Abs(Alpha(ui) - Expected(value)) > 1 || value == 0 && Alpha(ui) != 255)
                        wrong.Add($"{theme} {value}: {Alpha(ui)}, want {Expected(value):F0}");
                    ui.View.UseGlass(false);
                    ui.Flush();
                    if (Alpha(ui) != 255) wrong.Add($"{theme} {value} without glass: {Alpha(ui)}");
                }
            Require(wrong.Count == 0, string.Join("; ", wrong));
        });
        Case("moving the slider changes Paper at once and saves once after the movement", () =>
        {
            var ui = Settings(window);
            var slider = Transparency(ui);
            var before = ui.Host.Settings;
            int saves = ui.Host.Configurations;
            foreach (int value in new[] { 50, 40, 30, 20 })
            {
                slider.Value = value;
                Require(Math.Abs(Alpha(ui) - Expected(value)) <= 1, $"at {value} alpha is {Alpha(ui)}, want {Expected(value):F0}");
                Pump(30);
            }
            // A readback during the movement must not move the slider back.
            ui.Publish(ui.Host.State with { });
            Require(slider.Value == 20 && Math.Abs(Alpha(ui) - Expected(20)) <= 1, $"after a device update: {slider.Value}, alpha {Alpha(ui)}");
            Pump(1000, () => ui.Host.Settings.Transparency == 20);
            Require(ui.Host.Settings.Transparency == 20, $"not saved within 1 s, stored {ui.Host.Settings.Transparency}");
            Pump(120);
            Require(ui.Host.Configurations == saves + 1, $"{ui.Host.Configurations - saves} saves for one movement");
            Require(ui.Host.Settings == before with { Transparency = 20 }, ui.Host.Settings.ToString());
            Require(slider.Value == 20, $"slider shows {slider.Value}");
        });
        Case("changing another setting keeps the transparency, even right after moving the slider", () =>
        {
            var ui = Settings(window, transparency: 20);
            ui.Toggle(ui.Get<CheckBox>("TrayOption"));
            Require(ui.Host.Settings is { Transparency: 20, CloseToTray: false }, ui.Host.Settings.ToString());
            Transparency(ui).Value = 35;
            ui.Toggle(ui.Get<CheckBox>("BatteryOption"));
            Pump(1000, () => ui.Host.Settings.Transparency == 35);
            Pump(50);
            Require(ui.Host.Settings is { Transparency: 35, CloseToTray: false, LowBattery: false } && Transparency(ui).Value == 35,
                $"{ui.Host.Settings}, slider {Transparency(ui).Value}");
        });
        Case("the new texts exist and differ between languages", () =>
        {
            foreach (var key in new[] { "TransparencyOff", "Yes", "No" })
            {
                Require(Words.Keys.Contains(key), "no text " + key);
                Require(Languages.Select(l => Words.Get(key, l)).Distinct().Count() == 3, key + " is not translated");
            }
        });
    }

    private static void PageCases(Action<string, Action> Case, Window window)
    {
        // The lowest opacity seen on the page shortly after the switch.
        static double Lowest(FrameworkElement page)
        {
            double lowest = page.Opacity;
            Pump(Motion.Enabled() ? 100 : 40, () => { lowest = Math.Min(lowest, page.Opacity); return false; });
            return lowest;
        }

        // A finished animation that still holds the property would hide this local value.
        static bool Free(FrameworkElement page)
        {
            bool full = page.Opacity == 1;
            page.Opacity = .5;
            bool free = page.Opacity == .5;
            page.Opacity = 1;
            return full && free;
        }

        Case("a new page fades in within 250 ms and keeps no animation clock", () =>
        {
            Motion.Enabled = () => true;
            var ui = new Ui(window);
            Pump(20);
            foreach (var (tab, name) in new[] { ("MicTab", "MicPage"), ("SettingsTab", "SettingsPage") })
            {
                var page = ui.Get<StackPanel>(name);
                ui.Get<RadioButton>(tab).IsChecked = true;
                double lowest = Lowest(page);
                Require(page.IsVisible && lowest < .99, $"{name} did not fade, lowest opacity {lowest:F2}");
                Pump(180);
                Require(Free(page), $"{name}: opacity {page.Opacity}, or an animation still holds it");
            }
            var mic = ui.Get<StackPanel>("MicPage");
            foreach (var tab in new[] { "MicTab", "SettingsTab", "MicTab" }) ui.Get<RadioButton>(tab).IsChecked = true;
            Pump(300);
            Require(Free(mic), "quick switching left the page at " + mic.Opacity);
        });
        Case("with Motion off a new page is opaque at once", () =>
        {
            Motion.Enabled = () => false;
            var ui = new Ui(window);
            foreach (var (tab, name) in new[] { ("MicTab", "MicPage"), ("SettingsTab", "SettingsPage"), ("DeviceTab", "DevicePage") })
            {
                var page = ui.Get<StackPanel>(name);
                ui.Get<RadioButton>(tab).IsChecked = true;
                Require(page.Opacity == 1 && !page.HasAnimatedProperties, $"{name} animated");
                Require(Lowest(page) == 1, name + " faded");
            }
        });
    }

    private static void CurveCases(Action<string, Action> Case, Window window)
    {
        // One dashboard for these cases. The base curve is loaded without motion, so nothing has to settle.
        Ui? shared = null;
        (Ui, BandPlot) Open(bool motion)
        {
            Motion.Enabled = () => false;
            var ui = shared ??= new Ui(window);
            window.Content = ui.View;
            ui.Load(Ui.Make());
            Motion.Enabled = () => motion;
            return (ui, ui.Field<BandPlot>("Plot"));
        }
        static double[] Final(BandPlot plot) => Grid.Select(plot.ResponseAt).ToArray();
        static double Off(BandPlot plot) => Grid.Max(hz => Math.Abs(plot.Drawn(hz) - plot.ResponseAt(hz)));

        // The three ways a whole curve replaces another one.
        static (string Name, Action<Ui> Act)[] Replacements() =>
        [
            ("preset", ui => { ui.Tone.SelectedIndex = 1; ui.View.UpdateLayout(); }),
            ("undo", ui => ui.Field<Button>("Undo").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent))),
            ("readback", ui => ui.Host.Publish(Ui.Connected(Ui.Headset(Ui.Make(-8) with { Bands = [.. Ui.Make(-8).Bands.Select(b => b with { Gain = b.Gain - 2 })] }))))
        ];

        Case("a replaced curve moves to the new one within 250 ms while ResponseAt is final at once", () =>
        {
            var (ui, plot) = Open(true);
            foreach (var (name, act) in Replacements())
            {
                var old = Final(plot);
                act(ui);
                var target = Final(plot);
                int probe = Enumerable.Range(0, Grid.Length).MaxBy(i => Math.Abs(target[i] - old[i]));
                double hz = Grid[probe], from = old[probe], to = target[probe];
                Require(Math.Abs(to - from) > .5, $"{name}: ResponseAt did not change at once ({from:F2} to {to:F2})");
                double start = plot.Drawn(hz);
                Require(Math.Abs(start - from) < Math.Abs(to - from) / 2, $"{name}: drawn jumped to {start:F2}, from {from:F2} to {to:F2}");
                bool between = false;
                Pump(300, () =>
                {
                    double now = plot.Drawn(hz);
                    between |= Math.Abs(now - from) > .05 && Math.Abs(now - to) > .05;
                    return false;
                });
                Require(between, name + ": no level between the two curves was drawn");
                Require(Off(plot) < 1e-6, $"{name}: still {Off(plot):F3} dB away after 300 ms");
                Require(Final(plot).SequenceEqual(target), name + ": the final curve moved");
            }
        });
        Case("a replacement during a transition still ends at the latest curve, hit testing uses it at once", () =>
        {
            var (ui, plot) = Open(true);
            // Music stays within the usual scale of the plot, so only the curve can move a marker.
            ui.Tone.SelectedIndex = 1;
            ui.Flush();
            var early = Enumerable.Range(0, plot.BandCount).Select(plot.Position).ToArray();
            Require(Enumerable.Range(0, plot.BandCount).All(i => plot.Hit(plot.Position(i)) == i), "a marker is not hit at its position");
            Pump(300);
            Require(early.SequenceEqual(Enumerable.Range(0, plot.BandCount).Select(plot.Position)), "positions followed the transition");
            ui.Tone.SelectedIndex = 4;
            Pump(60);
            ui.Tone.SelectedIndex = 0;
            Pump(300);
            Require(Off(plot) < 1e-6 && Math.Abs(plot.Drawn(2000)) < 1e-6, $"off by {Off(plot):F3}, {plot.Drawn(2000):F2} at 2 kHz");
        });
        Case("editing one band by keys or a field is never animated", () =>
        {
            var (ui, plot) = Open(true);
            void Now(string what)
            {
                Require(Off(plot) < 1e-6, $"{what}: drawn is {Off(plot):F3} dB behind");
                Pump(20);
                Require(Off(plot) < 1e-6, $"{what}: drawn moved away by {Off(plot):F3} dB");
            }
            foreach (var key in new[] { Key.Up, Key.Down, Key.Down })
            {
                ui.Key(plot, key);
                Now("key " + key);
            }
            ui.EnterGain("3");
            Now("gain field");
            var q = ui.Field<TextBox>("Q");
            q.Text = "3";
            q.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, q, ui.Editor)
            { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Now("Q field");
            ui.Tone.SelectedIndex = 1;
            Pump(20);
            ui.Key(plot, Key.Up);
            Require(Off(plot) < 1e-6, $"an edit during a transition is animated, {Off(plot):F3} dB behind");
        });
        Case("with Motion off the drawn curve is the final one at once", () =>
        {
            var (ui, plot) = Open(false);
            foreach (var (name, act) in Replacements())
            {
                var old = Final(plot);
                act(ui);
                Require(!Final(plot).SequenceEqual(old), name + " did not replace the curve");
                Require(Off(plot) < 1e-6, $"{name}: {Off(plot):F3} dB behind");
                Pump(20);
                Require(Off(plot) < 1e-6, $"{name}: moved away by {Off(plot):F3} dB");
            }
        });
    }

    private delegate bool WindowProc(nint window, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, WindowProc proc, nint parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder name, int length);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, int message, nint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    // Answers No to any system message box of this thread. True if there was one.
    private static bool DismissMessageBox()
    {
        bool found = false;
        EnumThreadWindows(GetCurrentThreadId(), (handle, _) =>
        {
            var name = new StringBuilder(64);
            GetClassNameW(handle, name, name.Capacity);
            if (name.ToString() == "#32770")
            {
                found = true;
                PostMessageW(handle, 0x111, 7, 0); // WM_COMMAND, IDNO
            }
            return true;
        }, 0);
        return found;
    }

    // Runs a modal call and acts on the first Prompt that appears. A stuck window is closed after 1.5 s.
    private static bool? Modal(Func<bool?> open, Action<Prompt> act)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Exception? failure = null;
        bool acted = false, system = false, forced = false;
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            system |= DismissMessageBox();
            var prompt = Application.Current.Windows.OfType<Prompt>().FirstOrDefault(p => p.IsVisible);
            if (prompt == null) return;
            if (watch.ElapsedMilliseconds > 800)
            {
                forced = true;
                prompt.Close();
            }
            else if (!acted && prompt.IsLoaded)
            {
                acted = true;
                try { act(prompt); }
                catch (Exception error) { failure = error; prompt.Close(); }
            }
        };
        timer.Start();
        bool? result;
        try { result = open(); }
        finally { timer.Stop(); }
        Require(!system, "a system MessageBox opened");
        if (failure != null) throw new InvalidOperationException(failure.Message);
        Require(acted, "no Prompt window appeared");
        Require(!forced, "the answer did not close the Prompt");
        return result;
    }

    private static Button Answer(Prompt prompt, string name) =>
        prompt.FindName(name) as Button ?? throw new InvalidOperationException("Prompt has no button " + name);
    private static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static void Send(Prompt prompt, Key key)
    {
        prompt.Activate();
        var target = Keyboard.FocusedElement as UIElement;
        if (target == null || Window.GetWindow(target) != prompt) target = prompt;
        InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
        { RoutedEvent = Keyboard.KeyDownEvent });
    }

    private static void PromptCases(Action<string, Action> Case, Window window)
    {
        Case("the default confirmation is Luna's Prompt: Yes agrees, No refuses", () =>
        {
            var ui = new Ui(window);
            var view = new Dashboard(ui.Host);
            window.Content = view;
            view.UpdateLayout();
            foreach (var (name, expected) in new[] { ("Yes", true), ("No", false) })
            {
                string shown = "";
                var result = Modal(() => view.Confirm("Night 低音", "Delete this profile?"), prompt =>
                {
                    shown = prompt.Title + "\n" + string.Join("\n", Visuals(prompt).OfType<TextBlock>().Select(t => t.Text));
                    Press(Answer(prompt, name));
                });
                Require(result == expected, $"{name} gave {result}");
                Require(shown.Contains("Night 低音") && shown.Contains("Delete this profile?"), "title or text missing: " + shown);
            }
        });
        Case("Prompt has no system frame, translated answers, the dashboard's resources, and No is default and cancel", () =>
        {
            foreach (var language in Languages)
            {
                var ui = new Ui(window, language);
                ui.Host.ConfigureAsync(ui.Host.Settings with { Theme = Theme.Dark });
                ui.Flush();
                var prompt = new Prompt(ui.View, new string('W', 64), ui.Word("ConfirmDelete"));
                Modal(prompt.ShowDialog, p =>
                {
                    p.UpdateLayout();
                    Button yes = Answer(p, "Yes"), no = Answer(p, "No");
                    Require(p.WindowStyle == WindowStyle.None, "WindowStyle " + p.WindowStyle);
                    Require(yes.Content as string == ui.Word("Yes") && no.Content as string == ui.Word("No"),
                        $"{language}: '{yes.Content}' and '{no.Content}'");
                    Require(no.IsDefault && no.IsCancel && !yes.IsDefault && !yes.IsCancel, "No must be the default and cancel button");
                    foreach (var key in new[] { "Ink", "Panel" })
                        Require(ReferenceEquals(p.TryFindResource(key), ui.View.Resources[key]), key + " is not the dashboard's brush");
                    var content = (FrameworkElement)p.Content;
                    foreach (var button in new[] { yes, no })
                    {
                        var bounds = button.TransformToAncestor(content).TransformBounds(new(button.RenderSize));
                        Require(button.IsVisible && bounds is { Left: >= -0.5, Top: >= -0.5 } &&
                            bounds.Right <= content.ActualWidth + .5 && bounds.Bottom <= content.ActualHeight + .5, "answer outside the window");
                    }
                    Press(no);
                });
            }
        });
        foreach (var key in new[] { Key.Enter, Key.Escape })
            Case($"{key} refuses", () =>
            {
                var ui = new Ui(window);
                var prompt = new Prompt(ui.View, "Night", "Delete this profile?");
                var result = Modal(prompt.ShowDialog, p => Send(p, key));
                Require(result == false, $"DialogResult {result}, or the window stayed open");
            });
    }

    private static void StyleCases(Action<string, Action> Case, Window window)
    {
        Case("the scroll bar is Luna's: at most 10 wide and without arrow buttons", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            window.Width = 640;
            window.Height = 470;
            ui.Select("SettingsTab");
            var bar = Visuals(ui.View).OfType<ScrollBar>().FirstOrDefault(b => b.IsVisible && b.Orientation == Orientation.Vertical)
                ?? throw new InvalidOperationException("no vertical scroll bar on Settings at 640x470");
            var arrows = Visuals(bar).OfType<RepeatButton>().Count(button =>
                button.Command == ScrollBar.LineUpCommand || button.Command == ScrollBar.LineDownCommand ||
                Visuals(button).Any(v => v is Path { IsVisible: true, Data: not null } or TextBlock { IsVisible: true, Text.Length: > 0 }));
            Require(bar.ActualWidth <= 10 && arrows == 0, $"{bar.ActualWidth} wide, {arrows} arrow buttons");
            Require(Visuals(bar).OfType<Track>().Any(t => t.Thumb != null), "no thumb to drag");
        });
        Case("tool tips use Panel and Ink in both themes", () =>
        {
            foreach (var theme in new[] { Theme.Light, Theme.Dark })
            {
                var ui = new Ui(window);
                ui.Host.ConfigureAsync(ui.Host.Settings with { Theme = theme });
                ui.Flush();
                var target = ui.Field<Button>("Undo");
                var tip = new ToolTip { Content = "Undo", PlacementTarget = target };
                target.ToolTip = tip;
                tip.IsOpen = true;
                ui.Flush();
                try
                {
                    Require(tip.Background == ui.View.Resources["Panel"] && tip.Foreground == ui.View.Resources["Ink"],
                        $"{theme}: background {tip.Background}, foreground {tip.Foreground}");
                }
                finally { tip.IsOpen = false; }
            }
        });
    }
}
