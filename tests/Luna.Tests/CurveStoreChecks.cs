using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Luna.Core;
using static Cases;

// Saved EQ curves and the current settings file, always in a temporary folder.
internal static class CurveStoreChecks
{
    private static readonly int[] Hertz = [31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    private static Curve Make(double gain = -3, double preamp = -1.5, int count = 10) =>
        new([.. Enumerable.Range(0, count).Select(i => new Filter(Shape.Peak, Hertz[i % 10], 1, i == 6 ? gain : 0))], preamp);

    private static SavedCurve Saved(string name, Curve? curve = null) =>
        new(Guid.NewGuid(), name, curve ?? Make(), new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.FromHours(3)));

    private static readonly Profile Kept = new(Guid.NewGuid(), "Night", "sim.gm01", 30, DateTimeOffset.UnixEpoch);

    private sealed class Folder : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("luna-curves-");
        public string Main => Path.Combine(root.FullName, "luna.json");
        public LocalStore Store() => new(root.FullName);
        public bool Holds(byte[] content) => root.GetFiles().Any(f => File.ReadAllBytes(f.FullName).SequenceEqual(content));
        public void Dispose() => root.Delete(true);
    }

    private static string Old(int schema) =>
        "{ \"Schema\": " + schema + """
        , "Settings": {"Language":"zh","Theme":2,"CloseToTray":false,"Diagnostics":true},
          "Profiles": [ PROFILE ] WINDOW }
        """.Replace("PROFILE", JsonSerializer.Serialize(Kept))
            .Replace("WINDOW", schema == 2 ? """, "Window": {"X":10,"Y":20,"Width":900,"Height":600}""" : "");

    private static string Current(IEnumerable<JsonNode?> curves) => new JsonObject
    {
        ["Schema"] = 4,
        ["Settings"] = new JsonObject { ["Language"] = "zh" },
        ["Profiles"] = new JsonArray(JsonSerializer.SerializeToNode(Kept)),
        ["Curves"] = new JsonArray([.. curves])
    }.ToJsonString();

    private static JsonNode Node(SavedCurve curve) => JsonSerializer.SerializeToNode(curve)!;

    // Broken items as text, since JSON nodes cannot hold every one of them.
    private static IEnumerable<(string, string)> Broken()
    {
        string Change(Action<JsonNode> edit)
        {
            var node = Node(Saved("Broken"));
            edit(node);
            return node.ToJsonString();
        }
        yield return ("nine bands", Node(Saved("Broken", Make(count: 9))).ToJsonString());
        yield return ("eleven bands", Node(Saved("Broken", Make(count: 11))).ToJsonString());
        yield return ("no bands", Change(n => n["Curve"]!["Bands"] = new JsonArray()));
        yield return ("bands null", Change(n => n["Curve"]!["Bands"] = null));
        yield return ("bands missing", Change(n => n["Curve"]!.AsObject().Remove("Bands")));
        yield return ("curve null", Change(n => n["Curve"] = null));
        yield return ("non-finite preamp", Node(Saved("Broken", Make(preamp: -1.5))).ToJsonString()
            .Replace("\"Preamp\":-1.5", "\"Preamp\":-1e999"));
        yield return ("non-finite gain", Node(Saved("Broken", Make(gain: -7.5))).ToJsonString()
            .Replace("\"Gain\":-7.5", "\"Gain\":1e999"));
        yield return ("empty name", Change(n => n["Name"] = ""));
        yield return ("blank name", Change(n => n["Name"] = "   "));
        yield return ("name null", Change(n => n["Name"] = null));
        yield return ("name of 65", Change(n => n["Name"] = new string('x', 65)));
        yield return ("control character in name", Change(n => n["Name"] = "a\tb"));
        yield return ("null item", "null");
        yield return ("empty item", "{}");
    }

    internal static async Task RunAsync(Action<bool, string> check)
    {
        Task Case(string name, Func<Task> body) => Cases.RunAsync(check, "curve store: " + name, body);

        await Case("Valid accepts names of 1 to 64 and any language", () =>
        {
            Require(LocalStore.Valid(Saved("a")) && LocalStore.Valid(Saved(new('x', 64))) &&
                LocalStore.Valid(Saved("Бас 低音 🎧")), "valid curve rejected");
            return Task.CompletedTask;
        });
        await Case("Valid rejects bad names, band counts and numbers", () =>
        {
            var bad = new (string, SavedCurve?)[]
            {
                ("null", null), ("empty name", Saved("")), ("blank name", Saved("  ")), ("null name", Saved(null!)),
                ("name of 65", Saved(new('x', 65))), ("control", Saved("a\nb")), ("null curve", Saved("a") with { Curve = null! }),
                ("nine bands", Saved("a", Make(count: 9))), ("eleven bands", Saved("a", Make(count: 11))),
                ("default bands", Saved("a", new Curve(default(ImmutableArray<Filter>), 0))),
                ("NaN preamp", Saved("a", Make(preamp: double.NaN))),
                ("infinite gain", Saved("a", Make(gain: double.PositiveInfinity))),
                ("NaN quality", Saved("a", Make() with { Bands = Make().Bands.SetItem(0, new(Shape.Peak, 31, double.NaN, 0)) }))
            };
            var accepted = bad.Where(x => LocalStore.Valid(x.Item2)).Select(x => x.Item1).ToArray();
            Require(accepted.Length == 0, "accepted: " + string.Join(", ", accepted));
            return Task.CompletedTask;
        });

        await Case("curves and the battery notification setting survive a save and a load", async () =>
        {
            using var folder = new Folder();
            var shelves = Make() with { Bands = Make().Bands.SetItem(0, new(Shape.LowShelf, 105, 0.70703125, 4.5))
                .SetItem(9, new(Shape.HighShelf, 10000, 0.5, -2.25)) };
            SavedCurve[] curves = [Saved("Бас 低音", shelves), Saved("Flat", Make(0, 0))];
            var store = folder.Store();
            var first = await store.LoadAsync("en");
            Require(first.Data is { Schema: 4 } && (first.Data.Curves?.Length ?? 0) == 0 && first.Data.Settings.LowBattery,
                "defaults are not schema 4 with no curves and notifications on");
            await store.SaveAsync(first.Data with { Curves = curves, Settings = first.Data.Settings with { LowBattery = false } });
            var loaded = await folder.Store().LoadAsync("ru");
            Require(loaded is { Recovered: false, ReadOnly: false, Data.Schema: 4 }, "not loaded cleanly");
            Require(loaded.Data.Curves?.SequenceEqual(curves) == true, "curves changed on the way");
            Require(!loaded.Data.Settings.LowBattery, "LowBattery = false was lost");
        });

        foreach (int schema in new[] { 1, 2, 3 })
        {
            await Case($"schema {schema} loads without loss and with no curves", async () =>
            {
                using var folder = new Folder();
                await File.WriteAllTextAsync(folder.Main, Old(schema));
                var result = await folder.Store().LoadAsync("ru");
                Require(result is { Recovered: false, ReadOnly: false, Data.Schema: 4 }, $"schema {result.Data.Schema}");
                Require(result.Data.Settings == new Preferences("zh", Theme.Dark, false, true), "settings");
                Require(result.Data.Profiles.SequenceEqual([Kept]) && (result.Data.Curves?.Length ?? 0) == 0, "profiles or curves");
                if (schema == 2) Require(result.Data.Window == new Placement(10, 20, 900, 600), "window");
            });
            await Case($"first save after schema {schema} keeps the old file as luna.json.v{schema}, later saves leave it", async () =>
            {
                using var folder = new Folder();
                // Unusual spacing and an unknown member: only an untouched copy still has them.
                var original = Encoding.UTF8.GetBytes(Old(schema).Replace("\"Schema\"", "  \"Extra\": 1, \"Schema\""));
                await File.WriteAllBytesAsync(folder.Main, original);
                var store = folder.Store();
                var data = (await store.LoadAsync("ru")).Data;
                var kept = folder.Main + ".v" + schema;
                await store.SaveAsync(data with { Curves = [Saved("One")] });
                Require(File.Exists(kept) && (await File.ReadAllBytesAsync(kept)).SequenceEqual(original), "no untouched copy");
                await store.SaveAsync(data);
                await store.SaveAsync(data);
                var again = folder.Store();
                await again.SaveAsync((await again.LoadAsync("ru")).Data);
                Require((await File.ReadAllBytesAsync(kept)).SequenceEqual(original), "the copy was overwritten");
                Require((await File.ReadAllTextAsync(folder.Main)).Contains("\"Schema\":4"), "main file is not schema 4");
            });
        }
        foreach (int schema in new[] { 1, 2, 3 })
            foreach (var main in new[] { "missing", "damaged" })
                await Case($"schema {schema} loaded from the backup, main file {main}, is kept as luna.json.v{schema}", async () =>
                {
                    using var folder = new Folder();
                    var original = Encoding.UTF8.GetBytes(Old(schema));
                    await File.WriteAllBytesAsync(folder.Main + ".bak", original);
                    if (main == "damaged") await File.WriteAllTextAsync(folder.Main, "{");
                    var store = folder.Store();
                    var data = (await store.LoadAsync("ru")).Data;
                    Require(data.Profiles.SequenceEqual([Kept]), "backup not loaded");
                    await store.SaveAsync(data);
                    await store.SaveAsync(data);
                    var kept = folder.Main + ".v" + schema;
                    Require(File.Exists(kept) && (await File.ReadAllBytesAsync(kept)).SequenceEqual(original), "no untouched copy");
                });
        await Case("an existing luna.json.v2 is not overwritten", async () =>
        {
            using var folder = new Folder();
            await File.WriteAllTextAsync(folder.Main, Old(2));
            await File.WriteAllTextAsync(folder.Main + ".v2", "earlier");
            var store = folder.Store();
            await store.SaveAsync((await store.LoadAsync("ru")).Data);
            Require(await File.ReadAllTextAsync(folder.Main + ".v2") == "earlier", "overwritten");
            Require((await File.ReadAllTextAsync(folder.Main)).Contains("\"Schema\":4"), "main file is not schema 4");
        });
        await Case("a schema 4 file is writable and leaves no version copy", async () =>
        {
            using var folder = new Folder();
            await File.WriteAllTextAsync(folder.Main, Current([Node(Saved("One"))]));
            var store = folder.Store();
            var result = await store.LoadAsync("ru");
            Require(result is { ReadOnly: false, Recovered: false, Data.Curves.Length: 1 }, "not loaded");
            await store.SaveAsync(result.Data);
            Require(!File.Exists(folder.Main + ".v1") && !File.Exists(folder.Main + ".v2") && !File.Exists(folder.Main + ".v3"), "version copy made");
        });
        foreach (int schema in new[] { 5, 42 })
            await Case($"schema {schema} is read only", async () =>
            {
                using var folder = new Folder();
                string json = $$"""{"Schema":{{schema}},"Settings":{"Language":"zh"},"Curves":[]}""";
                await File.WriteAllTextAsync(folder.Main, json);
                var store = folder.Store();
                var result = await store.LoadAsync("ru");
                Require(result.ReadOnly, "not read only");
                try { await store.SaveAsync(new(new("en"), [], Schema: 4)); throw new InvalidOperationException("saved"); }
                catch (IOException) { }
                Require(await File.ReadAllTextAsync(folder.Main) == json && !File.Exists(folder.Main + ".v2"), "file touched");
            });

        foreach (var (kind, item) in Broken())
            await Case($"invalid curve ({kind}) is skipped, the others stay and the file is kept", async () =>
            {
                using var folder = new Folder();
                var good = Saved("Good");
                var after = Saved("After");
                string json = Current([Node(good), JsonValue.Create("BROKEN"), Node(after)]).Replace("\"BROKEN\"", item);
                var original = Encoding.UTF8.GetBytes(json);
                await File.WriteAllBytesAsync(folder.Main, original);
                var store = folder.Store();
                var result = await store.LoadAsync("ru");
                var names = result.Data.Curves?.Select(c => c?.Name ?? "null").ToArray() ?? [];
                Require(names is ["Good", "After"], "loaded: " + string.Join(", ", names));
                Require(result is { Recovered: true, ReadOnly: false, Data.Settings.Language: "zh" } &&
                    result.Data.Profiles.SequenceEqual([Kept]), "not reported, or other data lost");
                await store.SaveAsync(result.Data);
                await store.SaveAsync(result.Data);
                Require(folder.Holds(original), "original bytes are gone after two saves");
            });
        await Case("duplicate curve ids: the first stays and the file is kept", async () =>
        {
            using var folder = new Folder();
            var first = Saved("First");
            var original = Encoding.UTF8.GetBytes(Current([Node(first), Node(first with { Name = "Second" })]));
            await File.WriteAllBytesAsync(folder.Main, original);
            var store = folder.Store();
            var result = await store.LoadAsync("ru");
            Require(result.Recovered && result.Data.Curves?.SequenceEqual([first]) == true, "duplicate kept or first lost");
            await store.SaveAsync(result.Data);
            await store.SaveAsync(result.Data);
            Require(folder.Holds(original), "original bytes are gone after two saves");
        });

        await Case("at most 128 curves are loaded and saved", async () =>
        {
            using var folder = new Folder();
            var many = Enumerable.Range(0, 130).Select(i => Saved("Curve " + i)).ToArray();
            await File.WriteAllTextAsync(folder.Main, Current(many.Select(Node)));
            var store = folder.Store();
            var data = (await store.LoadAsync("ru")).Data;
            Require(data.Curves?.SequenceEqual(many.Take(128)) == true, $"{data.Curves?.Length} curves loaded");
            await store.SaveAsync(data);
            var before = await File.ReadAllBytesAsync(folder.Main);
            try { await store.SaveAsync(data with { Curves = many[..129] }); throw new InvalidOperationException("129 saved"); }
            catch (InvalidDataException) { }
            Require((await File.ReadAllBytesAsync(folder.Main)).SequenceEqual(before), "rejected save changed the file");
        });
        await Case("an invalid curve is never written", async () =>
        {
            using var folder = new Folder();
            var store = folder.Store();
            var data = (await store.LoadAsync("ru")).Data;
            try { await store.SaveAsync(data with { Curves = [Saved("bad", Make(count: 9))] }); }
            catch (InvalidDataException) { Require(!File.Exists(folder.Main), "file written"); return; }
            throw new InvalidOperationException("saved");
        });
    }
}
