using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Luna.App;
using Luna.App.Presentation;
using Luna.Core;
using static Luna.UITests.Cases;

namespace Luna.UITests;

// The real DesktopHost over two headsets of the same model that hold the same settings.
internal static class DeviceSwitchChecks
{
    private sealed class Headset(string id, string? key = null)
    {
        public DeviceIdentity Identity = new(1, 1, "test", "test", "model", id, Transport.UsbHid, 4) { StableKey = key ?? "key-" + id };
        public Sound Sound = Ui.Headset(Ui.Make());
        public bool Attached = true;
        public int Checks;
        public TaskCompletionSource? Gate;
        public readonly TaskCompletionSource Submitted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Fault Failure;
        public readonly List<Change> Changes = [];
    }

    private sealed class Receivers(params Headset[] all) : ISoundBackend
    {
        public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DeviceIdentity>>([.. all.Where(h => h.Attached).Select(h => h.Identity)]);
        public Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token) =>
            Task.FromResult<IDeviceSession>(new Session(all.Single(h => h.Identity == device)));
    }

    private sealed class Session(Headset headset) : ISoundSession
    {
        private Reading Now() => headset.Attached ? new(true, Ui.Can(headset.Sound), 83, Sound: headset.Sound) : throw new DeviceException(Fault.Removed);
        public Task<Reading> ReadAsync(CancellationToken token) => Task.FromResult(Now());
        public Task<Reading> CheckLinkAsync(CancellationToken token) { headset.Checks++; return Task.FromResult(Now()); }
        public Task<Reading> ReadCurveAsync(CancellationToken token) => Task.FromResult(Now());
        public async Task<Reading> SubmitAsync(Change change, CancellationToken token)
        {
            headset.Changes.Add(change);
            headset.Submitted.TrySetResult();
            if (headset.Gate != null) await headset.Gate.Task.WaitAsync(token);
            if (headset.Failure != Fault.None) throw new DeviceException(headset.Failure);
            headset.Sound = change switch
            {
                SetCurve c => headset.Sound with { Eq = c.Value },
                SetEnc c => headset.Sound with { Enc = c.Value },
                SetGain c => headset.Sound with { Gain = c.Value },
                _ => throw new InvalidOperationException()
            };
            return Now();
        }
        public Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token) => throw new InvalidOperationException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Rig(string folder, Window window)
    {
        public Headset A = new("a"), B = new("b");
        public DesktopHost Host = null!;
        public async Task StartAsync()
        {
            var store = new LocalStore(folder);
            Host = new DesktopHost(window, store, await store.LoadAsync("en"), new LocalLog(folder), Ui.Registry(new Receivers(A, B)));
            await Host.RefreshAsync();
            await UntilAsync(() => Host.Devices.Count == new[] { A, B }.Count(h => h.Attached) &&
                Host.Devices.All(d => d.State.Status == Connection.Connected), "both connect");
        }
        public async Task RestartAsync()
        {
            await Host.StopAsync(null);
            await StartAsync();
        }
        public string Active => Host.Devices.Single(d => d.Active).InstanceId;
        public Sound Shown => Host.State.Confirmed!.Sound!;
    }

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        for (int i = 0; !condition(); i++)
        {
            Require(i < 200, "never happened: " + what);
            await Task.Delay(10);
        }
    }

    private static async Task<Fault> Outcome(Task task)
    {
        try { await task; return Fault.None; }
        catch (DeviceException e) { return e.Fault; }
    }

    internal static void Run(Window window, Action<bool, string> check)
    {
        void Case(string name, Func<Rig, Task> body) => Cases.Run(check, "two headsets: " + name, () => Scenario(body));

        Case("a driver that never returns does not hold up the exit, and the settings are saved", async rig =>
        {
            var folder = System.IO.Directory.CreateTempSubdirectory("luna-exit-");
            var stuck = new Stuck();
            try
            {
                var store = new LocalStore(folder.FullName);
                var host = new DesktopHost(new Window(), store, await store.LoadAsync("en"), new LocalLog(folder.FullName), Ui.Registry(stuck));
                var search = host.RefreshAsync();
                await stuck.Opened.Task;
                var stop = host.StopAsync(new Placement(11, 12, 913, 714), TimeSpan.FromMilliseconds(300));
                Require(await Task.WhenAny(stop, Task.Delay(3000)) == stop, "still waiting");
                Require(!search.IsCompleted, "the driver was not stuck");
                var saved = await new LocalStore(folder.FullName).LoadAsync("en");
                Require(saved.Data.Window?.Width == 913, "not saved: " + saved.Data);
                stuck.Opening.SetException(new DeviceException(Fault.Removed));
                await Outcome(search);
                // The exit that was not waited for ends now and writes its last log line. Until then the file is in use.
                string log = System.IO.Path.Combine(folder.FullName, "events.log");
                await UntilAsync(() =>
                {
                    try { using var file = new System.IO.StreamReader(System.IO.File.Open(log, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None)); return file.ReadToEnd().Contains(" Exit"); }
                    catch (System.IO.IOException) { return false; }
                }, "the late exit ends");
            }
            finally { folder.Delete(true); }
        });
        Case("a change made for A is refused after switching to B, although both hold the same", async rig =>
        {
            var change = new SetEnc(rig.Shown, true) { Target = rig.Host.State.Target };
            await rig.Host.SelectDeviceAsync("b");
            Require(rig.Active == "b" && await Outcome(rig.Host.SubmitAsync(change)) == Fault.Invalid, "accepted");
            Require(rig.A.Changes.Count == 0 && rig.B.Changes.Count == 0, "sent");
        });
        Case("a change without a target is refused", async rig =>
        {
            Require(await Outcome(rig.Host.SubmitAsync(new SetEnc(rig.Shown, true))) == Fault.Invalid, "accepted");
            Require(rig.A.Changes.Count == 0 && rig.B.Changes.Count == 0, "sent");
        });
        Case("a write continues on A while B is shown and changed", async rig =>
        {
            rig.A.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var write = rig.Host.SubmitAsync(new SetCurve(rig.Shown, Ui.Make(-4)) { Target = rig.Host.State.Target });
            await rig.A.Submitted.Task;
            await rig.Host.SelectDeviceAsync("b");
            Require(!write.IsCompleted && !rig.Host.State.Saving && !rig.Host.CurveChanged, "B shows the work of A");
            await rig.Host.SubmitAsync(new SetEnc(rig.Shown, true) { Target = rig.Host.State.Target });
            await rig.Host.DevicesChangedAsync();
            rig.A.Gate.SetResult();
            await write;
            Require(rig.A.Changes is [SetCurve] && rig.B.Changes is [SetEnc], "mixed up");
            Require(rig.B.Sound.Eq == Ui.Make() && rig.Host.State.Confirmed!.Sound!.Eq == Ui.Make(), "the curve of A reached B");
            await rig.Host.SelectDeviceAsync("a");
            Require(rig.Shown.Eq == Ui.Make(-4) && rig.Shown.Enc == false && !rig.Host.CurveChanged, "A lost its result");
        });
        Case("different curves do not look like a change by another program", async rig =>
        {
            rig.B.Sound = Ui.Headset(Ui.Make(-9));
            await rig.Host.SelectDeviceAsync("b");
            await rig.Host.RefreshAsync();
            await rig.Host.SelectDeviceAsync("a");
            await Dispatcher.Yield(DispatcherPriority.Background);
            Require(!rig.Host.CurveChanged, "A");
            await rig.Host.SelectDeviceAsync("b");
            await Dispatcher.Yield(DispatcherPriority.Background);
            Require(!rig.Host.CurveChanged, "B");
        });
        Case("an uncertain write on A stays visible there and does not stop B", async rig =>
        {
            rig.A.Failure = Fault.Uncertain;
            await rig.Host.SubmitAsync(new SetEnc(rig.Shown, true) { Target = rig.Host.State.Target });
            await rig.Host.SelectDeviceAsync("b");
            Require(rig.Host.State is { Status: Connection.Connected, Error: Fault.None }, "B");
            await rig.Host.DevicesChangedAsync();
            await rig.Host.SelectDeviceAsync("a");
            Require(rig.Host.State.Error == Fault.Uncertain && rig.A.Changes.Count == 1, "cleared or repeated: " + rig.Host.State.Error);
        });
        Case("an uncertain write stays visible after its headset is unplugged, until a refresh", async rig =>
        {
            rig.A.Failure = Fault.Uncertain;
            await rig.Host.SubmitAsync(new SetEnc(rig.Shown, true) { Target = rig.Host.State.Target });
            rig.A.Attached = false;
            for (int i = 0; i < 3; i++) await rig.Host.DevicesChangedAsync();
            Require(rig.Active == "a" && rig.Host.State.Error == Fault.Uncertain, "gone: " + rig.Host.State);
            await rig.Host.SelectDeviceAsync("b");
            await rig.Host.RefreshAsync();
            await rig.Host.SelectDeviceAsync("a");
            Require(rig.Host.State.Error == Fault.Uncertain, "cleared by a refresh of B");
            await rig.Host.RefreshAsync();
            Require(rig.Active == "b" && rig.Host.Devices.Count == 1, "kept after a refresh");
        });
        Case("a failure from before sleep does not hide a later removal", async rig =>
        {
            rig.A.Failure = Fault.Uncertain;
            await rig.Host.SubmitAsync(new SetEnc(rig.Shown, true) { Target = rig.Host.State.Target });
            await rig.Host.SelectDeviceAsync("b");
            await rig.Host.PowerAsync(true);
            await rig.Host.PowerAsync(false);
            await UntilAsync(() => rig.Host.Devices.All(d => d.State.Status == Connection.Connected), "both resume");
            await rig.Host.SelectDeviceAsync("a");
            int checks = rig.A.Checks;
            await rig.Host.DevicesChangedAsync();
            Require(rig.A.Checks > checks, "A is no longer checked");
        });
        Cases.Run(check, "two headsets: a curve refused on A is not offered as a draft on B", () =>
        {
            var ui = new Ui(window);
            var shown = ui.Host.State with { Session = new(1) };
            ui.Publish(shown);
            ui.Editor.Stage(Ui.Make(-7));
            ui.Host.SubmitFailure = new DeviceException(Fault.Changed);
            // The user switches while A is still being read.
            ui.Host.OnSubmit = () => ui.Publish(shown with { Identity = shown.Identity! with { InstanceId = "b" }, Session = new(2) });
            ui.Click(ui.Field<Button>("Remember"));
            Require(ui.Host.Submitted.Count == 1 && ui.Editor.ToCurve() == Ui.Make(), "B shows the curve of A");
        });
        Case("unplugging B leaves A connected, unplugging A moves to B", async rig =>
        {
            var before = rig.Host.State.Target;
            rig.B.Attached = false;
            await rig.Host.DevicesChangedAsync();
            Require(rig.Active == "a" && rig.Host.Devices.Count == 1 && rig.Host.State.Target == before, "A was disturbed");
            rig.B.Attached = true;
            await rig.Host.DevicesChangedAsync();
            await UntilAsync(() => rig.Host.Devices.Count == 2, "B returns");
            rig.A.Attached = false;
            await rig.Host.DevicesChangedAsync();
            Require(rig.Host.State.Error == Fault.Removed, "the loss has to be shown first");
            await rig.Host.DevicesChangedAsync();
            Require(rig.Active == "b" && rig.Host.State.Status == Connection.Connected, "B not used");
        });
        Case("sleep and resume reconnect both", async rig =>
        {
            await rig.Host.SelectDeviceAsync("b");
            await rig.Host.PowerAsync(true);
            Require(rig.Host.Devices.All(d => d.State.Status == Connection.Suspended), "awake");
            await rig.Host.PowerAsync(false);
            await UntilAsync(() => rig.Host.Devices.All(d => d.State.Status == Connection.Connected), "both resume");
            Require(rig.Active == "b" && rig.A.Changes.Count + rig.B.Changes.Count == 0, "selection lost or replayed");
        });
        Case("name, alert and choice belong to one unit and survive a restart", async rig =>
        {
            await rig.Host.SelectDeviceAsync("b");
            await rig.Host.ConfigureDeviceAsync("b", " Дом 家 ", false);
            Require(rig.Host.Alerts is { Name: "Дом 家", LowBattery: false }, "not applied");
            await rig.RestartAsync();
            Require(rig.Active == "b" && rig.Host.Alerts is { Name: "Дом 家", LowBattery: false }, "not restored");
            await rig.Host.SelectDeviceAsync("a");
            Require(rig.Host.Alerts is { Name: "test", LowBattery: true }, "A took the settings of B");
            Require(await Outcome(Task.Run(async () => await rig.Host.ConfigureDeviceAsync("a", new string('x', 65), null))) == Fault.Invalid, "long name");
        });
        Case("units with one key cannot be named, and say so", async rig =>
        {
            Require(rig.Host.Devices.All(d => !d.KeyShared), "different keys");
            (rig.A, rig.B) = (new("a", "same"), new("b", "same"));
            await rig.RestartAsync();
            Require(rig.Host.Devices.Count == 2 && rig.Host.Devices.All(d => d.KeyShared), "not marked");
            bool refused = false;
            try { await rig.Host.ConfigureDeviceAsync("a", "Desk", null); }
            catch (DeviceException e) { refused = e.Fault == Fault.Unsupported; }
            Require(refused, "named");
        });
        Cases.Run(check, "a device name becomes a valid file name", () =>
            Require(DesktopHost.EqFileName("GM01 Pro") == "GM01 Pro EQ" && DesktopHost.EqFileName("A/B: 1?") == "A_B_ 1_ EQ" &&
                DesktopHost.EqFileName("") == "EQ", DesktopHost.EqFileName("A/B: 1?")));
        Case("the dashboard names the device of the change", async rig =>
        {
            var view = new Dashboard(rig.Host);
            await rig.Host.SelectDeviceAsync("b");
            // Without a window the view does not follow the host by itself.
            view.RefreshTrayPanel();
            ((CheckBox)view.FindName("Enc")).IsChecked = true;
            await rig.B.Submitted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Require(rig.B.Changes is [SetEnc { Target.InstanceId: "b" }] && rig.A.Changes.Count == 0, "wrong device");
        });
        // The next three were found and written by the independent review of this change.
        Case("a draft made on A is not applied to B with an equal curve", async rig =>
        {
            var view = new Dashboard(rig.Host);
            view.RefreshTrayPanel();
            var editor = (BandEditor)view.FindName("Editor");
            editor.Stage(Ui.Make(-7));
            Require(((Button)editor.FindName("Undo")).IsEnabled, "no draft on A");
            await rig.Host.SelectDeviceAsync("b");
            view.RefreshTrayPanel();
            Require(editor.ToCurve() == rig.B.Sound.Eq && !((Button)editor.FindName("Undo")).IsEnabled, "B shows the draft or history of A");
            ((Button)editor.FindName("Remember")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(50);
            Require(!rig.B.Changes.OfType<SetCurve>().Any(c => c.Value == Ui.Make(-7)) && rig.A.Changes.Count == 0, "sent");
        });
        Case("a draft for a headset is not offered to another one in the same port", async rig =>
        {
            var view = new Dashboard(rig.Host);
            view.RefreshTrayPanel();
            var editor = (BandEditor)view.FindName("Editor");
            editor.Stage(Ui.Make(-7));
            Require(((Button)editor.FindName("Undo")).IsEnabled, "no draft");
            rig.B.Attached = false; // Otherwise it would become the active one.
            rig.A.Identity = rig.A.Identity with { StableKey = "key-other" };
            rig.A.Sound = rig.A.Sound with { Eq = Ui.Make(-3) };
            await rig.Host.DevicesChangedAsync();
            await UntilAsync(() => rig.Host.State is { Status: Connection.Connected, Identity.StableKey: "key-other" }, "the other headset connects");
            view.RefreshTrayPanel();
            Require(editor.ToCurve() == rig.A.Sound.Eq && !((Button)editor.FindName("Undo")).IsEnabled, "shows the draft or history of the first headset");
            await rig.Host.VerifyCurveAsync();
            Require(!rig.Host.CurveChanged, "another program is blamed for the curve of another headset");
        });
        Case("a change that sleep overtakes is reported as not sent", async rig =>
        {
            var change = new SetEnc(rig.Shown, true) { Target = rig.Host.State.Target };
            // Holds the change before it can reach the session.
            using System.Threading.ManualResetEventSlim held = new(), go = new();
            var manager = (DeviceManager)typeof(DesktopHost).GetField("manager", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(rig.Host)!;
            manager.Changed += () => { if (manager.State.Saving) { held.Set(); go.Wait(3000); } };
            var write = rig.Host.SubmitAsync(change);
            await Task.Run(() => held.Wait(3000));
            var sleep = rig.Host.PowerAsync(true);
            go.Set();
            bool cancelled = false;
            try { await write; }
            catch (OperationCanceledException) { cancelled = true; }
            await sleep;
            Require(cancelled && rig.A.Changes.Count == 0 && rig.Host.State.Status == Connection.Suspended, $"cancelled {cancelled}, {rig.A.Changes.Count} changes");
        });
        Case("a draft drawn before a switch that is not on screen yet is refused", async rig =>
        {
            var view = new Dashboard(rig.Host);
            view.RefreshTrayPanel();
            var editor = (BandEditor)view.FindName("Editor");
            editor.Stage(Ui.Make(-7));
            await rig.Host.SelectDeviceAsync("b");
            ((Button)editor.FindName("Remember")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(50);
            Require(rig.A.Changes.Count == 0 && rig.B.Changes.Count == 0, "sent");
        });
        Case("high gain confirmed for A does not reach B", async rig =>
        {
            foreach (var headset in new[] { rig.A, rig.B }) headset.Sound = headset.Sound with { Gain = OutputGain.Mid };
            await rig.Host.SelectDeviceAsync("b");
            await rig.Host.RefreshAsync();
            await rig.Host.SelectDeviceAsync("a");
            await rig.Host.RefreshAsync();
            var view = new Dashboard(rig.Host);
            // The dialog pumps messages, so the active device can change under it.
            view.Confirm = (_, _) => { _ = rig.Host.SelectDeviceAsync("b"); view.RefreshTrayPanel(); return true; };
            ((ComboBox)view.FindName("Output")).SelectedIndex = (int)OutputGain.High;
            await Task.Delay(50);
            Require(rig.Active == "b" && rig.A.Changes.Count == 0 && rig.B.Changes.Count == 0, "sent");
        });
        Case("a change without a target is refused after A was replaced by B", async rig =>
        {
            rig.B.Attached = false;
            await rig.Host.DevicesChangedAsync();
            var change = new SetEnc(rig.Shown, true);
            (rig.A.Attached, rig.B.Attached) = (false, true);
            await rig.Host.DevicesChangedAsync();
            await rig.Host.DevicesChangedAsync();
            Require(rig.Active == "b" && rig.Host.Devices.Count == 1 && rig.Host.State.Status == Connection.Connected, "B alone");
            Require(await Outcome(rig.Host.SubmitAsync(change)) == Fault.Invalid && rig.B.Changes.Count == 0, "sent");
        });
    }

    // DesktopHost belongs to the UI thread, so each scenario runs on a pumping dispatcher.
    private sealed class Stuck : ISoundBackend
    {
        public readonly TaskCompletionSource<IDeviceSession> Opening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DeviceIdentity>>([new(1, 1, "test", "test", "model", "x", Transport.UsbHid, 4)]);
        public Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token)
        {
            Opened.TrySetResult();
            return Opening.Task;
        }
    }

    private static void Scenario(Func<Rig, Task> body)
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("luna-switch-");
        var frame = new DispatcherFrame();
        var window = new Window();
        async Task RunAsync()
        {
            try
            {
                var rig = new Rig(folder.FullName, window);
                await rig.StartAsync();
                try { await body(rig).WaitAsync(TimeSpan.FromSeconds(10)); }
                finally { await rig.Host.StopAsync(null); }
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
