using Luna.Core;

// Curve equality, the curve check of the controller and how a failed or interrupted write is reported.
internal static class CurveControllerChecks
{
    private static Curve Make(double gain = -1, double preamp = 0) =>
        new([new(Shape.Peak, 1000, 1, gain), new(Shape.Peak, 2000, 1, 0)], preamp);

    private static Sound NewSound() => new("1.5.3", Make(), false, true, new(true, 100, 0), OutputGain.High);

    internal static async Task RunAsync(Action<bool, string> check)
    {
        var failed = new List<string>();
        void Expect(bool ok, string name)
        {
            if (ok) check(true, name);
            else { failed.Add(name); Console.WriteLine("FAIL: " + name); }
        }
        async Task Case(string name, Func<Task> body)
        {
            try { await body().WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception e) when (e is not OutOfMemoryException) { Expect(false, $"{name}: {e.GetType().Name} {e.Message}"); }
        }

        Curve a = Make(), b = Make();
        Expect(a.Equals(b) && a == b && !(a != b) && a.GetHashCode() == b.GetHashCode(), "equal content makes equal curves");
        Expect(a != Make(-2) && a != Make(preamp: -1) && a != new Curve([a.Bands[1], a.Bands[0]], 0) &&
            a != new Curve([a.Bands[0]], 0), "gain, preamp, order and count make curves differ");
        Expect(new Curve([], 0) == new Curve([], 0), "empty curves are equal");
        Expect(NewSound() == NewSound(), "sounds with equal curves are equal");
        var last = Enum.GetValues<Fault>()[^1];
        Expect(last.ToString() == "Changed" && (int)last == (int)Fault.Wired + 1, "Changed is appended to the faults");

        static async Task<(DeviceController, SoundProbe)> ConnectAsync()
        {
            var probe = new SoundProbe { Current = NewSound() };
            var controller = new DeviceController(probe);
            await controller.RefreshAsync();
            return (controller, probe);
        }

        await Case("curve check", async () =>
        {
            var (controller, probe) = await ConnectAsync();
            await using var _ = controller;
            await controller.CheckAsync(true);
            Expect(probe.Curves == 1 && probe.Checks == 0 && probe.Reads == 1, "a curve check calls only ReadCurveAsync");
            await controller.CheckAsync();
            Expect(probe.Curves == 1 && probe.Checks == 1, "a link check calls only CheckLinkAsync");
            int changes = 0;
            controller.Changed += () => changes++;
            var fresh = probe.Current = probe.Current with { Eq = Make(-3) };
            await controller.CheckAsync(true);
            Expect(changes > 0 && controller.State is { Status: Connection.Connected, Stale: false } &&
                ReferenceEquals(controller.State.Confirmed?.Sound, fresh), "a curve check publishes the new curve");
        });

        await Case("curve check in flight", async () =>
        {
            var (controller, probe) = await ConnectAsync();
            await using var _ = controller;
            probe.CurveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var running = controller.CheckAsync(true);
            var second = Task.WhenAll(controller.CheckAsync(true), controller.CheckAsync());
            Fault refused = Fault.None;
            try { await controller.SubmitAsync(new SetLed(controller.State.Confirmed!.Sound!, false)); }
            catch (DeviceException e) { refused = e.Fault; }
            probe.CurveGate.SetResult();
            await Task.WhenAll(running, second);
            Expect(refused == Fault.Busy && probe.Submits == 0 && probe.Curves == 1 && probe.Checks == 0,
                "a curve check is serialized with other work");
        });

        await Case("curve check during other work", async () =>
        {
            var (controller, probe) = await ConnectAsync();
            await using var _ = controller;
            probe.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var submit = controller.SubmitAsync(new SetLed(controller.State.Confirmed!.Sound!, false));
            await controller.CheckAsync(true);
            probe.Gate.SetResult();
            await submit;
            Expect(probe.Curves == 0 && probe.Submits == 1, "a curve check is ignored while a write runs");
        });

        await Case("curve check fails", async () =>
        {
            var (controller, probe) = await ConnectAsync();
            await using var _ = controller;
            probe.CurveResult = new(null, new(), Issue: Fault.Timeout);
            await controller.CheckAsync(true);
            Expect(controller.State is { Status: not Connection.Connected, Error: Fault.Timeout, Confirmed: null },
                "a failed curve check leaves no confirmed curve");
        });

        foreach (var fault in new[] { Fault.Restored, Fault.Uncertain })
            await Case($"sleep during a write ending {fault}", async () =>
            {
                var (controller, probe) = await ConnectAsync();
                await using var _ = controller;
                probe.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                probe.OnCancel = fault;
                var submit = controller.SubmitAsync(new SetLed(controller.State.Confirmed!.Sound!, false));
                while (probe.Submits == 0) await Task.Delay(5);
                var suspend = controller.SuspendAsync();
                Fault thrown = Fault.None;
                try { await submit; }
                catch (DeviceException e) { thrown = e.Fault; }
                await suspend;
                Expect(thrown == fault && controller.State.Status == Connection.Suspended,
                    $"a write interrupted by sleep throws {fault} while the state shows Suspended");
            });

        // Read and Timeout from a write stay Uncertain, which Program.cs checks.
        foreach (var (thrown, shown) in new (Exception, Fault)[]
        {
            (new DeviceException(Fault.Wired), Fault.Wired),
            (new DeviceException(Fault.Multiple), Fault.Multiple),
            (new InvalidOperationException("Injected"), Fault.Uncertain)
        })
            await Case($"submit failure {shown}", async () =>
            {
                var (controller, probe) = await ConnectAsync();
                await using var _ = controller;
                probe.Failure = thrown;
                await controller.SubmitAsync(new SetLed(controller.State.Confirmed!.Sound!, false));
                Expect(controller.State.Error == shown && controller.State.Status != Connection.Connected,
                    $"{thrown.GetType().Name} from a write is reported as {shown}");
            });

        if (failed.Count > 0)
            throw new InvalidOperationException($"{failed.Count} curve controller checks failed, first: {failed[0]}");
    }
}
