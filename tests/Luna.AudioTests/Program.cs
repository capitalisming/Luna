if (args is ["--bench"]) { Bench.Run(); return 0; }
if (args is ["--windows"])
{
    if (OperatingSystem.IsWindows()) await WindowsChecks.ReadOnlyAsync();
    return 0;
}
await MathChecks.RunAsync();
await FormatChecks.RunAsync();
await EditorChecks.RunAsync();
await WindowsChecks.RunAsync();
if (Check.Failed > 0)
{
    Console.WriteLine($"{Check.Failed} audio checks failed.");
    return 1;
}
Console.WriteLine($"All {Check.Passed} audio checks passed.");
return 0;
