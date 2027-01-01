using System.Collections.Concurrent;
using System.Diagnostics;
using Luna.Core;
using Luna.Devices.Moondrop;
using Failure = Luna.Core.Fault;

// Software fault simulation of every frame of a change, before anyone pulls a real receiver.
// A scripted headset in memory keeps its own curve and settings. Nothing here can reach hardware.
internal static class FaultChecks
{
    private const double Limit = 1d / 256 + 1e-9;

    internal enum Kind { Removed, HeadsetOff, NoReply, NoReplyForever, LateReply, Corrupt, Lost, Cancel, Denied, DeniedForever }

    // At counts frames from the moment the headset is armed. Took: the frame had its effect before the fault.
    internal readonly record struct Glitch(Kind Kind, int At, bool Took = false, int Code = 1167);

    internal sealed class Headset : MemoryStream
    {
        internal readonly ConfigurationChecks.Device Device = new();
        internal readonly List<string> Trace = [];
        internal List<Glitch> Glitches = [];
        internal CancellationTokenSource Cancel = new();
        internal bool Removed, Hang, RefuseWrites;
        internal int Overlaps, WriteFrames, Refused;
        internal int StaleAt, StaleCount; // Copies of the previous reply that arrive in front of the reply at this frame.
        private byte[]? previous;
        private int code = 1167;
        private bool off, silent, awaiting, late, denied;
        private readonly Queue<byte[]> replies = new();

        internal void Arm(params Glitch[] glitches)
        {
            Glitches = [.. glitches];
            Trace.Clear();
            WriteFrames = 0;
        }

        // The receiver is plugged in again and the headset is on. Its settings are whatever it held.
        internal void Heal()
        {
            Removed = off = silent = late = awaiting = denied = false;
            Glitches = [];
            replies.Clear();
            Cancel = new();
        }

        // Every transaction opens a new, flushed handle.
        internal void Open()
        {
            replies.Clear();
            awaiting = late = false;
        }

        private IOException Gone() => new("Removed", unchecked((int)0x80070000) | code);

        // Win32 error 5, which a FileStream reports with this type and not as an IOException.
        private static UnauthorizedAccessException Refusal() => new("Access is denied");

        private async Task<OperationCanceledException> TimeoutAsync(CancellationToken token)
        {
            if (Hang) await Task.Delay(Timeout.Infinite, token); // Ends only through the caller's own deadline.
            return new OperationCanceledException();
        }

        private async Task<byte[]?> ForwardAsync(byte[] frame)
        {
            await Device.WriteAsync(frame);
            if (frame[1] != 128) return null;
            var reply = new byte[64];
            await Device.ReadExactlyAsync(reply);
            return reply;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            var frame = input.ToArray();
            bool query = frame[1] == 128;
            if (query && awaiting) Overlaps++;
            if (Removed) throw Gone();
            if (!query)
            {
                if (RefuseWrites) { Refused++; throw new IOException("Refused by the test"); }
                WriteFrames++;
            }
            Trace.Add((query ? "R" : "W") + frame[2] + (frame[2] == 9 ? "." + frame[5] : ""));
            var glitch = Glitches.Where(g => g.At == Trace.Count).Select(g => (Glitch?)g).FirstOrDefault();
            bool mute = false, corrupt = false;
            if (denied) throw Refusal();
            switch (glitch?.Kind)
            {
                case Kind.Removed:
                    if (!query && glitch.Value.Took && !off) await ForwardAsync(frame);
                    Removed = true;
                    code = glitch.Value.Code;
                    throw Gone();
                case Kind.Denied or Kind.DeniedForever:
                    if (!query && glitch.Value.Took && !off) await ForwardAsync(frame);
                    denied = glitch.Value.Kind == Kind.DeniedForever;
                    throw Refusal();
                case Kind.HeadsetOff: off = true; break;
                case Kind.NoReplyForever: silent = true; break;
                case Kind.NoReply when !query:
                    if (glitch.Value.Took && !off) await ForwardAsync(frame);
                    throw await TimeoutAsync(token);
                case Kind.NoReply: mute = true; break;
                case Kind.LateReply: late = true; break;
                case Kind.Corrupt: corrupt = true; break;
                case Kind.Lost when !query: return;
                case Kind.Lost: mute = true; break;
                case Kind.Cancel:
                    Cancel.Cancel();
                    if (!glitch.Value.Took) token.ThrowIfCancellationRequested(); // Recovery has its own token.
                    break;
            }
            if (!query)
            {
                if (!off) await ForwardAsync(frame);
                return;
            }
            awaiting = true;
            // A switched off headset answers nothing but the link query of the receiver.
            if (mute || silent || off && frame[2] != 49) return;
            var reply = (await ForwardAsync(frame))!;
            if (off) reply[4] = 0;
            if (corrupt) reply[3] = 0;
            if (Trace.Count == StaleAt)
                for (int i = 0; i < StaleCount; i++) replies.Enqueue(previous!);
            previous = reply;
            replies.Enqueue(reply);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> output, CancellationToken token = default)
        {
            await Task.Yield();
            try
            {
                if (Removed) throw Gone();
                // The late reply stays queued and arrives in front of the next one.
                if (late) { late = false; throw await TimeoutAsync(token); }
                if (!replies.TryDequeue(out var reply)) throw await TimeoutAsync(token);
                reply.CopyTo(output);
                return 64;
            }
            finally { awaiting = false; }
        }
    }

