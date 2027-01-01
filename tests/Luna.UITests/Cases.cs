namespace Luna.UITests;

// Runs every case even after a failure, so one run lists all of them.
internal static class Cases
{
    internal static readonly List<string> Failed = [];

    internal static async Task RunAsync(Action<bool, string> check, string name, Func<Task> body)
    {
        try { await body().WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Failed.Add(name);
            Console.WriteLine($"FAIL: {name} -> {e.GetType().Name}: {e.Message.Split('\n')[0]}");
            return;
        }
        check(true, name);
    }

    internal static Task Run(Action<bool, string> check, string name, Action body) =>
        RunAsync(check, name, () => { body(); return Task.CompletedTask; });

    internal static void Require(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }
}
