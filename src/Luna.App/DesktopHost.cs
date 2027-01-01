using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Luna.Core;
using Luna.Simulator;
using Microsoft.Win32;

namespace Luna.App;

internal sealed class DesktopHost : IDashboardHost
{
    private readonly LocalStore store;
    private readonly LocalLog log;
    private SimulatedDevice? simulator;
    private readonly Window window;
    private DeviceController controller;
    private bool switching;
    private LocalData data;
    private bool closing, suspended;
    public event Action? Changed;
    public event Action? StatusChanged;
    public bool StorageError { get; private set; }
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
        UpdateAppearance();
    }

    public event Action? AppearanceChanged;

    public void UpdateAppearance()
    {
        log.Verbose = Settings.Diagnostics;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(Settings.Language == "ru" ? "ru-RU" : "en-US");
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture;
        Dark = SystemParameters.HighContrast ? SystemColors.WindowColor.R < 128 :
            Settings.Theme == Theme.Dark || (Settings.Theme == Theme.System && SystemDark());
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

    private static bool SystemDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    private void OnState()
    {
        var state = State;
        log.Record($"{state.Status} {state.Error}", state.Status is Connection.Connecting or Connection.Discovering);
        window.Dispatcher.InvokeAsync(Notify, DispatcherPriority.Normal);
    }

    public void Notify()
    {
        if (closing) return;
        StatusChanged?.Invoke();
        if (window.IsVisible && window.WindowState != WindowState.Minimized) Changed?.Invoke();
    }

    public async Task SwitchModeAsync()
    {
        if (switching || closing || suspended) return;
        switching = true;
        try
        {
            controller.Changed -= OnState;
            await controller.DisposeAsync();
            if (closing) return;
            simulator = IsSimulator ? null : new SimulatedDevice();
            IDeviceBackend backend = simulator is null ? new Luna.Devices.Moondrop.MoondropBackend() : simulator;
            controller = new DeviceController(backend);
            controller.Changed += OnState;
            log.Record(IsSimulator ? "Simulator" : "Inventory");
            if (suspended) await controller.SuspendAsync();
            else await controller.RefreshAsync();
            if (!closing && suspended && controller.State.Status != Connection.Suspended)
                await controller.SuspendAsync();
            if (!closing && !suspended && controller.State.Status == Connection.Suspended)
                await controller.RefreshAsync();
        }
        finally { switching = false; Notify(); }
    }

    public Task RefreshAsync() => switching || suspended || closing ? Task.CompletedTask : controller.RefreshAsync();

    public Task PowerAsync(bool sleep)
    {
        if (closing) return Task.CompletedTask;
        suspended = sleep;
        if (switching) return Task.CompletedTask;
        log.Record(sleep ? "Suspend" : "Resume");
        return sleep ? controller.SuspendAsync() : RefreshAsync();
    }

    public Task SimulateAsync(Scenario scenario)
    {
        if (switching || simulator == null || !Enum.IsDefined(scenario) || closing || suspended) return Task.CompletedTask;
        simulator.Scenario = scenario;
        return RefreshAsync();
    }

    public async Task ApplyAsync(int level)
    {
        if (switching || closing || suspended) return;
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

    public Task ConfigureAsync(Preferences settings)
    {
        if (closing || settings.Language is not ("ru" or "en") || !Enum.IsDefined(settings.Theme)) return Task.CompletedTask;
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
        controller.Changed -= OnState;
        data = data with { Window = placement ?? data.Window };
        await Task.WhenAll(controller.DisposeAsync().AsTask(), PersistAsync());
        log.Record("Exit");
        await log.DisposeAsync();
    }
}
