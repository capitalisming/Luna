using System.Runtime.InteropServices;
using static Check;

// Volume against a synthetic Windows. The real one is only read, and only with --windows.
internal static class WindowsChecks
{
    private static readonly Guid Ours = new("11111111-0000-0000-0000-000000000001"), Twin = new("11111111-0000-0000-0000-000000000002");

    private sealed class Endpoint(FakeWindows windows, string id, AudioFlow flow, Guid? container) : IAudioEndpoint
    {
        public readonly string Id = id;
        public readonly AudioFlow Flow = flow;
        public readonly Guid? Container = container;
        public float Level = .4f;
        public bool Muted, Broken;
        public int Writes, Opened;
        private Action? changed;
        public event Action? Changed { add => changed += value; remove => changed -= value; }
        public Action? Listener => changed;
        public void Raise() => changed?.Invoke();
        private void Touch()
        {
            windows.Touch();
            if (Broken) throw new COMException("invalidated", unchecked((int)0x88890004));
        }
        public (float, bool) Read() { Touch(); return (Level, Muted); }
        public void SetLevel(float level) { Touch(); Writes++; Level = level; Raise(); }
        public void SetMuted(bool muted) { Touch(); Writes++; Muted = muted; Raise(); }
        public void Dispose() { Opened--; changed = null; }
    }

    private sealed class FakeWindows : IAudioSystem
    {
        public readonly List<Endpoint> Endpoints = [];
        public int Connected, Overlaps;
        public bool Down;
        private int inside;
        public event Action? EndpointsChanged;
        public void Raise() => EndpointsChanged?.Invoke();
        public void Touch()
        {
            if (Interlocked.Increment(ref inside) != 1) Overlaps++;
            Interlocked.Decrement(ref inside);
        }
        public IAudioSystem Connect() { if (Down) throw new COMException(); Connected++; return this; }
        public Endpoint Add(string id, AudioFlow flow, Guid? container)
        {
            var endpoint = new Endpoint(this, id, flow, container);
            lock (Endpoints) Endpoints.Add(endpoint);
            return endpoint;
        }
        public void Remove(Endpoint endpoint) { lock (Endpoints) Endpoints.Remove(endpoint); endpoint.Broken = true; }
        public IReadOnlyList<(string, Guid?)> List(AudioFlow flow) { Touch(); lock (Endpoints) return [.. Endpoints.Where(e => e.Flow == flow).Select(e => (e.Id, e.Container))]; }
        public IAudioEndpoint Open(string id)
        {
            lock (Endpoints)
            {
                var endpoint = Endpoints.Single(e => e.Id == id);
                endpoint.Opened++;
                return endpoint;
            }
        }
        public void Dispose() { Connected--; EndpointsChanged = null; }
    }

