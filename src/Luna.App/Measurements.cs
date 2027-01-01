using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Luna.Core;

namespace Luna.App;

internal static class Measurements
{
    [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint hwnd, int message, nint wParam, nint lParam);

    internal static async Task RunAsync(Shell shell, DesktopHost host, Window window, string root,
        double shown, double ready, double discovery, bool measure)
    {
        using var process = Process.GetCurrentProcess();
        var path = Path.Combine(root, "report.txt");
        void Write(FormattableString line) => File.AppendAllText(path, FormattableString.Invariant(line) + "\n");
        Write($"status={host.State.Status} fault={host.State.Error} collections={host.State.Identity?.CollectionCount}");
        Write($"showMs={shown:F1} readyMs={ready:F1} discoveryMs={discovery:F1} processToReadyMs={(DateTime.Now - process.StartTime).TotalMilliseconds:F1}");
        async Task Idle(string mode)
        {
            await Task.Delay(1500);
            process.Refresh();
            var cpu = process.TotalProcessorTime;
            var duration = Stopwatch.StartNew();
            await Task.Delay(15000);
            process.Refresh();
            var percent = 100 * (process.TotalProcessorTime - cpu).TotalMilliseconds /
                duration.Elapsed.TotalMilliseconds / Environment.ProcessorCount;
            Write($"{mode} cpuPct={percent:F4} privateMiB={process.PrivateMemorySize64 / 1048576.0:F2} wsMiB={process.WorkingSet64 / 1048576.0:F2} heapMiB={GC.GetTotalMemory(false) / 1048576.0:F2} threads={process.Threads.Count} handles={process.HandleCount}");
        }
        if (measure)
        {
            await Idle("visible");
            var sw = Stopwatch.StartNew();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
            Write($"dispatchMs={sw.Elapsed.TotalMilliseconds:F3}");
            window.Hide();
            await Idle("tray");
            // Anything that every opening leaves behind shows up as growth between the two halves.
            foreach (int half in new[] { 1, 2 })
            {
                for (int i = 0; i < 50; i++)
                {
                    shell.Show();
                    await Task.Delay(20);
                    window.Close();
                }
                GC.Collect();
                GC.WaitForPendingFinalizers();
                process.Refresh();
                Write($"openings={half * 50} handles={process.HandleCount} privateMiB={process.PrivateMemorySize64 / 1048576.0:F2}");
            }
            shell.Show();
            return;
        }
        if (host.IsSimulator && host.Scenario == Scenario.Normal)
        {
            var commandTime = Stopwatch.StartNew();
            await host.ApplyAsync(55);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Write($"applyToIdleMs={commandTime.Elapsed.TotalMilliseconds:F2}");
            if (host.State.Confirmed?.DemoLevel != 55) throw new InvalidOperationException("Readback");
            await host.SaveProfileAsync("Night", 55);
            if (host.Profiles.Count != 1) throw new InvalidOperationException("Profile");
            await host.SimulateAsync(Scenario.Absent);
            if (host.State.Status != Connection.Disconnected) throw new InvalidOperationException("Detach");
            await host.SimulateAsync(Scenario.Normal);
        }
        void Render(string name)
        {
            var target = (FrameworkElement)window.Content;
            target.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)target.ActualWidth, (int)target.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(target);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(root, name + ".png"));
            encoder.Save(stream);
        }
        await Task.Delay(180);
        Render("dark");
        await host.ConfigureAsync(new("en", Theme.Light));
        await Task.Delay(180);
        Render("light");
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        async Task WaitForAsync(Func<bool> condition)
        {
            using var timeout = new System.Threading.CancellationTokenSource(5000);
            while (!condition()) await Task.Delay(20, timeout.Token);
        }
        if (!host.IsSimulator)
        {
            var previous = host.State;
            SendMessageW(hwnd, 0x219, 7, 0);
            await WaitForAsync(() => !ReferenceEquals(previous, host.State) && host.State.Status != Connection.Suspended &&
                host.State.Status is not (Connection.Discovering or Connection.Reconnecting or Connection.Connecting));
            Write($"deviceChange={host.State.Status}");
        }
        SendMessageW(hwnd, 0x218, 4, 0);
        await WaitForAsync(() => host.State.Status == Connection.Suspended);
        SendMessageW(hwnd, 0x218, 18, 0);
        await WaitForAsync(() => host.State.Status is Connection.Disconnected or Connection.Connected or Connection.Unavailable or Connection.Faulted);
        window.Hide();
        using (var secondary = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--smoke --simulator")
            { UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden })!)
        {
            await secondary.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            if (secondary.ExitCode != 3) throw new InvalidOperationException("Duplicate instance");
            await WaitForAsync(() => window.IsVisible);
            Write($"activation={window.IsVisible}");
        }
        for (int i = 0; i < 10; i++)
        {
            window.Close();
            if (window.IsVisible) throw new InvalidOperationException("Tray");
            shell.Show();
            if (!window.IsVisible) throw new InvalidOperationException("Restore");
        }
        Write($"restores=10 resumed={host.State.Status} errors={host.StorageError}");
    }
}
