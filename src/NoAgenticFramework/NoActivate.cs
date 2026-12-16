using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework;

/// <summary>
/// Unless the run lets the window activate (<see cref="Shared.Protocol.NoActivateFlag"/>): a CBT hook on the game's main thread,
/// the thread that owns its window, that refuses every activation (HCBT_ACTIVATE) for the whole run except a mouse click in the
/// window, until <see cref="Dispose"/> at the owner's takeover, a handoff or the game's exit. The game asks for the foreground about 3 s
/// after launch, and Windows may later activate the window on its own, as the next one in Z order when another app's window
/// goes away. By the time the hook is called, Windows has already moved the foreground to the game's thread and deactivated the
/// person's window, so refusing alone leaves no window in front and the person's keys go nowhere. The hook therefore also gives
/// the foreground back to the last other window that held it, which the game may do while its thread holds the foreground.
/// A person reaching for the window (a click in it, a press on its title bar to drag it, its taskbar button) activates it as
/// usual, by <see cref="ActivationRules.PersonsActivation"/>.
/// </summary>
internal sealed class NoActivate : IDisposable
{
    readonly HookProc proc;
    readonly IntPtr hook;
    readonly uint self;
    IntPtr previous;

    NoActivate()
    {
        proc = Refuse;
        using var process = Process.GetCurrentProcess();
        self = (uint)process.Id;
        Track();
        hook = SetWindowsHookEx(WhCbt, proc, IntPtr.Zero, GetCurrentThreadId());
    }

    /// <summary>The hook, set from the calling thread, or null with the Win32 error when Windows refused it.</summary>
    public static NoActivate? Hold(out int error)
    {
        var held = new NoActivate();
        error = held.hook == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
        return held.hook == IntPtr.Zero ? null : held;
    }

    /// <summary>Once a frame: remembers the window in front when it is another process's, the one an activation gives the foreground back to.</summary>
    public void Track()
    {
        IntPtr front = GetForegroundWindow();
        GetWindowThreadProcessId(front, out uint owner);
        if (front != IntPtr.Zero && owner != self)
        {
            previous = front;
        }
    }

    IntPtr Refuse(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code != HcbtActivate)
        {
            return CallNextHookEx(hook, code, wParam, lParam);
        }

        string front = ProcessName(previous);
        var cursor = Cursor();
        var input = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        bool recentInput = GetLastInputInfo(ref input) && unchecked((uint)Environment.TickCount - input.Time) <= ActivationRules.RecentInputMs;
        if (ActivationRules.PersonsActivation(Marshal.ReadInt32(lParam) != 0, (GetAsyncKeyState(VkLButton) & 0x8000) != 0, cursor, recentInput))
        {
            Plugin.Log.LogInfo($"--no-activate: {(cursor == ActivationRules.CursorOver.Taskbar ? "a taskbar click" : "a click in the window")} activated it, taking the foreground from {front}");
            return CallNextHookEx(hook, code, wParam, lParam);
        }

        bool handedBack = previous != IntPtr.Zero && IsWindow(previous) && GetForegroundWindow() != previous && SetForegroundWindow(previous);
        Plugin.Log.LogInfo($"--no-activate: refused an activation; the foreground was {front}, {(handedBack ? "given back" : "not given back")}");
        return (IntPtr)1;
    }

    /// <summary>Whether the cursor is on one of this game's windows, on a taskbar, or elsewhere.</summary>
    ActivationRules.CursorOver Cursor()
    {
        IntPtr under = GetCursorPos(out var at) ? GetAncestor(WindowFromPoint(at), GaRoot) : IntPtr.Zero;
        if (under == IntPtr.Zero)
        {
            return ActivationRules.CursorOver.Elsewhere;
        }

        GetWindowThreadProcessId(under, out uint pid);
        var name = new StringBuilder(32);
        GetClassName(under, name, name.Capacity);
        return pid == self ? ActivationRules.CursorOver.GameWindow
            : name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" ? ActivationRules.CursorOver.Taskbar
            : ActivationRules.CursorOver.Elsewhere;
    }

    /// <summary>The process name of <paramref name="window"/>'s owner, or "no window".</summary>
    static string ProcessName(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return "no window";
        }

        GetWindowThreadProcessId(window, out uint pid);
        try
        {
            using var owner = Process.GetProcessById((int)pid);
            return owner.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return "no window";
        }
    }

    public void Dispose() => UnhookWindowsHookEx(hook);

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    const int WhCbt = 5, HcbtActivate = 5, VkLButton = 0x01;
    const uint GaRoot = 2;

    struct Point
    {
        public int X, Y;
    }

    struct LastInputInfo
    {
        public uint Size, Time;
    }

    [DllImport("user32.dll")]
    static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    static extern IntPtr WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    static extern IntPtr GetAncestor(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr window, StringBuilder name, int max);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int hookId, HookProc proc, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();
}
