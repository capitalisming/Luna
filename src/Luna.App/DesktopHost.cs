using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Luna.Core;
using Luna.Devices.Inspection;
using Luna.Devices.Moondrop;
using Luna.Simulator;
using Microsoft.Win32;

namespace Luna.App;

internal sealed class DesktopHost : IDashboardHost
{
    private readonly LocalStore store;
    private readonly LocalLog log;
    private readonly SimulatedDevice? simulator;
    private readonly Window window;
    private readonly DeviceManager manager;
    private readonly DeviceRegistry registry;
    private readonly DispatcherTimer monitor = new(DispatcherPriority.Background);
    private int retries, early;
    private DeviceState? lastLogged;
    private readonly Dictionary<string, Seat> seats = [];
    private readonly Seat nobody = new();

    /// <summary>What the host remembers about one device. Work that awaits keeps its seat, also if the user picks another device.</summary>
    private sealed class Seat
    {
        public ManagedDevice? Device;
        public bool Writing, CurveChanged;
        public Task Checking = Task.CompletedTask;
        public Curve? Shown;
        public long Verified;
        public DeviceState State => Device?.State ?? new();
        // Sleep or a search can replace the state of a device that is not active.
        private DeviceState? failure;
        public bool FailedWrite
        {
            get => failure != null && ReferenceEquals(failure, State);
            set => failure = value ? State : null;
        }
        public bool Fresh => Verified != 0 && Environment.TickCount64 - Verified <= 5000;
    }

    private Seat Current
    {
        get
        {
            if (manager.Active is not { } device) return nobody;
            if (!seats.TryGetValue(device.InstanceId, out var seat)) seats[device.InstanceId] = seat = new();
            // The same receiver can come back as a new object.
            if (!seat.Writing && seat.Device != device)
            {
                // Another unit in the same port starts anew. Its curve says nothing about other programs.
                if (seat.Device is { } old && old.Identity.StableKey != device.Identity.StableKey) seats[device.InstanceId] = seat = new();
                seat.Device = device;
            }
            return seat;
        }
    }

    private LocalData data;
    private bool closing, suspended;
    public event Action? Changed;
    public event Action? StatusChanged;
    public bool StorageError { get; private set; }
    public bool CurveChanged => Current.CurveChanged;
    public Preferences Settings => data.Settings;
    public Placement? Placement => data.Window;
    public DeviceState State => manager.State;
    public bool IsSimulator => simulator != null;
    public bool Dark { get; private set; }
    public Scenario Scenario => simulator?.Scenario ?? Scenario.Normal;
    public IReadOnlyList<Profile> Profiles => IsSimulator
        ? data.Profiles.Where(p => p.ModelId == SimulatedDevice.Identity.ModelId).ToArray() : [];

    public DesktopHost(Window window, LocalStore store, LoadResult result, LocalLog log, DeviceRegistry registry)
    {
        this.window = window;
        this.store = store;
        this.log = log;
        data = result.Data;
        StorageError = result.Recovered;
        this.registry = registry;
        simulator = registry.Adapters.Select(a => a.Backend).OfType<SimulatedDevice>().FirstOrDefault();
        manager = new DeviceManager(registry) { Preferred = data.ActiveDevice };
        manager.Changed += OnState;
        manager.Unexpected += OnUnexpected;
        monitor.Tick += MonitorTick;
        UpdateAppearance();
    }

    private async void MonitorTick(object? sender, EventArgs e)
    {
        monitor.Stop();
        var seat = Current;
        if (IsSimulator || closing || suspended || seat.Writing) return;
        if (State.Status == Connection.Connected) { early++; await CheckAsync(seat); }
        else { retries++; await ScanAsync(); }
    }

    // The controller ignores a second check. Keep the task that a submit has to wait for.
    private static Task CheckAsync(Seat seat) => seat.Checking = seat.Checking.IsCompleted
        ? seat.Device?.CheckAsync() ?? Task.CompletedTask : seat.Checking;

    /// <summary>Other programs can change the EQ at any time. The headset cannot lock it, so read it right before use.</summary>
    public async Task VerifyCurveAsync()
    {
        var seat = Current;
        if (IsSimulator || closing || suspended || seat.Writing) return;
        monitor.Stop();
        await IdleAsync(seat);
        if (!seat.Fresh && seat.State.Confirmed?.Sound?.Eq != null) await (seat.Checking = ReadCurveAsync(seat));
        Notify();
        Schedule();
    }

