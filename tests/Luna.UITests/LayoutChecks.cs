using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Luna.App;
using Luna.Core;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// Every language, theme and scaled window size: nothing overlaps, spills out or is cut off.
internal static class LayoutChecks
{
    // What is left of a Full HD screen at 200, 150 (and less) and 100 to 175 %.
    private static readonly (int Width, int Height)[] Sizes = [(640, 470), (960, 540), (1060, 620)];
    private static readonly (string Tab, string Page)[] Pages =
        [("DeviceTab", "DevicePage"), ("MicTab", "MicPage"), ("ProfileTab", "ProfilesPage"), ("SettingsTab", "SettingsPage")];

    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var next in Visuals(child)) yield return next;
        }
    }

    private static Rect Bounds(FrameworkElement element, Visual root) =>
        element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));

    private static string Name(Control control) => control.Name.Length > 0 ? control.Name :
        $"{control.GetType().Name} '{Visuals(control).OfType<TextBlock>().FirstOrDefault()?.Text}'";

    private static void Inspect(Ui ui, string page, List<string> found)
    {
        var area = ui.Get<StackPanel>(page);
        var tabs = new[] { "DeviceTab", "MicTab", "ProfileTab", "SettingsTab" }.Select(n => (Control)ui.Get<RadioButton>(n));
        var inside = Visuals(area).OfType<Control>().Where(c => c is Button or CheckBox or ComboBox or TextBox or RadioButton)
            .Where(c => c.IsVisible).ToArray();
        if (inside.Length == 0) found.Add("no controls on the page");

        foreach (var (controls, root) in new[] { (inside, (FrameworkElement)area), (tabs.Where(t => t.IsVisible).ToArray(), ui.View) })
        {
            var boxes = controls.Select(c => (Control: c, Box: Bounds(c, root))).ToArray();
            foreach (var (control, box) in boxes)
            {
                // Text buttons may hang their 10 px padding left of the page, so that the text lines up with it.
                if (box.Left < -10.5 || box.Right > root.ActualWidth + .5 || box.Width > root.ActualWidth + .5)
                    found.Add($"{Name(control)} spans {box.Left:F0}..{box.Right:F0} of {root.ActualWidth:F0}");
                foreach (var text in Visuals(control).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0))
                {
                    var place = Bounds(text, root);
                    bool trimmed = text.TextTrimming != TextTrimming.None, wraps = text.TextWrapping != TextWrapping.NoWrap;
                    double wanted = new FormattedText(text.Text, CultureInfo.CurrentCulture, text.FlowDirection,
                        new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize,
                        Brushes.Black, VisualTreeHelper.GetDpi(text).PixelsPerDip).WidthIncludingTrailingWhitespace;
                    bool cut = !trimmed && !wraps && (wanted > text.ActualWidth + 1.5 || place.Right > box.Right + 1);
                    if (cut || place.Right > root.ActualWidth + .5)
                        found.Add($"{Name(control)} text '{text.Text}' needs {wanted:F0}, has {text.ActualWidth:F0}, ends at {place.Right:F0} of {root.ActualWidth:F0}");
                }
            }
            for (int i = 0; i < boxes.Length; i++)
                for (int j = i + 1; j < boxes.Length; j++)
                {
                    var common = Rect.Intersect(boxes[i].Box, boxes[j].Box);
                    if (!common.IsEmpty && common.Width > 1 && common.Height > 1)
                        found.Add($"{Name(boxes[i].Control)} overlaps {Name(boxes[j].Control)} by {common.Width:F0}x{common.Height:F0}");
                }
        }
        var scroller = ui.Get<ScrollViewer>("Scroller");
        if (scroller.ExtentWidth > scroller.ViewportWidth + .5 || scroller.ScrollableWidth > .5) found.Add("horizontal scrolling");
    }

    private static Ui Open(Window window, string language)
    {
        var curve = Ui.Make(-3);
        SavedCurve[] curves = [Ui.Saved(new string('W', 64), curve), Ui.Saved("Бас 低音", Ui.Make(-4)), Ui.Saved("Night", Ui.Make(-5))];
        // Absent keys: the autostart option is shown as in the installed app, and nothing is written.
        const string absent = @"Software\Luna.Tests.absent\";
        var ui = new Ui(window, language, curves,
            view => view.Startup = new Autostart(absent + "Run", absent + "Approved", @"C:\Luna\Luna.exe"));
        ui.EnterGain("-6");
        ui.Host.CurveChanged = true;
        ui.Publish(ui.Host.State);
        Require(ui.Notice.IsVisible && ui.Field<Button>("Remember").IsEnabled, "no draft or notice");
        return ui;
    }

    // Storage and Changed are only shown as notices, they never become the state of the device.
    private static void HeaderStatus(Window window, string language)
    {
        var connected = Ui.Connected(Ui.Headset(Ui.Make()));
        var away = new DeviceState(Connection.Unavailable, connected.Identity);
        var states = Enum.GetValues<Fault>().Except([Fault.None, Fault.Storage, Fault.Changed])
            // Beside a connected headset the battery and the preset list leave the least room.
            .SelectMany(fault => new[] { away with { Error = fault }, connected with { Error = fault } })
            .Concat(Enum.GetValues<Connection>().Select(status => away with { Status = status }))
            .Append(connected).Append(connected with { Stale = true }).ToArray();
        var ui = new Ui(window, language);
        var found = new List<string>();
        foreach (var (width, height) in new[] { (640, 470), (1060, 620) })
        {
            window.Width = width;
            window.Height = height;
            ui.Select("DeviceTab");
            foreach (var state in states)
            {
                ui.Publish(state);
                var text = ui.Get<TextBlock>("Status");
                var page = ui.Get<StackPanel>("DevicePage");
                var box = Bounds(text, page);
                double wanted = new FormattedText(text.Text, CultureInfo.CurrentCulture, text.FlowDirection,
                    new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize,
                    Brushes.Black, VisualTreeHelper.GetDpi(text).PixelsPerDip).WidthIncludingTrailingWhitespace;
                var wrong = new List<string>();
                if (!text.IsVisible || text.Text.Length == 0) wrong.Add("not shown");
                if (wanted > text.ActualWidth + 1.5) wrong.Add($"needs {wanted:F0}, has {text.ActualWidth:F0}");
                // A parent that runs out of room clips its children without making them narrower.
                for (FrameworkElement? e = text; e != null && e != page; e = VisualTreeHelper.GetParent(e) as FrameworkElement)
                    if (System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(e) is { } clip &&
                        !e.TransformToAncestor(page).TransformBounds(clip.Bounds).Contains(Rect.Inflate(box, -1, -1)))
                        wrong.Add($"clipped by {e.GetType().Name}");
                if (box.Left < -.5 || box.Right > page.ActualWidth + .5) wrong.Add($"spans {box.Left:F0}..{box.Right:F0} of {page.ActualWidth:F0}");
                foreach (var name in new[] { "ToneBox", "Charge" })
                {
                    var other = ui.Get<FrameworkElement>(name);
                    if (!other.IsVisible) continue;
                    var common = Rect.Intersect(box, Bounds(other, page));
                    if (!common.IsEmpty && common.Width > 1 && common.Height > 1) wrong.Add("overlaps " + name);
                }
                if (ReferenceEquals(state, connected))
                    Require(ui.Get<FrameworkElement>("ToneBox").IsVisible && ui.Get<FrameworkElement>("Charge").IsVisible,
                        "no preset list or battery beside a connected headset");
                if (wrong.Count > 0)
                    found.Add($"{width}x{height} {state.Status} {state.Error} '{text.Text}': {string.Join(", ", wrong)}");
            }
        }
        foreach (var line in found) Console.WriteLine($"  STATUS {language} {line}");
        Require(found.Count == 0, $"{found.Count} states, first: {found.FirstOrDefault()}");
    }

    internal static void Run(Window window, Action<bool, string> check)
    {
        void Case(string name, Action body) => Cases.Run(check, "layout: " + name, body).GetAwaiter().GetResult();

        foreach (var language in new[] { "en", "ru", "zh" })
            Case($"{language}, both themes, fits 640x470, 960x540 and 1060x620", () =>
            {
                var ui = Open(window, language);
                var all = new List<string>();
                foreach (var theme in new[] { Theme.Light, Theme.Dark })
                {
                    ui.Host.ConfigureAsync(ui.Host.Settings with { Theme = theme });
                    ui.Flush();
                    foreach (var (width, height) in Sizes)
                    {
                        window.Width = width;
                        window.Height = height;
                        foreach (var (tab, page) in Pages)
                        {
                            ui.Select(tab);
                            var found = new List<string>();
                            Inspect(ui, page, found);
                            all.AddRange(found.Select(f => $"{theme} {width}x{height} {page}: {f}"));
                        }
                    }
                }
                foreach (var line in all) Console.WriteLine($"  LAYOUT {language} {line}");
                Require(all.Count == 0, $"{all.Count} defects, first: {all.FirstOrDefault()}");
            });

        foreach (var language in new[] { "en", "ru", "zh" })
            Case($"{language}: the header status is never cut at 640x470 and 1060x620", () => HeaderStatus(window, language));

        foreach (var language in new[] { "en", "ru", "zh" })
            Case($"{language}: a notice never pushes Apply out of the window at 1060x620", () =>
            {
                var ui = new Ui(window, language);
                var apply = ui.Field<Button>("Remember");
                var scroller = ui.Get<ScrollViewer>("Scroller");
                void Visible(string situation)
                {
                    ui.Flush();
                    double bottom = Bounds(apply, scroller).Bottom;
                    Require(apply.IsVisible && bottom <= scroller.ActualHeight + .5 && Bounds(apply, ui.View).Bottom <= ui.View.ActualHeight + .5,
                        $"{situation}: Apply ends at {bottom:F0}, the page is {scroller.ActualHeight:F0} high, notice {ui.Notice.ActualHeight:F0}");
                }
                ui.Host.Imported = Ui.Make(-4);
                ui.Select("DeviceTab");
                Visible("no notice");
                ui.Host.CurveChanged = true;
                ui.Publish(ui.Host.State);
                Visible("one notice");
                ui.Host.Skipped = [.. Enumerable.Range(1, 12).Select(i => $"Filter {i}: ON NO Fc 1000 Hz")];
                ui.Select("ProfileTab");
                ui.Click(ui.Get<Button>("ImportEq"));
                ui.Select("DeviceTab");
                Require(ui.Notice.IsVisible && ui.Notice.Text.Contains("Filter 12"), "no long notice");
                Visible("long notice");
            });
    }
}
