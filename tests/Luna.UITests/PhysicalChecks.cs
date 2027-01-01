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

// A connected headset as the dashboard sees it. TestHost only records requests.
internal static class PhysicalChecks
{
    private static readonly int[] Frequencies = [31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    // Always new instances, as after a fresh read of the headset.
    private static Curve DeviceCurve(double gain = -1) => new(
        [.. Frequencies.Select(hz => new Filter(Shape.Peak, hz, 1, hz == 2000 ? gain : 0))], 0);

    private static Sound DeviceSound(Curve? curve = null, string firmware = "1.5.3", bool enc = false, bool led = true,
        bool voice = true, OutputGain gain = OutputGain.High) =>
        new(firmware, curve ?? DeviceCurve(), enc, led, new Voice(voice, 100, 0), gain,
            new AudioLevel(0.5f, false), new AudioLevel(0.25f, false));

    private static readonly DeviceIdentity Identity = new(0x35D8, 0x0133, "Test", "Test", "test", "test", Transport.UsbHid, 4);

    private static DeviceState Connected(Sound sound) => new(Connection.Connected, Identity,
        new(true, new(Support.Supported), 83, Sound: sound), Stale: false);

    internal static void Run(Window window, Action<bool, string> check)
    {
        var host = new TestHost();
        var view = new Dashboard(host);
        window.Width = 900;
        window.Height = 700;
        window.Content = view;
        void Flush() => view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Flush();

        T Get<T>(string name) where T : FrameworkElement =>
            view.FindName(name) as T ?? throw new InvalidOperationException("Missing element " + name);
        var editor = Get<BandEditor>("Editor");
        T Field<T>(string name) where T : FrameworkElement =>
            editor.FindName(name) as T ?? throw new InvalidOperationException("Missing element " + name);
        var plot = Field<BandPlot>("Plot");
        void Select(string tab) { Get<RadioButton>(tab).IsChecked = true; view.UpdateLayout(); }
        void Raise(ButtonBase button) { button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Flush(); }
        void Publish(DeviceState state) { host.Publish(state); Flush(); view.UpdateLayout(); }
        void Enter(string name, string value)
        {
            var field = Field<TextBox>(name);
            field.Text = value;
            field.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, field, editor)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
        }
        double Value(string name) => double.Parse(Field<TextBox>(name).Text.Replace(',', '.'), CultureInfo.InvariantCulture);
        bool Near(double a, double b) => Math.Abs(a - b) <= 1d / 256;
        bool Shows(double gain) => Field<TextBox>("Frequency").Text == "2000" && Near(Value("Gain"), gain) &&
            Math.Abs(plot.ResponseAt(2000) - gain) < .05;
        bool Notice() => Get<TextBlock>("Notice").IsVisible && Get<TextBlock>("Notice").Text.Length > 0;
        bool CanSave() => Field<Button>("Remember").IsEnabled;

        // Simulator first, as in the application before the mode switch.
        Select("MicTab");
        check(!Get<CheckBox>("Enc").IsEnabled, "simulator has no ENC control");
        Select("ProfileTab");
        check(Get<StackPanel>("DemoProfiles").IsVisible && !Get<StackPanel>("JsonProfiles").IsVisible, "simulator profiles");
        Select("DeviceTab");

        var sound = DeviceSound();
        host.UsePhysical(Connected(sound));
        Flush();
        view.UpdateLayout();
        check(Get<TextBlock>("Status").Text == "Подключено", "headset connected");
        check(Get<StackPanel>("Charge").IsVisible && Get<TextBlock>("Percent").Text.Contains("83"), "headset battery");
        check(!Get<Border>("Badge").IsVisible, "no demo badge on a headset");
        check(editor.IsVisible && editor.IsEnabled && !Get<StackPanel>("UnavailablePanel").IsVisible, "headset EQ available");
        check(plot.BandCount == 10 && Shows(-1) && !CanSave(), "device curve shown unchanged");
        check(Get<RadioButton>("ProfileTab").IsVisible, "headset profiles tab");
        Select("ProfileTab");
        check(Get<StackPanel>("JsonProfiles").IsVisible && !Get<StackPanel>("DemoProfiles").IsVisible, "JSON profiles only");
        Select("DeviceTab");
        check(host.Submitted.Count == 0, "rendering submits nothing");

        // EQ editing is a local draft until the explicit button.
        Enter("Gain", "-2");
        check(Shows(-2) && CanSave() && host.Submitted.Count == 0, "editing sends nothing");
        Raise(Field<Button>("Remember"));
        check(host.Submitted is [SetCurve first] && ReferenceEquals(first.Expected, sound) &&
            first.Value.Bands.SequenceEqual(DeviceCurve(-2).Bands) && first.Value.Preamp == 0, "one curve for the confirmed sound");
        host.Submitted.Clear();

        // The draft survives re-reads and a temporary loss of link.
        sound = DeviceSound();
        Publish(Connected(sound));
        check(Shows(-2) && CanSave(), "equal curve keeps the draft");
        Publish(new(Connection.Unavailable, Identity, Error: Fault.LinkLost));
        Publish(new(Connection.Reconnecting));
        Publish(new(Connection.Connecting, Identity));
        sound = DeviceSound();
        Publish(Connected(sound));
        check(editor.IsVisible && Shows(-2) && CanSave(), "link loss keeps the draft");
        Raise(Field<Button>("Remember"));
        check(host.Submitted is [SetCurve again] && ReferenceEquals(again.Expected, sound), "draft targets the latest read");
        host.Submitted.Clear();
        sound = DeviceSound(DeviceCurve(-3));
        Publish(Connected(sound));
        check(Shows(-3) && !CanSave(), "different device curve replaces the draft");

        // Headroom. Only a manual preamp can leave a boost uncovered.
        void ManualPreamp()
        {
            var auto = Field<CheckBox>("AutoPreamp");
            if (auto.IsChecked != true) return;
            auto.IsChecked = false;
            Raise(auto);
        }
        ManualPreamp();
        Enter("Gain", "3");
        check(!CanSave() && Field<TextBlock>("Error").IsVisible, "boost without headroom blocked");
        Get<ComboBox>("ToneBox").SelectedIndex = 1;
        Flush();
        view.UpdateLayout();
        check(CanSave() && Get<ComboBox>("ToneBox").SelectedIndex == 1 && Value("Preamp") < 0, "studio preset makes its own headroom");
        check(host.Submitted.Count == 0, "preset is a draft");
        Raise(Field<Button>("Remember"));
        check(host.Submitted is [SetCurve studio] && Near(studio.Value.Bands[6].Gain, 2.5) &&
            studio.Value.Preamp < 0 && SoundProfiles.Peak(studio.Value) <= 1d / 256, "studio curve covered by preamp");
        host.Submitted.Clear();

        // Switches show only confirmed values.
        sound = DeviceSound();
        Publish(Connected(sound));
        void Toggle(string name, string tab, bool confirmed, Func<Change, bool> expected)
        {
            Select(tab);
            var box = Get<CheckBox>(name);
            check(box.IsVisible && box.IsEnabled && box.IsChecked == confirmed, name + " shows the headset value");
            box.IsChecked = !confirmed;
            Raise(box);
            check(host.Submitted.Count == 1 && ReferenceEquals(host.Submitted[0].Expected, sound) &&
                expected(host.Submitted[0]), name + " sends one change");
            check(box.IsChecked == confirmed, name + " waits for confirmation");
            host.Submitted.Clear();
        }
        Toggle("Enc", "MicTab", false, c => c is SetEnc { Value: true });
        Toggle("Indicator", "SettingsTab", true, c => c is SetLed { Value: false });
        Toggle("Prompts", "SettingsTab", true, c => c is SetVoice { Value: false });

        sound = DeviceSound(enc: true, led: false, voice: false);
        Publish(Connected(sound));
        check(Get<CheckBox>("Enc").IsChecked == true && Get<CheckBox>("Indicator").IsChecked == false &&
            Get<CheckBox>("Prompts").IsChecked == false, "new confirmed switch values");

        bool Controls(bool enabled) => new[] { "Enc", "Indicator", "Prompts" }.All(n => Get<CheckBox>(n).IsEnabled == enabled) &&
            Get<ComboBox>("Output").IsEnabled == enabled && editor.IsEnabled == enabled;
        Publish(Connected(sound) with { Saving = true });
        check(Controls(false), "saving locks controls");
        Publish(Connected(sound));
        check(Controls(true), "controls return after saving");

        // Output gain. Mid to High opens a dialog, so only the safe direction is exercised.
        var output = Get<ComboBox>("Output");
        foreach (var gain in new[] { OutputGain.Mid, OutputGain.Low, OutputGain.High })
        {
            sound = DeviceSound(gain: gain);
            Publish(Connected(sound));
            check(output.SelectedIndex == (int)gain, "output shows " + gain);
        }
        check(host.Submitted.Count == 0, "rendering output submits nothing");
        Select("SettingsTab");
        output.SelectedIndex = (int)OutputGain.Mid;
        Flush();
        check(host.Submitted is [SetGain { Value: OutputGain.Mid } lower] && ReferenceEquals(lower.Expected, sound),
            "lower output sent once");
        host.Submitted.Clear();

        // Unverified firmware is read only.
        Publish(Connected(DeviceSound(firmware: "1.6.0")));
        Select("DeviceTab");
        check(editor.IsVisible && Shows(-1), "other firmware shows values");
        check(Controls(false), "other firmware is read only");

        foreach (var (status, fault) in new[] { (Connection.Unavailable, Fault.Denied), (Connection.Faulted, Fault.Restored),
            (Connection.Faulted, Fault.Uncertain), (Connection.Unavailable, Fault.LinkLost) })
        {
            Publish(new(status, Identity, Error: fault));
            var text = Get<TextBlock>("UnavailableText");
            check(Get<StackPanel>("UnavailablePanel").IsVisible && !editor.IsVisible, fault + " hides the editor");
            check(!string.IsNullOrWhiteSpace(text.Text) && text.Text != (string)view.FindResource("Failure") &&
                text.Text is not ("The action failed. Please try again." or "Не удалось выполнить действие. Повторите попытку."),
                fault + " is explained");
        }

        sound = DeviceSound();
        Publish(Connected(sound));
        check(!Get<StackPanel>("UnavailablePanel").IsVisible && !Get<TextBlock>("Notice").IsVisible, "recovered without notice");
        host.SubmitFailure = new DeviceException(Fault.Uncertain);
        Select("SettingsTab");
        var indicator = Get<CheckBox>("Indicator");
        indicator.IsChecked = false;
        Raise(indicator);
        check(host.Submitted.Count == 1 && Notice() && indicator.IsChecked == true, "failed change is reported");
        host.SubmitFailure = null;
        host.Submitted.Clear();
        indicator.IsChecked = false;
        Raise(indicator);
        check(!Get<TextBlock>("Notice").IsVisible, "next accepted change clears the notice");
        host.Submitted.Clear();

        // JSON profiles.
        host.Imported = DeviceCurve(-4);
        Select("ProfileTab");
        Raise(Get<Button>("ImportEq"));
        view.UpdateLayout();
        check(Get<RadioButton>("DeviceTab").IsChecked == true && Shows(-4) && CanSave() && host.Submitted.Count == 0,
            "import becomes a draft");
        host.Imported = null;
        Select("ProfileTab");
        Raise(Get<Button>("ImportEq"));
        Select("DeviceTab");
        check(Shows(-4) && CanSave() && host.Submitted.Count == 0 && !Get<TextBlock>("Notice").IsVisible,
            "cancelled import changes nothing");
        Select("ProfileTab");
        Raise(Get<Button>("ExportEq"));
        check(host.Exported is [var saved] && saved.Preamp == 0 && saved.Bands.SequenceEqual(DeviceCurve(-4).Bands) &&
            host.Submitted.Count == 0, "export takes the editor curve");
        host.ImportFailure = new DeviceException(Fault.Invalid);
        Raise(Get<Button>("ImportEq"));
        view.UpdateLayout();
        Select("DeviceTab");
        check(Notice() && Shows(-4) && host.Submitted.Count == 0, "broken import is reported");
        host.ImportFailure = null;

        // Undo survives the confirmation of an applied curve.
        Publish(Connected(DeviceSound(DeviceCurve(-3)))); // A different device curve drops the draft above.
        Publish(Connected(DeviceSound()));
        check(Shows(-1) && !CanSave(), "clean curve before apply");
        Enter("Gain", "-2");
        Raise(Field<Button>("Remember"));
        check(host.Submitted is [SetCurve], "curve applied before confirmation");
        Publish(Connected(DeviceSound()) with { Saving = true });
        Publish(Connected(DeviceSound(DeviceCurve(-2))));
        host.Submitted.Clear();
        check(Shows(-2) && !CanSave() && Field<Button>("Undo").IsEnabled, "undo stays after a confirmed apply");
        Raise(Field<Button>("Undo"));
        check(Shows(-1) && CanSave() && host.Submitted.Count == 0, "undo restores the previous curve as a draft");

        Publish(new(Connection.Faulted, Identity, Error: Fault.Invalid));
        var help = Get<TextBlock>("UnavailableHelp");
        check(help.IsVisible && !string.IsNullOrWhiteSpace(help.Text) &&
            help.Text is not ("The action failed. Please try again." or "Не удалось выполнить действие. Повторите попытку."),
            "rejected change is explained");

        // The default application window shows every EQ field without scrolling.
        Publish(new(Connection.Disconnected));
        window.Width = 1060;
        window.Height = 620;
        Publish(Connected(DeviceSound()));
        ManualPreamp();
        Enter("Gain", "3");
        Flush();
        view.UpdateLayout();
        var scroller = Get<ScrollViewer>("Scroller");
        scroller.ScrollToHome();
        view.UpdateLayout();
        foreach (var name in new[] { "Preamp", "FilterBox", "Error" })
        {
            var element = Field<FrameworkElement>(name);
            var bounds = element.IsVisible
                ? element.TransformToAncestor(scroller).TransformBounds(new Rect(element.RenderSize)) : Rect.Empty;
            check(!bounds.IsEmpty && bounds.Left >= -.5 && bounds.Top >= -.5 &&
                bounds.Right <= scroller.ViewportWidth + .5 && bounds.Bottom <= scroller.ViewportHeight + .5,
                name + " fits the default window");
        }

        // Screen readers toggle through UI Automation, which changes IsChecked without raising Click.
        void Automate(CheckBox box)
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(box);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
            Flush();
        }
        void Reader(string name, string tab, bool confirmed, Func<Change, bool> expected, Sound next)
        {
            var current = DeviceSound();
            Publish(Connected(current));
            Select(tab);
            var box = Get<CheckBox>(name);
            host.Submitted.Clear();
            Automate(box);
            check(host.Submitted is [var change] && ReferenceEquals(change.Expected, current) && expected(change),
                name + " toggled by automation sends one change");
            check(box.IsChecked == confirmed, name + " toggled by automation waits for confirmation");
            host.Submitted.Clear();
            Publish(Connected(next));
            check(box.IsChecked == !confirmed && host.Submitted.Count == 0, name + " confirmation submits nothing");

            Publish(Connected(DeviceSound()));
            box.IsChecked = !confirmed;
            Raise(box);
            check(host.Submitted.Count == 1, name + " clicked sends exactly one change");
            host.Submitted.Clear();
        }
        Reader("Enc", "MicTab", false, c => c is SetEnc { Value: true }, DeviceSound(enc: true));
        Reader("Indicator", "SettingsTab", true, c => c is SetLed { Value: false }, DeviceSound(led: false));
        Reader("Prompts", "SettingsTab", true, c => c is SetVoice { Value: false }, DeviceSound(voice: false));

