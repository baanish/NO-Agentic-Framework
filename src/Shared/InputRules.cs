using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NoAgenticFramework.Shared;

/// <summary>
/// The pure rules of <c>input</c>, the virtual keyboard and mouse under UnityEngine.Input. One action a step: <c>key=&lt;combo&gt;</c>
/// or <c>button=left|right|middle</c> with <c>press=down|up|tap</c>, a tap lasting <c>frames=</c> or <c>seconds=</c>, and a frames= tap
/// repeated <c>taps=</c> times with <c>gap=</c> frames up between;
/// <c>pointer=&lt;at&gt;|off</c>; <c>drag=&lt;at&gt; from=&lt;at&gt;</c> with an optional <c>button</c> and <c>frames=</c> or
/// <c>seconds=</c>; <c>scroll=&lt;notches&gt;</c>; <c>text=&lt;characters&gt;</c>. A place is <c>&lt;x&gt;,&lt;y&gt;</c> in screen pixels
/// from the bottom left or a UI graphic's name, as act click takes. For a named graphic, <c>anchor=&lt;x&gt;,&lt;y&gt;</c> aims the
/// pointer or the drag's end at fractions of its rect; <c>from_anchor=&lt;x&gt;,&lt;y&gt;</c> aims the drag's start.
/// The plugin applies it in game and lint before launch.
/// </summary>
public static class InputRules
{
    /// <summary>The actions, one of which an input step takes; button is drag's own argument when a drag is given.</summary>
    public static readonly string[] Actions =
    {
        CommandArgs.Key, CommandArgs.Button, CommandArgs.Pointer, CommandArgs.Drag, CommandArgs.Scroll, CommandArgs.Text,
    };

    public static readonly string[] Args = Actions.Concat(new[] { CommandArgs.Press, CommandArgs.From, CommandArgs.Frames, CommandArgs.Seconds,
        CommandArgs.Anchor, CommandArgs.FromAnchor, CommandArgs.Taps, CommandArgs.Gap, CommandArgs.Field }).ToArray();

    /// <summary>The mouse buttons by name, in Unity's order: Mouse0 is left.</summary>
    public static readonly string[] Buttons = { "left", "right", "middle" };

    public static readonly string[] Presses = { CommandArgs.Down, CommandArgs.Up, CommandArgs.Tap };

    /// <summary>Short names a combo may use for a Unity KeyCode: the left modifier, an arrow by its direction, and a bare digit for the number row.</summary>
    static readonly Dictionary<string, string> Aliases = new(System.StringComparer.OrdinalIgnoreCase)
    {
        ["Shift"] = "LeftShift", ["Ctrl"] = "LeftControl", ["Control"] = "LeftControl", ["Alt"] = "LeftAlt",
        ["Up"] = "UpArrow", ["Down"] = "DownArrow", ["Left"] = "LeftArrow", ["Right"] = "RightArrow",
    };

    /// <summary>A combo's Unity KeyCode names in press order, such as Shift+1 as LeftShift, Alpha1.</summary>
    public static string[] KeyNames(string combo) => combo.Split('+')
        .Select(k => Aliases.TryGetValue(k, out var name) ? name : k.Length == 1 && char.IsDigit(k[0]) ? "Alpha" + k : k).ToArray();

    /// <summary>
    /// The KeyCode name of a key as Input.GetKey(string) names it: Unity's lower-case name with the spaces out and ctrl and cmd
    /// spelled whole, an arrow by its direction, a bare digit as the number row and a bracketed one as the keypad, so "left shift"
    /// is LeftShift, "up" UpArrow, "1" Alpha1 and "[1]" Keypad1.
    /// </summary>
    public static string KeyCodeName(string unityName)
    {
        string name = unityName.Replace(" ", "").Replace("ctrl", "control").Replace("cmd", "command");
        return name.Length == 1 && char.IsDigit(name[0]) ? "Alpha" + name
            : name.Length == 3 && name[0] == '[' && name[2] == ']' && char.IsDigit(name[1]) ? "Keypad" + name[1]
            : name is "up" or "down" or "left" or "right" ? name + "arrow"
            : name;
    }

