using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Luna.Audio;

public enum HotKeyAction { ShowWindow, TrayPanel, NextProfile, MutePlayback, MuteMicrophone }

/// <summary>The values of RegisterHotKey.</summary>
[Flags]
public enum HotKeyModifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4 }

/// <summary>A key with Ctrl or Alt. The Windows key belongs to the system. Text form: Ctrl+Alt+M.</summary>
/// <param name="Key">Virtual key code.</param>
public readonly record struct HotKey(HotKeyModifiers Modifiers, int Key)
{
    private static readonly Dictionary<string, int> Names = Build();

    private static Dictionary<string, int> Build()
    {
        var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Space"] = 0x20, ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["End"] = 0x23, ["Home"] = 0x24,
            ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["Insert"] = 0x2D, ["Delete"] = 0x2E
        };
        for (char c = '0'; c <= '9'; c++) names[c.ToString()] = c;
        for (char c = 'A'; c <= 'Z'; c++) names[c.ToString()] = c;
        // F12 is reserved for debuggers.
        for (int i = 1; i <= 24; i++) if (i != 12) names["F" + i] = 0x6F + i;
        return names;
    }

    /// <summary>Shift alone would take a key away from typing. Ctrl+Alt+Delete never reaches a program.</summary>
    public bool Valid => (Modifiers & ~(HotKeyModifiers.Alt | HotKeyModifiers.Ctrl | HotKeyModifiers.Shift)) == 0 &&
        (Modifiers & (HotKeyModifiers.Alt | HotKeyModifiers.Ctrl)) != 0 && Names.ContainsValue(Key) &&
        !(Key == 0x2E && Modifiers.HasFlag(HotKeyModifiers.Alt | HotKeyModifiers.Ctrl));

    public override string ToString()
    {
        var (modifiers, key) = this;
        var parts = new[] { HotKeyModifiers.Ctrl, HotKeyModifiers.Alt, HotKeyModifiers.Shift }.Where(m => modifiers.HasFlag(m))
            .Select(m => m.ToString());
        return string.Join('+', parts.Append(Names.FirstOrDefault(n => n.Value == key).Key ?? "?"));
    }

    /// <summary>Null if the text is not a valid combination.</summary>
    public static HotKey? Parse(string? text)
    {
        if (text is not { Length: <= 40 }) return null;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (!Names.TryGetValue(parts[^1], out int key)) return null;
        var modifiers = HotKeyModifiers.None;
        foreach (string part in parts[..^1])
        {
            HotKeyModifiers? next = part.ToUpperInvariant() switch
            {
                "CTRL" => HotKeyModifiers.Ctrl, "ALT" => HotKeyModifiers.Alt, "SHIFT" => HotKeyModifiers.Shift, _ => null
            };
            if (next is not { } modifier || modifiers.HasFlag(modifier)) return null;
            modifiers |= modifier;
        }
        return new HotKey(modifiers, key) is { Valid: true } result ? result : null;
    }
}

public enum HotKeyStatus
{
    Active,
    /// <summary>Another program or Windows holds this combination.</summary>
    Taken,
    /// <summary>Another action of Luna has it.</summary>
    Duplicate,
    Invalid, Failed
}

internal interface IHotKeySystem
{
    /// <returns>0 or a Windows error code.</returns>
    int Register(int id, HotKey key);
    void Unregister(int id);
}

/// <summary>Global hot keys through RegisterHotKey. There is no keyboard hook, so Luna sees no other key. Nothing is
/// registered until Apply is called with what the user has set. Use it on the thread that owns the window.</summary>
public sealed class HotKeys : IDisposable
{
    public const int Message = 0x312; // WM_HOTKEY
    private const int FirstId = 0x4C00, AlreadyRegistered = 1409;
    private readonly IHotKeySystem system;
    private readonly Dictionary<HotKeyAction, HotKey> active = [];
    private bool disposed;

    /// <param name="window">Receives WM_HOTKEY, also while it is hidden in the tray.</param>
    [SupportedOSPlatform("windows")]
    public HotKeys(nint window) : this(new Windows(window)) { }
    internal HotKeys(IHotKeySystem system) => this.system = system;

    /// <summary>Makes exactly these combinations work and releases all others. Those that stay the same are not touched.</summary>
    public IReadOnlyDictionary<HotKeyAction, HotKeyStatus> Apply(IReadOnlyDictionary<HotKeyAction, HotKey> wanted)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        // Released first, so that two actions can swap their keys.
        foreach (var (action, key) in active.ToArray())
            if (!wanted.TryGetValue(action, out var next) || next != key) Release(action);
        var result = new Dictionary<HotKeyAction, HotKeyStatus>();
        foreach (var (action, key) in wanted.OrderBy(w => w.Key))
        {
            if (active.ContainsKey(action)) { result[action] = HotKeyStatus.Active; continue; }
            if (!key.Valid || !Enum.IsDefined(action)) { result[action] = HotKeyStatus.Invalid; continue; }
            if (active.ContainsValue(key)) { result[action] = HotKeyStatus.Duplicate; continue; }
            int error = system.Register(FirstId + (int)action, key);
            if (error == 0) active[action] = key;
            result[action] = error switch { 0 => HotKeyStatus.Active, AlreadyRegistered => HotKeyStatus.Taken, _ => HotKeyStatus.Failed };
        }
        return result;
    }

    private void Release(HotKeyAction action)
    {
        if (active.Remove(action)) system.Unregister(FirstId + (int)action);
    }

    /// <summary>The action of a window message, or null. A late message of a released key has none.</summary>
    public HotKeyAction? Find(int message, nint wParam) =>
        message == Message && (HotKeyAction)(wParam - FirstId) is var action && active.ContainsKey(action) ? action : null;

    public void Dispose()
    {
        disposed = true;
        foreach (var action in active.Keys.ToArray()) Release(action);
    }

    [SupportedOSPlatform("windows")]
    internal sealed class Windows(nint window) : IHotKeySystem
    {
        private const uint NoRepeat = 0x4000;
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(nint window, int id);

        // Holding the keys down must not switch back and forth.
        public int Register(int id, HotKey key) =>
            RegisterHotKey(window, id, (uint)key.Modifiers | NoRepeat, (uint)key.Key) ? 0 : Marshal.GetLastPInvokeError() is var error and not 0 ? error : -1;
        public void Unregister(int id) => UnregisterHotKey(window, id);
    }
}
