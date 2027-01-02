using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Luna.App;
using Luna.App.Presentation;
using Luna.Core;

namespace Luna.UITests;

// Takes pictures of the real window for a person to look at. Every device in them is synthetic.
// Luna.UITests --gallery <folder> [part of a name]. The window stays behind all others and is drawn from its own surface.
// Only the pictures of the glass need the screen. They put the window over a backdrop of its own for a moment, and
// nothing is saved unless every sampled point belongs to this process.
internal static class Gallery
{
    internal sealed class Device(DeviceIdentity identity, Reading reading)
    {
        public readonly DeviceIdentity Identity = identity;
        public Reading Reading = reading;
        public Fault Fault;
    }

    private sealed class Backend(Device device) : ISoundBackend
    {
        public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DeviceIdentity>>([device.Identity]);
        public Task<IDeviceSession> OpenAsync(DeviceIdentity identity, CancellationToken token) =>
            Task.FromResult<IDeviceSession>(new Session(device));
    }

    private sealed class Session(Device device) : ISoundSession
    {
        private Task<Reading> Now() => device.Fault == Fault.None ? Task.FromResult(device.Reading)
            : Task.FromException<Reading>(new DeviceException(device.Fault));
        public Task<Reading> ReadAsync(CancellationToken token) => Now();
        public Task<Reading> CheckLinkAsync(CancellationToken token) => Now();
        public Task<Reading> ReadCurveAsync(CancellationToken token) => Now();
        public Task<Reading> SubmitAsync(Change change, CancellationToken token) => throw new DeviceException(Fault.Denied);
        public Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token) => throw new DeviceException(Fault.Unsupported);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static readonly Curve Warm = new([new(Shape.Peak, 26, .65, 1.6), new(Shape.Peak, 55, .75, 1.8), new(Shape.Peak, 110, 1, .3),
        new(Shape.Peak, 230, .8, -1.1), new(Shape.Peak, 460, 1, .2), new(Shape.Peak, 930, 1, .55), new(Shape.Peak, 2000, 1.4, 2.5),
        new(Shape.Peak, 4100, 1, .7), new(Shape.Peak, 8800, 1, .2), new(Shape.Peak, 16500, 1, 0)], -4.5);

    private static (DeviceAdapter, Device) Make(string model, string name, DeviceKind kind, Transport transport, Sound? sound,
        DeviceCapabilities? can = null, int? battery = null)
    {
        var identity = new DeviceIdentity(1, 1, "MOONDROP", name, model, model + "-1", transport, 4) { StableKey = "key-" + model };
        var device = new Device(identity, new(true, can ?? Ui.Can(sound!), battery, Sound: sound));
        return (new(new(model, "MOONDROP", name, kind, EqualizerLimits.TenBand), new Backend(device)), device);
    }

    internal static (DeviceAdapter, Device) Headset() => Make("gm01", "GM01 Pro", DeviceKind.Headset, Transport.UsbHid,
        Ui.Headset(Warm) with { Playback = new(.42f, false), Microphone = new(.8f, false) }, battery: 76);
    // A virtual model without microphone, battery, prompts or light.
    internal static (DeviceAdapter, Device) Iem() => Make("virtual.iem", "Virtual DSP IEM", DeviceKind.DspIem, Transport.UsbHid,
        new("2.0", Ui.Make(-3, 0), null, null, null, null),
        new(Support.Unsupported, Support.Unsupported, Support.Supported, Support.Unsupported, Support.Unsupported, Support.Unsupported, Support.Unsupported));
    internal static (DeviceAdapter, Device) Wireless() => Make("virtual.tws", "Virtual TWS", DeviceKind.TrueWireless, Transport.BluetoothLe,
        new("1.0", Ui.Make(-2, 0), null, null, null, null),
        new(Support.Supported, Support.Unsupported, Support.Restricted, Support.Unsupported, Support.Unsupported, Support.Unsupported, Support.Unsupported), 54);

    // DesktopHost offers the page if the inspector of the registry makes reports too.
    private sealed class Inspector : DiagnosticsUiChecks.Inspector, IDeviceInspector
    {
        public Task<IReadOnlyList<UnknownDevice>> InspectAsync(CancellationToken token) => Task.FromResult<IReadOnlyList<UnknownDevice>>([]);
    }

    internal sealed class Stage(Window window, Dashboard view, DesktopHost host, string folder, string filter)
    {
        public Dashboard View => view;
        public DesktopHost Host => host;
        public T Get<T>(string name) where T : FrameworkElement => (T)view.FindName(name);
        public T Field<T>(string name) where T : FrameworkElement => (T)Get<BandEditor>("Editor").FindName(name);
        public void Tab(string name) => Get<RadioButton>(name).IsChecked = true;
        public void Size(double width, double height) => (window.Width, window.Height) = (width, height);
        public void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