    /// <summary>The prefix of a place that is a unit's icon on the full map: <c>unit:own</c> or <c>unit:&lt;UniqueName&gt;</c>.</summary>
    public const string UnitPlace = "unit:";

    /// <summary>The unit a place names by its map icon, or null when the place is not <see cref="UnitPlace"/>.</summary>
    public static string? MapIconUnit(string at) => at.StartsWith(UnitPlace, System.StringComparison.Ordinal) ? at.Substring(UnitPlace.Length) : null;

    /// <summary>
    /// Whether a UI name names a graphic: a name without a slash is its GameObject's name, and one with a slash (Parent/Name)
    /// is the end of its path in whole names, as call ui prints it, to pick one of several graphics that share a name.
    /// </summary>
    public static bool NamesGraphic(string at, string name, System.Func<string> path) =>
        at.IndexOf('/') < 0 ? name == at : path() is var p && (p == at || p.EndsWith("/" + at, System.StringComparison.Ordinal));

    /// <summary>
    /// Of the graphics a UI name names, those whose whole path it is when any is, so a full path as call ui prints it picks its
    /// own graphic over deeper ones whose path ends the same way; a name without a slash keeps them all.
    /// </summary>
    public static List<T> WholePathFirst<T>(string at, List<T> named, System.Func<T, string> path)
    {
        var whole = at.IndexOf('/') < 0 ? new List<T>() : named.Where(g => path(g) == at).ToList();
        return whole.Count > 0 ? whole : named;
    }

    /// <summary>
    /// A UI name split from the count that picks one of the graphics it names: <c>&lt;name&gt;[&lt;n&gt;]</c> is the nth, from 1, of
    /// those active graphics in hierarchy order, for several whose whole paths are the same, such as a row of buttons a mod makes
    /// in one loop. A name followed by [ and a whole number ] is always read this way; without it Nth is null.
    /// </summary>
    public static (string Name, int? Nth) NthGraphic(string at)
    {
        int open = at.LastIndexOf('[');
        string digits = open > 0 && at[at.Length - 1] == ']' ? at.Substring(open + 1, at.Length - open - 2) : "";
        return digits.Length > 0 && digits.All(c => c is >= '0' and <= '9')
            ? (at.Substring(0, open), int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : int.MaxValue) : (at, null);
    }

    /// <summary>Why a UI name's count picks no graphic, or null.</summary>
    public static string? NthError(string at) => MapIconUnit(at) is null && NthGraphic(at).Nth == 0 ? $"{at}: [<n>] counts the graphics of that name from 1" : null;

    /// <summary>
    /// Graphics in hierarchy order, as Unity's Hierarchy window lists them, given each one's place there: its scene's index, then
    /// its sibling indices from the scene root down, so a parent comes before its children and siblings keep their order.
    /// </summary>
    public static List<T> InHierarchyOrder<T>(IEnumerable<T> graphics, System.Func<T, IReadOnlyList<int>> siblings)
    {
        var ordered = graphics.ToList();
        ordered.Sort((a, b) =>
        {
            IReadOnlyList<int> x = siblings(a), y = siblings(b);
            for (int i = 0; i < x.Count && i < y.Count; i++)
            {
                if (x[i] != y[i])
                {
                    return x[i].CompareTo(y[i]);
                }
            }

            return x.Count.CompareTo(y.Count);
        });
        return ordered;
    }

    /// <summary>
    /// The frame a pointer move or pointer=off sent on <paramref name="frame"/> takes effect, given each mouse button's up frame
    /// (int.MaxValue while held with no up due): the frame after the last up still to come, so the button lets go where it was
    /// pressed, with the virtual mouse still there, and the UI sends its click; else the next frame.
    /// </summary>
    public static int PointerFrame(int frame, IEnumerable<int> mouseUps) =>
        mouseUps.Where(up => up != int.MaxValue && up > frame).Select(up => up + 1).DefaultIfEmpty(frame + 1).Max();

