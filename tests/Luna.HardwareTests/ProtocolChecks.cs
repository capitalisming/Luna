using Luna.Core;
using Luna.Devices.Moondrop;

internal static class ProtocolChecks
{
    internal static void Run()
    {
        var query = BatteryProbe.Query();
        if (query.Length != 64 || query[0] != 75 || query[1] != 128 || query[2] != 39 ||
            query.Skip(3).Any(b => b != 0)) throw new InvalidOperationException();
        var valid = BatteryProbe.Allowed;
        var other = valid with { Page = 0xff02, Usage = 2 };
        if (BatteryProbe.Select([other, other, valid, other]) != 2) throw new InvalidOperationException();
        Reject(() => BatteryProbe.Select([valid, valid, other, other]));
        Reject(() => BatteryProbe.Select([valid with { Output = "0 []" }, other, other, other]));
        Reject(() => BatteryProbe.Select([valid with { Revision = 2 }, other, other, other]));
        var sample = (byte[])query.Clone();
        sample[3] = 6;
        sample[8] = 1;
        for (int i = 0; i <= 100; i++)
        {
            sample[9] = (byte)i;
            if (BatteryProbe.Decode(sample) != i) throw new InvalidOperationException();
        }
        foreach (var index in new[] { 0, 1, 2, 3, 8, 9 })
        {
            var bad = (byte[])sample.Clone();
            bad[index] ^= 1;
            Reject(() => BatteryProbe.Decode(bad));
        }
        for (int n = 0; n < 64; n++) Reject(() => BatteryProbe.Decode(sample[..n]));
        Reject(() => BatteryProbe.Decode(new byte[65]));
        Console.WriteLine("Protocol checks passed.");
    }

    internal static async Task CheckExchangeAsync()
    {
        byte[] response = BatteryProbe.Query();
        response[3] = 6;
        response[8] = 1;
        response[9] = 51;
        using var fake = new Fake(response);
        if (await BatteryProbe.ExchangeAsync(fake, default) != 51 || fake.Writes != 1)
            throw new InvalidOperationException();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        try { await BatteryProbe.ExchangeAsync(fake, canceled.Token); throw new InvalidOperationException(); }
        catch (OperationCanceledException) when (fake.Writes == 1) { }
        using var late = new CancellationTokenSource();
        using var expired = new Fake(response, late);
        try { await BatteryProbe.ExchangeAsync(expired, late.Token); throw new InvalidOperationException(); }
        catch (OperationCanceledException) when (expired.Writes == 1) { }
        using var shortRead = new Fake(response[..10]);
        try { await BatteryProbe.ExchangeAsync(shortRead, default); throw new InvalidOperationException(); }
        catch (DeviceException ex) when (ex.Fault == Fault.Read && shortRead.Writes == 1) { }
        Console.WriteLine("Single exchange, short reply and cancellation checks passed.");
    }

    private sealed class Fake(byte[] reply, CancellationTokenSource? expire = null) : MemoryStream
    {
        internal int Writes { get; private set; }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken token = default)
        {
            if (!bytes.Span.SequenceEqual(BatteryProbe.Query())) throw new InvalidOperationException();
            Writes++;
            return ValueTask.CompletedTask;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            reply.CopyTo(buffer);
            expire?.Cancel();
            return ValueTask.FromResult(reply.Length);
        }
    }

    private static void Reject(Action test)
    {
        try { test(); } catch (DeviceException) { return; }
        throw new InvalidOperationException("Unsafe input accepted.");
    }
}