        public async Task ShootAsync(string name, bool glass = false, Action? onTop = null)
        {
            if (!name.Contains(filter, StringComparison.OrdinalIgnoreCase)) return;
            nint handle = new WindowInteropHelper(window).Handle;
            string file = System.IO.Path.Combine(folder, name + ".png");
            if (glass)
            {
                Backdrop.Show();
                // The last one to become topmost is in front.
                Backdrop.Topmost = true;
                window.Topmost = true;
                // Draws the window as active without taking the keyboard from anyone.
                SendMessageW(handle, 0x86, 1, 0);
            }
            if (glass) onTop?.Invoke();
            // Long enough for a transition and for DWM to draw the backdrop.
            await Task.Delay(glass ? 450 : 230);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            GetWindowRect(handle, out var rect);
            bool saved = !glass || Mine(rect);
            if (saved) Capture(rect, file, glass ? 0 : handle);
            if (glass)
            {
                Backdrop.Topmost = window.Topmost = false;
                Backdrop.Hide();
                Back(window);
            }
            Console.WriteLine(saved ? name : name + " not taken, another window is in front");
        }
    }

    private static void Back(Window window) => SetWindowPos(new WindowInteropHelper(window).Handle, 1, 0, 0, 0, 0, 0x13);

    private static bool Mine(Rect32 rect)
    {
        for (int i = 1; i < 20; i++)
            for (int j = 1; j < 20; j++)
            {
                var point = new Point32 { X = rect.Left + (rect.Right - rect.Left) * i / 20, Y = rect.Top + (rect.Bottom - rect.Top) * j / 20 };
                _ = GetWindowThreadProcessId(WindowFromPoint(point), out int process);
                if (process != Environment.ProcessId) return false;
            }
        return true;
    }

    private static void Capture(Rect32 rect, string file, nint own)
    {
        int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
        nint screen = GetDC(0), memory = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, width, height);
        try
        {
            nint old = SelectObject(memory, bitmap);
            if (own != 0) PrintWindow(own, memory, 2);
            else BitBlt(memory, 0, 0, width, height, screen, rect.Left, rect.Top, 0x00CC0020);
            SelectObject(memory, old);
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(source));
            using var stream = System.IO.File.Create(file);
            png.Save(stream);
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(memory);
            _ = ReleaseDC(0, screen);
        }
    }

    // Stands in for a wallpaper: calm, dark or as busy as a photo.
    private static Brush Wallpaper(string kind)
    {
        if (kind == "light") return new LinearGradientBrush(Color.FromRgb(226, 229, 226), Color.FromRgb(174, 184, 186), 60);
        if (kind == "dark") return new LinearGradientBrush(Color.FromRgb(18, 24, 31), Color.FromRgb(46, 52, 60), 60);
        var group = new DrawingGroup();
        Color[] colors = [Color.FromRgb(214, 74, 40), Color.FromRgb(20, 96, 168), Color.FromRgb(246, 190, 50), Color.FromRgb(18, 120, 84), Colors.White, Colors.Black];
        for (int i = 0; i < 48; i++)
            group.Children.Add(new GeometryDrawing(new SolidColorBrush(colors[i * 5 % 6]), null, new RectangleGeometry(new(i % 8 * 50, i / 8 * 50, 50, 50))));
        return new DrawingBrush(group) { Stretch = Stretch.UniformToFill };
    }

    internal static int Run(string folder, string filter)
    {
        System.IO.Directory.CreateDirectory(folder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int code = 1;
        app.Startup += async (_, _) =>
        {
            try { await GalleryScenes.RunAsync((devices, scene) => SceneAsync(folder, filter, devices, scene)); code = 0; }
            catch (Exception e) { Console.WriteLine(e); }
            app.Shutdown();
        };
        app.Run();
        return code;
    }

    internal static Window Backdrop { get; } = new()
    {
        WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
        WindowStartupLocation = WindowStartupLocation.CenterScreen, Width = 1400, Height = 860
    };
    internal static void Behind(string kind) => Backdrop.Background = Wallpaper(kind);

    private static async Task SceneAsync(string folder, string filter, DeviceAdapter[] devices, Func<Stage, Task> scene)
    {
        var data = System.IO.Directory.CreateTempSubdirectory("luna-gallery-");
        var window = new Window
        {
            Title = "Luna  ·  月音", Width = 1060, Height = 620, MinWidth = 640, MinHeight = 470, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowActivated = false
        };
        window.SourceInitialized += (_, _) => Back(window);
        var store = new LocalStore(data.FullName);
        var host = new DesktopHost(window, store, await store.LoadAsync("en"), new LocalLog(data.FullName), new(devices, new Inspector()));
        try
        {
            Behind("light");
            await host.ConfigureAsync(host.Settings with { Transparency = 0 });
            await host.RefreshAsync();
            var view = new Dashboard(host);
            window.Content = view;
            WindowMaterial.Attach(window, view, host);
            window.Show();
            Back(window);
            host.Notify();
            await Task.Delay(300);
            await scene(new(window, view, host, folder, filter));
        }
        finally
        {
            window.Close();
            await host.StopAsync(null);
            data.Delete(true);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect32 { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point32 { public int X, Y; }
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point32 point);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint hwnd, out int process);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hwnd, nint dc, int flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SendMessageW(nint hwnd, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, int flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect32 rect);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint to, int x, int y, int width, int height, nint from, int left, int top, int mode);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
}
