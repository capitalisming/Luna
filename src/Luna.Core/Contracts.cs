using System.Collections.Immutable;
using System.Globalization;

namespace Luna.Core;

public enum Connection { Disconnected, Discovering, Connecting, Connected, Reconnecting, Suspended, Unavailable, Faulted }
public enum Fault { None, LinkUnknown, LinkLost, Busy, Timeout, Read, Write, Unsupported, Invalid, Removed, Multiple, Storage, Denied, Restored, Uncertain, Wired, Changed }
public enum Support { Unknown, Unsupported, Supported }
public enum Transport { UsbHid, Simulation }
public enum Theme { System, Light, Dark }
public enum Scenario { Normal, Absent, LowBattery, FullBattery, Slow, Timeout, ReadError, WriteError, Unsupported, DropOnWrite, LinkLost }

public sealed record DeviceIdentity(ushort VendorId, ushort ProductId, string Manufacturer,
    string ProductName, string ModelId, string InstanceId, Transport Transport, int CollectionCount);
public sealed record DeviceCapabilities(Support Battery = Support.Unknown, Support DemoLevel = Support.Unknown);
public sealed record Reading(bool? Linked, DeviceCapabilities Capabilities, int? BatteryPercent = null, int? DemoLevel = null, Sound? Sound = null, Fault Issue = Fault.None);
public sealed record SetDemoLevel(int Value);
public sealed record DeviceState(Connection Status = Connection.Disconnected, DeviceIdentity? Identity = null,
    Reading? Confirmed = null, SetDemoLevel? Pending = null, Fault Error = Fault.None,
    DateTimeOffset? LastUpdatedAt = null, bool Stale = true, bool Saving = false, Sound? Endpoints = null);
public sealed class DeviceException(Fault fault) : Exception(fault.ToString())
{
    public Fault Fault { get; } = fault;
}

public interface IDeviceBackend
{
    Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token);
    Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token);
}

public interface IDeviceSession : IAsyncDisposable
{
    Task<Reading> ReadAsync(CancellationToken token);
    Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token);
}

public sealed record Preferences(string Language, Theme Theme = Theme.System, bool CloseToTray = true, bool Diagnostics = false,
    bool LowBattery = true, int Transparency = 60)
{
    /// <summary>0 is a solid window, 100 lets the most of the desktop through.</summary>
    public bool Fits() => Languages.Contains(Language) && Enum.IsDefined(Theme) && Transparency is >= 0 and <= 100;
    public static ImmutableArray<string> Languages { get; } = ["en", "ru", "zh"];
    /// <summary>The supported language of a culture, otherwise English.</summary>
    public static string LanguageOf(CultureInfo culture) =>
        Languages.Contains(culture.TwoLetterISOLanguageName) ? culture.TwoLetterISOLanguageName : "en";
}
public sealed record SavedCurve(Guid Id, string Name, Curve Curve, DateTimeOffset ModifiedAt);
public sealed record Profile(Guid Id, string Name, string ModelId, int DemoLevel, DateTimeOffset ModifiedAt, int Schema = 1);
