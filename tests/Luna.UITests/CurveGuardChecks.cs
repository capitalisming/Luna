using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Luna.App;
using Luna.App.Presentation;
using Luna.Core;

namespace Luna.UITests;

// An EQ changed by another application is noticed before Luna can overwrite it.
internal static class CurveGuardChecks
{
    private static Curve Make(double gain = -1, double other = 0) => new(
        [.. new[] { 31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }
            .Select(hz => new Filter(Shape.Peak, hz, 1, hz == 2000 ? gain : hz == 8000 ? other : 0))], 0);

    private static bool Same(Curve? a, Curve b) => a != null && a.Preamp == b.Preamp && a.Bands.SequenceEqual(b.Bands);

    private static Sound NewSound(Curve? curve = null) =>
        new("1.5.3", curve ?? Make(), false, true, new(true, 100, 0), OutputGain.High);

    // Device is what the headset holds. Shown is what the session last reported.
    private sealed class Headset : ISoundBackend, ISoundSession
    {
        public Sound Device = NewSound(), Shown = NewSound();
        public TaskCompletionSource? CurveGate, LinkGate, SubmitGate;
        // What the headset holds after a write that fails, and whether the receiver is unplugged.
        public Sound? Left;
        public bool Gone;
        public readonly TaskCompletionSource CurveStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource LinkStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource SubmitStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Fault CurveFault, CurveIssue, SubmitFault;
        public int Opens, Curves, Submits;

