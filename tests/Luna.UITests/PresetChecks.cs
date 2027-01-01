using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Luna.App.Presentation;
using Luna.Core;
using Luna.Devices.Moondrop;

namespace Luna.UITests;

// ToneBox: 0 No EQ, 1 Music, 2 Games, 3 Movies, 4 Voice, 5 Custom.
internal static class PresetChecks
{
    private static readonly int[] Probe = [31, 63, 125, 250, 500, 1000, 2000, 3700, 8000, 16000];
    private static readonly string[] Names = ["No EQ", "Music", "Games", "Movies", "Voice"];

    // Unusual centre frequencies and Q, so that keeping the device's own values is observable.
    private static Curve Device(double gain, double preamp) => new(
        [.. new[] { 25, 53, 113, 240, 509, 1082, 2299, 4885, 10378, 20000 }
            .Select((hz, i) => new Filter(Shape.Peak, hz, 179d / 256, i == 5 ? gain : 0))], preamp);

    // The bands of the Music preset as the headset holds them.
    private static Curve Music(double preamp)
    {
        (int Hz, double Db, double Q)[] bands = [(26, 1.6, .65), (55, 1.8, .75), (110, .3, 1), (230, -1.1, .8),
            (460, .2, 1), (930, .55, 1), (2000, 2.5, 1.4), (4100, .7, 1), (8800, .2, 1), (16500, 0, 1)];
        return SoundProfiles.Normalize(new([.. bands.Select(b => new Filter(Shape.Peak, b.Hz, b.Q, b.Db))], preamp));
    }

    private static DeviceState Connected(Curve curve) => new(Connection.Connected,
        new(0x35D8, 0x0133, "Test", "Test", "test", "test", Transport.UsbHid, 4),
        new(true, new(Support.Supported), 83, Sound: new("1.5.3", curve, false, true, new(true, 100, 0), OutputGain.High)),
        Stale: false);

    internal static void Run(Window window, Action<bool, string> check)
    {
        var host = new TestHost();
        var view = new Dashboard(host);
        window.Width = 1060;
        window.Height = 620;
        window.Content = view;
        void Flush() { view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); view.UpdateLayout(); }
        Flush();
        var tone = (ComboBox)view.FindName("ToneBox");
        var editor = (BandEditor)view.FindName("Editor");
        T Field<T>(string name) where T : FrameworkElement => (T)editor.FindName(name);
        var plot = Field<BandPlot>("Plot");
        var undo = Field<Button>("Undo");
        var redo = Field<Button>("Redo");
        var apply = Field<Button>("Remember");
        void Raise(ButtonBase button) { button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Flush(); }
        void Choose(int index) { tone.SelectedIndex = index; Flush(); }
        void Publish(DeviceState state) { host.Publish(state); Flush(); }
        void Load(Curve curve) { Publish(Connected(Device(-12, -20))); Publish(Connected(curve)); }
        double[] ShapeAt(double preamp) => Probe.Select(hz => plot.ResponseAt(hz) - preamp).ToArray();
        bool Close(double[] a, double[] b) => a.Zip(b).All(p => Math.Abs(p.First - p.Second) < .02);
        bool Different(IEnumerable<double[]> shapes) =>
            shapes.SelectMany((a, i) => shapes.Skip(i + 1).Select(b => !Close(a, b))).All(x => x);
        // Shapes are indexed like the list: 2 Games, 4 Voice.
        bool Purpose(double[][] s) => s[2][0] < -.5 && s[2][1] < -.5 && s[2][7] > .5 && s[4][0] < -.5;

        check(tone.Items.Count == 6 && tone.Items[5] is ComboBoxItem { IsEnabled: false } &&
            tone.Items.Cast<ComboBoxItem>().Select(i => i.Content?.ToString()).Distinct().Count() == 6,
            "five presets and a disabled Custom item");
        check(tone.SelectedIndex == 1, "simulator starts with Music");

        var shapes = new double[5][];
        shapes[1] = ShapeAt(0);
        check(!undo.IsEnabled, "fresh simulator history");
        foreach (var index in new[] { 0, 2, 3, 4, 1 })
        {
            int before = tone.SelectedIndex;
            var old = ShapeAt(0);
            Choose(index);
            shapes[index] = ShapeAt(0);
            check(tone.SelectedIndex == index && !Close(old, shapes[index]) && undo.IsEnabled &&
                host.Submitted.Count == 0 && host.Commands == 0, "simulator draft: " + Names[index]);
            Raise(undo);
            check(tone.SelectedIndex == before && Close(old, ShapeAt(0)), "simulator one undo step: " + Names[index]);
            if (index == 0) check(!undo.IsEnabled, "a preset is exactly one step");
            Raise(redo);
            check(tone.SelectedIndex == index && Close(shapes[index], ShapeAt(0)), "simulator redo: " + Names[index]);
        }
        check(Close(shapes[0], new double[Probe.Length]), "No EQ is flat");
        check(Different(shapes), "simulator presets differ");
        check(Purpose(shapes), "Games and Voice shapes in the simulator");

