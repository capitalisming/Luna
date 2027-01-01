using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Luna.App.Presentation;
using Luna.Core;
using Luna.Devices.Moondrop;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// Quick switching from the tray panel.
internal static class TrayChecks
{
    private sealed class Tray(Window window, string language = "en", SavedCurve[]? curves = null)
    {
        public readonly Ui Ui = new(window, language, curves ?? Ui.Three());
        private TrayPanel? panel;
        public int Opens, Exits;
        public TrayPanel Panel => panel ??= Ui.View.CreateTrayPanel(() => Opens++, () => Exits++);
        public Button[] Buttons => Panel.FindName("Tones") is Panel tones ? Ui.Buttons(tones) :
            throw new InvalidOperationException("Missing element Tones");

        private static bool Named(Button button, string name) => button.Content as string == name ||
            AutomationProperties.GetName(button) == name || Ui.Inside(button).OfType<TextBlock>().Any(t => t.Text == name);
        public Button Button(string name) => Buttons.SingleOrDefault(b => Named(b, name))
            ?? throw new InvalidOperationException($"no tray button '{name}' among {Buttons.Length}");
        public string[] Current => Ui.Presets.Concat(Ui.Host.Curves.Select(c => c.Name))
            .Where(n => AutomationProperties.GetItemStatus(Button(n)) == "current").ToArray();
        public Curve Curve(string name) => Ui.Host.Curves.Single(c => c.Name == name).Curve;
        public void Click(string name) => Ui.Click(Button(name));
        public bool Sent(Curve curve) => Ui.Host.Submitted is [SetCurve change] &&
            ReferenceEquals(change.Expected, Ui.Sound) && change.Value == curve;
        public bool Draft => Ui.Field<Button>("Remember").IsEnabled;
        public string Log => $"{Ui.Host.Submitted.Count} submitted, opened {Opens}, draft {Draft}";
    }

