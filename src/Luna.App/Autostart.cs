using System;
using Microsoft.Win32;

namespace Luna.App;

internal enum AutostartState { Off, On, Moved, Blocked }

/// <summary>The current user's Run entry. The registry is the only state, so nothing can disagree with it.</summary>
internal sealed class Autostart(string keyPath, string approvedPath, string executable)
{
    private const string Name = "Luna";
    private const string Current = @"Software\Microsoft\Windows\CurrentVersion\";
    private string Command => $"\"{executable}\" --tray";

    public static Autostart ForLuna() => new(Current + "Run", Current + @"Explorer\StartupApproved\Run", Environment.ProcessPath!);

    public AutostartState State
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(keyPath);
            if (run?.GetValue(Name) is not string command) return AutostartState.Off;
            if (!command.Equals(Command, StringComparison.OrdinalIgnoreCase)) return AutostartState.Moved;
            // Task Manager and Windows Settings switch an entry off here. An odd first byte means off.
            using var approved = Registry.CurrentUser.OpenSubKey(approvedPath);
            return approved?.GetValue(Name) is byte[] { Length: > 0 } flags && flags[0] % 2 == 1 ? AutostartState.Blocked : AutostartState.On;
        }
    }

    public void Set(bool on)
    {
        using var run = Registry.CurrentUser.CreateSubKey(keyPath);
        if (!on)
        {
            run.DeleteValue(Name, false);
            return;
        }
        run.SetValue(Name, Command);
        using var approved = Registry.CurrentUser.OpenSubKey(approvedPath, true);
        approved?.DeleteValue(Name, false);
    }
}
