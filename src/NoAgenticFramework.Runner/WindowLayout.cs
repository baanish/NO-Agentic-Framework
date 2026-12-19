using System.Runtime.InteropServices;
using System.Text;

namespace NoAgenticFramework.Runner;

/// <summary>A screen rectangle in physical pixels, as Win32's RECT lays it out.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Rect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public (int Width, int Height) Size => (Width, Height);

    public override string ToString() => $"{Width}x{Height} at ({Left},{Top})";
}

/// <summary>A monitor: its device name (DISPLAY2, which Windows may renumber), whole rectangle and work area, in physical pixels.</summary>
public readonly record struct Display(string Device, Rect Bounds, Rect Work, bool Primary)
{
    public override string ToString() => $"{Device} {Bounds}{(Primary ? " primary" : "")}";
}

/// <summary>
/// Where the game's windows sit (decision 7): whether the monitor a game window is on shows any other app's window, and the
/// grid a group's windows tile over its host's monitor. Physical pixels throughout, the unit of the game's -screen-width,
/// so the runner turns per-monitor DPI aware before the first call; DWM's frame bounds are physical whatever the caller.
/// </summary>
public static class WindowLayout
{
    static WindowLayout() => SetProcessDpiAwarenessContext(PerMonitorAwareV2);

    /// <summary>Columns and rows for <paramref name="n"/> windows: 2 side by side, 3 or 4 in 2x2, then 3 columns.</summary>
    public static (int Columns, int Rows) Grid(int n) => n <= 2 ? (n, 1) : n <= 4 ? (2, 2) : (3, (n + 2) / 3);

    /// <summary>
    /// Window <paramref name="i"/>'s cell of <paramref name="n"/> over <paramref name="area"/>, by rows from the top left: the
    /// largest 16:9 rectangle centred in its share of the area, so a group's UI geometry and screenshots keep one aspect on any
    /// monitor.
    /// </summary>
    public static Rect Cell(Rect area, int i, int n)
    {
        var (columns, rows) = Grid(n);
        int shareW = area.Width / columns, shareH = area.Height / rows;
        int width = Math.Min(shareW, shareH * 16 / 9), height = width * 9 / 16;
        int x = area.Left + i % columns * shareW + (shareW - width) / 2, y = area.Top + i / columns * shareH + (shareH - height) / 2;
        return new Rect(x, y, x + width, y + height);
    }

    /// <summary>
    /// Window <paramref name="i"/>'s client area of <paramref name="n"/> normal (bordered, movable) windows tiled over
    /// <paramref name="area"/> in <see cref="Grid"/>'s cells, by rows from the top left: <paramref name="size"/> (<c>--resolution</c>)
    /// when given, else the largest 16:9 client whose window, the client plus <paramref name="frame"/>, fits its share of the area.
    /// The window is centred in its share, or at the share's top left when it is larger.
    /// </summary>
    public static Rect TiledClient(Rect area, int i, int n, Rect frame, (int Width, int Height)? size)
    {
        var (columns, rows) = Grid(n);
        int shareW = area.Width / columns, shareH = area.Height / rows;
        int fitW = Math.Min(shareW - frame.Width, (shareH - frame.Height) * 16 / 9);
        var (width, height) = size ?? (fitW, fitW * 9 / 16);
        int x = area.Left + i % columns * shareW + Math.Max(0, shareW - width - frame.Width) / 2 - frame.Left;
        int y = area.Top + i / columns * shareH + Math.Max(0, shareH - height - frame.Height) / 2 - frame.Top;
        return new Rect(x, y, x + width, y + height);
    }

    /// <summary>Whether <paramref name="n"/> tiled windows of client <paramref name="size"/> and border <paramref name="frame"/> fit their cells of <paramref name="area"/>.</summary>
    public static bool TileFits(Rect area, int n, Rect frame, (int Width, int Height) size)
    {
        var (columns, rows) = Grid(n);
        return size.Width + frame.Width <= area.Width / columns && size.Height + frame.Height <= area.Height / rows;
    }

