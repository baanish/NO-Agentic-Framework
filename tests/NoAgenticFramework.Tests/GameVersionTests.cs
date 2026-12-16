using NoAgenticFramework.Runner;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

internal static class GameVersionTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("game-version reads Application.version as the only 0.x.y text in globalgamemanagers, past Unity's version and the platform bundle versions, and the main menu's label past the changelog's", ReadsInstalled),
        ("game-version refuses a game whose Application.version lags its main menu label, naming both", RefusesLagging),
        ("game-version refuses a globalgamemanagers holding two game versions instead of picking one", RefusesTwo),
        ("a mod whose README text and heading, INSTALL table and NOMNOM entry (split across lines) name an older game fails the check, each label named", StaleModFails),
        ("a mod whose labels name the installed game passes, past a label wrapped onto the next line, a heading before a version paragraph, a template placeholder, a future version, a previousGameVersion key, Unity's Library and a logs folder", CurrentModPasses),
        ("a mod folder with no game version label is not a pass", NoLabelIsNoPass),
    };

    static string Dir(string name) => Fixture(Path.Combine("game_version", name));

    static void ReadsInstalled() => ExpectText(GameVersion.Read(Dir("game")), "0.34.6");

    static string Refusal(string game)
    {
        try
        {
            return $"read {GameVersion.Read(Dir(game))}";
        }
        catch (IOException e)
        {
            return e.Message;
        }
    }

    static void RefusesTwo() => ExpectText(Refusal("two_versions"),
        $"expected one game version in {Path.Combine(Dir("two_versions"), "NuclearOption_Data", "globalgamemanagers")}, found 0.34.6, 0.34.2");

    static void RefusesLagging() => ExpectText(Refusal("lagging"),
        "the installed game disagrees with itself: Application.version is 0.34.1 (globalgamemanagers) but the main menu shows 0.34.2 (level0); "
        + "find which one players and the mod catalog compare before a release names either");

    static (int Exit, string Output) Check(string mod)
    {
        var output = new StringWriter { NewLine = "\n" };
        int exit = GameVersion.Check("0.34.6", [Dir(mod)], output);
        return (exit, output.ToString());
    }

    static void StaleModFails()
    {
        var (exit, output) = Check("mod_stale");
        string mod = Dir("mod_stale");
        ExpectText(output, $"""
            MISMATCH {Path.Combine(mod, "NOMNOM-MANIFEST.json")}:6 declares 0.34.2
            MISMATCH {Path.Combine(mod, "README.md")}:3 declares 0.34.2
            MISMATCH {Path.Combine(mod, "README.md")}:5 declares 0.34.2
            MISMATCH {Path.Combine(mod, "docs", "INSTALL.md")}:3 declares 0.34.2
            MISMATCH {Path.Combine(mod, "docs", "INSTALL.md")}:7 declares 0.34.2
            game 0.34.6: 5 of 5 labels declare another game version; set them to 0.34.6 from no-agentic game-version, never by hand

            """.Replace("\r\n", "\n"));
        Expect(exit == 1, $"exit {exit}, expected 1");
    }

    static void CurrentModPasses()
    {
        var (exit, output) = Check("mod_current");
        string mod = Dir("mod_current");
        ExpectText(output, $"""
            ok       {Path.Combine(mod, "README.md")}:3 declares 0.34.6
            ok       {Path.Combine(mod, "modinfo.json")}:5 declares 0.34.6
            ok       {Path.Combine(mod, "docs", "INSTALL.md")}:3 declares 0.34.6
            game 0.34.6: all 3 labels match

            """.Replace("\r\n", "\n"));
        Expect(exit == 0, $"exit {exit}, expected 0");
    }

    static void NoLabelIsNoPass()
    {
        var (exit, output) = Check("mod_unlabelled");
        ExpectText(output, $"no game version label in {Dir("mod_unlabelled")}: nothing was checked\n");
        Expect(exit == 2, $"exit {exit}, expected 2");
    }
}
