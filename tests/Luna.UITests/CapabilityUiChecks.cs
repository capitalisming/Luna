using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Luna.App.Presentation;
using Luna.Core;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// Controls follow the reported capabilities, and a draft on the plot is told apart from the device curve.
internal static class CapabilityUiChecks
{
    private static string Word(Ui ui, string key)
    {
        Require(Words.Keys.Contains(key), "missing word key " + key);
        return ui.Word(key);
    }

    private static DeviceState State(Func<DeviceCapabilities, DeviceCapabilities> can, Func<Sound, Sound>? change = null)
    {
        var sound = Ui.Headset(Ui.Make());
        sound = change?.Invoke(sound) ?? sound;
        var state = Ui.Connected(sound);
        return state with { Confirmed = state.Confirmed! with { Capabilities = can(Ui.Writable) } };
    }

    private static bool Compares(Ui ui)
    {
        var plot = ui.Field<BandPlot>("Plot");
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        object? value = typeof(BandPlot).GetProperty("Compares", any)?.GetValue(plot) ??
            typeof(BandPlot).GetField("Compares", any)?.GetValue(plot);
        return value as bool? ?? throw new InvalidOperationException("BandPlot has no bool Compares");
    }

    internal static void Run(Window window, Action<bool, string> check)
    {
        void Case(string name, Action<Ui> body, string language = "en") =>
            _ = Cases.Run(check, $"capabilities ({language}): {name}", () => body(new Ui(window, language)));

        Case("the microphone tab is hidden only without noise reduction and a Windows level", ui =>
        {
            var tab = ui.Get<RadioButton>("MicTab");
            var none = State(c => c with { NoiseReduction = Support.Unsupported }, s => s with { Enc = null });
            ui.Select("MicTab");
            ui.Publish(none);
            Require(tab.Visibility == Visibility.Collapsed, "MicTab is shown");
            Require(ui.Get<RadioButton>("DeviceTab").IsChecked == true, "DeviceTab was not selected instead");
            var level = new AudioLevel(.5f, false);
            ui.Publish(none with { Endpoints = none.Confirmed!.Sound! with { Microphone = level } });
            Require(tab.Visibility == Visibility.Visible, "hidden despite Endpoints.Microphone");
            ui.Publish(none);
            ui.Publish(State(c => c with { NoiseReduction = Support.Unsupported }, s => s with { Enc = null, Microphone = level }));
            Require(tab.Visibility == Visibility.Visible, "hidden despite Sound.Microphone");
            ui.Publish(none);
            ui.Publish(State(c => c with { NoiseReduction = Support.Unavailable }, s => s with { Enc = null }));
            Require(tab.Visibility == Visibility.Visible, "hidden while only unavailable");
        });

        (string Row, string Control, Func<DeviceCapabilities, Support, DeviceCapabilities> Set)[] rows =
        [
            ("EncRow", "Enc", (c, s) => c with { NoiseReduction = s }),
            ("IndicatorRow", "Indicator", (c, s) => c with { Indicator = s }),
            ("PromptsRow", "Prompts", (c, s) => c with { Prompts = s }),
            ("GainRow", "Output", (c, s) => c with { Gain = s }),
        ];
        foreach (var (row, control, set) in rows)
            Case(row + " is collapsed exactly when the function does not exist", ui =>
            {
                foreach (var support in Enum.GetValues<Support>().Append(Support.Supported))
                {
                    ui.Publish(State(c => set(c, support)));
                    var expected = support == Support.Unsupported ? Visibility.Collapsed : Visibility.Visible;
                    Require(ui.Get<Border>(row).Visibility == expected, $"{support}: row is {ui.Get<Border>(row).Visibility}");
                    if (expected == Visibility.Visible)
                        Require(ui.Get<Control>(control).IsEnabled == (support == Support.Supported), $"{support}: wrong enabled state");
                }
            });

        foreach (var language in new[] { "en", "ru", "zh" })
        {
            Case("a value the device did not report is said to be missing", ui =>
            {
                string[] boxes = ["Enc", "Indicator", "Prompts"];
                ui.Publish(State(c => c with { NoiseReduction = Support.Unavailable, Indicator = Support.Unavailable, Prompts = Support.Unavailable },
                    s => s with { Enc = null, Led = null, Prompts = null }));
                string missing = Word(ui, "NotReported");
                foreach (var name in boxes)
                    Require(ui.Get<CheckBox>(name).Content?.ToString()?.Contains(missing) == true,
                        $"{name}: '{ui.Get<CheckBox>(name).Content}'");
                ui.Publish(State(c => c));
                foreach (var name in boxes)
                    Require(ui.Get<CheckBox>(name).Content?.ToString()?.Contains(missing) == false, name + " keeps the remark");
            }, language);

            Case("a device without an equalizer says so and offers no retry", ui =>
            {
                ui.Publish(State(c => c with { Equalizer = Support.Unsupported }, s => s with { Eq = null }));
                var text = ui.Get<TextBlock>("UnavailableText");
                Require(text.Text == Word(ui, "NoEqualizer"), $"text is '{text.Text}'");
                Require(ui.Get<Button>("Retry").Visibility == Visibility.Collapsed, "Retry is shown");
                ui.Publish(State(c => c with { Equalizer = Support.Unavailable }, s => s with { Eq = null }));
                Require(text.Text != Word(ui, "NoEqualizer"), "a failed reading is reported as a missing function");
                Require(ui.Get<Button>("Retry").Visibility == Visibility.Visible, "no Retry after a failed reading");
            }, language);
        }

        Case("the plot compares only while the draft differs from the device", ui =>
        {
            ui.Load(Ui.Make());
            Require(!Compares(ui), "compares without a draft");
            ui.EnterGain("3");
            Require(Compares(ui), "a draft is not marked");
            Require(ui.Host.Submitted.Count == 0, "making a draft submitted a change");
            ui.Click(ui.Field<Button>("Undo"));
            Require(!Compares(ui), "still compares after undo");
            ui.EnterGain("3");
            ui.Publish(Ui.Connected(Ui.Headset(ui.Editor.ToCurve())));
            Require(!Compares(ui), "still compares after confirmation");
        });

        Case("the simulator never compares", ui =>
        {
            ui.Host.SwitchModeAsync();
            ui.Flush();
            ui.EnterGain("3");
            Require(!Compares(ui), "the simulator compares");
        });
    }
}