    /// <summary>
    /// Whether a scroll reaches Zoom View, the game's wheel action: only while one of the player's Rewired Mouse maps is on and
    /// binds it, as a person's wheel does. The game's chat box switches every Mouse map off while it is open
    /// (ChatBox.OnEnable), and a mod that takes the wheel for its own UI does the same.
    /// </summary>
    public static bool WheelZoomsView(IEnumerable<(bool Enabled, bool BindsZoomView)> mouseMaps) => mouseMaps.Any(m => m.Enabled && m.BindsZoomView);

    /// <summary>A place as screen pixels, or null for a UI graphic's name.</summary>
    public static (float X, float Y)? Pixels(string at)
    {
        var xy = at.Split(',');
        return xy.Length == 2 && float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
            && float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ? (x, y) : null;
    }

    public static (float X, float Y)? AnchorFractions(string anchor) =>
        Pixels(anchor) is { } xy && xy.X is >= 0 and <= 1 && xy.Y is >= 0 and <= 1 ? xy : null;

    public static string? ArgsError(IReadOnlyDictionary<string, string> args)
    {
        bool drag = args.ContainsKey(CommandArgs.Drag);
        var given = Actions.Where(a => args.ContainsKey(a) && !(drag && a == CommandArgs.Button)).ToList();
        if (given.Count != 1)
        {
            return $"input takes exactly one of {string.Join(", ", Actions)}";
        }

        string action = given[0];
        bool pressed = action is CommandArgs.Key or CommandArgs.Button;
        args.TryGetValue(CommandArgs.Press, out var press);
        bool timed = drag || press == CommandArgs.Tap;
        var allowed = new List<string> { action };
        if (action == CommandArgs.Text)
        {
            allowed.Add(CommandArgs.Field);
        }

        if (pressed)
        {
            allowed.Add(CommandArgs.Press);
        }

        if (drag)
        {
            allowed.AddRange(new[] { CommandArgs.From, CommandArgs.Button, CommandArgs.FromAnchor });
        }

        if (drag || action == CommandArgs.Pointer)
        {
            allowed.Add(CommandArgs.Anchor);
        }

        if (timed)
        {
            allowed.AddRange(new[] { CommandArgs.Frames, CommandArgs.Seconds });
        }

        if (pressed && press == CommandArgs.Tap)
        {
            allowed.AddRange(new[] { CommandArgs.Taps, CommandArgs.Gap });
        }

        if (args.Keys.FirstOrDefault(k => !allowed.Contains(k)) is { } extra)
        {
            return $"{action} does not take {extra}";
        }

        string value = args[action];
        if (pressed && !Presses.Contains(press))
        {
            return $"{action} takes press={string.Join("|", Presses)}";
        }

        if (action == CommandArgs.Key && KeyNames(value).Any(k => k.Length == 0))
        {
            return $"key={value}: Unity KeyCode names joined by +, such as Shift+1 or LeftControl+S";
        }

        if (args.TryGetValue(CommandArgs.Button, out var button) && !Buttons.Contains(button))
        {
            return $"button={button}: {string.Join("|", Buttons)}";
        }

        if (action == CommandArgs.Pointer && value.Length == 0 || drag && (value.Length == 0 || !args.TryGetValue(CommandArgs.From, out var from) || from.Length == 0))
        {
            return drag ? "drag=<x>,<y>|unit:<name>|<UI name> takes from=<x>,<y>|unit:<name>|<UI name>" : "pointer=<x>,<y>|unit:<name>|<UI name>|off";
        }

        if ((action == CommandArgs.Pointer || drag) && new[] { value, args.TryGetValue(CommandArgs.From, out var on) ? on : "" }.FirstOrDefault(at => MapIconUnit(at) == "") is { } noUnit)
        {
            return $"{noUnit} names no unit: unit:<UniqueName> or unit:own";
        }

        if ((action == CommandArgs.Pointer || drag) && new[] { value, args.TryGetValue(CommandArgs.From, out var start) ? start : "" }.FirstOrDefault(at => at.Contains(',') && Pixels(at) is null) is { } bad)
        {
            return $"{bad}: <x>,<y> in screen pixels, or a UI graphic's name";
        }

        if ((action == CommandArgs.Pointer || drag) && new[] { value, args.TryGetValue(CommandArgs.From, out var named) ? named : "" }.Select(NthError).FirstOrDefault(e => e is not null) is { } uncounted)
        {
            return uncounted;
        }

        foreach (var (modifier, endpoint) in new[] { (CommandArgs.Anchor, action), (CommandArgs.FromAnchor, CommandArgs.From) })
        {
            if (!args.TryGetValue(modifier, out var anchor))
            {
                continue;
            }

            string at = args[endpoint];
            if (Pixels(at) is not null || MapIconUnit(at) is not null || endpoint == CommandArgs.Pointer && at == CommandArgs.ModeOff)
            {
                return $"{modifier} needs {endpoint} to name a UI graphic";
            }

            if (AnchorFractions(anchor) is null)
            {
                return $"{modifier}={anchor}: two fractions from 0 to 1, as x,y";
            }
        }

        if (action == CommandArgs.Scroll && !(double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double notches) && notches != 0 && !double.IsInfinity(notches)))
        {
            return $"scroll={value}: a number of notches other than 0, up positive";
        }

