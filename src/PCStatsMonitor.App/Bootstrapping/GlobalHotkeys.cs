using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PCStatsMonitor.Core;

namespace PCStatsMonitor.App.Bootstrapping;

/// <summary>What a global shortcut does. Values double as RegisterHotKey ids.</summary>
public enum HotkeyAction
{
    OpenDashboard = 1,
    OpenSettings  = 2,
    ToggleOverlay = 3,
}

/// <summary>
/// System-wide, user-rebindable shortcuts that work even while a game has focus.
/// RegisterHotKey with a null HWND posts WM_HOTKEY to the registering thread's
/// message queue, so no window is needed — but registration, the message loop,
/// and unregistration must all happen on that same dedicated thread. New bindings
/// are handed over with a thread message and re-registered there.
/// A combo another app already owns fails to register; <see cref="IsInUse"/> reports it.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class GlobalHotkeys : IDisposable
{
    private const uint ModNoRepeat = 0x4000; // no auto-repeat while held down
    private const uint WmHotkey = 0x0312;
    private const uint WmQuit = 0x0012;
    private const uint WmApplyBindings = 0x8001; // WM_APP + 1
    private const uint PmNoRemove = 0x0000;

    private readonly Action<HotkeyAction> _pressed;
    private readonly object _gate = new();
    private Dictionary<HotkeyAction, HotkeyGesture?> _pending = new();
    private HashSet<HotkeyAction> _inUse = new();
    private volatile uint _threadId;

    /// <param name="pressed">Called on the hotkey thread — marshal to the UI thread.</param>
    public GlobalHotkeys(Action<HotkeyAction> pressed)
    {
        _pressed = pressed;
        new Thread(MessageLoop) { IsBackground = true, Name = "GlobalHotkeys" }.Start();
    }

    /// <summary>Raised (on the hotkey thread) after bindings are re-registered.</summary>
    public event Action? StatusChanged;

    /// <summary>True when the action has a shortcut but another app already owns it.</summary>
    public bool IsInUse(HotkeyAction action)
    {
        lock (_gate) return _inUse.Contains(action);
    }

    /// <summary>Replaces every binding (null = off). Applied asynchronously.</summary>
    public void Apply(IReadOnlyDictionary<HotkeyAction, HotkeyGesture?> bindings)
    {
        lock (_gate) _pending = new Dictionary<HotkeyAction, HotkeyGesture?>(bindings);
        uint tid = _threadId;
        if (tid != 0)
            PostThreadMessage(tid, WmApplyBindings, UIntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Releases every binding, e.g. while the user records a new one.</summary>
    public void Suspend() => Apply(new Dictionary<HotkeyAction, HotkeyGesture?>());

    private void MessageLoop()
    {
        // Force this thread's message queue into existence before anyone posts to it
        PeekMessage(out _, IntPtr.Zero, 0, 0, PmNoRemove);
        _threadId = GetCurrentThreadId();
        var registered = new List<int>();
        RegisterPending(registered);
        try
        {
            // Returns 0 on WM_QUIT, -1 on error — both end the loop
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == WmApplyBindings)
                {
                    RegisterPending(registered);
                }
                else if (msg.message == WmHotkey && Enum.IsDefined(typeof(HotkeyAction), (int)msg.wParam))
                {
                    try { _pressed((HotkeyAction)(int)msg.wParam); }
                    catch { /* callback must never kill the loop */ }
                }
            }
        }
        finally
        {
            foreach (int id in registered)
                UnregisterHotKey(IntPtr.Zero, id);
        }
    }

    private void RegisterPending(List<int> registered)
    {
        foreach (int id in registered)
            UnregisterHotKey(IntPtr.Zero, id);
        registered.Clear();

        Dictionary<HotkeyAction, HotkeyGesture?> bindings;
        lock (_gate) bindings = _pending;

        var failed = new HashSet<HotkeyAction>();
        foreach (var (action, gesture) in bindings)
        {
            if (gesture is null) continue;
            int id = (int)action;
            if (RegisterHotKey(IntPtr.Zero, id, (uint)gesture.Modifiers | ModNoRepeat, gesture.VirtualKey))
                registered.Add(id);
            else
                failed.Add(action);
        }
        lock (_gate) _inUse = failed;
        try { StatusChanged?.Invoke(); } catch { /* never kill the loop */ }
    }

    public void Dispose()
    {
        uint tid = _threadId;
        if (tid != 0)
            PostThreadMessage(tid, WmQuit, UIntPtr.Zero, IntPtr.Zero);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr hwnd;
        public uint message;
        public UIntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out Msg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint idThread, uint msg, UIntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
