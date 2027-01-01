using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Luna.App;
using Luna.App.Presentation;
using Luna.Core;
using Luna.Devices.Moondrop;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// Saved curves in the preset list, on the Profiles page and after an import.
internal static class ProfileUiChecks
{
    private static bool Sent(Ui ui, Curve curve) =>
        ui.Host.Submitted is [SetCurve change] && ReferenceEquals(change.Expected, ui.Sound) && change.Value == curve;

    private static string Log(Ui ui) => $"{ui.Host.Submitted.Count} submitted, selected {ui.Tone.SelectedIndex}";

    internal static void Run(Window window, Action<bool, string> check)
    {
        void Case(string name, Action body) => Cases.Run(check, "profiles: " + name, body).GetAwaiter().GetResult();
        SavedCurve Named(Ui ui, string name) => ui.Host.Curves.Single(c => c.Name == name);

        Case("preset list is presets, saved curves by name, then Custom, and follows changes", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            string[] expected = [.. ui.Presets, "Alpha", "Bravo", "Charlie", ui.Word("Custom")];
            Require(ui.Tones.SequenceEqual(expected), string.Join(", ", ui.Tones));
            Require(ui.Tone.Items[^1] is ComboBoxItem { IsEnabled: false } &&
                ui.Tone.Items.Cast<ComboBoxItem>().SkipLast(1).All(i => i.IsEnabled), "only Custom is disabled");
            var curve = Ui.Saved("Alpha", Ui.Make(-3));
            ui.Host.Store(curve with { Name = "Delta" });
            ui.Flush();
            Require(ui.Tones.Contains("Delta") && !ui.Tones.Contains("Alpha"), "rename not shown");
            ui.Host.Store();
            ui.Flush();
            Require(ui.Tones.Length == 6, "delete not shown");
        });
        Case("headset curve equal to a saved one shows its name, a draft shows Custom", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            ui.Load(Named(ui, "Bravo").Curve);
            Require(ui.Tone.SelectedIndex == ui.ToneOf("Bravo") && ui.Host.Submitted.Count == 0, Log(ui));
            ui.EnterGain("-7");
            Require(ui.Tone.SelectedIndex == ui.Tone.Items.Count - 1, "draft: " + Log(ui));
        });
        Case("a preset wins over a saved curve with the same content", () =>
        {
            var ui = new Ui(window);
            ui.Pick(1);
            Require(ui.Host.Submitted is [SetCurve], "Music was not sent");
            var music = ((SetCurve)ui.Host.Submitted[0]).Value;
            ui.Host.Store(Ui.Saved("Alpha", music), Ui.Saved("Bravo", Ui.Make(0)));
            ui.Load(music);
            ui.ToneOf("Alpha");
            Require(ui.Tone.SelectedIndex == 1, "Music content: " + Log(ui));
            ui.Load(Ui.Make(0));
            Require(ui.Tone.SelectedIndex == 0, "flat content: " + Log(ui));
        });
        Case("picking a saved curve from the open list sends it once", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            foreach (var name in new[] { "Alpha", "Bravo", "Charlie" })
            {
                ui.Load(Ui.Make());
                ui.Pick(ui.ToneOf(name));
                Require(Sent(ui, Named(ui, name).Curve) && ui.Tone.SelectedIndex == ui.ToneOf(name), name + ": " + Log(ui));
            }
        });
        Case("the closed list only drafts a saved curve", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            ui.Tone.SelectedIndex = ui.ToneOf("Alpha");
            ui.Flush();
            Require(ui.Host.Submitted.Count == 0 && ui.Field<Button>("Remember").IsEnabled &&
                ui.Tone.SelectedIndex == ui.ToneOf("Alpha"), Log(ui));
        });
        Case("after CurveChanged a picked saved curve stays a draft", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            ui.Host.CurveChanged = true;
            ui.Pick(ui.ToneOf("Alpha"));
            Require(ui.Host.Submitted.Count == 0 && ui.Field<Button>("Remember").IsEnabled, Log(ui));
        });
        Case("a saved curve more than 6 dB louder stays a draft", () =>
        {
            var ui = new Ui(window, curves: [Ui.Saved("Loud", Ui.Make(-3))]);
            ui.Load(Ui.Make(0, -20));
            ui.Pick(ui.ToneOf("Loud"));
            Require(ui.Host.Submitted.Count == 0 && ui.Field<Button>("Remember").IsEnabled &&
                ui.Field<TextBlock>("Louder").IsVisible, Log(ui));
        });
        Case("the simulator lists no saved curves", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            ui.ToneOf("Alpha");
            ui.Host.SwitchModeAsync();
            ui.Flush();
            Require(ui.Tones.Length == 6 && !ui.Tones.Contains("Alpha"), string.Join(", ", ui.Tones));
        });

        Case("Save takes the curve shown in the editor, including a draft", () =>
        {
            var ui = new Ui(window);
            ui.View.Confirm = (_, _) => true;
            ui.EnterGain("-4");
            ui.Select("ProfileTab");
            var name = ui.Get<TextBox>("CurveName");
            var save = ui.Get<Button>("SaveCurve");
            Require(name.IsVisible && save.IsVisible && ui.CurveList.IsVisible, "not shown for the headset");
            name.Text = "  Night  ";
            ui.Flush();
            ui.Click(save);
            Require(ui.Host.SavedCalls is [var call] && call.Name.Trim() == "Night" && call.Curve == Ui.Make(-4),
                $"{ui.Host.SavedCalls.Count} saves or wrong name or curve");
            Require(ui.Host.Submitted.Count == 0, "saving wrote to the headset");
            ui.Row("Apply", "Night");
        });
        Case("Save is enabled only for a valid name", () =>
        {
            var ui = new Ui(window);
            ui.Select("ProfileTab");
            var name = ui.Get<TextBox>("CurveName");
            var save = ui.Get<Button>("SaveCurve");
            foreach (var (text, valid) in new[] { ("", false), ("   ", false), ("a\tb", false), (new string('x', 65), false),
                (new string('x', 64), true), ("Бас 低音", true) })
            {
                name.Text = text;
                ui.Flush();
                Require(save.IsEnabled == valid, $"name of {text.Length} characters '{text.Trim()}': enabled={save.IsEnabled}");
            }
        });
        Case("each saved curve has Apply, Rename and Delete", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            ui.Select("ProfileTab");
            foreach (var curve in new[] { "Alpha", "Bravo", "Charlie" })
                foreach (var action in new[] { "Apply", "Rename", "Delete" })
                    Require(ui.Row(action, curve).IsVisible, $"{action} {curve} hidden");
            Require(Ui.Buttons(ui.CurveList).Length == 9, $"{Ui.Buttons(ui.CurveList).Length} buttons");
        });
        Case("Apply in the list sends that curve", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            ui.Select("ProfileTab");
            ui.Click(ui.Row("Apply", "Bravo"));
            Require(Sent(ui, Named(ui, "Bravo").Curve), Log(ui));
        });
        Case("Delete asks first and keeps the curve on No", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            var id = Named(ui, "Bravo").Id;
            var asked = new List<string>();
            bool answer = false;
            ui.View.Confirm = (title, text) => { asked.Add(title + "\n" + text); return answer; };
            ui.Select("ProfileTab");
            ui.Click(ui.Row("Delete", "Bravo"));
            Require(asked.Count == 1 && asked[0].Contains("Bravo") && ui.Host.Deleted.Count == 0, "No still deleted, or no question");
            answer = true;
            ui.Click(ui.Row("Delete", "Bravo"));
            Require(asked.Count == 2 && ui.Host.Deleted.SequenceEqual([id]), "Yes did not delete that curve once");
            Require(!ui.Listed("Bravo") && ui.Listed("Alpha"), "row not removed");
        });

        TextBox Rename(Ui ui, string curve)
        {
            ui.Select("ProfileTab");
            window.Activate();
            ui.Click(ui.Row("Rename", curve));
            var box = ui.RenameBox(curve) ?? throw new InvalidOperationException("no rename box for " + curve);
            Require(box.IsVisible && box.Text == curve && box.IsKeyboardFocused && !ui.Listed(curve),
                $"box text '{box.Text}', focused {box.IsKeyboardFocused}");
            return box;
        }
        Case("inline rename commits on Enter", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            var id = Named(ui, "Alpha").Id;
            var box = Rename(ui, "Alpha");
            box.Text = "Delta";
            ui.Key(box, System.Windows.Input.Key.Enter);
            Require(ui.Host.Renames is [var call] && call.Id == id && call.Name.Trim() == "Delta", $"{ui.Host.Renames.Count} renames");
            Require(ui.RenameBox("Alpha") == null && ui.Listed("Delta") && !ui.Notice.IsVisible, "row not restored");
        });
        Case("inline rename is cancelled by Escape and by losing focus", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            foreach (var how in new[] { "Escape", "losing focus" })
            {
                var box = Rename(ui, "Alpha");
                box.Text = "Delta";
                if (how == "Escape") ui.Key(box, System.Windows.Input.Key.Escape);
                else
                {
                    Keyboard.Focus(ui.Get<TextBox>("CurveName"));
                    ui.Flush();
                }
                Require(ui.Host.Renames.Count == 0 && ui.RenameBox("Alpha") == null && ui.Listed("Alpha"), "not cancelled by " + how);
            }
        });
        Case("an open rename box survives a device update", () =>
        {
            var ui = new Ui(window, curves: Ui.Three());
            var box = Rename(ui, "Alpha");
            box.Text = "Del";
            ui.Publish(Ui.Connected(ui.Sound));
            Require(ReferenceEquals(ui.RenameBox("Alpha"), box) && box.Text == "Del" && box.IsKeyboardFocused, "editing was lost");
        });
        Case("a taken or invalid new name shows NameTaken and keeps the old one", () =>
        {
            foreach (var (why, value) in new[] { ("taken", "bravo"), ("empty", ""), ("blank", "   "), ("too long", new string('x', 65)) })
            {
                var ui = new Ui(window, curves: Ui.Three());
                var box = Rename(ui, "Alpha");
                box.Text = value;
                ui.Key(box, System.Windows.Input.Key.Enter);
                Require(Words.Keys.Contains("NameTaken"), "no NameTaken text");
                Require(ui.Notice.IsVisible && ui.Notice.Text == ui.Word("NameTaken"), why + ", notice: " + ui.Notice.Text);
                Require(ui.Host.Curves.Any(c => c.Name == "Alpha") && ui.Host.Curves.Count(c => c.Name == "Bravo") == 1, why + ": names changed");
            }
        });

        Case("import lists skipped lines in every language and only drafts", () =>
        {
            var ui = new Ui(window);
            ui.Host.Imported = Ui.Make(-4);
            ui.Host.Skipped = ["Filter 3: ON NO Fc 1000 Hz", "Channel: L"];
            foreach (var language in new[] { "en", "ru", "zh" })
            {
                ui.Host.ConfigureAsync(ui.Host.Settings with { Language = language });
                ui.Flush();
                ui.Select("ProfileTab");
                ui.Click(ui.Get<Button>("ImportEq"));
                Require(ui.Host.Submitted.Count == 0 && ui.Field<Button>("Remember").IsEnabled &&
                    ui.Field<TextBox>("Gain").Text.StartsWith("-4"), language + ": not a draft");
                Require(Words.Keys.Contains("ImportSkipped"), "no ImportSkipped text");
                var label = ui.Word("ImportSkipped").Split('{')[0].Trim();
                Require(ui.Notice.IsVisible && ui.Notice.Text.Contains(label) && ui.Host.Skipped.All(ui.Notice.Text.Contains),
                    language + ", notice: " + ui.Notice.Text);
            }
        });
        Case("import without skipped lines shows no notice", () =>
        {
            var ui = new Ui(window);
            ui.Host.Imported = Ui.Make(-4);
            ui.Select("ProfileTab");
            ui.Click(ui.Get<Button>("ImportEq"));
            Require(!ui.Notice.IsVisible, ui.Notice.Text);
        });
        Case("a second import replaces the name in CurveName", () =>
        {
            var ui = new Ui(window);
            var name = ui.Get<TextBox>("CurveName");
            foreach (var (file, gain) in new[] { ("First", -4), ("Second", -5) })
            {
                ui.Host.ImportName = file;
                ui.Host.Imported = Ui.Make(gain);
                ui.Select("ProfileTab");
                ui.Click(ui.Get<Button>("ImportEq"));
                Require(name.Text == file, $"after importing {file}: '{name.Text}'");
            }
        });
        Case("new texts exist and differ between languages", () =>
        {
            foreach (var key in new[] { "ImportSkipped", "NameTaken", "StartupMoved", "StartupBlocked", "Rename" })
            {
                Require(Words.Keys.Contains(key), "no text " + key);
                Require(new[] { "en", "ru", "zh" }.Select(l => Words.Get(key, l)).Distinct().Count() == 3, key + " is not translated");
            }
        });
    }
}