        if (action == CommandArgs.Text && value.Length == 0)
        {
            return "text= takes the characters to type";
        }

        if (args.TryGetValue(CommandArgs.Field, out var field) && string.IsNullOrWhiteSpace(field))
        {
            return "field= takes the selected input field's name";
        }

        if (!timed)
        {
            return null;
        }

        bool frames = args.TryGetValue(CommandArgs.Frames, out var f), seconds = args.TryGetValue(CommandArgs.Seconds, out var s);
        bool taps = args.TryGetValue(CommandArgs.Taps, out var n), gap = args.TryGetValue(CommandArgs.Gap, out var g);
        return frames == seconds ? $"{(drag ? CommandArgs.Drag : "press=tap")} takes one of frames=<count> or seconds=<sim seconds>"
            : frames && !(int.TryParse(f, NumberStyles.None, CultureInfo.InvariantCulture, out int count) && count > 0) ? $"frames={f}: a whole number of frames above 0"
            : seconds && !(double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double span) && span > 0 && !double.IsInfinity(span)) ? $"seconds={s}: sim seconds above 0"
            : taps != gap ? "taps=<count> and gap=<frames> go together"
            : taps && seconds ? "taps= times each tap in frames=, not seconds="
            : taps && !(int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out int tapCount) && tapCount > 1) ? $"taps={n}: a whole number of taps above 1"
            : gap && !(int.TryParse(g, NumberStyles.None, CultureInfo.InvariantCulture, out int upFrames) && upFrames > 1) ? $"gap={g}: a whole number of frames above 1 that each key stays up between taps"
            : null;
    }

    /// <summary>
    /// Each tap's down and up frame for <c>taps=</c> taps of <c>frames=</c> frames sent on the frame before <paramref name="next"/>:
    /// the first goes down on <paramref name="next"/>, and each later one <paramref name="gap"/> frames after the one before went up,
    /// so the key reads up for <paramref name="gap"/> frames between taps. The gap is at least 2 because the plugin sets each later
    /// tap on the frame before it goes down, which must come after the frame the last one went up.
    /// </summary>
    public static (int Down, int Up)[] TapFrames(int next, int frames, int taps, int gap) =>
        Enumerable.Range(0, taps).Select(i => next + i * (frames + gap)).Select(down => (down, down + frames)).ToArray();
}
