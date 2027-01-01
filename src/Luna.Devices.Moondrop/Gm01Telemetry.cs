using Luna.Core;

namespace Luna.Devices.Moondrop;

/// <summary>Explicit, one-shot reads from a single attached GM01 Pro. No polling or saved handles.</summary>
public static class Gm01Telemetry
{
    public static Task<Reading> ReadStatusAsync(CancellationToken token) =>
        Gm01Reader.RunAsync(reader => reader.StatusAsync(), token);

    public static Task<DspSnapshot> ReadEqualizerAsync(CancellationToken token) =>
        Gm01Reader.RunAsync(reader => reader.DspAsync(), token);

    public static Task<string> ReadFirmwareAsync(CancellationToken token) =>
        Gm01Reader.RunAsync(reader => reader.FirmwareAsync(), token);

    public static Task<bool> ReadDualMicEncAsync(CancellationToken token) =>
        Gm01Reader.RunAsync(reader => reader.EncAsync(), token);
}
