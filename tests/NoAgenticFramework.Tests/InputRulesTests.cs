using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The pure rules of input: one action a step and the arguments each takes, key combos, by-name keys and places.</summary>
internal static class InputRulesTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("input takes one action a step, each with only its own arguments: a press for a key or button, frames or seconds for a tap or drag, a start for a drag; lint names the step", Args),
        ("a place unit:<name> is that unit's icon on the full map, by UniqueName or own, and names a unit", UnitIcon),
        ("input anchors take two fractions from 0 to 1 and apply only to named UI places", Anchors),
        ("a UI name with a slash is the end of a graphic's path in whole names; one without is its GameObject name, and a whole path picks its own graphic first", GraphicPath),
        ("a UI name ending in [<n>] picks the nth graphic of that name, from 1, in hierarchy order; [0] is refused", NthGraphic),
        ("a combo names Unity KeyCodes, Shift and a bare digit as the left shift and the number row; a by-name read maps Unity's key names onto them", Keys),
        ("a pointer move or pointer=off sent while a mouse button is due to go up takes effect the frame after it goes up, so the click lands; else the next frame", PointerFrame),
        ("scheduling Enter leaves this frame's text available to a late reader", TextFrames),
        ("a scroll reaches Zoom View only while a Mouse map that binds it is on, so a mod or the chat box switching the Mouse maps off stops it", WheelZoomsView),
        ("a taps= tap repeats its frames= hold with gap= frames up between, and its last tap's up frame ends the plan", TapFrames),
    };

    static string? Error(params (string Key, string Value)[] args) => InputRules.ArgsError(args.ToDictionary(a => a.Key, a => a.Value));

    static void Anchors()
    {
        Expect(Error(("pointer", "Map/RangeRing"), ("anchor", "1,0.5")) is null, "a pointer can aim at the right edge of a named graphic");
        Expect(Error(("drag", "Map/RangeRing"), ("anchor", "0.5,1"), ("from", "Map/RangeRing"), ("from_anchor", "0,0.5"), ("frames", "10")) is null,
            "a drag can start and end at separate anchors on a named graphic");
        foreach (string bad in new[] { "", "left", "0.5", "-0.01,0.5", "0.5,1.01", "NaN,0.5", "0.5,Infinity" })
        {
            ExpectText(Error(("pointer", "Map/RangeRing"), ("anchor", bad))!, $"anchor={bad}: two fractions from 0 to 1, as x,y");
        }

        foreach (string place in new[] { "off", "200,200", "unit:own" })
        {
            ExpectText(Error(("pointer", place), ("anchor", "0,0.5"))!, "anchor needs pointer to name a UI graphic");
        }

        ExpectText(Error(("drag", "200,200"), ("anchor", "0,0.5"), ("from", "Map/RangeRing"), ("frames", "10"))!, "anchor needs drag to name a UI graphic");
        ExpectText(Error(("drag", "Map/RangeRing"), ("from", "200,200"), ("from_anchor", "0,0.5"), ("frames", "10"))!, "from_anchor needs from to name a UI graphic");
        ExpectText(Error(("pointer", "Map/RangeRing"), ("from_anchor", "0,0.5"))!, "pointer does not take from_anchor");
        ExpectText(Error(("scroll", "1"), ("anchor", "0,0.5"))!, "scroll does not take anchor");
    }

    static void Args()
    {
        Expect(Error(("key", "Shift+1"), ("press", "tap"), ("frames", "3")) is null && Error(("button", "right"), ("press", "down")) is null
            && Error(("pointer", "AgenticFixtureButton")) is null && Error(("pointer", "off")) is null && Error(("pointer", "640.5,360")) is null
            && Error(("drag", "100,100"), ("from", "AgenticFixtureButton"), ("button", "middle"), ("seconds", "0.5")) is null
            && Error(("scroll", "-2")) is null && Error(("text", "hello")) is null && Error(("text", "hello, world")) is null, "each action in a whole form");
        ExpectText(Error(("scroll", "1"), ("text", "a"))!, "input takes exactly one of key, button, pointer, drag, scroll, text");
        ExpectText(Error(("press", "down"))!, "input takes exactly one of key, button, pointer, drag, scroll, text");
        ExpectText(Error(("key", "Space"))!, "key takes press=down|up|tap");
        ExpectText(Error(("key", "Space"), ("press", "hold"))!, "key takes press=down|up|tap");
        ExpectText(Error(("key", "Space"), ("press", "down"), ("frames", "3"))!, "key does not take frames");
        ExpectText(Error(("key", "Space"), ("press", "tap"))!, "press=tap takes one of frames=<count> or seconds=<sim seconds>");
        ExpectText(Error(("key", "Space"), ("press", "tap"), ("frames", "2"), ("seconds", "1"))!, "press=tap takes one of frames=<count> or seconds=<sim seconds>");
        ExpectText(Error(("key", "Space"), ("press", "tap"), ("frames", "0"))!, "frames=0: a whole number of frames above 0");
        ExpectText(Error(("key", "Space"), ("press", "tap"), ("seconds", "-1"))!, "seconds=-1: sim seconds above 0");
        ExpectText(Error(("key", "Shift+"), ("press", "down"))!, "key=Shift+: Unity KeyCode names joined by +, such as Shift+1 or LeftControl+S");
        ExpectText(Error(("button", "back"), ("press", "down"))!, "button=back: left|right|middle");
        ExpectText(Error(("pointer", ""))!, "pointer=<x>,<y>|unit:<name>|<UI name>|off");
        ExpectText(Error(("pointer", "10,ten"))!, "10,ten: <x>,<y> in screen pixels, or a UI graphic's name");
        ExpectText(Error(("drag", "100,100"), ("frames", "5"))!, "drag=<x>,<y>|unit:<name>|<UI name> takes from=<x>,<y>|unit:<name>|<UI name>");
        ExpectText(Error(("drag", "100,100"), ("from", "1,2,3"), ("frames", "5"))!, "1,2,3: <x>,<y> in screen pixels, or a UI graphic's name");
        ExpectText(Error(("drag", "100,100"), ("from", "AgenticFixtureButton"))!, "drag takes one of frames=<count> or seconds=<sim seconds>");
        ExpectText(Error(("pointer", "1,1"), ("press", "down"))!, "pointer does not take press");
        ExpectText(Error(("scroll", "0"))!, "scroll=0: a number of notches other than 0, up positive");
        ExpectText(Error(("text", ""))!, "text= takes the characters to type");
        Expect(Error(("text", "Falcon"), ("field", "Search")) is null, "type into the selected search field");
        ExpectText(Error(("text", "Falcon"), ("field", " "))!, "field= takes the selected input field's name");
        ExpectText(Error(("scroll", "1"), ("field", "Search"))!, "scroll does not take field");
        Expect(Error(("key", "Space"), ("press", "tap"), ("frames", "2"), ("taps", "2"), ("gap", "3")) is null, "a double tap in one step");
        ExpectText(Error(("key", "Space"), ("press", "tap"), ("frames", "2"), ("taps", "2"))!, "taps=<count> and gap=<frames> go together");
        ExpectText(Error(("key", "Space"), ("press", "tap"), ("seconds", "0.1"), ("taps", "2"), ("gap", "3"))!, "taps= times each tap in frames=, not seconds=");
        ExpectText(Error(("key", "Space"), ("press", "tap"), ("frames", "2"), ("taps", "1"), ("gap", "3"))!, "taps=1: a whole number of taps above 1");
        ExpectText(Error(("key", "Space"), ("press", "tap"), ("frames", "2"), ("taps", "2"), ("gap", "1"))!, "gap=1: a whole number of frames above 1 that each key stays up between taps");
        ExpectText(Error(("key", "Space"), ("press", "down"), ("taps", "2"), ("gap", "3"))!, "key does not take taps");
        ExpectText(Error(("drag", "100,100"), ("from", "200,200"), ("frames", "5"), ("taps", "2"), ("gap", "3"))!, "drag does not take taps");

        ScenarioFileTests.Parse("{ \"input\": { \"drag\": \"100,100\", \"from\": \"AgenticFixtureButton\", \"frames\": 10 } }, " + ScenarioFileTests.Check);
        ExpectText(ScenarioFileTests.Errors("{ \"input\": { \"key\": \"Space\" } }, " + ScenarioFileTests.Check)[0], "steps[0].input: key takes press=down|up|tap");
    }

    static void PointerFrame()
    {
        Expect(InputRules.PointerFrame(100, new[] { 104 }) == 105, "a frames=3 tap sent on frame 100 goes up on 104, so the pointer waits for 105");
        Expect(InputRules.PointerFrame(100, new[] { 104, 102 }) == 105, "the last of two buttons due to go up");
        Expect(InputRules.PointerFrame(100, new int[0]) == 101, "no mouse button: the next frame");
        Expect(InputRules.PointerFrame(100, new[] { 90, 100 }) == 101, "a button already up by this frame is not waited for");
        Expect(InputRules.PointerFrame(100, new[] { int.MaxValue }) == 101, "a button held with no up due is not waited for");
    }

    static void TextFrames()
    {
        var typed = new TypedText();
        typed.Schedule(101, "Hold east");
        typed.Schedule(102, "\r");
        Expect(typed.At(101) == "Hold east", "LateUpdate still sees the note after Enter was scheduled");
        Expect(typed.At(102) == "\r", "Enter arrives on its own frame");
        Expect(typed.At(103) is null, "no virtual text on the following frame");

        typed.Schedule(104, "Hold");
        typed.Schedule(104, " east\n");
        Expect(typed.At(104) == "Hold east\n", "commands for the same frame type in order");
    }

    static void TapFrames()
    {
        var taps = InputRules.TapFrames(101, 2, 3, 3);
        ExpectText(string.Join(" ", taps.Select(t => $"{t.Down}-{t.Up}")), "101-103 106-108 111-113");
        Expect(InputRules.TapFrames(101, 2, 2, 2) is [(101, 103), (105, 107)], "the shortest gap: up on 103 and 104, down again on 105");
    }

    static void WheelZoomsView()
    {
        Expect(InputRules.WheelZoomsView(new[] { (true, false), (true, true) }), "an enabled Mouse map binds Zoom View");
        Expect(!InputRules.WheelZoomsView(new[] { (false, true), (false, false) }), "every Mouse map switched off, as a mod or the chat box does");
        Expect(!InputRules.WheelZoomsView(new[] { (false, true), (true, false) }), "the map that binds Zoom View is off while another is on");
        Expect(!InputRules.WheelZoomsView(new (bool, bool)[0]), "the player has no Mouse map");
    }

    static void UnitIcon()
    {
        Expect(InputRules.MapIconUnit("unit:own") == "own" && InputRules.MapIconUnit("unit:Truck 2") == "Truck 2", "unit: takes the rest as the unit's name");
        Expect(InputRules.MapIconUnit("own") is null && InputRules.MapIconUnit("640,360") is null && InputRules.MapIconUnit("Unit:own") is null, "a place without the unit: prefix is pixels or a UI name");
        Expect(Error(("pointer", "unit:own")) is null && Error(("pointer", "unit:Truck 2")) is null
            && Error(("drag", "unit:V1"), ("from", "unit:own"), ("frames", "10")) is null, "unit icons are places for pointer and drag");
        ExpectText(Error(("pointer", "unit:"))!, "unit: names no unit: unit:<UniqueName> or unit:own");
        ExpectText(Error(("drag", "100,100"), ("from", "unit:"), ("frames", "5"))!, "unit: names no unit: unit:<UniqueName> or unit:own");
    }

    static void GraphicPath()
    {
        const string Path = "AgenticFixtureTwinCanvas/AgenticFixtureButton";
        bool Names(string at) => InputRules.NamesGraphic(at, "AgenticFixtureButton", () => Path);
        Expect(Names("AgenticFixtureButton") && Names("AgenticFixtureTwinCanvas/AgenticFixtureButton"), "the name, and its parent and name");
        Expect(!Names("AgenticFixtureButtonCanvas/AgenticFixtureButton") && !Names("Canvas/AgenticFixtureButton"), "another parent, or part of one, names another graphic");
        Expect(!InputRules.NamesGraphic("AgenticFixtureButton", "Other", () => "AgenticFixtureButton/Other"), "a name without a slash is never read as a path");
        var paths = new List<string> { "GameUI/Canvas/Panel/Button", "Canvas/Panel/Button", "Button" };
        string Kept(string at) => string.Join(" ", InputRules.WholePathFirst(at, paths, p => p));
        ExpectText(Kept("Canvas/Panel/Button"), "Canvas/Panel/Button");
        ExpectText(Kept("Panel/Button"), "GameUI/Canvas/Panel/Button Canvas/Panel/Button Button");
        ExpectText(Kept("Button"), "GameUI/Canvas/Panel/Button Canvas/Panel/Button Button");
    }

    static void NthGraphic()
    {
        Expect(InputRules.NthGraphic("Option[2]") == ("Option", 2) && InputRules.NthGraphic("Strip/Option[12]") == ("Strip/Option", 12), "a count after a name or a path");
        Expect(InputRules.NthGraphic("Option[99999999999]") == ("Option", int.MaxValue), "a count past int range stays a count, which no row of graphics reaches");
        foreach (string plain in new[] { "Option", "Option[]", "Option[x]", "Option[-1]", "Option[2]x", "[2]", "Option(2)" })
        {
            Expect(InputRules.NthGraphic(plain) == (plain, null), $"{plain} carries no count");
        }

        ExpectText(Error(("pointer", "Option[0]"))!, "Option[0]: [<n>] counts the graphics of that name from 1");
        ExpectText(Error(("drag", "Option[1]"), ("from", "Strip/Option[0]"), ("frames", "5"))!, "Strip/Option[0]: [<n>] counts the graphics of that name from 1");
        Expect(Error(("pointer", "unit:Truck[0]")) is null, "a unit place takes no count");
        Expect(Error(("pointer", "Option[3]")) is null && Error(("drag", "Option[1]"), ("from", "Option[2]"), ("frames", "5")) is null, "a counted name is a place");

        var tree = new Dictionary<string, int[]>
        {
            ["Canvas"] = new[] { 1 }, ["Strip/Option c"] = new[] { 1, 0, 2 }, ["Strip/Option a"] = new[] { 1, 0, 0 },
            ["Strip/Option b"] = new[] { 1, 0, 1 }, ["Strip"] = new[] { 1, 0 }, ["Strip/Option a/Label"] = new[] { 1, 0, 0, 0 },
            ["Earlier root"] = new[] { 0, 5 }, ["Strip/Option k"] = new[] { 1, 0, 10 },
        };
        ExpectText(string.Join(", ", InputRules.InHierarchyOrder(tree.Keys, k => tree[k])),
            "Earlier root, Canvas, Strip, Strip/Option a, Strip/Option a/Label, Strip/Option b, Strip/Option c, Strip/Option k");
    }

    static void Keys()
    {
        ExpectText(string.Join(" ", InputRules.KeyNames("Shift+1")), "LeftShift Alpha1");
        ExpectText(string.Join(" ", InputRules.KeyNames("ctrl+Alt+F5")), "LeftControl LeftAlt F5");
        ExpectText(string.Join(" ", InputRules.KeyNames("Shift+up")), "LeftShift UpArrow");
        ExpectText(string.Join(" ", new[] { "left shift", "right ctrl", "left cmd", "1", "[7]", "up", "page down", "f5" }.Select(InputRules.KeyCodeName)),
            "leftshift rightcontrol leftcommand Alpha1 Keypad7 uparrow pagedown f5");
    }
}
