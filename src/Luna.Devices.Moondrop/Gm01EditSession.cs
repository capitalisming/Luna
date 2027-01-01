using Luna.Core;

namespace Luna.Devices.Moondrop;

/// <summary>One editing session, bound to a receiver. Invalidate on USB changes and suspend.
/// No HID handles retained between actions. No identifiers are exposed to persistence or UI.</summary>
public sealed class Gm01EditSession : IDisposable
{
    private readonly Guid container;
    private readonly CancellationTokenSource end = new();
    private int closed;
    public DspSnapshot Baseline { get; }
    public bool DualMicEnc { get; }
    public bool Indicator { get; }

    private Gm01EditSession(Guid id, DspSnapshot baseline, bool enc, bool led)
    {
        container = id;
        Baseline = baseline;
        DualMicEnc = enc;
        Indicator = led;
    }

    public static Task<Gm01EditSession> CaptureAsync(CancellationToken token) =>
        Gm01Reader.WithReceiverAsync(async (stream, id, ct) =>
        {
            var reader = new Gm01Reader(stream, ct, null);
            if (await reader.FirmwareAsync().ConfigureAwait(false) != "1.5.3") throw new DeviceException(Fault.Unsupported);
            var eq = await reader.DspAsync().ConfigureAwait(false);
            bool enc = await reader.EncAsync().ConfigureAwait(false);
            bool led = (await reader.ControlAsync(QueryKind.Led).ConfigureAwait(false))[4] == 1;
            return new Gm01EditSession(id, eq, enc, led);
        }, token);

    public Task<UpdateResult> ApplyAsync(DspSnapshot target, CancellationToken token) =>
        CommitAsync((s, t) => Gm01Configuration.ApplyCoreAsync(s, Baseline, target, false, t), token);

    public Task<UpdateResult> SetSwitchAsync(Gm01Switch control, bool enabled, CancellationToken token) =>
        CommitAsync((s, t) => Gm01Configuration.SwitchCoreAsync(s, control,
            control == Gm01Switch.Indicator ? Indicator : DualMicEnc, enabled, false, t), token);

    public Task<UpdateResult> SetPromptsEnabledAsync(PromptSettings expected, bool enabled, CancellationToken token)
    {
        if (expected == null || expected.Level > 100) throw new DeviceException(Fault.Invalid);
        return CommitAsync((s, t) => Gm01Configuration.FeatureAsync(s, QueryKind.Prompt,
            [(byte)(expected.Enabled ? 1 : 0), expected.Level, expected.VoiceId], (byte)(enabled ? 1 : 0), false, t), token);
    }

    public Task<UpdateResult> SetGainAsync(Gm01Gain expected, Gm01Gain desired, CancellationToken token)
    {
        if (expected is not (Gm01Gain.High or Gm01Gain.Mid) || desired is not (Gm01Gain.High or Gm01Gain.Mid))
            throw new DeviceException(Fault.Unsupported);
        return CommitAsync((s, t) => Gm01Configuration.FeatureAsync(s, QueryKind.Gain,
            [(byte)expected], (byte)desired, false, t), token);
    }

    private async Task<UpdateResult> CommitAsync(Func<Stream, CancellationToken, Task<UpdateResult>> operation, CancellationToken token)
    {
        if (Interlocked.CompareExchange(ref closed, 1, 0) != 0) throw new DeviceException(Fault.Invalid);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, end.Token);
        try
        {
            return await Gm01Reader.WithReceiverAsync((stream, id, ct) =>
            {
                if (id != container) throw new DeviceException(Fault.Removed);
                return operation(stream, ct);
            }, stop.Token).ConfigureAwait(false);
        }
        finally { Dispose(); }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref closed, 1);
        end.Cancel();
    }
}
