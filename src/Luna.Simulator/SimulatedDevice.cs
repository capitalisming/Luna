using Luna.Core;

namespace Luna.Simulator;

public sealed class SimulatedDevice : IDeviceBackend
{
    public static DeviceIdentity Identity { get; } = new(0, 0, "Luna", "GM01 Pro", "sim.gm01", "sim-01", Transport.Simulation, 0);
    public static DeviceModel Model { get; } = new(Identity.ModelId, Identity.Manufacturer, Identity.ProductName, DeviceKind.Headset);
    public DeviceRegistry Registry() => new([new(Model, this)]);
    public Scenario Scenario { get; set; }
    private int level = 40;

    public Task<IReadOnlyList<DeviceIdentity>> DiscoverAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<DeviceIdentity>>(Scenario == Scenario.Absent ? [] : [Identity]);
    }

    public async Task<IDeviceSession> OpenAsync(DeviceIdentity device, CancellationToken token)
    {
        await Task.Delay(50, token).ConfigureAwait(false);
        if (device != Identity || Scenario == Scenario.Absent) throw new DeviceException(Fault.Removed);
        return new Session(this);
    }

    private sealed class Session(SimulatedDevice owner) : IDeviceSession
    {
        private bool closed;
        private async Task WaitAsync(CancellationToken token)
        {
            await Task.Delay(owner.Scenario switch
            {
                Scenario.Timeout => Timeout.Infinite,
                Scenario.Slow => 1200,
                _ => 60
            }, token).ConfigureAwait(false);
            if (closed || owner.Scenario == Scenario.Absent) throw new DeviceException(Fault.Removed);
        }

        private Reading Snapshot() => owner.Scenario switch
        {
            Scenario.LinkLost => new(false, new()),
            Scenario.Unsupported => new(true, new(Support.Unsupported, Support.Unsupported)),
            _ => new(true, new(Support.Supported, Support.Supported),
                owner.Scenario switch { Scenario.LowBattery => 9, Scenario.FullBattery => 100, _ => 76 }, owner.level)
        };

        public async Task<Reading> ReadAsync(CancellationToken token)
        {
            await WaitAsync(token).ConfigureAwait(false);
            if (owner.Scenario == Scenario.ReadError) throw new DeviceException(Fault.Read);
            return Snapshot();
        }

        public async Task<Reading> ApplyAsync(SetDemoLevel command, CancellationToken token)
        {
            if (command.Value is < 0 or > 100) throw new DeviceException(Fault.Invalid);
            await WaitAsync(token).ConfigureAwait(false);
            if (owner.Scenario == Scenario.DropOnWrite)
            {
                closed = true;
                throw new DeviceException(Fault.Removed);
            }
            if (owner.Scenario == Scenario.WriteError) throw new DeviceException(Fault.Write);
            if (Snapshot().Capabilities.DemoLevel != Support.Supported) throw new DeviceException(Fault.Unsupported);
            token.ThrowIfCancellationRequested();
            owner.level = command.Value;
            return Snapshot();
        }

        public ValueTask DisposeAsync()
        {
            closed = true;
            return ValueTask.CompletedTask;
        }
    }
}
