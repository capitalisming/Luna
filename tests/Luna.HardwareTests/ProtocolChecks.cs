using Luna.Core;
using Luna.Devices.Moondrop;

internal static class ProtocolChecks
{
    internal static void Run()
    {
        var query = Gm01Reader.Request(QueryKind.Battery);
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
            Gm01Reader.Check(sample, QueryKind.Battery);
        }
        foreach (var index in new[] { 0, 1, 2, 3, 8, 9 })
        {
            var bad = (byte[])sample.Clone();
            bad[index] ^= 1;
            Reject(() => Gm01Reader.Check(bad, QueryKind.Battery));
        }
        for (int n = 0; n < 64; n++) Reject(() => Gm01Reader.Check(sample[..n], QueryKind.Battery));
        Reject(() => Gm01Reader.Check(new byte[65], QueryKind.Battery));
        Reject(() => Gm01Reader.Request((QueryKind)0x17));
        Reject(() => Gm01Reader.Request(QueryKind.Band,10));
        Reject(() => Gm01Reader.Request(QueryKind.Band,-1));
        Console.WriteLine("Protocol checks passed.");
    }

    private static void Reject(Action test)
    {
        try { test(); } catch (DeviceException) { return; }
        throw new InvalidOperationException("Unsafe input accepted.");
    }
}
