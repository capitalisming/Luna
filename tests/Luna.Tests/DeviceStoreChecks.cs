using System.Text;
using Luna.Core;
using static Cases;

// Settings of single devices and the step from the 0.3.0 file to schema 4, always in a temporary folder.
internal static class DeviceStoreChecks
{
    private sealed class Folder : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("luna-devices-");
        public string Main => Path.Combine(root.FullName, "luna.json");
        public LocalStore Store() => new(root.FullName);
        public void Dispose() => root.Delete(true);
    }

    // As 0.3.0 writes it, with every setting away from its default.
    private static readonly string Release = """
        {"Settings":{"Language":"zh","Theme":2,"CloseToTray":false,"Diagnostics":true,"LowBattery":false,"Transparency":25},
        "Profiles":[{"Id":"7d1c1c5e-4c53-4a4e-8a52-0c1b6c3a1f01","Name":"Night","ModelId":"sim.gm01","DemoLevel":30,"ModifiedAt":"2026-12-31T10:00:00+00:00","Schema":1}],
        "Window":{"X":10,"Y":20,"Width":900,"Height":600},"Schema":3,
        "Curves":[{"Id":"7d1c1c5e-4c53-4a4e-8a52-0c1b6c3a1f02","Name":"Бас 低音","Curve":{"Bands":[BANDS],"Preamp":-4.5},"ModifiedAt":"2027-01-01T10:00:00+06:00"}]}
        """.Replace("BANDS", string.Join(',', Enumerable.Range(0, 10).Select(i =>
            $$"""{"Shape":2,"Hertz":{{100 + i * 1000}},"Quality":1.25,"Gain":{{i - 5}}}""")));

    private static void Same(LocalData data)
    {
        Require(data.Settings == new Preferences("zh", Theme.Dark, false, true, false, 25), "settings: " + data.Settings);
        Require(data.Window == new Placement(10, 20, 900, 600) && data.Profiles.Single().Name == "Night", "window or profile");
        Require(data.Curves is [{ Name: "Бас 低音", Curve: { Preamp: -4.5, Bands: { Length: 10 } bands } }] &&
            bands[9] == new Filter(Shape.Peak, 9100, 1.25, 4), "curve");
    }

    internal static async Task RunAsync(Action<bool, string> check)
    {
        Task Case(string name, Func<Task> body) => Cases.RunAsync(check, "device store: " + name, body);

        await Case("a 0.3.0 file keeps every value, is copied once and migrates only once", async () =>
        {
            using var folder = new Folder();
            var original = Encoding.UTF8.GetBytes(Release);
            await File.WriteAllBytesAsync(folder.Main, original);
            var store = folder.Store();
            var loaded = await store.LoadAsync("en");
            Require(loaded is { Recovered: false, ReadOnly: false, Data: { Schema: 4, Devices.Length: 0, ActiveDevice: null } }, "load");
            Same(loaded.Data);
            Require((await File.ReadAllBytesAsync(folder.Main)).SequenceEqual(original), "loading changed the file");
            await store.SaveAsync(loaded.Data);
            for (int i = 0; i < 3; i++)
            {
                var again = folder.Store();
                var data = (await again.LoadAsync("en")).Data;
                Same(data);
                await again.SaveAsync(data);
            }
            Require((await File.ReadAllBytesAsync(folder.Main + ".v3")).SequenceEqual(original), "no untouched copy");
        });
        await Case("a copy interrupted half way is not taken for the original", async () =>
        {
            using var folder = new Folder();
            var original = Encoding.UTF8.GetBytes(Release);
            await File.WriteAllBytesAsync(folder.Main, original);
            await File.WriteAllBytesAsync(folder.Main + ".v3.tmp", original[..40]);
            await File.WriteAllTextAsync(folder.Main + ".tmp", "{\"Sch");
            var store = folder.Store();
            var data = (await store.LoadAsync("en")).Data;
            Same(data);
            await store.SaveAsync(data);
            Require((await File.ReadAllBytesAsync(folder.Main + ".v3")).SequenceEqual(original) &&
                !File.Exists(folder.Main + ".v3.tmp") && !File.Exists(folder.Main + ".tmp"), "copy");
        });
        await Case("a failed migration leaves the old file in place", async () =>
        {
            using var folder = new Folder();
            var original = Encoding.UTF8.GetBytes(Release);
            await File.WriteAllBytesAsync(folder.Main, original);
            Directory.CreateDirectory(folder.Main + ".v3.tmp"); // The copy cannot be written.
            var store = folder.Store();
            var data = (await store.LoadAsync("en")).Data;
            try { await store.SaveAsync(data); throw new InvalidOperationException("saved without a copy"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Require((await File.ReadAllBytesAsync(folder.Main)).SequenceEqual(original), "the old file was replaced");
            Directory.Delete(folder.Main + ".v3.tmp");
            await store.SaveAsync(data);
            Require((await File.ReadAllBytesAsync(folder.Main + ".v3")).SequenceEqual(original), "no copy on the second attempt");
        });
        await Case("settings of two units and the chosen one survive a restart", async () =>
        {
            using var folder = new Folder();
            DeviceSettings[] devices = [new("A", "model", "Дом 家", false), new("B", "model")];
            var store = folder.Store();
            await store.SaveAsync((await store.LoadAsync("en")).Data with { Devices = devices, ActiveDevice = "B" });
            var loaded = await folder.Store().LoadAsync("en");
            Require(loaded is { Recovered: false, Data.ActiveDevice: "B" } && loaded.Data.Devices!.SequenceEqual(devices), "changed");
        });
        await Case("a broken device entry costs only itself", async () =>
        {
            using var folder = new Folder();
            await File.WriteAllTextAsync(folder.Main, """
                {"Schema":4,"Settings":{"Language":"zh"},"Profiles":[],"Devices":[null,{},{"Key":"A","ModelId":"m","Name":"x"},
                {"Key":"A","ModelId":"m"},{"Key":5},{"Key":"B","ModelId":"m","Name":" "},{"Key":"C","ModelId":"m","LowBattery":"no"}]}
                """);
            var store = folder.Store();
            var loaded = await store.LoadAsync("en");
            Require(loaded is { Recovered: true, ReadOnly: false, Data.Settings.Language: "zh" } &&
                loaded.Data.Devices is [{ Key: "A", Name: "x" }], "loaded " + loaded.Data.Devices?.Length);
            await store.SaveAsync(loaded.Data);
            Require(File.Exists(folder.Main + ".damaged"), "the original is gone");
        });
        await Case("an invalid device entry is never written", async () =>
        {
            using var folder = new Folder();
            var store = folder.Store();
            var data = (await store.LoadAsync("en")).Data;
            foreach (var bad in new DeviceSettings[] { new("", "m"), new("A", ""), new("A", "m", ""), new("A", "m", "a\nb"), new("A", "m", new('x', 65)) })
                try { await store.SaveAsync(data with { Devices = [bad] }); throw new InvalidOperationException("saved " + bad); }
                catch (InvalidDataException) { }
            Require(!File.Exists(folder.Main), "file written");
        });
    }
}
