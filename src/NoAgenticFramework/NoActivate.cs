using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NoAgenticFramework;

/// <summary>
/// With <c>run --no-activate</c> (<see cref="Shared.Protocol.NoActivateFlag"/>): a CBT hook on the game's main thread, the
/// thread that owns its window, that refuses every activation (HCBT_ACTIVATE) until <see cref="Dispose"/> once the mission
/// runs. The game asks for the foreground about 3 s after launch. By the time the hook is called, Windows has already moved
/// the foreground to the game's thread and deactivated the person's window, so refusing alone leaves no window in front and
/// the person's keys go nowhere. The hook therefore also gives the foreground back to the window that held it when the plugin
/// loaded, which the game may do while its thread holds the foreground. From then on a person's click activates the window
/// as usual.
/// </summary>
internal sealed class NoActivate : IDisposable
{
    readonly HookProc proc;
    readonly IntPtr hook, previous;

    /// <summary>The activations refused so far.</summary>
    public int Refused { get; private set; }

    /// <summary>How many of those gave the foreground back to the person's window.</summary>
    public int HandedBack { get; private set; }

    NoActivate()
    {
        proc = Refuse;
        IntPtr front = GetForegroundWindow();
        GetWindowThreadProcessId(front, out uint owner);
        using var self = Process.GetCurrentProcess();
        previous = owner == (uint)self.Id ? IntPtr.Zero : front;
        hook = SetWindowsHookEx(WhCbt, proc, IntPtr.Zero, GetCurrentThreadId());
    }

    /// <summary>The hook, set from the calling thread, or null with the Win32 error when Windows refused it.</summary>
    public static NoActivate? Hold(out int error)
    {
        var held = new NoActivate();
        error = held.hook == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
        return held.hook == IntPtr.Zero ? null : held;
    }

    IntPtr Refuse(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code != HcbtActivate)
        {
            return CallNextHookEx(hook, code, wParam, lParam);
        }

        Refused++;
        if (previous != IntPtr.Zero && IsWindow(previous) && GetForegroundWindow() != previous && SetForegroundWindow(previous))
        {
            HandedBack++;
        }

        return (IntPtr)1;
    }

    public void Dispose() => UnhookWindowsHookEx(hook);

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    const int WhCbt = 5, HcbtActivate = 5;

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
