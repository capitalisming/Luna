using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Luna.App.Presentation;

// The shell owns popup lifetime, placement and commands. No second session or polling.
public partial class TrayPanel : UserControl
{
    private readonly Func<int, Task> choose;
    private readonly Func<Task> verify;

    public TrayPanel(Action open, Action exit, Func<int, Task> choose, Func<Task> verify)
    {
        this.choose = choose;
        this.verify = verify;
        InitializeComponent();
        OpenButton.Click += (_, _) => open();
        ExitButton.Click += (_, _) => exit();
    }

    /// <summary>Call when the panel appears. Another program may have changed the EQ since.</summary>
    public Task Opened() => verify();

    internal void Update(Dashboard dashboard, bool simulation, IEnumerable<string> tones, int current, bool enabled)
    {
        if (!Resources.MergedDictionaries.Contains(dashboard.Resources))
            Resources.MergedDictionaries.Add(dashboard.Resources);
        Mode.Text = (string)dashboard.FindResource(simulation ? "Simulation" : "Headset");
        DeviceLabel.Text = dashboard.DeviceLabel.Text;
        Link.Text = dashboard.Status.Text;
        var names = tones.ToArray();
        if (!names.SequenceEqual(Tones.Children.Cast<Button>().Select(b => ((TextBlock)b.Content).Text)))
        {
            Tones.Children.Clear();
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                // Text instead of a string, so an underscore in a name is not taken for an access key.
                var tone = new Button { HorizontalContentAlignment = HorizontalAlignment.Left, Content = new TextBlock { Text = names[i], TextTrimming = TextTrimming.CharacterEllipsis } };
                AutomationProperties.SetName(tone, names[i]);
                tone.Click += async (_, _) => await choose(index);
                Tones.Children.Add(tone);
            }
        }
        for (int i = 0; i < names.Length; i++)
        {
            var tone = (Button)Tones.Children[i];
            tone.IsEnabled = enabled;
            tone.FontWeight = i == current ? FontWeights.SemiBold : FontWeights.Normal;
            AutomationProperties.SetItemStatus(tone, i == current ? "current" : "");
        }
        BatteryText.Visibility = dashboard.Charge.Visibility;
        BatteryText.Text = BatteryText.Visibility == Visibility.Visible ? dashboard.Percent.Text : "";
    }
}
