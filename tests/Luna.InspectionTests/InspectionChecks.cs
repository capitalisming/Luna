using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Luna.Devices.Inspection;

internal static class InspectionChecks
{
    internal static void Identifiers()
    {
        Expect.Equal(new UsbIds(0x35D8, 0x0133, 0x0100, 3), HardwareIds.Usb([@"HID\VID_35D8&PID_0133&REV_0100&MI_03&Col02", @"HID\VID_35D8&PID_0133&MI_03&Col02"]), "HID ID");
        Expect.Equal(new UsbIds(0x31B2, 0x0113, 3, null), HardwareIds.Usb([@"USB\VID_31B2&PID_0113", @"USB\VID_31B2&PID_0113&REV_0003"]), "the revision wins");
        foreach (string bad in new[] { "", @"USB\ROOT_HUB30", @"USB\VID_35D8", @"USB\VID_35G8&PID_0133", @"USB\VID_35D8&PID_0133\SERIAL123", @"USB\VID_35D8&PID_01334", "USB\\VID_35D8&PID_0133\n" })
            Expect.Equal(null, HardwareIds.Usb([bad]), bad);
        Expect.Equal(new UsbClass(1, 1, 0), HardwareIds.Class([@"USB\COMPOSITE", @"USB\Class_01&SubClass_01&Prot_00", @"USB\Class_01"]), "interface class");
        Expect.Equal(new UsbClass(0, 0, 0), HardwareIds.Class([@"USB\DevClass_00&SubClass_00&Prot_00"]), "device class");
        Expect.Equal(null, HardwareIds.Class([@"USB\Class_01"]), "an incomplete class");
        Expect.Equal(Samples.Service(0x110B), HardwareIds.Service([@"BTHENUM\{0000110b-0000-1000-8000-00805f9b34fb}_VID&00010000_PID&0000"]), "Classic service");
        Expect.Equal(Samples.Gaia, HardwareIds.Service([@"BTHLEDEVICE\{00001100-D102-11E1-9B23-00025B00A5A5}"]), "GATT service");
        Expect.Equal(null, HardwareIds.Service([@"BTHENUM\Dev_A1B2C3D4E5F6"]), "an address is not a service");
    }

    internal static void CapabilityLayout()
    {
        var caps = new byte[72];
        void Put(int offset, int value) => MemoryMarshal.Write(caps.AsSpan(offset), value);
        caps[0] = 0x01; caps[1] = 0xFF; caps[2] = 0x4B; caps[12] = 1; caps[18] = 8; caps[20] = 63;
        Put(32, 15); Put(36, 0x1001); Put(40, -128); Put(44, 127); Put(48, -5); Put(52, 5); caps[56] = 2; caps[58] = 9;
        Expect.Equal(new RawItem(ReportDirection.Input, ReportItemKind.Values, 0x4B, 0xFF01, 2, 9, 8, 63, -128, 127, -5, 5, 0x1001, 15),
            WindowsPlatform.Item(ReportDirection.Input, ReportItemKind.Values, caps), "value capabilities");
        caps[12] = 0;
        Expect.Equal(new RawItem(ReportDirection.Output, ReportItemKind.Buttons, 0x4B, 0xFF01, 2, 2),
            WindowsPlatform.Item(ReportDirection.Output, ReportItemKind.Buttons, caps), "one button");
    }

