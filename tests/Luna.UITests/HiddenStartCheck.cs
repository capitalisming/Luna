using System.Diagnostics;
using System.IO;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// The built application as autostart launches it. --smoke makes it a probe: its own instance name,
// data under the working directory, and with --simulator no device.
internal static class HiddenStartCheck
{
    internal static Task<string?> Start() => Task.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("luna-hidden-");
        try
        {
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Luna.exe"), "--smoke --simulator --tray")
            { WorkingDirectory = folder.FullName, UseShellExecute = false };
            using var process = Process.Start(start)!;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            try { await process.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException)
            {
                process.Kill(true); // Only the probe started here.
                await process.WaitForExitAsync();
                return "no exit within 40 s";
            }
            var probe = Path.Combine(folder.FullName, "LunaProbe");
            var failure = Path.Combine(probe, "failure.txt");
            var why = File.Exists(failure) ? File.ReadLines(failure).FirstOrDefault() : null;
            if (process.ExitCode != 0) return $"exit code {process.ExitCode} {why}";
            return File.Exists(Path.Combine(probe, "report.txt")) ? why : "no LunaProbe\\report.txt";
        }
        catch (Exception e) { return e.Message; }
        finally
        {
            try { folder.Delete(true); }
            catch (IOException) { }
        }
    });

    internal static void Finish(Task<string?> run, Action<bool, string> check) =>
        Cases.Run(check, "hidden start: --smoke --simulator --tray exits with 0 and writes its report", () =>
        {
            var problem = run.GetAwaiter().GetResult();
            Require(problem == null, problem ?? "");
        }).GetAwaiter().GetResult();
}
