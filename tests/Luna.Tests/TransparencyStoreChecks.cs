using System.Text;
using Luna.Core;

// The window transparency preference, always in a temporary folder.
internal static class TransparencyStoreChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        Task Case(string name, Func<string, Task> body) => Cases.RunAsync(check, "transparency: " + name, async () =>
        {
            var folder = Directory.CreateTempSubdirectory("luna-transparency-");
            try { await body(folder.FullName); }
            finally { folder.Delete(true); }
        });
        static Task Write(string folder, string setting) => File.WriteAllTextAsync(Path.Combine(folder, "luna.json"),
            $$"""{"Schema":3,"Settings":{"Language":"zh","Theme":2,"CloseToTray":false{{setting}}},"Profiles":[]}""", Encoding.UTF8);

        await Case("is 60 by default", async folder =>
        {
            Cases.Require(new Preferences("en").Transparency == 60, $"new: {new Preferences("en").Transparency}");
            var loaded = await new LocalStore(folder).LoadAsync("en");
            Cases.Require(loaded.Data.Settings.Transparency == 60, $"empty folder: {loaded.Data.Settings.Transparency}");
        });
        foreach (var (kind, setting) in new[] { ("missing", ""), ("-1", ",\"Transparency\":-1"), ("101", ",\"Transparency\":101"),
            ("the largest int", ",\"Transparency\":2147483647") })
            await Case($"{kind} loads as 60 and keeps the other settings", async folder =>
            {
                await Write(folder, setting);
                var loaded = await new LocalStore(folder).LoadAsync("en");
                Cases.Require(loaded.Data.Settings is { Transparency: 60, Language: "zh", Theme: Theme.Dark, CloseToTray: false } &&
                    !loaded.ReadOnly, $"{loaded.Data.Settings}, read only {loaded.ReadOnly}");
            });
        await Case("0 and 100 survive a save and a load", async folder =>
        {
            foreach (int value in new[] { 0, 100 })
            {
                var store = new LocalStore(folder);
                await store.SaveAsync(new(new("en") { Transparency = value }, []));
                var loaded = await new LocalStore(folder).LoadAsync("en");
                Cases.Require(loaded is { Recovered: false, ReadOnly: false } && loaded.Data.Settings.Transparency == value,
                    $"{value} loaded as {loaded.Data.Settings.Transparency}");
            }
        });
        await Case("an out of range value is refused on save and the file is kept", async folder =>
        {
            var store = new LocalStore(folder);
            await store.SaveAsync(new(new("en") { Transparency = 40 }, []));
            var before = await File.ReadAllBytesAsync(Path.Combine(folder, "luna.json"));
            foreach (int value in new[] { -1, 101 })
            {
                bool refused = false;
                try { await store.SaveAsync(new(new("en") { Transparency = value }, [])); }
                catch (InvalidDataException) { refused = true; }
                Cases.Require(refused, $"{value} was saved");
            }
            Cases.Require((await File.ReadAllBytesAsync(Path.Combine(folder, "luna.json"))).SequenceEqual(before), "the file changed");
        });
    }
}
