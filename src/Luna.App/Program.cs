using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Luna.App.Presentation;
using Luna.Core;
using Luna.Devices.Moondrop;
using Luna.Simulator;
using Forms = System.Windows.Forms;

namespace Luna.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var watch = Stopwatch.StartNew();
        bool simulator = args.Contains("--simulator");
        bool probe = args.Contains("--measure") || args.Contains("--smoke");
        // Probes keep their data in the working directory, so only those that share one exclude each other.
        var key = @"Local\Luna.MoonAudio.41f6b4" + (probe ? ".Probe." + Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(Environment.CurrentDirectory.ToUpperInvariant())), 0, 8) : "");
        using var instance = Instance.Open(key);
        if (instance is not { First: true })
        {
            if (instance == null && !probe)
                MessageBox.Show(Words.Get("Blocked", Preferences.LanguageOf(CultureInfo.CurrentUICulture)), "Luna");
            return instance == null ? 4 : probe ? 3 : 0;
        }
        var root = probe ? Path.Combine(Environment.CurrentDirectory, "LunaProbe") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Luna", "Desktop");
        var log = new LocalLog(root);
        log.Record(simulator ? "StartSimulator" : "Start");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new Window
        {
            Title = "Luna  ·  月音", Width = 1060, Height = 620, MinWidth = 640, MinHeight = 470,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowActivated = !probe
        };
        var store = new LocalStore(root);
        app.DispatcherUnhandledException += (_, e) =>
        {
            log.Record("Unhandled " + e.Exception.GetType().Name);
            if (probe) File.WriteAllText(Path.Combine(root, "failure.txt"), e.Exception.ToString());
        };
        app.Startup += async (_, _) =>
        {
            try
            {
                var result = await Task.Run(() => store.LoadAsync(Preferences.LanguageOf(CultureInfo.CurrentUICulture)));
                if (probe) result = new(new(new("ru", Theme.Dark), []), false, false);
                var registry = simulator ? new SimulatedDevice
                    { Scenario = args.Contains("--absent") ? Scenario.Absent : Scenario.Normal }.Registry() : MoondropDevices.Registry();
                var host = new DesktopHost(window, store, result, log, registry);
                var shell = new Shell(window, host);
                shell.Start(instance.Wake);
                var discovery = Stopwatch.StartNew();
                async Task ScanAsync()
                {
                    await host.RefreshAsync().ConfigureAwait(false);
                    discovery.Stop();
                }
                var scan = ScanAsync();
                var dashboard = new Dashboard(host) { Startup = probe || simulator ? null : Autostart.ForLuna() };
                window.Content = dashboard;
                WindowMaterial.Attach(window, dashboard, host);
                shell.Attach(dashboard);
                // Even a hidden window needs its handle for messages about USB devices and sleep.
                if (args.Contains("--tray")) new WindowInteropHelper(window).EnsureHandle();
                else window.Show();
                host.Notify();
                double shown = watch.Elapsed.TotalMilliseconds;
                await scan;
                if (probe)
                {
                    if (!window.IsVisible) shell.Show();
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    await Measurements.RunAsync(shell, host, window, root, shown, watch.Elapsed.TotalMilliseconds,
                        discovery.Elapsed.TotalMilliseconds, args.Contains("--measure"));
                    await shell.ExitAsync();
                }
            }
            catch (Exception ex)
            {
                log.Record("StartupFailed " + ex.GetType().Name);
                if (probe)
                {
                    Directory.CreateDirectory(root);
                    File.WriteAllText(Path.Combine(root, "failure.txt"), ex.ToString());
                }
                else MessageBox.Show(Words.Get("Failure", Preferences.LanguageOf(CultureInfo.CurrentUICulture)), "Luna");
                await log.DisposeAsync();
                app.Shutdown(1);
            }
        };
        return app.Run();
    }
}

internal sealed class Shell(Window window, DesktopHost host)
{
    private readonly Forms.NotifyIcon tray = new();
    private BatteryAlert battery = new();
    private string? watched;
    private Dashboard? dashboard;
    private TrayPopup? popup;
    private readonly DispatcherTimer changes = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private RegisteredWaitHandle? activation;
    private readonly int taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private bool exiting;
    private Placement? normal;
    private System.Drawing.Icon? icon;

