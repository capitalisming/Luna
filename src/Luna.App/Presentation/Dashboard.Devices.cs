using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Luna.Core;

namespace Luna.App.Presentation;

// The device name with its menu, and the page for devices that Luna does not support.
public partial class Dashboard
{
    private const string Form = "https://github.com/capitalisming/Luna/issues/new?template=device.yml";

    private sealed record Row(string Id, string Name, string Detail, bool Active);
    private Row[] rows = [];
    private DeviceEntry? Shown => host.Devices.FirstOrDefault(d => d.Active);

    private static bool Current(DeviceState state) =>
        state is { Status: Connection.Connected, Stale: false, Confirmed.Linked: true };

    private string MessageOf(DeviceState state) => state switch
    {
        { Error: not Fault.None } => T(state.Error.ToString()),
        { Saving: true } => T("Saving"),
        { Status: Connection.Connected, Stale: true } => T("Stale"),
        { Status: Connection.Connected } when !Current(state) => T("LinkUnknown"),
        _ => T(state.Status.ToString())
    };

    private Row RowOf(DeviceEntry device)
    {
        var state = device.State;
        var parts = new List<string>();
        if (state.Identity?.Transport is { } transport) parts.Add(T(transport switch
        {
            Transport.Bluetooth => "LinkBluetooth",
            Transport.BluetoothLe => "LinkBluetoothLe",
            Transport.Simulation => "LinkSimulation",
            _ => "LinkUsb"
        }));
        // Old readings of an open connection: both facts matter.
        if (state is { Status: Connection.Connected, Error: Fault.None } && !Current(state)) parts.Add(T("Connected"));
        parts.Add(MessageOf(state));
        if (Current(state) && state.Confirmed is { Capabilities.Battery: Support.Supported, BatteryPercent: int percent and >= 0 and <= 100 })
            parts.Add((percent / 100.0).ToString("P0", Culture));
        return new(device.InstanceId, device.Name, string.Join("  ·  ", parts), device.Active);
    }

    private void ShowDevices()
    {
        DeviceLabel.Text = Shown?.Name ?? host.State.Identity?.ProductName ?? T("NoDevice");
        DeviceArrow.Visibility = Show(host.Devices.Count > 1);
        AutomationProperties.SetName(DeviceName, DeviceLabel.Text + ", " + T("DeviceMenu"));
        if (DeviceMenu.IsOpen) FillDevices();
    }

    private void FillDevices()
    {
        var next = host.Devices.Select(RowOf).ToArray();
        if (DeviceMenu.Items.Count > 0 && next.SequenceEqual(rows)) return;
        rows = next;
        // The keyboard stays on the same device when its text changes.
        var focused = DeviceMenu.Items.OfType<MenuItem>().FirstOrDefault(i => i.IsKeyboardFocused)?.Tag;
        DeviceMenu.Items.Clear();
        foreach (var row in rows)
        {
            var item = new MenuItem { Tag = row.Id, IsChecked = row.Active, Header = HeaderOf(row) };
            AutomationProperties.SetName(item, row.Name + ", " + row.Detail);
            item.Click += async (_, _) =>
            {
                if (!row.Active) await RunAsync(() => host.SelectDeviceAsync(row.Id));
            };
            DeviceMenu.Items.Add(item);
        }
        // The simulator has nothing to look for.
        if (!CanInspect) return;
        if (rows.Length > 0) DeviceMenu.Items.Add(new Separator { Style = (Style)FindResource("MenuLine") });
        var inspect = new MenuItem { Tag = "inspect", Header = T("InspectMenu") };
        inspect.Click += InspectClicked;
        DeviceMenu.Items.Add(inspect);
        if (focused != null) DeviceMenu.Items.OfType<MenuItem>().FirstOrDefault(i => Equals(i.Tag, focused))?.Focus();
    }

    // The device whose name is being typed. The choice can change meanwhile.
    private string? naming;

    private void ShowDeviceSettings()
    {
        var device = Shown;
        NameRow.Visibility = Show(device != null);
        bool known = device is { KeyShared: false, State.Identity.StableKey: not null };
        NameHint.Visibility = Show(!known);
        DeviceTitle.IsEnabled = known;
        if (naming != device?.InstanceId) naming = null;
        if (naming == null) DeviceTitle.Text = device?.Name ?? "";
        AlertRow.Visibility = Show(known && Can.Battery is not (Support.Unsupported or Support.Unknown));
        DeviceAlert.IsChecked = device?.Settings?.LowBattery ?? host.Settings.LowBattery;
    }

    private void NameEntered(object sender, RoutedEventArgs e)
    {
        if (naming != null) return;
        naming = Shown?.InstanceId;
        DeviceTitle.SelectAll();
    }

    private async void NameLeft(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if (!BandEditor.IsMenu(e.NewFocus)) await SaveNameAsync();
    }

