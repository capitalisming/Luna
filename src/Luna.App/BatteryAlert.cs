namespace Luna.App;

/// <summary>Reports each low level once per discharge.</summary>
internal sealed class BatteryAlert
{
    private int reported = 100;

    public int? Next(int? percent)
    {
        if (percent is not int level) return null;
        if (level >= 30) reported = 100;
        int threshold = level <= 10 ? 10 : level <= 20 ? 20 : 100;
        if (threshold >= reported) return null;
        return reported = threshold;
    }
}