    internal static async Task DiscoveryAsync()
    {
        var disk = Samples.Usb(0x1234, 1, "Disk", 300) with { Interfaces = [new(301, 0, new(8, 6, 0x50))] };
        var platform = new FakePlatform(Samples.Usb(), Samples.Usb(node: 100), Samples.Usb(0x1234, 0x5678, "Some DAC", 200), disk,
            Samples.Usb(0x35D8, 0xFFFF, "New product", 400) with { Interfaces = [] },
            Samples.Bluetooth("Keyboard", services: Samples.Service(0x1812)), Samples.Bluetooth("Anything", services: Samples.Service(0x110B)));
        var targets = await platform.Inspector().DiscoverAsync(default);
        Expect.Equal("GM01 Pro/1,GM01 Pro/2,/1,/1,/1", string.Join(',', targets.Select(t => $"{t.KnownModel}/{t.Number}")), "candidates");
        Expect.True(targets.Select(t => t.Key).Distinct().Count() == 5, "keys are unique");
        Expect.True(targets.All(t => t.LocalName is not ("Disk" or "Keyboard")), "other equipment is listed");

        platform.Devices = [];
        Expect.True((await platform.Inspector().DiscoverAsync(default)).IsEmpty, "no devices");
        platform.BeforeScan = _ => throw new COMException("secret");
        try { await platform.Inspector().DiscoverAsync(default); }
        catch (InspectionException e) { Expect.Equal(InspectionFault.WindowsError, e.Fault, "discovery fault"); return; }
        throw new InvalidOperationException("a failed discovery returned");
    }

    // The second of two identical units must be the one that is read.
    internal static async Task IdenticalDevicesAsync()
    {
        var second = Samples.Usb(node: 100) with { Interfaces = [new(101, 7, new(1, 1, 0))] };
        var platform = new FakePlatform(Samples.Usb(), second);
        var inspector = platform.Inspector();
        var targets = await inspector.DiscoverAsync(default);
        var report = (await inspector.InspectAsync(targets[1], null, default)).Report!.Report;
        Expect.Equal(7, report.Usb.Interfaces.Single().Number, "interface of the chosen unit");

        platform.Devices = [Samples.Usb(), Samples.Usb(0x1234, 0x5678, "Other", 100)];
        Expect.Equal(InspectionState.DeviceDisconnected, (await inspector.InspectAsync(targets[1], null, default)).State, "a reused devnode number");
    }

    internal static async Task SupportedAsync()
    {
        var steps = new List<InspectionProgress>();
        var inspector = new FakePlatform(Samples.Usb()).Inspector();
        var result = await inspector.InspectAsync((await inspector.DiscoverAsync(default))[0], new Steps(steps), default);
        var r = result.Report!.Report;
        Expect.Equal(InspectionState.Completed, result.State, "state");
        Expect.Equal(new DeviceSection("MOONDROP", "GM01 Pro", DeviceCategory.Headset, LinkType.Usb, Identification.UsbId, SupportStatus.Supported), r.Device, "device");
        Expect.Equal(("0x35D8", "0x0133", "0x0100", 2), (r.Usb.VendorId, r.Usb.ProductId, r.Usb.Revision, r.Usb.Interfaces.Length), "USB");
        Expect.Equal(2, r.Hid.Collections.Length, "collections");
        Expect.Equal((3, 64, 4), (r.Hid.Collections[0].InputReportLength, r.Hid.Collections[1].InputReportLength, r.Hid.Collections[1].Items.Length), "lengths");
        Expect.Equal(SectionStatus.NotApplicable, r.Bluetooth.Status, "Bluetooth of a USB device");
        Expect.Equal((EndpointForm.Headphones, true), (r.Audio.Endpoints.Single().Form, r.Audio.UsbAudioClass!.Value), "audio");
        Expect.True(r.DiagnosticLimitations.Contains(new(ReportSection.Hid, Limitation.ParsedCapabilitiesOnly)), "no claim of a raw descriptor");
        Expect.True(r.FirmwareCompatibility.VersionsKnownToLuna.SequenceEqual(["1.5.3"]) && r.FirmwareCompatibility.Status == SectionStatus.Unavailable, "firmware");
        Expect.Equal("0,1,2,3", string.Join(',', steps.Select(s => s.Done)), "progress");
    }

    private sealed class Steps(List<InspectionProgress> all) : IProgress<InspectionProgress>
    {
        public void Report(InspectionProgress value) => all.Add(value);
    }

