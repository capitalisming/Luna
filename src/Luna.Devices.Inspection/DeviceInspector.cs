using System.Collections.Immutable;
using Luna.Core;

namespace Luna.Devices.Inspection;

/// <summary>Collects a report about one chosen device on request. It reads what Windows already knows and sends the device nothing.</summary>
public sealed class DeviceInspector : IDiagnosticInspector, IDeviceInspector
{
    private readonly IReadOnlyPlatform platform;
    private readonly TimeSpan limit;
    private readonly DataOrigin origin;
    private readonly SemaphoreSlim gate = new(1, 1);
    private ImmutableDictionary<int, RawDevice> found = ImmutableDictionary<int, RawDevice>.Empty;
    private int lastKey;

    public DeviceInspector() : this(new WindowsPlatform(), TimeSpan.FromSeconds(5), DataOrigin.Hardware) { }
    internal DeviceInspector(IReadOnlyPlatform platform, TimeSpan limit, DataOrigin origin) =>
        (this.platform, this.limit, this.origin) = (platform, limit, origin);

    public async Task<ImmutableArray<InspectionTarget>> DiscoverAsync(CancellationToken token)
    {
        if (!gate.Wait(0, token)) throw new InspectionException(InspectionFault.AlreadyRunning);
        try
        {
            var devices = (await BoundedAsync(platform.Scan, token).ConfigureAwait(false)).Where(IsCandidate).ToArray();
            var keys = ImmutableDictionary.CreateBuilder<int, RawDevice>();
            var counts = new Dictionary<(string, ushort?, ushort?, LinkType), int>();
            var targets = ImmutableArray.CreateBuilder<InspectionTarget>(devices.Length);
            foreach (var device in devices)
            {
                var known = ReportProjection.Find(device);
                var look = (device.LocalName, device.Usb?.Vendor, device.Usb?.Product, device.Transport);
                counts[look] = counts.GetValueOrDefault(look) + 1;
                keys[++lastKey] = device;
                targets.Add(new(lastKey, device.LocalName, known?.Model, known?.Category ?? DeviceCategory.Unknown,
                    device.Transport, device.Usb?.Vendor, device.Usb?.Product, counts[look]));
            }
            found = keys.ToImmutable();
            return targets.MoveToImmutable();
        }
        catch (SectionException e)
        {
            throw new InspectionException(e.Reason == Limitation.TimedOut ? InspectionFault.TimedOut : InspectionFault.WindowsError);
        }
        finally { gate.Release(); }
    }

    public async Task<InspectionResult> InspectAsync(InspectionTarget target, IProgress<InspectionProgress>? progress, CancellationToken token)
    {
        if (!gate.Wait(0, CancellationToken.None)) return new(InspectionState.Failed, null, InspectionFault.AlreadyRunning);
        try
        {
            token.ThrowIfCancellationRequested();
            if (!found.TryGetValue(target.Key, out var chosen)) return new(InspectionState.DeviceDisconnected, null);
            progress?.Report(new(ReportSection.Usb, 0, 3));
            // Windows reuses devnode numbers, so the choice is checked against a new scan before and after reading.
            if (await CurrentAsync(chosen, token).ConfigureAwait(false) is not { } device) return new(InspectionState.DeviceDisconnected, null);

            progress?.Report(new(ReportSection.Hid, 1, 3));
            var hid = device.HidNodes.IsEmpty ? null : await SectionAsync(t => platform.ReadHid(device, t), token).ConfigureAwait(false);
            progress?.Report(new(ReportSection.Audio, 2, 3));
            var audio = device.ContainerShared ? new(null, Limitation.SharedContainer)
                : await SectionAsync(t => platform.ReadAudio(device, t), token).ConfigureAwait(false);

            bool gone = await CurrentAsync(device, token).ConfigureAwait(false) is null;
            var report = ReportProjection.Build(device, hid, audio, gone, origin);
            var prepared = PreparedReport.Create(report);
            progress?.Report(new(ReportSection.Audio, 3, 3));
            if (gone) return new(InspectionState.DeviceDisconnected, prepared);
            bool nothing = report is
            {
                Usb.Status: SectionStatus.NotApplicable or SectionStatus.Unavailable,
                Hid.Status: not (SectionStatus.Complete or SectionStatus.Partial), Audio.Status: not (SectionStatus.Complete or SectionStatus.Partial),
                Bluetooth: { KnownServices.IsEmpty: true, UnlistedServiceCount: null or 0 }
            };
            bool whole = hid is null or { Data.Problems.IsEmpty: true } && audio is { Data: { Problems.IsEmpty: true, Items.IsEmpty: false } } &&
                report.Usb.Status is SectionStatus.Complete or SectionStatus.NotApplicable;
            return new(nothing ? InspectionState.Unsupported : whole ? InspectionState.Completed : InspectionState.PartiallyCompleted, prepared);
        }
        catch (OperationCanceledException) { return new(InspectionState.Cancelled, null); }
        catch (SectionException e)
        {
            return new(InspectionState.Failed, null, e.Reason == Limitation.TimedOut ? InspectionFault.TimedOut : InspectionFault.WindowsError);
        }
        catch (InspectionException e) { return new(InspectionState.Failed, null, e.Fault); }
        finally { gate.Release(); }
    }

