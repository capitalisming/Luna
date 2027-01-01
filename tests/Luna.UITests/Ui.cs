using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Luna.App;
using Luna.App.Presentation;
using Luna.Core;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// A fresh dashboard over TestHost with a connected fake headset, shared by the profile, tray and settings checks.
internal sealed class Ui
{
    private static readonly string[] PresetKeys = ["Neutral", "Music", "Games", "Movies", "Speech"];

    public static Curve Make(double gain = -1, double preamp = 0) => new(
        [.. new[] { 31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }
            .Select(hz => new Filter(Shape.Peak, hz, 1, hz == 2000 ? gain : 0))], preamp);

    public static SavedCurve Saved(string name, Curve curve) => new(Guid.NewGuid(), name, curve, DateTimeOffset.UnixEpoch);

    // All three are quieter than the headset curve Make(-1), so picking one is never a large jump.
    public static SavedCurve[] Three() =>
        [Saved("Charlie", Make(-5, -2)), Saved("Alpha", Make(-3)), Saved("Bravo", Make(-2, -4))];

    public static Sound Headset(Curve curve, string firmware = "1.5.3") =>
        new(firmware, curve, false, true, new(true, 100, 0), OutputGain.High);

    public static DeviceState Connected(Sound sound) => new(Connection.Connected,
        new(0x35D8, 0x0133, "Test", "Test", "test", "test", Transport.UsbHid, 4),
        new(true, Can(sound), 83, Sound: sound), Stale: false);

    /// <summary>What the GM01 adapter reports for these readings.</summary>
    public static DeviceCapabilities Can(Sound sound)
    {
        var all = DeviceCapabilities.Of(sound, sound.Firmware == "1.5.3");
        return sound.Gain == OutputGain.Low ? all with { Gain = Support.ReadOnly } : all;
    }
    public static DeviceCapabilities Writable { get; } = Can(Headset(Make()));
    public static DeviceRegistry Registry(IDeviceBackend backend, string model = "model") =>
        new([new(new(model, "test", "test", DeviceKind.Headset, EqualizerLimits.TenBand), backend)]);

    public readonly TestHost Host = new();
    public readonly Dashboard View;
    private readonly Window window;
    public Sound Sound = null!;

    public Ui(Window window, string language = "en", SavedCurve[]? curves = null, Action<Dashboard>? setup = null)
    {
        this.window = window;
        Host.ConfigureAsync(Host.Settings with { Language = language });
        Host.Store(curves ?? []);
        Sound = Headset(Make());
        Host.UsePhysical(Connected(Sound));
        View = new Dashboard(Host) { Confirm = (_, _) => false };
        setup?.Invoke(View);
        window.Width = 1060;
        window.Height = 620;
        window.Content = View;
        Flush();
    }

    public void Flush() { View.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); View.UpdateLayout(); }
    public T Get<T>(string name) where T : FrameworkElement =>
        View.FindName(name) as T ?? throw new InvalidOperationException("Missing element " + name);
    public BandEditor Editor => Get<BandEditor>("Editor");
    public T Field<T>(string name) where T : FrameworkElement => (T)Editor.FindName(name);
    public ComboBox Tone => Get<ComboBox>("ToneBox");
    public TextBlock Notice => Get<TextBlock>("Notice");
    public string Word(string key) => Words.Get(key, Host.Settings.Language);
    public void Select(string tab) { Get<RadioButton>(tab).IsChecked = true; Flush(); }
    public void Publish(DeviceState state) { Host.Publish(state); Flush(); }

    // Another curve first, so that no draft is left over.
    public Sound Load(Curve curve)
    {
        Publish(Connected(Headset(Make(-12, -20))));
        Sound = Headset(curve);
        Publish(Connected(Sound));
        Host.Submitted.Clear();
        return Sound;
    }

    public void Click(Button button)
    {
        Require(button.IsEnabled, "button is disabled: " + (button.Content as string ?? button.Name));
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Flush();
    }

    // Screen readers toggle without a Click event, as in the other settings.
    public void Toggle(CheckBox box)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(box);
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
        Flush();
    }

    public void Key(UIElement target, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
        if (!args.Handled)
        {
            args.RoutedEvent = Keyboard.KeyDownEvent;
            target.RaiseEvent(args);
        }
        Flush();
    }

    public void EnterGain(string value)
    {
        var field = Field<TextBox>("Gain");
        field.Text = value;
        field.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, field, Editor)
        { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
        Flush();
    }

    // As a mouse pick: the selection changes while the list is open, then the list closes.
    public void Pick(int index)
    {
        Tone.IsDropDownOpen = true;
        Flush();
        Require(Tone.IsDropDownOpen, "the preset list did not open");
        Tone.SelectedIndex = index;
        Flush();
        Tone.IsDropDownOpen = false;
        Flush();
    }

    public string[] Tones => Tone.Items.Cast<ComboBoxItem>().Select(i => i.Content?.ToString() ?? "").ToArray();
    public string[] Presets => PresetKeys.Select(Word).ToArray();
    public int ToneOf(string name)
    {
        int index = Array.IndexOf(Tones, name);
        Require(index >= 0, $"{name} is not in the preset list: {string.Join(", ", Tones)}");
        return index;
    }

    public static IEnumerable<DependencyObject> Inside(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var next in Inside(child)) yield return next;
        }
    }

    public static Button[] Buttons(Panel panel) => Inside(panel).OfType<Button>().ToArray();

    public Panel CurveList => Get<Panel>("CurveList");
    public Button Row(string action, string curve)
    {
        string name = Word(action) + " " + curve;
        return Buttons(CurveList).SingleOrDefault(b => AutomationProperties.GetName(b) == name)
            ?? throw new InvalidOperationException($"no button '{name}' in CurveList");
    }
    public TextBox? RenameBox(string curve) => Inside(CurveList).OfType<TextBox>()
        .SingleOrDefault(t => AutomationProperties.GetName(t) == Word("ProfileName") + " " + curve);
    public bool Listed(string name) => Inside(CurveList).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == name);
}

internal static class HostExtensions
{
    /// <summary>Submits as the dashboard does, for the connection that is shown now.</summary>
    public static Task SendAsync(this DesktopHost host, Change change) => host.SubmitAsync(change with { Target = host.State.Target });
}
