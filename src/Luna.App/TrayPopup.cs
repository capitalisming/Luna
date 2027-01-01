using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Luna.App.Presentation;
using Forms = System.Windows.Forms;

namespace Luna.App;

/// <summary>The panel next to the tray icon. It closes like a menu as soon as something else gets the focus.</summary>
internal sealed class TrayPopup
{
    private readonly Window window;
    private readonly TrayPanel panel;
    private readonly Dashboard dashboard;
    private System.Drawing.Point anchor;
    private bool closing;
    public bool IsOpen => window.IsVisible;

    public TrayPopup(Dashboard dashboard, Action open, Action exit)
    {
        this.dashboard = dashboard;
        panel = dashboard.CreateTrayPanel(() => { Hide(); open(); }, () => { Hide(); exit(); });
        window = new Window
        {
            Title = "Luna", Content = panel, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Topmost = true, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.Manual
        };
        window.SourceInitialized += (_, _) => WindowMaterial.Round(new WindowInteropHelper(window).Handle);
        window.Deactivated += (_, _) => Hide();
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Hide(); } };
        window.SizeChanged += (_, _) => Place();
        window.Closing += (_, e) =>
        {
            // Alt+F4 only hides it, the panel is used again.
            if (closing) return;
            e.Cancel = true;
            Hide();
        };
    }

    public async void Open()
    {
        dashboard.RefreshTrayPanel();
        anchor = Forms.Cursor.Position;
        // Its size is known only after the first layout, so it appears off screen first.
        window.Left = window.Top = -32000;
        window.Show();
        Place();
        window.Activate();
        await panel.Opened();
    }

    public void Close()
    {
        closing = true;
        window.Close();
    }

    private void Hide()
    {
        if (window.IsVisible) window.Hide();
    }

    private void Place()
    {
        nint handle = new WindowInteropHelper(window).Handle;
        if (!window.IsVisible || !GetWindowRect(handle, out var rect)) return;
        const int gap = 8;
        var area = Forms.Screen.FromPoint(anchor).WorkingArea;
        int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
        SetWindowPos(handle, 0, Math.Max(area.Left, Math.Min(anchor.X - width / 2, area.Right - width - gap)),
            Math.Max(area.Top, Math.Min(anchor.Y, area.Bottom - gap) - height), 0, 0, 0x15); // Keep size, order and focus.
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, int flags);
}
