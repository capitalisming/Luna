using System.Collections.Immutable;
using Luna.Core;

// Synthetic equipment behind the same interfaces as the real adapters. Except for the name of the GM01 Pro, the models
// are invented: they describe a class of device and not the protocol of any product.

/// <summary>What goes wrong with one call. Gone and the refusals happen before the device changes anything.</summary>
internal enum Glitch
{
    None, Gone, GoneAfterWrite, Timeout, Busy, Denied, ReadError, WriteError, Corrupt, LinkLost,
    /// <summary>Half of the bands arrive, then the old curve is put back.</summary>
    HalfRestored,
    /// <summary>Half of the bands arrive and putting the old curve back fails as well.</summary>
    HalfStuck,
    /// <summary>Waits for Release and ignores cancellation, like a driver that does not return.</summary>
    Stuck
}

internal enum Call { Open, Read, Check, Curve, Submit, Close }

/// <summary>One call that reached a device, in order over all devices.</summary>
internal sealed record Entry(int Number, string Device, int Session, Call Call, Change? Change = null);

internal sealed class VirtualDevice
{
    private readonly VirtualBus bus;
    private readonly Dictionary<Call, Queue<Glitch>> glitches = [];
    private TaskCompletionSource stuck = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int running;

    public DeviceModel Model { get; }
    public DeviceIdentity Identity { get; set; }
    public Sound Sound;
    public int? Battery;
    /// <summary>What the firmware supports. Values that were not read turn a supported feature into an unavailable one.</summary>
    public DeviceCapabilities Features;
    public volatile bool Attached = true;
    public int OpenSessions;
    private int unit;
    public readonly SemaphoreSlim Reached = new(0);

    public VirtualDevice(VirtualBus bus, DeviceModel model, string id, Transport transport, Sound sound, DeviceCapabilities features, int? battery)
    {
        this.bus = bus;
        Model = model;
        Sound = sound;
        Features = features;
        Battery = battery;
        Identity = new(0, 0, model.Manufacturer, model.Name, model.Id, id, transport, 1) { StableKey = "key-" + id };
    }

    /// <summary>Queues faults for the next calls of this kind. None lets one call pass.</summary>
    public void Next(Call call, params Glitch[] planned)
    {
        lock (glitches)
            foreach (var glitch in planned)
                (glitches.TryGetValue(call, out var queue) ? queue : glitches[call] = new()).Enqueue(glitch);
    }

    /// <summary>Another unit in the same port: Windows keeps the id, only the key differs. Old sessions lose their device.</summary>
    public void Replace() => Identity = Identity with { StableKey = $"key-{Identity.InstanceId}-{Interlocked.Increment(ref unit)}" };
    /// <summary>Windows does not give the key for a while, or gives it again.</summary>
    public void HideKey(bool hidden) =>
        Identity = Identity with { StableKey = hidden ? null : "key-" + Identity.InstanceId + (unit == 0 ? "" : "-" + unit) };

    public void Heal()
    {
        lock (glitches) glitches.Clear();
        Release();
        Attached = true;
    }