    public void Start(EventWaitHandle wake)
    {
        icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application;
        tray.Icon = icon;
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) Show();
            else if (e.Button == Forms.MouseButtons.Right && !exiting && dashboard != null)
                (popup ??= new(dashboard, Show, async () => await ExitAsync())).Open();
        };
        tray.BalloonTipClicked += (_, _) => Show();
        host.StatusChanged += UpdateTray;
        UpdateTray();
        tray.Visible = true;
        window.SourceInitialized += (_, _) =>
        {
            // The window has no visual root yet when Luna starts hidden, so ask for its handle.
            var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)!;
            source.AddHook(Hook);
            Restore(source.Handle);
        };
        window.ContentRendered += (_, _) => Remember();
        window.LocationChanged += (_, _) => Remember();
        window.SizeChanged += (_, _) => Remember();
        window.StateChanged += (_, _) => host.Notify();
        window.Closing += (_, e) =>
        {
            if (exiting) return;
            e.Cancel = true;
            Remember();
            window.Hide();
            if (!host.Settings.CloseToTray) window.Dispatcher.InvokeAsync(async () => await ExitAsync());
        };
        Application.Current.SessionEnding += (_, _) =>
        {
            exiting = true;
            tray.Visible = false;
            // Windows ends the process after this event. Let a write in progress finish or roll back.
            var frame = new DispatcherFrame();
            var limit = new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Normal, (_, _) => frame.Continue = false, window.Dispatcher);
            _ = StopAsync();
            Dispatcher.PushFrame(frame);
            limit.Stop();
            async Task StopAsync()
            {
                try
                {
                    dashboard?.Flush();
                    await host.StopAsync(normal);
                }
                finally { frame.Continue = false; }
            }
        };
        changes.Tick += async (_, _) =>
        {
            changes.Stop();
            await host.DevicesChangedAsync();
        };
        activation = ThreadPool.RegisterWaitForSingleObject(wake,
            (_, _) => window.Dispatcher.InvokeAsync(Show), null, Timeout.Infinite, false);
    }

    private void UpdateTray()
    {
        string T(string key) => Words.Get(key, host.Settings.Language);
        var state = host.State;
        var status = state.Error != Fault.None ? state.Error.ToString() : state.Status.ToString();
        var label = "Luna · " + (host.IsSimulator ? T("Simulation") + " · " : "") + T(status);
        if (!state.Stale && state.Confirmed?.BatteryPercent is int percent) label += $" · {percent}%";
        if (label.Length > 120) label = label[..119] + "…";
        if (tray.Text != label) tray.Text = label;
        var alerts = host.Alerts;
        if (alerts is { LowBattery: false }) battery = new();
        else if (alerts is { } active && !host.IsSimulator && state is { Status: Connection.Connected, Stale: false } &&
            Watch(active.Id).Next(state.Confirmed?.BatteryPercent) != null)
            tray.ShowBalloonTip(0, active.Name, string.Format(CultureInfo.CurrentCulture, T("BatteryLow"), state.Confirmed!.BatteryPercent), Forms.ToolTipIcon.None);
        if (popup is { IsOpen: true }) dashboard!.RefreshTrayPanel();
    }

    // Another device starts with its own alert. A short loss of the link does not repeat one.
    private BatteryAlert Watch(string device)
    {
        if (watched != device) battery = new();
        watched = device;
        return battery;
    }

    public void Attach(Dashboard view) => dashboard = view;

    public void Show()
    {
        if (exiting) return;
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        if (window.ShowActivated) window.Activate();
        host.Notify();
    }

    public async Task ExitAsync()
    {
        if (exiting) return;
        exiting = true;
        activation?.Unregister(null);
        changes.Stop();
        window.Hide();
        host.StatusChanged -= UpdateTray;
        tray.Visible = false;
        tray.Dispose();
        popup?.Close();
        icon?.Dispose();
        dashboard?.Flush();
        // Longer than any write with its rollback. A driver that never returns must not keep a Luna without a window.
        await Task.WhenAny(host.StopAsync(normal), Task.Delay(TimeSpan.FromSeconds(30)));
        Application.Current.Shutdown();
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (exiting) return 0;
        if (message == taskbarCreated && taskbarCreated != 0)
        {
            // Explorer can restart while the WPF window is hidden.
            tray.Visible = false;
            tray.Visible = true;
            return 0;
        }
        switch (message)
        {
            case 0x219 when !host.IsSimulator && wParam is 7 or 0x8000 or 0x8004: // WM_DEVICECHANGE
                changes.Stop();
                changes.Start();
                break;
            case 0x218 when wParam is 4 or 18 or 7: // WM_POWERBROADCAST
                changes.Stop();
                if (wParam != 7 || host.State.Status == Connection.Suspended)
                    _ = host.PowerAsync(wParam == 4);
                break;
            case 0x1A: // WM_SETTINGCHANGE
            case 0x31A: // WM_THEMECHANGED
                window.Dispatcher.InvokeAsync(host.UpdateAppearance);
                break;
            case 0x7E: // WM_DISPLAYCHANGE
                if (normal != null && !Forms.Screen.AllScreens.Any(s =>
                    s.WorkingArea.Contains(normal.X + 20, normal.Y + 10))) Move(hwnd, normal);
                break;
        }
        return 0;
    }

    private void Remember()
    {
        if (window.WindowState != WindowState.Normal || !window.IsVisible) return;
        if (GetWindowRect(new WindowInteropHelper(window).Handle, out var rect))
            normal = new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    private void Restore(nint handle)
    {
        if (host.Placement is { Width: > 200 and < 20000, Height: > 200 and < 20000,
            X: > -100000 and < 100000, Y: > -100000 and < 100000 } saved)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            Move(handle, saved);
        }
    }

    private static void Move(nint handle, Placement saved)
    {
        var area = Forms.Screen.FromPoint(new(saved.X, saved.Y)).WorkingArea;
        int width = Math.Min(saved.Width, area.Width), height = Math.Min(saved.Height, area.Height);
        SetWindowPos(handle, 0, Math.Clamp(saved.X, area.Left, area.Right - width),
            Math.Clamp(saved.Y, area.Top, area.Bottom - height), width, height, 0x14);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int RegisterWindowMessageW(string message);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, int flags);
}