    /// <summary>
    /// The border and title bar a normal game window (Unity's resizable WS_OVERLAPPEDWINDOW) adds around its client area, at the
    /// system DPI: AdjustWindowRectExForDpi's rectangle for an empty client, so Left and Top are minus the border's left and top,
    /// and Width and Height what it adds.
    /// </summary>
    public static Rect Frame()
    {
        var frame = new Rect(0, 0, 0, 0);
        AdjustWindowRectExForDpi(ref frame, WsOverlappedWindow, false, 0, GetDpiForSystem());
        return frame;
    }

    /// <summary>
    /// The monitor <c>--monitor</c> names: <c>primary</c>, or <c>&lt;w&gt;x&lt;h&gt;</c>, the one monitor of that size, which
    /// also says its orientation (2560x1440 landscape, 1440x2560 portrait). By size rather than by Windows' display number,
    /// which changes when a monitor is replugged. Throws ArgumentException, naming every monitor, when none or several match.
    /// </summary>
    public static Display PickDisplay(string selector, IReadOnlyList<Display> displays)
    {
        string all = "; the monitors: " + string.Join(", ", displays);
        var size = selector.Split('x') is [var w, var h] && int.TryParse(w, out int width) && int.TryParse(h, out int height) ? (width, height) : ((int, int)?)null;
        if (size is null && !selector.Equals("primary", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"--monitor takes <w>x<h> (a monitor's size in pixels, which also sets its orientation) or primary, not \"{selector}\"{all}");
        }

        var matches = displays.Where(d => size is null ? d.Primary : d.Bounds.Size == size).ToList();
        return matches.Count == 1 ? matches[0]
            : throw new ArgumentException($"--monitor {selector} matches {(matches.Count == 0 ? "no monitor" : $"{matches.Count} monitors")}{all}");
    }

    /// <summary>A window of <paramref name="size"/> centred on <paramref name="area"/>, its whole rectangle when the size is the area's.</summary>
    public static Rect Centered(Rect area, (int Width, int Height) size)
    {
        int x = area.Left + (area.Width - size.Width) / 2, y = area.Top + (area.Height - size.Height) / 2;
        return new Rect(x, y, x + size.Width, y + size.Height);
    }

