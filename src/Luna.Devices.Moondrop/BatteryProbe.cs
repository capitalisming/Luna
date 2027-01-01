using Luna.Core;

namespace Luna.Devices.Moondrop;

internal static class BatteryProbe
{
    private const string Reports = "64 [4B:8x63,54:8x63]";
    internal static readonly Layout Allowed = new(12, 1, 0x100, Reports, Reports, "0 []");

    /// <summary>Groups name the USB interface of each collection. A headset on a cable is a second interface.</summary>
    internal static int Select(IReadOnlyList<Layout> descriptors, IReadOnlyList<uint>? groups = null)
    {
        var all = Enumerable.Range(0, descriptors.Count).GroupBy(i => groups?[i] ?? 0).Select(g => g.ToArray()).ToArray();
        // On a USB cable the headset itself appears under the same IDs with a single collection.
        if (all.Length > 0 && all.All(g => g.Length == 1)) throw new DeviceException(Fault.Wired);
        var receivers = all.Where(g => g.Length > 1).ToArray();
        var matches = receivers.SelectMany(g => g).Where(i => descriptors[i] == Allowed).ToArray();
        if (matches.Length > 1) throw new DeviceException(Fault.Multiple);
        if (matches.Length != 1 || receivers.Length != 1 || receivers[0].Length != 4) throw new DeviceException(Fault.Unsupported);
        return matches[0];
    }

    internal static Task<int> OnceAsync(CancellationToken token, Action<string>? trace = null) =>
        Gm01Reader.RunAsync(r => r.BatteryAsync(), token, trace);
}