    internal static async Task CoreListAsync()
    {
        var platform = new FakePlatform(Samples.Usb(), Samples.Usb(0x35D8, 0x1497, "MAY", 100), Samples.Usb(0x1234, 0x5678, "Some DAC", 200),
            Samples.Bluetooth("Anything", services: [Samples.Service(0x110B), Guid.NewGuid()]));
        var inspector = platform.Inspector();
        var target = (await inspector.DiscoverAsync(default))[0];
        platform.Operations.Clear();
        var list = await ((Luna.Core.IDeviceInspector)inspector).InspectAsync(default);
        Expect.Equal("MAY,Some DAC,Anything", string.Join(',', list.Select(d => d.Name)), "a supported model is not unknown");
        Expect.Equal(("MOONDROP", (ushort?)0x1497, (Luna.Core.Transport?)Luna.Core.Transport.UsbHid), (list[0].Manufacturer, list[0].ProductId, list[0].Transport), "MAY");
        Expect.Equal("0x03, class 0x03", list[0].Endpoints[1].Description, "interface");
        Expect.Equal(("Audio Sink", (Luna.Core.Transport?)Luna.Core.Transport.Bluetooth), (list[2].Endpoints.Single().Description, list[2].Transport), "Bluetooth shows listed services only");
        Expect.Equal("Scan ReadHid", string.Join(' ', platform.Operations), "only the supported model needs its layout read");
        Expect.Equal(InspectionState.Completed, (await inspector.InspectAsync(target, null, default)).State, "the picker stays valid");
        platform.BeforeScan = _ => throw new COMException("secret");
        try { await ((Luna.Core.IDeviceInspector)inspector).InspectAsync(default); }
        catch (Luna.Core.DeviceException e) { Expect.Equal(Luna.Core.Fault.Read, e.Fault, "fault"); return; }
        throw new InvalidOperationException("a failed scan returned");
    }

    // The adapter refuses any other layout, so the Inspector must not call such a device supported or hide it.
    internal static async Task LayoutAsync()
    {
        var good = Samples.Usb();
        var half = Samples.Control with { Items = Samples.Control.Items.RemoveAt(3) };
        var cases = new (string Name, RawDevice Device, Func<Partial<RawCollection>> Hid)[]
        {
            ("another revision", good with { Usb = good.Usb! with { Revision = 0x0200 } }, () => new([Samples.Control, Samples.Keys], [])),
            ("one collection with reports to the device", good with { HidNodes = good.HidNodes.Clear().Add(13, 3) }, () => new([Samples.Control], [])),
            ("collections on two interfaces", good with { HidNodes = good.HidNodes.SetItem(14, 4) }, () => new([Samples.Control, Samples.Keys], [])),
            ("everything on interface 4", good with { HidNodes = good.HidNodes.Keys.ToImmutableDictionary(k => k, _ => (byte?)4) }, () => new([Samples.Control, Samples.Keys], [])),
            ("no control collection", good, () => new([Samples.Keys], [])),
            ("a report is missing", good, () => new([half, Samples.Keys], [])),
            ("another length", good, () => new([Samples.Control with { Output = 32 }, Samples.Keys], [])),
            ("two control collections", good, () => new([Samples.Control, Samples.Control], []))
        };
        foreach (var (name, device, hid) in cases)
        {
            var platform = new FakePlatform(device) { Hid = _ => hid() };
            var report = (await platform.InspectAsync()).Report!.Report;
            Expect.Equal(("GM01 Pro", SupportStatus.Research), (report.Device.Model, report.Device.LunaSupport), name);
            Expect.True(report.DiagnosticLimitations.Contains(new(ReportSection.Device, Limitation.ControlLayoutDiffers)), name + ": no reason given");
            var list = await ((Luna.Core.IDeviceInspector)platform.Inspector()).InspectAsync(default);
            Expect.Equal("GM01 Pro", string.Join(',', list.Select(d => d.Name)), name + ": hidden from the list");
        }
    }

    // The adapter already explains the headset on a cable, so it is not listed as an unknown device.
    internal static async Task CabledAsync()
    {
        var cabled = Samples.Usb() with { HidNodes = ImmutableDictionary<uint, byte?>.Empty.Add(13, 3) };
        foreach (var hid in new Func<Partial<RawCollection>>[] { () => new([Samples.Keys], []), () => throw new SectionException(Limitation.AccessDenied) })
        {
            var platform = new FakePlatform(cabled) { Hid = _ => hid() };
            Expect.Equal(SupportStatus.Research, (await platform.InspectAsync()).Report!.Report.Device.LunaSupport, "support over the cable");
            Expect.Equal(0, (await ((Luna.Core.IDeviceInspector)platform.Inspector()).InspectAsync(default)).Count, "listed");
        }
    }

