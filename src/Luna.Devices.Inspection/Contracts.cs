using System.Collections.Immutable;

namespace Luna.Devices.Inspection;

public enum InspectionState { Ready, Inspecting, Completed, PartiallyCompleted, Cancelled, DeviceDisconnected, Unsupported, Failed }
public enum InspectionFault { None, AlreadyRunning, WindowsError, TimedOut, UnsafeContent }

/// <summary>One device of this PC, for the picker only. <see cref="LocalName"/> can hold a name the owner typed
/// in Windows. Neither it nor <see cref="Key"/> is ever part of a report.</summary>
/// <param name="Key">Valid for the inspector that returned it, until its next discovery.</param>
/// <param name="Number">Counts devices that otherwise look the same, from 1.</param>
public sealed record InspectionTarget(int Key, string LocalName, string? KnownModel, DeviceCategory Category, LinkType Transport,
    ushort? VendorId, ushort? ProductId, int Number);

public sealed record InspectionProgress(ReportSection Section, int Done, int Total);

/// <param name="Report">Null if nothing could be read. Also set for a partial or interrupted inspection.</param>
public sealed record InspectionResult(InspectionState State, PreparedReport? Report, InspectionFault Fault = InspectionFault.None);

/// <summary>Reports about one chosen device. <see cref="Luna.Core.IDeviceInspector"/> only lists what no adapter supports.</summary>
public interface IDiagnosticInspector
{
    Task<ImmutableArray<InspectionTarget>> DiscoverAsync(CancellationToken token);
    /// <summary>Never throws for a device or Windows error. Cancellation gives <see cref="InspectionState.Cancelled"/>.</summary>
    Task<InspectionResult> InspectAsync(InspectionTarget target, IProgress<InspectionProgress>? progress, CancellationToken token);
}

public sealed class InspectionException(InspectionFault fault) : Exception(fault.ToString())
{
    public InspectionFault Fault { get; } = fault;
}
