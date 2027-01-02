#requires -Version 5.1
# Warm start and tray memory of one or more builds, in alternating order. Simulator only: no headset, no real settings.
# windowMs: process creation until the main window is visible (polled every 2 ms).
# readyMs:  process creation until the dispatcher is idle after the first scan, reported by Luna itself.
# trayPrivateMiB, trayWsMiB: read 3 s after the window was closed to the tray. Not comparable with the longer probe of Luna itself.
# busyPct:  load of the whole PC during the start. Discard runs on a busy PC, never pick the fast ones.
param([Parameter(Mandatory)][string[]]$Exe, [ValidateRange(1, 30)][int]$Count = 10, [string]$Csv)
$ErrorActionPreference = 'Stop'
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class LunaProbe {
    delegate bool Each(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumWindows(Each e, IntPtr p);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint id);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint t, out IntPtr r);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    public static bool Visible(int process) {
        bool found = false;
        EnumWindows((h, p) => { uint id; GetWindowThreadProcessId(h, out id);
            if (id == process && IsWindowVisible(h)) { var s = new StringBuilder(64); GetWindowTextW(h, s, 64); found |= s.ToString().StartsWith("Luna"); }
            return !found; }, IntPtr.Zero);
        return found;
    }
    public static void Close(int process) {
        EnumWindows((h, p) => { uint id; GetWindowThreadProcessId(h, out id); IntPtr r;
            if (id == process && IsWindowVisible(h)) SendMessageTimeoutW(h, 0x10, IntPtr.Zero, IntPtr.Zero, 2, 3000, out r);
            return true; }, IntPtr.Zero);
    }
    // The same request as a sign-out, sent to one process. Luna removes its tray icon and ends by itself.
    public static void End(int process) {
        EnumWindows((h, p) => { uint id; GetWindowThreadProcessId(h, out id); IntPtr r;
            if (id == process) SendMessageTimeoutW(h, 0x11, IntPtr.Zero, IntPtr.Zero, 2, 3000, out r);
            return true; }, IntPtr.Zero);
    }
    public static long[] Times() { long i, k, u; GetSystemTimes(out i, out k, out u); return new[] { i, k + u }; }
}
'@
$rows = for ($run = 0; $run -le $Count; $run++) {
    foreach ($file in $Exe) {
        $folder = (New-Item -ItemType Directory (Join-Path ([IO.Path]::GetTempPath()) "luna-start-$([Guid]::NewGuid().ToString('N'))")).FullName
        $before = [LunaProbe]::Times()
        $process = Start-Process $file -ArgumentList '--measure', '--simulator' -WorkingDirectory $folder -PassThru
        $null = $process.Handle
        $limit = [Diagnostics.Stopwatch]::StartNew()
        $window = $null; $ready = $null
        try {
            while (!$ready -and !$process.HasExited -and $limit.Elapsed.TotalSeconds -lt 15) {
                if (!$window -and [LunaProbe]::Visible($process.Id)) { $window = ((Get-Date) - $process.StartTime).TotalMilliseconds }
                $report = Get-Content "$folder\LunaProbe\report.txt" -Raw -ErrorAction SilentlyContinue
                if ($report -match 'processToReadyMs=([\d.]+)') { $ready = [double]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture) }
                [Threading.Thread]::Sleep(2)
            }
            $after = [LunaProbe]::Times()
            if (!$ready) { throw "No report from $file, exit code $($process.ExitCode). Code 3 means another probe is running." }
            [LunaProbe]::Close($process.Id)
            [Threading.Thread]::Sleep(3000)
            $process.Refresh()
            if ($process.HasExited -or [LunaProbe]::Visible($process.Id)) { throw "$file did not go to the tray." }
            $private = $process.PrivateMemorySize64 / 1MB; $working = $process.WorkingSet64 / 1MB
        }
        finally {
            if (!$process.HasExited) { [LunaProbe]::End($process.Id); if (!$process.WaitForExit(8000)) { $process.Kill() } }
            Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue
        }
        # The first start of each build only fills the file cache.
        if ($run) {
            [pscustomobject]@{ file = $file; build = (Get-Item $file).VersionInfo.ProductVersion -replace '(\+.{7}).*', '$1'; run = $run; windowMs = [math]::Round($window, 1); readyMs = $ready
                trayPrivateMiB = [math]::Round($private, 1); trayWsMiB = [math]::Round($working, 1)
                busyPct = [math]::Round(100 - 100 * ($after[0] - $before[0]) / ($after[1] - $before[1]), 1) }
        }
    }
}
if ($Csv) { $rows | Export-Csv $Csv -NoTypeInformation }
foreach ($build in $rows | Group-Object file) {
    foreach ($metric in 'windowMs', 'readyMs', 'trayPrivateMiB', 'trayWsMiB', 'busyPct') {
        $v = @($build.Group.$metric | Sort-Object)
        [pscustomobject]@{ build = $build.Group[0].build; metric = $metric; n = $v.Count; mean = [math]::Round(($v | Measure-Object -Average).Average, 1)
            p50 = ($v[[math]::Floor(($v.Count - 1) / 2)] + $v[[math]::Ceiling(($v.Count - 1) / 2)]) / 2
            p95 = $v[[math]::Ceiling(.95 * $v.Count) - 1]; min = $v[0]; max = $v[-1] }
    }
}
