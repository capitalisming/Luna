using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Luna.Core;

namespace Luna.App;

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
    Task SwitchModeAsync();
    Task RefreshAsync();
    /// <summary>Another program changed the EQ since it was last shown. A curve write replaces it only after Apply.</summary>
    bool CurveChanged { get; }
    Task VerifyCurveAsync();
    Task SubmitAsync(Change change);
    Task<Curve?> ImportCurveAsync();
    Task ExportCurveAsync(Curve curve);
    Task SimulateAsync(Scenario scenario);
    Task ApplyAsync(int level);
    Task SaveProfileAsync(string name, int level);
    Task DeleteProfileAsync(Guid id);
    Task ConfigureAsync(Preferences settings);
    Task ExportAsync();
}
