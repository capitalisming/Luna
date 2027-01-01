using System.Buffers.Binary;
using Luna.Core;

namespace Luna.Devices.Moondrop;

public enum UpdateResult { Unchanged, Applied, Restored, Uncertain }

/// <summary>Only for explicit user actions, with other configuration clients closed.
/// An uncertain outcome requires a fresh read. Never retry a change automatically.</summary>
internal static class Gm01Configuration
{
    private static async Task SendAsync(Stream io, byte[] frame, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(2000);
        await Task.Delay(65, limit.Token).ConfigureAwait(false);
        await io.WriteAsync(frame, limit.Token).ConfigureAwait(false);
        await Task.Delay(75, limit.Token).ConfigureAwait(false);
    }

    // Curve writes are paced like the vendor app. The readback catches a lost one.
    private static async Task SendCurveAsync(Stream io, byte[] frame, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(2000);
        await io.WriteAsync(frame, limit.Token).ConfigureAwait(false);
        await Task.Delay(25, limit.Token).ConfigureAwait(false);
    }

    private static byte[] Encode(DspSnapshot profile, int index)
    {
        var data = new byte[64];
        data[0] = 0x4B;
        data[1] = 1;
        if (index == -1)
        {
            data[2] = 0x23;
            data[3] = 2;
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(4), checked((short)(profile.PreampDb * 256)));
        }
        else
        {
            var b = profile.Bands[index];
            data[2] = 9;
            data[3] = 11;
            data[5] = (byte)index;
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8), checked((ushort)b.Hertz));
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(10), checked((short)(b.Q * 256)));
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(12), checked((short)(b.GainDb * 256)));
            data[14] = (byte)b.TypeCode;
        }
        return data;
    }

    private static async Task<Gm01Reader> StartAsync(Stream stream, CancellationToken ct)
    {
        var reader = new Gm01Reader(stream, ct, null);
        if (await reader.FirmwareAsync().ConfigureAwait(false) != "1.5.3")
            throw new DeviceException(Fault.Unsupported);
        return reader;
    }

    private static void Validate(DspSnapshot expected, DspSnapshot target)
    {
        if (!Gm01Profiles.Same(Gm01Profiles.Normalize(expected), expected) ||
            !Gm01Profiles.Same(Gm01Profiles.Normalize(target), target)) throw new DeviceException(Fault.Invalid);
        // Restrict live writes to peaking and monotonic shelves. Keep untested pass/disable modes preview-only.
        if (expected.Bands.Concat(target.Bands).Any(b => b.TypeCode is < 1 or > 3 || (b.TypeCode != 2 && b.Q > 1)))
            throw new DeviceException(Fault.Unsupported);
        if (Gm01Level.Peak(target) > Gm01Level.Tolerance)
            throw new DeviceException(Fault.Invalid);
    }

    // The state after each write. Index -1 is the preamp. Bands change one at a time, so a boost can
    // briefly lose the cut that masks it. The preamp stays low enough for every state in between.
    private static List<(int Index, DspSnapshot State)> Plan(DspSnapshot initial, DspSnapshot target, int[] order)
    {
        var states = new List<DspSnapshot>();
        var bands = initial.Bands;
        foreach (int index in order)
            states.Add(new(bands = bands.SetItem(index, target.Bands[index]), 0));
        double hold = Math.Min(initial.PreampDb, target.PreampDb);
        double peak = states.SkipLast(1).Select(Gm01Level.Peak).DefaultIfEmpty(0).Max();
        if (hold + peak > Gm01Level.Tolerance) hold = Math.Floor(-peak * 256) / 256;
        if (hold < -96) throw new DeviceException(Fault.Invalid);

        var steps = new List<(int, DspSnapshot)>();
        if (hold < initial.PreampDb) steps.Add((-1, initial with { PreampDb = hold }));
        steps.AddRange(order.Zip(states, (index, state) => (index, state with { PreampDb = hold })));
        if (hold < target.PreampDb) steps.Add((-1, target));
        return steps;
    }

    internal static async Task<UpdateResult> ApplyCoreAsync(Stream stream, DspSnapshot expected, DspSnapshot target,
        bool trial, CancellationToken ct, Action<string>? report = null)
    {
        Validate(expected, target);
        var reader = await StartAsync(stream, ct).ConfigureAwait(false);
        var initial = await reader.DspAsync().ConfigureAwait(false);
        if (!Gm01Profiles.Same(initial, expected)) throw new DeviceException(Fault.Invalid);
        return await WriteCurveAsync(stream, reader, initial, target,
            Enumerable.Range(0, 10).Where(i => initial.Bands[i] != target.Bands[i]), trial, ct, report).ConfigureAwait(false);
    }

    /// <summary>Replaces the whole curve without reading the ten bands first, which would take over a second.
    /// The preamp is read: it decides how loud any band can get, so another program's value stops the write.
    /// Every band is written, so a band changed elsewhere in the meantime cannot survive.</summary>
    internal static async Task<UpdateResult> ReplaceCoreAsync(Stream stream, DspSnapshot confirmed, DspSnapshot target,
        CancellationToken ct)
    {
        Validate(confirmed, target);
        if (Gm01Profiles.Same(confirmed, target)) return UpdateResult.Unchanged;
        var reader = await StartAsync(stream, ct).ConfigureAwait(false);
        if (await reader.PreampAsync().ConfigureAwait(false) != confirmed.PreampDb) throw new DeviceException(Fault.Invalid);
        return await WriteCurveAsync(stream, reader, confirmed, target, Enumerable.Range(0, 10), false, ct, null).ConfigureAwait(false);
    }

    private static async Task<UpdateResult> WriteCurveAsync(Stream stream, Gm01Reader reader, DspSnapshot initial,
        DspSnapshot target, IEnumerable<int> bands, bool trial, CancellationToken ct, Action<string>? report)
    {
        var order = bands
            .OrderBy(i => Math.Max(0, target.Bands[i].GainDb) - Math.Max(0, initial.Bands[i].GainDb)).ToArray();
        var steps = Plan(initial, target, order);
        if (steps.Count == 0) return UpdateResult.Unchanged;
        var applied = new Stack<(int Index, DspSnapshot Before)>();
        var state = initial;
        var result = UpdateResult.Uncertain;
        bool matched = false;
        try
        {
            foreach (var (index, next) in steps)
            {
                ct.ThrowIfCancellationRequested();
                applied.Push((index, state));
                state = next;
                await SendCurveAsync(stream, Encode(next, index), ct).ConfigureAwait(false);
                // Boosts rely on a lowered preamp, so confirm it before the first band.
                if (index == -1 && applied.Count == 1 && steps.Count > 1 &&
                    await reader.PreampAsync().ConfigureAwait(false) != next.PreampDb) throw new DeviceException(Fault.Write);
            }
            var observed = await reader.DspAsync().ConfigureAwait(false);
            matched = Gm01Profiles.Same(observed, target);
            report?.Invoke($"EQ target matched={matched}, preamp={observed.PreampDb}, bands matched={observed.Bands.Count(b => b == target.Bands[b.Index])}/10");
            if (matched && !trial) result = UpdateResult.Applied;
        }
        catch (Exception ex) when (ex is IOException or DeviceException or OperationCanceledException)
        {
            report?.Invoke($"EQ interrupted: {ex.GetType().Name}");
        }
        finally
        {
            if (result != UpdateResult.Applied && applied.Count > 0)
            {
                using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(9));
                try
                {
                    // A band not reached yet may hold a value from another program. It goes first, while the
                    // preamp is still at its lowest.
                    foreach (int index in order.Where(i => applied.All(a => a.Index != i)))
                        await SendAsync(stream, Encode(initial, index), recovery.Token).ConfigureAwait(false);
                    // Reverse dependency order. Never restore through a replacement handle.
                    foreach (var (index, before) in applied)
                        await SendAsync(stream, Encode(before, index), recovery.Token).ConfigureAwait(false);
                    var restored = await new Gm01Reader(stream, recovery.Token, null).DspAsync().ConfigureAwait(false);
                    if (Gm01Profiles.Same(restored, initial)) result = UpdateResult.Restored;
                }
                catch (Exception ex) when (ex is IOException or DeviceException or OperationCanceledException)
                { result = UpdateResult.Uncertain; }
            }
        }
        report?.Invoke($"EQ result={result}");
        if (trial && !matched && result == UpdateResult.Restored) throw new DeviceException(Fault.Write);
        return result;
    }

    internal static async Task<UpdateResult> SwitchCoreAsync(Stream stream, Gm01Switch control, bool? expected, bool? target,
        bool trial, CancellationToken ct, Action<string>? report = null)
    {
        byte[]? current = expected.HasValue ? [(byte)(expected.Value ? 1 : 0)] : null;
        byte? requested = target.HasValue ? (byte)(target.Value ? 1 : 0) : null;
        return await FeatureAsync(stream, Gm01Controls.Kind(control), current, requested, trial, ct, report).ConfigureAwait(false);
    }

    internal static async Task<UpdateResult> FeatureAsync(Stream stream, QueryKind kind, byte[]? expected, byte? target,
        bool trial, CancellationToken ct, Action<string>? report = null)
    {
        if (kind is not (QueryKind.Prompt or QueryKind.Gain or QueryKind.DualMicEnc or QueryKind.Led)
            || target is > 1 || (!trial && (expected == null || target == null)))
            throw new DeviceException(Fault.Invalid);
        var reader = await StartAsync(stream, ct).ConfigureAwait(false);
        static byte[] Payload(byte[] frame) => frame[4..(4 + frame[3])];
        var initial = Payload(await reader.ControlAsync(kind).ConfigureAwait(false));
        if ((expected != null && !expected.SequenceEqual(initial)) || initial[0] > 1)
            throw new DeviceException(Fault.Invalid);
        var desired = (byte[])initial.Clone();
        desired[0] = target ?? (byte)(1 - initial[0]);
        if (desired[0] == initial[0]) return UpdateResult.Unchanged;
        byte[] Frame(byte[] value)
        {
            var data = new byte[64];
            data[0] = 0x4B; data[1] = 1; data[2] = (byte)kind; data[3] = (byte)value.Length;
            value.CopyTo(data, 4);
            return data;
        }

        report?.Invoke($"{kind} original={initial[0]}, target={desired[0]}");
        var result = UpdateResult.Uncertain;
        bool matched = false;
        ct.ThrowIfCancellationRequested();
        try
        {
            await SendAsync(stream, Frame(desired), ct).ConfigureAwait(false);
            matched = Payload(await reader.ControlAsync(kind).ConfigureAwait(false)).SequenceEqual(desired);
            report?.Invoke($"{kind} target matched={matched}");
            if (matched && !trial) result = UpdateResult.Applied;
        }
        catch (Exception ex) when (ex is IOException or DeviceException or OperationCanceledException)
        { report?.Invoke($"{kind} interrupted: {ex.GetType().Name}"); }
        finally
        {
            if (result != UpdateResult.Applied)
            {
                using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                try
                {
                    await SendAsync(stream, Frame(initial), recovery.Token).ConfigureAwait(false);
                    var restored = await new Gm01Reader(stream, recovery.Token, null).ControlAsync(kind).ConfigureAwait(false);
                    if (Payload(restored).SequenceEqual(initial)) result = UpdateResult.Restored;
                }
                catch (Exception ex) when (ex is IOException or DeviceException or OperationCanceledException)
                { result = UpdateResult.Uncertain; }
            }
        }
        report?.Invoke($"{kind} result={result}");
        if (trial && !matched && result == UpdateResult.Restored) throw new DeviceException(Fault.Write);
        return result;
    }
}
