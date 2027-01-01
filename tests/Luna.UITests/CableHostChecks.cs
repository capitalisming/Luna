using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Luna.App;
using Luna.App.Presentation;
using Luna.Core;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// The real DesktopHost around a cable beside the receiver and around settings that arrive late.
internal static class CableHostChecks
{
    private static readonly Sound Complete = Ui.Headset(Ui.Make());
    private static readonly Sound Nothing = new(null, null, null, null, null, null);

    private sealed class Headset : ISoundBackend, ISoundSession
    {
        public Sound Current = Complete;
        public bool? Linked = true;
        public Fault Issue;
        public int Collections = 4;
        public int Reads, Checks;

        private Reading Snapshot() => Linked == true
            ? new(true, Ui.Can(Current), 83, Sound: Current)
            : new(Linked, new(), Sound: Nothing, Issue: Issue);

        public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DeviceIdentity>>(
                [new(1, 1, "test", "test", "model", "cable", Transport.UsbHid, Collections)]);
        // Opening a real receiver takes a moment, so the host sees the connection being made.
        public async Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token)
        {
            await Task.Delay(30, token);
            return this;
        }
        public Task<Reading> ReadAsync(CancellationToken token) { Reads++; return Task.FromResult(Snapshot()); }
        public Task<Reading> CheckLinkAsync(CancellationToken token) { Checks++; return Task.FromResult(Snapshot()); }
        public Task<Reading> ReadCurveAsync(CancellationToken token) => Task.FromResult(Snapshot());
        public Task<Reading> SubmitAsync(Change change, CancellationToken token) => throw new InvalidOperationException();
        public Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token) => throw new InvalidOperationException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void WiredWithoutLink() => (Linked, Issue) = (null, Fault.Wired);
    }

    // The polling timer has no observable effect short of waiting for it, so it is read by reflection.
    private sealed record Rig(DesktopHost Host, Headset Headset, DispatcherTimer Monitor)
    {
        internal double Seconds => Monitor.Interval.TotalSeconds;

        internal async Task ConnectAsync()
        {
            await Host.RefreshAsync();
            await Dispatcher.Yield(DispatcherPriority.Background);
        }

        // Lets the pending timer run now instead of after seconds, and waits for what it schedules.
        internal async Task TickAsync()
        {
            Require(Monitor.IsEnabled, "nothing is scheduled");
            int before = Headset.Reads + Headset.Checks;
            Monitor.Stop();
            Monitor.Interval = TimeSpan.FromMilliseconds(1);
            Monitor.Start();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (Headset.Reads + Headset.Checks == before)
            {
                Require(clock.Elapsed < TimeSpan.FromSeconds(5), "the timer asked the headset nothing");
                await Task.Delay(10);
            }
            await Task.Delay(100);
        }

        internal void Expect(double seconds, string when) =>
            Require(Monitor.IsEnabled && Seconds == seconds,
                $"{when}: {(Monitor.IsEnabled ? $"next check in {Seconds} s" : "no check scheduled")}, not {seconds} s");
    }

    internal static void Run(Window window, Action<bool, string> check)
    {
        void Case(string name, Func<Rig, Task> body, bool visible = false) =>
            Cases.Run(check, "cable and wake: " + name, () => Scenario(body, visible)).GetAwaiter().GetResult();

        Case("a cable beside the receiver shows Wired and polling goes on until the link is back", async rig =>
        {
            rig.Headset.WiredWithoutLink();
            await rig.ConnectAsync();
            Require(rig.Host.State is { Status: Connection.Unavailable, Error: Fault.Wired }, "state " + rig.Host.State.Error);
            Require(rig.Monitor.IsEnabled && rig.Seconds is > 0 and <= 15, "no polling while the receiver is present");
            await rig.TickAsync();
            Require(rig.Host.State.Error == Fault.Wired && rig.Monitor.IsEnabled, "polling stopped after one look");

            (rig.Headset.Linked, rig.Headset.Issue) = (false, Fault.None); // The cable is pulled out.
            await rig.TickAsync();
            Require(rig.Host.State.Error == Fault.LinkLost && rig.Monitor.IsEnabled, "state " + rig.Host.State.Error);
            rig.Headset.Linked = true;
            await rig.TickAsync();
            Require(rig.Host.State is { Status: Connection.Connected, Error: Fault.None }, "the link did not come back by itself");
        });

        Case("a cable without the receiver is not polled", async rig =>
        {
            rig.Headset.Collections = 1;
            rig.Headset.WiredWithoutLink();
            await rig.ConnectAsync();
            Require(rig.Host.State is { Status: Connection.Unavailable, Error: Fault.Wired }, "state " + rig.Host.State.Error);
            Require(!rig.Monitor.IsEnabled, $"polled every {rig.Seconds} s");
        });

        foreach (var (visible, normal) in new[] { (false, 25), (true, 8) })
            Case($"missing settings get three checks 2 s apart, then every {normal} s", async rig =>
            {
                rig.Headset.Current = Nothing;
                await rig.ConnectAsync();
                for (int number = 1; number <= 3; number++)
                {
                    rig.Expect(2, $"before check {number}");
                    await rig.TickAsync();
                }
                Require(rig.Headset.Checks == 3, $"{rig.Headset.Checks} checks, not 3");
                rig.Expect(normal, "after the third check");
                await rig.TickAsync();
                rig.Expect(normal, "after the fourth check");
            }, visible);

        foreach (var (name, partial) in new (string, Func<Sound, Sound>)[]
        {
            ("equalizer", s => s with { Eq = null }),
            ("indicator", s => s with { Led = null }),
            ("firmware", s => s with { Firmware = null })
        })
            Case($"only the {name} missing is checked after 2 s, and after 25 s once it is read", async rig =>
            {
                rig.Headset.Current = partial(Complete);
                await rig.ConnectAsync();
                rig.Expect(2, "after connecting");
                rig.Headset.Current = Complete;
                await rig.TickAsync();
                rig.Expect(25, "after everything was read");
            });

        Case("complete settings without Windows levels keep the normal interval", async rig =>
        {
            await rig.ConnectAsync();
            rig.Expect(25, "after connecting");
        });

        Case("an explicit refresh starts the three quick checks again", async rig =>
        {
            rig.Headset.Current = Nothing;
            await rig.ConnectAsync();
            for (int i = 0; i < 4; i++) await rig.TickAsync();
            await rig.ConnectAsync();
            for (int number = 1; number <= 3; number++)
            {
                rig.Expect(2, $"before check {number} of the new connection");
                await rig.TickAsync();
            }
            rig.Expect(25, "after the third check of the new connection");
        });

        Case("a reconnect after a lost link starts the three quick checks again", async rig =>
        {
            rig.Headset.Current = Nothing;
            await rig.ConnectAsync();
            for (int i = 0; i < 4; i++) await rig.TickAsync();
            rig.Headset.Linked = false;
            await rig.TickAsync();
            Require(rig.Host.State.Error == Fault.LinkLost, "state " + rig.Host.State.Error);
            rig.Headset.Linked = true;
            await rig.TickAsync();
            for (int number = 1; number <= 3; number++)
            {
                rig.Expect(2, $"before check {number} after the reconnect");
                await rig.TickAsync();
            }
            rig.Expect(25, "after the third check after the reconnect");
        });

        Texts(window, check);
    }

    private static void Texts(Window window, Action<bool, string> check)
    {
        var languages = new[] { "en", "ru", "zh" };
        void Case(string name, Action body) => Cases.Run(check, "cable and wake: " + name, body).GetAwaiter().GetResult();

        Case("EqUnavailable has three different texts", () =>
        {
            var texts = languages.Select(language => Words.Get("EqUnavailable", language)).ToArray();
            Require(Words.Keys.Contains("EqUnavailable") && texts.All(t => !string.IsNullOrWhiteSpace(t)) &&
                texts.Distinct().Count() == 3, string.Join(" | ", texts));
        });

        foreach (var language in languages)
        {
            Case($"{language}: the unread equalizer text fits at 640x470", () =>
            {
                var ui = new Ui(window, language);
                ui.Publish(Ui.Connected(Complete with { Eq = null }));
                window.Width = 640;
                window.Height = 470;
                ui.Select("DeviceTab");
                var text = ui.Get<TextBlock>("UnavailableText");
                var scroller = ui.Get<ScrollViewer>("Scroller");
                Require(text.IsVisible && text.Text == Words.Get("EqUnavailable", language), "shown: " + text.Text);
                var box = text.TransformToAncestor(scroller).TransformBounds(new Rect(text.RenderSize));
                // A wrapped block is as high as its text needs, unless the layout clipped it.
                var clip = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(text);
                Require(clip == null && box.Left >= 0 && box.Right <= scroller.ActualWidth + .5 && box.Top >= 0 &&
                    box.Bottom <= scroller.ActualHeight + .5 && scroller.ScrollableWidth <= .5,
                    $"text at {box} in {scroller.ActualWidth:F0}x{scroller.ActualHeight:F0}, clipped {clip != null}");
            });

            Case($"{language}: a cable beside the receiver shows the cable texts", () =>
            {
                var ui = new Ui(window, language);
                ui.Publish(new(Connection.Unavailable,
                    new(0x35D8, 0x0133, "Test", "Test", "test", "test", Transport.UsbHid, 4),
                    Error: Fault.Wired, Endpoints: Nothing));
                ui.Select("DeviceTab");
                var shown = new[] { "Status", "UnavailableText", "UnavailableHelp" }
                    .Select(name => ui.Get<TextBlock>(name).Text).ToArray();
                string title = Words.Get("Wired", language);
                Require(shown[0] == title && shown[2] == Words.Get("WiredHelp", language), string.Join(" | ", shown));
                // The sound page has no settings to show, so its title is the status itself.
                Require(shown[1] == title, "sound page title: " + shown[1]);
            });
        }
    }

    // DesktopHost belongs to the UI thread, so each scenario runs on a pumping dispatcher.
    private static void Scenario(Func<Rig, Task> body, bool visible)
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("luna-cable-");
        var frame = new DispatcherFrame();
        // Off screen. A visible window is checked more often than a hidden one.
        var window = visible ? new Window
        {
            ShowInTaskbar = false, ShowActivated = false, Width = 640, Height = 470,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = SystemParameters.VirtualScreenLeft - 1500
        } : new Window();
        async Task RunAsync()
        {
            try
            {
                if (visible) window.Show();
                var store = new LocalStore(folder.FullName);
                var headset = new Headset();
                var host = new DesktopHost(window, store, await store.LoadAsync("en"), new LocalLog(folder.FullName), Ui.Registry(headset));
                try
                {
                    var field = typeof(DesktopHost).GetField("monitor", BindingFlags.Instance | BindingFlags.NonPublic)
                        ?? throw new InvalidOperationException("DesktopHost has no monitor timer");
                    await body(new(host, headset, (DispatcherTimer)field.GetValue(host)!)).WaitAsync(TimeSpan.FromSeconds(15));
                }
                finally { await host.StopAsync(null); }
            }
            finally { frame.Continue = false; }
        }
        try
        {
            var run = window.Dispatcher.InvokeAsync(RunAsync).Task.Unwrap();
            Dispatcher.PushFrame(frame);
            run.GetAwaiter().GetResult();
        }
        finally
        {
            window.Close();
            folder.Delete(true);
        }
    }
}
