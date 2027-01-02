using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Luna.App;
using Luna.App.Presentation;
using Luna.Core;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// The compact device menu, the device name in both windows and the Device Inspector page.
internal static class DeviceMenuChecks
{
    private static readonly string[] Languages = ["en", "ru", "zh"];

    private static string Word(Ui ui, string key)
    {
        Require(Words.Keys.Contains(key), "missing word key " + key);
        return ui.Word(key);
    }

    private static DeviceEntry Entry(string id, string name, bool active, Transport transport = Transport.UsbHid, DeviceState? state = null)
    {
        state ??= Ui.Connected(Ui.Headset(Ui.Make()));
        state = state with { Identity = state.Identity! with { InstanceId = id, Transport = transport } };
        return new(id, name, new("model", "test", "test", DeviceKind.Headset), state, active, null);
    }

    private static void Devices(Ui ui, params DeviceEntry[] devices)
    {
        ui.Host.Devices = devices;
        ui.Publish(ui.Host.State);
    }

    private static ContextMenu Open(Ui ui)
    {
        var button = ui.Get<Button>("DeviceName");
        ui.Click(button);
        Require(button.ContextMenu is { IsOpen: true }, "clicking DeviceName does not open its menu");
        return button.ContextMenu!;
    }

    private static MenuItem Item(ContextMenu menu, string tag) =>
        menu.Items.OfType<MenuItem>().SingleOrDefault(i => tag.Equals(i.Tag))
        ?? throw new InvalidOperationException("no menu item tagged " + tag);

    private static void Choose(Ui ui, MenuItem item)
    {
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        ui.Flush();
    }

    private static FrameworkElement Inspector(Ui ui)
    {
        Choose(ui, Item(Open(ui), "inspect"));
        var page = ui.Get<FrameworkElement>("InspectorPage");
        Require(page.IsVisible, "the inspector page is not shown");
        return page;
    }

