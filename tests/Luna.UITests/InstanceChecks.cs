using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace Luna.UITests;

// Single instance guard, always under random names. Luna.App.Instance is reached by
// reflection, so the other UI checks still build while it is missing.
internal static class InstanceChecks
{
    private sealed class Opened(IDisposable value) : IDisposable
    {
        private T Get<T>(string name) => (T)value.GetType().GetProperty(name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(value)!;
        public bool First => Get<bool>("First");
        public EventWaitHandle Wake => Get<EventWaitHandle>("Wake");
        public void Dispose() => value.Dispose();
    }

    private static Opened? Open(string name)
    {
        var type = typeof(Luna.App.DesktopHost).Assembly.GetType("Luna.App.Instance")
            ?? throw new InvalidOperationException("Luna.App.Instance is missing");
        var open = type.GetMethod("Open", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
            [typeof(string)]) ?? throw new InvalidOperationException("Instance.Open(string) is missing");
        var value = open.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [name], null);
        return value == null ? null : new((IDisposable)value);
    }

    private static string NewName() => @"Local\Luna.Test." + Guid.NewGuid().ToString("N");

    private static void Require(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    // A mutex is recursive on its owner thread, so a later start is played by another thread.
    private static void OnThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception e) { failure = e; }
        }) { IsBackground = true };
        thread.Start();
        Require(thread.Join(TimeSpan.FromSeconds(3)), "second start hangs");
        if (failure != null) throw new InvalidOperationException(failure.Message, failure);
    }

    private static bool MutexExists(string name)
    {
        try
        {
            if (!Mutex.TryOpenExisting(name, out var found)) return false;
            found.Dispose();
            return true;
        }
        catch (WaitHandleCannotBeOpenedException) { return false; }
        catch (UnauthorizedAccessException) { return true; }
    }

    private static bool EventExists(string name)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var found)) return false;
            found.Dispose();
            return true;
        }
        catch (WaitHandleCannotBeOpenedException) { return false; }
        catch (UnauthorizedAccessException) { return true; }
    }

    private static void StartsAfresh(string name)
    {
        Require(!MutexExists(name) && !EventExists(name + ".Show"), "a handle is left behind");
        using var next = Open(name);
        Require(next is { First: true }, "a later start is not the first");
    }

    private static void FirstAndSecond()
    {
        string name = NewName();
        using (var first = Open(name))
        {
            Require(first is { First: true }, "first start is not First");
            Require(!first!.Wake.WaitOne(0), "first start wakes itself");
            Require(MutexExists(name) && EventExists(name + ".Show"), "agreed mutex and event names are not used");
            for (int start = 2; start <= 3; start++)
            {
                OnThread(() =>
                {
                    using var later = Open(name);
                    Require(later is { First: false }, "a later start is First or null");
                });
                Require(first.Wake.WaitOne(TimeSpan.FromSeconds(1)), $"start {start} did not wake the first");
                Require(!first.Wake.WaitOne(50), "the first is woken more than once");
            }
        }
        StartsAfresh(name);
    }

    private static void SimultaneousStarts()
    {
        string name = NewName();
        int firsts = 0, opened = 0;
        Exception? failure = null;
        using var go = new ManualResetEventSlim();
        using var done = new CountdownEvent(8);
        using var release = new ManualResetEventSlim();
        var threads = Enumerable.Range(0, 8).Select(_ => new Thread(() =>
        {
            Opened? instance = null;
            try
            {
                go.Wait();
                instance = Open(name);
                if (instance != null) Interlocked.Increment(ref opened);
                if (instance is { First: true }) Interlocked.Increment(ref firsts);
            }
            catch (Exception e) { failure = e; }
            done.Signal();
            release.Wait();
            instance?.Dispose();
        }) { IsBackground = true }).ToArray();
        foreach (var thread in threads) thread.Start();
        go.Set();
        bool finished = done.Wait(TimeSpan.FromSeconds(3));
        release.Set();
        foreach (var thread in threads) thread.Join(TimeSpan.FromSeconds(3));
        if (failure != null) throw new InvalidOperationException(failure.Message, failure);
        Require(finished && opened == 8 && firsts == 1, $"{opened} of 8 opened, {firsts} were First");
        StartsAfresh(name);
    }

    // Open must answer null while the squatter holds a name, and leave nothing behind.
    private static void Refused(string name, IDisposable squatter, bool holdsMutexName)
    {
        using (squatter)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                using var instance = Open(name);
                Require(instance == null, "Open did not return null");
                Require(holdsMutexName ? !EventExists(name + ".Show") : !MutexExists(name),
                    "the other name is still held after a refused start");
            }
        }
        StartsAfresh(name);
    }

    private static void WrongKind(bool holdsMutexName, Func<string, IDisposable> squat)
    {
        string name = NewName();
        Refused(name, squat(holdsMutexName ? name : name + ".Show"), holdsMutexName);
    }

    private static void DeniedMutex()
    {
        string name = NewName();
        using var identity = WindowsIdentity.GetCurrent();
        var security = new MutexSecurity();
        security.AddAccessRule(new(identity.User!, MutexRights.FullControl, AccessControlType.Deny));
        var squatter = MutexAcl.Create(false, name, out _, security);
        try { using var probe = new Mutex(false, name); throw new InvalidOperationException("ACL setup did not deny"); }
        catch (UnauthorizedAccessException) { }
        Refused(name, squatter, true);
    }

    private static void DeniedEvent()
    {
        string name = NewName();
        using var identity = WindowsIdentity.GetCurrent();
        var security = new EventWaitHandleSecurity();
        security.AddAccessRule(new(identity.User!, EventWaitHandleRights.FullControl, AccessControlType.Deny));
        var squatter = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, name + ".Show", out _, security);
        try
        {
            using var probe = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show");
            throw new InvalidOperationException("ACL setup did not deny");
        }
        catch (UnauthorizedAccessException) { }
        Refused(name, squatter, false);
    }

    internal static void Run(Action<bool, string> check)
    {
        var failed = new List<string>();
        foreach (var (name, run) in new (string, Action)[]
        {
            ("first start, later starts wake it once, restart after exit", FirstAndSecond),
            ("eight simultaneous starts give one First", SimultaneousStarts),
            ("semaphore holds the mutex name", () => WrongKind(true, n => new Semaphore(1, 1, n))),
            ("event holds the mutex name", () => WrongKind(true, n => new EventWaitHandle(false, EventResetMode.ManualReset, n))),
            ("mutex holds the event name", () => WrongKind(false, n => new Mutex(false, n))),
            ("semaphore holds the event name", () => WrongKind(false, n => new Semaphore(1, 1, n))),
            ("mutex ACL denies access", DeniedMutex),
            ("event ACL denies access", DeniedEvent)
        })
        {
            try { run(); }
            catch (Exception e)
            {
                failed.Add(name);
                Console.WriteLine($"FAIL: instance: {name} -> {e.GetType().Name}: {e.Message.Split('\n')[0]}");
                continue;
            }
            check(true, "instance: " + name);
        }
        if (failed.Count > 0) check(false, $"{failed.Count} instance checks failed, first: {failed[0]}");
    }
}