    // Whoever waited for the same check may have started the next one.
    private static async Task IdleAsync(Seat seat)
    {
        while (!seat.Checking.IsCompleted) await seat.Checking;
    }

    private static async Task ReadCurveAsync(Seat seat)
    {
        if (seat.Device is not { } device) return;
        await device.CheckAsync(true);
        // Only another program can set a curve that Luna cannot show.
        if (seat.Shown != null && seat.State is { Status: Connection.Connected, Confirmed.Sound: { Eq: null } }) seat.CurveChanged = true;
        Track(seat);
    }

    // Compares the EQ with the curve the user saw last.
    private static void Compare(Seat seat)
    {
        if (seat.State is not { Status: Connection.Connected, Confirmed.Sound.Eq: { } curve }) return;
        if (seat.Shown != null && curve != seat.Shown) seat.CurveChanged = true;
        seat.Shown = curve;
    }

    // Call after the EQ itself was read or written.
    private static void Track(Seat seat)
    {
        Compare(seat);
        seat.Verified = seat.State is { Status: Connection.Connected, Confirmed.Sound.Eq: not null } ? Environment.TickCount64 : 0;
    }

    private static void Forget(Seat seat)
    {
        seat.Shown = null;
        seat.Verified = 0;
        seat.CurveChanged = false;
    }

    private void Schedule()
    {
        monitor.Stop();
        var seat = Current;
        if (State.Status != Connection.Connected) early = 0;
        if (IsSimulator || closing || suspended || seat.Writing) return;
        if (State.Status == Connection.Connected)
        {
            retries = 0;
            bool missing = State.Confirmed?.Sound is { Firmware: null } or { Eq: null } or { Enc: null } or { Led: null }
                or { Prompts: null } or { Gain: null };
            monitor.Interval = TimeSpan.FromSeconds(missing && early < 3 ? 2 : window.IsVisible ? 8 : 25);
        }
        else if (State.Error is Fault.LinkLost or Fault.Busy or Fault.Timeout or Fault.Read or Fault.Removed || (State.Error == Fault.Wired && State.Identity?.CollectionCount > 1) || (State.Error == Fault.Invalid && !seat.FailedWrite) ||
            (State.Status == Connection.Disconnected && retries < 3))
            monitor.Interval = TimeSpan.FromSeconds(retries < 4 ? 3 : 15);
        else return;
        monitor.Start();
    }

    /// <summary>Any USB device can raise this. A check detects removal without dropping a live session.</summary>
    public async Task DevicesChangedAsync()
    {
        if (IsSimulator || closing || suspended) return;
        var seat = Current;
        // A write verifies the receiver itself. Interrupting it would hide its result.
        // The user has to see how a failed change ended. Only an explicit refresh clears it.
        if (!seat.Writing && !seat.FailedWrite)
        {
            if (State.Status != Connection.Connected)
            {
                await RescanAsync();
                return;
            }
            monitor.Stop();
            await CheckAsync(seat);
            // A lost receiver stays visible as such until the next search.
            if (closing || suspended || seat.State.Status != Connection.Connected) return;
        }
        // Other devices may have come or gone. The active one is left alone.
        await manager.RefreshAsync(false);
    }

    public async Task SubmitAsync(Change change)
    {
        var seat = Current;
        if (IsSimulator || seat.Writing || suspended || closing || seat.Device is not { } device)
            throw new DeviceException(Fault.Busy);
        // Another device can hold the same settings, so equal values do not show which one was meant.
        if (change.Target?.InstanceId != device.InstanceId)
            throw new DeviceException(Fault.Invalid);
        monitor.Stop();
        seat.Writing = true;
        bool sent = false;
        var ended = Fault.None;
        try
        {
            // A link check in progress would reject the change as busy.
            await IdleAsync(seat);
            if (change is SetCurve && !seat.Fresh) await (seat.Checking = ReadCurveAsync(seat));
            if (change is SetCurve && seat.State.Confirmed?.Sound is { } found && found.Eq != change.Expected.Eq)
                throw new DeviceException(Fault.Changed);
            // The check may have published newer readings, such as the Windows volume.
            if (seat.State.Confirmed?.Sound is { } now && SameSetting(change, now)) change = change with { Expected = now };
            sent = seat.State.Status == Connection.Connected;
            await device.SubmitAsync(change);
            ended = seat.State.Error;
        }
        catch (DeviceException e) { ended = e.Fault; throw; }
        catch (OperationCanceledException) { sent = false; throw; }
        finally
        {
            seat.Writing = false;
            // Luna may have written this curve, completely or not. Do not blame another program for it.
            // Any other fault means that nothing was sent, so a change found later is not Luna's.
            if (sent && change is SetCurve && ended is (Fault.None or Fault.Restored or Fault.Uncertain or Fault.Removed))
            {
                Forget(seat);
                Track(seat);
            }
            seat.FailedWrite = seat.State.Error is Fault.Uncertain or Fault.Restored or Fault.Invalid;
            Notify();
            Schedule();
            // Sleep cancels a write. Resume may have arrived while it was still finishing.
            if (!suspended && seat.State.Status == Connection.Suspended) _ = RescanAsync();
        }
    }

