using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Luna.App.Presentation;
using Luna.Core;
using Luna.Devices.Moondrop;

namespace Luna.UITests;

// Automatic preamp and the loudness hint on a connected headset.
internal static class PreampChecks
{
    private static readonly int[] Frequencies = [31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    // One band at 2000 Hz differs from flat.
    private static Curve One(double gain, double preamp) => new(
        [.. Frequencies.Select(hz => new Filter(Shape.Peak, hz, 1, hz == 2000 ? gain : 0))], preamp);

    // The Studio preset as the headset holds it, with the preamp of the old sum-of-boosts rule.
    private static Curve OldStudio()
    {
        (int Hz, double Db, double Q)[] bands = [(26, 1.6, .65), (55, 1.8, .75), (110, .3, 1), (230, -1.1, .8),
            (460, .2, 1), (930, .55, 1), (2000, 2.5, 1.4), (4100, .7, 1), (8800, .2, 1), (16500, 0, 1)];
        return SoundProfiles.Normalize(new([.. bands.Select(b => new Filter(Shape.Peak, b.Hz, b.Q, b.Db))], -7.85));
    }

    private static DeviceState Connected(Curve curve) => new(Connection.Connected,
        new(0x35D8, 0x0133, "Test", "Test", "test", "test", Transport.UsbHid, 4),
        new(true, new(Support.Supported), 83, Sound: new("1.5.3", curve, false, true, new(true, 100, 0), OutputGain.High,
            new AudioLevel(0.5f, false), new AudioLevel(0.25f, false))), Stale: false);

    private static bool Same(Curve a, Curve b) => Math.Abs(a.Preamp - b.Preamp) < 1d / 256 && a.Bands.SequenceEqual(b.Bands);

    internal static void Run(Window window, Action<bool, string> check)
    {
        var host = new TestHost();
        var view = new Dashboard(host);
        window.Width = 1060;
        window.Height = 620;
        window.Content = view;
        void Flush() => view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Flush();
        T Get<T>(string name) where T : FrameworkElement =>
            view.FindName(name) as T ?? throw new InvalidOperationException("Missing element " + name);
        var editor = Get<BandEditor>("Editor");
        T Field<T>(string name) where T : FrameworkElement =>
            editor.FindName(name) as T ?? throw new InvalidOperationException("Missing element " + name);
        var auto = Field<CheckBox>("AutoPreamp");
        var louder = Field<TextBlock>("Louder");
        var plot = Field<BandPlot>("Plot");
        var undo = Field<Button>("Undo");
        var redo = Field<Button>("Redo");
        void Raise(ButtonBase button) { button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Flush(); view.UpdateLayout(); }
        void Publish(DeviceState state) { host.Publish(state); Flush(); view.UpdateLayout(); }
        // Another curve first, so that the draft and the history start empty.
        void Load(Curve curve) { Publish(Connected(One(-12, -20))); Publish(Connected(curve)); }
        void Enter(string name, string value)
        {
            var field = Field<TextBox>(name);
            field.Text = value;
            field.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, field, editor)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Flush();
            view.UpdateLayout();
        }
        void Press(Key key)
        {
            plot.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(plot), 0, key)
                { RoutedEvent = UIElement.PreviewKeyDownEvent });
            Flush();
        }
        void Click() { auto.IsChecked = auto.IsChecked != true; Raise(auto); }
        void Automate()
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(auto);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
            Flush();
            view.UpdateLayout();
        }
        void Tone(int index) { Get<ComboBox>("ToneBox").SelectedIndex = index; Flush(); view.UpdateLayout(); }
        double Number(string name) => double.Parse(Field<TextBox>(name).Text.Replace(',', '.'), CultureInfo.InvariantCulture);
        double Preamp() => Math.Round(Number("Preamp") * 256) / 256;
        bool Gain(double value) => Math.Abs(Number("Gain") - value) < .005;
        bool CanApply() => Field<Button>("Remember").IsEnabled;
        bool Error() => Field<TextBlock>("Error").IsVisible;
        bool Auto(double gain) => auto.IsChecked == true && Preamp() == SoundProfiles.AutoPreamp(One(gain, 0));
        Curve Apply()
        {
            host.Submitted.Clear();
            Raise(Field<Button>("Remember"));
            var sent = host.Submitted is [SetCurve change] ? change.Value
                : throw new InvalidOperationException("Apply did not send one curve");
            host.Submitted.Clear();
            return sent;
        }

        host.UsePhysical(Connected(One(-1, 0)));
        Flush();
        view.UpdateLayout();
        check(auto.IsVisible && auto.IsChecked == true && !CanApply() && !louder.IsVisible && host.Submitted.Count == 0,
            "a curve at its automatic preamp loads checked");
        Load(One(2, -5));
        check(auto.IsChecked == false && Preamp() == -5 && !CanApply() && !louder.IsVisible,
            "a curve with another preamp loads unchecked and unchanged");
        Load(One(2, SoundProfiles.AutoPreamp(One(2, 0))));
        check(Auto(2) && !CanApply() && host.Submitted.Count == 0, "a boosted curve at its automatic preamp loads checked");

        // Each edit brings its preamp with it, in one undo step.
        void Edit(string name, Action edit)
        {
            Load(One(-1, 0));
            edit();
            var sent = Apply();
            check(auto.IsChecked == true && Math.Abs(sent.Preamp - SoundProfiles.AutoPreamp(sent)) < 1e-9 && !Error(),
                name + " sets the automatic preamp");
            Raise(undo);
            check(auto.IsChecked == true && Preamp() == 0 && Gain(-1) && !CanApply() && !undo.IsEnabled,
                name + " is one undo step");
            Raise(redo);
            check(auto.IsChecked == true && Math.Abs(Preamp() - sent.Preamp) < 1d / 256 && CanApply() && !redo.IsEnabled,
                name + " is redone with its preamp");
        }
        Edit("gain", () => Enter("Gain", "3"));
        Edit("frequency", () => Enter("Frequency", "3000"));
        Edit("Q", () => { Enter("Gain", "3"); Raise(undo); Enter("Q", "2"); });
        Edit("filter type", () => { Field<ComboBox>("FilterBox").SelectedIndex = 0; Flush(); });

        Load(One(-1, 0));
        Enter("Gain", "3");
        check(Auto(3) && CanApply() && !Error(), "a boost can be applied at once");
        Raise(Field<Button>("Reset"));
        check(Gain(0) && Preamp() == 0 && auto.IsChecked == true, "reset sets the automatic preamp");
        Raise(undo);
        check(Gain(3) && Auto(3), "reset is one undo step");
        Press(Key.Up);
        check(Gain(3.1) && Auto(Math.Round(3.1 * 256) / 256), "a keyboard step sets the automatic preamp");

        Load(One(-1, 0));
        Enter("Preamp", "-9");
        check(auto.IsChecked == false && Preamp() == -9, "a typed preamp unchecks");
        Tone(1);
        var studio = Apply();
        check(auto.IsChecked == true && Math.Abs(studio.Preamp - SoundProfiles.AutoPreamp(studio)) < 1e-9 &&
            Math.Abs(studio.Preamp + 3.84) < .02, "a preset turns the automatic preamp on");
        Raise(undo);
        check(auto.IsChecked == false && Preamp() == -9 && Gain(-1), "a preset is one undo step");
        Raise(redo);
        check(auto.IsChecked == true && Math.Abs(Preamp() - studio.Preamp) < 1d / 256, "redo turns it on again");
        Tone(0);
        check(auto.IsChecked == true && Preamp() == 0, "the flat preset needs no preamp");

        // A manual preamp keeps the old protection. Checking the box again solves it.
        foreach (var (toggle, how) in new (Action, string)[] { (Click, "click"), (Automate, "automation") })
        {
            Load(One(-1, 0));
            Enter("Preamp", "-9");
            Enter("Gain", "3");
            check(auto.IsChecked == false && Preamp() == -9 && CanApply(), how + ": a manual preamp is not replaced");
            Enter("Preamp", "0");
            check(auto.IsChecked == false && !CanApply() && Error(), how + ": an unsafe manual preamp blocks apply");
            host.Submitted.Clear();
            toggle();
            check(Auto(3) && CanApply() && !Error() && host.Submitted.Count == 0, how + ": checking sets the preamp");
            Raise(undo);
            check(auto.IsChecked == false && Preamp() == 0 && Gain(3) && Error(), how + ": checking is one undo step");
            Raise(redo);
            check(Auto(3), how + ": redo checks again");
            double kept = Preamp();
            toggle();
            check(auto.IsChecked == false && Preamp() == kept && CanApply() && host.Submitted.Count == 0,
                how + ": unchecking keeps the preamp");
            Enter("Gain", "6");
            check(Preamp() == kept && !CanApply() && Error(), how + ": unchecked edits keep the preamp");
        }

        // An opened file keeps its own preamp.
        void Import(Curve file)
        {
            host.Imported = file;
            Get<RadioButton>("ProfileTab").IsChecked = true;
            Raise(Get<Button>("ImportEq"));
            view.UpdateLayout();
        }
        Load(One(-1, 0));
        Import(One(3, -10));
        check(auto.IsChecked == false && Preamp() == -10 && Gain(3) && host.Submitted.Count == 0, "a file keeps its preamp");
        Raise(undo);
        check(auto.IsChecked == true && Preamp() == 0 && Gain(-1), "undo of an opened file restores the box");
        Import(One(3, SoundProfiles.AutoPreamp(One(3, 0))));
        check(Auto(3), "a file at the automatic preamp is checked");

        // Confirmation by the headset changes neither the box nor the history.
        void Confirm(string name, bool expected)
        {
            var sent = Apply();
            Publish(Connected(sent) with { Saving = true });
            Publish(Connected(sent with { Bands = [.. sent.Bands] }));
            check(auto.IsChecked == expected && Math.Abs(Preamp() - sent.Preamp) < 1d / 256 && !CanApply() && undo.IsEnabled,
                name + " stays after confirmation");
            check(!louder.IsVisible, name + ": no loudness hint after apply");
        }
        Load(One(-1, 0));
        Enter("Gain", "3");
        Confirm("checked", true);
        Load(One(-1, 0));
        Enter("Gain", "3");
        Click();
        Confirm("unchecked at the same value", false);

        // The loudness hint.
        bool Hint(Curve device, Curve draft, string unit, string word)
        {
            int decibels = (int)Math.Round(SoundProfiles.Loudness(draft) - SoundProfiles.Loudness(device));
            return louder.IsVisible && louder.Text.Contains(decibels.ToString(CultureInfo.InvariantCulture)) &&
                louder.Text.Contains(unit) && louder.Text.Contains(word, StringComparison.OrdinalIgnoreCase);
        }
        var old = OldStudio();
        var raised = old with { Preamp = SoundProfiles.AutoPreamp(old) };
        Load(old);
        check(auto.IsChecked == false && !louder.IsVisible, "old Studio loads unchecked");
        Click();
        check(Math.Round(SoundProfiles.Loudness(raised) - SoundProfiles.Loudness(old)) == 4 &&
            Hint(old, raised, "дБ", "громче") && CanApply() && host.Submitted.Count == 0, "Studio is reported 4 dB louder");
        foreach (var name in new[] { "AutoPreamp", "Louder", "Remember" })
        {
            var element = Field<FrameworkElement>(name);
            var scroller = Get<ScrollViewer>("Scroller");
            var bounds = element.TransformToAncestor(scroller).TransformBounds(new Rect(element.RenderSize));
            check(element.IsVisible && bounds.Left >= -.5 && bounds.Top >= -.5 && bounds.Right <= scroller.ViewportWidth + .5 &&
                bounds.Bottom <= scroller.ViewportHeight + .5, name + " with the hint fits the default window");
        }
        host.ConfigureAsync(new("en", Theme.Light));
        Flush();
        view.UpdateLayout();
        check(Hint(old, raised, "dB", "louder"), "loudness hint in English");
        host.ConfigureAsync(new("ru", Theme.Light));
        Flush();
        view.UpdateLayout();
        check(Hint(old, raised, "дБ", "громче"), "loudness hint in Russian");
        Raise(undo);
        check(!louder.IsVisible, "no hint without a change");
        Enter("Preamp", "-12");
        check(!louder.IsVisible, "no hint for a quieter draft");

        Load(One(0, -5));
        Enter("Preamp", "-4.75");
        check(!louder.IsVisible, "no hint below half a decibel");
        Enter("Preamp", "-4.25");
        check(Hint(One(0, -5), One(0, -4.25), "дБ", "громче"), "three quarters round to 1 dB");
        Enter("Preamp", "0");
        check(Hint(One(0, -5), One(0, 0), "дБ", "громче"), "hint follows the draft");
        Apply(); // Returns at once: a dialog would block here.
        Publish(Connected(One(0, 0)));
        check(!louder.IsVisible, "hint gone after apply");

        // The simulator has neither control.
        host.SwitchModeAsync();
        Flush();
        view.UpdateLayout();
        Get<RadioButton>("DeviceTab").IsChecked = true;
        view.UpdateLayout();
        check(!auto.IsVisible && !louder.IsVisible, "simulator has no automatic preamp");
        double before = plot.ResponseAt(2000);
        Enter("Gain", "3");
        check(!auto.IsVisible && !louder.IsVisible && plot.ResponseAt(2000) != before && undo.IsEnabled, "simulator edit");
        Raise(undo);
        check(plot.ResponseAt(2000) == before && !undo.IsEnabled, "simulator edit is one step as before");
    }
}