    public void Release()
    {
        Interlocked.Exchange(ref stuck, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
    }

    private Glitch Take(Call call)
    {
        lock (glitches) return glitches.TryGetValue(call, out var queue) && queue.TryDequeue(out var glitch) ? glitch : Glitch.None;
    }

    private Reading Now(Glitch glitch = Glitch.None) => glitch == Glitch.LinkLost ? new(false, new())
        : new(true, Features, glitch == Glitch.Corrupt ? 250 : Battery, Sound: Sound);

    internal async Task<IDeviceSession> OpenAsync(CancellationToken token)
    {
        int number = Interlocked.Increment(ref bus.Sessions);
        await PassAsync(number, Call.Open, null, token).ConfigureAwait(false);
        Interlocked.Increment(ref OpenSessions);
        return new Session(this, number, unit);
    }

    private async Task<Glitch> PassAsync(int session, Call call, Change? change, CancellationToken token, int? opened = null)
    {
        bus.Record(Identity.InstanceId, session, call, change);
        if (Interlocked.Increment(ref running) != 1) bus.Report($"{Identity.InstanceId}: two calls at once, {call}");
        try
        {
            token.ThrowIfCancellationRequested();
            if (!Attached || opened != null && opened != unit) throw new DeviceException(Fault.Removed);
            var glitch = Take(call);
            var wait = Volatile.Read(ref stuck).Task;
            Reached.Release();
            switch (glitch)
            {
                case Glitch.Gone: Attached = false; throw new DeviceException(Fault.Removed);
                case Glitch.Timeout: throw new DeviceException(Fault.Timeout);
                case Glitch.Busy: throw new DeviceException(Fault.Busy);
                case Glitch.Denied: throw new DeviceException(Fault.Denied);
                case Glitch.ReadError: throw new IOException("virtual");
                case Glitch.WriteError: throw new DeviceException(Fault.Write);
                case Glitch.Stuck: await wait.ConfigureAwait(false); break;
            }
            // Other work gets a turn, as with a real transport.
            await Task.Yield();
            return glitch;
        }
        finally { Interlocked.Decrement(ref running); }
    }

    private sealed class Session(VirtualDevice device, int number, int opened) : ISoundSession
    {
        private int closed;

        private async Task<Reading> QueryAsync(Call call, CancellationToken token)
        {
            if (closed != 0) device.bus.Report($"{device.Identity.InstanceId}: {call} on closed session {number}");
            return device.Now(await device.PassAsync(number, call, null, token, opened).ConfigureAwait(false));
        }

        public Task<Reading> ReadAsync(CancellationToken token) => QueryAsync(Call.Read, token);
        public Task<Reading> CheckLinkAsync(CancellationToken token) => QueryAsync(Call.Check, token);
        public Task<Reading> ReadCurveAsync(CancellationToken token) => QueryAsync(Call.Curve, token);

        public async Task<Reading> SubmitAsync(Change change, CancellationToken token)
        {
            string id = device.Identity.InstanceId;
            if (closed != 0) device.bus.Report($"{id}: write on closed session {number}");
            if (change.Target?.InstanceId != id) device.bus.Report($"{id}: received a write for {change.Target?.InstanceId ?? "nobody"}");
            if (change.In(device.Features) != Support.Supported) device.bus.Report($"{id}: received an unsupported {change.GetType().Name}");
            if (change is SetCurve { Value: var wanted } && device.Model.Equalizer?.Fits(wanted) != true)
                device.bus.Report($"{id}: received a curve outside its limits");
            var glitch = await device.PassAsync(number, Call.Submit, change, token, opened).ConfigureAwait(false);
            var old = device.Sound;
            if (glitch is Glitch.HalfRestored or Glitch.HalfStuck && change is SetCurve half)
            {
                int count = old.Eq!.Bands.Length / 2;
                device.Sound = old with { Eq = old.Eq with { Bands = [.. half.Value.Bands.Take(count), .. old.Eq.Bands.Skip(count)] } };
                if (glitch == Glitch.HalfStuck) throw new DeviceException(Fault.Uncertain);
                device.Sound = old;
                throw new DeviceException(Fault.Restored);
            }
            device.Sound = change switch
            {
                SetCurve c => old with { Eq = c.Value },
                SetEnc c => old with { Enc = c.Value },
                SetLed c => old with { Led = c.Value },
                SetVoice c => old with { Prompts = old.Prompts! with { Enabled = c.Value } },
                SetGain c => old with { Gain = c.Value },
                _ => throw new DeviceException(Fault.Unsupported)
            };
            if (glitch == Glitch.GoneAfterWrite)
            {
                device.Attached = false;
                throw new DeviceException(Fault.Uncertain);
            }
            return device.Now(glitch);
        }

        public Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token) => throw new DeviceException(Fault.Unsupported);

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref closed, 1) == 0)
            {
                Interlocked.Decrement(ref device.OpenSessions);
                device.bus.Record(device.Identity.InstanceId, number, Call.Close, null);
            }
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>All virtual devices of one test, the order of everything that reached them and every broken rule.</summary>
internal sealed class VirtualBus : IDeviceInspector
{
    private readonly List<VirtualDevice> devices = [];
    private readonly List<Entry> log = [];
    private readonly List<string> broken = [];
    internal int Sessions;
    /// <summary>A device that no adapter knows. It has no session type, so there is nothing to write to.</summary>
    public ImmutableArray<UnknownDevice> Unknown { get; set; } = [];

