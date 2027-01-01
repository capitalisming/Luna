using System;
using System.Windows;
using System.Windows.Controls;

namespace Luna.App.Presentation;

// The shell owns popup lifetime, placement and commands. No second session or polling.
public partial class TrayPanel : UserControl
{
    public TrayPanel(Action open, Action exit)
    {
        InitializeComponent();
        OpenButton.Click += (_, _) => open();
        ExitButton.Click += (_, _) => exit();
    }

    internal void Update(Dashboard dashboard, bool simulation)
    {
        if (!Resources.MergedDictionaries.Contains(dashboard.Resources))
            Resources.MergedDictionaries.Add(dashboard.Resources);
        Mode.Text = (string)dashboard.FindResource(simulation ? "Simulation" : "Headset");
        Link.Text = dashboard.Status.Text;
        BatteryText.Visibility = dashboard.Charge.Visibility;
        BatteryText.Text = BatteryText.Visibility == Visibility.Visible ? dashboard.Percent.Text : "";
    }
}