    internal static void Run(Window window, Action<bool, string> check)
    {
        void Case(string name, Action body) => Cases.Run(check, "tray: " + name, body).GetAwaiter().GetResult();

        Case("one button for each preset and saved curve, following language and changes", () =>
        {
            var tray = new Tray(window);
            Require(tray.Buttons.Length == 8, $"{tray.Buttons.Length} buttons");
            foreach (var name in tray.Ui.Presets.Concat(["Alpha", "Bravo", "Charlie"])) tray.Button(name);
            tray.Ui.Host.ConfigureAsync(tray.Ui.Host.Settings with { Language = "zh" });
            tray.Ui.Host.Store(Ui.Saved("Delta", Ui.Make(-3)));
            tray.Ui.Flush();
            Require(tray.Buttons.Length == 6, $"{tray.Buttons.Length} buttons after the change");
            tray.Button(tray.Ui.Word("Music"));
            tray.Button("Delta");
        });
        Case("current marks the curve the headset confirmed, not a draft", () =>
        {
            var tray = new Tray(window);
            _ = tray.Panel;
            string Marked() => "current: " + string.Join(", ", tray.Current);
            tray.Ui.Load(tray.Curve("Bravo"));
            Require(tray.Current.SequenceEqual(["Bravo"]), Marked());
            tray.Ui.Load(Ui.Make(0));
            Require(tray.Current.SequenceEqual(["No EQ"]), "flat, " + Marked());
            tray.Ui.Load(Ui.Make(-9));
            Require(tray.Current.Length == 0, "custom, " + Marked());
            tray.Ui.Load(tray.Curve("Alpha"));
            tray.Ui.Tone.SelectedIndex = tray.Ui.ToneOf("Bravo");
            tray.Ui.Flush();
            Require(tray.Draft && tray.Current.SequenceEqual(["Alpha"]), "draft, " + Marked());
        });
        Case("buttons are disabled while no change is possible", () =>
        {
            var tray = new Tray(window);
            Require(tray.Button("Bravo").IsEnabled && tray.Button("Music").IsEnabled, "disabled although connected");
            var connected = Ui.Connected(tray.Ui.Sound);
            foreach (var (why, state) in new[]
            {
                ("saving", connected with { Saving = true }),
                ("stale", connected with { Stale = true }),
                ("disconnected", new DeviceState()),
                ("unverified firmware", Ui.Connected(Ui.Headset(Ui.Make(), "1.6.0")))
            })
            {
                tray.Ui.Publish(state);
                Require(tray.Buttons.Length == 8 && tray.Buttons.All(b => !b.IsEnabled), why + " leaves buttons enabled");
                tray.Ui.Publish(connected);
                Require(tray.Button("Bravo").IsEnabled, "not enabled again after " + why);
            }
        });
        Case("a click sends a saved curve once and keeps the window closed", () =>
        {
            var tray = new Tray(window);
            tray.Click("Bravo");
            Require(tray.Sent(tray.Curve("Bravo")) && tray.Opens == 0 && tray.Exits == 0, tray.Log);
        });
        Case("a click sends a preset with its automatic preamp", () =>
        {
            var tray = new Tray(window);
            tray.Click("Music");
            Require(tray.Ui.Host.Submitted is [SetCurve change] && ReferenceEquals(change.Expected, tray.Ui.Sound) &&
                Math.Abs(change.Value.Preamp - SoundProfiles.AutoPreamp(change.Value)) < 1e-9 &&
                tray.Ui.Tone.SelectedIndex == 1 && tray.Opens == 0, tray.Log);
        });
        Case("a click on the current choice sends nothing", () =>
        {
            var tray = new Tray(window);
            _ = tray.Panel;
            tray.Ui.Load(tray.Curve("Alpha"));
            var button = tray.Button("Alpha");
            if (button.IsEnabled) tray.Ui.Click(button);
            Require(tray.Ui.Host.Submitted.Count == 0, tray.Log);
        });
        Case("a saved copy of the preset the headset holds writes nothing and keeps the window closed", () =>
        {
            var tray = new Tray(window);
            _ = tray.Panel;
            tray.Ui.Pick(1);
            var music = ((SetCurve)tray.Ui.Host.Submitted.Single()).Value;
            foreach (var (preset, curve) in new[] { ("Music", music), ("No EQ", Ui.Make(0)) })
            {
                tray.Ui.Host.Store(Ui.Saved("Copy", curve));
                tray.Ui.Load(curve);
                tray.Click("Copy");
                Require(tray.Ui.Host.Submitted.Count == 0 && tray.Opens == 0, $"{preset}: {tray.Log}");
            }
        });
        Case("works while the main window is hidden", () =>
        {
            var tray = new Tray(window);
            _ = tray.Panel;
            window.Hide();
            try
            {
                tray.Click("Alpha");
                Require(tray.Sent(tray.Curve("Alpha")), tray.Log);
            }
            finally { window.Show(); }
        });
        Case("works when the window was never shown", () =>
        {
            var host = new TestHost();
            host.Store(Ui.Three());
            var sound = Ui.Headset(Ui.Make());
            host.UsePhysical(Ui.Connected(sound));
            var view = new Dashboard(host);
            var panel = view.CreateTrayPanel(() => { }, () => { });
            var buttons = panel.FindName("Tones") is Panel tones ? Ui.Buttons(tones) : [];
            var button = buttons.SingleOrDefault(b => b.Content as string == "Alpha" || AutomationProperties.GetName(b) == "Alpha" ||
                Ui.Inside(b).OfType<TextBlock>().Any(t => t.Text == "Alpha"));
            Require(button is { IsEnabled: true }, "no enabled Alpha button");
            button!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(host.Submitted is [SetCurve change] && ReferenceEquals(change.Expected, sound) &&
                change.Value == host.Curves.Single(c => c.Name == "Alpha").Curve, $"{host.Submitted.Count} submitted");
        });
        Case("after CurveChanged a click drafts and opens the window", () =>
        {
            var tray = new Tray(window);
            _ = tray.Panel;
            tray.Ui.Host.CurveChanged = true;
            tray.Ui.Publish(Ui.Connected(tray.Ui.Sound));
            tray.Click("Bravo");
            Require(tray.Ui.Host.Submitted.Count == 0 && tray.Draft && tray.Opens == 1 &&
                tray.Ui.Tone.SelectedIndex == tray.Ui.ToneOf("Bravo"), tray.Log);
        });
        Case("a change found at the moment of writing drafts and opens the window", () =>
        {
            var tray = new Tray(window);
            tray.Ui.Host.SubmitFailure = new DeviceException(Fault.Changed);
            tray.Ui.Host.OnSubmit = () => tray.Ui.Host.CurveChanged = true;
            tray.Click("Bravo");
            Require(tray.Draft && tray.Opens == 1 && tray.Ui.Host.Submitted.Count <= 1 &&
                tray.Ui.Tone.SelectedIndex == tray.Ui.ToneOf("Bravo"), tray.Log);
        });
        Case("a jump of more than 6 dB drafts and opens the window, about 6 dB is sent", () =>
        {
            var tray = new Tray(window);
            _ = tray.Panel;
            foreach (var (preamp, sends) in new[] { (-40d, false), (-6.75, false), (-6.25, true) })
            {
                tray.Ui.Load(Ui.Make(0, preamp));
                tray.Opens = 0;
                tray.Click("No EQ");
                if (sends) Require(tray.Ui.Host.Submitted.Count == 1 && tray.Opens == 0, $"from {preamp}: {tray.Log}");
                else Require(tray.Ui.Host.Submitted.Count == 0 && tray.Draft && tray.Opens == 1 &&
                    tray.Ui.Tone.SelectedIndex == 0, $"from {preamp}: {tray.Log}");
            }
        });
        Case("opening the panel verifies the curve once", () =>
        {
            var tray = new Tray(window);
            _ = tray.Panel;
            int before = tray.Ui.Host.Verifications;
            var opened = tray.Panel.Opened();
            tray.Ui.Flush();
            Require(opened.IsCompletedSuccessfully && tray.Ui.Host.Verifications == before + 1,
                $"{tray.Ui.Host.Verifications - before} verifications");
            Require(tray.Opens == 0 && tray.Ui.Host.Submitted.Count == 0, tray.Log);
        });
        Case("the simulator tray lists no saved curves", () =>
        {
            var tray = new Tray(window);
            tray.Button("Alpha");
            tray.Ui.Host.SwitchModeAsync();
            tray.Ui.Flush();
            var names = tray.Buttons.SelectMany(b => Ui.Inside(b).OfType<TextBlock>().Select(t => t.Text)
                .Append(b.Content as string ?? "").Append(AutomationProperties.GetName(b)));
            Require(!names.Contains("Alpha"), "Alpha is listed");
        });
    }
}