    internal static void Run(Window window, Action<bool, string> check)
    {
        void Case(string name, string language, Action<Ui> body) => _ = Cases.Run(check, $"device menu ({language}): {name}", () =>
        {
            var ui = new Ui(window, language);
            try { body(ui); }
            finally
            {
                if (ui.View.FindName("DeviceName") is Button { ContextMenu: { } menu }) menu.IsOpen = false;
                ui.Flush();
            }
        });

        foreach (var language in Languages)
        {
            Case("the name of the active device is shown in the window and the tray", language, ui =>
            {
                var tray = ui.View.CreateTrayPanel(() => { }, () => { });
                void Shows(string name)
                {
                    string shown = ui.Get<TextBlock>("DeviceLabel").Text;
                    Require(shown == name, $"DeviceLabel is '{shown}', not '{name}'");
                    string spoken = AutomationProperties.GetName(ui.Get<Button>("DeviceName"));
                    Require(spoken.StartsWith(name, StringComparison.Ordinal), $"DeviceName is announced as '{spoken}'");
                    var label = tray.FindName("DeviceLabel") as TextBlock;
                    Require(label?.Text == name, $"tray DeviceLabel is '{label?.Text}', not '{name}'");
                }
                Shows("Test");
                Devices(ui, Entry("a", "Desk set", false), Entry("b", "耳机 Наушники", true));
                Shows("耳机 Наушники");
                Devices(ui);
                ui.Publish(new());
                Shows(Word(ui, "NoDevice"));
            });

            Case("one item per device with transport, status, battery and the active mark", language, ui =>
            {
                var reading = Ui.Connected(Ui.Headset(Ui.Make()));
                reading = reading with { Confirmed = reading.Confirmed! with { BatteryPercent = 37 } };
                (string Id, Transport Transport, string Link)[] links = [("usb", Transport.UsbHid, "LinkUsb"),
                    ("bt", Transport.Bluetooth, "LinkBluetooth"), ("le", Transport.BluetoothLe, "LinkBluetoothLe"),
                    ("sim", Transport.Simulation, "LinkSimulation")];
                Devices(ui, [.. links.Select(l => Entry(l.Id, "Set " + l.Id, l.Id == "bt", l.Transport, reading))]);
                var menu = Open(ui);
                var tags = menu.Items.OfType<MenuItem>().Select(i => i.Tag as string).ToArray();
                Require(tags.SequenceEqual(["usb", "bt", "le", "sim", "inspect"]), "items: " + string.Join(", ", tags));
                Require(menu.Items.Count == 6 && menu.Items[4] is Separator, "no separator before the inspector item");
                string inspect = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(Item(menu, "inspect")).GetName();
                Require(inspect == Word(ui, "InspectMenu"), $"the inspector item is read as '{inspect}'");
                foreach (var (id, _, link) in links)
                {
                    var item = Item(menu, id);
                    string spoken = AutomationProperties.GetName(item);
                    foreach (var part in new[] { "Set " + id, Word(ui, link), Word(ui, "Connected"), "37" })
                        Require(spoken.Contains(part), $"'{spoken}' lacks '{part}'");
                    Require(item.IsChecked == (id == "bt"), "wrong active mark on " + id);
                }
            });

            Case("no battery unless it is current, supported and in range", language, ui =>
            {
                var good = Ui.Connected(Ui.Headset(Ui.Make()));
                var reading = good.Confirmed!;
                DeviceState With(Reading next) => good with { Confirmed = next };
                (string What, DeviceState State, string Status)[] cases =
                [
                    ("stale", good with { Stale = true }, "Connected"),
                    ("disconnected", good with { Status = Connection.Disconnected }, "Disconnected"),
                    ("error", good with { Status = Connection.Faulted, Error = Fault.Read }, "Read"),
                    ("timeout", good with { Status = Connection.Unavailable, Error = Fault.Timeout }, "Timeout"),
                    ("not linked", With(reading with { Linked = false }), "Connected"),
                    ("link unknown", With(reading with { Linked = null }), "Connected"),
                    ("unsupported", With(reading with { Capabilities = reading.Capabilities with { Battery = Support.Unsupported } }), "Connected"),
                    ("unavailable", With(reading with { Capabilities = reading.Capabilities with { Battery = Support.Unavailable } }), "Connected"),
                    ("no value", With(reading with { BatteryPercent = null }), "Connected"),
                    ("101", With(reading with { BatteryPercent = 101 }), "Connected"),
                    ("-1", With(reading with { BatteryPercent = -1 }), "Connected"),
                ];
                foreach (var (what, state, status) in cases)
                {
                    Devices(ui, Entry("a", "Desk set", true, state: state));
                    var menu = Open(ui);
                    string spoken = AutomationProperties.GetName(Item(menu, "a"));
                    menu.IsOpen = false;
                    ui.Flush();
                    Require(spoken.Contains(Word(ui, status)), $"{what}: '{spoken}' lacks status {status}");
                    Require(!spoken.Any(char.IsDigit) && !spoken.Contains('%'), $"{what}: battery shown in '{spoken}'");
                }
                foreach (int edge in new[] { 0, 100 })
                {
                    Devices(ui, Entry("a", "Desk set", true, state: With(reading with { BatteryPercent = edge })));
                    var menu = Open(ui);
                    string spoken = AutomationProperties.GetName(Item(menu, "a"));
                    menu.IsOpen = false;
                    ui.Flush();
                    Require(spoken.Contains(edge.ToString()), $"{edge}% is missing in '{spoken}'");
                }
            });
        }

        Case("choosing selects another device once and the active one never", "en", ui =>
        {
            Devices(ui, Entry("a", "First", true), Entry("b", "Second", false));
            Choose(ui, Item(Open(ui), "a"));
            Require(ui.Host.Selected.Count == 0, "choosing the active device called SelectDeviceAsync");
            Choose(ui, Item(Open(ui), "b"));
            Require(ui.Host.Selected.SequenceEqual(["b"]), "selected: " + string.Join(", ", ui.Host.Selected));
            Require(ui.Host.Submitted.Count == 0, "choosing a device submitted a change");
        });

        Case("an open menu follows the host", "en", ui =>
        {
            Devices(ui, Entry("a", "First", true), Entry("b", "Second", false));
            var menu = Open(ui);
            var gone = Ui.Connected(Ui.Headset(Ui.Make())) with { Status = Connection.Disconnected, Stale = true };
            Devices(ui, Entry("a", "First", false, state: gone), Entry("b", "Second", true), Entry("c", "Third", false));
            Require(menu.IsOpen, "the menu closed on a change");
            var old = Item(menu, "a");
            string spoken = AutomationProperties.GetName(old);
            Require(!old.IsChecked && Item(menu, "b").IsChecked, "the active mark did not move");
            Require(spoken.Contains(Word(ui, "Disconnected")) && !spoken.Contains("83"), "stale values remain: " + spoken);
            Item(menu, "c");
            Devices(ui, Entry("b", "Second", true));
            Require(menu.Items.OfType<MenuItem>().Count() == 2, "removed devices stay in the menu");
        });

        foreach (var language in Languages)
        {
            Case("the inspector searches only on request and lists each device", language, ui =>
            {
                int searches = 0;
                UnknownDevice Unknown(string name) => new(name, null, null, null, null, []);
                IReadOnlyList<UnknownDevice> found = [Unknown("Mystery DAC"), Unknown("未知设备")];
                ui.Host.Inspecting = () => { searches++; return Task.FromResult(found); };
                Inspector(ui);
                var list = ui.Get<Panel>("UnknownList");
                Require(searches == 0 && list.Children.Count == 0, "opening the page ran a search");
                string[] tabs = ["DeviceTab", "MicTab", "ProfileTab", "SettingsTab"];
                Require(tabs.All(t => ui.Get<RadioButton>(t).IsChecked != true), "a tab is still checked");
                ui.Click(ui.Get<Button>("InspectButton"));
                Require(searches == 1 && list.Children.Count == 2, $"{searches} searches, {list.Children.Count} rows");
                for (int i = 0; i < found.Count; i++)
                {
                    var row = (DependencyObject)list.Children[i];
                    Require(Ui.Inside(row).Prepend(row).OfType<TextBlock>().Any(t => t.Text.Contains(found[i].Name)),
                        "no name in row " + i);
                }
                found = [];
                ui.Click(ui.Get<Button>("InspectButton"));
                Require(list.Children.Count == 0, "old rows remain after an empty search");
                Require(ui.Get<TextBlock>("InspectStatus").Text == Word(ui, "InspectEmpty"), "status: " + ui.Get<TextBlock>("InspectStatus").Text);
            });

            Case("a failed search is reported and can be repeated", language, ui =>
            {
                ui.Host.Inspecting = () => Task.FromException<IReadOnlyList<UnknownDevice>>(new DeviceException(Fault.Read));
                Inspector(ui);
                ui.Click(ui.Get<Button>("InspectButton"));
                Require(ui.Get<TextBlock>("InspectStatus").Text == Word(ui, "InspectFailed"), "status: " + ui.Get<TextBlock>("InspectStatus").Text);
                Require(ui.Get<Button>("InspectButton").IsEnabled, "the button stays disabled");
            });
        }

        Case("checking any tab leaves the inspector", "en", ui =>
        {
            foreach (var tab in new[] { "DeviceTab", "MicTab", "ProfileTab", "SettingsTab" })
            {
                var page = Inspector(ui);
                ui.Select(tab);
                Require(!page.IsVisible, tab + " did not hide the inspector");
            }
        });
    }
}