    // A failed read says nothing about the device. A working GM01 Pro must not turn into an unknown one.
    internal static async Task UnreadableLayoutAsync()
    {
        var good = Samples.Usb();
        var cases = new (string Name, RawDevice Device, Func<CancellationToken, Partial<RawCollection>> Hid, int Limit)[]
        {
            ("access denied", good, _ => throw new SectionException(Limitation.AccessDenied), 5000),
            ("control collection denied", good, _ => new([Samples.Keys], [Limitation.AccessDenied]), 5000),
            ("nothing returned", good, _ => new([], []), 5000),
            ("timeout", good, t => { t.WaitHandle.WaitOne(); return new([], []); }, 200),
            ("no interface number", good with { HidNodes = good.HidNodes.Keys.ToImmutableDictionary(k => k, _ => (byte?)null) }, _ => new([Samples.Control, Samples.Keys], []), 5000),
            ("no revision", good with { Usb = good.Usb! with { Revision = null } }, _ => new([Samples.Control, Samples.Keys], []), 5000)
        };
        foreach (var (name, device, hid, limit) in cases)
        {
            var inspector = new FakePlatform(device) { Hid = hid }.Inspector(limit);
            var report = (await inspector.InspectAsync((await inspector.DiscoverAsync(default))[0], null, default)).Report!.Report;
            Expect.Equal(("GM01 Pro", SupportStatus.Unknown), (report.Device.Model, report.Device.LunaSupport), name);
            Expect.True(report.DiagnosticLimitations.Contains(new(ReportSection.Device, Limitation.ControlLayoutNotConfirmed)), name + ": no reason given");
            Expect.True((await ((Luna.Core.IDeviceInspector)inspector).InspectAsync(default)).Count == 0, name + ": listed as unknown");
        }
    }

    internal static async Task UnknownAsync()
    {
        var report = (await new FakePlatform(Samples.Usb(0x1234, 0x5678, "Some DAC")).InspectAsync()).Report!.Report;
        Expect.Equal(new DeviceSection(null, null, DeviceCategory.Unknown, LinkType.Usb, Identification.None, SupportStatus.Unknown), report.Device, "unknown device");
        // 31B2:0113 is shared by several brands, so the ID alone names nothing.
        report = (await new FakePlatform(Samples.Usb(0x31B2, 0x0113, "Kiwi Ears AD1 Pro")).InspectAsync()).Report!.Report;
        Expect.Equal(null, report.Device.Model, "shared ID");
        report = (await new FakePlatform(Samples.Usb(0x31B2, 0x0113, "Chu2 DSP")).InspectAsync()).Report!.Report;
        Expect.Equal(("CHU II DSP", SupportStatus.Research), (report.Device.Model, report.Device.LunaSupport), "research is not support");
    }

    internal static async Task MissingDataAsync()
    {
        var bare = Samples.Usb() with { Usb = new(0x35D8, 0x0133, null, null), Class = null, Interfaces = [new(11, null, null)], HidNodes = ImmutableDictionary<uint, byte?>.Empty };
        var result = await new FakePlatform(bare) { Audio = _ => new([], []) }.InspectAsync();
        var r = result.Report!.Report;
        Expect.Equal((InspectionState.PartiallyCompleted, SectionStatus.Partial, SectionStatus.NotApplicable, SectionStatus.Unavailable),
            (result.State, r.Usb.Status, r.Hid.Status, r.Audio.Status), "statuses");
        Expect.Equal((null, null, null), (r.Usb.Revision, r.Usb.DeviceClass, r.Usb.Interfaces[0].Number), "missing values stay null");
        Expect.Equal(null, r.Audio.UsbAudioClass, "an unknown class is not a no");
        Schema.Validate(result.Report.Json);
    }

