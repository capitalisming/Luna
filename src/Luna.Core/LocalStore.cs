using System.Text.Json;

namespace Luna.Core;

public sealed record Placement(int X, int Y, int Width, int Height);
public sealed record LocalData(Preferences Settings, Profile[] Profiles, Placement? Window = null, int Schema = 2);
public sealed record LoadResult(LocalData Data, bool Recovered, bool ReadOnly);

public sealed class LocalStore(string directory)
{
    private readonly string file = Path.Combine(directory, "luna.json");
    private readonly SemaphoreSlim gate = new(1);
    private bool readOnly;
    private bool damaged;

    public async Task<LoadResult> LoadAsync(string language)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var defaults = new LocalData(new(language), []);
            foreach (string path in new[] { file, file + ".bak" })
            {
                try
                {
                    await using var input = File.OpenRead(path);
                    if (input.Length > 1024 * 1024) throw new JsonException();
                    var data = await JsonSerializer.DeserializeAsync<LocalData>(input).ConfigureAwait(false)
                        ?? throw new JsonException();
                    if (data.Schema > 2 || data.Profiles?.Any(x => x?.Schema > 1) == true)
                        return new(defaults, true, readOnly = true);
                    if (data.Schema < 1) throw new JsonException();
                    var settings = data.Settings ?? defaults.Settings;
                    var profiles = (data.Profiles ?? []).Where(Valid).DistinctBy(x => x.Id).Take(128).ToArray();
                    return new(new(settings with
                    {
                        Language = Preferences.Languages.Contains(settings.Language) ? settings.Language : language,
                        Theme = Enum.IsDefined(settings.Theme) ? settings.Theme : Theme.System
                    }, profiles, data.Schema == 1 ? null : data.Window), damaged || path != file, false);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { continue; }
                catch (JsonException) { damaged = true; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return new(defaults, true, readOnly = true);
                }
            }
            return new(defaults, damaged, false);
        }
        finally { gate.Release(); }
    }

    public static bool Valid(Profile? profile) => profile is { Schema: 1, DemoLevel: >= 0 and <= 100,
        Name.Length: > 0 and <= 64, ModelId.Length: > 0 and <= 80 }
        && profile.Id != Guid.Empty && !string.IsNullOrWhiteSpace(profile.Name) && !profile.Name.Any(char.IsControl);

    public async Task SaveAsync(LocalData data)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        var temp = file + ".tmp";
        try
        {
            if (readOnly) throw new IOException("Read-only settings");
            if (data.Schema != 2 || data.Profiles.Length > 128 || !data.Profiles.All(Valid) ||
                !Preferences.Languages.Contains(data.Settings.Language) || !Enum.IsDefined(data.Settings.Theme))
                throw new InvalidDataException();
            Directory.CreateDirectory(directory);
            await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(output, data).ConfigureAwait(false);
                await output.FlushAsync().ConfigureAwait(false);
            }
            if (File.Exists(file))
                File.Replace(temp, file, file + (damaged ? ".damaged" : ".bak"), true);
            else File.Move(temp, file);
            damaged = false;
        }
        finally { gate.Release(); }
    }
}