    private static bool SameSetting(Change change, Sound now)
    {
        var expected = change.Expected;
        return expected.Firmware == now.Firmware && change switch
        {
            SetCurve => expected.Eq == now.Eq,
            SetEnc => expected.Enc == now.Enc,
            SetLed => expected.Led == now.Led,
            SetVoice => expected.Prompts == now.Prompts,
            SetGain => expected.Gain == now.Gain,
            _ => false
        };
    }

    public async Task<ImportedCurve?> ImportCurveAsync()
    {
        var dialog = new OpenFileDialog { Filter = "Luna EQ, Equalizer APO|*.json;*.txt" };
        if (dialog.ShowDialog(window) != true) return null;
        if (new FileInfo(dialog.FileName).Length > 65536) throw new DeviceException(Fault.Invalid);
        return ReadCurve(dialog.FileName, await File.ReadAllTextAsync(dialog.FileName));
    }

    internal static ImportedCurve ReadCurve(string fileName, string text)
    {
        string name = Cut(Path.GetFileNameWithoutExtension(fileName).Trim(), 64).TrimEnd();
        if (Path.GetExtension(fileName).Equals(".json", StringComparison.OrdinalIgnoreCase))
            return new(name, SoundProfiles.Import(text), []);
        if (!Path.GetExtension(fileName).Equals(".txt", StringComparison.OrdinalIgnoreCase)) throw new DeviceException(Fault.Invalid);
        var result = EqualizerApo.Parse(text);
        // The headset stores steps of 1/256. Use them right away, or the readback would look like another curve.
        return new(name, SoundProfiles.Normalize(result.Curve ?? throw new DeviceException(Fault.Invalid)),
            result.More > 0 ? [.. result.Skipped, $"… +{result.More}"] : result.Skipped);
    }

    // Never leaves half of a character that takes two.
    private static string Cut(string text, int length) =>
        text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    internal static string WriteCurve(string fileName, Curve curve)
    {
        if (Path.GetExtension(fileName).Equals(".txt", StringComparison.OrdinalIgnoreCase)) return EqualizerApo.Format(curve);
        return SoundProfiles.Export(Cut(Path.GetFileNameWithoutExtension(fileName), 80), curve);
    }