    /// <summary>For the device list. Independent of <see cref="DiscoverAsync"/>, so it does not change the keys of an open picker.</summary>
    async Task<IReadOnlyList<UnknownDevice>> IDeviceInspector.InspectAsync(CancellationToken token)
    {
        try
        {
            var unknown = new List<UnknownDevice>();
            foreach (var device in (await BoundedAsync(platform.Scan, token).ConfigureAwait(false)).Where(IsCandidate))
            {
                // A layout that could not be read proves nothing, so only a different one makes the device unknown.
                if (ReportProjection.Find(device)?.Support == SupportStatus.Supported)
                {
                    var hid = (await SectionAsync(t => platform.ReadHid(device, t), token).ConfigureAwait(false)).Data;
                    if (ReportProjection.HasKnownLayout(device, hid) != false || ReportProjection.IsCabled(device, hid)) continue;
                }
                unknown.Add(Describe(device));
            }
            return unknown;
        }
        catch (SectionException e) { throw new DeviceException(e.Reason == Limitation.TimedOut ? Fault.Timeout : Fault.Read); }
    }

    private static UnknownDevice Describe(RawDevice device)
    {
        var known = ReportProjection.Find(device);
        var endpoints = device.Transport == LinkType.Usb
            ? device.Interfaces.OrderBy(i => i.Number ?? 256).Select(i => new DeviceEndpoint("USB",
                $"{(i.Number is { } n ? Hex.Byte(n) : "?")}, class {(i.Class is { } c ? Hex.Byte(c.Class) : "?")}"))
            : device.Services.Where(BluetoothServices.Known.ContainsKey).Select(s => new DeviceEndpoint("Bluetooth", BluetoothServices.Known[s]));
        // Null means USB without HID. Core has no name for it.
        return new(known?.Model ?? device.LocalName, known?.Manufacturer, device.Usb?.Vendor, device.Usb?.Product,
            device.Transport == LinkType.Bluetooth ? (device.Classic ? Transport.Bluetooth : Transport.BluetoothLe)
                : device.HidNodes.IsEmpty ? null : Transport.UsbHid, [.. endpoints]);
    }

    private static bool IsCandidate(RawDevice device) => ReportProjection.Find(device) is not null || (device.Transport == LinkType.Usb
        ? device.Class?.Class == 1 || device.Interfaces.Any(i => i.Class?.Class == 1) || (device.Usb is { } ids && KnownDevices.IsKnownVendor(ids.Vendor))
        : device.Services.Any(BluetoothServices.IsAudio));

    private async Task<RawDevice?> CurrentAsync(RawDevice device, CancellationToken token) =>
        (await BoundedAsync(platform.Scan, token).ConfigureAwait(false)).FirstOrDefault(device.Same);

    private async Task<Outcome<T>> SectionAsync<T>(Func<CancellationToken, Partial<T>> read, CancellationToken token)
    {
        try { return new(await BoundedAsync(read, token).ConfigureAwait(false), null); }
        catch (SectionException e) { return new(null, e.Reason); }
    }

    // A Windows call cannot be interrupted. After a timeout its thread ends by itself and the result is dropped.
    private async Task<T> BoundedAsync<T>(Func<CancellationToken, T> read, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(limit);
        var inner = deadline.Token;
        try { return await Task.Run(() => read(inner), inner).WaitAsync(inner).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new SectionException(Limitation.TimedOut); }
        catch (Exception e) when (e is not (OperationCanceledException or SectionException)) { throw new SectionException(Limitation.WindowsError); }
    }
}
