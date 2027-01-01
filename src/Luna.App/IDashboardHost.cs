using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Luna.Core;

namespace Luna.App;

/// <summary>A curve from a file, and the lines of the file that a ten-band curve cannot hold.</summary>
public sealed record ImportedCurve(string Name, Curve Curve, IReadOnlyList<string> Skipped);

public interface IDashboardHost
{
    DeviceState State { get; }
    bool IsSimulator { get; }
    Scenario Scenario { get; }
    Preferences Settings { get; }
    bool Dark { get; }
    IReadOnlyList<Profile> Profiles { get; }
    bool StorageError { get; }
    event Action Changed;
    Task RefreshAsync();
    /// <summary>Another program changed the EQ since it was last shown. A curve write replaces it only after Apply.</summary>
    bool CurveChanged { get; }
    Task VerifyCurveAsync();
    Task SubmitAsync(Change change);
    /// <summary>The user's own EQ profiles. They need no headset.</summary>
    IReadOnlyList<SavedCurve> Curves { get; }
    Task SaveCurveAsync(string name, Curve curve);
    Task RenameCurveAsync(Guid id, string name);
    Task DeleteCurveAsync(Guid id);
    Task<ImportedCurve?> ImportCurveAsync();
    Task ExportCurveAsync(Curve curve);
    Task SimulateAsync(Scenario scenario);
    Task ApplyAsync(int level);
    Task SaveProfileAsync(string name, int level);
    Task DeleteProfileAsync(Guid id);
    Task ConfigureAsync(Preferences settings);
    Task ExportAsync();
}