    private static async Task Until(Func<bool> condition, string what)
    {
        for (int i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Require(condition(), what);
    }

    private sealed class FakeKeys : IHotKeySystem
    {
        public readonly Dictionary<int, HotKey> Registered = [];
        public readonly HashSet<HotKey> Foreign = [];
        public int Calls, Error;
        public int Register(int id, HotKey key)
        {
            Calls++;
            if (Error != 0) return Error;
            if (Foreign.Contains(key) || Registered.ContainsValue(key)) return 1409;
            Registered.Add(id, key);
            return 0;
        }
        public void Unregister(int id) => Require(Registered.Remove(id), "released twice");
    }

    private static async Task VolumeAsync()
    {
        await Case("volume follows the physical device, not names, order or a twin", async () =>
        {
            var windows = new FakeWindows();
            var builtIn = windows.Add("speakers", AudioFlow.Playback, null);
            var twin = windows.Add("twin", AudioFlow.Playback, Twin);
            var ours = windows.Add("ours", AudioFlow.Playback, Ours);
            var mic = windows.Add("mic", AudioFlow.Microphone, Ours);
            mic.Muted = true;
            await using var volume = new DeviceVolume(Ours, windows.Connect);
            await volume.RefreshAsync();
            Require(volume.State == new VolumeState(new(EndpointStatus.Ready, .4f), new(EndpointStatus.Ready, .4f, true)), volume.State.ToString());
            Require(windows.Endpoints.All(e => e.Writes == 0), "reading changed a setting");
            Require(await volume.SetLevelAsync(AudioFlow.Playback, .25f) && await volume.ToggleMutedAsync(AudioFlow.Microphone), "refused");
            Require(ours.Level == .25f && !mic.Muted && volume.State.Playback.Level == .25f && !volume.State.Microphone.Muted, "not applied");
            Require(twin.Writes + builtIn.Writes == 0, "another device was changed");
        });
        await Case("without exactly one endpoint nothing is changed", async () =>
        {
            var windows = new FakeWindows();
            windows.Add("twin", AudioFlow.Playback, Twin);
            windows.Add("game", AudioFlow.Microphone, Ours);
            windows.Add("chat", AudioFlow.Microphone, Ours);
            await using var volume = new DeviceVolume(Ours, windows.Connect);
            await volume.RefreshAsync();
            Require(volume.State is { Playback.Status: EndpointStatus.Absent, Microphone.Status: EndpointStatus.Ambiguous }, volume.State.ToString());
            Require(!await volume.SetLevelAsync(AudioFlow.Playback, .5f) && !await volume.SetMutedAsync(AudioFlow.Microphone, true), "accepted");
            Require(windows.Endpoints.All(e => e.Writes == 0), "a guess was changed");
        });
        await Case("changes from other programs arrive, an echo does not", async () =>
        {
            var windows = new FakeWindows();
            var ours = windows.Add("ours", AudioFlow.Playback, Ours);
            await using var volume = new DeviceVolume(Ours, windows.Connect);
            await volume.RefreshAsync();
            int events = 0;
            volume.Changed += () => Interlocked.Increment(ref events);
            await volume.SetLevelAsync(AudioFlow.Playback, .7f);
            await volume.SetMutedAsync(AudioFlow.Playback, false);
            await Task.Delay(50);
            Require(events == 1, $"{events} events for one change");
            (ours.Level, ours.Muted) = (.1f, true);
            for (int i = 0; i < 100; i++) ours.Raise();
            await Until(() => volume.State.Playback == new EndpointState(EndpointStatus.Ready, .1f, true), "not seen");
        });
        await Case("unplugging, returning and late events", async () =>
        {
            var windows = new FakeWindows();
            var old = windows.Add("old", AudioFlow.Playback, Ours);
            await using var volume = new DeviceVolume(Ours, windows.Connect);
            await volume.RefreshAsync();
            var late = old.Listener!;
            windows.Remove(old);
            Require(!await volume.SetLevelAsync(AudioFlow.Playback, .9f) && volume.State.Playback.Status == EndpointStatus.Absent, "a write to a missing endpoint");
            var next = windows.Add("new", AudioFlow.Playback, Ours);
            next.Level = .3f;
            windows.Raise();
            await Until(() => volume.State.Playback is { Status: EndpointStatus.Ready, Level: .3f }, "not found again");
            Require(next.Writes == 0 && old.Opened == 0, "the earlier change was repeated or its endpoint kept");
            late();
            await volume.SetMutedAsync(AudioFlow.Playback, true);
            Require(volume.State.Playback is { Status: EndpointStatus.Ready, Level: .3f, Muted: true }, "a late event of the old endpoint counted");
        });
        await Case("a stopped audio service is an error until Refresh", async () =>
        {
            var windows = new FakeWindows { Down = true };
            windows.Add("ours", AudioFlow.Playback, Ours);
            await using var volume = new DeviceVolume(Ours, windows.Connect);
            await volume.RefreshAsync();
            Require(volume.State.Playback.Status == EndpointStatus.Failed && !await volume.SetMutedAsync(AudioFlow.Playback, true), "no failure");
            windows.Down = false;
            await volume.RefreshAsync();
            Require(volume.State.Playback.Status == EndpointStatus.Ready && windows.Connected == 1, "not back");
        });
        await Case("a slider flood ends at its last position, with one caller in Windows at a time", async () =>
        {
            var windows = new FakeWindows();
            var ours = windows.Add("ours", AudioFlow.Playback, Ours);
            await using var volume = new DeviceVolume(Ours, windows.Connect);
            await volume.RefreshAsync();
            await Task.WhenAll(Enumerable.Range(0, 2000).Select(i => volume.SetLevelAsync(AudioFlow.Playback, i / 2000f))
                .Concat(Enumerable.Range(0, 50).Select(_ => Task.Run(() => { ours.Raise(); windows.Raise(); return true; }))));
            Require(ours.Level == 1999 / 2000f && volume.State.Playback.Level == ours.Level && windows.Overlaps == 0, $"{ours.Level}, {windows.Overlaps} overlaps");
        });
        await Case("everything is released, and later calls change nothing", async () =>
        {
            var windows = new FakeWindows();
            var ours = windows.Add("ours", AudioFlow.Playback, Ours);
            var volume = new DeviceVolume(Ours, windows.Connect);
            for (int i = 0; i < 20; i++) await volume.RefreshAsync();
            await volume.DisposeAsync();
            Require(windows.Connected == 0 && ours.Opened == 0 && ours.Listener == null, "left open");
            Require(!await volume.SetLevelAsync(AudioFlow.Playback, 1) && ours.Writes == 0, "a change after the end");
            await volume.DisposeAsync();
        });
        await Case("values and devices that mean nothing are refused", async () =>
        {
            await using var volume = new DeviceVolume(Ours, new FakeWindows().Connect);
            foreach (float bad in new[] { float.NaN, -.01f, 1.01f, float.PositiveInfinity })
                Throws<ArgumentOutOfRangeException>(() => _ = volume.SetLevelAsync(AudioFlow.Playback, bad), bad.ToString());
            Throws<ArgumentException>(() => _ = new DeviceVolume(Guid.Empty, new FakeWindows().Connect), "no device");
            Throws<ArgumentException>(() => _ = new DeviceVolume(new("00000000-0000-0000-ffff-ffffffffffff"), new FakeWindows().Connect), "the computer itself");
        });
    }

    private static async Task KeysAsync()
    {
        HotKey Key(string text) => HotKey.Parse(text) ?? throw new InvalidOperationException(text + " not read");
        await Case("hot keys are read, written and validated", () =>
        {
            foreach (string text in new[] { "Ctrl+Alt+M", "Ctrl+Shift+F5", "Alt+0", "Ctrl+Alt+Shift+PageDown" }) Require(Key(text).ToString() == text, text);
            Require(Key(" ctrl + ALT+m") == Key("Ctrl+Alt+M"), "case and spaces");
            foreach (var text in new[] { null, "", "M", "Shift+M", "F5", "Ctrl", "Ctrl+", "Ctrl+Ctrl+M", "Win+M", "Ctrl+F12", "Ctrl+Alt+Delete", "Ctrl+?", new string('+', 50) })
                Require(HotKey.Parse(text) == null, text + " was accepted");
        });
        await Case("conflicts, swaps and release of hot keys", () =>
        {
            var system = new FakeKeys();
            var keys = new HotKeys(system);
            Require(system.Calls == 0, "registered without being asked");
            system.Foreign.Add(Key("Ctrl+Alt+T"));
            var status = keys.Apply(new Dictionary<HotKeyAction, HotKey>
            {
                [HotKeyAction.ShowWindow] = Key("Ctrl+Alt+L"), [HotKeyAction.TrayPanel] = Key("Ctrl+Alt+T"),
                [HotKeyAction.MutePlayback] = Key("Ctrl+Alt+L"), [HotKeyAction.MuteMicrophone] = default
            });
            Require(status[HotKeyAction.ShowWindow] == HotKeyStatus.Active && status[HotKeyAction.TrayPanel] == HotKeyStatus.Taken &&
                status[HotKeyAction.MutePlayback] == HotKeyStatus.Duplicate && status[HotKeyAction.MuteMicrophone] == HotKeyStatus.Invalid, string.Join(" ", status));
            var two = new Dictionary<HotKeyAction, HotKey> { [HotKeyAction.ShowWindow] = Key("Ctrl+Alt+L"), [HotKeyAction.MutePlayback] = Key("Ctrl+Alt+M") };
            keys.Apply(two);
            int calls = system.Calls;
            keys.Apply(two);
            Require(system.Calls == calls, "registered again");
            (two[HotKeyAction.ShowWindow], two[HotKeyAction.MutePlayback]) = (two[HotKeyAction.MutePlayback], two[HotKeyAction.ShowWindow]);
            Require(keys.Apply(two).Values.All(s => s == HotKeyStatus.Active), "swap");
            nint mute = system.Registered.Single(r => r.Value == Key("Ctrl+Alt+L")).Key;
            Require(keys.Find(0x312, mute) == HotKeyAction.MutePlayback && keys.Find(0x100, mute) == null && keys.Find(0x312, 1) == null, "message");
            keys.Apply(new Dictionary<HotKeyAction, HotKey>());
            Require(system.Registered.Count == 0 && keys.Find(0x312, mute) == null, "a released key still works");
            system.Error = 5;
            Require(keys.Apply(two).Values.All(s => s == HotKeyStatus.Failed) && system.Registered.Count == 0, "another error");
            system.Error = 0;
            keys.Apply(two);
            keys.Dispose();
            keys.Dispose();
            Require(system.Registered.Count == 0, "left registered");
        });
        if (OperatingSystem.IsWindows())
            await Case("Windows itself reports a taken combination and frees it again", RealKeys);
    }

    // For an instant on this thread. F24 is on no usual keyboard.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RealKeys()
    {
        var wanted = new Dictionary<HotKeyAction, HotKey> { [HotKeyAction.ShowWindow] = HotKey.Parse("Ctrl+Alt+Shift+F24")!.Value };
        using var second = new HotKeys(new Shifted());
        using (var first = new HotKeys(0))
        {
            Require(first.Apply(wanted)[HotKeyAction.ShowWindow] == HotKeyStatus.Active, "not registered");
            Require(second.Apply(wanted)[HotKeyAction.ShowWindow] == HotKeyStatus.Taken, "the conflict was not seen");
        }
        Require(second.Apply(wanted)[HotKeyAction.ShowWindow] == HotKeyStatus.Active, "not released");
    }

    /// <summary>The real thing under other ids, like a second program.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private sealed class Shifted : IHotKeySystem
    {
        private readonly HotKeys.Windows windows = new(0);
        public int Register(int id, HotKey key) => windows.Register(id + 100, key);
        public void Unregister(int id) => windows.Unregister(id + 100);
    }

    internal static async Task RunAsync()
    {
        await VolumeAsync();
        await KeysAsync();
    }

    private static int Handles()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return process.HandleCount;
    }

