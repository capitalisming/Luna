using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Luna.App.Presentation;
using Luna.Core;
using Luna.Devices.Moondrop;

namespace Luna.UITests;

// A preset picked from the open list goes to the headset at once.
internal static class QuickPresetChecks
{
    private static Curve Device(double gain, double preamp) => new(
        [.. new[] { 31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }
            .Select(hz => new Filter(Shape.Peak, hz, 1, hz == 2000 ? gain : 0))], preamp);

    private static Sound DeviceSound(Curve curve) =>
        new("1.5.3", curve, false, true, new(true, 100, 0), OutputGain.High);

    private static DeviceState Connected(Sound sound) => new(Connection.Connected,
        new(0x35D8, 0x0133, "Test", "Test", "test", "test", Transport.UsbHid, 4),
        new(true, new(Support.Supported), 83, Sound: sound), Stale: false);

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
        var apply = Field<Button>("Remember");
        var undo = Field<Button>("Undo");
        var louder = Field<TextBlock>("Louder");
        void Raise(ButtonBase button) { button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Flush(); }
        void Publish(DeviceState state) { host.Publish(state); Flush(); }
        Sound Load(Curve curve)
        {
            Publish(Connected(DeviceSound(Device(-12, -20))));
            var sound = DeviceSound(curve);
            Publish(Connected(sound));
            host.Submitted.Clear();
            return sound;
        }
        // As a mouse pick: the selection changes while the list is open, then the list closes.
        int Pick(int index)
        {
            tone.IsDropDownOpen = true;
            Flush();
            if (!tone.IsDropDownOpen) throw new InvalidOperationException("The preset list did not open");
            tone.SelectedIndex = index;
            Flush();
            int atOnce = host.Submitted.Count;
            tone.IsDropDownOpen = false;
            Flush();
            return atOnce;
        }

