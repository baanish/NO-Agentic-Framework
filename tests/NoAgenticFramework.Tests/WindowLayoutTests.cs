using NoAgenticFramework.Runner;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The grid a group's windows tile over its host's monitor, and the monitor --monitor picks (decision 7).</summary>
internal static class WindowLayoutTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a lone borderless window fills the work area at 16:9, 2 windows sit side by side, 3 or 4 in 2x2, 5 to 9 in 3 columns, each in its own cell inside a work area left of the primary", GridCells),
        ("--monitor picks the one monitor of a size and orientation, or the primary, and names every monitor when none, several or a bad selector", PickDisplay),
        ("--monitor's window fills a monitor left of the primary, or sits centred on it at a smaller --resolution", CenteredWindow),
        ("2 to 9 tiled bordered windows, title bar and border included, sit inside the work area apart, at --resolution's size when given", TiledWindows),
    };

    /// <summary>The owner's PC: a 4K primary, a 1440p landscape monitor left of it and lower, a 1440p portrait one right of it.</summary>
    static readonly Display Primary = new("DISPLAY3", new Rect(0, 0, 3840, 2160), new Rect(0, 0, 3840, 2112), true),
        Landscape = new("DISPLAY2", new Rect(-2560, 113, 0, 1553), new Rect(-2560, 113, 0, 1505), false),
        Portrait = new("DISPLAY1", new Rect(3840, 0, 5280, 2560), new Rect(3840, 0, 5280, 2512), false);

    static string Refusal(string selector, params Display[] displays)
    {
        try
        {
            return "picked " + WindowLayout.PickDisplay(selector, displays);
        }
        catch (ArgumentException e)
        {
            return e.Message;
        }
    }

    static void PickDisplay()
    {
        WindowsOnly("WindowLayout sets the process DPI awareness through user32 when first used");
        Display[] owner = [Primary, Landscape, Portrait];
        ExpectText(WindowLayout.PickDisplay("2560x1440", owner).Device, "DISPLAY2");
        ExpectText(WindowLayout.PickDisplay("1440x2560", owner).Device, "DISPLAY1");
        ExpectText(WindowLayout.PickDisplay("PRIMARY", owner).Device, "DISPLAY3");

        string all = "; the monitors: DISPLAY3 3840x2160 at (0,0) primary, DISPLAY2 2560x1440 at (-2560,113), DISPLAY1 1440x2560 at (3840,0)";
        ExpectText(Refusal("1920x1080", owner), "--monitor 1920x1080 matches no monitor" + all);
        ExpectText(Refusal("2", owner), "--monitor takes <w>x<h> (a monitor's size in pixels, which also sets its orientation) or primary, not \"2\"" + all);
        ExpectContains(Refusal("2560x1440", Primary, Landscape, Landscape with { Device = "DISPLAY4", Bounds = new Rect(3840, 0, 6400, 1440) }), "--monitor 2560x1440 matches 2 monitors; the monitors: ");
    }

    static void CenteredWindow()
    {
        WindowsOnly("WindowLayout sets the process DPI awareness through user32 when first used");
        ExpectText(WindowLayout.Centered(Landscape.Bounds, Landscape.Bounds.Size).ToString(), "2560x1440 at (-2560,113)");
        ExpectText(WindowLayout.Centered(Landscape.Bounds, (1920, 1080)).ToString(), "1920x1080 at (-2240,293)");
    }

    static void TiledWindows()
    {
        WindowsOnly("WindowLayout sets the process DPI awareness through user32 when first used");
        var area = new Rect(0, 0, 2560, 1392);
        var frame = new Rect(-3, -26, 3, 3);
        foreach (int n in Enumerable.Range(2, 8))
        {
            var windows = Enumerable.Range(0, n).Select(i => WindowLayout.TiledClient(area, i, n, frame, null))
                .Select(c => new Rect(c.Left + frame.Left, c.Top + frame.Top, c.Right + frame.Right, c.Bottom + frame.Bottom)).ToList();
            string layout = string.Join(" ", windows);
            Expect(windows.All(w => w.Left >= area.Left && w.Top >= area.Top && w.Right <= area.Right && w.Bottom <= area.Bottom), $"{n} windows inside the work area: {layout}");
            Expect(!windows.SelectMany((a, i) => windows.Skip(i + 1).Where(b => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom)).Any(), $"{n} windows overlap: {layout}");
        }

        ExpectText(string.Join(" ", Enumerable.Range(0, 3).Select(i => WindowLayout.TiledClient(area, i, 3, frame, null))), "1185x666 at (47,26) 1185x666 at (1327,26) 1185x666 at (47,722)");
        ExpectText(WindowLayout.TiledClient(area, 1, 3, frame, (960, 540)).ToString(), "960x540 at (1440,89)");
        ExpectText(WindowLayout.TiledClient(area, 1, 3, frame, (1280, 720)).ToString(), "1280x720 at (1283,26)");
        Expect(WindowLayout.TileFits(area, 3, frame, (960, 540)), "three 960x540 windows fit a 2x2 grid");
        Expect(!WindowLayout.TileFits(area, 3, frame, (1280, 720)), "three 1280x720 windows and their borders overlap in a 2x2 grid");
        Expect(!WindowLayout.TileFits(new Rect(0, 0, 2560, 1440), 4, frame, (1280, 720)), "four 1280x720 windows fill a 2560x1440 monitor, with no room for their borders");
    }

    static void GridCells()
    {
        WindowsOnly("WindowLayout sets the process DPI awareness through user32 when first used");
        ExpectText(string.Join(" ", Enumerable.Range(2, 8).Select(WindowLayout.Grid)), "(2, 1) (2, 2) (2, 2) (3, 2) (3, 2) (3, 3) (3, 3) (3, 3)");

        // A monitor left of the primary has negative coordinates, and its work area stops above a 40 px taskbar.
        var area = new Rect(-1920, 0, 0, 1040);
        ExpectText(WindowLayout.TiledClient(area, 0, 1, default, null).ToString(), "1848x1039 at (-1884,0)");
        foreach (int n in Enumerable.Range(2, 8))
        {
            var cells = Enumerable.Range(0, n).Select(i => WindowLayout.TiledClient(area, i, n, default, null)).ToList();
            string layout = string.Join(" ", cells.Select(c => $"{c.Left},{c.Top} {c.Width}x{c.Height}"));
            Expect(cells.All(c => c.Width > 0 && c.Left >= area.Left && c.Top >= area.Top && c.Right <= area.Right && c.Bottom <= area.Bottom), $"{n} cells inside the work area: {layout}");
            Expect(!cells.SelectMany((a, i) => cells.Skip(i + 1).Where(b => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom)).Any(), $"{n} cells overlap: {layout}");
        }
    }
}