    /// <summary>Every monitor attached to the desktop, in physical pixels.</summary>
    public static List<Display> Displays()
    {
        var displays = new List<Display>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = Info(monitor);
            displays.Add(new Display(info.Device.TrimStart('\\', '.'), info.Monitor, info.Work, (info.Flags & MonitorInfoFPrimary) != 0));
            return true;
        }, IntPtr.Zero);
        return displays;
    }

    /// <summary>Where <paramref name="window"/> is, null when Windows can't say (it has gone).</summary>
    public static Rect? Bounds(IntPtr window) => GetWindowRect(window, out Rect r) ? r : null;

    /// <summary>The whole rectangle of the monitor <paramref name="window"/> is on, the primary's for none.</summary>
    public static Rect MonitorBounds(IntPtr window) => Info(MonitorFromWindow(window, DefaultToPrimary)).Monitor;

    /// <summary>The work area (the monitor less its taskbar) of the monitor <paramref name="window"/> is on, the primary's for none.</summary>
    public static Rect WorkArea(IntPtr window) => Info(MonitorFromWindow(window, DefaultToPrimary)).Work;

    /// <summary>Moves and sizes <paramref name="window"/> to <paramref name="cell"/>, neither activating it nor waiting on its thread.</summary>
    public static void Place(IntPtr window, Rect cell) =>
        SetWindowPos(window, IntPtr.Zero, cell.Left, cell.Top, cell.Width, cell.Height, SwpNoZOrder | SwpNoActivate | SwpAsyncWindowPos);

    /// <summary>The screen point of <paramref name="window"/>'s client area's top left, null when Windows can't say (it has gone).</summary>
    public static (int X, int Y)? ClientOrigin(IntPtr window)
    {
        var origin = new Point();
        return ClientToScreen(window, ref origin) ? (origin.X, origin.Y) : null;
    }

    /// <summary>
    /// Moves and sizes <paramref name="window"/> so its client area is <paramref name="client"/>, neither activating it nor waiting
    /// on its thread: a bordered window's client sits inside its frame by the border and title bar it has, measured here.
    /// </summary>
    public static void PlaceClient(IntPtr window, Rect client)
    {
        if (ClientOrigin(window) is { } origin && Bounds(window) is { } at && GetClientRect(window, out Rect inner))
        {
            SetWindowPos(window, IntPtr.Zero, client.Left - (origin.X - at.Left), client.Top - (origin.Y - at.Top),
                client.Width + at.Width - inner.Width, client.Height + at.Height - inner.Height, SwpNoZOrder | SwpNoActivate | SwpAsyncWindowPos);
        }
    }

    /// <summary>
    /// Whether no other app's window shows on the monitor <paramref name="window"/> is on: none that is visible, not minimized,
    /// not cloaked (how DWM hides a suspended Store app), not a tool window, not the shell's desktop or taskbars, not one of
    /// <paramref name="games"/>' windows, and overlapping that monitor. Null while the game has no window. A window whose
    /// bounds DWM can't read counts as there, so a doubt minimizes as before.
    /// </summary>
    public static bool? MonitorEmpty(IntPtr window, IReadOnlySet<int> games)
    {
        if (window == IntPtr.Zero)
        {
            return null;
        }

        var monitor = Info(MonitorFromWindow(window, DefaultToPrimary)).Monitor;
        bool other = false;
        EnumWindows((w, _) => !(other = IsAppWindow(w, games) && Overlaps(w, monitor)), IntPtr.Zero);
        return !other;
    }

    /// <summary>DWM's frame bounds, not GetWindowRect's, whose invisible resize border puts a maximized window 8 px onto the next monitor.</summary>
    static bool Overlaps(IntPtr w, Rect m) => DwmGetWindowAttribute(w, DwmwaExtendedFrameBounds, out Rect r, 16) != 0
        || (r.Left < m.Right && r.Right > m.Left && r.Top < m.Bottom && r.Bottom > m.Top);

    static readonly HashSet<string> Shell = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd"];

    static bool IsAppWindow(IntPtr w, IReadOnlySet<int> games)
    {
        if (!IsWindowVisible(w) || IsIconic(w) || (GetWindowLong(w, GwlExStyle) & WsExToolWindow) != 0
            || (DwmGetWindowAttribute(w, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0))
        {
            return false;
        }

        var name = new StringBuilder(32);
        GetClassName(w, name, name.Capacity);
        GetWindowThreadProcessId(w, out uint pid);
        return !Shell.Contains(name.ToString()) && !games.Contains((int)pid);
    }

    static MonitorInfo Info(IntPtr monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(monitor, ref info);
        return info;
    }

    /// <summary>MONITORINFOEXW, whose device name follows the plain MONITORINFO fields.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    struct Point
    {
        public int X, Y;
    }

    static readonly IntPtr PerMonitorAwareV2 = -4;
    const uint DefaultToPrimary = 1, MonitorInfoFPrimary = 1, SwpNoZOrder = 0x4, SwpNoActivate = 0x10, SwpAsyncWindowPos = 0x4000;
    const uint WsOverlappedWindow = 0x00CF0000;
    const int GwlExStyle = -20, WsExToolWindow = 0x80, DwmwaExtendedFrameBounds = 9, DwmwaCloaked = 14;

    delegate bool EnumWindowsProc(IntPtr w, IntPtr param);

    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr param);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc callback, IntPtr param);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr w, out Rect r);

    [DllImport("user32.dll")]
    static extern bool SetProcessDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr w);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr w);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    static extern int GetWindowLong(IntPtr w, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr w, StringBuilder name, int max);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr w, int attribute, out int value, int size);

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr w, int attribute, out Rect value, int size);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr w, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr w, out Rect r);

    [DllImport("user32.dll")]
    static extern bool ClientToScreen(IntPtr w, ref Point point);

    [DllImport("user32.dll")]
    static extern bool AdjustWindowRectExForDpi(ref Rect rect, uint style, bool menu, uint exStyle, uint dpi);

    [DllImport("user32.dll")]
    static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int width, int height, uint flags);
}
