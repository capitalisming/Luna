using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Luna.App.Presentation;

namespace Luna.UITests;

internal static class TabChecks
{
    private static IEnumerable<FrameworkElement> Inside(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element) yield return element;
            foreach (var next in Inside(child)) yield return next;
        }
    }

    private static bool Framed(FrameworkElement element) => element is Border { IsVisible: true } border &&
        border.BorderThickness != default && border.BorderBrush is { } brush &&
        !(brush is SolidColorBrush solid && solid.Color.A == 0);

    private static bool Dotted(Style style)
    {
        var probe = new Control { Style = style };
        probe.ApplyTemplate();
        return Inside(probe).OfType<Shape>().Any(s => s.StrokeDashArray.Count > 0);
    }

    internal static void Run(Window window, Action<bool, string> check)
    {
        var host = new TestHost();
        var view = new Dashboard(host, diagnostics: true);
        window.Width = 1060;
        window.Height = 620;
        window.Content = view;
        void Flush() { view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); view.UpdateLayout(); }
        Flush();
        var editor = (BandEditor)view.FindName("Editor");

        foreach (var name in new[] { "DeviceTab", "MicTab", "ProfileTab", "SettingsTab" })
        {
            var tab = (RadioButton)view.FindName(name);
            tab.IsChecked = true;
            window.Activate();
            Keyboard.Focus(tab);
            Flush();
            check(tab.IsKeyboardFocused, name + " takes keyboard focus");
            check(!Inside(tab).Any(Framed), name + " has no frame of its own when focused");
            check(tab.FocusVisualStyle is { } style && style != new RadioButton().FocusVisualStyle &&
                style != view.TryFindResource(SystemParameters.FocusVisualStyleKey) && !Dotted(style),
                name + " has its own focus visual");

            // The selection dot is the only tiny shape in a tab.
            var dot = Inside(tab).Where(e => e is Border or Shape && e.IsVisible &&
                e.ActualWidth is > 0 and <= 8 && e.ActualHeight is > 0 and <= 8).ToArray();
            var area = new Rect(-.01, -.01, tab.ActualWidth + .02, tab.ActualHeight + .02);
            check(dot.Length == 1 && area.Contains(dot[0].TransformToAncestor(tab).TransformBounds(new Rect(dot[0].RenderSize))),
                name + " keeps its dot inside");
        }

        var settings = (RadioButton)view.FindName("SettingsTab");
        var gear = Inside(settings).OfType<TextBlock>().Single(t => t.FontFamily.Source.Contains("Icons"));
        var centre = gear.TransformToAncestor(settings).Transform(new Point(gear.ActualWidth / 2, gear.ActualHeight / 2));
        check(Math.Abs(centre.X - settings.ActualWidth / 2) <= 1, "gear is centred in its tab");

        var plain = new List<string>();
        foreach (var name in new[] { "Retry", "RefreshButton", "LaunchButton", "LeaveButton", "ImportEq", "ExportEq",
            "ApplyButton", "SaveButton", "Enc", "Indicator", "Prompts", "TrayOption", "Logging", "ToneBox", "Output",
            "LanguageBox", "ThemeBox", "Choices", "Undo", "Redo", "Reset", "Recall", "Remember", "EnabledBand",
            "AutoPreamp", "FilterBox" })
        {
            var element = (view.FindName(name) ?? editor.FindName(name)) as FrameworkElement;
            if (element is not (Button or CheckBox or ComboBox) || element.FocusVisualStyle != null) plain.Add(name);
        }
        check(plain.Count == 0, "buttons, boxes and lists draw no dotted frame: " + string.Join(", ", plain));
    }
}
