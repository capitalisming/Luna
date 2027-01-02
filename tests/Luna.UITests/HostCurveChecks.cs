using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Luna.App;
using Luna.Core;
using Luna.Devices.Moondrop;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// Saved curves of the real DesktopHost and its file formats, over a fake headset in a temporary folder.
internal static class HostCurveChecks
{
    private sealed class Receiver : ISoundBackend, ISoundSession
    {
        public bool Gone;
        private Reading Snapshot() => new(true, Ui.Can(Ui.Headset(Ui.Make())), 83, Sound: Ui.Headset(Ui.Make()));
        public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DeviceIdentity>>(Gone ? [] : [new(1, 1, "test", "test", "model", "curves", Transport.UsbHid, 4)]);
        public Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token) => Task.FromResult<IDeviceSession>(this);
        public Task<Reading> ReadAsync(CancellationToken token) => Task.FromResult(Snapshot());
        public Task<Reading> CheckLinkAsync(CancellationToken token) => Task.FromResult(Snapshot());
        public Task<Reading> ReadCurveAsync(CancellationToken token) => Task.FromResult(Snapshot());
        public Task<Reading> SubmitAsync(Change change, CancellationToken token) => throw new InvalidOperationException("Curve storage wrote to the headset");
        public Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token) => throw new InvalidOperationException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // Each Open is one run of the application over the same folder.
    private sealed class App(string directory, Window window) : IDisposable
    {
        public DesktopHost Host = null!;
        public string Directory => directory;
        public async Task OpenAsync(bool headset = true)
        {
            var store = new LocalStore(directory);
            Host = new DesktopHost(window, store, await store.LoadAsync("en"), new LocalLog(directory), Ui.Registry(new Receiver { Gone = !headset }));
            await Host.RefreshAsync();
        }
        public async Task RestartAsync(bool headset = true)
        {
            await Host.StopAsync(null);
            await OpenAsync(headset);
        }
        public SavedCurve Curve(string name) => Host.Curves.SingleOrDefault(c => c.Name == name)
            ?? throw new InvalidOperationException($"no curve {name} among {Host.Curves.Count}");
        public void Dispose() => System.IO.Directory.Delete(directory, true);
    }

    // DesktopHost belongs to the UI thread, so each scenario runs on a pumping dispatcher.
    private static void Scenario(Func<App, Task> body, bool headset = true)
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("luna-host-curves-");
        var frame = new DispatcherFrame();
        var window = new Window();
        using var app = new App(folder.FullName, window);
        async Task RunAsync()
        {
            try
            {
                await app.OpenAsync(headset);
                // Only catches a hang. On a busy build machine one save can take a second.
                try { await body(app).WaitAsync(TimeSpan.FromSeconds(30)); }
                finally { await app.Host.StopAsync(null); }
            }
            finally { frame.Continue = false; }
        }
        var culture = CultureInfo.CurrentCulture;
        try
        {
            var run = window.Dispatcher.InvokeAsync(RunAsync).Task.Unwrap();
            Dispatcher.PushFrame(frame);
            run.GetAwaiter().GetResult();
        }
        finally
        {
            window.Close();
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
        }
    }

    private static async Task<bool> Invalid(Task operation)
    {
        try { await operation; return false; }
        catch (DeviceException e) when (e.Fault == Fault.Invalid) { return true; }
    }

    private static void Unusable(string file, string text)
    {
        try { DesktopHost.ReadCurve(file, text); }
        catch (DeviceException e) when (e.Fault == Fault.Invalid) { return; }
        throw new InvalidOperationException($"{file} accepted: {text[..Math.Min(40, text.Length)]}");
    }

    internal static void Run(Action<bool, string> check)
    {
        void Case(string name, Action body) => Cases.Run(check, "host curves: " + name, body).GetAwaiter().GetResult();

        Case("save survives a restart", () => Scenario(async app =>
        {
            Require(app.Host.Curves.Count == 0, "not empty at first");
            await app.Host.SaveCurveAsync("Night", Ui.Make(-3, -1));
            var saved = app.Curve("Night");
            Require(saved.Curve == Ui.Make(-3, -1) && saved.Id != Guid.Empty && !app.Host.StorageError, "not saved");
            await app.Host.ConfigureAsync(app.Host.Settings with { Theme = Theme.Dark });
            await app.RestartAsync();
            Require(app.Host.Curves.SequenceEqual([saved]) && app.Host.Settings.Theme == Theme.Dark, "lost on restart");
        }));
        Case("the same name in another case replaces and keeps the id", () => Scenario(async app =>
        {
            await app.Host.SaveCurveAsync("Night", Ui.Make(-3));
            var id = app.Curve("Night").Id;
            await app.Host.SaveCurveAsync("NIGHT", Ui.Make(-5));
            await app.RestartAsync();
            Require(app.Host.Curves is [var only] && only.Id == id && only.Curve == Ui.Make(-5), $"{app.Host.Curves.Count} curves");
        }));
        Case("rename and delete persist, a taken name is refused", () => Scenario(async app =>
        {
            await app.Host.SaveCurveAsync("Night", Ui.Make(-3));
            await app.Host.SaveCurveAsync("Day", Ui.Make(-5));
            var (night, day) = (app.Curve("Night"), app.Curve("Day"));
            Require(await Invalid(app.Host.RenameCurveAsync(day.Id, "nIGHT")), "taken name accepted");
            Require(app.Curve("Day").Id == day.Id && app.Curve("Night").Id == night.Id, "names changed");
            await app.Host.RenameCurveAsync(day.Id, "DAY");
            await app.Host.RenameCurveAsync(night.Id, "Evening");
            await app.RestartAsync();
            Require(app.Curve("DAY").Id == day.Id && app.Curve("Evening").Id == night.Id && app.Host.Curves.Count == 2, "rename lost");
            await app.Host.DeleteCurveAsync(night.Id);
            await app.Host.DeleteCurveAsync(Guid.NewGuid());
            await app.RestartAsync();
            Require(app.Host.Curves is [var left] && left.Id == day.Id && !app.Host.StorageError, "delete lost");
        }));
        Case("saving, renaming and deleting work without a headset", () => Scenario(async app =>
        {
            Require(app.Host.State.Status != Connection.Connected, "headset present");
            await app.Host.SaveCurveAsync("Night", Ui.Make(-3));
            await app.Host.RenameCurveAsync(app.Curve("Night").Id, "Day");
            await app.RestartAsync(false);
            await app.Host.DeleteCurveAsync(app.Curve("Day").Id);
            await app.RestartAsync(false);
            Require(app.Host.Curves.Count == 0, "not deleted");
        }, headset: false));
        Case("an invalid name changes nothing", () => Scenario(async app =>
        {
            await app.Host.SaveCurveAsync("Night", Ui.Make(-3));
            var id = app.Curve("Night").Id;
            foreach (var name in new[] { "", "   ", "a\nb", new string('x', 65) })
            {
                // Refusing with Fault.Invalid or ignoring the call are both fine.
                await Invalid(app.Host.SaveCurveAsync(name, Ui.Make(-5)));
                await Invalid(app.Host.RenameCurveAsync(id, name));
            }
            await app.RestartAsync();
            Require(app.Host.Curves is [var only] && only.Name == "Night", $"{app.Host.Curves.Count} curves");
        }));
        Case("the 129th curve is not stored", () => Scenario(async app =>
        {
            // One save for the first 127. A slow disk needs seconds for as many separate ones.
            await app.Host.StopAsync(null);
            var store = new LocalStore(app.Directory);
            var data = (await store.LoadAsync("en")).Data;
            await store.SaveAsync(data with { Curves = [.. Enumerable.Range(0, 127).Select(i =>
                new SavedCurve(Guid.NewGuid(), "Curve " + i, Ui.Make(-3), DateTimeOffset.UtcNow))] });
            await app.OpenAsync();
            await app.Host.SaveCurveAsync("Curve 127", Ui.Make(-3));
            Require(app.Host.Curves.Count == 128 && !app.Host.StorageError, $"{app.Host.Curves.Count} curves");
            await app.Host.SaveCurveAsync("One more", Ui.Make(-3));
            Require(app.Host.StorageError && app.Host.Curves.Count == 128, "129th accepted or not reported");
            await app.Host.SaveCurveAsync("Curve 0", Ui.Make(-5));
            await app.RestartAsync();
            Require(app.Host.Curves.Count == 128 && app.Curve("Curve 0").Curve == Ui.Make(-5), "replacing at the limit");
        }));
        foreach (var operation in new[] { "save", "rename", "delete" })
            Case($"a failed {operation} sets StorageError", () => Scenario(async app =>
            {
                await app.Host.SaveCurveAsync("Night", Ui.Make(-3));
                var id = app.Curve("Night").Id;
                // A folder where the temporary file goes makes every write fail.
                var block = System.IO.Directory.CreateDirectory(System.IO.Path.Combine(app.Directory, "luna.json.tmp"));
                await (operation switch
                {
                    "save" => app.Host.SaveCurveAsync("Day", Ui.Make(-5)),
                    "rename" => app.Host.RenameCurveAsync(id, "Day"),
                    _ => app.Host.DeleteCurveAsync(id)
                });
                bool reported = app.Host.StorageError;
                block.Delete();
                Require(reported, "not reported");
            }));

        const string Apo = "Preamp: -6 dB\r\nFilter 1: ON PK Fc 1000 Hz Gain -3 dB Q 1.5\r\nFilter 2: ON LSC Fc 105 Hz Gain 4 dB Q 0.5\r\nChannel: L\r\n";
        Case("ReadCurve reads Equalizer APO from .txt", () =>
        {
            foreach (var file in new[] { "Bass boost.txt", @"C:\eq\Bass boost.TXT" })
            {
                var read = DesktopHost.ReadCurve(file, Apo);
                Require(read.Name == "Bass boost", "name " + read.Name);
                Require(read.Curve.Preamp == -6 && read.Curve.Bands.Length == 10 &&
                    read.Curve.Bands.Contains(new(Shape.Peak, 1000, 1.5, -3)) &&
                    read.Curve.Bands.Contains(new(Shape.LowShelf, 105, 0.5, 4)), "wrong curve");
                Require(read.Skipped.SequenceEqual(["Channel: L"]), "skipped " + read.Skipped.Count);
                Require(SoundProfiles.Normalize(read.Curve) == read.Curve, "the headset would change these values");
            }
        });
        var curve = SoundProfiles.Normalize(new([.. Ui.Make(-3.5).Bands.SetItem(0, new(Shape.LowShelf, 105, 0.5, 4.5))], -4.5));
        Case("ReadCurve reads the Luna format from .json", () =>
        {
            var read = DesktopHost.ReadCurve("Night.json", SoundProfiles.Export("Night", curve));
            Require(read.Curve == curve && read.Name == "Night" && read.Skipped.Count == 0, "wrong curve or name " + read.Name);
        });
        foreach (var file in new[] { "Night.json", "Night.txt", "NIGHT.TXT" })
            Case($"WriteCurve chooses the format of {file} and reads back", () =>
            {
                var text = DesktopHost.WriteCurve(file, curve);
                if (file.EndsWith("json")) Require(SoundProfiles.Import(text) == curve, "not the Luna format");
                else Require(text.Contains("Preamp: -4.5 dB") && text.Contains("ON LSC Fc 105 Hz"), "not Equalizer APO");
                var read = DesktopHost.ReadCurve(file, text);
                var bands = read.Curve.Bands.Where(b => b.Gain != 0).OrderBy(b => b.Hertz);
                Require(read.Curve.Preamp == curve.Preamp && bands.SequenceEqual(curve.Bands.Where(b => b.Gain != 0).OrderBy(b => b.Hertz)),
                    "changed on the way");
            });
        Case("ReadCurve ends the skipped list with the count of the rest", () =>
        {
            string File(int unusable) => Apo.Replace("Channel: L\r\n",
                string.Concat(Enumerable.Range(0, unusable).Select(i => $"Channel: {i}\r\n")));
            var all = DesktopHost.ReadCurve("a.txt", File(20)).Skipped;
            Require(all.Count == 20 && all[^1] == "Channel: 19", $"20 lines: {all.Count}, last {all[^1]}");
            var cut = DesktopHost.ReadCurve("a.txt", File(25)).Skipped;
            Require(cut.Count == 21 && cut[^2] == "Channel: 19" && cut[^1] == "… +5", $"25 lines: {cut.Count}, last {cut[^1]}");
        });
        // U+1F3A7 takes two chars.
        const string Pair = "\uD83C\uDFA7";
        foreach (var file in new[] { "a.txt", "a.json" })
            Case($"ReadCurve cuts a long name of {file} without splitting a pair", () =>
            {
                var text = file.EndsWith("txt") ? Apo : SoundProfiles.Export("x", curve);
                string Name(string name) => DesktopHost.ReadCurve(name + Path.GetExtension(file), text).Name;
                var split = Name(new string('a', 63) + Pair + "tail");
                Require(split == new string('a', 63), $"split pair: {split.Length} chars");
                Require(Name(new string('a', 62) + Pair + "tail") == new string('a', 62) + Pair, "a pair that fits was cut");
            });
        Case("WriteCurve cuts a long name without splitting a pair", () =>
        {
            string Name(string name) => System.Text.Json.JsonDocument.Parse(DesktopHost.WriteCurve(name + ".json", curve))
                .RootElement.GetProperty("Name").GetString()!;
            var split = Name(new string('a', 79) + Pair + "tail");
            Require(split == new string('a', 79), $"split pair: {split.Length} chars, last U+{(int)split[^1]:X4}");
            Require(Name(new string('a', 78) + Pair + "tail") == new string('a', 78) + Pair, "a pair that fits was cut");
        });
        Case("ReadCurve refuses unusable files with Fault.Invalid", () =>
        {
            var json = SoundProfiles.Export("Night", curve);
            Unusable("a.json", "");
            Unusable("a.json", "{");
            Unusable("a.json", "[]");
            Unusable("a.json", Apo);
            Unusable("a.txt", "");
            Unusable("a.txt", "hello");
            Unusable("a.txt", "Preamp: -3 dB");
            Unusable("a.txt", "Filter: ON NO Fc 100 Hz");
            Unusable("a.txt", json);
            Unusable("a.txt", Apo + "#" + new string('x', 70_000));
            Unusable("a.json", json + new string(' ', 70_000));
            Unusable("a.wav", Apo);
            Unusable("a", json);
        });
    }
}