    /// <summary>The user may have named the device with characters that a file name cannot have.</summary>
    internal static string EqFileName(string device) =>
        (string.Concat(device.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + " EQ").Trim();

    public async Task ExportCurveAsync(Curve curve)
    {
        var dialog = new SaveFileDialog { FileName = EqFileName(manager.Active is { } device ? NameOf(device) : ""), DefaultExt = ".json", Filter = "Luna EQ|*.json|Equalizer APO|*.txt" };
        if (dialog.ShowDialog(window) != true) return;
        await File.WriteAllTextAsync(dialog.FileName, WriteCurve(dialog.FileName, curve));
    }

    public event Action? AppearanceChanged;

    public void UpdateAppearance()
    {
        log.Verbose = Settings.Diagnostics;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(Settings.Language switch { "ru" => "ru-RU", "zh" => "zh-CN", _ => "en-US" });
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture;
        Dark = SystemParameters.HighContrast ? SystemColors.WindowColor.R < 128 :
            Settings.Theme == Theme.Dark || (Settings.Theme == Theme.System && !Personalization("AppsUseLightTheme"));
#pragma warning disable WPF0001
        window.ThemeMode = Settings.Theme switch
        {
            Theme.Light => ThemeMode.Light,
            Theme.Dark => ThemeMode.Dark,
            _ => ThemeMode.System
        };
#pragma warning restore WPF0001
        AppearanceChanged?.Invoke();
        Notify();
    }

    /// <summary>A switch from Windows Settings, Personalization. On unless Windows says otherwise.</summary>
    internal static bool Personalization(string name)
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                name, 1) is not 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return true;
        }
    }

    private void OnUnexpected(string type) => window.Dispatcher.InvokeAsync(() => log.Record("Unexpected " + type));

    private void OnState()
    {
        var state = State;
        window.Dispatcher.InvokeAsync(() =>
        {
            if (lastLogged?.Status != state.Status || lastLogged.Error != state.Error)
                log.Record($"{state.Status} {state.Error}", state.Status is Connection.Connecting or Connection.Discovering);
            lastLogged = state;
            var seat = Current;
            if (!seat.Writing) Compare(seat);
            Notify();
            Schedule();
        }, DispatcherPriority.Normal);
    }

    public void Notify()
    {
        if (closing) return;
        StatusChanged?.Invoke();
        if (window.IsVisible && window.WindowState != WindowState.Minimized) Changed?.Invoke();
    }

    /// <summary>The user asks for the current settings, so whatever is found needs no warning.</summary>
    public Task RefreshAsync()
    {
        var seat = Current;
        if (suspended || closing || seat.Writing) return Task.CompletedTask;
        Forget(seat);
        return RescanAsync();
    }

    private Task RescanAsync()
    {
        if (suspended || closing || Current.Writing) return Task.CompletedTask;
        retries = 0;
        monitor.Stop();
        return ScanAsync();
    }

    private async Task ScanAsync()
    {
        Current.FailedWrite = false;
        await manager.RefreshAsync();
        var seat = Current;
        if (!seat.Writing) Track(seat);
        if (CurveChanged) Notify();
    }

    public IReadOnlyList<DeviceEntry> Devices
    {
        get
        {
            var active = manager.Active;
            return [.. manager.Devices.Select(d => new DeviceEntry(d.InstanceId, NameOf(d), d.Model, d.State, d == active, SettingsOf(d))
                { KeyShared = d.StableKey == null && d.Identity.StableKey != null })];
        }
    }

    private DeviceSettings? SettingsOf(ManagedDevice device) =>
        device.StableKey is { } key ? data.Devices?.FirstOrDefault(s => s.Key == key) : null;
    private string NameOf(ManagedDevice device) => SettingsOf(device)?.Name ?? device.Model.Name;

    /// <summary>The name and the battery alert of the active device.</summary>
    internal (string Id, string Name, bool LowBattery)? Alerts => manager.Active is { } device
        ? (device.InstanceId, NameOf(device), SettingsOf(device)?.LowBattery ?? Settings.LowBattery) : null;

    public async Task SelectDeviceAsync(string instanceId)
    {
        if (closing || manager.Active?.InstanceId == instanceId || !manager.Select(instanceId)) return;
        monitor.Stop();
        retries = early = 0;
        data = data with { ActiveDevice = manager.Preferred };
        Notify();
        await PersistAsync();
        var seat = Current;
        // Nobody asked this device anything while another one was active.
        if (!IsSimulator && !closing && !suspended && !seat.Writing && !seat.FailedWrite)
            await (seat.State.Status == Connection.Connected ? CheckAsync(seat) : RescanAsync());
        Schedule();
    }

    public Task ConfigureDeviceAsync(string instanceId, string? name, bool? lowBattery)
    {
        if (closing || manager.Devices.FirstOrDefault(d => d.InstanceId == instanceId) is not { } device) return Task.CompletedTask;
        if (device.StableKey is not { } key) throw new DeviceException(Fault.Unsupported);
        var settings = new DeviceSettings(key, device.Model.Id, string.IsNullOrWhiteSpace(name) ? null : name.Trim(), lowBattery);
        if (!LocalStore.Valid(settings)) throw new DeviceException(Fault.Invalid);
        var others = (data.Devices ?? []).Where(d => d.Key != key).ToArray();
        if (others.Length >= LocalStore.Limit) { StorageError = true; Notify(); return Task.CompletedTask; }
        data = data with { Devices = [.. others, settings] };
        return PersistAsync();
    }

    public IDiagnosticInspector? Diagnostics => registry.Inspector as IDiagnosticInspector;

    public async Task<IReadOnlyList<UnknownDevice>> InspectAsync()
    {
        if (closing || registry.Inspector is not { } inspector) return [];
        using var limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(16));
        return await inspector.InspectAsync(limit.Token);
    }

    public Task PowerAsync(bool sleep)
    {
        if (closing) return Task.CompletedTask;
        monitor.Stop();
        suspended = sleep;
        log.Record(sleep ? "Suspend" : "Resume");
        return sleep ? manager.SuspendAsync() : RescanAsync();
    }

    public Task SimulateAsync(Scenario scenario)
    {
        if (simulator == null || !Enum.IsDefined(scenario) || closing || suspended) return Task.CompletedTask;
        simulator.Scenario = scenario;
        return RefreshAsync();
    }

    public async Task ApplyAsync(int level)
    {
        if (closing || suspended || manager.Active is not { } device) return;
        monitor.Stop();
        try { await device.ApplyAsync(new(level)); }
        catch (DeviceException e) { log.Record(e.Fault.ToString()); Notify(); }
    }

    public Task SaveProfileAsync(string name, int level)
    {
        var profile = new Profile(Guid.NewGuid(), name.Trim(), SimulatedDevice.Identity.ModelId, level, DateTimeOffset.UtcNow);
        if (closing || !IsSimulator || !LocalStore.Valid(profile)) return Task.CompletedTask;
        var others = data.Profiles.Where(x => x.ModelId != profile.ModelId ||
            !StringComparer.OrdinalIgnoreCase.Equals(x.Name, profile.Name)).ToArray();
        if (others.Length >= 128) { StorageError = true; Notify(); return Task.CompletedTask; }
        data = data with { Profiles = [profile, ..others] };
        return PersistAsync();
    }

    public Task DeleteProfileAsync(Guid id)
    {
        if (closing || !Profiles.Any(p => p.Id == id)) return Task.CompletedTask;
        data = data with { Profiles = data.Profiles.Where(p => p.Id != id).ToArray() };
        return PersistAsync();
    }

    public IReadOnlyList<SavedCurve> Curves => data.Curves ?? [];

    private SavedCurve? Named(string name) =>
        Curves.FirstOrDefault(c => StringComparer.OrdinalIgnoreCase.Equals(c.Name, name.Trim()));

    public async Task SaveCurveAsync(string name, Curve curve)
    {
        if (closing) return;
        var old = Named(name);
        var saved = new SavedCurve(old?.Id ?? Guid.NewGuid(), name.Trim(), curve, DateTimeOffset.UtcNow);
        if (!LocalStore.Valid(saved)) throw new DeviceException(Fault.Invalid);
        if (old == null && Curves.Count >= LocalStore.Limit) { StorageError = true; Notify(); return; }
        data = data with { Curves = [.. Curves.Where(c => c != old), saved] };
        await PersistAsync();
    }

    public async Task RenameCurveAsync(Guid id, string name)
    {
        if (closing || Curves.FirstOrDefault(c => c.Id == id) is not { } old) return;
        var renamed = old with { Name = name.Trim(), ModifiedAt = DateTimeOffset.UtcNow };
        if (!LocalStore.Valid(renamed) || Named(name) is { } other && other.Id != id) throw new DeviceException(Fault.Invalid);
        data = data with { Curves = [.. Curves.Select(c => c.Id == id ? renamed : c)] };
        await PersistAsync();
    }

    public Task DeleteCurveAsync(Guid id)
    {
        if (closing || !Curves.Any(c => c.Id == id)) return Task.CompletedTask;
        data = data with { Curves = [.. Curves.Where(c => c.Id != id)] };
        return PersistAsync();
    }

    public Task ConfigureAsync(Preferences settings)
    {
        if (closing || !settings.Fits()) return Task.CompletedTask;
        data = data with { Settings = settings };
        UpdateAppearance();
        return PersistAsync();
    }

    private async Task PersistAsync()
    {
        try
        {
            await store.SaveAsync(data);
            StorageError = log.Failed;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or InvalidDataException)
        {
            StorageError = true;
            log.Record("SaveFailed");
        }
        Notify();
    }

    public async Task ExportAsync()
    {
        var dialog = new SaveFileDialog { FileName = "Luna.log", DefaultExt = ".log" };
        if (dialog.ShowDialog(window) != true) return;
        try { await log.ExportAsync(dialog.FileName); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { StorageError = true; Notify(); }
    }

    /// <summary>Stops, but waits no longer than the limit. A driver that never returns must not keep a Luna without a window.</summary>
    public Task StopAsync(Placement? normal, TimeSpan limit) => Task.WhenAny(StopAsync(normal), Task.Delay(limit));

    public async Task StopAsync(Placement? placement)
    {
        if (closing) return;
        closing = true;
        monitor.Stop();
        monitor.Tick -= MonitorTick;
        manager.Changed -= OnState;
        data = data with { Window = placement ?? data.Window };
        await Task.WhenAll(manager.DisposeAsync().AsTask(), PersistAsync());
        log.Record("Exit");
        await log.DisposeAsync();
    }
}