    private async void NameKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key is not (System.Windows.Input.Key.Enter or System.Windows.Input.Key.Escape)) return;
        e.Handled = true;
        if (e.Key == System.Windows.Input.Key.Enter) await SaveNameAsync();
        naming = null;
        Render();
        // The field keeps the keyboard, so typing can go on.
        if (DeviceTitle.IsKeyboardFocused) naming = Shown?.InstanceId;
        DeviceTitle.SelectAll();
    }

    private async Task SaveNameAsync()
    {
        string text = DeviceTitle.Text.Trim();
        var device = Shown;
        bool mine = naming != null && device?.InstanceId == naming;
        naming = null;
        // The name of the model is the default, so it needs no entry of its own.
        if (mine && text != device!.Name) await RunAsync(() =>
            host.ConfigureDeviceAsync(device.InstanceId, text == device.Model.Name ? null : text, device.Settings?.LowBattery));
        else Render();
    }

    private async void AlertToggled(object sender, RoutedEventArgs e)
    {
        if (updating || Shown is not { } device) return;
        bool on = DeviceAlert.IsChecked == true;
        await RunAsync(() => host.ConfigureDeviceAsync(device.InstanceId, device.Settings?.Name, on));
    }

    private static Grid HeaderOf(Row row)
    {
        var name = new TextBlock { Text = row.Name, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300 };
        var detail = new TextBlock { Text = row.Detail, FontSize = 12, Margin = new(0, 2, 0, 0) };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        // The same dot marks the chosen page.
        var dot = new Border { Width = 6, Height = 6, CornerRadius = new(3), VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left, Visibility = row.Active ? Visibility.Visible : Visibility.Hidden };
        dot.SetResourceReference(Border.BackgroundProperty, "Accent");
        var text = new StackPanel { Margin = new(18, 0, 8, 0), Children = { name, detail } };
        return new() { MinWidth = 220, Children = { dot, text } };
    }

    private void OpenDevices(object sender, RoutedEventArgs e)
    {
        // Emptying an open menu would close it.
        if (!DeviceMenu.IsOpen) DeviceMenu.Items.Clear();
        FillDevices();
        DeviceMenu.PlacementTarget = DeviceName;
        DeviceMenu.Placement = PlacementMode.Bottom;
        DeviceMenu.IsOpen = true;
    }

    private void DevicesOpened(object sender, RoutedEventArgs e)
    {
        // A right click opens the menu without OpenDevices.
        FillDevices();
        DeviceMenu.Items.OfType<MenuItem>().FirstOrDefault(i => i.IsChecked)?.Focus();
    }

    private void InspectClicked(object sender, RoutedEventArgs e)
    {
        foreach (var tab in new[] { DeviceTab, MicTab, ProfileTab, SettingsTab }) tab.IsChecked = false;
        foreach (var page in new[] { DevicePage, MicPage, ProfilesPage, SettingsPage }) page.Visibility = Visibility.Collapsed;
        ClearInspector();
        InspectorPage.Visibility = Visibility.Visible;
        Motion.Run(InspectorPage, OpacityProperty);
        Scroller.ScrollToHome();
        InspectButton.Focus();
    }

    private async void LookForDevices(object sender, RoutedEventArgs e)
    {
        if (Diagnostics is { } diagnostics) { await DiscoverAsync(diagnostics); return; }
        InspectButton.IsEnabled = false;
        UnknownList.Children.Clear();
        InspectStatus.Text = T("InspectBusy");
        try
        {
            var found = await host.InspectAsync();
            foreach (var device in found) UnknownList.Children.Add(Describe(device));
            InspectStatus.Text = found.Count == 0 ? T("InspectEmpty") : "";
        }
        catch (Exception error) when (error is not OutOfMemoryException) { InspectStatus.Text = T("InspectFailed"); }
        finally { InspectButton.IsEnabled = true; }
    }

    private Border Describe(UnknownDevice device)
    {
        var lines = new List<string>();
        if (device.VendorId is { } vendor && device.ProductId is { } product) lines.Add($"VID:PID  {vendor:X4}:{product:X4}");
        lines.AddRange(device.Endpoints.Select(p => p.Kind + "  " + p.Description));
        var body = new StackPanel { Children = { new TextBlock { Text = device.Name, FontSize = 16, TextWrapping = TextWrapping.Wrap } } };
        if (device.Manufacturer != null)
        {
            var maker = new TextBlock { Text = device.Manufacturer, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            maker.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            body.Children.Add(maker);
        }
        if (lines.Count > 0)
        {
            var details = new TextBlock { Text = string.Join("\n", lines), FontFamily = new("Consolas"), FontSize = 13, TextWrapping = TextWrapping.Wrap,
                Margin = new(0, 2, 0, 4), Visibility = Visibility.Collapsed };
            var toggle = new Button { Content = T("InspectDetails"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new(-10, 2, 0, 0), FontSize = 13 };
            AutomationProperties.SetName(toggle, T("InspectDetails") + " " + device.Name);
            toggle.Click += (_, _) => details.Visibility = Show(!details.IsVisible);
            body.Children.Add(toggle);
            body.Children.Add(details);
        }
        return new() { Style = (Style)Resources["Box"], Child = body };
    }

    // Only this click leads to the internet, and the address carries nothing about the device.
    private async void OpenForm(object sender, RoutedEventArgs e) => await RunAsync(() =>
    {
        using var browser = Process.Start(new ProcessStartInfo(Form) { UseShellExecute = true });
        return Task.CompletedTask;
    });
}
