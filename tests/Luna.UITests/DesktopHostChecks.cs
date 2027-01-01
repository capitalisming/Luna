using System.Windows;
using System.Windows.Threading;
using Luna.App;
using Luna.Core;

namespace Luna.UITests;

// The real DesktopHost over a fake headset, with settings and log in a temporary directory.
// SwitchModeAsync is never called here: it would create the live backend.
internal static class DesktopHostChecks
{
    private sealed class Headset : ISoundBackend, ISoundSession
    {
        public Sound Current = new("1.5.3", new([new(Shape.Peak, 1000, 1, -1)], 0), false, true,
            new(true, 100, 0), OutputGain.High);
        public TaskCompletionSource? SubmitGate, CheckGate;
        public readonly TaskCompletionSource Submitted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken SubmitToken;
        public Change? Received;
        public readonly TaskCompletionSource CheckStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Fault SubmitFault;
        public bool Gone;
        public int Opens, Reads, Checks, Submits;

        private Reading Snapshot() => new(true, new(Support.Supported), 83, Sound: Current);
        public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DeviceIdentity>>(Gone ? [] :
                [new(1, 1, "test", "test", "model", "host", Transport.UsbHid, 4)]);
        public Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token)
        {
            Opens++;
            return Task.FromResult<IDeviceSession>(this);
        }
        public Task<Reading> ReadAsync(CancellationToken token) { Reads++; return Task.FromResult(Snapshot()); }
        public async Task<Reading> CheckLinkAsync(CancellationToken token)
        {
            Checks++;
            CheckStarted.TrySetResult();
            if (CheckGate != null) await CheckGate.Task.WaitAsync(token);
            if (Gone) throw new DeviceException(Fault.Removed);
            return Snapshot();
        }
        public Task<Reading> ReadCurveAsync(CancellationToken token) => Task.FromResult(Snapshot());
        public async Task<Reading> SubmitAsync(Change change, CancellationToken token)
        {
            Submits++;
            Received = change;
            SubmitToken = token;
            Submitted.TrySetResult();
            if (SubmitGate != null) await SubmitGate.Task.WaitAsync(token);
            if (SubmitFault != Fault.None) throw new DeviceException(SubmitFault);
            return Snapshot();
        }
        public Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token) => throw new InvalidOperationException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    internal static void Run(Action<bool, string> check)
    {
        Scenario(async (host, headset) =>
        {
            var (submit, others) = await HoldSubmitAsync(host, headset);
            check(!headset.SubmitToken.IsCancellationRequested && !submit.IsCompleted,
                "device change and refresh leave a write running");
            var fresh = headset.Current = headset.Current with { Led = false };
            headset.SubmitGate!.SetResult();
            await submit;
            await others;
            check(host.State.Status == Connection.Connected && ReferenceEquals(host.State.Confirmed?.Sound, fresh) &&
                headset.Submits == 1 && headset.Opens == 1, "held write ends with the fresh sound");
        });

        Scenario(async (host, headset) =>
        {
            headset.SubmitFault = Fault.Restored;
            var (submit, others) = await HoldSubmitAsync(host, headset);
            check(!headset.SubmitToken.IsCancellationRequested, "restoring write is not cancelled");
            headset.SubmitGate!.SetResult();
            try { await submit; }
            catch (DeviceException) { }
            await others;
            await Task.Delay(100);
            check(host.State.Error == Fault.Restored && headset.Submits == 1 && headset.Opens == 1 && headset.Reads == 1,
                "restored result is not replaced by a refresh");
        });

        Scenario(async (host, headset) =>
        {
            var sound = host.State.Confirmed!.Sound;
            var statuses = new List<Connection>();
            host.StatusChanged += () => statuses.Add(host.State.Status);
            headset.CheckGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var changed = host.DevicesChangedAsync();
            statuses.Add(host.State.Status);
            await Task.Delay(50);
            statuses.Add(host.State.Status);
            headset.CheckGate.SetResult();
            await changed;
            await Task.Delay(50);
            check(statuses.All(s => s == Connection.Connected) && host.State.Status == Connection.Connected,
                "device change keeps the connection");
            check(headset.Checks == 1 && headset.Opens == 1 && headset.Reads == 1 &&
                ReferenceEquals(sound, host.State.Confirmed?.Sound), "device change only checks the link");
        });

        Scenario(async (host, headset) =>
        {
            headset.Gone = true;
            await host.DevicesChangedAsync();
            check(host.State is { Status: Connection.Disconnected, Error: Fault.Removed }, "device change detects removal");
        });

        Scenario(async (host, headset) =>
        {
            var shown = host.State.Confirmed!.Sound!;
            var held = await HoldCheckAsync(host, headset);
            var again = Task.WhenAll(host.DevicesChangedAsync(), host.DevicesChangedAsync());
            var submit = Outcome(host.SubmitAsync(new SetLed(shown, false)));
            await Task.Delay(50);
            check(!submit.IsCompleted && headset.Submits == 0, "submit waits for a check despite repeated device changes");
            headset.CheckGate!.SetResult();
            var outcome = await submit;
            await Task.WhenAll(held, again);
            check(outcome == Fault.None && headset.Submits == 1, "submit after repeated device changes succeeds once");
        });

        Scenario(async (host, headset) =>
        {
            headset.Current = headset.Current with { Playback = new(0.5f, false) };
            await host.RefreshAsync();
            var shown = host.State.Confirmed!.Sound!;
            var held = await HoldCheckAsync(host, headset);
            var submit = Outcome(host.SubmitAsync(new SetEnc(shown, true)));
            var fresh = headset.Current = shown with { Playback = new(0.8f, false) };
            headset.CheckGate!.SetResult();
            var outcome = await submit;
            await held;
            check(outcome == Fault.None && headset.Submits == 1, "new Windows volume does not reject the change");
            check(headset.Received is SetEnc { Value: true } sent && ReferenceEquals(sent.Expected, fresh),
                "change targets the newest reading");
        });

        Scenario(async (host, headset) =>
        {
            var shown = host.State.Confirmed!.Sound!;
            var held = await HoldCheckAsync(host, headset);
            var submit = Outcome(host.SubmitAsync(new SetEnc(shown, true)));
            headset.Current = shown with { Enc = true };
            headset.CheckGate!.SetResult();
            var outcome = await submit;
            await held;
            check(outcome == Fault.Invalid && headset.Submits == 0, "changed setting rejects the stale change");
        });

        Scenario(async (host, _) =>
        {
            await host.ConfigureAsync(host.Settings with { Language = "zh" });
            check(host.Settings.Language == "zh" && !host.StorageError, "Chinese preference is accepted");
            await host.ConfigureAsync(host.Settings with { Language = "en" });
        });

        foreach (var fault in new[] { Fault.Uncertain, Fault.Restored })
            Scenario(async (host, headset) =>
            {
                headset.SubmitFault = fault;
                await Outcome(host.SubmitAsync(new SetLed(host.State.Confirmed!.Sound!, false)));
                await host.DevicesChangedAsync();
                await Task.Delay(50);
                check(host.State.Error == fault && headset.Opens == 1 && headset.Reads == 1,
                    $"device change keeps {fault} visible");
                await host.RefreshAsync();
                check(host.State is { Status: Connection.Connected, Error: Fault.None } && headset.Opens == 2,
                    $"explicit refresh reconnects after {fault}");
            });
    }

    private static async Task<Task> HoldCheckAsync(DesktopHost host, Headset headset)
    {
        headset.CheckGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var check = host.DevicesChangedAsync();
        await headset.CheckStarted.Task;
        return check;
    }

    // The controller reports a rejected or failed change either by exception or in the state.
    private static async Task<Fault> Outcome(Task submit)
    {
        try { await submit; return Fault.None; }
        catch (DeviceException e) { return e.Fault; }
    }

    private static async Task<(Task Submit, Task Others)> HoldSubmitAsync(DesktopHost host, Headset headset)
    {
        headset.SubmitGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var submit = host.SubmitAsync(new SetLed(host.State.Confirmed!.Sound!, false));
        await headset.Submitted.Task;
        var others = Task.WhenAll(host.DevicesChangedAsync(), host.RefreshAsync());
        await Task.Delay(50);
        return (submit, others);
    }

    // DesktopHost belongs to the UI thread, so each scenario runs on a pumping dispatcher.
    private static void Scenario(Func<DesktopHost, Headset, Task> body)
    {
        var directory = System.IO.Directory.CreateTempSubdirectory("luna-host-");
        var frame = new DispatcherFrame();
        var window = new Window();
        async Task RunAsync()
        {
            try
            {
                var store = new LocalStore(directory.FullName);
                var headset = new Headset();
                var host = new DesktopHost(window, store, await store.LoadAsync("en"), new LocalLog(directory.FullName), headset);
                try
                {
                    await host.RefreshAsync();
                    if (host.State.Status != Connection.Connected) throw new InvalidOperationException("Fake headset not connected");
                    await body(host, headset).WaitAsync(TimeSpan.FromSeconds(10));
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
            directory.Delete(true);
        }
    }
}