    // Maps errors and deadlines the way Gm01Reader.WithReceiverAsync does.
    internal sealed class Port(Headset headset) : IReceiver
    {
        private readonly Guid id = Guid.NewGuid();

        public async Task<T> UseAsync<T>(Func<Stream, Guid, CancellationToken, Task<T>> action, CancellationToken ct)
        {
            if (headset.Removed) throw new DeviceException(Failure.Removed);
            headset.Open();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                var result = await action(headset, id, deadline.Token);
                deadline.Token.ThrowIfCancellationRequested();
                return result;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new DeviceException(Failure.Timeout); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { throw new DeviceException(Gm01Reader.MapError(e.HResult & 65535)); }
        }

        public Task<WindowsLevels?> AudioAsync(CancellationToken ct) => Task.FromResult<WindowsLevels?>(null);
    }

    internal sealed class Usb(Headset headset) : ISoundBackend
    {
        private readonly Port port = new(headset);
        internal LiveSession Session() => new(port, LiveSessionChecks.Inventory.Identity, this);

        public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DeviceIdentity>>(headset.Removed ? [] : [LiveSessionChecks.Inventory.Identity]);

        public Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token) =>
            Task.FromResult<IDeviceSession>(Session());
    }

    private sealed record Plan(string Name, Action<Headset> Start, Func<Sound, Change> Change,
        Func<Headset, bool> HoldsOld, Func<Headset, bool> HoldsNew, bool Curve);

    private static readonly ConcurrentDictionary<string, double> Peaks = new();
    private static readonly ConcurrentBag<(string Rule, string Case)> Violations = [];
    private static int cases;

    // The deadlines in src are real time. With all cases started at once, few processors leave a case
    // waiting past them, which looks like a fault nobody injected. So only this many run at a time.
    private static readonly SemaphoreSlim Slots = new(Environment.ProcessorCount * PerProcessor);
    private const int PerProcessor = 96; // A case mostly sleeps between frames.

    // Taken before a case creates its session and with it any timer.
    private static async Task BoundedAsync(Func<Task> body)
    {
        await Slots.WaitAsync();
        try { await body(); }
        finally { Slots.Release(); }
    }

    private static double Peak(DspSnapshot state) => Peaks.GetOrAdd(string.Join(';', state.Bands) + state.PreampDb,
        _ => PeakOracle.Peak(new Curve(
            [.. state.Bands.Select(b => new Filter((Shape)b.TypeCode, b.Hertz, b.Q, b.GainDb))], state.PreampDb)));

    private static Plan CurvePlan(string name, Curve from, Curve to) => new(name,
        h => h.Device.Snapshot = SoundProfiles.Encode(from),
        s => new SetCurve(s, to),
        h => Gm01Profiles.Same(h.Device.Snapshot, SoundProfiles.Encode(from)),
        h => Gm01Profiles.Same(h.Device.Snapshot, SoundProfiles.Encode(to)), true);

    private static Curve Make(double preamp, params Filter[] used) => PreampChecks.Make(preamp, used);
    private static Filter Peaking(int hz, double gain) => PreampChecks.Peaking(hz, gain);

    private static readonly Plan[] Curves =
    [
        CurvePlan("flat to boost", Make(0), Make(-7, Peaking(1000, 6))),
        CurvePlan("boost to flat", Make(-7, Peaking(1000, 6)), Make(0)),
        CurvePlan("boost to other boost", Make(-7, Peaking(1000, 6)), Make(-9, Peaking(4000, 8))),
        CurvePlan("masked boosts", Make(0, Peaking(1000, 12), Peaking(1000, -12)),
            Make(0, Peaking(4000, 12), Peaking(4000, -12))),
        CurvePlan("from preamp -12", Make(-12, Peaking(250, 4)), Make(-3, Peaking(250, 2), Peaking(8000, -6)))
    ];

    private static readonly Plan[] Settings =
    [
        new("ENC on", _ => { }, s => new SetEnc(s, true), h => !h.Device.Enc, h => h.Device.Enc, false),
        new("indicator off", _ => { }, s => new SetLed(s, false), h => h.Device.Led, h => !h.Device.Led, false),
        new("prompts off", _ => { }, s => new SetVoice(s, false), h => h.Device.Prompt == 1, h => h.Device.Prompt == 0, false),
        new("gain Mid", _ => { }, s => new SetGain(s, OutputGain.Mid), h => h.Device.Gain == 0, h => h.Device.Gain == 1, false)
    ];

    private static async Task<(Headset, LiveSession, Sound)> OpenAsync(Plan plan)
    {
        var headset = new Headset();
        plan.Start(headset);
        var session = new Usb(headset).Session();
        var sound = (await session.ReadAsync(default)).Sound ?? throw new InvalidOperationException("Fault simulation: first read");
        headset.Arm();
        return (headset, session, sound);
    }

    private static async Task<List<string>> TraceAsync(Plan plan, params Glitch[] glitches)
    {
        List<string> trace = [];
        await BoundedAsync(async () => trace = await UnboundedTraceAsync(plan, glitches));
        return trace;
    }

    private static async Task<List<string>> UnboundedTraceAsync(Plan plan, Glitch[] glitches)
    {
        var (headset, session, sound) = await OpenAsync(plan);
        headset.Arm(glitches);
        try { await session.SubmitAsync(plan.Change(sound), headset.Cancel.Token); }
        catch (DeviceException) { if (glitches.Length == 0) throw; }
        return [.. headset.Trace];
    }

    // Every fault that can hit one frame.
    private static List<Glitch> At(List<string> trace, int at) => trace[at - 1].StartsWith('W')
        ? [new(Kind.Removed, at), new(Kind.Removed, at, true), new(Kind.Lost, at), new(Kind.HeadsetOff, at),
            new(Kind.NoReply, at, true), new(Kind.Cancel, at, true), new(Kind.NoReply, at), new(Kind.Cancel, at),
            new(Kind.Removed, at, false, 2)]
        : [new(Kind.LateReply, at), new(Kind.Removed, at), new(Kind.NoReply, at), new(Kind.Corrupt, at),
            new(Kind.HeadsetOff, at), new(Kind.NoReplyForever, at), new(Kind.Cancel, at), new(Kind.Removed, at, false, 2)];

    // Access refused at one frame, once or from then on. Write frames are also refused after they took effect.
    private static List<Glitch> Refusals(List<string> trace, int at) => trace[at - 1].StartsWith('W')
        ? [new(Kind.Denied, at), new(Kind.Denied, at, true), new(Kind.DeniedForever, at), new(Kind.DeniedForever, at, true)]
        : [new(Kind.Denied, at), new(Kind.DeniedForever, at)];

    private static Task CaseAsync(Plan plan, List<string> trace, bool hang, params Glitch[] glitches) =>
        BoundedAsync(() => RunCaseAsync(plan, trace, hang, glitches));

    private static async Task RunCaseAsync(Plan plan, List<string> trace, bool hang, Glitch[] glitches)
    {
        Interlocked.Increment(ref cases);
        var (headset, session, sound) = await OpenAsync(plan);
        headset.Arm(glitches);
        headset.Hang = hang;
        var last = glitches[^1];
        string where = $"{plan.Name}: {string.Join(" then ", glitches.Select(g =>
            $"{g.Kind}{(g.Took ? "+applied" : "")} at frame {g.At} ({(g.At <= trace.Count ? trace[g.At - 1] : "?")})"))}" +
            (hang ? " [real deadline]" : "");
        string group = $"{(glitches.Length > 1 ? "during recovery, " : "")}{last.Kind}";
        void Violate(string rule) => Violations.Add(($"{rule} [{group}{(plan.Curve ? "" : ", single setting")}]", where));

        var timer = Stopwatch.StartNew();
        string outcome;
        var change = plan.Change(sound);
        try
        {
            var reading = await session.SubmitAsync(change, headset.Cancel.Token).WaitAsync(TimeSpan.FromSeconds(30));
            outcome = "Applied";
            if (reading.Linked != true) Violate("success without a link");
        }
        catch (DeviceException e) { outcome = e.Fault.ToString(); }
        catch (OperationCanceledException) { outcome = "Cancelled"; }
        catch (TimeoutException) { Violate("the call never ended"); return; }
        catch (Exception e) { outcome = e.GetType().Name; Violate("unexpected " + outcome); }

        bool old = plan.HoldsOld(headset), target = plan.HoldsNew(headset);
        int writes = headset.WriteFrames;
        // 1. Peak limit of every state, the one left behind included.
        if (plan.Curve && headset.Device.States.Append(headset.Device.Snapshot).Any(s => Peak(s) > Limit))
            Violate("peak limit exceeded");
        // 2. The outcome tells the truth.
        if (outcome == "Applied" && !target) Violate("Applied, but the headset does not hold the target");
        if (outcome == "Restored" && !old) Violate("Restored, but the headset does not hold the old value");
        if (outcome is not ("Applied" or "Restored" or "Uncertain" or "Cancelled") && (writes > 0 || !old))
            Violate($"{outcome} after a write was sent");
        // A refusal before the first write frame changes nothing. Later a transient one is restored.
        if (last.Kind is Kind.Denied or Kind.DeniedForever)
        {
            if (glitches.Length == 1 && last.At <= trace.FindIndex(o => o.StartsWith('W')))
            {
                if (outcome != "Denied" || writes > 0 || !old) Violate($"{outcome} for a refusal before the first write");
            }
            else if (glitches.Length == 1 && last.Kind == Kind.Denied)
            {
                if (outcome != "Restored" || !old) Violate($"{outcome}{(old ? "" : ", old value lost")} instead of Restored");
            }
            else if (!(outcome == "Uncertain" || last.Kind == Kind.Denied && outcome == "Restored" && old))
                Violate($"{outcome} instead of Uncertain");
        }
        // 3. Deadlines and one query at a time.
        if (timer.Elapsed > TimeSpan.FromSeconds(20)) Violate($"took {timer.Elapsed.TotalSeconds:F1} s");
        if (headset.Overlaps > 0) Violate("second query while one was unanswered");
        // 4. A single fault must not end worse than Restored. Cancellation means sleep or exit.
        bool once = glitches.Length == 1 && last.Kind is Kind.NoReply or Kind.LateReply or Kind.Corrupt or Kind.Lost;
        if (once && writes > 0 && outcome is "Uncertain" or "Cancelled")
            Violate(old ? "Uncertain although the old value was restored on the headset"
                : target ? "Uncertain although the headset holds the target" : "single fault left a mixed state");
        if (last.Kind == Kind.Cancel && !old && !target) Violate("cancellation left a mixed state");
        // 5. After a failed change the session needs a fresh read before it writes again.
        if (writes > 0 && outcome != "Applied")
        {
            headset.Heal();
            headset.RefuseWrites = true;
            try { await session.SubmitAsync(change, default); }
            catch (DeviceException) { }
            if (headset.Refused > 0) Violate("the session writes again without a fresh read");
        }
    }

    private static IEnumerable<Task> SweepAsync(Plan plan, List<string> trace) =>
        Enumerable.Range(1, trace.Count).SelectMany(at => At(trace, at)).Select(g => CaseAsync(plan, trace, false, g));

    // A first fault forces the recovery. A second one then hits each of its frames.
    private static async Task<List<Task>> RecoveryAsync(Plan plan, List<string> trace, bool early,
        Func<List<string>, int, List<Glitch>>? faults = null)
    {
        int write = early ? trace.FindIndex(o => o.StartsWith('W')) + 2 : trace.FindLastIndex(o => o.StartsWith('W')) + 1;
        var trigger = new Glitch(early ? Kind.NoReply : Kind.Lost, write);
        // A lost write that changes nothing needs no recovery. Make the loss visible through the readback.
        var full = await TraceAsync(plan, trigger);
        if (full.Count <= trace.Count)
        {
            trigger = new Glitch(Kind.Corrupt, trace.Count - 1);
            full = await TraceAsync(plan, trigger);
        }
        int start = early ? write : trigger.At;
        return [.. Enumerable.Range(start + 1, Math.Max(0, full.Count - start))
            .SelectMany(at => (faults ?? At)(full, at)).Where(g => !(g.Kind == Kind.Removed && g.Code == 2))
            .Select(g => CaseAsync(plan, full, false, trigger, g))];
    }

    // DeviceController over LiveSession: after a permanent failure nothing stale stays and nothing is replayed.
    private static Task ControllerAsync(Plan plan, List<string> trace, Glitch glitch) =>
        BoundedAsync(() => RunControllerAsync(plan, trace, glitch));

    private static async Task RunControllerAsync(Plan plan, List<string> trace, Glitch glitch)
    {
        Interlocked.Increment(ref cases);
        var headset = new Headset();
        plan.Start(headset);
        await using var controller = new DeviceController(new Usb(headset));
        await controller.RefreshAsync();
        var sound = controller.State.Confirmed?.Sound ?? throw new InvalidOperationException("Fault simulation: not connected");
        headset.Arm(glitch);
        string where = $"{plan.Name}: {glitch.Kind}{(glitch.Took ? "+applied" : "")} at frame {glitch.At} ({trace[glitch.At - 1]})";
        void Violate(string rule) => Violations.Add(($"controller: {rule} [{glitch.Kind}]", where));
        var change = plan.Change(sound);
        try { await controller.SubmitAsync(change); }
        catch (DeviceException) { }

        var state = controller.State;
        if (state.Saving) Violate("still saving");
        if (state.Status == Connection.Connected)
        {
            // Only a change that completed may stay connected, and then with what the headset holds.
            var shown = state.Confirmed!.Sound!;
            bool truthful = plan.Curve
                ? shown.Eq != null && Gm01Profiles.Same(SoundProfiles.Encode(shown.Eq), headset.Device.Snapshot)
                : shown.Enc == headset.Device.Enc && shown.Led == headset.Device.Led &&
                  shown.Prompts?.Enabled == (headset.Device.Prompt == 1) && (byte?)shown.Gain == headset.Device.Gain;
            if (!truthful || state.Error != Failure.None) Violate("Connected with a stale value");
            return;
        }
        if (state.Confirmed != null) Violate("a confirmed reading survived the failure");
        int sent = headset.WriteFrames;
        try { await controller.SubmitAsync(change); Violate("a later write was accepted"); }
        catch (DeviceException) { }
        if (headset.WriteFrames != sent) Violate("a later write reached the headset");
        headset.Heal();
        var held = headset.Device.Snapshot;
        await controller.RefreshAsync();
        if (controller.State is not { Status: Connection.Connected, Stale: false }) Violate("no reconnect by refresh");
        if (headset.WriteFrames != sent || !Gm01Profiles.Same(held, headset.Device.Snapshot)) Violate("replayed after reconnect");
    }

    private static IEnumerable<Task> PermanentAsync(Plan plan, List<string> trace) =>
        Enumerable.Range(1, trace.Count)
            .SelectMany(at => At(trace, at).Where(g => g.Kind is Kind.Removed or Kind.HeadsetOff or Kind.NoReplyForever && g.Code != 2))
            .Select(g => ControllerAsync(plan, trace, g));

    // Plans run side by side. Within one, the positions come from the frames of an undisturbed change.
    private static async Task PlanAsync(Plan plan)
    {
        await Task.Yield();
        var trace = await TraceAsync(plan);
        List<Task> runs = [.. SweepAsync(plan, trace)];
        var recoveries = new List<Task<List<Task>>>();
        if (!plan.Curve) recoveries.Add(RecoveryAsync(plan, trace, false));
        // Recovery after a late failure and after an early one, which leaves bands that were never reached.
        if (plan.Name is "boost to other boost" or "masked boosts")
        {
            recoveries.Add(RecoveryAsync(plan, trace, false));
            recoveries.Add(RecoveryAsync(plan, trace, true));
        }
        if (plan.Name is "boost to other boost" or "indicator off") runs.AddRange(PermanentAsync(plan, trace));
        if (!plan.Curve || plan.Name is "boost to flat" or "boost to other boost")
            runs.AddRange(Enumerable.Range(1, trace.Count).SelectMany(at => Refusals(trace, at))
                .Select(g => CaseAsync(plan, trace, false, g)));
        if (plan.Name is "boost to other boost" or "indicator off")
        {
            recoveries.Add(RecoveryAsync(plan, trace, false, Refusals));
            if (plan.Curve) recoveries.Add(RecoveryAsync(plan, trace, true, Refusals));
        }
        if (plan.Name == "flat to boost")
        {
            // The same faults with replies that really never come.
            int readback = trace.FindLastIndex(o => o.StartsWith('W')) + 2;
            runs.Add(CaseAsync(plan, trace, true, new Glitch(Kind.NoReply, readback)));
            runs.Add(CaseAsync(plan, trace, true, new Glitch(Kind.NoReplyForever, readback)));
            runs.Add(CaseAsync(plan, trace, true, new Glitch(Kind.NoReply, readback - 4)));
        }
        foreach (var found in await Task.WhenAll(recoveries)) runs.AddRange(found);
        await Task.WhenAll(runs);
    }

    internal static async Task RunAsync()
    {
        var timer = Stopwatch.StartNew();
        await Task.WhenAll(Curves.Concat(Settings).Select(PlanAsync));

        if (!Violations.IsEmpty)
        {
            foreach (var rule in Violations.GroupBy(v => v.Rule).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                Console.WriteLine($"FAULT {rule.Key}: {rule.Count()} cases");
                foreach (var example in rule.Select(v => v.Case).Order(StringComparer.Ordinal)
                    .Take(Environment.GetEnvironmentVariable("LUNA_FAULT_ALL") == "1" ? int.MaxValue : 2))
                    Console.WriteLine($"    {example}");
            }
            throw new InvalidOperationException(
                $"Fault simulation: {Violations.Count} violations in {cases} cases, {timer.Elapsed.TotalSeconds:F1} s.");
        }
        Console.WriteLine($"Fault simulation passed: {cases} cases in {timer.Elapsed.TotalSeconds:F1} s, cpu {Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds:F1}, oracle states {Peaks.Count}.");
    }
}