    /// <summary>Reads every endpoint of this computer through the real interfaces. Sets nothing.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static async Task ReadOnlyAsync()
    {
        var found = new List<(AudioFlow Flow, Guid? Container)>();
        using (var system = new WindowsAudioSystem())
            foreach (var flow in new[] { AudioFlow.Playback, AudioFlow.Microphone })
                found.AddRange(system.List(flow).Select(e => (flow, e.Container)));
        var builtIn = new Guid("00000000-0000-0000-FFFF-FFFFFFFFFFFF");
        Console.WriteLine($"{found.Count} active endpoints, {found.Count(f => f.Container == builtIn)} built in, {found.Count(f => f.Container == null)} without a container");
        int before = Handles(), rounds = 0;
        foreach (var container in found.Select(f => f.Container).Where(c => c is { } id && id != builtIn).Distinct())
        {
            await using var volume = new DeviceVolume(container!.Value);
            await volume.RefreshAsync();
            Console.WriteLine($"device {++rounds}: playback {volume.State.Playback}, microphone {volume.State.Microphone}");
            // Growth between the halves would be a leak. The first use also loads the audio service's own objects.
            for (int i = 1; i <= 400; i++)
            {
                await volume.RefreshAsync();
                if (i % 200 == 0) Console.WriteLine($"  {i} reconnects: {Handles()} handles");
            }
        }
        Console.WriteLine($"handles {before} before, {Handles()} after all");
    }
}