        void Open()
        {
            tone.IsDropDownOpen = true;
            Flush();
            if (!tone.IsDropDownOpen) throw new InvalidOperationException("The preset list did not open");
        }
        // As Enter in the open list: WPF closes it and only then changes the selection, in one turn.
        void Enter(int index)
        {
            Open();
            tone.IsDropDownOpen = false;
            tone.SelectedIndex = index;
            Flush();
        }
        void Press(Key key)
        {
            var target = Keyboard.FocusedElement as UIElement ?? tone;
            target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key)
            { RoutedEvent = Keyboard.KeyDownEvent });
            Flush();
        }

        // The simulator has nothing to submit to.
        check(Pick(2) == 0 && host.Submitted.Count == 0 && host.Commands == 0 && tone.SelectedIndex == 2, "simulator pick");

        host.UsePhysical(Connected(DeviceSound(Device(-1, 0))));
        Flush();
        var curves = new Curve[5];
        foreach (var index in new[] { 0, 1, 2, 3, 4 })
        {
            var sound = Load(Device(-1, 0));
            int atOnce = Pick(index);
            var sent = host.Submitted is [SetCurve change] ? change : null;
            check(atOnce == 1 && sent != null && ReferenceEquals(sent.Expected, sound) && tone.SelectedIndex == index,
                $"picked preset {index} is sent once");
            if (sent == null) continue;
            curves[index] = sent.Value;
            check(Math.Abs(sent.Value.Preamp - SoundProfiles.AutoPreamp(sent.Value)) < 1e-9, $"preset {index} has its preamp");
            Publish(Connected(sound) with { Saving = true });
            Publish(Connected(DeviceSound(sent.Value)));
            check(host.Submitted.Count == 1 && tone.SelectedIndex == index && !apply.IsEnabled,
                $"preset {index} confirmed without another send");
        }

        var current = Load(Device(-1, 0));
        foreach (var index in new[] { 1, 2 })
        {
            tone.SelectedIndex = index; // Wheel or arrow keys on the closed list.
            Flush();
            check(!tone.IsDropDownOpen && host.Submitted.Count == 0 && apply.IsEnabled && tone.SelectedIndex == index,
                $"closed list only drafts preset {index}");
        }

        if (curves[1] != null)
        {
            Load(curves[1]);
            check(tone.SelectedIndex == 1, "headset preset is shown");
            Pick(1);
            check(host.Submitted.Count == 0, "picking the shown preset sends nothing");
            tone.SelectedIndex = 2;
            Flush();
            Pick(1);
            check(host.Submitted.Count == 0 && !apply.IsEnabled, "picking the headset preset over a draft sends nothing");
        }

        var keyed = Load(Device(-1, 0));
        Enter(2);
        check(host.Submitted is [SetCurve entered] && ReferenceEquals(entered.Expected, keyed) && tone.SelectedIndex == 2,
            "preset chosen with Enter is sent once");

        // The same with real key events.
        keyed = Load(Device(-1, 0));
        window.Activate();
        tone.Focus();
        Open();
        int shown = tone.SelectedIndex;
        Press(Key.Down);
        Press(Key.Up);
        Press(Key.Down);
        check(host.Submitted.Count == 0, "arrows in the open list send nothing");
        Press(Key.Enter);
        check(!tone.IsDropDownOpen && tone.SelectedIndex != shown, "keys did not choose another preset");
        check(host.Submitted is [SetCurve pressed] && ReferenceEquals(pressed.Expected, keyed), "Down and Enter send once");

        // Once the list has closed, later changes on the closed list are drafts again.
        foreach (var (leave, how) in new (Action, string)[]
        {
            (() => { Open(); Press(Key.Down); Press(Key.Escape); }, "Escape"),
            (() => { Open(); tone.IsDropDownOpen = false; Flush(); }, "closing")
        })
        {
            Load(Device(-1, 0));
            int before = tone.SelectedIndex;
            leave();
            check(!tone.IsDropDownOpen && host.Submitted.Count == 0 && tone.SelectedIndex == before && !apply.IsEnabled,
                $"{how} sends and drafts nothing");
            tone.SelectedIndex = 2;
            Flush();
            check(host.Submitted.Count == 0 && apply.IsEnabled, $"closed list after {how} only drafts");
        }

        Load(Device(0, -40));
        Enter(0);
        check(host.Submitted.Count == 0 && apply.IsEnabled && louder.IsVisible, "much louder with Enter stays a draft");

        // A jump of more than 6 dB waits for Apply.
        foreach (var (preamp, sends) in new[] { (-40d, false), (-6.75, false), (-6.25, true) })
        {
            var sound = Load(Device(0, preamp));
            int atOnce = Pick(0);
            if (sends)
                check(atOnce == 1 && host.Submitted.Count == 1, $"about 6 dB louder from {preamp} is sent");
            else
            {
                check(atOnce == 0 && host.Submitted.Count == 0 && tone.SelectedIndex == 0 && apply.IsEnabled &&
                    louder.IsVisible, $"much louder from {preamp} stays a draft");
                Raise(apply);
                check(host.Submitted is [SetCurve change] && ReferenceEquals(change.Expected, sound) && change.Value.Preamp == 0,
                    $"Apply sends the loud draft from {preamp}");
            }
        }

        var failing = Load(Device(-1, 0));
        host.SubmitFailure = new DeviceException(Fault.Restored);
        Pick(1);
        check(host.Submitted is [SetCurve attempt] && ReferenceEquals(attempt.Expected, failing), "failing preset was sent once");
        check(tone.SelectedIndex == 1 && apply.IsEnabled && undo.IsEnabled &&
            ((TextBlock)view.FindName("Notice")).IsVisible, "failed preset stays a draft");
        Raise(undo);
        check(tone.SelectedIndex == 5 && !apply.IsEnabled && host.Submitted.Count == 1, "undo after a failed preset");
        host.SubmitFailure = null;
    }
}
