using System.Text.Json;

namespace Luna.Core;

public sealed record Placement(int X, int Y, int Width, int Height);
/// <summary>What the user set for one unit, found again by its StableKey. A null alert follows the general setting.</summary>
public sealed record DeviceSettings(string Key, string ModelId, string? Name = null, bool? LowBattery = null);
public sealed record LocalData(Preferences Settings, Profile[] Profiles, Placement? Window = null, int Schema = LocalStore.Schema,
    SavedCurve[]? Curves = null, DeviceSettings[]? Devices = null, string? ActiveDevice = null);
public sealed record LoadResult(LocalData Data, bool Recovered, bool ReadOnly);

public sealed class LocalStore(string directory)
{
    internal const int Schema = 4;
    public const int Limit = 128;
    private readonly string file = Path.Combine(directory, "luna.json");
    private readonly SemaphoreSlim gate = new(1);
    private bool readOnly;
    private readonly HashSet<string> damaged = [];
    private (string Path, int Schema)? older;

    public async Task<LoadResult> LoadAsync(string language)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var defaults = new LocalData(new(language), []);
            readOnly = false;
            damaged.Clear();
            older = null;
            // What could be read so far. The backup fills the gaps.
            LocalData? partial = null;
            foreach (string path in new[] { file, file + ".bak" })
            {
                try
                {
                    await using var input = File.OpenRead(path);
                    if (input.Length > 1024 * 1024) throw new JsonException();
                    using var json = await JsonDocument.ParseAsync(input).ConfigureAwait(false);
                    // A newer version may store other types. Recognize its file before reading the rest.
                    if (Newer(json.RootElement)) return new(Finish(partial), true, readOnly = true);
                    var (data, complete) = Read(json.RootElement);
                    if (data.Schema < Schema) older ??= (path, data.Schema);
                    // Saving would drop what could not be read. Keep the original next to it.
                    if (!complete) damaged.Add(path);
                    partial = partial == null ? data : Fill(partial, data);
                    if (complete) return new(Finish(partial), damaged.Count > 0 || path != file, false);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException) { damaged.Add(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return new(Finish(partial), true, readOnly = true);
                }
            }
            return new(Finish(partial), damaged.Count > 0, false);

            LocalData Finish(LocalData? data) => data == null ? defaults : data with
            {
                Settings = data.Settings is not { } settings ? defaults.Settings : settings with
                {
                    Language = Preferences.Languages.Contains(settings.Language) ? settings.Language : language,
                    Theme = Enum.IsDefined(settings.Theme) ? settings.Theme : Theme.System,
                    Transparency = settings.Transparency is >= 0 and <= 100 ? settings.Transparency : defaults.Settings.Transparency
                },
                Schema = Schema
            };
        }
        finally { gate.Release(); }
    }

    private static bool Newer(JsonElement root)
    {
        static bool Above(JsonElement owner, int known) => owner.ValueKind == JsonValueKind.Object &&
            owner.TryGetProperty("Schema", out var schema) && schema.ValueKind == JsonValueKind.Number && schema.GetDouble() > known;
        return Above(root, Schema) || root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Profiles", out var profiles) &&
            profiles.ValueKind == JsonValueKind.Array && profiles.EnumerateArray().Any(p => Above(p, 1));
    }

    // Reads every member on its own, so that a broken one does not hide the others. Settings are null if they are
    // missing or broken.
    private static (LocalData Data, bool Complete) Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
        int schema = root.TryGetProperty("Schema", out var number) ? number.Deserialize<int>() : Schema;
        if (schema < 1) throw new JsonException();
        bool complete = true;
        T? Part<T>(JsonElement value) where T : class
        {
            try { return value.Deserialize<T>(); }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                complete = false;
                return null;
            }
        }
        T? Member<T>(string name) where T : class => root.TryGetProperty(name, out var value) ? Part<T>(value) : null;
        T[] List<T>(string name, Func<T?, bool> valid, Func<T, object> key) where T : class
        {
            if (!root.TryGetProperty(name, out var list) || list.ValueKind == JsonValueKind.Null) return [];
            if (list.ValueKind != JsonValueKind.Array)
            {
                complete = false;
                return [];
            }
            T[] items = [.. list.EnumerateArray().Select(Part<T>).Where(valid).Select(x => x!).DistinctBy(key).Take(Limit)];
            if (items.Length < list.GetArrayLength()) complete = false;
            return items;
        }
        var data = new LocalData(Member<Preferences>("Settings")!, List<Profile>("Profiles", Valid, x => x.Id),
            schema == 1 ? null : Member<Placement>("Window"), schema, List<SavedCurve>("Curves", Valid, x => x.Id),
            List<DeviceSettings>("Devices", Valid, x => x.Key), Member<string>("ActiveDevice") is { Length: <= 80 } active ? active : null);
        return (data, complete);
    }

    // What the damaged file still holds wins. An item deleted just before can come back, which is better than losing one.
    private static LocalData Fill(LocalData data, LocalData backup)
    {
        static T[] Join<T>(T[]? first, T[]? second, Func<T, object> key) =>
            [.. (first ?? []).Concat(second ?? []).DistinctBy(key).Take(Limit)];
        return data with
        {
            Settings = data.Settings ?? backup.Settings,
            Window = data.Window ?? backup.Window,
            ActiveDevice = data.ActiveDevice ?? backup.ActiveDevice,
            Profiles = Join(data.Profiles, backup.Profiles, x => x.Id),
            Curves = Join(data.Curves, backup.Curves, x => x.Id),
            Devices = Join(data.Devices, backup.Devices, x => x.Key)
        };
    }

    public static bool Valid(Profile? profile) => profile is { Schema: 1, DemoLevel: >= 0 and <= 100,
        Name.Length: > 0 and <= 64, ModelId.Length: > 0 and <= 80 }
        && profile.Id != Guid.Empty && !string.IsNullOrWhiteSpace(profile.Name) && !profile.Name.Any(char.IsControl);

    public static bool Valid(SavedCurve? curve) => curve is { Name.Length: <= 64, Curve: { } value }
        && curve.Id != Guid.Empty && !string.IsNullOrWhiteSpace(curve.Name) && !curve.Name.Any(char.IsControl) && value.Fits();

    public static bool Valid(DeviceSettings? device) => device is { Key.Length: > 0 and <= 80, ModelId.Length: > 0 and <= 80 }
        && (device.Name == null || device.Name.Length <= 64 && !string.IsNullOrWhiteSpace(device.Name) && !device.Name.Any(char.IsControl));

    public async Task SaveAsync(LocalData data)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        var temp = file + ".tmp";
        try
        {
            if (readOnly) throw new IOException("Read-only settings");
            if (data.Schema != Schema || data.Profiles.Length > Limit || !data.Profiles.All(Valid) ||
                data.Curves is { } curves && (curves.Length > Limit || !curves.All(Valid)) ||
                data.Devices is { } devices && (devices.Length > Limit || !devices.All(Valid)) || !data.Settings.Fits())
                throw new InvalidDataException();
            Directory.CreateDirectory(directory);
            await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(output, data).ConfigureAwait(false);
                await output.FlushAsync().ConfigureAwait(false);
            }
            // An older Luna cannot read the new schema. Leave it its own file.
            if (older is { } old)
            {
                // The new file has to be readable before the old one goes.
                await using (var check = File.OpenRead(temp))
                    _ = await JsonSerializer.DeserializeAsync<LocalData>(check).ConfigureAwait(false) ?? throw new InvalidDataException();
                string copy = $"{file}.v{old.Schema}";
                if (!File.Exists(copy))
                {
                    // Never leaves half a copy under the final name, which a later start would trust.
                    File.Copy(old.Path, copy + ".tmp", true);
                    File.Move(copy + ".tmp", copy);
                }
            }
            older = null;
            foreach (string path in damaged) File.Move(path, path + ".damaged", true);
            damaged.Clear();
            if (File.Exists(file)) File.Replace(temp, file, file + ".bak", true);
            else File.Move(temp, file);
        }
        finally { gate.Release(); }
    }
}
