using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Luna.App;
using Luna.App.Presentation;
using Luna.Core;
using Luna.Simulator;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// Findings of the stage 3 review.
internal static class Stage3RegressionChecks
{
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

    private static (Ui, Slider) Settings(Window window)
    {
        var ui = new Ui(window);
        ui.View.UseGlass(true);
        ui.Select("SettingsTab");
        return (ui, ui.Get<Slider>("TransparencyOption"));
    }

    private static int Alpha(Ui ui) => ((SolidColorBrush)ui.View.Resources["Paper"]).Color.A;

    internal static void Run(Window window, Action<bool, string> check)
    {
        void Case(string name, Action body) => Cases.Run(check, "review 3: " + name, body).GetAwaiter().GetResult();

        Case("a slider value chosen while the previous one is being saved is shown and stored", () =>
        {
            var (ui, slider) = Settings(window);
            var writing = new TaskCompletionSource();
            ui.Host.Saving = writing.Task;
            int saves = ui.Host.Configurations;
            slider.Value = 30;
            Pump(1500, () => ui.Host.Configurations > saves);
            Require(ui.Host.Configurations == saves + 1, "the first value was not handed over");
            slider.Value = 70;
            int alpha = Alpha(ui);
            ui.Host.Saving = null;
            writing.SetResult();
            ui.Flush();
            Require(slider.Value == 70 && Alpha(ui) == alpha, $"after the first save: slider {slider.Value}, alpha {Alpha(ui)}, not {alpha}");
            Pump(1500, () => ui.Host.Settings.Transparency == 70);
            Pump(50);
            Require(ui.Host.Settings.Transparency == 70 && slider.Value == 70,
                $"stored {ui.Host.Settings.Transparency}, slider {slider.Value}");
        });
        Case("Flush hands over a waiting slider value at once and only once", () =>
        {
            var (ui, slider) = Settings(window);
            int saves = ui.Host.Configurations;
            ui.View.Flush();
            Require(ui.Host.Configurations == saves, "saved although nothing was waiting");
            slider.Value = 25;
            ui.View.Flush();
            Require(ui.Host.Configurations == saves + 1 && ui.Host.Settings.Transparency == 25,
                $"{ui.Host.Configurations - saves} saves, stored {ui.Host.Settings.Transparency}");
            ui.View.Flush();
            Pump(600);
            Require(ui.Host.Configurations == saves + 1, $"{ui.Host.Configurations - saves} saves for one value");
        });
        Case("a slider value still waiting at exit is in the settings file", () =>
        {
            var directory = Directory.CreateTempSubdirectory("luna-flush-");
            var culture = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
            var frame = new DispatcherFrame();
            var other = new Window();
            async Task RunAsync()
            {
                try
                {
                    var store = new LocalStore(directory.FullName);
                    var host = new DesktopHost(other, store, await store.LoadAsync("en"), new LocalLog(directory.FullName), new SimulatedDevice().Registry());
                    var view = new Dashboard(host);
                    ((Slider)view.FindName("TransparencyOption")).Value = 25;
                    view.Flush();
                    await host.StopAsync(null);
                    int stored = (await new LocalStore(directory.FullName).LoadAsync("en")).Data.Settings.Transparency;
                    Require(stored == 25, $"loaded {stored}, not 25");
                }
                finally { frame.Continue = false; }
            }
            try
            {
                var run = other.Dispatcher.InvokeAsync(RunAsync).Task.Unwrap();
                Dispatcher.PushFrame(frame);
                run.GetAwaiter().GetResult();
            }
            finally
            {
                (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = culture;
                other.Close();
                directory.Delete(true);
            }
        });
        Case("a disabled slider looks disabled and a focused one shows the Accent knob", () =>
        {
            var (ui, slider) = Settings(window);
            Require(slider.Opacity == 1, "enabled slider at opacity " + slider.Opacity);
            ui.View.UseGlass(false);
            ui.Flush();
            Require(!slider.IsEnabled && slider.Opacity < 1, $"disabled slider at opacity {slider.Opacity}");
            ui.View.UseGlass(true);
            ui.Flush();
            Require(slider.FocusVisualStyle == null, "the system focus rectangle is still set");
            var knob = Visuals(Visuals(slider).OfType<Thumb>().Single()).OfType<Ellipse>().Single();
            bool Accent() => knob.Fill == ui.View.Resources["Accent"] || knob.Stroke == ui.View.Resources["Accent"];
            Require(!Accent(), "the knob is Accent without focus");
            window.Activate();
            Keyboard.Focus(slider);
            ui.Flush();
            Require(slider.IsKeyboardFocused, "the slider did not take the focus");
            Require(Accent(), $"focused knob: fill {knob.Fill}, stroke {knob.Stroke}");
        });
        Case("text boxes have Luna's menu with Cut, Copy and Paste in all languages", () =>
        {
            foreach (var language in new[] { "en", "ru", "zh" })
            {
                Require(new[] { "Cut", "Copy", "Paste" }.All(Words.Keys.Contains), "no texts Cut, Copy, Paste");
                var ui = new Ui(window, language);
                foreach (var (tab, box) in new[] { ("ProfileTab", ui.Get<TextBox>("CurveName")), ("DeviceTab", ui.Field<TextBox>("Gain")) })
                {
                    ui.Select(tab);
                    var menu = box.ContextMenu ?? throw new InvalidOperationException(box.Name + " has no context menu");
                    menu.PlacementTarget = box;
                    menu.IsOpen = true;
                    ui.Flush();
                    try
                    {
                        var items = menu.Items.OfType<MenuItem>().ToArray();
                        Require(menu.Items.Count == 3 && items.Length == 3, $"{menu.Items.Count} items");
                        var headers = items.Select(i => i.Header as string).ToArray();
                        Require(headers.SequenceEqual([ui.Word("Cut"), ui.Word("Copy"), ui.Word("Paste")]),
                            $"{language}: {string.Join(", ", headers)}");
                        Require(items.Select(i => i.Command).SequenceEqual(
                            [ApplicationCommands.Cut, ApplicationCommands.Copy, ApplicationCommands.Paste]), "wrong commands");
                        var panel = ui.View.Resources["Panel"];
                        Require(menu.Background == panel && !Visuals(menu).OfType<Border>().Any() ||
                            Visuals(menu).OfType<Border>().Any(b => b.Background == panel), "the menu is not painted with Panel");
                    }
                    finally { menu.IsOpen = false; }
                }
            }
        });
        // The command handlers stand in for the clipboard, which belongs to the user and is not touched.
        Case("Paste in the menu goes to the profile name", () =>
        {
            var ui = new Ui(window);
            ui.Select("ProfileTab");
            var box = ui.Get<TextBox>("CurveName");
            window.Activate();
            Keyboard.Focus(box);
            int pasted = 0;
            CommandManager.AddPreviewCanExecuteHandler(box, (_, e) =>
            {
                if (e.Command == ApplicationCommands.Paste) e.CanExecute = e.Handled = true;
            });
            CommandManager.AddPreviewExecutedHandler(box, (_, e) =>
            {
                if (e.Command != ApplicationCommands.Paste) return;
                pasted++;
                e.Handled = true;
            });
            var menu = box.ContextMenu ?? throw new InvalidOperationException("no context menu");
            menu.PlacementTarget = box;
            menu.IsOpen = true;
            ui.Flush();
            try
            {
                var paste = menu.Items.OfType<MenuItem>().Single(i => i.Command == ApplicationCommands.Paste);
                Require(paste.IsEnabled, "Paste is disabled");
                ((IInvokeProvider)new MenuItemAutomationPeer(paste).GetPattern(PatternInterface.Invoke)).Invoke();
                Pump(300, () => pasted > 0);
                Require(pasted == 1, $"the profile name got Paste {pasted} times");
            }
            finally { menu.IsOpen = false; }
        });
        Case("a band edit started during the curve transition uses the final scale", () =>
        {
            var motion = Motion.Enabled;
            try
            {
                Motion.Enabled = () => false;
                var ui = new Ui(window);
                var plot = ui.Field<BandPlot>("Plot");
                Point[] Positions() => Enumerable.Range(0, plot.BandCount).Select(plot.Position).ToArray();
                void Render() { plot.UpdateResponse(); ui.View.UpdateLayout(); }
                ui.Load(Ui.Make(-1));
                Motion.Enabled = () => true;
                // Far outside the usual 6 dB, so the scale has a long way to go.
                ui.Host.Publish(Ui.Connected(Ui.Headset(Ui.Make(-17, -10))));
                ui.View.UpdateLayout();
                Pump(60);
                Require(plot.Drawn(2000) != plot.ResponseAt(2000), "no transition to interrupt");
                // As a press on a marker does: refresh without a replacement, take the mouse, then render.
                plot.UpdateResponse();
                Require(plot.CaptureMouse(), "the mouse cannot be captured here");
                Point[] held;
                try
                {
                    ui.View.UpdateLayout();
                    held = Positions();
                }
                finally { plot.ReleaseMouseCapture(); }
                Render();
                var final = Positions();
                Require(held.Zip(final).All(p => (p.First - p.Second).Length < .01),
                    $"with the mouse held a marker is {held.Zip(final).Max(p => (p.First - p.Second).Length):F1} px off the final scale");
            }
            finally { Motion.Enabled = motion; }
        });
        Case("a Personalization switch that does not exist counts as on", () =>
            Require(DesktopHost.Personalization("Luna.Tests.NoSuchSwitch"), "off"));
        TextMenuCases(Case, window);
        PointLabelCase(Case, window);
    }

    // Everything a visual has drawn, in drawing order, in its own coordinates.
    private static IEnumerable<(Drawing Drawing, Rect Bounds)> Drawn(Drawing drawing, Matrix transform)
    {
        if (drawing is DrawingGroup group)
        {
            if (group.Transform != null) transform = group.Transform.Value * transform;
            foreach (var child in group.Children)
                foreach (var next in Drawn(child, transform)) yield return next;
        }
        else yield return (drawing, Rect.Transform(drawing.Bounds, transform));
    }

    // What is wrong with the text of the selected point as drawn now, or null.
    private static string? PointLabel(BandPlot plot, string unit)
    {
        var drawn = Drawn(VisualTreeHelper.GetDrawing(plot), Matrix.Identity).ToArray();
        var dashed = drawn.Where(d => d.Drawing is GeometryDrawing { Pen.DashStyle.Dashes.Count: > 0, Geometry: LineGeometry }).ToArray();
        // The selected marker is the last circle, and its text is all that is drawn after it.
        int marker = Array.FindLastIndex(drawn, d => d.Drawing is GeometryDrawing { Geometry: EllipseGeometry });
        Require(dashed.Length == 1 && marker >= 0, "no dashed zero line or no marker in the drawing");
        var runs = drawn.Skip(marker + 1).Where(d => d.Drawing is GlyphRunDrawing).ToArray();
        string value = string.Concat(runs.SelectMany(d => ((GlyphRunDrawing)d.Drawing).GlyphRun.Characters));
        Require(value.EndsWith(unit, StringComparison.Ordinal), $"no text of the selected point, found '{value}'");
        var text = runs.Aggregate(Rect.Empty, (all, d) => Rect.Union(all, d.Bounds));

        var line = (LineGeometry)((GeometryDrawing)dashed[0].Drawing).Geometry;
        double half = ((GeometryDrawing)dashed[0].Drawing).Pen.Thickness / 2;
        var zero = new Rect(line.StartPoint, line.EndPoint);
        zero.Inflate(0, half);
        var dot = drawn[marker].Bounds;
        string at = $"'{value}' at {text.Top:F1}..{text.Bottom:F1}";
        if (text.IntersectsWith(zero)) return $"{at} touches the dashed line at {line.StartPoint.Y:F1}";
        if (text.IntersectsWith(dot)) return $"{at} covers its marker at {dot.Top:F1}..{dot.Bottom:F1}";
        return new Rect(plot.RenderSize).Contains(text) ? null :
            $"{at}, {text.Left:F1}..{text.Right:F1}, leaves the plot of {plot.ActualWidth:F0}x{plot.ActualHeight:F0}";
    }

    private static void PointLabelCase(Action<string, Action> Case, Window window) =>
        Case("the text of the selected point stays clear of the dashed zero line at every level", () =>
        {
            var motion = Motion.Enabled;
            var wrong = new List<string>();
            try
            {
                Motion.Enabled = () => false;
                foreach (var (language, unit) in new[] { ("en", "dB"), ("ru", "дБ") })
                {
                    var ui = new Ui(window, language);
                    ui.Load(Ui.Make(0));
                    // Without the automatic preamp the point is drawn at the level that is typed in.
                    ui.Field<CheckBox>("AutoPreamp").IsChecked = false;
                    var plot = ui.Field<BandPlot>("Plot");
                    var gain = ui.Field<TextBox>("Gain");
                    foreach (var (width, height) in new[] { (640, 470), (1060, 620) })
                    {
                        window.Width = width;
                        window.Height = height;
                        ui.Flush();
                        for (double level = -18; level <= 12; level += level is >= -8 and < 4 ? .5 : 2)
                        {
                            gain.Text = level.ToString(CultureInfo.InvariantCulture);
                            gain.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, gain, ui.Editor)
                            { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
                            ui.View.UpdateLayout();
                            Require(plot.ResponseAt(2000) is var shown && Math.Abs(shown - level) < .01, $"the point is at {shown}, not {level}");
                            if (PointLabel(plot, unit) is { } problem) wrong.Add($"{language} {width}x{height} {level} dB: {problem}");
                        }
                    }
                }
            }
            finally { Motion.Enabled = motion; }
            Require(wrong.Count == 0, $"{wrong.Count} levels, first: {wrong.FirstOrDefault()}");
        });

    // Returns even if something keeps the dispatcher busy above Background priority, where Pump and Flush would hang.
    private static void Settle()
    {
        var frame = new DispatcherFrame();
        var dispatcher = Dispatcher.CurrentDispatcher;
        _ = Task.Delay(150).ContinueWith(_ => dispatcher.BeginInvoke(DispatcherPriority.Send, () => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    // The menu key, as the keyboard sends it.
    private static ContextMenu MenuKey(TextBox box)
    {
        var menu = box.ContextMenu ?? throw new InvalidOperationException("no context menu");
        InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, Key.Apps)
        { RoutedEvent = Keyboard.KeyUpEvent });
        Settle();
        Require(menu.IsOpen, "the menu did not stay open");
        Require(Keyboard.FocusedElement is ContextMenu or MenuItem, "the menu did not take the focus: " + Keyboard.FocusedElement);
        return menu;
    }

    // Chooses Paste while handlers on the box stand in for the clipboard. Returns the selections it would replace.
    private static List<string> Paste(ContextMenu menu, TextBox box)
    {
        var reached = new List<string>();
        CanExecuteRoutedEventHandler can = (_, e) =>
        {
            if (e.Command == ApplicationCommands.Paste) e.CanExecute = e.Handled = true;
        };
        ExecutedRoutedEventHandler run = (_, e) =>
        {
            if (e.Command != ApplicationCommands.Paste) return;
            reached.Add(box.SelectedText);
            e.Handled = true;
        };
        CommandManager.AddPreviewCanExecuteHandler(box, can);
        CommandManager.AddPreviewExecutedHandler(box, run);
        try
        {
            CommandManager.InvalidateRequerySuggested();
            Settle();
            var item = menu.Items.OfType<MenuItem>().Single(i => i.Command == ApplicationCommands.Paste);
            ((IInvokeProvider)new MenuItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();
            Settle();
        }
        finally
        {
            CommandManager.RemovePreviewCanExecuteHandler(box, can);
            CommandManager.RemovePreviewExecutedHandler(box, run);
        }
        return reached;
    }

    private static void Close(ContextMenu menu)
    {
        menu.IsOpen = false;
        Settle();
    }

    private static void TextMenuCases(Action<string, Action> Case, Window window)
    {
        (Ui, TextBox) Rename(string typed)
        {
            var ui = new Ui(window, curves: Ui.Three());
            ui.Select("ProfileTab");
            window.Activate();
            ui.Click(ui.Row("Rename", "Alpha"));
            var box = ui.RenameBox("Alpha") ?? throw new InvalidOperationException("no rename box");
            Require(box.IsKeyboardFocused, "the rename box has no focus");
            box.Text = typed;
            return (ui, box);
        }

        Case("the menu key on the rename box keeps it and its text, Paste reaches it and Enter renames", () =>
        {
            var (ui, box) = Rename("Delta");
            var id = ui.Host.Curves.Single(c => c.Name == "Alpha").Id;
            box.Select(0, 3);
            var menu = MenuKey(box);
            try
            {
                Require(ReferenceEquals(ui.RenameBox("Alpha"), box) && box.Text == "Delta" && ui.Host.Renames.Count == 0,
                    $"the box left its row or changed: '{box.Text}', {ui.Host.Renames.Count} renames");
                var reached = Paste(menu, box);
                Require(reached is ["Del"], $"Paste reached the box {reached.Count} times, selection '{reached.FirstOrDefault()}'");
            }
            finally { Close(menu); }
            Require(ReferenceEquals(ui.RenameBox("Alpha"), box) && box.IsKeyboardFocused && box.Text == "Delta",
                $"after the menu: focused {box.IsKeyboardFocused}, '{box.Text}'");
            ui.Key(box, Key.Enter);
            Require(ui.Host.Renames is [var call] && call.Id == id && call.Name == "Delta" && ui.Listed("Delta"),
                $"{ui.Host.Renames.Count} renames");
        });
        Case("after the menu, focus moving to another control still cancels the rename", () =>
        {
            var (ui, box) = Rename("Delta");
            Close(MenuKey(box));
            Require(ReferenceEquals(ui.RenameBox("Alpha"), box) && box.IsKeyboardFocused, "the box did not survive the menu");
            Keyboard.Focus(ui.Get<TextBox>("CurveName"));
            ui.Flush();
            Require(ui.RenameBox("Alpha") == null && ui.Listed("Alpha") && ui.Host.Renames.Count == 0, "not cancelled");
        });

        // The field of the 2 kHz band of a freshly loaded curve, so nothing can be undone yet.
        (Ui, TextBox, BandPlot) Field(string name)
        {
            var ui = new Ui(window);
            ui.Load(Ui.Make(-1));
            window.Activate();
            var box = ui.Field<TextBox>(name);
            var plot = ui.Field<BandPlot>("Plot");
            Keyboard.Focus(plot);
            ui.Flush();
            Keyboard.Focus(box);
            ui.Flush();
            Require(box.IsKeyboardFocused && box.Text.Length > 1, "no focus in " + name);
            return (ui, box, plot);
        }

        foreach (var (name, valid, halves) in new[]
        {
            ("Frequency", "2500", new[] { "25", "2", "" }),
            ("Gain", "-3", new[] { "-", "", "-2" })
        })
        {
            Case($"{name}: a partial selection survives the menu and keyboard focus still selects everything", () =>
            {
                var (ui, box, plot) = Field(name);
                Require(box.SelectedText == box.Text, $"focus selected '{box.SelectedText}' of '{box.Text}'");
                string text = box.Text;
                box.Select(1, 1);
                string part = box.SelectedText;
                var menu = MenuKey(box);
                try
                {
                    var reached = Paste(menu, box);
                    Require(reached.SequenceEqual([part]), $"Paste would replace '{string.Join("|", reached)}', selected was '{part}'");
                }
                finally { Close(menu); }
                Require(box.IsKeyboardFocused && box.Text == text && box.SelectionStart == 1 && box.SelectionLength == 1,
                    $"after the menu: focused {box.IsKeyboardFocused}, '{box.Text}', selection {box.SelectionStart}+{box.SelectionLength}");
                Keyboard.Focus(plot);
                ui.Flush();
                Keyboard.Focus(box);
                ui.Flush();
                Require(box.SelectedText == box.Text, $"focus selected '{box.SelectedText}' of '{box.Text}'");
            });
            Case($"{name}: an unfinished value waits while the menu is open, then Enter commits", () =>
            {
                foreach (var typed in halves)
                {
                    var (ui, box, _) = Field(name);
                    var before = ui.Editor.ToCurve();
                    box.Text = typed;
                    var menu = MenuKey(box);
                    try
                    {
                        Require(box.Text == typed, $"'{typed}' was replaced by '{box.Text}'");
                        Require(ui.Editor.ToCurve() == before && !ui.Field<Button>("Undo").IsEnabled, $"'{typed}' was committed");
                        Require(!ui.Field<TextBlock>("Error").IsVisible, $"'{typed}' was reported: {ui.Field<TextBlock>("Error").Text}");
                    }
                    finally { Close(menu); }
                    Require(box.IsKeyboardFocused && box.Text == typed && ui.Editor.ToCurve() == before &&
                        !ui.Field<TextBlock>("Error").IsVisible, $"after the menu '{typed}' became '{box.Text}'");
                    box.Text = valid;
                    ui.Key(box, Key.Enter);
                    var band = ui.Editor.ToCurve().Bands[6];
                    double got = name == "Frequency" ? band.Hertz : band.Gain;
                    Require(got == double.Parse(valid, CultureInfo.InvariantCulture) && ui.Field<Button>("Undo").IsEnabled,
                        $"Enter after '{typed}' left {got}");
                }
            });
        }
    }
}
