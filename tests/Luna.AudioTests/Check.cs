// Runs every case even after a failure, so one run lists all of them.
internal static class Check
{
    internal static int Passed, Failed;

    internal static async Task Case(string name, Func<Task> body)
    {
        try { await body().WaitAsync(TimeSpan.FromSeconds(20)); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Failed++;
            Console.WriteLine($"FAIL: {name} -> {e.GetType().Name}: {e.Message.Split('\n')[0]}");
            return;
        }
        Passed++;
        Console.WriteLine($"PASS {Passed}: {name}");
    }

    internal static Task Case(string name, Action body) => Case(name, () => { body(); return Task.CompletedTask; });

    internal static void Require(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    internal static void Near(double actual, double expected, double tolerance, string what) =>
        Require(Math.Abs(actual - expected) <= tolerance, $"{what}: {actual:R}, expected {expected:R}"); // False for NaN too.

    internal static void Throws<T>(Action body, string what) where T : Exception
    {
        try { body(); }
        catch (T) { return; }
        throw new InvalidOperationException(what + " was accepted");
    }
}
