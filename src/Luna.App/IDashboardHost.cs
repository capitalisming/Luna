using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Luna.Core;
using Luna.Devices.Inspection;

namespace Luna.App;

/// <summary>A curve from a file, and the lines of the file that a ten-band curve cannot hold.</summary>
public sealed record ImportedCurve(string Name, Curve Curve, IReadOnlyList<string> Skipped);

/// <summary>An attached device for the device list. Name is the user's own name or the product name.</summary>
public sealed record DeviceEntry(string InstanceId, string Name, DeviceModel Model, DeviceState State, bool Active, DeviceSettings? Settings)
{
    /// <summary>Another attached device has the same StableKey, so settings cannot be saved for either of them.</summary>
    public bool KeyShared { get; init; }
}

public interface IDashboardHost
{
    /// <summary>The active device, or the search for one.</summary>
    DeviceState State { get; }
    IReadOnlyList<DeviceEntry> Devices { get; }
    /// <summary>A change in progress stays with the device it was made for.</summary>
    Task SelectDeviceAsync(string instanceId);
    /// <summary>Saves the user's settings of one device. Throws Fault.Unsupported if Windows cannot recognize the unit again.</summary>
    Task ConfigureDeviceAsync(string instanceId, string? name, bool? lowBattery);
    /// <summary>Devices that Luna does not support. Passive, and empty without an inspector.</summary>
    Task<IReadOnlyList<UnknownDevice>> InspectAsync();
    /// <summary>Makes a report about one device on request. Null in the simulator.</summary>
    IDiagnosticInspector? Diagnostics { get; }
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
    /// <summary>Set Change.Target from the State that the change was made from. Without it the change is refused.</summary>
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