    /// <summary>Holds every search until it completes.</summary>
    public volatile TaskCompletionSource? ScanGate;
    public readonly SemaphoreSlim Searching = new(0);

    public IReadOnlyList<VirtualDevice> Devices => devices;
    public Entry[] Log { get { lock (log) return [.. log]; } }
    public string[] Broken { get { lock (broken) return [.. broken]; } }
    internal void Report(string rule) { lock (broken) broken.Add(rule); }
    internal void Record(string device, int session, Call call, Change? change)
    {
        lock (log) log.Add(new(log.Count, device, session, call, change));
    }

    public Task<IReadOnlyList<UnknownDevice>> InspectAsync(CancellationToken token) => Task.FromResult<IReadOnlyList<UnknownDevice>>(Unknown);

    public DeviceRegistry Registry() => new(devices.Select(d => d.Model).DistinctBy(m => m.Id).Select(m => new DeviceAdapter(m, new Backend(this, m.Id))), this);

    private sealed class Backend(VirtualBus bus, string model) : ISoundBackend
    {
        public async Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token)
        {
            if (bus.ScanGate is { } gate)
            {
                bus.Searching.Release();
                await gate.Task.WaitAsync(token).ConfigureAwait(false);
            }
            return [.. bus.devices.Where(d => d.Model.Id == model && d.Attached).Select(d => d.Identity)];
        }
        public Task<IDeviceSession> OpenAsync(DeviceIdentity identity, CancellationToken token) =>
            bus.devices.FirstOrDefault(d => d.Identity == identity)?.OpenAsync(token)
            ?? Task.FromException<IDeviceSession>(new DeviceException(Fault.Removed));
    }

    private VirtualDevice Add(DeviceModel model, string id, Transport transport, Sound sound, DeviceCapabilities features, int? battery)
    {
        var device = new VirtualDevice(this, model, id, transport, sound, features, battery);
        devices.Add(device);
        return device;
    }

    public static Curve Flat(int bands, double preamp = 0) =>
        new([.. Enumerable.Range(0, bands).Select(i => new Filter(Shape.Peak, (int)(40 * Math.Pow(400, i / (double)(bands - 1))), 1, 0))], preamp);

    private const Support Yes = Support.Supported, No = Support.Unsupported;
    private static readonly DeviceModel Gm01 = new("virtual.gm01", "Virtual", "GM01 Pro", DeviceKind.Headset, EqualizerLimits.TenBand);
    private static readonly DeviceModel Dac = new("virtual.dac", "Virtual", "USB DAC", DeviceKind.UsbDac);
    private static readonly DeviceModel Iem = new("virtual.iem", "Virtual", "DSP IEM", DeviceKind.DspIem,
        new(5, [Shape.Peak], 40, 16000, -12, 3, .5, 4, 1, -12, 0));
    private static readonly DeviceModel Tws = new("virtual.tws", "Virtual", "TWS", DeviceKind.TrueWireless);
    private static readonly DeviceModel Anc = new("virtual.anc", "Virtual", "ANC headphones", DeviceKind.Headset, EqualizerLimits.TenBand);

    public VirtualDevice AddGm01(string id) => Add(Gm01, id, Transport.UsbHid,
        new("1.5.3", Flat(10), false, true, new(true, 100, 0), OutputGain.Mid), new(Yes, No, Yes, Yes, Yes, Yes, Yes), 76);
    public VirtualDevice AddDac(string id) => Add(Dac, id, Transport.UsbHid,
        new("dac-1", null, null, true, null, OutputGain.Mid), new(No, No, No, No, Yes, No, Yes), null);
    public VirtualDevice AddIem(string id) => Add(Iem, id, Transport.UsbHid,
        new("iem-1", Flat(5), null, null, null, null), new(No, No, Yes, No, No, No, No), null);
    public VirtualDevice AddTws(string id) => Add(Tws, id, Transport.BluetoothLe,
        new("tws-1", null, null, null, new(true, 50, 0), null), new(Yes, No, No, No, No, Yes, No), 41);
    public VirtualDevice AddAnc(string id) => Add(Anc, id, Transport.Bluetooth,
        new("anc-1", Flat(10), false, null, null, null), new(Yes, No, Support.Restricted, Yes, No, No, No), 58);
}
