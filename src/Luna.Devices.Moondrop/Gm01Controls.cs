using Luna.Core;

namespace Luna.Devices.Moondrop;

public enum Gm01Switch { DualMicEnc, Indicator }
public enum Gm01Gain { High, Mid, Low }
public enum Gm01NoiseMode { Off, Cancel, Transparency, Wind, Adaptive, Live }
public sealed record PromptSettings(bool Enabled, byte Level, byte VoiceId);

public static class Gm01Controls
{
    internal static QueryKind Kind(Gm01Switch control) => control switch
    {
        Gm01Switch.Indicator => QueryKind.Led,
        Gm01Switch.DualMicEnc => QueryKind.DualMicEnc,
        _ => throw new DeviceException(Fault.Invalid)
    };

    public static Task<bool> ReadSwitchAsync(Gm01Switch control, CancellationToken token) =>
        Gm01Reader.RunAsync(async r => (await r.ControlAsync(Kind(control)).ConfigureAwait(false))[4] == 1, token);

    public static Task<PromptSettings> ReadPromptsAsync(CancellationToken token) =>
        Gm01Reader.RunAsync(async r =>
        {
            var data = await r.ControlAsync(QueryKind.Prompt).ConfigureAwait(false);
            return new PromptSettings(data[4] == 1, data[5], data[6]);
        }, token);

    public static Task<Gm01Gain> ReadGainAsync(CancellationToken token) =>
        Gm01Reader.RunAsync(async r => (Gm01Gain)(await r.ControlAsync(QueryKind.Gain).ConfigureAwait(false))[4], token);

    public static Task<Gm01NoiseMode> ReadNoiseModeAsync(CancellationToken token) =>
        Gm01Reader.RunAsync(async r => (Gm01NoiseMode)(await r.ControlAsync(QueryKind.Noise).ConfigureAwait(false))[4], token);
}
