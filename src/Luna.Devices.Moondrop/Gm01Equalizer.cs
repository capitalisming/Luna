using System.Buffers.Binary;
using Luna.Core;

namespace Luna.Devices.Moondrop;

/// <summary>Capabilities established by readback on the first GM01 Pro revision.
/// The host must obtain an explicit user action and stop other control clients before each change.
/// No slot changes, NVM save, coefficient uploads or background replay.</summary>
public static class Gm01Equalizer
{
    private static readonly int[] Frequencies = [25, 53, 113, 240, 509, 1082, 2299, 4885, 10378, 20000];
    internal const int VerifiedIndex = 5;

    public static bool IsVerifiedProfile(DspSnapshot? snapshot) =>
        snapshot is { PreampDb: 0 } && !snapshot.Bands.IsDefault && snapshot.Bands.Length == Frequencies.Length &&
        snapshot.Bands.Select((b, i) => b == new HardwareBand(i, 2, Frequencies[i], 179d / 256,
            i == VerifiedIndex && b.GainDb == -1 ? -1 : 0)).All(ok => ok);

    public static Task<DspSnapshot> Set1082HzGainAsync(DspSnapshot expected, int gainDb, CancellationToken token)
    {
        Validate(expected, gainDb);
        return Gm01Reader.WithTransportAsync((stream, ct) => ChangeAsync(stream, expected, gainDb, ct), token);
    }

    private static void Validate(DspSnapshot expected, int gainDb)
    {
        if (!IsVerifiedProfile(expected) || gainDb is not (-1 or 0))
            throw new DeviceException(Fault.Invalid);
    }

    internal static async Task<DspSnapshot> ChangeAsync(Stream stream, DspSnapshot expected, int gainDb, CancellationToken token)
    {
        Validate(expected, gainDb);
        var reader = new Gm01Reader(stream, token, null);
        if (await reader.FirmwareAsync().ConfigureAwait(false) != "1.5.3")
            throw new DeviceException(Fault.Unsupported);
        var before = await reader.DspAsync().ConfigureAwait(false);
        if (before.PreampDb != expected.PreampDb || !before.Bands.SequenceEqual(expected.Bands))
            throw new DeviceException(Fault.Invalid);
        if (before.Bands[VerifiedIndex].GainDb == gainDb) return before;
        await Task.Delay(80, token).ConfigureAwait(false);
        await SendVerifiedBandAsync(stream, gainDb, token).ConfigureAwait(false);
        var after = await reader.DspAsync().ConfigureAwait(false);
        if (!IsVerifiedProfile(after) || after.Bands[VerifiedIndex].GainDb != gainDb)
            throw new DeviceException(Fault.Write);
        return after;
    }

    // Verified compact PEQ frame. Never accept arbitrary command IDs or raw buffers from callers.
    internal static async Task SendVerifiedBandAsync(Stream stream, int gainDb, CancellationToken token)
    {
        if (gainDb is not (-1 or 0)) throw new DeviceException(Fault.Invalid);
        var frame = new byte[64];
        frame[0] = 0x4B;
        frame[1] = 1;
        frame[2] = 9;
        frame[3] = 11;
        frame[5] = VerifiedIndex;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(8), 1082);
        BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(10), 179);
        BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(12), (short)(gainDb * 256));
        frame[14] = 2;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(2000);
        token.ThrowIfCancellationRequested();
        await stream.WriteAsync(frame, timeout.Token).ConfigureAwait(false);
        await Task.Delay(120, token).ConfigureAwait(false);
    }
}