        host.UsePhysical(Connected(Device(-1, 0)));
        Flush();
        check(tone.SelectedIndex == 5, "a device curve that is no preset is Custom");
        var device = new double[5][];
        foreach (var index in new[] { 0, 1, 2, 3, 4 })
        {
            Load(Device(-1, 0));
            host.Submitted.Clear();
            Choose(index);
            check(tone.SelectedIndex == index && host.Submitted.Count == 0 && apply.IsEnabled, "device draft: " + Names[index]);
            Raise(undo);
            check(tone.SelectedIndex == 5 && !undo.IsEnabled && !apply.IsEnabled, "device one undo step: " + Names[index]);
            Raise(redo);
            check(tone.SelectedIndex == index && !redo.IsEnabled, "device redo: " + Names[index]);
            Raise(apply);
            var sent = host.Submitted is [SetCurve change] ? change.Value : null;
            check(sent != null, "device preset can be applied: " + Names[index]);
            if (sent == null) continue;
            host.Submitted.Clear();
            device[index] = ShapeAt(sent.Preamp);
            check(Math.Abs(sent.Preamp - SoundProfiles.AutoPreamp(sent)) < 1e-9 && SoundProfiles.Peak(sent) <= 1d / 256,
                "device preset has its automatic preamp: " + Names[index]);
            check(SoundProfiles.Loudness(sent) <= 1e-9, "not louder than No EQ: " + Names[index]);
            if (index == 0)
                check(sent.Preamp == 0 && sent.Bands.SequenceEqual(Device(0, 0).Bands), "No EQ keeps frequencies and Q");
            Publish(Connected(sent));
            check(tone.SelectedIndex == index, "confirmed preset keeps its name: " + Names[index]);
        }
        check(device.All(s => s != null) && Different(device), "device presets differ");
        check(device.All(s => s != null) && Purpose(device), "Games and Voice shapes on the device");

        Load(Device(0, 0));
        check(tone.SelectedIndex == 0 && host.Submitted.Count == 0 && !apply.IsEnabled, "flat device curve is No EQ");
        Load(Device(0, -5));
        check(tone.SelectedIndex == 5, "flat curve with a preamp is Custom");

        // A preset name stands for its bands and its automatic preamp together.
        var auto = Field<CheckBox>("AutoPreamp");
        var field = Field<TextBox>("Preamp");
        double Preamp() => Math.Round(double.Parse(field.Text.Replace(',', '.'), CultureInfo.InvariantCulture) * 256) / 256;
        void Type(string value)
        {
            field.Text = value;
            field.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, field, editor)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Flush();
        }
        foreach (var preamp in new[] { -7.85, -30d })
        {
            var music = Music(preamp);
            double own = SoundProfiles.AutoPreamp(music);
            host.Submitted.Clear();
            Load(music);
            check(tone.SelectedIndex == 5 && Preamp() == music.Preamp && auto.IsChecked == false && !apply.IsEnabled &&
                host.Submitted.Count == 0, $"Music bands at {preamp} dB load unchanged as Custom");
            var bands = ShapeAt(Preamp());
            Choose(1);
            check(tone.SelectedIndex == 1 && auto.IsChecked == true && Preamp() == own && apply.IsEnabled &&
                Close(bands, ShapeAt(Preamp())) && host.Submitted.Count == 0, $"choosing Music at {preamp} dB sets its preamp");
            Raise(undo);
            check(tone.SelectedIndex == 5 && Preamp() == music.Preamp && auto.IsChecked == false && !apply.IsEnabled &&
                !undo.IsEnabled, $"one undo returns to {preamp} dB and Custom");
        }
        foreach (var index in new[] { 0, 1, 2, 3, 4 })
        {
            Load(Device(-1, 0));
            Choose(index);
            Type("-20");
            check(tone.SelectedIndex == 5 && Preamp() == -20, "another preamp makes Custom: " + Names[index]);
            Raise(undo);
            check(tone.SelectedIndex == index, "undo restores the name: " + Names[index]);
        }
    }
}
