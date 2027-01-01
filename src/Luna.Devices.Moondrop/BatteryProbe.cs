using Luna.Core;

namespace Luna.Devices.Moondrop;

internal static class BatteryProbe
{
    private const string Reports = "64 [4B:8x63,54:8x63]";
    internal static readonly Layout Allowed = new(12, 1, 0x100, Reports, Reports, "0 []");

    internal static int Select(IReadOnlyList<Layout> descriptors)
    {
        // On a USB cable the headset itself appears under the same IDs with a single collection.
        if (descriptors.Count == 1) throw new DeviceException(Fault.Wired);
        var matches = Enumerable.Range(0, descriptors.Count).Where(i => descriptors[i] == Allowed).ToArray();
        if (matches.Length > 1) throw new DeviceException(Fault.Multiple);
        if (matches.Length != 1 || descriptors.Count != 4) throw new DeviceException(Fault.Unsupported);
        return matches[0];
    }

    internal static Task<int> OnceAsync(CancellationToken token, Action<string>? trace = null) =>
        Gm01Reader.RunAsync(r => r.BatteryAsync(), token, trace);
}
