using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Luna.Core;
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
    private readonly DeviceController controller;
    private readonly DispatcherTimer monitor = new(DispatcherPriority.Background);
    private int retries, early;
    private bool writing, failedWrite;
    private Task checking = Task.CompletedTask;
    private DeviceState? lastLogged;
    private Curve? shown;
    private long verified;
    private LocalData data;
    private bool closing, suspended;
    public event Action? Changed;
    public event Action? StatusChanged;
    public bool StorageError { get; private set; }
    public bool CurveChanged { get; private set; }
    public Preferences Settings => data.Settings;
    public Placement? Placement => data.Window;
    public DeviceState State => controller.State;
    public bool IsSimulator => simulator != null;
    public bool Dark { get; private set; }
    public Scenario Scenario => simulator?.Scenario ?? Scenario.Normal;
    public IReadOnlyList<Profile> Profiles => IsSimulator
        ? data.Profiles.Where(p => p.ModelId == SimulatedDevice.Identity.ModelId).ToArray() : [];

    public DesktopHost(Window window, LocalStore store, LoadResult result, LocalLog log, IDeviceBackend backend)
    {
        this.window = window;
        this.store = store;
        this.log = log;
        data = result.Data;
        StorageError = result.Recovered;
        simulator = backend as SimulatedDevice;
        controller = new DeviceController(backend);
        controller.Changed += OnState;
        controller.Unexpected += OnUnexpected;
        monitor.Tick += MonitorTick;
        UpdateAppearance();
    }

    private async void MonitorTick(object? sender, EventArgs e)
    {
        monitor.Stop();
        if (IsSimulator || closing || suspended || writing) return;
        if (State.Status == Connection.Connected) { early++; await CheckAsync(); }
        else { retries++; await ScanAsync(); }
    }

    // The controller ignores a second check. Keep the task that a submit has to wait for.
    private Task CheckAsync() => checking = checking.IsCompleted ? controller.CheckAsync() : checking;

    private bool Fresh => verified != 0 && Environment.TickCount64 - verified <= 5000;

    /// <summary>Other programs can change the EQ at any time. The headset cannot lock it, so read it right before use.</summary>
    public async Task VerifyCurveAsync()
    {
        if (IsSimulator || closing || suspended || writing) return;
        monitor.Stop();
        await IdleAsync();
        if (!Fresh && State.Confirmed?.Sound?.Eq != null) await (checking = ReadCurveAsync());
        Notify();
        Schedule();
    }

    // Whoever waited for the same check may have started the next one.
    private async Task IdleAsync()
    {
        while (!checking.IsCompleted) await checking;
    }

    private async Task ReadCurveAsync()
    {
        await controller.CheckAsync(true);
        // Only another program can set a curve that Luna cannot show.
        if (shown != null && State is { Status: Connection.Connected, Confirmed.Sound: { Eq: null } }) CurveChanged = true;
        Track();
    }

    // Compares the EQ with the curve the user saw last.
    private void Compare()
    {
        if (State is not { Status: Connection.Connected, Confirmed.Sound.Eq: { } curve }) return;
        if (shown != null && curve != shown) CurveChanged = true;
        shown = curve;
    }

    // Call after the EQ itself was read or written.
    private void Track()
    {
        Compare();
        verified = State is { Status: Connection.Connected, Confirmed.Sound.Eq: not null } ? Environment.TickCount64 : 0;
    }

    private void Forget()
    {
        shown = null;
        verified = 0;
        CurveChanged = false;
    }

    private void Schedule()
    {
        monitor.Stop();
        if (State.Status != Connection.Connected) early = 0;
        if (IsSimulator || closing || suspended || writing) return;
        if (State.Status == Connection.Connected)
        {
            retries = 0;
            bool missing = State.Confirmed?.Sound is { Firmware: null } or { Eq: null } or { Enc: null } or { Led: null }
                or { Prompts: null } or { Gain: null };
            monitor.Interval = TimeSpan.FromSeconds(missing && early < 3 ? 2 : window.IsVisible ? 8 : 25);
        }
        else if (State.Error is Fault.LinkLost or Fault.Busy or Fault.Timeout or Fault.Read or Fault.Removed || (State.Error == Fault.Wired && State.Identity?.CollectionCount > 1) || (State.Error == Fault.Invalid && !failedWrite) ||
            (State.Status == Connection.Disconnected && retries < 3))
            monitor.Interval = TimeSpan.FromSeconds(retries < 4 ? 3 : 15);
        else return;
        monitor.Start();
    }

    /// <summary>Any USB device can raise this. A check detects removal without dropping a live session.</summary>
    public Task DevicesChangedAsync()
    {
        // A write verifies the receiver itself. Interrupting it would hide its result.
        if (IsSimulator || closing || suspended || writing) return Task.CompletedTask;
        // The user has to see how a failed change ended. Only an explicit refresh clears it.
        if (failedWrite) return Task.CompletedTask;
        if (State.Status != Connection.Connected) return RescanAsync();
        monitor.Stop();
        return CheckAsync();
    }

    public async Task SubmitAsync(Change change)
    {
        if (IsSimulator || writing || suspended || closing)
            throw new DeviceException(Fault.Busy);
        monitor.Stop();
        writing = true;
        bool sent = false;
        var ended = Fault.None;
        try
        {
            // A link check in progress would reject the change as busy.
            await IdleAsync();
            if (change is SetCurve && !Fresh) await (checking = ReadCurveAsync());
            if (change is SetCurve && State.Confirmed?.Sound is { } found && found.Eq != change.Expected.Eq)
                throw new DeviceException(Fault.Changed);
            // The check may have published newer readings, such as the Windows volume.
            if (State.Confirmed?.Sound is { } now && SameSetting(change, now)) change = change with { Expected = now };
            sent = State.Status == Connection.Connected;
            await controller.SubmitAsync(change);
            ended = State.Error;
        }
        catch (DeviceException e) { ended = e.Fault; throw; }
        finally
        {
            writing = false;
            // Luna may have written this curve, completely or not. Do not blame another program for it.
            // Any other fault means that nothing was sent, so a change found later is not Luna's.
            if (sent && change is SetCurve && ended is (Fault.None or Fault.Restored or Fault.Uncertain or Fault.Removed))
            {
                Forget();
                Track();
            }
            failedWrite = State.Error is Fault.Uncertain or Fault.Restored or Fault.Invalid;
            Notify();
            Schedule();
            // Sleep cancels a write. Resume may have arrived while it was still finishing.
            if (!suspended && State.Status == Connection.Suspended) _ = RescanAsync();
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

    public async Task ExportCurveAsync(Curve curve)
    {
        var dialog = new SaveFileDialog { FileName = "GM01 Pro EQ", DefaultExt = ".json", Filter = "Luna EQ|*.json|Equalizer APO|*.txt" };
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
            if (!writing) Compare();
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
        if (suspended || closing || writing) return Task.CompletedTask;
        Forget();
        return RescanAsync();
    }

    private Task RescanAsync()
    {
        if (suspended || closing || writing) return Task.CompletedTask;
        retries = 0;
        monitor.Stop();
        return ScanAsync();
    }

    private async Task ScanAsync()
    {
        failedWrite = false;
        await controller.RefreshAsync();
        Track();
        if (CurveChanged) Notify();
    }

    public Task PowerAsync(bool sleep)
    {
        if (closing) return Task.CompletedTask;
        monitor.Stop();
        suspended = sleep;
        log.Record(sleep ? "Suspend" : "Resume");
        return sleep ? controller.SuspendAsync() : RescanAsync();
    }

    public Task SimulateAsync(Scenario scenario)
    {
        if (simulator == null || !Enum.IsDefined(scenario) || closing || suspended) return Task.CompletedTask;
        simulator.Scenario = scenario;
        return RefreshAsync();
    }

    public async Task ApplyAsync(int level)
    {
        if (closing || suspended || writing) return;
        monitor.Stop();
        try { await controller.ApplyAsync(new(level)); }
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

    public async Task StopAsync(Placement? placement)
    {
        if (closing) return;
        closing = true;
        monitor.Stop();
        monitor.Tick -= MonitorTick;
        controller.Changed -= OnState;
        data = data with { Window = placement ?? data.Window };
        await Task.WhenAll(controller.DisposeAsync().AsTask(), PersistAsync());
        log.Record("Exit");
        await log.DisposeAsync();
    }
}
