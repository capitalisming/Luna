using System.Collections.Immutable;
using System.Globalization;

namespace Luna.Core;

public enum Connection { Disconnected, Discovering, Connecting, Connected, Reconnecting, Suspended, Unavailable, Faulted }
public enum Fault { None, LinkUnknown, LinkLost, Busy, Timeout, Read, Write, Unsupported, Invalid, Removed, Multiple, Storage, Denied, Restored, Uncertain, Wired, Changed }
/// <summary>Supported is readable, and writable if the feature has a command at all. Restricted means readable, but
/// writes are not verified for this firmware. Unavailable means that the device did not answer this time.</summary>
public enum Support { Unknown, Unsupported, Supported, ReadOnly, Restricted, Unavailable }
public enum Transport { UsbHid, Simulation, Bluetooth, BluetoothLe }
public enum Theme { System, Light, Dark }
public enum Scenario { Normal, Absent, LowBattery, FullBattery, Slow, Timeout, ReadError, WriteError, Unsupported, DropOnWrite, LinkLost }

public sealed record DeviceIdentity(ushort VendorId, ushort ProductId, string Manufacturer,
    string ProductName, string ModelId, string InstanceId, Transport Transport, int CollectionCount)
{
    /// <summary>Recognizes this unit after a restart, for its own settings. An opaque digest, null if Windows offers
    /// nothing suitable. It can depend on the USB port, so it never decides where a command goes.</summary>
    public string? StableKey { get; init; }
}
public sealed record DeviceCapabilities(Support Battery = Support.Unknown, Support DemoLevel = Support.Unknown,
    Support Equalizer = Support.Unknown, Support NoiseReduction = Support.Unknown, Support Indicator = Support.Unknown,
    Support Prompts = Support.Unknown, Support Gain = Support.Unknown)
{
    /// <summary>What a reading shows. The adapter decides whether this firmware may be written to.</summary>
    public static DeviceCapabilities Of(Sound sound, bool writable, Support battery = Support.Supported)
    {
        Support For(object? value) => value == null ? Support.Unavailable : writable ? Support.Supported : Support.Restricted;
        return new(battery, Equalizer: For(sound.Eq), NoiseReduction: For(sound.Enc), Indicator: For(sound.Led),
            Prompts: For(sound.Prompts), Gain: For(sound.Gain));
    }
}
public sealed record Reading(bool? Linked, DeviceCapabilities Capabilities, int? BatteryPercent = null, int? DemoLevel = null, Sound? Sound = null, Fault Issue = Fault.None);
public sealed record SetDemoLevel(int Value);
public sealed record DeviceState(Connection Status = Connection.Disconnected, DeviceIdentity? Identity = null,
    Reading? Confirmed = null, SetDemoLevel? Pending = null, Fault Error = Fault.None,
    DateTimeOffset? LastUpdatedAt = null, bool Stale = true, bool Saving = false, Sound? Endpoints = null,
    DeviceSessionId Session = default)
{
    /// <summary>The open connection, null without one.</summary>
    public DeviceTarget? Target => Identity != null && Session != default ? new(Identity.InstanceId, Session) : null;
}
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
