using System.Text.Json;
using System.Text.Json.Serialization;

namespace Luna.Core;

public sealed record Placement(int X, int Y, int Width, int Height);
/// <summary>What the user set for one unit, found again by its StableKey. A null alert follows the general setting.</summary>
public sealed record DeviceSettings(string Key, string ModelId, string? Name = null, bool? LowBattery = null);
public sealed record LocalData(Preferences Settings, Profile[] Profiles, Placement? Window = null, int Schema = LocalStore.Schema,
    [property: JsonConverter(typeof(TolerantList<SavedCurve>))] SavedCurve[]? Curves = null,
    [property: JsonConverter(typeof(TolerantList<DeviceSettings>))] DeviceSettings[]? Devices = null, string? ActiveDevice = null);

/// <summary>Reads items one by one. A broken one becomes null instead of failing the whole file.</summary>
internal sealed class TolerantList<T> : JsonConverter<T[]> where T : class
{
    public override T[] Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using var json = JsonDocument.ParseValue(ref reader);
        if (json.RootElement.ValueKind != JsonValueKind.Array) return [null!];
        return [.. json.RootElement.EnumerateArray().Select(item =>
        {
            try { return item.Deserialize<T>(options)!; }
            catch (JsonException) { return null!; }
        })];
    }

    public override void Write(Utf8JsonWriter writer, T[] value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}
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
            foreach (string path in new[] { file, file + ".bak" })
            {
                try
                {
                    await using var input = File.OpenRead(path);
                    if (input.Length > 1024 * 1024) throw new JsonException();
                    using var json = await JsonDocument.ParseAsync(input).ConfigureAwait(false);
                    // A newer version may store other types. Recognize its file before reading the rest.
                    if (json.RootElement is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("Schema", out var schema) &&
                        schema.ValueKind == JsonValueKind.Number && schema.GetDouble() > Schema)
                        return new(defaults, true, readOnly = true);
                    var data = json.Deserialize<LocalData>() ?? throw new JsonException();
                    if (data.Profiles?.Any(x => x?.Schema > 1) == true)
                        return new(defaults, true, readOnly = true);
                    if (data.Schema < 1) throw new JsonException();
                    if (data.Schema < Schema) older = (path, data.Schema);
                    var curves = (data.Curves ?? []).Where(Valid).DistinctBy(x => x.Id).Take(Limit).ToArray();
                    // Saving would drop what could not be read. Keep the original next to it.
                    var devices = (data.Devices ?? []).Where(Valid).DistinctBy(x => x.Key).Take(Limit).ToArray();
                    if (curves.Length < (data.Curves?.Length ?? 0) || devices.Length < (data.Devices?.Length ?? 0)) damaged.Add(path);
                    var settings = data.Settings ?? defaults.Settings;
                    var profiles = (data.Profiles ?? []).Where(Valid).DistinctBy(x => x.Id).Take(Limit).ToArray();
                    return new(new(settings with
                    {
                        Language = Preferences.Languages.Contains(settings.Language) ? settings.Language : language,
                        Theme = Enum.IsDefined(settings.Theme) ? settings.Theme : Theme.System,
                        Transparency = settings.Transparency is >= 0 and <= 100 ? settings.Transparency : defaults.Settings.Transparency
                    }, profiles, data.Schema == 1 ? null : data.Window, Curves: curves, Devices: devices,
                        ActiveDevice: data.ActiveDevice is { Length: <= 80 } active ? active : null), damaged.Count > 0 || path != file, false);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { continue; }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException) { damaged.Add(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return new(defaults, true, readOnly = true);
                }
            }
            return new(defaults, damaged.Count > 0, false);
        }
        finally { gate.Release(); }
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
