using System.Text.Json.Nodes;
using Luna.Core;

// Data/luna-0.3.0.json was written by the store of the released 0.3.0. Every case works in its own temporary folder.
internal static class MigrationChecks
{
    private static readonly string Original = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "luna-0.3.0.json"));

    private static void Require(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    private static void Complete(LoadResult result, string when)
    {
        var data = result.Data;
        Require(!result.ReadOnly && data.Settings == new Preferences("ru", Theme.Dark, false, true, false, 37), when + ": settings " + data.Settings);
        Require(data.Window == new Placement(-1200, 40, 1060, 620), when + ": window");
        Require(data.Profiles is [{ Name: "Night", DemoLevel: 55 }], when + ": demo profiles");
        Require(data.Curves is [{ Name: "Ночь 🌙", Curve.Preamp: -1.25 }, { Name: "家 \"bass\" \\ /", Curve.Preamp: -8.5 }], when + ": curves");
        Require(data.Curves![1].Curve.Bands[0] == new Filter(Shape.LowShelf, 31, .7, 4) && data.Curves[1].Curve.Bands[3].Quality == 1.40625, when + ": band values");
    }

    private static async Task InFolder(Func<string, string, Task> body)
    {
        var folder = Directory.CreateTempSubdirectory("luna-migration-");
        try { await body(folder.FullName, Path.Combine(folder.FullName, "luna.json")); }
        finally { folder.Delete(true); }
    }

    private static async Task UpdateAsync(string folder, string when, bool complete = true)
    {
        var store = new LocalStore(folder);
        var first = await store.LoadAsync("en");
        if (complete) Complete(first, when + ", first start");
        await store.SaveAsync(first.Data);
        await store.SaveAsync(first.Data);
        var again = await new LocalStore(folder).LoadAsync("en");
        if (complete) Complete(again, when + ", second start");
        Require(!again.Recovered, when + ": second start reports a problem");
    }

    internal static async Task RunAsync(Func<string, Func<Task>, Task> run)
    {
        Task Case(string name, Func<string, string, Task> body) => run("migration: " + name, () => InFolder(body));

        await Case("everything survives, the old file is kept byte for byte", async (folder, file) =>
        {
            File.WriteAllText(file, Original);
            await UpdateAsync(folder, "update");
            Require(File.ReadAllText(file + ".v3") == Original, "no untouched copy for 0.3.0");
            Require(File.ReadAllText(file) != Original, "not migrated");
        });
        // What a power cut can leave behind after each step of a save.
        foreach (var (name, prepare) in new (string, Action<string>)[]
        {
            ("half of the new file", f => { File.WriteAllText(f, Original); File.WriteAllText(f + ".tmp", Original[..200]); }),
            ("half of the copy", f => { File.WriteAllText(f, Original); File.WriteAllText(f + ".v3.tmp", Original[..200]); }),
            ("the copy but no new file", f => { File.WriteAllText(f, Original); File.WriteAllText(f + ".v3", Original); }),
            ("only the backup", f => File.WriteAllText(f + ".bak", Original)),
            ("an empty file beside the backup", f => { File.WriteAllText(f, ""); File.WriteAllText(f + ".bak", Original); }),
            ("zeros beside the backup", f => { File.WriteAllBytes(f, new byte[Original.Length]); File.WriteAllText(f + ".bak", Original); })
        })
            await Case("interrupted, leaves " + name, async (folder, file) =>
            {
                prepare(file);
                await UpdateAsync(folder, name);
                Require(File.ReadAllText(file + ".v3") == Original, "no untouched copy for 0.3.0");
            });
        foreach (var (name, blocked) in new[] { ("the new file", ".tmp"), ("the copy", ".v3.tmp") })
            await Case($"cannot write {name}: nothing is lost", async (folder, file) =>
            {
                File.WriteAllText(file, Original);
                Directory.CreateDirectory(file + blocked); // A folder with this name makes the write fail like a full or read-only disk.
                var store = new LocalStore(folder);
                var loaded = await store.LoadAsync("en");
                try { await store.SaveAsync(loaded.Data); Require(false, "save did not fail"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                Require(File.ReadAllText(file) == Original && !File.Exists(file + ".v3"), "old file changed or half a copy");
                Directory.Delete(file + blocked);
                await store.SaveAsync(loaded.Data);
                Complete(await new LocalStore(folder).LoadAsync("en"), "after the fault is gone");
                Require(File.ReadAllText(file + ".v3") == Original, "no untouched copy for 0.3.0");
            });
        await Case("a locked file is neither read nor replaced", async (folder, file) =>
        {
            File.WriteAllText(file, Original);
            var store = new LocalStore(folder);
            LoadResult loaded;
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None)) loaded = await store.LoadAsync("en");
            try { await store.SaveAsync(loaded.Data); Require(false, "saved defaults over the user's data"); }
            catch (IOException) { }
            Require(loaded.ReadOnly && File.ReadAllText(file) == Original, "changed");
        });
        await Case("an unreadable curve costs only itself and the original is kept", async (folder, file) =>
        {
            var json = JsonNode.Parse(Original)!;
            json["Curves"]![0]!["Curve"]!["Preamp"] = "loud";
            File.WriteAllText(file, json.ToJsonString());
            var store = new LocalStore(folder);
            var loaded = await store.LoadAsync("en");
            Require(loaded is { Recovered: true, Data.Curves: [{ Curve.Preamp: -8.5 }] }, "other curves");
            await store.SaveAsync(loaded.Data);
            Require(Directory.GetFiles(folder).Any(f => f.EndsWith(".damaged") && File.ReadAllText(f).Contains("loud")), "original lost");
        });
        await Case("missing and unknown fields", async (folder, file) =>
        {
            var json = JsonNode.Parse(Original)!;
            json["Settings"]!.AsObject().Remove("Transparency");
            json["Window"] = null;
            json["Future"] = new JsonObject { ["a"] = 1 };
            File.WriteAllText(file, json.ToJsonString());
            var loaded = await new LocalStore(folder).LoadAsync("en");
            Require(loaded is { ReadOnly: false, Data: { Window: null, Settings: { Transparency: 60, Language: "ru" }, Curves.Length: 2 } }, loaded.Data.Settings.ToString());
        });
        foreach (var (name, spoil) in new (string, Action<JsonNode>)[]
        {
            ("one bad setting", j => j["Settings"]!["Transparency"] = "much"),
            ("a setting with broken text", j => j["Settings"]!["Language"] = "@@"),
            ("settings of another type", j => j["Settings"] = 5),
            ("a bad window position", j => j["Window"]!["X"] = "left"),
            ("a bad demo profile", j => j["Profiles"]![0]!["DemoLevel"] = "high"),
            ("demo profiles of another type", j => j["Profiles"] = "none"),
            ("a bad active device", j => j["ActiveDevice"] = 7),
            ("devices of another type", j => j["Devices"] = true)
        })
        {
            string Spoiled()
            {
                var json = JsonNode.Parse(Original)!;
                spoil(json);
                return json.ToJsonString().Replace("@@", "\\uD800");
            }
            await Case($"QA-007, {name} does not hide the user's curves", async (folder, file) =>
            {
                string broken = Spoiled();
                File.WriteAllText(file, broken);
                var store = new LocalStore(folder);
                var loaded = await store.LoadAsync("en");
                Require(loaded is { Recovered: true, ReadOnly: false, Data.Curves.Length: 2 }, $"{loaded.Data.Curves?.Length ?? 0} of 2 curves shown, {loaded.Recovered}");
                await store.SaveAsync(loaded.Data);
                await store.SaveAsync(loaded.Data);
                Require(Directory.GetFiles(folder).Any(f => File.ReadAllText(f) == broken), "original lost");
                var again = await new LocalStore(folder).LoadAsync("en");
                Require(again is { Recovered: false, Data.Curves.Length: 2 }, "not saved");
            });
            await Case($"QA-007, {name} is taken from the backup, newer curves stay", async (folder, file) =>
            {
                var backup = JsonNode.Parse(Original)!;
                backup["Curves"]!.AsArray().RemoveAt(1);
                File.WriteAllText(file + ".bak", backup.ToJsonString());
                File.WriteAllText(file, Spoiled());
                var loaded = await new LocalStore(folder).LoadAsync("en");
                Require(loaded.Recovered, "not reported");
                Complete(loaded, name);
            });
        }
        await Case("QA-007, a curve broken in the file is taken from the backup", async (folder, file) =>
        {
            var json = JsonNode.Parse(Original)!;
            json["Curves"]![1]!["Curve"]!["Preamp"] = "loud";
            File.WriteAllText(file, json.ToJsonString());
            File.WriteAllText(file + ".bak", Original);
            Complete(await new LocalStore(folder).LoadAsync("en"), "curve");
        });
        await Case("QA-007, a file of a newer Luna is not touched, whatever else is wrong in it", async (folder, file) =>
        {
            foreach (var change in new Action<JsonNode>[] { j => j["Schema"] = 5, j => j["Profiles"]![0]!["Schema"] = 2 })
                foreach (bool beside in new[] { false, true })
                {
                    var json = JsonNode.Parse(Original)!;
                    json["Settings"]!["Transparency"] = "much";
                    string damaged = json.ToJsonString();
                    change(json);
                    json["Profiles"]![0]!["DemoLevel"] = "high";
                    string newer = json.ToJsonString();
                    // Beside a damaged file the newer one is the backup, which a save would replace.
                    string path = beside ? file + ".bak" : file;
                    File.Delete(file + ".bak");
                    File.WriteAllText(file, damaged);
                    File.WriteAllText(path, newer);
                    var store = new LocalStore(folder);
                    var loaded = await store.LoadAsync("en");
                    Require(loaded.ReadOnly && loaded.Data.Curves?.Length == (beside ? 2 : null), $"{loaded.ReadOnly}, {loaded.Data.Curves?.Length} curves");
                    try { await store.SaveAsync(loaded.Data); Require(false, "saved"); }
                    catch (IOException) { }
                    Require(File.ReadAllText(path) == newer, "changed");
                }
        });
    }
}