    internal static async Task HidVariantsAsync()
    {
        var feature = new RawCollection(null, 0xFF02, 2, 64, 32, 9, [new(ReportDirection.Feature, ReportItemKind.Values, 0, 0xFF02, 1, 1, 16, 4, int.MinValue, int.MaxValue, 0, 0, 0x11, 13)]);
        var partial = await new FakePlatform(Samples.Usb()) { Hid = _ => new([feature], [Limitation.AccessDenied, Limitation.InvalidData]) }.InspectAsync();
        var hid = partial.Report!.Report.Hid;
        Expect.Equal((InspectionState.PartiallyCompleted, SectionStatus.Partial), (partial.State, hid.Status), "one collection failed");
        Expect.Equal((9, "0x00", (int?)-3, "0x00000011"), (hid.Collections[0].FeatureReportLength, hid.Collections[0].Items[0].ReportId,
            hid.Collections[0].Items[0].UnitExponent, hid.Collections[0].Items[0].Units), "feature report without an ID");
        Expect.Equal(2, partial.Report.Report.DiagnosticLimitations.Count(l => l.Section == ReportSection.Hid && l.Reason != Limitation.ParsedCapabilitiesOnly), "both reasons are shown");
    }

    internal static async Task BluetoothAsync()
    {
        async Task<BluetoothSection> Of(RawDevice device) => (await new FakePlatform(device) { Audio = _ => new([], []) }.InspectAsync()).Report!.Report.Bluetooth;
        var both = await Of(Samples.Bluetooth(services: [Samples.Service(0x110B), Samples.Gaia, Guid.NewGuid(), Samples.Gaia]));
        Expect.Equal(("GAIA,Audio Sink", 1), (string.Join(',', both.KnownServices.Select(s => s.Name)), both.UnlistedServiceCount!.Value), "services");
        Expect.Equal((true, false), ((await Of(Samples.Bluetooth(low: false, services: Samples.Service(0x111E)))).Classic!.Value,
            (await Of(Samples.Bluetooth(low: false, services: Samples.Service(0x111E)))).LowEnergy!.Value), "Classic only");
        Expect.Equal(false, (await Of(Samples.Bluetooth(classic: false, services: Samples.Service(0x184E)))).Classic, "LE only");
        var empty = await new FakePlatform(Samples.Bluetooth()) { Audio = _ => new([], []) }.InspectAsync();
        Expect.Equal(InspectionState.Unsupported, empty.State, "nothing known about it");
        var denied = await new FakePlatform(Samples.Bluetooth(services: Samples.Service(0x110B))) { Audio = _ => throw new SectionException(Limitation.AccessDenied) }.InspectAsync();
        Expect.Equal((InspectionState.PartiallyCompleted, 1), (denied.State, denied.Report!.Report.Bluetooth.KnownServices.Length), "audio failed, services kept");
    }

    internal static async Task FailuresAsync()
    {
        foreach (var (error, reason) in new (Exception, Limitation)[] { (new SectionException(Limitation.InUse), Limitation.InUse), (new COMException("x"), Limitation.WindowsError), (new InvalidCastException(), Limitation.WindowsError) })
        {
            var result = await new FakePlatform(Samples.Usb()) { Hid = _ => throw error }.InspectAsync();
            var r = result.Report!.Report;
            Expect.Equal((InspectionState.PartiallyCompleted, SectionStatus.Unavailable, SectionStatus.Complete, SectionStatus.Complete), (result.State, r.Hid.Status, r.Usb.Status, r.Audio.Status), "one failed section");
            Expect.True(r.DiagnosticLimitations.Contains(new(ReportSection.Hid, reason)), $"reason {reason}");
        }

        var stuck = new FakePlatform(Samples.Usb()) { Hid = _ => { Thread.Sleep(600); return new([], []); } };
        var slow = stuck.Inspector(150);
        var timed = await slow.InspectAsync((await slow.DiscoverAsync(default))[0], null, default);
        Expect.True(timed.Report!.Report.DiagnosticLimitations.Contains(new(ReportSection.Hid, Limitation.TimedOut)) && timed.Report.Report.Audio.Status == SectionStatus.Complete, "a call that never returns");

        var shared = await new FakePlatform(Samples.Usb() with { ContainerShared = true }).InspectAsync();
        Expect.True(shared.Report!.Report.Audio.Endpoints.IsEmpty && shared.Report.Report.DiagnosticLimitations.Contains(new(ReportSection.Audio, Limitation.SharedContainer)), "a dock");
    }

