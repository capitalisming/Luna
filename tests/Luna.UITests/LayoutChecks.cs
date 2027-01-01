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