        private Reading Snapshot() => new(true, Ui.Can(Shown), 83, Sound: Shown);
        public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DeviceIdentity>>([new(1, 1, "test", "test", "model", "guard", Transport.UsbHid, 4)]);
        public Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token)
        {
            Opens++;
            return Task.FromResult<IDeviceSession>(this);
        }
        public Task<Reading> ReadAsync(CancellationToken token)
        {
            Shown = Device with { };
            return Task.FromResult(Snapshot());
        }
        public async Task<Reading> CheckLinkAsync(CancellationToken token)
        {
            LinkStarted.TrySetResult();
            if (LinkGate != null) await LinkGate.Task.WaitAsync(token);
            if (Gone) throw new DeviceException(Fault.Removed);
            // Like the real session, a link check retries an EQ that was not readable.
            if (Shown.Eq == null && Device.Eq != null) Shown = Shown with { Eq = Device.Eq };
            return Snapshot();
        }
        public async Task<Reading> ReadCurveAsync(CancellationToken token)
        {
            Curves++;
            CurveStarted.TrySetResult();
            if (CurveGate != null) await CurveGate.Task.WaitAsync(token);
            if (CurveFault != Fault.None) throw new DeviceException(CurveFault);
            if (CurveIssue != Fault.None) return new(null, new(), Issue: CurveIssue);
            if (Device.Eq == null ? Shown.Eq != null : !Same(Shown.Eq, Device.Eq)) Shown = Shown with { Eq = Device.Eq };
            return Snapshot();
        }
        public async Task<Reading> SubmitAsync(Change change, CancellationToken token)
        {
            Submits++;
            if (!ReferenceEquals(change.Expected, Shown)) throw new DeviceException(Fault.Invalid);
            SubmitStarted.TrySetResult();
            if (SubmitGate != null)
            {
                try { await SubmitGate.Task.WaitAsync(token); }
                catch (OperationCanceledException) { Device = Left ?? Device; throw; }
            }
            if (SubmitFault != Fault.None)
            {
                Device = Left ?? Device;
                throw new DeviceException(SubmitFault);
            }
            Shown = Device = change switch
            {
                SetCurve c => Shown with { Eq = c.Value },
                SetEnc c => Shown with { Enc = c.Value },
                SetLed c => Shown with { Led = c.Value },
                SetVoice c => Shown with { Prompts = Shown.Prompts! with { Enabled = c.Value } },
                SetGain c => Shown with { Gain = c.Value },
                _ => Shown
            };
            return Snapshot();
        }
        public Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token) => throw new InvalidOperationException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed record Rig(DesktopHost Host, Headset Device, Window Window, System.IO.DirectoryInfo Folder)
    {
        internal Sound Sound => Host.State.Confirmed!.Sound!;
    }

    private static async Task<Fault> Outcome(Task submit)
    {
        try { await submit; return Fault.None; }
        catch (DeviceException e) { return e.Fault; }
    }

    internal static void Run(Window window, Action<bool, string> check)
    {
        var failed = new List<string>();
        void Expect(bool ok, string name)
        {
            if (ok) check(true, name);
            else { failed.Add(name); Console.WriteLine("FAIL: " + name); }
        }
        HostChecks(Expect);
        try { DashboardChecks(window, Expect); }
        catch (Exception e) when (e is not OutOfMemoryException) { Expect(false, "dashboard: " + e.Message.Split('\n')[0]); }
        if (failed.Count > 0)
            throw new InvalidOperationException($"{failed.Count} curve guard checks failed, first: {failed[0]}");
    }

    // The age limit is real time, so all hosts are connected together and wait for it once.
    private static void HostChecks(Action<bool, string> expect)
    {
        var rigs = new List<Rig>();
        var frame = new DispatcherFrame();
        var dispatcher = Dispatcher.CurrentDispatcher;

        async Task<Rig> ConnectAsync(bool visible = false)
        {
            var folder = System.IO.Directory.CreateTempSubdirectory("luna-guard-");
            // The host raises Changed only for a visible window. This one is off screen.
            var window = visible ? new Window
            {
                ShowInTaskbar = false, ShowActivated = false, Width = 1060, Height = 620,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = SystemParameters.VirtualScreenLeft - 1500
            } : new Window();
            var store = new LocalStore(folder.FullName);
            var headset = new Headset();
            var host = new DesktopHost(window, store, await store.LoadAsync("en"), new LocalLog(folder.FullName), Ui.Registry(headset));
            var rig = new Rig(host, headset, window, folder);
            rigs.Add(rig);
            await host.RefreshAsync();
            if (host.State.Status != Connection.Connected) throw new InvalidOperationException("Fake headset not connected");
            return rig;
        }
        async Task Case(string name, Func<Task> body)
        {
            try { await body().WaitAsync(TimeSpan.FromSeconds(3)); }
            catch (Exception e) when (e is not OutOfMemoryException) { expect(false, $"{name}: {e.GetType().Name} {e.Message}"); }
        }

        async Task RunAsync()
        {
            try
            {
                var aged = new List<Rig>();
                for (int i = 0; i < 20; i++) aged.Add(await ConnectAsync());
                var dashboard = await ConnectAsync(visible: true);
                var view = new Dashboard(dashboard.Host);
                dashboard.Window.Content = view;
                dashboard.Window.Show();
                var clock = System.Diagnostics.Stopwatch.StartNew();

                await Case("fresh", async () =>
                {
                    var rig = await ConnectAsync();
                    await rig.Host.VerifyCurveAsync();
                    var outcome = await Outcome(rig.Host.SendAsync(new SetCurve(rig.Sound, Make(-2))));
                    expect(rig.Device.Curves == 0 && outcome == Fault.None && rig.Device.Submits == 1 && !rig.Host.CurveChanged,
                        "a curve just read is neither checked nor read again before a write");
                });

                foreach (var fault in new[] { Fault.Uncertain, Fault.Removed })
                    await Case($"after {fault}", async () =>
                    {
                        var rig = await ConnectAsync();
                        var old = rig.Sound;
                        rig.Device.SubmitFault = fault;
                        await Outcome(rig.Host.SendAsync(new SetCurve(old, Make(-2))));
                        expect(rig.Host.State.Status != Connection.Connected && rig.Host.State.Confirmed == null,
                            $"a write ending {fault} leaves no confirmed curve");
                        await Outcome(rig.Host.SendAsync(new SetCurve(old, Make(-2))));
                        rig.Device.SubmitFault = Fault.None;
                        await rig.Host.RefreshAsync();
                        expect(rig.Host.State.Status == Connection.Connected && rig.Device.Submits == 1 &&
                            Same(rig.Device.Device.Eq, Make()), $"nothing is written or replayed after {fault}");
                    });

                // Halfway: a write and a link check. Only the write confirms the curve again.
                await Task.Delay(TimeSpan.FromSeconds(3));
                var written = aged[0];
                await Case("write while fresh", async () => await written.Host.SendAsync(new SetCurve(written.Sound, Make(-2))));
                var linkOnly = aged[1];
                await Case("link check", async () => await linkOnly.Host.DevicesChangedAsync());
                var rest = TimeSpan.FromSeconds(5.2) - clock.Elapsed;
                if (rest > TimeSpan.Zero) await Task.Delay(rest);

                await Case("age after a write", async () =>
                {
                    await written.Host.VerifyCurveAsync();
                    expect(written.Device.Curves == 0, "a successful curve write confirms the curve");
                });
                await Case("age after a link check", async () =>
                {
                    linkOnly.Device.Device = NewSound(Make(-3));
                    await linkOnly.Host.VerifyCurveAsync();
                    expect(linkOnly.Device.Curves == 1 && linkOnly.Host.CurveChanged, "a link check does not confirm the curve");
                });

                await Case("unchanged", async () =>
                {
                    var rig = aged[2];
                    var shown = rig.Sound;
                    await rig.Host.VerifyCurveAsync();
                    await rig.Host.VerifyCurveAsync();
                    expect(rig.Device.Curves == 1 && !rig.Host.CurveChanged && ReferenceEquals(shown, rig.Sound),
                        "an old curve is checked once and an unchanged one is not reported");
                });

                await Case("changed", async () =>
                {
                    var rig = aged[3];
                    rig.Device.Device = NewSound(Make(-3));
                    await rig.Host.VerifyCurveAsync();
                    expect(rig.Host.CurveChanged && Same(rig.Sound.Eq, Make(-3)) && rig.Device.Submits == 0,
                        "a curve changed elsewhere is shown and reported");
                    await rig.Host.SendAsync(new SetLed(rig.Sound, false));
                    expect(rig.Host.CurveChanged && rig.Device.Submits == 1, "another setting keeps the report");
                    await rig.Host.RefreshAsync();
                    expect(!rig.Host.CurveChanged, "an explicit refresh clears the report");
                });

                await Case("write over a change", async () =>
                {
                    var rig = aged[4];
                    var old = rig.Sound;
                    rig.Device.Device = NewSound(Make(-3, 2));
                    var outcome = await Outcome(rig.Host.SendAsync(new SetCurve(old, Make(-2))));
                    expect(outcome == Fault.Changed && rig.Device.Submits == 0 && Same(rig.Device.Device.Eq, Make(-3, 2)),
                        "a curve changed elsewhere is not overwritten");
                    expect(rig.Host.State is { Status: Connection.Connected, Error: Fault.None, Saving: false, Stale: false } &&
                        Same(rig.Sound.Eq, Make(-3, 2)) && rig.Host.CurveChanged, "the new curve is shown, still connected");
                    outcome = await Outcome(rig.Host.SendAsync(new SetCurve(rig.Sound, Make(-2))));
                    expect(outcome == Fault.None && rig.Device.Submits == 1 && Same(rig.Device.Device.Eq, Make(-2)) &&
                        !rig.Host.CurveChanged && rig.Device.Curves == 1, "a write after seeing the change goes through");
                });

                await Case("write over no change", async () =>
                {
                    var rig = aged[5];
                    var outcome = await Outcome(rig.Host.SendAsync(new SetCurve(rig.Sound, Make(-2))));
                    expect(outcome == Fault.None && rig.Device.Curves == 1 && rig.Device.Submits == 1 && !rig.Host.CurveChanged,
                        "an old unchanged curve is read once and then written");
                });

                await Case("other settings", async () =>
                {
                    var rig = aged[6];
                    rig.Device.Device = NewSound(Make(-3));
                    await rig.Host.SendAsync(new SetEnc(rig.Sound, true));
                    await rig.Host.SendAsync(new SetLed(rig.Sound, false));
                    await rig.Host.SendAsync(new SetVoice(rig.Sound, false));
                    await rig.Host.SendAsync(new SetGain(rig.Sound, OutputGain.Mid));
                    expect(rig.Device.Curves == 0 && rig.Device.Submits == 4 && !rig.Host.CurveChanged,
                        "other settings cause no curve read");
                });

                await Case("running check", async () =>
                {
                    var rig = aged[7];
                    var old = rig.Sound;
                    rig.Device.CurveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    var verify = rig.Host.VerifyCurveAsync();
                    await rig.Device.CurveStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
                    var submit = Outcome(rig.Host.SendAsync(new SetCurve(old, Make(-2))));
                    await Task.Delay(50);
                    bool waited = !submit.IsCompleted && rig.Device.Submits == 0;
                    rig.Device.Device = NewSound(Make(-3));
                    rig.Device.CurveGate.SetResult();
                    var outcome = await submit;
                    await verify;
                    expect(waited && outcome == Fault.Changed && rig.Device.Submits == 0 && rig.Device.Curves == 1,
                        "a write waits for the running check and honours its result");
                });

                await Case("curve unreadable", async () =>
                {
                    var rig = aged[8];
                    rig.Device.CurveIssue = Fault.Timeout;
                    var outcome = await Outcome(rig.Host.SendAsync(new SetCurve(rig.Sound, Make(-2))));
                    expect(rig.Device.Curves == 1 && rig.Device.Submits == 0 && outcome != Fault.None &&
                        rig.Host.State.Status != Connection.Connected && rig.Host.State.Confirmed == null,
                        "a failed check before a write stops it");
                });

                await Case("removed during the check", async () =>
                {
                    var rig = aged[9];
                    rig.Device.CurveFault = Fault.Removed;
                    var outcome = await Outcome(rig.Host.SendAsync(new SetCurve(rig.Sound, Make(-2))));
                    expect(rig.Device.Curves == 1 && rig.Device.Submits == 0 && outcome != Fault.None &&
                        rig.Host.State.Confirmed == null, "removal during the check before a write stops it");
                });

                await Case("change found by a check", async () =>
                {
                    var rig = aged[10];
                    rig.Device.Device = NewSound(Make(-3));
                    await rig.Host.VerifyCurveAsync();
                    bool reported = rig.Host.CurveChanged;
                    var outcome = await Outcome(rig.Host.SendAsync(new SetCurve(rig.Sound, Make(-2))));
                    expect(reported && outcome == Fault.None && !rig.Host.CurveChanged && rig.Device.Curves == 1,
                        "a successful curve write clears the report");
                });

                await Case("curve no longer shown", async () =>
                {
                    var rig = aged[11];
                    var old = rig.Sound;
                    rig.Device.Device = NewSound() with { Eq = null };
                    await rig.Host.VerifyCurveAsync();
                    expect(rig.Host.State.Status == Connection.Connected && rig.Sound.Eq == null && rig.Host.CurveChanged,
                        "a check that finds a curve Luna cannot show reports a change");
                    await Outcome(rig.Host.SendAsync(new SetCurve(old, Make(-2))));
                    expect(rig.Device.Submits == 0 && rig.Device.Device.Eq == null, "a curve Luna cannot show is not overwritten");
                });

                // The rescan cannot read the EQ, a later link check can.
                async Task FoundByLinkCheckAsync(Rig rig)
                {
                    var changed = NewSound(Make(-3, 2));
                    rig.Device.Device = changed with { Eq = null };
                    await rig.Host.PowerAsync(true);
                    await rig.Host.PowerAsync(false);
                    await Task.Delay(50);
                    if (rig.Host.State.Status != Connection.Connected || rig.Sound.Eq != null)
                        throw new InvalidOperationException("Rescan without an EQ expected");
                    rig.Device.Device = changed;
                    await rig.Host.DevicesChangedAsync();
                    await Task.Delay(50);
                }
                await Case("change found by a link check", async () =>
                {
                    var rig = aged[12];
                    await FoundByLinkCheckAsync(rig);
                    expect(Same(rig.Sound.Eq, Make(-3, 2)) && rig.Host.CurveChanged && rig.Device.Submits == 0,
                        "a different curve delivered by a link check is reported");
                });
                await Case("preset after a link check", async () =>
                {
                    await FoundByLinkCheckAsync(dashboard);
                    var tone = (ComboBox)view.FindName("ToneBox");
                    if (!tone.IsEnabled) throw new InvalidOperationException("Preset list disabled");
                    // The pick comes while the check started by opening the list is still reading.
                    dashboard.Device.CurveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    tone.IsDropDownOpen = true;
                    await Task.Delay(50);
                    tone.SelectedIndex = 2;
                    await Task.Delay(50);
                    tone.IsDropDownOpen = false;
                    dashboard.Device.CurveGate.SetResult();
                    await Task.Delay(150);
                    expect(tone.SelectedIndex == 2 && dashboard.Device.Submits == 0 &&
                        Same(dashboard.Device.Device.Eq, Make(-3, 2)),
                        "a preset pick does not overwrite a curve delivered by a link check");
                });

                foreach (var (rig, changes) in new[] { (aged[13], false), (aged[14], true) })
                    await Case($"two waiters, changed {changes}", async () =>
                    {
                        var old = rig.Sound;
                        rig.Device.LinkGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        var link = rig.Host.DevicesChangedAsync();
                        await rig.Device.LinkStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
                        rig.Device.CurveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        // The runtime does not promise which waiter resumes first. The failing order is the check
                        // before the write, so its continuation gets the higher dispatcher priority.
                        var context = SynchronizationContext.Current;
                        SynchronizationContext.SetSynchronizationContext(
                            new DispatcherSynchronizationContext(dispatcher, DispatcherPriority.Send));
                        var verify = rig.Host.VerifyCurveAsync();
                        SynchronizationContext.SetSynchronizationContext(context);
                        var submit = Outcome(rig.Host.SendAsync(new SetCurve(old, Make(-2))));
                        if (changes) rig.Device.Device = NewSound(Make(-3));
                        rig.Device.LinkGate.SetResult();
                        Thread.Sleep(50); // Both continuations are queued before either runs.
                        await Task.Delay(50);
                        rig.Device.CurveGate.SetResult();
                        var outcome = await submit;
                        await Task.WhenAll(link, verify);
                        expect(rig.Device.Curves == 1 && (changes
                                ? outcome == Fault.Changed && rig.Device.Submits == 0
                                : outcome == Fault.None && rig.Device.Submits == 1),
                            $"a check and a write waiting for one link check read the curve once ({(changes ? "changed" : "same")}: " +
                            $"{outcome}, {rig.Device.Curves} reads, {rig.Device.Submits} writes)");
                    });

                var mixed = Make(-2, 3);
                foreach (var (end, left) in new[] { ("Uncertain", mixed), ("Uncertain", Make(-2)),
                    ("Removed", mixed), ("Removed", Make(-2)), ("sleep", mixed), ("sleep", Make(-2)) })
                    await Case($"interrupted by {end}", async () =>
                    {
                        var rig = await ConnectAsync();
                        rig.Device.Left = NewSound(left);
                        if (end == "sleep")
                        {
                            rig.Device.SubmitGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                            var submit = Outcome(rig.Host.SendAsync(new SetCurve(rig.Sound, Make(-2))));
                            await rig.Device.SubmitStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
                            await rig.Host.PowerAsync(true);
                            await submit;
                            await rig.Host.PowerAsync(false);
                        }
                        else
                        {
                            rig.Device.SubmitFault = end == "Removed" ? Fault.Removed : Fault.Uncertain;
                            await Outcome(rig.Host.SendAsync(new SetCurve(rig.Sound, Make(-2))));
                            // After an unknown result only resume or an explicit refresh scans again.
                            if (end == "Removed") await rig.Host.DevicesChangedAsync();
                            else
                            {
                                await rig.Host.PowerAsync(true);
                                await rig.Host.PowerAsync(false);
                            }
                        }
                        await Task.Delay(50);
                        expect(rig.Host.State.Status == Connection.Connected && Same(rig.Sound.Eq, left) && !rig.Host.CurveChanged,
                            $"a rescan after a write ended by {end} does not blame another program ({(left == mixed ? "mixed" : "new")})");
                    });

                await Case("removed before the write", async () =>
                {
                    var rig = aged[16];
                    rig.Device.CurveFault = Fault.Removed;
                    await Outcome(rig.Host.SendAsync(new SetCurve(rig.Sound, Make(-2))));
                    rig.Device.CurveFault = Fault.None;
                    rig.Device.Device = NewSound(Make(-3));
                    await rig.Host.DevicesChangedAsync();
                    await Task.Delay(50);
                    expect(rig.Device.Submits == 0 && Same(rig.Sound.Eq, Make(-3)) && rig.Host.CurveChanged,
                        "a removal before the write keeps a change made elsewhere reported");
                });

                // These faults mean that nothing was sent, so a curve found afterwards is not Luna's.
                var refusals = new[] { Fault.LinkLost, Fault.Denied, Fault.Busy };
                for (int i = 0; i < refusals.Length; i++)
                {
                    var fault = refusals[i];
                    await Case($"nothing sent, {fault}", async () =>
                    {
                        var rig = await ConnectAsync(visible: true);
                        var panel = new Dashboard(rig.Host);
                        rig.Window.Content = panel;
                        rig.Window.Show();
                        rig.Device.SubmitFault = fault;
                        rig.Device.Left = NewSound(Make(-3, 2));
                        await Outcome(rig.Host.SendAsync(new SetCurve(rig.Sound, Make(-2))));
                        rig.Device.SubmitFault = Fault.None;
                        await rig.Host.DevicesChangedAsync();
                        await Task.Delay(50);
                        expect(Same(rig.Sound.Eq, Make(-3, 2)) && rig.Host.CurveChanged,
                            $"a change made elsewhere is reported after a write ended by {fault}");
                        var tone = (ComboBox)panel.FindName("ToneBox");
                        if (!tone.IsEnabled) throw new InvalidOperationException("Preset list disabled");
                        tone.IsDropDownOpen = true;
                        await Task.Delay(50);
                        tone.SelectedIndex = 2;
                        await Task.Delay(50);
                        tone.IsDropDownOpen = false;
                        await Task.Delay(100);
                        expect(tone.SelectedIndex == 2 && rig.Device.Submits == 1 && Same(rig.Device.Device.Eq, Make(-3, 2)),
                            $"a preset pick does not overwrite it after {fault}");
                    });
                    await Case($"reported before {fault}", async () =>
                    {
                        var rig = aged[17 + i];
                        rig.Device.Device = NewSound(Make(-3));
                        await rig.Host.VerifyCurveAsync();
                        bool reported = rig.Host.CurveChanged;
                        rig.Device.SubmitFault = fault;
                        await Outcome(rig.Host.SendAsync(new SetCurve(rig.Sound, Make(-2))));
                        rig.Device.SubmitFault = Fault.None;
                        await rig.Host.DevicesChangedAsync();
                        await Task.Delay(50);
                        expect(reported && rig.Device.Submits == 1 && rig.Host.State.Status == Connection.Connected &&
                            rig.Host.CurveChanged, $"an existing report survives a write ended by {fault}");
                    });
                }

                await Case("changed while disconnected", async () =>
                {
                    var rig = aged[15];
                    rig.Device.Gone = true;
                    await rig.Host.DevicesChangedAsync();
                    bool gone = rig.Host.State.Status != Connection.Connected;
                    rig.Device.Gone = false;
                    rig.Device.Device = NewSound(Make(-3));
                    await rig.Host.DevicesChangedAsync();
                    await Task.Delay(50);
                    expect(gone && Same(rig.Sound.Eq, Make(-3)) && rig.Host.CurveChanged,
                        "a curve changed while disconnected without a write is reported");
                });
            }
            finally
            {
                foreach (var rig in rigs)
                {
                    try { await rig.Host.StopAsync(null).WaitAsync(TimeSpan.FromSeconds(3)); }
                    finally
                    {
                        rig.Window.Close();
                        rig.Folder.Delete(true);
                    }
                }
                frame.Continue = false;
            }
        }
        var run = dispatcher.InvokeAsync(RunAsync).Task.Unwrap();
        Dispatcher.PushFrame(frame);
        run.GetAwaiter().GetResult();
    }

    private static void DashboardChecks(Window window, Action<bool, string> expect)
    {
        var host = new TestHost();
        var view = new Dashboard(host);
        window.Width = 1060;
        window.Height = 620;
        window.Content = view;
        void Flush() { view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); view.UpdateLayout(); }
        Flush();
        var tone = (ComboBox)view.FindName("ToneBox");
        var editor = (BandEditor)view.FindName("Editor");
        var notice = (TextBlock)view.FindName("Notice");
        T Field<T>(string name) where T : FrameworkElement => (T)editor.FindName(name);
        var apply = Field<Button>("Remember");
        void Raise(ButtonBase button) { button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Flush(); }
        void Publish(DeviceState state) { host.Publish(state); Flush(); }
        DeviceState Connected(Sound sound) => new(Connection.Connected,
            new(0x35D8, 0x0133, "Test", "Test", "test", "test", Transport.UsbHid, 4),
            new(true, Ui.Can(sound), 83, Sound: sound), Stale: false);
        void Load(Curve curve)
        {
            host.CurveChanged = false;
            host.OnSubmit = host.OnVerify = null;
            host.SubmitFailure = null;
            Publish(Connected(NewSound(Make(-12))));
            Publish(Connected(NewSound(curve)));
            host.Submitted.Clear();
        }
        void Open() { tone.IsDropDownOpen = true; Flush(); }
        void Close() { tone.IsDropDownOpen = false; Flush(); }
        void Pick(int index) { Open(); tone.SelectedIndex = index; Flush(); Close(); }
        double Value(string name) => double.Parse(Field<TextBox>(name).Text.Replace(',', '.'),
            System.Globalization.CultureInfo.InvariantCulture);
        bool Says() => notice.IsVisible && Words.Keys.Contains("CurveChanged") &&
            notice.Text == Words.Get("CurveChanged", host.Settings.Language);
        void Enter(string value)
        {
            var field = Field<TextBox>("Gain");
            field.Text = value;
            field.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, field, editor)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Flush();
        }

        expect(Words.Keys.Contains("CurveChanged"), "the CurveChanged text exists");
        if (Words.Keys.Contains("CurveChanged"))
        {
            string en = Words.Get("CurveChanged", "en"), ru = Words.Get("CurveChanged", "ru"), zh = Words.Get("CurveChanged", "zh");
            expect(en.Length > 0 && en != "CurveChanged" && en != ru && en != zh &&
                System.Text.RegularExpressions.Regex.IsMatch(ru, @"\p{IsCyrillic}") &&
                System.Text.RegularExpressions.Regex.IsMatch(zh, @"\p{IsCJKUnifiedIdeographs}"), "CurveChanged is translated");
        }

        host.UsePhysical(Connected(NewSound()));
        Flush();
        Load(Make());
        int before = host.Verifications;
        Open();
        expect(host.Verifications == before + 1, "opening the preset list checks the curve once");
        Close();
        before = host.Verifications;
        tone.SelectedIndex = 2;
        Flush();
        expect(host.Verifications == before, "closing and the closed list check nothing");

        // Apply meets a curve changed elsewhere.
        Sound changed = NewSound();
        void Refused()
        {
            Load(Make());
            changed = NewSound(Make(-3, 2));
            Enter("-2");
            host.OnSubmit = () => { host.CurveChanged = true; host.Publish(Connected(changed)); };
            host.SubmitFailure = new DeviceException(Fault.Changed);
            Raise(apply);
        }
        Refused();
        expect(host.Submitted.Count == 1 && Value("Gain") == -2 && apply.IsEnabled, "the wanted curve stays as a draft");
        expect(Says(), "the change is explained");
        Raise(Field<Button>("Recall"));
        expect(Value("Gain") == -3, "the draft lies on top of the new device curve");

        Refused();
        host.OnSubmit = null;
        host.SubmitFailure = null;
        host.Submitted.Clear();
        Raise(apply);
        expect(host.Submitted is [SetCurve again] && ReferenceEquals(again.Expected, changed) && Same(again.Value, Make(-2)),
            "Apply then writes the wanted curve over the seen one");
        bool explained = Says();
        host.CurveChanged = false;
        Publish(Connected(changed with { Eq = Make(-2) }));
        expect(explained && !notice.IsVisible, "the notice leaves with the report");

        // While the change is reported a preset is only a draft.
        Load(Make());
        host.CurveChanged = true;
        Publish(Connected(NewSound(Make(-3, 2))));
        Pick(2);
        expect(host.Submitted.Count == 0 && apply.IsEnabled && tone.SelectedIndex == 2, "a reported change keeps a preset a draft");

        Load(Make());
        host.OnVerify = () => { host.CurveChanged = true; host.Publish(Connected(NewSound(Make(-3, 2)))); };
        Pick(2);
        expect(host.Submitted.Count == 0 && apply.IsEnabled && tone.SelectedIndex == 2,
            "a change found on opening keeps the preset a draft");

        // The check had not finished when the preset was picked.
        Load(Make());
        changed = NewSound(Make(-3, 2));
        host.OnSubmit = () => { host.CurveChanged = true; host.Publish(Connected(changed)); };
        host.SubmitFailure = new DeviceException(Fault.Changed);
        Pick(2);
        expect(host.Submitted.Count == 1 && apply.IsEnabled && tone.SelectedIndex == 2 && Says(),
            "a preset refused as changed stays a draft with the notice");
        explained = Says();
        host.CurveChanged = false;
        host.OnSubmit = null;
        host.SubmitFailure = null;
        Publish(Connected(changed with { }));
        expect(explained && !notice.IsVisible, "a refresh that clears the report removes the notice");

        // Opening the preset list is not a new action, so an earlier failure stays explained.
        Load(Make());
        Enter("-2");
        host.SubmitFailure = new DeviceException(Fault.Uncertain);
        Raise(apply);
        string interrupted = Words.Get("Interrupted", host.Settings.Language);
        bool told = notice.IsVisible && notice.Text == interrupted;
        Open();
        Close();
        expect(told && notice.IsVisible && notice.Text == interrupted, "opening the preset list keeps the failure notice");

        // Sleep came first and nothing was written, so the advice to look for a half written curve would be wrong.
        Load(Make());
        Enter("-2");
        host.SubmitFailure = new OperationCanceledException();
        Raise(apply);
        host.SubmitFailure = null;
        expect(notice.IsVisible && notice.Text.Length > 0 && notice.Text != interrupted && apply.IsEnabled,
            "a change cancelled before it was sent is explained and stays a draft");

        // An older failure must not hide that another program changed the EQ.
        Load(Make());
        host.ImportFailure = new DeviceException(Fault.Invalid);
        Raise((Button)view.FindName("ImportEq"));
        host.ImportFailure = null;
        string refused = Words.Get("ImportFailed", host.Settings.Language);
        bool failedImport = notice.IsVisible && notice.Text == refused;
        host.OnVerify = () => { host.CurveChanged = true; host.Publish(Connected(NewSound(Make(-3, 2)))); };
        Open();
        Close();
        expect(failedImport && notice.IsVisible && notice.Text.Contains(refused) &&
            notice.Text.Contains(Words.Get("CurveChanged", host.Settings.Language)),
            "a change found later is shown beside an older failure notice");
    }
}
