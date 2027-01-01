using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Luna.Core;

// Damaged local settings, always in a temporary folder.
internal static class DamagedSettingsChecks
{
    private static readonly Profile Kept = new(Guid.NewGuid(), "Night", "sim.gm01", 30, DateTimeOffset.UnixEpoch);
    private static readonly LocalData Good = new(new("zh", Theme.Dark), [Kept]);

    private sealed class Folder : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("luna-damaged-");
        public string Root => root.FullName;
        public string Main => Path.Combine(Root, "luna.json");
        public string Backup => Main + ".bak";
        public LocalStore Store() => new(Root);

        // The main file and the backup both hold readable settings.
        public async Task SeedAsync()
        {
            var store = Store();
            await store.SaveAsync(Good);
            await store.SaveAsync(Good);
        }

        public bool Holds(byte[] content) => root.GetFiles().Any(f => File.ReadAllBytes(f.FullName).SequenceEqual(content));

        public void Dispose()
        {
            foreach (var file in root.GetFiles()) file.Attributes = FileAttributes.Normal;
            root.Delete(true);
        }
    }

    private static void Require(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    private static bool Defaults(LocalData data) =>
        data is { Settings: { Language: "ru", Theme: Theme.System }, Profiles.Length: 0, Window: null, Schema: 2 };

    private static byte[] Text(string value) => Encoding.UTF8.GetBytes(value);

    private static async Task<bool> SaveRefusedAsync(LocalStore store)
    {
        try { await store.SaveAsync(Good); return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    private static async Task SavesAgainAsync(Folder folder, LocalStore store)
    {
        await store.SaveAsync(Good);
        var again = await folder.Store().LoadAsync("ru");
        Require(again is { Recovered: false, ReadOnly: false } && again.Data.Settings == Good.Settings &&
            again.Data.Profiles.SequenceEqual(Good.Profiles), "saved settings are not loaded back");
    }

    private static IEnumerable<(string Name, byte[] Content)> Damage()
    {
        var garbage = new byte[512];
        new Random(7).NextBytes(garbage);
        yield return ("empty file", []);
        yield return ("binary garbage", garbage);
        yield return ("zero filled file", new byte[256]);
        yield return ("truncated JSON", Text("""{"Schema":2,"Settings":{"Language":"zh","The"""));
        yield return ("root null", Text("null"));
        yield return ("root array", Text("[]"));
        var badText = Text("""{"Schema":2,"Settings":{"Language":"??"}}""");
        for (int i = 0; i < badText.Length; i++)
            if (badText[i] == '?') badText[i] = 0xFF;
        yield return ("invalid UTF-8 in a string", badText);
        yield return ("unpaired surrogate", Text("""{"Schema":2,"Settings":{"Language":"\uD800"}}"""));
        yield return ("deep nesting", Text(new string('[', 5000)));
        yield return ("theme written as text", Text("""{"Schema":2,"Settings":{"Language":"zh","Theme":"Blue"},"Profiles":[]}"""));
        yield return ("number out of range", Text("""{"Schema":2,"Window":{"X":1e99,"Y":0,"Width":1,"Height":1}}"""));
        yield return ("schema zero", Text("""{"Schema":0}"""));
        yield return ("over 1 MB", Text("""{"Schema":2,"Settings":{"Language":"zh"}}""" + new string(' ', 1024 * 1024)));
    }

    private static IEnumerable<(string, Func<Task>)> Cases()
    {
        foreach (var (name, content) in Damage())
        {
            yield return ($"{name}: backup is used, damaged file is kept, saving works", async () =>
            {
                using var folder = new Folder();
                await folder.SeedAsync();
                await File.WriteAllBytesAsync(folder.Main, content);
                var store = folder.Store();
                var result = await store.LoadAsync("ru");
                Require(result is { Recovered: true, ReadOnly: false } && result.Data.Settings == Good.Settings &&
                    result.Data.Profiles.SequenceEqual(Good.Profiles), "backup not used");
                await SavesAgainAsync(folder, store);
                await store.SaveAsync(Good);
                Require(folder.Holds(content), "damaged bytes are gone after two saves");
            });
            yield return ($"{name}: both files damaged, defaults and main file kept", async () =>
            {
                using var folder = new Folder();
                await File.WriteAllBytesAsync(folder.Main, content);
                await File.WriteAllBytesAsync(folder.Backup, Text("{"));
                var store = folder.Store();
                var result = await store.LoadAsync("ru");
                Require(result is { Recovered: true, ReadOnly: false } && Defaults(result.Data), "defaults not used");
                await SavesAgainAsync(folder, store);
                await store.SaveAsync(Good);
                Require(folder.Holds(content), "damaged bytes are gone after two saves");
            });
        }

        yield return ("both files damaged: the damaged backup is kept too", async () =>
        {
            using var folder = new Folder();
            await File.WriteAllTextAsync(folder.Main, "main {");
            await File.WriteAllTextAsync(folder.Backup, "backup {");
            var store = folder.Store();
            await store.LoadAsync("ru");
            await store.SaveAsync(Good);
            await store.SaveAsync(Good);
            Require(folder.Holds(Text("backup {")), "damaged backup was overwritten");
        });
        yield return ("main file missing and backup damaged: the damaged backup is kept", async () =>
        {
            using var folder = new Folder();
            await File.WriteAllTextAsync(folder.Backup, "backup {");
            var store = folder.Store();
            var result = await store.LoadAsync("ru");
            Require(result is { Recovered: true, ReadOnly: false } && Defaults(result.Data), "defaults not used");
            await store.SaveAsync(Good);
            await store.SaveAsync(Good);
            Require(folder.Holds(Text("backup {")), "damaged backup was overwritten");
        });

        yield return ("null members give defaults", async () =>
        {
            foreach (string json in new[]
            {
                "{}", """{"Settings":null,"Profiles":null,"Window":null}""", """{"Settings":{}}""",
                """{"Settings":{"Language":null},"Profiles":[]}"""
            })
            {
                using var folder = new Folder();
                await File.WriteAllTextAsync(folder.Main, json);
                var result = await folder.Store().LoadAsync("ru");
                Require(result is { ReadOnly: false } && Defaults(result.Data), json);
                await SavesAgainAsync(folder, folder.Store());
            }
        });
        yield return ("null and incomplete profile items are dropped, valid ones stay", async () =>
        {
            using var folder = new Folder();
            string valid = System.Text.Json.JsonSerializer.Serialize(Kept);
            await File.WriteAllTextAsync(folder.Main,
                $$$"""{"Schema":2,"Profiles":[null,{},{"Id":"{{{Guid.NewGuid()}}}","Name":null,"ModelId":null},{{{valid}}},null]}""");
            var store = folder.Store();
            var result = await store.LoadAsync("ru");
            Require(!result.ReadOnly && result.Data.Profiles.SequenceEqual([Kept]), "valid profile lost or invalid kept");
            await store.SaveAsync(result.Data);
        });
        yield return ("unknown numeric theme falls back and keeps the rest", async () =>
        {
            foreach (int theme in new[] { -1, 3, 99 })
            {
                using var folder = new Folder();
                await File.WriteAllTextAsync(folder.Main,
                    $$$"""{"Schema":2,"Settings":{"Language":"zh","Theme":{{{theme}}}},"Profiles":[]}""");
                var result = await folder.Store().LoadAsync("ru");
                Require(result.Data.Settings is { Language: "zh", Theme: Theme.System }, $"theme {theme}");
            }
        });
        yield return ("absurd window placement does not lose settings or block saving", async () =>
        {
            foreach (var window in new Placement[] { new(int.MinValue, int.MaxValue, -1, 0), new(0, 0, int.MaxValue, int.MaxValue) })
            {
                using var folder = new Folder();
                var store = folder.Store();
                await store.SaveAsync(Good with { Window = window });
                var result = await folder.Store().LoadAsync("ru");
                Require(result.Data.Settings == Good.Settings && result.Data.Profiles.Length == 1, "settings lost");
                await store.SaveAsync(result.Data);
            }
        });
        yield return ("duplicate and oversized profile lists are bounded", async () =>
        {
            using var folder = new Folder();
            var many = Enumerable.Range(0, 200).Select(_ => Kept with { Id = Guid.NewGuid() }).ToArray();
            Profile[] stored = [Kept, Kept with { Name = "Copy" }, Kept with { Id = Guid.NewGuid(), Name = new('x', 65) }, .. many];
            await File.WriteAllTextAsync(folder.Main, System.Text.Json.JsonSerializer.Serialize(Good with { Profiles = stored }));
            var store = folder.Store();
            var profiles = (await store.LoadAsync("ru")).Data.Profiles;
            Require(profiles.Length == 128 && profiles.DistinctBy(p => p.Id).Count() == 128 &&
                profiles.All(LocalStore.Valid) && profiles[0] == Kept, $"{profiles.Length} profiles loaded");
            await store.SaveAsync(Good with { Profiles = profiles });
            var before = await File.ReadAllBytesAsync(folder.Main);
            try { await store.SaveAsync(Good with { Profiles = many }); throw new InvalidOperationException("200 profiles saved"); }
            catch (InvalidDataException) { }
            Require((await File.ReadAllBytesAsync(folder.Main)).SequenceEqual(before), "rejected save changed the file");
        });
        yield return ("exactly 1 MB still loads", async () =>
        {
            using var folder = new Folder();
            string json = """{"Schema":2,"Settings":{"Language":"zh"}}""";
            await File.WriteAllTextAsync(folder.Main, json + new string(' ', 1024 * 1024 - json.Length));
            var result = await folder.Store().LoadAsync("ru");
            Require(result is { Recovered: false, ReadOnly: false, Data.Settings.Language: "zh" }, "file at the limit rejected");
        });
        yield return ("leftover .tmp from a crash is ignored and does not block saving", async () =>
        {
            using var folder = new Folder();
            await File.WriteAllTextAsync(folder.Main + ".tmp", "{\"Sch");
            var first = await folder.Store().LoadAsync("ru");
            Require(first is { Recovered: false, ReadOnly: false } && Defaults(first.Data), "tmp alone affected loading");
            await SavesAgainAsync(folder, folder.Store());
            await File.WriteAllTextAsync(folder.Main + ".tmp", new string('x', 100_000));
            var store = folder.Store();
            Require((await store.LoadAsync("ru")).Data.Settings == Good.Settings, "tmp affected loading");
            await SavesAgainAsync(folder, store);
            Require(!File.Exists(folder.Main + ".tmp"), "tmp left behind after saving");
        });

        foreach (var (name, json) in new[]
        {
            ("same shape", """{"Schema":3,"Settings":{"Language":"zh"},"Profiles":[]}"""),
            ("newer profile", """{"Schema":2,"Profiles":[{"Schema":2}]}"""),
            ("changed settings type", """{"Schema":3,"Settings":"compact"}"""),
            ("changed profiles type", """{"Schema":3,"Profiles":{"sim.gm01":[]}}"""),
            ("changed theme type", """{"Schema":3,"Settings":{"Language":"zh","Theme":"Amoled"}}""")
        })
            yield return ($"future schema, {name}: never overwritten", async () =>
            {
                using var folder = new Folder();
                await File.WriteAllTextAsync(folder.Main, json);
                var store = folder.Store();
                var result = await store.LoadAsync("ru");
                bool refused = await SaveRefusedAsync(store);
                Require(result.ReadOnly && refused && await File.ReadAllTextAsync(folder.Main) == json,
                    $"ReadOnly={result.ReadOnly}, save refused={refused}");
            });

        yield return ("locked file: defaults, nothing overwritten, saving works after release and reload", async () =>
        {
            using var folder = new Folder();
            await folder.SeedAsync();
            var before = await File.ReadAllBytesAsync(folder.Main);
            var store = folder.Store();
            using (new FileStream(folder.Main, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var result = await store.LoadAsync("ru");
                Require(result is { ReadOnly: true, Recovered: true }, "locked file not reported");
                Require(await SaveRefusedAsync(store), "saved over a locked file");
            }
            Require((await File.ReadAllBytesAsync(folder.Main)).SequenceEqual(before), "locked file changed");
            var reloaded = await store.LoadAsync("ru");
            Require(reloaded is { ReadOnly: false } && reloaded.Data.Settings == Good.Settings, "reload after release");
            Require(!await SaveRefusedAsync(store), "LoadAsync reports writable but SaveAsync still refuses");
        });
        yield return ("read-only file: loads, refuses to save, saves once writable", async () =>
        {
            using var folder = new Folder();
            await folder.SeedAsync();
            var before = await File.ReadAllBytesAsync(folder.Main);
            File.SetAttributes(folder.Main, FileAttributes.ReadOnly);
            var store = folder.Store();
            Require((await store.LoadAsync("ru")).Data.Settings == Good.Settings, "read-only file not loaded");
            Require(await SaveRefusedAsync(store), "read-only file was replaced");
            Require((await File.ReadAllBytesAsync(folder.Main)).SequenceEqual(before), "read-only file changed");
            File.SetAttributes(folder.Main, FileAttributes.Normal);
            await SavesAgainAsync(folder, store);
        });
        yield return ("folder without write access: loads, refuses to save, saves once allowed", async () =>
        {
            if (!OperatingSystem.IsWindows()) return;
            using var folder = new Folder();
            await folder.SeedAsync();
            var info = new DirectoryInfo(folder.Root);
            using var identity = WindowsIdentity.GetCurrent();
            var deny = new FileSystemAccessRule(identity.User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
            var security = info.GetAccessControl();
            security.AddAccessRule(deny);
            info.SetAccessControl(security);
            var store = folder.Store();
            try
            {
                Require((await store.LoadAsync("ru")).Data.Settings == Good.Settings, "settings not loaded");
                Require(await SaveRefusedAsync(store), "saved without write access");
            }
            finally
            {
                security.RemoveAccessRule(deny);
                info.SetAccessControl(security);
            }
            await SavesAgainAsync(folder, store);
        });
        yield return ("a file in place of the folder or a folder in place of the file does not throw on load", async () =>
        {
            using var folder = new Folder();
            await File.WriteAllTextAsync(folder.Main, "x");
            var store = new LocalStore(folder.Main);
            Require(Defaults((await store.LoadAsync("ru")).Data) && await SaveRefusedAsync(store), "file as folder");
            using var other = new Folder();
            Directory.CreateDirectory(other.Main);
            store = other.Store();
            var result = await store.LoadAsync("ru");
            Require(result.ReadOnly && Defaults(result.Data) && await SaveRefusedAsync(store), "folder as file");
            Directory.Delete(other.Main);
        });
    }

    internal static async Task RunAsync(Action<bool, string> check)
    {
        var failed = new List<string>();
        foreach (var (name, run) in Cases())
        {
            try { await run(); }
            catch (Exception e)
            {
                failed.Add(name);
                Console.WriteLine($"FAIL: damaged settings: {name} -> {e.GetType().Name}: {e.Message.Split('\n')[0]}");
                continue;
            }
            check(true, "damaged settings: " + name);
        }
        if (failed.Count > 0) check(false, $"{failed.Count} damaged settings checks failed, first: {failed[0]}");
    }
}
