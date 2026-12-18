using NoAgenticFramework.Runner;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

internal static class GameVersionTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("game-version reads Application.version as the only 0.x.y text in globalgamemanagers, past Unity's version and the platform bundle versions, and the main menu's label past the changelog's", ReadsInstalled),
        ("game-version reads a two-number version as Unity 6 builds store it, length-prefixed in globalgamemanagers past a 0.x in other text, and the main menu's label from a later scene", ReadsTwoNumberVersion),
        ("game-version reads the main menu's 0.35.1 on the hotfix whose Application.version still says 0.35", ReadsHotfix),
        ("game-version reads the main menu's label when Application.version lags it by a patch level", ReadsPatchLag),
        ("plain game-version on the hotfix prints only 0.35.1 on stdout and exits 0", PrintsHotfixAlone),
        ("plain game-version on a game naming two releases prints nothing on stdout, says why on stderr and exits 2", PrintsNothingOnOtherRelease),
        ("game-version refuses a game whose Application.version names another release than its main menu label, naming both", RefusesOtherRelease),
        ("game-version refuses a globalgamemanagers holding two game versions instead of picking one", RefusesTwo),
        ("a mod whose README text and heading, INSTALL table and NOMNOM entry (split across lines) name an older game fails the check, each label named", StaleModFails),
        ("a mod whose labels name the installed game passes, past a label wrapped onto the next line, a heading before a version paragraph, a template placeholder, a future version, a previousGameVersion key, Unity's Library and a logs folder", CurrentModPasses),
        ("a mod folder with no game version label is not a pass", NoLabelIsNoPass),
        ("a mod whose labels name a two-number installed game passes, past a newer version a line expects to break it", TwoNumberLabelsPass),
        ("a gameVersion key naming a game after the installed one is a mismatch, not a version still to come", NewerKeyFails),
        ("labels naming 0.35 fail against the installed 0.35.1 hotfix", ReleaseLabelFailsOnHotfix),
    };

    static string Dir(string name) => Fixture(Path.Combine("game_version", name));

    static void ReadsInstalled() => ExpectText(GameVersion.Read(Dir("game")), "0.34.6");

    static void ReadsTwoNumberVersion() => ExpectText(GameVersion.Read(Dir("game_two_part")), "0.35");

    static void ReadsHotfix() => ExpectText(GameVersion.Read(Dir("game_hotfix")), "0.35.1");

    static void ReadsPatchLag() => ExpectText(GameVersion.Read(Dir("lagging")), "0.34.2");

    static (int Exit, string Output, string Error) Print(string game)
    {
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        int exit = Runner.Program.CheckGameVersion(["game-version", "--game-dir", Dir(game)], output, error);
        return (exit, output.ToString(), error.ToString());
    }

    static void PrintsHotfixAlone()
    {
        var (exit, output, error) = Print("game_hotfix");
        ExpectText(output, "0.35.1\n");
        ExpectText(error, "");
        Expect(exit == 0, $"exit {exit}, expected 0");
    }

    static void PrintsNothingOnOtherRelease()
    {
        var (exit, output, error) = Print("other_release");
        ExpectText(output, "");
        Expect(error.StartsWith("the installed game disagrees with itself beyond a patch level: "), error);
        Expect(exit == 2, $"exit {exit}, expected 2");
    }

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

    static void RefusesOtherRelease() => ExpectText(Refusal("other_release"),
        "the installed game disagrees with itself beyond a patch level: Application.version is 0.34.1 (globalgamemanagers) but the main menu shows 0.35 (level0); "
        + "find which one players and the mod catalog compare before a release names either");

    static (int Exit, string Output) Check(string mod, string installed = "0.34.6")
    {
        var output = new StringWriter { NewLine = "\n" };
        int exit = GameVersion.Check(installed, [Dir(mod)], output);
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

    static void TwoNumberLabelsPass()
    {
        var (exit, output) = Check("mod_two_part", "0.35");
        string mod = Dir("mod_two_part");
        ExpectText(output, $"""
            ok       {Path.Combine(mod, "README.md")}:3 declares 0.35
            ok       {Path.Combine(mod, "modinfo.json")}:3 declares 0.35
            game 0.35: all 2 labels match

            """.Replace("\r\n", "\n"));
        Expect(exit == 0, $"exit {exit}, expected 0");
    }

    static void NewerKeyFails()
    {
        var (exit, output) = Check("mod_two_part", "0.34.6");
        string mod = Dir("mod_two_part");
        ExpectText(output, $"""
            MISMATCH {Path.Combine(mod, "modinfo.json")}:3 declares 0.35
            game 0.34.6: 1 of 1 labels declare another game version; set them to 0.34.6 from no-agentic game-version, never by hand

            """.Replace("\r\n", "\n"));
        Expect(exit == 1, $"exit {exit}, expected 1");
    }

    static void ReleaseLabelFailsOnHotfix()
    {
        var (exit, output) = Check("mod_two_part", "0.35.1");
        string mod = Dir("mod_two_part");
        ExpectText(output, $"""
            MISMATCH {Path.Combine(mod, "README.md")}:3 declares 0.35
            MISMATCH {Path.Combine(mod, "modinfo.json")}:3 declares 0.35
            game 0.35.1: 2 of 2 labels declare another game version; set them to 0.35.1 from no-agentic game-version, never by hand

            """.Replace("\r\n", "\n"));
        Expect(exit == 1, $"exit {exit}, expected 1");
    }
}