        // Preferences on the Settings page.
        void Preference(string name, Func<bool> saved)
        {
            Select("SettingsTab");
            var box = Get<CheckBox>(name);
            foreach (var value in new[] { !saved(), saved() })
            {
                int before = host.Configurations;
                Automate(box);
                check(host.Configurations == before + 1 && saved() == value && box.IsChecked == value,
                    $"{name} automation saves {value} once");
            }
            int count = host.Configurations;
            box.IsChecked = !saved();
            Raise(box);
            check(host.Configurations == count + 1, name + " click saves once");
        }
        Preference("TrayOption", () => host.Settings.CloseToTray);
        Preference("Logging", () => host.Settings.Diagnostics);

        // Band bypass in the simulator editor. The mode switch starts an empty history.
        host.SwitchModeAsync();
        Flush();
        Select("DeviceTab");
        var bypass = Field<CheckBox>("EnabledBand");
        var undo = Field<Button>("Undo");
        var redo = Field<Button>("Redo");
        void Press(Key key)
        {
            plot.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(plot), 0, key)
                { RoutedEvent = UIElement.PreviewKeyDownEvent });
            Flush();
        }
        double enabled = plot.ResponseAt(2000);
        check(bypass.IsVisible && bypass.IsChecked == true && !undo.IsEnabled, "fresh simulator band");
        Automate(bypass);
        double bypassed = plot.ResponseAt(2000);
        check(bypass.IsChecked == false && Math.Abs(enabled - bypassed) > 1 && undo.IsEnabled,
            "automation bypasses the selected band");
        Press(System.Windows.Input.Key.Right);
        check(plot.SelectedBand == 8 && bypass.IsChecked == true && plot.ResponseAt(2000) == bypassed,
            "selecting another band changes nothing");
        Press(System.Windows.Input.Key.Left);
        check(bypass.IsChecked == false && plot.ResponseAt(2000) == bypassed, "bypass stays on its band");
        Raise(undo);
        check(bypass.IsChecked == true && plot.ResponseAt(2000) == enabled && !undo.IsEnabled && redo.IsEnabled,
            "one undo restores the band");
        Press(System.Windows.Input.Key.Right);
        Press(System.Windows.Input.Key.Left);
        check(!undo.IsEnabled && redo.IsEnabled, "selection keeps the history");
        Raise(redo);
        check(bypass.IsChecked == false && plot.ResponseAt(2000) == bypassed && undo.IsEnabled && !redo.IsEnabled,
            "redo adds no change of its own");
        Raise(undo);
        check(plot.ResponseAt(2000) == enabled && !undo.IsEnabled, "undo after redo restores the band");
        bypass.IsChecked = false;
        Raise(bypass);
        check(Math.Abs(plot.ResponseAt(2000) - enabled) > 1, "click bypasses the band");
        Raise(undo);
        check(plot.ResponseAt(2000) == enabled && !undo.IsEnabled, "one click is one change");
    }
}