    internal static async Task DisconnectAsync()
    {
        var platform = new FakePlatform(Samples.Usb());
        platform.Hid = _ => { platform.Devices = []; throw new SectionException(Limitation.DeviceDisconnected); };
        var result = await platform.InspectAsync();
        Expect.Equal((InspectionState.DeviceDisconnected, SectionStatus.Complete), (result.State, result.Report!.Report.Usb.Status), "USB data survives a removal");
        Expect.True(result.Report.Report.DiagnosticLimitations.Contains(new(ReportSection.Device, Limitation.DeviceDisconnected)), "the report says so");

        platform = new FakePlatform(Samples.Usb());
        var inspector = platform.Inspector();
        var target = (await inspector.DiscoverAsync(default))[0];
        platform.Devices = [];
        Expect.Equal(new InspectionResult(InspectionState.DeviceDisconnected, null), await inspector.InspectAsync(target, null, default), "gone before the start");
    }

    internal static async Task CancelAsync()
    {
        using var stop = new CancellationTokenSource();
        var platform = new FakePlatform(Samples.Usb()) { Hid = t => { stop.Cancel(); t.ThrowIfCancellationRequested(); return new([], []); } };
        var inspector = platform.Inspector();
        var target = (await inspector.DiscoverAsync(default))[0];
        Expect.Equal(new InspectionResult(InspectionState.Cancelled, null), await inspector.InspectAsync(target, null, stop.Token), "cancelled");
        Expect.True(!platform.Operations.Contains("ReadAudio"), "work went on after the cancellation");
        platform.Hid = _ => new([Samples.Control], []);
        Expect.Equal(InspectionState.Completed, (await inspector.InspectAsync(target, null, default)).State, "a new run after it");
    }

    internal static async Task OneAtATimeAsync()
    {
        using var entered = new ManualResetEventSlim();
        using var leave = new ManualResetEventSlim();
        var platform = new FakePlatform(Samples.Usb()) { Hid = _ => { entered.Set(); leave.Wait(); return new([Samples.Control], []); } };
        var inspector = platform.Inspector();
        var target = (await inspector.DiscoverAsync(default))[0];
        var first = inspector.InspectAsync(target, null, default);
        entered.Wait();
        Expect.Equal(new InspectionResult(InspectionState.Failed, null, InspectionFault.AlreadyRunning), await inspector.InspectAsync(target, null, default), "a second run");
        leave.Set();
        Expect.Equal(InspectionState.Completed, (await first).State, "the first run");
        Expect.Equal(1, platform.Operations.Count(o => o == "ReadHid"), "reads");
    }

    internal static void Catalogue()
    {
        var all = KnownDevices.All;
        Expect.Equal(all.Length, all.Select(d => d.Id).Distinct().Count(), "unique IDs");
        Expect.Equal("moondrop.gm01-pro", string.Join(',', all.Where(d => d.Support == SupportStatus.Supported).Select(d => d.Id)), "supported products");
        Expect.True(all.All(d => d.Support != SupportStatus.Supported || d.Evidence == EvidenceLevel.VerifiedOnHardware), "support needs hardware evidence");
        Expect.True(all.All(d => (d.Usb.Length > 0 || d.BluetoothNames.Length > 0) && d.References.Length > 0 && d.References.All(r => r.StartsWith("https://", StringComparison.Ordinal))), "identity and sources");
        var usb = all.SelectMany(d => d.Usb).ToArray();
        Expect.Equal(usb.Length, usb.Select(u => (u.VendorId, u.ProductId, u.ProductName)).Distinct().Count(), "one product per ID");
        Expect.True(usb.All(u => Hex.Word(u.Vendor) == u.VendorId && Hex.Word(u.Product) == u.ProductId && u.Vendor != 0), "ID format");
        var names = all.SelectMany(d => d.BluetoothNames).ToArray();
        Expect.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count(), "one product per name");
    }
}
