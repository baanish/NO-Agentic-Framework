using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.Win32;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The profile tiers built from a fake install: what mirror copies and swaps, what it leaves out, and where output goes.</summary>
internal static class ProfileTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("artifact SHA-256 pins exact bytes and leaves unversioned content unknown", ArtifactBytes),
        ("artifact manifest records placed builds, content and nested mirrored DLLs before sources change", ArtifactCopies),
        ("live artifact manifest survives restore and clean has no mirrored inventory", ArtifactLive),
        ("artifact identities survive serialization and appear in story and digest without expanding the mirrored stack", ArtifactReports),
        ("the manifest records the commit the runner was built from in run.json and on the story's Runner line, and a manifest saved without it reads unknown", ArtifactRunnerCommit),
        ("collect keeps each peer's log and removes its entire profile, also on retry and without a log", CollectProfiles),
        ("collect leaves a profile intact when its log cannot be copied", CollectLockedLog),
        ("mirror copies the enabled stack and configs, swaps each build in by GUID, and never touches the install", MirrorSwapsBuilds),
        ("clean holds only the framework and the builds, each in a folder named after its plugin DLL, with the output path still redirected", CleanIsBare),
        ("a build shadowed by a loaded copy with the same GUID names both paths", ShadowedBuildNamesBothPaths),
        ("a DLL path names its build folder only if that DLL exists beside the other DLLs", BuildDllEntry),
        ("cfg sets a key as BepInEx reads it: every line it reads as the key, through duplicate keys and a stray section line", CfgLastWins),
        ("installed:<id> looks in plugins before disabledPlugins, by meta.json id where there is one; a wrong id lists the ids there are", InstalledEntries),
        ("a content entry reads its file, host and keys, and live refuses a build folder, a content file and a disabled folder", ContentAndLiveEntries),
        ("an installed folder holding no plugin, a clean run's unlisted content host, are refused; live takes an installed content file in place", AddonEntries),
        ("mirror leaves out the installed copy of a content entry's addon, at any version", MirrorLeavesOutInstalledAddon),
        ("lint, a group's peers and smoke refuse a build or installed folder that carries its own copy of the framework, naming the file and the fix", FrameworkCopyRefused),
        ("mirror keeps an installed mod that carries a copy of the framework and leaves out only the copy; a folder with nothing but the framework is left out whole", MirrorLeavesOutFrameworkCopies),
        ("lint refuses a bundle supplied by both a build folder and a content entry, or two content files", DuplicateContent),
        ("live snapshots the install before writing, and its restore puts back every file the run changed and deletes what it created", LiveRestoresTheInstall),
        ("a lost snapshot of a mod-written file prevents a verified live restore", LostSnapshot),
        ("a live run whose restore records are lost ends INCONCLUSIVE naming what to check, or keeps its failure with a note, and closes its session", LostRestoreRecords),
        ("the end or recovery of a live launch session is not whole when it lost its run folder or a snapshotted file, but for the log after hand play", EndAfterLostSnapshot),
        ("a live run whose snapshot folder is lost ends INCONCLUSIVE and closes its session, deleting only the framework's DLL", LostSnapshotFolder),
        ("a launched live session that lost both restore lists, or its run folder and the framework's, ends naming what to check in the install", LostEveryRestoreRecord),
        ("live refuses a framework folder it did not make and an install whose BepInEx never ran, and a restore with no live.json changes nothing and names the folder", LiveTouchesOnlyItsOwn),
        ("a restore after hand play leaves that play's LogOutput.log, whether or not the install had one before the run", LiveLeavesAHandPlayLog),
        ("a live restore never deletes a config the install had, even when its snapshot copy is lost, and still deletes one the run created", LostSnapshotKeepsConfigs),
        ("a live run keeps and judges only its own session of an install log BepInEx appended to under AppendLog, and the whole of one it started fresh", LiveRunLogIsThisSessions),
        ("a Build.ps1 -Install waiter is a command line holding both, in any case", InstallWaiter),
        ("live preflight reports only the install waiter's PID", PrivateWaiter),
        ("the PlayerPrefs snapshot round-trips through reg import every value after a name past 255 characters", PrefsSnapshotKeepsLongNames),
        ("a PlayerPrefs value name is the key and its hash, as the game's own window width value is named", PrefNameMatchesTheGame),
    };

    static void ArtifactBytes()
    {
        using var fake = new Fake();
        fake.Write("bytes.nobp", "abc");
        var file = ArtifactManifest.Identify(fake.P("bytes.nobp"), content: true);
        ExpectText($"{file.Sha256}|{file.Version ?? "unknown"}|{file.Plugins.Count}|{file.Path}",
            $"ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad|unknown|0|{fake.P("bytes.nobp")}");
        fake.Write(@"plugins\content only\parts\bytes.nobp", "abc");
        fake.Write(@"plugins\NoAgenticFramework\NoAgenticFramework.dll", "framework");
        var inFolder = ArtifactManifest.Capture(new ProfileContents([], ["content only"], new(), new(), []), fake.P("plugins")).Mirrored.Single().Files;
        ExpectText(string.Join(",", inFolder.Select(f => $"{Path.GetFileName(f.Path)}:{f.Sha256[..8]}:{f.Version ?? "unknown"}")), "bytes.nobp:ba7816bf:unknown");
    }

    static void ArtifactCopies()
    {
        using var fake = new Fake();
        string content = fake.P(@"armory build\baanish-armory_0.2.0.nobp"), run = fake.P("run");
        var built = Profile.Build(run, fake.Game, fake.Framework,
            [new(fake.P("build"), fake.P("build")), new("content:" + content, content, Host: Blueprinter, Keys: ["jet"])], Profile.Mirror, []);
        fake.Write(@"build\NoMissileIndicators.dll", "overwritten after copying");
        File.WriteAllText(content, "overwritten content");
        var manifest = ArtifactManifest.Capture(built, Path.Combine(Profile.BepInExDir(run), "plugins"));
        string Hash(string f) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))).ToLowerInvariant();
        var mod = manifest.Entries[0].Files.Single();
        var bundle = manifest.Entries[1].Files.Single();
        var input = manifest.Mirrored.Single(e => e.Source == "InputFramework");
        ExpectText($"{mod.Version}|{mod.Sha256 == Hash(mod.Path)}|{mod.Sha256 != Hash(fake.P(@"build\NoMissileIndicators.dll"))}|"
            + $"{bundle.Sha256 == Hash(bundle.Path)}|{bundle.Sha256 != Hash(content)}|{manifest.Framework.Sha256 == Hash(fake.Framework)}|"
            + $"{string.Join(",", input.Files.Select(f => Path.GetFileName(f.Path) + ":" + f.Version))}|"
            + $"{manifest.Mirrored.All(e => e.Source != "NoMissileIndicators")}|{manifest.Runner.Sha256 == Hash(typeof(ArtifactManifest).Assembly.Location)}",
            "0.2.0|True|True|True|True|True|InputFramework.dll:0.0.1,Newtonsoft.Json.dll:|True|True");
    }

    static void ArtifactLive()
    {
        using var fake = new Fake();
        string run = fake.P("live"), source = fake.P(@"game\BepInEx\plugins\NoMissileIndicators");
        var live = LiveInstall.Prepare(run, fake.Game, fake.Framework, [new("installed:NoMissileIndicators", source, true)], [], []);
        var manifest = ArtifactManifest.Capture(live, Path.Combine(fake.Game, "BepInEx", "plugins"));
        string saved = System.Text.Json.JsonSerializer.Serialize(manifest, Runs.Json);
        LiveInstall.Restore(run, fake.Game);
        var clean = Profile.Build(fake.P("clean"), fake.Game, fake.Framework, [], Profile.Clean, []);
        ExpectText($"{manifest.Entries.Single().Files.Single().Version}|{manifest.Entries.Single().Files.Single().Path.StartsWith(source)}|"
            + $"{!File.Exists(manifest.Framework.Path)}|{System.Text.Json.JsonSerializer.Serialize(manifest, Runs.Json) == saved}|"
            + $"{ArtifactManifest.Capture(clean, Path.Combine(Profile.BepInExDir(fake.P("clean")), "plugins")).Mirrored.Count}",
            "0.1.0|True|True|True|0");
    }

    static void ArtifactReports()
    {
        using var fake = new Fake();
        var built = Profile.Build(fake.P("run"), fake.Game, fake.Framework, Builds(fake.P("build")), Profile.Mirror, []);
        var manifest = ArtifactManifest.Capture(built, Path.Combine(Profile.BepInExDir(fake.P("run")), "plugins"));
        var restored = System.Text.Json.JsonSerializer.Deserialize<ArtifactManifest>(System.Text.Json.JsonSerializer.Serialize(manifest, Runs.Json), Runs.Json)!;
        var lines = restored.Lines().ToList();
        var summary = System.Text.Json.JsonSerializer.Deserialize<RunSummary>(System.Text.Json.JsonSerializer.Serialize(new RunSummary { Artifacts = lines }, Runs.Json), Runs.Json)!;
        string story = Story.Build(new StoryRun { Artifacts = lines }, null, [], []);
        string digest = string.Join("\n", Digest.Lines(summary, fake.P("run")));
        string block = string.Join("\n", Digest.VerdictBlock(summary, fake.P("run"), []));
        ExpectText($"{lines.Count}|{lines.All(story.Contains)}|{lines.All(digest.Contains)}|{lines.All(block.Contains)}|"
            + $"{lines.Last()}|{story.Contains(manifest.Entries[0].Files[0].Sha256)}|{story.Contains("NO_Tactitools")}",
            "4|True|True|True|Mirrored stack: 5 entries; folder names, versions and SHA-256 in run.json artifacts.|True|False");
    }

    static void ArtifactRunnerCommit()
    {
        using var fake = new Fake();
        var built = Profile.Build(fake.P("run"), fake.Game, fake.Framework, Builds(fake.P("build")), Profile.Mirror, []);
        var captured = ArtifactManifest.Capture(built, Path.Combine(Profile.BepInExDir(fake.P("run")), "plugins"));
        string informational = typeof(ArtifactManifest).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        ExpectText(captured.RunnerCommit ?? "none", informational.Split('+') is [_, var commit] ? commit : "none");

        var runner = new ArtifactFile("no-agentic.dll", "ab12", "0.2.0", []);
        var known = new ArtifactManifest(runner, runner, [], [], "2264b3799d1be251d3452453cf52d3bd64b8a3e2");
        var saved = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(known, Runs.Json))!;
        ExpectText(saved["runner_commit"]!.GetValue<string>(), "2264b3799d1be251d3452453cf52d3bd64b8a3e2");
        ExpectText(System.Text.Json.JsonSerializer.Deserialize<ArtifactManifest>(saved.ToJsonString(), Runs.Json)!.Lines().First(),
            "Runner: no-agentic.dll version 0.2.0 SHA-256 ab12, commit 2264b3799d1be251d3452453cf52d3bd64b8a3e2");
        saved.AsObject().Remove("runner_commit");
        ExpectText(System.Text.Json.JsonSerializer.Deserialize<ArtifactManifest>(saved.ToJsonString(), Runs.Json)!.Lines().First(),
            "Runner: no-agentic.dll version 0.2.0 SHA-256 ab12, commit unknown");
    }

    static void CollectProfiles()
    {
        using var fake = new Fake();
        string run = fake.P("run"), before = fake.InstallState();
        string[] folders = [run, Path.Combine(run, "peers", "host"), Path.Combine(run, "peers", "client")];
        foreach (string folder in folders)
        {
            Profile.Build(folder, fake.Game, fake.Framework, Builds(fake.P("build")), Profile.Mirror, []);
            File.Copy(Fixture("clean.LogOutput.log"), Profile.LogOutput(folder));
        }

        string noLog = Path.Combine(run, "peers", "no-log");
        Profile.Build(noLog, fake.Game, fake.Framework, [], Profile.Clean, []);
        var results = new List<StepResult>();
        RunEnding.Collect(run, results.Add);
        foreach (string folder in folders)
        {
            ExpectText(File.ReadAllText(Path.Combine(folder, Runs.LogOutput)), File.ReadAllText(Fixture("clean.LogOutput.log")));
            Expect(!Directory.Exists(Path.Combine(folder, "profile")), "the whole profile is removed");
        }

        Expect(!Directory.Exists(Path.Combine(noLog, "profile")), "a profile with no log is removed too");
        RunEnding.Collect(run, results.Add);
        Expect(results.Count == 0, "collect and retry succeeded");
        ExpectText(fake.InstallState(), before);
    }

    static void CollectLockedLog()
    {
        using var fake = new Fake();
        string run = fake.P("run");
        Profile.Build(run, fake.Game, fake.Framework, [], Profile.Clean, []);
        File.Copy(Fixture("clean.LogOutput.log"), Profile.LogOutput(run));
        var results = new List<StepResult>();
        using (var locked = new FileStream(Profile.LogOutput(run), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            RunEnding.Collect(run, results.Add);
            Expect(results.Count == 1 && results[0].Outcome == Outcome.Inconclusive, "a failed log copy is reported");
            Expect(Directory.Exists(Path.Combine(Profile.BepInExDir(run), "core")), "copy failure leaves the profile intact");
        }

        RunEnding.Collect(run, results.Add);
        Expect(!Directory.Exists(Path.Combine(run, "profile")), "retry removes the profile after keeping the log");
    }

    /// <summary>A bare peer's MasterVolume is written under this name, so it must match a value name the game itself wrote.</summary>
    static void PrefNameMatchesTheGame() =>
        ExpectText(Protocol.PrefName("Screenmanager Resolution Window Width"), "Screenmanager Resolution Window Width_h2524650974");

    /// <summary>reg export stopped at Rewired's 271-character controller map names, so the window size after them was never restored.</summary>
    static void PrefsSnapshotKeepsLongNames()
    {
        WindowsOnly("the PlayerPrefs snapshot is a registry export");
        const string key = @"Software\NoAgenticFrameworkTest";
        var dir = Directory.CreateTempSubdirectory("no-agentic-prefs-");
        string file = Path.Combine(dir.FullName, "prefs.reg");
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(key))
            {
                k.SetValue("RewiredSaveData|" + new string('x', 260), new byte[] { 0x41, 0x00 }, RegistryValueKind.Binary);
                k.SetValue("Screenmanager Resolution Window Width_h2524650974", 3840, RegistryValueKind.DWord);
                k.SetValue("path \"quoted\" \\ name", "C:\\Games", RegistryValueKind.String);
            }

            Game.ExportKey(key, file);
            Registry.CurrentUser.DeleteSubKeyTree(key);
            Expect(Game.Tool("reg.exe", new[] { "import", file }).Exit == 0, "reg import takes the snapshot");
            using var back = Registry.CurrentUser.OpenSubKey(key)!;
            ExpectText(string.Join(", ", back.GetValueNames().Select(n => $"{n.Length} {(back.GetValue(n) is byte[] b ? Convert.ToHexString(b) : back.GetValue(n))}")),
                "276 4100, 49 3840, 20 C:\\Games");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
            dir.Delete(recursive: true);
        }
    }

    static PluginEntry[] Builds(params string[] folders) => folders.Select(f => new PluginEntry(f, f)).ToArray();

    const string Blueprinter = "com.nikkorap.blueprinter";

    /// <summary>A disabled copy of NoMissileIndicators claims its id, and Blueprinter's folder name is not its id.</summary>
    static void InstalledEntries()
    {
        using var fake = new Fake();
        var found = Lint(fake, "\"installed:NoMissileIndicators\", \"installed:com.nikkorap.blueprinter\"").Plugins;
        ExpectText(string.Join(" | ", found.Select(e => $"{e.Source} {Path.GetRelativePath(fake.Game, e.Location)} {e.Installed}")),
            @"installed:NoMissileIndicators BepInEx\plugins\NoMissileIndicators True | installed:com.nikkorap.blueprinter BepInEx\disabledPlugins\Blueprinter 2.0.1 True".Replace('\\', Path.DirectorySeparatorChar));
        ExpectText(LintErrors(fake, "\"installed:Blueprinter 2.0.1\"")[0], "plugins[0]: no folder in BepInEx/plugins or disabledPlugins has the id \"Blueprinter 2.0.1\" (installed: "
            + $"InputFramework, MyMod, no-autopilot-mod, NoMissileIndicators, NO_Tactitools, aryx.f16m, {Blueprinter}, NoMissileIndicators)");
        ExpectContains(ScenarioFileTests.Refused(() => ScenarioFile.Parse(Scenario("\"installed:MyMod\"", "mirror"), Templates, "t", Templates))[0], "no Nuclear Option install was found");
    }

    static void BuildDllEntry()
    {
        using var fake = new Fake();
        string folder = fake.P("zebra").Replace('\\', '/');
        ExpectText(LintErrors(fake, $"\"{folder}/Missing.dll\"").Single(), $"plugins[0]: no file {fake.P(@"zebra\Missing.dll")} (build the mod first)");
        ExpectText(Lint(fake, $"\"{folder}/ZebraMod.dll\"").Plugins.Single().Location, fake.P("zebra"));
        string cwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(folder);
            ExpectContains(LintErrors(fake, $"\"{folder}/ZebraMod.dll\"").Single(), "move the plugin into its own subfolder");
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }
    }

    static void ContentAndLiveEntries()
    {
        using var fake = new Fake();
        string nobp = fake.P(@"armory build\baanish-armory_0.2.0.nobp").Replace('\\', '/');
        var addon = Lint(fake, $"\"content:{nobp} host={Blueprinter} keys=baanish_eyeball_xl_single,baanish_agk4_lance_4pod\"").Plugins.Single();
        ExpectText($"{addon.Location} | {addon.Host} | {string.Join(" ", addon.Keys!)}", $"{fake.P(@"armory build\baanish-armory_0.2.0.nobp")} | {Blueprinter} | baanish_eyeball_xl_single baanish_agk4_lance_4pod");
        ExpectContains(LintErrors(fake, $"\"content:{nobp} host={Blueprinter}\"")[0], "plugins[0]: a content entry is \"content:<file> host=<guid> keys=<jsonKey>[,...]\"");
        ExpectContains(LintErrors(fake, "\"nomm:MyMod\"")[0], "plugins[0]: \"nomm:MyMod\" is not a build folder, installed:<id> or content:<file>");

        Expect(Lint(fake, "\"installed:MyMod\"", Profile.Live).Tier == Profile.Live, "an enabled installed folder loads in live");
        ExpectText(string.Join(" | ", LintErrors(fake, $"\"{fake.P("build").Replace('\\', '/')}\", \"content:{nobp} host={Blueprinter} keys=k\", \"installed:{Blueprinter}\"", Profile.Live)),
            $"plugins: {fake.P("build")} can't load in live, which runs the install as it is: install it (`Build.ps1 -Install`) or use mirror"
            + $" | plugins: {fake.P(@"armory build\baanish-armory_0.2.0.nobp")} can't load in live, which runs the install as it is: name the addon's installed file under BepInEx/plugins, or use mirror"
            + $" | plugins: installed:{Blueprinter} is in disabledPlugins, which live doesn't load: enable it, or use mirror (smoke without --live)");
    }

    /// <summary>
    /// An addon folder (meta.json type addon, only a .nobp) would reach the ready gate with no plugin to find and FAIL as a
    /// broken build; in clean, a host no entry declares could never load.
    /// </summary>
    static void AddonEntries()
    {
        using var fake = new Fake();
        fake.Write(@"game\BepInEx\plugins\baanish-armory\baanish-armory_0.2.0.nobp", "installed bundle");
        fake.Write(@"game\BepInEx\plugins\baanish-armory\meta.json", "{ \"id\": \"baanish-armory\" }");
        ExpectText(LintErrors(fake, "\"installed:baanish-armory\"")[0],
            "plugins[0]: installed:baanish-armory holds no BepInEx plugin, so it is a content addon: name its file as content:<file> host=<guid> keys=<jsonKey>[,...]");

        string installed = fake.P(@"game\BepInEx\plugins\baanish-armory\baanish-armory_0.2.0.nobp").Replace('\\', '/');
        ExpectText(LintErrors(fake, $"\"content:{installed} host={Blueprinter} keys=k\"", Profile.Clean)[0],
            $"plugins: {fake.P(@"game\BepInEx\plugins\baanish-armory\baanish-armory_0.2.0.nobp")} host: no plugin in this clean run has the GUID \"{Blueprinter}\" (plugins: {Protocol.PluginGuid})");
        Expect(Lint(fake, $"\"content:{installed} host={Blueprinter} keys=k\", \"installed:{Blueprinter}\"", Profile.Clean).Plugins.Count == 2, "a listed host loads in clean");
        Expect(Lint(fake, $"\"content:{installed} host={Blueprinter} keys=k\"", Profile.Live).Plugins.Single().IsContent, "live gates an installed content file in place");
    }

    /// <summary>Blueprinter skips a bundle it finds twice at one version and keeps the newer of two, so the installed copy must not load beside the entry.</summary>
    static void MirrorLeavesOutInstalledAddon()
    {
        using var fake = new Fake();
        fake.Write(@"game\BepInEx\plugins\baanish-armory\baanish-armory_0.1.9.nobp", "installed bundle");
        string nobp = fake.P(@"armory build\baanish-armory_0.2.0.nobp"), run = fake.P("run");
        var built = Profile.Build(run, fake.Game, fake.Framework, new[] { new PluginEntry(nobp, nobp, Host: Blueprinter, Keys: new[] { "k" }) }, Profile.Mirror, []);
        var swap = built.Replaced["baanish-armory"];
        ExpectText($"{swap.By} | {swap.Guid} | {swap.InstalledVersion} | {swap.BuildVersion}", $"{nobp} |  | baanish-armory_0.1.9.nobp | baanish-armory_0.2.0.nobp");
        ExpectText(string.Join(", ", Directory.GetFileSystemEntries(Path.Combine(Profile.BepInExDir(run), "plugins"), "*.nobp", SearchOption.AllDirectories).Select(Path.GetFileName)),
            "baanish-armory_0.2.0.nobp");
    }

    static void FrameworkCopyRefused()
    {
        using var fake = new Fake();
        fake.Plugin(@"zebra\lib\NoAgenticFramework.dll", Protocol.PluginGuid, "0.6.0");
        fake.Plugin(@"game\BepInEx\plugins\MyMod\NoAgenticFramework.dll", Protocol.PluginGuid, "0.6.0");
        string zebra = fake.P("zebra").Replace('\\', '/');
        string Error(string at, string copy) => $"{at}: {fake.P(copy)} is a second copy of the framework, and the mod could talk to that idle copy with no error: "
            + "delete it, and have the mod's project reference NoAgenticFramework without copying it to the output (Private=\"false\" on the Reference)";
        string build = Error("plugins[0]", @"zebra\lib\NoAgenticFramework.dll"), installed = Error("plugins[1]", @"game\BepInEx\plugins\MyMod\NoAgenticFramework.dll");
        ExpectText(string.Join("\n", LintErrors(fake, $"\"{zebra}\", \"installed:MyMod\"")), $"{build}\n{installed}");
        ExpectText(LintErrors(fake, $"\"{zebra}/ZebraMod.dll\"", Profile.Clean).Single(), build);
        ExpectText(ScenarioFileTests.Refused(() => ScenarioFile.Smoke(zebra, Templates, fake.Game)).Single(), Error("smoke", @"zebra\lib\NoAgenticFramework.dll"));
        string peers = $"{{ \"mission\": \"group_airborne\", \"peers\": {{ \"h\": {{ \"role\": \"host\", \"mods\": \"clean\" }}, \"wing\": {{ \"role\": \"client\", \"mods\": \"clean\", \"plugins\": [\"{zebra}\"] }} }}, \"steps\": [ {{ \"check\": {{ \"path\": \"own.alive\", \"eq\": true }} }} ] }}";
        ExpectContains(string.Join("\n", ScenarioFileTests.Refused(() => ScenarioFile.Parse(peers, Templates, "t", Templates, gameDir: fake.Game))), Error("peers.wing.plugins[0]", @"zebra\lib\NoAgenticFramework.dll"));
    }

    static void MirrorLeavesOutFrameworkCopies()
    {
        using var fake = new Fake();
        fake.Plugin(@"game\BepInEx\plugins\NO_Tactitools\NOTT\NoAgenticFramework.dll", Protocol.PluginGuid, "0.5.0");
        fake.Plugin(@"game\BepInEx\plugins\NoAgenticFramework\NoAgenticFramework.dll", Protocol.PluginGuid, "0.4.0");
        fake.Write(@"game\BepInEx\plugins\NoAgenticFramework\README.md", "installed by hand");
        fake.Plugin(@"game\BepInEx\plugins\MyMod\NoAgenticFramework.dll", Protocol.PluginGuid, "0.6.0");
        File.SetAttributes(fake.P(@"game\BepInEx\plugins\NO_Tactitools\NOTT\NoAgenticFramework.dll"), FileAttributes.ReadOnly);
        string before = fake.InstallState(), run = fake.P("run");
        var built = Profile.Build(run, fake.Game, fake.Framework, Builds(fake.P("mymod")), Profile.Mirror, []);
        string plugins = Path.Combine(Profile.BepInExDir(run), "plugins");
        ExpectText(string.Join(", ", built.Replaced.Select(r => $"{r.Key} {r.Value.InstalledVersion} by {Path.GetFileName(r.Value.By)}")),
            "MyMod 1.2.0 by mymod, NoAgenticFramework 0.4.0 by the framework, NO_Tactitools/NOTT/NoAgenticFramework.dll 0.5.0 by the framework");
        Expect(File.Exists(Path.Combine(plugins, "NO_Tactitools", "NOTT", "NO_Tactitools.dll")) && built.Mirrored.Contains("NO_Tactitools"), "the mod is still mirrored");
        ExpectText(string.Join(", ", Directory.GetFiles(plugins, "NoAgenticFramework.dll", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(plugins, f).Replace('\\', '/'))),
            "NoAgenticFramework/NoAgenticFramework.dll");
        ExpectText(File.ReadAllText(Path.Combine(plugins, "NoAgenticFramework", "NoAgenticFramework.dll")), "framework");
        ExpectText(fake.InstallState(), before);
        File.SetAttributes(fake.P(@"game\BepInEx\plugins\NO_Tactitools\NOTT\NoAgenticFramework.dll"), FileAttributes.Normal);
    }

    static void DuplicateContent()
    {
        using var fake = new Fake();
        string bundle = Fixture("bundle.nobp");
        string nested = fake.P(@"build\nested\bundle.nobp");
        Directory.CreateDirectory(Path.GetDirectoryName(nested)!);
        File.Copy(bundle, nested);
        string build = fake.P("build").Replace('\\', '/');
        string content = $"content:{bundle.Replace('\\', '/')} host={Blueprinter} keys=k";
        var entries = new[] { new PluginEntry(build, fake.P("build")), new PluginEntry(content, bundle, Host: Blueprinter, Keys: new[] { "k" }) };
        ExpectContains(RefusedProfile(), "content bundle is reachable through both");
        string RefusedProfile()
        {
            try { Profile.Build(fake.P("run"), fake.Game, fake.Framework, entries, Profile.Clean, []); }
            catch (HarnessException e) { return e.Message; }
            throw new Exception("duplicate bundle built a profile");
        }

        string error = LintErrors(fake, $"\"{build}\", \"{content}\"").Single();
        ExpectContains(error, nested);
        ExpectContains(error, bundle);

        string second = fake.P(@"armory build\bundle.nobp");
        File.Copy(bundle, second);
        error = LintErrors(fake, $"\"{content}\", \"content:{second.Replace('\\', '/')} host={Blueprinter} keys=k\"").Single();
        ExpectContains(error, bundle);
        ExpectContains(error, second);
    }

    static string Scenario(string plugins, string mods) =>
        $"{{ \"mission\": \"airborne\", \"mods\": \"{mods}\", \"plugins\": [{plugins}], \"steps\": [ {{ \"check\": {{ \"path\": \"own.alive\", \"eq\": true }} }} ] }}";

    static Scenario Lint(Fake fake, string plugins, string mods = Profile.Mirror) => ScenarioFile.Parse(Scenario(plugins, mods), Templates, "t", Templates, gameDir: fake.Game);

    static IReadOnlyList<string> LintErrors(Fake fake, string plugins, string mods = Profile.Mirror) => ScenarioFileTests.Refused(() => Lint(fake, plugins, mods));

    /// <summary>
    /// The game rewrites the log, the cache and a mod's config during the run; the restore must put back exactly those,
    /// delete the framework and the config files the framework seeded or set, leave the player's config the run changed as it
    /// was, and name the config a mod made on its first run without deleting it.
    /// </summary>
    static void LiveRestoresTheInstall()
    {
        using var fake = new Fake();
        fake.Write(@"game\BepInEx\plugins\MyMod\mymod_1.2.0.nobp", "bundle");
        string before = fake.InstallState(), run = Directory.CreateDirectory(fake.P("run")).FullName, bep = Path.Combine(fake.Game, "BepInEx");
        var seeds = new[] { new ConfigSetting("xyz.KopterBuzz.NOBlackBox", "General Settings", "AutoSaveInterval", "5"), new ConfigSetting(MyMod, "General", "On", "true") };
        string addon = Path.Combine(bep, "plugins", "MyMod", "mymod_1.2.0.nobp");
        var live = LiveInstall.Prepare(run, fake.Game, fake.Framework, [.. Builds(Path.Combine(bep, "plugins", "MyMod")), new PluginEntry(addon, addon, Host: MyMod, Keys: ["k"])], seeds,
            ["com.example.stepped"]);
        ExpectText(string.Join(", ", live.Written), "BepInEx/plugins/NoAgenticFramework/NoAgenticFramework.dll, BepInEx/config/BepInEx.cfg, BepInEx/config/xyz.KopterBuzz.NOBlackBox.cfg, "
            + $"BepInEx/config/{MyMod}.cfg, BepInEx/config/com.example.stepped.cfg, BepInEx/config/{Protocol.PluginGuid}.cfg, BepInEx/LogOutput.log");
        ExpectText($"{live.Entries[1].Folder} {live.Entries[1].Plugins.Count}", $"{addon} 0");
        Expect(File.Exists(Path.Combine(bep, "plugins", "NoAgenticFramework", "NoAgenticFramework.dll")), "the framework is in the install's plugins for the run");
        string blackbox = File.ReadAllText(Path.Combine(bep, "config", "xyz.KopterBuzz.NOBlackBox.cfg"));
        ExpectText($"{Reloaded(blackbox, "General Settings", "OutputPath")} {Reloaded(blackbox, "General Settings", "AutoSaveInterval")}", live.Outputs["NOBlackBox"].Replace('\\', '/') + "/ 5");
        ExpectText($"{live.Entries[0].Folder} {live.Entries[0].Plugins.Single().Guid}", $"{Path.Combine(bep, "plugins", "MyMod")} {MyMod}");

        File.WriteAllText(Path.Combine(bep, "LogOutput.log"), "the run's log");
        File.WriteAllText(Path.Combine(bep, "cache", "chainloader_typeloader.dat"), "the run's cache");
        File.AppendAllText(Path.Combine(bep, "config", "BOTE", "UnitConfig.jsonc"), "a mod saved its config");
        File.WriteAllText(Path.Combine(bep, "config", "com.example.firstrun.cfg"), "a mod's first Bind");
        File.WriteAllText(Path.Combine(bep, "config", "com.example.stepped.cfg"), "a config step's value, saved by BepInEx");
        File.WriteAllText(Path.Combine(bep, "config", Protocol.PluginGuid + ".cfg"), "the framework's key settings, saved by BepInEx");
        LiveInstall.Track(run, "com.example.called");
        LiveInstall.Track(run, "xyz.KopterBuzz.NOBlackBox");
        // A GUID that climbs out of config/ would list another folder's file as the run's, and the restore would delete it.
        Directory.CreateDirectory(Path.Combine(bep, "plugins", "Example"));
        File.WriteAllText(Path.Combine(bep, "plugins", "Example", "settings.cfg"), "a mod's own file");
        string? refused = null;
        try { LiveInstall.Track(run, @"..\plugins\Example\settings"); } catch (HarnessException e) { refused = e.Message; }
        ExpectContains(refused ?? "tracked", "is not a plugin GUID");
        File.WriteAllText(Path.Combine(bep, "config", "com.example.called.cfg"), "a call config's value, saved by BepInEx");
        ExpectText(string.Join(", ", LiveInstall.Restore(run, fake.Game)), "restored BepInEx/cache/chainloader_typeloader.dat, restored BepInEx/config/BepInEx.cfg, "
            + "restored BepInEx/config/BOTE/UnitConfig.jsonc, restored BepInEx/config/xyz.KopterBuzz.NOBlackBox.cfg, restored BepInEx/LogOutput.log, "
            + $"removed BepInEx/plugins/NoAgenticFramework/NoAgenticFramework.dll, removed BepInEx/config/{MyMod}.cfg, removed BepInEx/config/com.example.stepped.cfg, "
            + $"removed BepInEx/config/{Protocol.PluginGuid}.cfg, "
            + "removed BepInEx/config/com.example.called.cfg, left BepInEx/config/com.example.firstrun.cfg (created during the run)");
        File.Delete(Path.Combine(bep, "config", "com.example.firstrun.cfg"));
        ExpectText(File.ReadAllText(Path.Combine(bep, "plugins", "Example", "settings.cfg")), "a mod's own file");
        Directory.Delete(Path.Combine(bep, "plugins", "Example"), recursive: true);
        ExpectText(fake.InstallState(), before);
        ExpectText(File.ReadAllText(Path.Combine(run, "LogOutput.log")), "the run's log");
        Expect(!Directory.Exists(Path.Combine(bep, "plugins", "NoAgenticFramework")), "the framework's folder goes too");
        ExpectText(string.Join(", ", LiveInstall.Restore(run, fake.Game)), "");
    }

    static void LostSnapshot()
    {
        using var fake = new Fake();
        string run = Directory.CreateDirectory(fake.P("run")).FullName;
        var profile = LiveInstall.Prepare(run, fake.Game, fake.Framework, [], [], []);
        Expect(!profile.Written.Any(f => f.EndsWith("UnitConfig.jsonc")), "fixture file is a framework write");
        Expect(LiveInstall.SnapshotComplete(run), "intact snapshot missing");
        fake.Write(@"game\BepInEx\config\BOTE\UnitConfig.jsonc", "changed");
        File.Delete(fake.P(@"run\snapshot\config\BOTE\UnitConfig.jsonc"));
        LiveInstall.Restore(run, fake.Game);
        ExpectText(File.ReadAllText(fake.P(@"game\BepInEx\config\BOTE\UnitConfig.jsonc")), "changed");
        Expect(!LiveInstall.SnapshotComplete(run), "lost snapshot reported complete");
    }

    static void LostRestoreRecords()
    {
        WindowsOnly("the restore reads PlayerPrefs from the registry");
        const string Config = @"game\BepInEx\config\BOTE\UnitConfig.jsonc", Everything = "plugins/NoAgenticFramework, config, cache and LogOutput.log";
        foreach (var (lost, named) in new[] { ("", ""), (@"snapshot\config\BOTE\UnitConfig.jsonc", "config/BOTE/UnitConfig.jsonc"), ("snapshot.json", Everything), ("live.json", Everything) })
        {
            using var fake = new Fake();
            string run = Directory.CreateDirectory(fake.P("run")).FullName;
            LiveInstall.Prepare(run, fake.Game, fake.Framework, [], [], []);
            fake.Write(Config, "changed");
            if (lost.Length > 0)
            {
                File.Delete(Path.Combine(run, lost));
            }

            var results = new List<StepResult> { new(StepKinds.Check, "x", Outcome.Pass, null, "yes") };
            bool released = false;
            var restore = RunEnding.Restore(() => released = true, new SessionMarker(Session.Run, run, "", LiveGameDir: fake.Game), Game.MissionNames(), results.Add);
            var verdict = Verdict.Decide(results, 1, []);
            ExpectText($"{lost}: {Verdict.Word(verdict.Outcome)} {verdict.Reason}", $"{lost}: " + (lost.Length == 0 ? "PASS 1 steps passed"
                : $"INCONCLUSIVE harness: {run} doesn't hold the whole snapshot of the install, so the restore couldn't finish; check in {Path.Combine(fake.Game, "BepInEx")} by hand: {named}"));
            Expect(released, $"{lost}: a retry can't bring the snapshot back, so the session closes");
            Expect(!((List<string>)restore["install"]).Any(l => l.Contains("UnitConfig") && l.StartsWith("left")), $"{lost}: a file the install had is not told as created during the run");
            results[0] = results[0] with { Outcome = Outcome.Fail };
            var failed = Verdict.Decide(results, 1, []);
            ExpectText($"{lost}: {Verdict.Word(failed.Outcome)} {Verdict.RestoreProblem(results, failed)}", $"{lost}: FAIL {(lost.Length == 0 ? "" : verdict.Reason)}");
        }

        // The player's own framework folder makes live refuse before it writes anything, so nothing was lost.
        using var refused = new Fake();
        refused.Write(@"game\BepInEx\plugins\NoAgenticFramework\NoAgenticFramework.dll", "a copy the player installed");
        var none = new List<StepResult>();
        RunEnding.Restore(() => { }, new SessionMarker(Session.Run, Directory.CreateDirectory(refused.P("run")).FullName, "", LiveGameDir: refused.Game), Game.MissionNames(), none.Add);
        ExpectText(string.Join(", ", none.Select(r => r.Detail)), "");
    }

    static void EndAfterLostSnapshot()
    {
        WindowsOnly("the restore reads PlayerPrefs from the registry");
        const string Config = @"snapshot\config\BOTE\UnitConfig.jsonc", Log = @"snapshot\LogOutput.log", Folder = ".";
        foreach (var (lost, recovered, handPlay, whole) in new[] { ("", false, false, true), (Config, false, false, false), (Config, true, false, false), (Folder, true, false, false),
            (Log, false, false, false), (Log, false, true, true) })
        {
            using var fake = new Fake();
            string run = Directory.CreateDirectory(fake.P("run")).FullName;
            LiveInstall.Prepare(run, fake.Game, fake.Framework, [], [], []);
            if (lost == Folder)
            {
                Directory.Delete(run, recursive: true);
            }
            else if (lost.Length > 0)
            {
                File.Delete(Path.Combine(run, lost));
            }

            var said = new List<string>();
            var marker = new SessionMarker(Session.Launch, run, "", Written: DateTime.UtcNow, LiveGameDir: fake.Game);
            if (lost == "") fake.Write(@"run\run.json", "{}");
            bool told = recovered ? Interactive.Recover(marker, said.Add) : Interactive.End(marker, "stop, quit", handPlay, said.Add) is (true, true);
            if (lost == "") ExpectText(RunnerDiagnostics.Status(run)["restore_completed"]?.ToJsonString() ?? "null", "true");
            string at = $"lost '{lost}', recovered {recovered}, hand play {handPlay}";
            ExpectText($"{at}: whole {told}, INCONCLUSIVE {said.Any(l => l.Contains("INCONCLUSIVE"))}", $"{at}: whole {whole}, INCONCLUSIVE {!whole}");
        }
    }

    static void LostSnapshotFolder()
    {
        foreach (bool listLost in new[] { false, true })
        {
            using var fake = new Fake();
            string run = Directory.CreateDirectory(fake.P("run")).FullName, bep = Path.Combine(fake.Game, "BepInEx"), dll = Path.Combine(bep, "plugins", "NoAgenticFramework", "NoAgenticFramework.dll");
            LiveInstall.Prepare(run, fake.Game, fake.Framework, [], [new(MyMod, "General", "On", "true")], []);
            File.WriteAllText(Path.Combine(bep, "config", MyMod + ".cfg"), "set by the player since");
            string[] Files() => Directory.GetFiles(bep, "*", SearchOption.AllDirectories).Where(f => f != dll).Select(f => $"{f}={Convert.ToBase64String(File.ReadAllBytes(f))}").ToArray();
            var before = Files();
            Directory.Delete(Path.Combine(run, "snapshot"), recursive: true);
            if (listLost)
            {
                File.Delete(Path.Combine(run, "snapshot.json"));
            }

            var results = new List<StepResult>();
            bool released = false;
            var restore = RunEnding.Restore(() => released = true, new SessionMarker(Session.Run, run, "", LiveGameDir: fake.Game), Game.MissionNames(), results.Add);
            ExpectText($"snapshot.json lost {listLost}: {released} {string.Join(" | ", results.Select(r => $"{r.Kind} {r.Label} {r.Outcome}"))}",
                $"snapshot.json lost {listLost}: True {StepKinds.Gate} {Verdict.RestoreLabel} {Outcome.Inconclusive}");
            foreach (string named in new[] { bep, "plugins/NoAgenticFramework", "config", "cache", "LogOutput.log" })
            {
                ExpectContains(results[0].Detail, named);
            }

            ExpectText(string.Join(", ", (List<string>)restore["install"]), "removed BepInEx/plugins/NoAgenticFramework/NoAgenticFramework.dll");
            Expect(!Directory.Exists(Path.GetDirectoryName(dll)), "the framework is out of the install");
            ExpectText(string.Join("\n", Files()), string.Join("\n", before));
        }
    }

    static void LostEveryRestoreRecord()
    {
        foreach (bool folderLost in new[] { false, true })
        {
            using var fake = new Fake();
            string run = Directory.CreateDirectory(fake.P("run")).FullName;
            LiveInstall.Prepare(run, fake.Game, fake.Framework, [], [], []);
            if (folderLost)
            {
                Directory.Delete(run, recursive: true);
                Directory.Delete(fake.P(@"game\BepInEx\plugins\NoAgenticFramework"), recursive: true);
            }
            else
            {
                File.Delete(Path.Combine(run, "live.json"));
                File.Delete(Path.Combine(run, "snapshot.json"));
            }

            string before = fake.InstallState();
            var said = new List<string>();
            var ended = Interactive.End(new SessionMarker(Session.Launch, run, "", GamePid: 1, Written: DateTime.UtcNow, LiveGameDir: fake.Game), "stop, quit", playedSince: false, said.Add);
            string named = $"check in {Path.Combine(fake.Game, "BepInEx")} by hand: plugins/NoAgenticFramework, config, cache and LogOutput.log";
            ExpectText($"run folder lost {folderLost}: {ended}, named {said.Any(l => l.Contains("INCONCLUSIVE") && l.EndsWith(named))}", $"run folder lost {folderLost}: (True, False), named True");
            ExpectText(fake.InstallState(), before);
        }
    }

    static void LiveTouchesOnlyItsOwn()
    {
        using var fake = new Fake();
        string run = Directory.CreateDirectory(fake.P("run")).FullName, mine = Path.Combine(fake.Game, "BepInEx", "plugins", "NoAgenticFramework", "NoAgenticFramework.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
        File.WriteAllText(mine, "a copy the player installed");
        string before = fake.InstallState();
        try
        {
            LiveInstall.Prepare(run, fake.Game, fake.Framework, [], [], []);
            throw new InvalidOperationException("expected live to refuse a framework folder it did not make");
        }
        catch (HarnessException e)
        {
            ExpectContains(e.Message, "already exists and no session owns it; remove it by hand");
        }

        // The same state as a run whose live.json was deleted: nothing to restore from, so the restore names what to check.
        ExpectText(string.Join(", ", LiveInstall.Restore(run, fake.Game)), $"{Path.GetDirectoryName(mine)} is in the install with no {Path.Combine(run, "live.json")} "
            + "to restore it from; check it by hand, with BepInEx/config/BepInEx.cfg, the scenario's seeded configs and NOBlackBox's OutputPath");
        ExpectText(fake.InstallState(), before);

        // Without config/ the framework's config write would throw after the DLL went in, and every later restore with it.
        using var unbooted = new Fake();
        Directory.Delete(Path.Combine(unbooted.Game, "BepInEx", "config"), recursive: true);
        string fresh = unbooted.InstallState(), unbootedRun = Directory.CreateDirectory(unbooted.P("run")).FullName;
        try
        {
            LiveInstall.Prepare(unbootedRun, unbooted.Game, unbooted.Framework, [], [], []);
            throw new InvalidOperationException("expected live to refuse an install whose BepInEx never ran");
        }
        catch (HarnessException e)
        {
            ExpectContains(e.Message, "does not exist, so BepInEx has never run in this install; start the game once with BepInEx by hand");
        }

        ExpectText(unbooted.InstallState(), fresh);
    }

    static void LiveLeavesAHandPlayLog()
    {
        foreach (bool hadLog in new[] { true, false })
        {
            using var fake = new Fake();
            string run = Directory.CreateDirectory(fake.P("run")).FullName, log = Path.Combine(fake.Game, "BepInEx", "LogOutput.log");
            if (!hadLog)
            {
                File.Delete(log);
            }

            LiveInstall.Prepare(run, fake.Game, fake.Framework, [], [], []);
            File.WriteAllText(log, "a hand play's log");
            string lines = string.Join(", ", LiveInstall.Restore(run, fake.Game, takeLog: false));
            Expect(!lines.Contains("LogOutput") && File.ReadAllText(log) == "a hand play's log" && !File.Exists(Path.Combine(run, "LogOutput.log")),
                $"had a log {hadLog}: the hand play's log stays, untaken: {lines}");
        }
    }

    static void LostSnapshotKeepsConfigs()
    {
        foreach (bool listLost in new[] { false, true })
        {
            using var fake = new Fake();
            string run = Directory.CreateDirectory(fake.P("run")).FullName, config = Path.Combine(fake.Game, "BepInEx", "config");
            string[] had = ["com.example.called", "com.example.stepped", "com.example.seeded"];
            foreach (var guid in had)
            {
                File.WriteAllText(Path.Combine(config, guid + ".cfg"), "the player's");
            }

            LiveInstall.Prepare(run, fake.Game, fake.Framework, [], [new("com.example.seeded", "General", "On", "true")], ["com.example.stepped"]);
            foreach (var guid in had)
            {
                File.Delete(Path.Combine(run, "snapshot", "config", guid + ".cfg"));
            }

            if (listLost)
            {
                File.Delete(Path.Combine(run, "snapshot.json"));
            }

            // A mod's first Bind writes its config before the call sets a value in it, so the file's presence in the install doesn't make it the player's.
            File.WriteAllText(Path.Combine(config, "com.example.new.cfg"), "a mod's first Bind");
            LiveInstall.Track(run, "com.example.called");
            LiveInstall.Track(run, "COM.example.called");
            LiveInstall.Track(run, "com.example.new");
            LiveInstall.Restore(run, fake.Game);
            ExpectText(string.Join(", ", had.Where(guid => !File.Exists(Path.Combine(config, guid + ".cfg")))), "");
            ExpectText($"snapshot.json lost {listLost}, new config left {File.Exists(Path.Combine(config, "com.example.new.cfg"))}", $"snapshot.json lost {listLost}, new config left {listLost}");
        }
    }

    /// <summary>
    /// With BepInEx's AppendLog on, the game writes this session's lines after the install's earlier log, whose error the run
    /// never logged. With it off, or when the log doesn't start with the earlier one's bytes, a log is the run's whole.
    /// </summary>
    static void LiveRunLogIsThisSessions()
    {
        var indicators = new[] { ("NO Missile Indicators", "com.baanish.nuclearoption.missileindicators", new[] { "NoMissileIndicators." }) };
        const string Earlier = "Fail 1 error line, first: [Error NO Missile Indicators] Disabled after an error; the game is unaffected. System.IO.IOException: Sharing violation on path indicators.cfg";
        foreach (var (append, after, judged) in new[] { ("true", "appended", "Pass 0 lines"), ("false", "appended", Earlier), ("True", "fresh", "Fail 1 error line, first: "
            + "[Error NO Missile Indicators] Disabled after an error; the game is unaffected. System.NullReferenceException: Object reference not set to an instance of an object") })
        {
            using var fake = new Fake();
            string run = Directory.CreateDirectory(fake.P("run")).FullName, log = Path.Combine(fake.Game, "BepInEx", "LogOutput.log"), cfg = Path.Combine(fake.Game, "BepInEx", "config", "BepInEx.cfg");
            File.Copy(Fixture(Path.Combine("live_log", "before.LogOutput.log")), log, overwrite: true);
            LiveInstall.Prepare(run, fake.Game, fake.Framework, [], [], []);
            File.WriteAllText(cfg, Cfg.Set(File.ReadAllText(cfg), "Logging.Disk", "AppendLog", append));
            File.Copy(Fixture(Path.Combine("live_log", after + ".LogOutput.log")), log, overwrite: true);
            LiveInstall.Restore(run, fake.Game);
            var results = new List<StepResult>();
            RunEnding.JudgeLogs(run, indicators, indicators, [], judged: true, results.Add);
            ExpectText($"{append} {after}: {string.Join(" | ", results.Select(r => $"{r.Outcome} {r.Detail}"))}", $"{append} {after}: {judged}");
        }
    }

    static void PrivateWaiter()
    {
        string? refusal = null;
        try { Game.RefuseInstallWaiters("123 pwsh -File Build.ps1 -Install -Note PRIVATE_TEST\r\n"); }
        catch (HarnessException e) { refusal = e.Message; }
        ExpectText(refusal ?? "", "a Build.ps1 -Install waiter is pending (PowerShell pid 123); live runs once it has copied and exited");
    }

    static void InstallWaiter()
    {
        var waiter = new System.Text.RegularExpressions.Regex(Game.InstallWaiterPattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        Expect(waiter.IsMatch("\"C:\\Program Files\\PowerShell\\7\\pwsh.exe\" -NoProfile -File E:\\Mods\\NoMissileIndicators\\build\\Build.ps1 -Install")
            && waiter.IsMatch("powershell -file build/build.ps1 -install"), "a mod's install build, in any case");
        Expect(!waiter.IsMatch("pwsh -File ./build/Build.ps1") && !waiter.IsMatch("pwsh -Command Install-Module Pester -Install"), "a plain build, or -Install without Build.ps1");
    }

    const string Indicators = "com.baanish.nuclearoption.missileindicators", Autopilot = "com.qwerty1423.NOAutopilot", MyMod = "com.example.mymod";

    sealed class Fake : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("no-agentic-profile-").FullName;

        public string Game => Path.Combine(Root, "game");
        public string Framework => Path.Combine(Root, "framework", "NoAgenticFramework.dll");

        // A game open on this PC would make every session here look unfinished.
        readonly string playersGame = Runner.Game.ProcessName;

        public Fake()
        {
            Runner.Game.ProcessName = "no-agentic-profile-tests";
            Write(@"game\BepInEx\core\BepInEx.Preloader.dll", "core");
            Plugin(@"game\BepInEx\plugins\NoMissileIndicators\NoMissileIndicators.dll", Indicators, "0.1.0");
            Write(@"game\BepInEx\plugins\NoMissileIndicators\meta.json", "{}");
            Plugin(@"game\BepInEx\plugins\no-autopilot-mod\no-autopilot-mod\com.qwerty1423.NOAutopilot.dll", Autopilot, "5.6.0");
            Write(@"game\BepInEx\plugins\no-autopilot-mod\no-autopilot-mod\Profiles\fighter1.json", "{}");
            Plugin(@"game\BepInEx\plugins\NO_Tactitools\NOTT\NO_Tactitools.dll", "com.george.NO_Tactitools", "0.7.2");
            Plugin(@"game\BepInEx\plugins\InputFramework\ExtraInput\InputFramework.dll", "experimental.assassin1076.extrainputframework", "0.0.1");
            Plugin(@"game\BepInEx\plugins\InputFramework\ExtraInput\Newtonsoft.Json.dll", null);
            Plugin(@"game\BepInEx\plugins\MyMod\MyMod.Legacy.dll", MyMod, "1.2.0");
            Write(@"game\BepInEx\plugins\Loose.dll", "loose");
            Write(@"game\BepInEx\disabledPlugins\aryx.f16m\Aryx_F16M.dll", "disabled on purpose");
            Plugin(@"game\BepInEx\disabledPlugins\Blueprinter 2.0.1\Blueprinter_2.0.1.dll", Blueprinter, "2.0.1");
            Write(@"game\BepInEx\disabledPlugins\Blueprinter 2.0.1\meta.json", $"{{ \"id\": \"{Blueprinter}\", \"artifact\": {{ \"type\": \"plugin\" }} }}");
            Write(@"game\BepInEx\disabledPlugins\NoMissileIndicators-old\meta.json", "{ \"id\": \"NoMissileIndicators\" }");
            Write(@"game\BepInEx\LogOutput.log", "the player's last log");
            Write(@"game\BepInEx\cache\chainloader_typeloader.dat", "the player's cache");
            Write(@"armory build\baanish-armory_0.2.0.nobp", "bundle");
            Write(@"game\BepInEx\config\BepInEx.cfg", "[Caching]\nEnableAssemblyCache = false\n\n[Chainloader]\n\n## Hide it\nHideManagerGameObject = false\n");
            Write(@"game\BepInEx\config\BOTE\UnitConfig.jsonc", "{}");
            Write(@"game\BepInEx\config\xyz.KopterBuzz.NOBlackBox.cfg", "[General Settings]\n\n## Where\nOutputPath = D:\\Recordings\\NO-Blackbox\\\nAutoSaveInterval = 60\n");
            Plugin(@"build\NoMissileIndicators.dll", Indicators, "0.2.0");
            Plugin(@"autopilot\com.qwerty1423.NOAutopilot.dll", Autopilot, "5.7.0");
            Plugin(@"autopilot\Newtonsoft.Json.dll", null);
            Plugin(@"mymod\MyMod.dll", MyMod, "1.3.0");
            Plugin(@"mymod-fork\MyModFork.dll", MyMod, "1.4.0");
            Plugin(@"zebra\0Harmony.dll", null);
            Plugin(@"zebra\ZebraMod.dll", "com.example.zebra", "1.0.0");
            Write(@"framework\NoAgenticFramework.dll", "framework");
        }

        public string P(string relative) => Path.Combine(Root, relative.Replace('\\', Path.DirectorySeparatorChar));

        public void Write(string relative, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(P(relative))!);
            File.WriteAllText(P(relative), text);
        }

        /// <summary>A real, tiny assembly with one type, carrying [BepInEx.BepInPlugin(guid, name, version)] unless guid is null (a library).</summary>
        public void Plugin(string relative, string? guid, string version = "1.0.0")
        {
            string name = Path.GetFileNameWithoutExtension(relative);
            var md = new MetadataBuilder();
            md.AddModule(0, md.GetOrAddString(name + ".dll"), md.GetOrAddGuid(Guid.NewGuid()), default, default);
            md.AddAssembly(md.GetOrAddString(name), new Version(1, 0, 0, 0), default, default, default, AssemblyHashAlgorithm.None);
            md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
            var type = md.AddTypeDefinition(TypeAttributes.Public, md.GetOrAddString(name), md.GetOrAddString("Plugin"), default,
                MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
            if (guid is not null)
            {
                var bepinex = md.AddAssemblyReference(md.GetOrAddString("BepInEx"), new Version(5, 4, 0, 0), default, default, default, default);
                var attribute = md.AddTypeReference(bepinex, md.GetOrAddString("BepInEx"), md.GetOrAddString("BepInPlugin"));
                var signature = new BlobBuilder();
                new BlobEncoder(signature).MethodSignature(isInstanceMethod: true).Parameters(3, r => r.Void(), p =>
                {
                    for (int i = 0; i < 3; i++)
                    {
                        p.AddParameter().Type().String();
                    }
                });
                var value = new BlobBuilder();
                value.WriteUInt16(1);
                value.WriteSerializedString(guid);
                value.WriteSerializedString(name);
                value.WriteSerializedString(version);
                value.WriteUInt16(0);
                md.AddCustomAttribute(type, md.AddMemberReference(attribute, md.GetOrAddString(".ctor"), md.GetOrAddBlob(signature)), md.GetOrAddBlob(value));
            }

            var pe = new BlobBuilder();
            new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(md), new BlobBuilder()).Serialize(pe);
            Directory.CreateDirectory(Path.GetDirectoryName(P(relative))!);
            File.WriteAllBytes(P(relative), pe.ToArray());
        }

        public string InstallState() => string.Join("\n", Directory.GetFiles(Path.Combine(Game, "BepInEx"), "*", SearchOption.AllDirectories)
            .Order().Select(f => f + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))));

        public void Dispose()
        {
            Runner.Game.ProcessName = playersGame;
            Directory.Delete(Root, recursive: true);
        }
    }

    /// <summary>
    /// MyMod's installed DLL has another file name but the build's GUID, so it is swapped; InputFramework holds a
    /// Newtonsoft.Json.dll like the autopilot build does, but a library declares no plugin, so it stays.
    /// </summary>
    static void MirrorSwapsBuilds()
    {
        using var fake = new Fake();
        string before = fake.InstallState(), run = fake.P("run");
        var built = Profile.Build(run, fake.Game, fake.Framework, Builds(fake.P("build"), fake.P("autopilot"), fake.P("mymod")), Profile.Mirror, []);
        string plugins = Path.Combine(Profile.BepInExDir(run), "plugins"), config = Path.Combine(Profile.BepInExDir(run), "config");

        ExpectText(string.Join(", ", built.Replaced.Select(r => $"{r.Key} by {Path.GetFileName(r.Value.By)}")), "MyMod by mymod, no-autopilot-mod by autopilot, NoMissileIndicators by build");
        var swap = built.Replaced["NoMissileIndicators"];
        ExpectText($"{swap.Guid} {swap.InstalledVersion} {swap.BuildVersion}", $"{Indicators} 0.1.0 0.2.0");
        ExpectText(string.Join(", ", built.Mirrored), "InputFramework, Loose.dll, NO_Tactitools");
        ExpectText(string.Join(" | ", built.Entries.Select(e => string.Join(", ", e.Plugins.Select(p => $"{p.Guid} {p.Version}")))),
            $"{Indicators} 0.2.0 | {Autopilot} 5.7.0 | {MyMod} 1.3.0");
        Expect(File.ReadAllBytes(Path.Combine(plugins, "NoMissileIndicators", "NoMissileIndicators.dll")).SequenceEqual(File.ReadAllBytes(fake.P(@"build\NoMissileIndicators.dll"))), "the build's DLL is in the profile");
        Expect(!File.Exists(Path.Combine(plugins, "NoMissileIndicators", "meta.json")), "the installed folder is replaced whole, not merged");
        Expect(!Directory.Exists(Path.Combine(plugins, "no-autopilot-mod")), "a nested plugin with the build's GUID swaps its whole top-level folder");
        Expect(File.Exists(Path.Combine(plugins, "InputFramework", "ExtraInput", "Newtonsoft.Json.dll")), "a library the build also ships never swaps a folder");
        Expect(File.Exists(Path.Combine(plugins, "NO_Tactitools", "NOTT", "NO_Tactitools.dll")) && File.Exists(Path.Combine(plugins, "Loose.dll")), "the rest of the stack is mirrored");
        Expect(!Directory.EnumerateFiles(plugins, "Aryx*", SearchOption.AllDirectories).Any(), "disabledPlugins is never mirrored");
        Expect(File.Exists(Path.Combine(config, "BOTE", "UnitConfig.jsonc")), "config is mirrored with its subfolders");

        string cfg = File.ReadAllText(Path.Combine(config, "BepInEx.cfg"));
        ExpectText(Reloaded(cfg, "Chainloader", "HideManagerGameObject") ?? "", "true");
        ExpectText(Reloaded(cfg, "Caching", "EnableAssemblyCache") ?? "", "true");
        ExpectText(Reloaded(cfg, "Logging.Disk", "WriteUnityLog") ?? "", "true");

        string blackbox = File.ReadAllText(Path.Combine(config, "xyz.KopterBuzz.NOBlackBox.cfg"));
        ExpectText(Reloaded(blackbox, "General Settings", "OutputPath") ?? "", Path.Combine(run, "outputs", "NOBlackBox").Replace('\\', '/') + "/");
        ExpectText(Reloaded(blackbox, "General Settings", "AutoSaveInterval") ?? "", "60");
        Expect(Directory.Exists(built.Outputs["NOBlackBox"]), "the redirected output folder exists, since NOBlackBox needs a valid folder");
        ExpectText(fake.InstallState(), before);
    }

    /// <summary>
    /// A scenario's seeded setting is a config file of its own in clean, where nothing is mirrored for it to go over. The zebra
    /// build ships 0Harmony.dll, which sorts first, so its folder must take the plugin DLL's name.
    /// </summary>
    static void CleanIsBare()
    {
        using var fake = new Fake();
        string run = fake.P("run");
        var built = Profile.Build(run, fake.Game, fake.Framework, Builds(fake.P("build"), fake.P("zebra")), Profile.Clean, new[] { new ConfigSetting(Indicators, "Missiles", "Show", "false") });
        string plugins = Path.Combine(Profile.BepInExDir(run), "plugins"), config = Path.Combine(Profile.BepInExDir(run), "config");
        ExpectText(string.Join(", ", Directory.GetDirectories(plugins).Select(Path.GetFileName).Order()), "NoAgenticFramework, NoMissileIndicators, ZebraMod");
        Expect(File.Exists(Path.Combine(plugins, "ZebraMod", "0Harmony.dll")), "the library still travels with the build");
        ExpectText(string.Join(", ", Directory.GetFiles(config).Select(Path.GetFileName).Order()), $"BepInEx.cfg, {Indicators}.cfg, xyz.KopterBuzz.NOBlackBox.cfg");
        ExpectText(Reloaded(File.ReadAllText(Path.Combine(config, Indicators + ".cfg")), "Missiles", "Show") ?? "", "false");
        Expect(built.Replaced.Count == 0 && built.Mirrored.Count == 0, "clean mirrors nothing");
        ExpectText(Reloaded(File.ReadAllText(Path.Combine(config, "BepInEx.cfg")), "Chainloader", "HideManagerGameObject") ?? "", "true");
        Expect(Reloaded(File.ReadAllText(Path.Combine(config, "xyz.KopterBuzz.NOBlackBox.cfg")), "General Settings", "OutputPath")!.StartsWith(run.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase),
            "a NOBlackBox build under test in clean would otherwise write to its default folder in LocalLow");
    }

    /// <summary>Two builds of one plugin: BepInEx loads the newer and skips the other with only a warning, which is setup, not a broken build.</summary>
    static void ShadowedBuildNamesBothPaths()
    {
        using var fake = new Fake();
        var built = Profile.Build(fake.P("run"), fake.Game, fake.Framework, Builds(fake.P("mymod"), fake.P("mymod-fork")), Profile.Clean, []);
        string forkDll = Path.Combine(built.Entries[1].Folder, "MyModFork.dll");
        var loaded = new[] { (Guid: MyMod, Version: "1.4.0", Path: forkDll), (Guid: Indicators, Version: "0.1.0", Path: "elsewhere") };
        ExpectText(built.Entries[0].ShadowedBy(loaded) ?? "", $"{fake.P("mymod")} is shadowed by {forkDll}, which loaded instead with the same GUID {MyMod} (1.4.0; the build has 1.3.0)");
        Expect(built.Entries[0].ShadowedBy(loaded.Skip(1)) is null, "a loaded plugin with another GUID shadows nothing");
    }

    /// <summary>
    /// BepInEx's Reload keeps the last line for a key, and only a line that starts with "[" and ends with "]" opens a section.
    /// Setting only the first OutputPath, or stopping at the stray "[x" line, would leave NOBlackBox recording into D:\Recordings.
    /// </summary>
    static void CfgLastWins()
    {
        const string Section = "General Settings", Key = "OutputPath", Run = "R:/run/outputs/NOBlackBox/";
        string duplicate = "[General Settings]\r\nOutputPath = D:\\first\\\r\nAutoSaveInterval = 60\r\n# OutputPath = D:\\comment\\\r\nOutputPath = D:\\Recordings\\NO-Blackbox\\\r\n";
        ExpectText(Reloaded(duplicate, Section, Key) ?? "", @"D:\Recordings\NO-Blackbox\");
        string set = Cfg.Set(duplicate, Section, Key, Run);
        ExpectText(Reloaded(set, Section, Key) ?? "", Run);
        Expect(!set.Contains(@"D:\first", StringComparison.Ordinal) && !set.Contains(@"D:\Recordings", StringComparison.Ordinal), "every line BepInEx reads as the key takes the value");
        ExpectContains(set, @"# OutputPath = D:\comment\");
        ExpectText(Reloaded(set, Section, "AutoSaveInterval") ?? "", "60");

        string stray = "[General Settings]\n[stray\nOutputPath = D:\\Recordings\\NO-Blackbox\\\n[Other]\nOutputPath = elsewhere\n[General Settings]\nAutoSaveInterval = 60\n";
        ExpectText(Reloaded(stray, Section, Key) ?? "", @"D:\Recordings\NO-Blackbox\");
        string fixedUp = Cfg.Set(stray, Section, Key, Run);
        ExpectText(Reloaded(fixedUp, Section, Key) ?? "", Run);
        ExpectText(Reloaded(fixedUp, "Other", Key) ?? "", "elsewhere");
        ExpectText(Reloaded(Cfg.Set("[Other]\nx = 1\n", Section, Key, Run), Section, Key) ?? "", Run);
    }

    /// <summary>The value BepInEx's ConfigFile.Reload keeps for a key: each line trimmed, "#" lines skipped, "[x]" opening a section, the last line winning.</summary>
    static string? Reloaded(string text, string section, string key)
    {
        string open = "";
        string? value = null;
        foreach (var line in text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None).Select(l => l.Trim()).Where(l => !l.StartsWith('#')))
        {
            var parts = line.Split('=', 2);
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                open = line[1..^1];
            }
            else if (parts.Length == 2 && open == section && parts[0].Trim() == key)
            {
                value = parts[1].Trim();
            }
        }

        return value;
    }
}
