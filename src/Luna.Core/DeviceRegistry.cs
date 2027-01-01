using System.Collections.Immutable;

namespace Luna.Core;

/// <summary>A device as its adapter described it. Key is its StableKey, or null if another device has the same one.</summary>
internal sealed record FoundDevice(DeviceAdapter Adapter, DeviceIdentity Identity, string? Key);

/// <summary>What one scan found. Models whose scan failed say nothing about their devices.</summary>
internal sealed record Inventory(ImmutableArray<FoundDevice> Found,
    ImmutableDictionary<string, Exception> Failed);

/// <summary>The fixed list of supported models. Immutable, so any thread may use it.</summary>
public sealed class DeviceRegistry
{
    public ImmutableArray<DeviceAdapter> Adapters { get; }
    public IDeviceInspector? Inspector { get; }

    public DeviceRegistry(IEnumerable<DeviceAdapter> adapters, IDeviceInspector? inspector = null)
    {
        Adapters = [.. adapters];
        Inspector = inspector;
        if (Adapters.DistinctBy(a => a.Model.Id).Count() != Adapters.Length)
            throw new ArgumentException("A model is registered twice", nameof(adapters));
    }

    internal async Task<Inventory> DiscoverAsync(CancellationToken token)
    {
        async Task<(DeviceAdapter, IReadOnlyList<DeviceIdentity>, Exception?)> ScanAsync(DeviceAdapter adapter)
        {
            try
            {
                var found = await adapter.Backend.DiscoverAsync(token).WaitAsync(token).ConfigureAwait(false);
                return found.All(d => d.ModelId == adapter.Model.Id) ? (adapter, found, null)
                    : (adapter, [], new DeviceException(Fault.Invalid));
            }
            // One broken adapter must not hide the devices of the others.
            catch (Exception e) when (e is not OutOfMemoryException) { return (adapter, [], e); }
        }

        var scans = await Task.WhenAll(Adapters.Select(ScanAsync)).ConfigureAwait(false);
        var all = scans.SelectMany(s => s.Item2.Select(d => (Adapter: s.Item1, Identity: d))).ToArray();
        // Two adapters that claim the same device disagree on its protocol. Neither may have it.
        var clear = all.GroupBy(d => d.Identity.InstanceId).Where(g => g.Count() == 1).Select(g => g.Single()).ToArray();
        // A key that two devices share identifies neither.
        var shared = clear.Where(d => d.Identity.StableKey != null).GroupBy(d => d.Identity.StableKey)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        return new([.. clear.Select(d => new FoundDevice(d.Adapter, d.Identity,
                shared.Contains(d.Identity.StableKey) ? null : d.Identity.StableKey))],
            scans.Where(s => s.Item3 != null).ToImmutableDictionary(s => s.Item1.Model.Id, s => s.Item3!));
    }
}
