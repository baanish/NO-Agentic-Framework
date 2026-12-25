using NoAgenticFramework.Runner;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

internal static class RunPruneTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("prune finds run folders by run.json, through a batch folder, and leaves other folders alone", Finds),
        ("prune's default scope takes profile copies and raw frames, --media adds videos and screenshots, --all the folder", Scopes),
        ("prune keeps the session's run whole, and a batch member when the session is its batch", SessionRun),
        ("prune selects by run.json age, and --apply deletes only the plan's targets", ApplyByAge),
        ("prune never follows a link out of the root or out of a run folder", Links),
        ("only a run's own Tacview recordings older than two days expire", Tacview),
        ("prune takes --root, --older-than, --media, --all and --apply", Arguments),
        ("prune takes a run folder as its root, lists an empty target and skips one already gone", Edges),
    };

    static string Root => RunPrune.RealPath(Fixture("prune"));
    static readonly DateTime Later = DateTime.UtcNow.AddDays(1000);

    static string Rel(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    static PruneRun Run(List<PruneRun> plan, string name) => plan.Single(r => Rel(r.Folder) == name);

    static void Finds()
    {
        var folders = RunPrune.RunFolders(Root).Select(Rel).Order(StringComparer.Ordinal).ToList();
        ExpectText(string.Join(",", folders), "20261101-100000-solo,20261102-090000-batch/20261102-090001-m1,20261103-120000-group,20261104-080000-clean");
        var plan = RunPrune.Plan(Root, 7, PruneScope.All, Later, null);
        Expect(plan.All(r => !Rel(r.Folder).StartsWith("notes")), "notes is not a run folder");
        ExpectText(Run(plan, "20261101-100000-solo").Verdict, "PASS");
        ExpectText(Run(plan, "20261103-120000-group").Verdict, "FAIL");
        ExpectText(Run(plan, "20261102-090000-batch/20261102-090001-m1").Verdict, RunPrune.NoVerdict);
    }

    static string Targets(PruneRun run) => string.Join(",", run.Targets.Select(Rel));

    static void Scopes()
    {
        var bulk = RunPrune.Plan(Root, 7, PruneScope.Bulk, Later, null);
        ExpectText(Targets(Run(bulk, "20261101-100000-solo")), "20261101-100000-solo/profile,20261101-100000-solo/videos/climb.rgb");
        Expect(Run(bulk, "20261101-100000-solo").FreeBytes == 7000, "solo frees its profile and .rgb");
        ExpectText(Targets(Run(bulk, "20261103-120000-group")), "20261103-120000-group/peers/client/videos/pass.rgb,20261103-120000-group/peers/host/profile");
        ExpectText(Targets(Run(bulk, "20261104-080000-clean")), "");
        ExpectText(Targets(Run(bulk, "20261102-090000-batch/20261102-090001-m1")), "");
        var lines = RunPrune.Lines(Root, 4, 7, PruneScope.Bulk, bulk);
        ExpectContains(lines[0], ": 4 run folders, 4 at least 7 days old; removing profile copies and raw .rgb frames");
        Expect(lines.Count == 4 && !lines.Any(l => l.Contains("clean")), "one line per run with something to free: " + string.Join(" | ", lines));
        ExpectText(lines[^1], "2 run folders, 9 KB to free");
        ExpectText(RunPrune.Bytes(100), "100 B");

        var media = RunPrune.Plan(Root, 7, PruneScope.Media, Later, null);
        ExpectText(Targets(Run(media, "20261101-100000-solo")),
            "20261101-100000-solo/profile,20261101-100000-solo/videos/climb.rgb,20261101-100000-solo/videos/climb.mp4,20261101-100000-solo/shots/hud.png");
        Expect(Run(media, "20261103-120000-group").FreeBytes == 1550, "the group's media includes a peer's screenshot");

        var all = RunPrune.Plan(Root, 7, PruneScope.All, Later, null);
        ExpectText(Targets(Run(all, "20261104-080000-clean")), "20261104-080000-clean");
        Expect(Run(all, "20261101-100000-solo").FreeBytes == Run(all, "20261101-100000-solo").Bytes, "--all frees the whole folder");
    }

    static void SessionRun()
    {
        var plan = RunPrune.Plan(Root, 7, PruneScope.All, Later, Path.Combine(Root, "20261101-100000-solo"));
        var solo = Run(plan, "20261101-100000-solo");
        Expect(solo.Kept == RunPrune.SessionKept && solo.Targets.Count == 0, "the session's run is kept");
        Expect(plan.Count(r => r.Kept is not null) == 1, "only the session's run is kept");
        ExpectContains(string.Join("\n", RunPrune.Lines(Root, 4, 7, PruneScope.All, plan)), "kept: the session's run");

        plan = RunPrune.Plan(Root, 7, PruneScope.All, Later, Path.Combine(Root, "20261102-090000-batch"));
        Expect(Run(plan, "20261102-090000-batch/20261102-090001-m1").Kept == RunPrune.SessionKept, "a member of the session's batch is kept");

        plan = RunPrune.Plan(Root, 7, PruneScope.All, Later, Path.Combine(Root, "20261101-100000-SOLO"));
        Expect(Run(plan, "20261101-100000-solo").Kept == RunPrune.SessionKept, "the session's run spelt in another case is kept");
    }

    static string Copy()
    {
        string dir = Path.Combine(Path.GetTempPath(), "no-agentic-prune-" + Guid.NewGuid().ToString("N"));
        foreach (string file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(dir, Path.GetRelativePath(Root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
            File.SetLastWriteTimeUtc(to, DateTime.UtcNow);
        }

        return RunPrune.RealPath(dir);
    }

    static void Tacview()
    {
        string root = Copy();
        try
        {
            string run = Path.Combine(root, "20261101-100000-solo");
            string dir = Directory.CreateDirectory(Path.Combine(run, "tacview")).FullName;
            string record = Path.Combine(run, Runs.Record);
            var now = new DateTime(2026, 11, 4, 12, 0, 0, DateTimeKind.Utc);
            foreach (var name in new[] { "Tacview-old.zip.acmi", "Tacview-old.tmp.acmi", "Tacview-old.zip.acmi.part", "Tacview-new.zip.acmi", "Tacview-replaced.zip.acmi" })
            {
                string file = Path.Combine(dir, name);
                File.Copy(record, file);
                File.SetLastWriteTimeUtc(file, now.AddDays(name.Contains("new") ? -2 : -3));
            }

            var inventory = new Dictionary<string, object?> { ["framework"] = "0.6.0", ["tacview"] = true };
            RunPrune.NoteTacview(run, inventory);
            File.WriteAllText(record, System.Text.Json.JsonSerializer.Serialize(inventory));
            string replaced = Path.Combine(dir, "Tacview-replaced.zip.acmi");
            File.Copy(Path.Combine(run, "story.md"), replaced, overwrite: true);
            File.SetLastWriteTimeUtc(replaced, now.AddDays(-3));
            File.Copy(Path.Combine(dir, "Tacview-old.zip.acmi"), Path.Combine(dir, "Tacview-other.zip.acmi"));
            string notes = Directory.CreateDirectory(Path.Combine(root, "notes", "tacview")).FullName;
            File.Copy(Path.Combine(dir, "Tacview-old.zip.acmi"), Path.Combine(notes, "Tacview-old.zip.acmi"));
            string clean = Directory.CreateDirectory(Path.Combine(root, "20261104-080000-clean", "tacview")).FullName;
            File.Copy(Path.Combine(dir, "Tacview-old.zip.acmi"), Path.Combine(clean, "Tacview-old.zip.acmi"));
            var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
            RunPrune.ExpireTacview(root, now);
            ExpectText(string.Join(",", before.Where(f => !File.Exists(f)).Select(f => Path.GetRelativePath(dir, f)).Order()),
                "Tacview-old.tmp.acmi,Tacview-old.zip.acmi,Tacview-old.zip.acmi.part");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    static void ApplyByAge()
    {
        string dir = Copy();
        try
        {
            var now = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(Path.Combine(dir, "20261101-100000-solo", Runs.Record), now.AddDays(-30));
            File.SetLastWriteTimeUtc(Path.Combine(dir, "20261103-120000-group", Runs.Record), now.AddDays(-3));
            var plan = RunPrune.Plan(dir, 7, PruneScope.Bulk, now, null);
            ExpectText(string.Join(",", plan.Select(r => Path.GetFileName(r.Folder))), "20261101-100000-solo");
            Expect(Math.Abs(plan[0].AgeDays - 30) < 0.01, "age from run.json: " + plan[0].AgeDays);

            var (freed, errors) = RunPrune.Apply(plan);
            Expect(freed == 7000 && errors.Count == 0, $"freed {freed}, errors {string.Join(";", errors)}");
            string solo = Path.Combine(dir, "20261101-100000-solo");
            var left = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/')).ToHashSet();
            foreach (string kept in new[] { "run.json", "verdict.json", "story.md", "trace.jsonl", "LogOutput.log", "videos/climb.mp4", "shots/hud.png", "shots/hud.json" })
                Expect(left.Contains("20261101-100000-solo/" + kept), "kept " + kept);
            Expect(!Directory.Exists(Path.Combine(solo, "profile")) && !File.Exists(Path.Combine(solo, "videos", "climb.rgb")), "bulk deleted");
            Expect(left.Contains("20261103-120000-group/peers/client/videos/pass.rgb"), "a newer run keeps its bulk");
            Expect(left.Contains("notes/profile/keep.bin") && left.Contains("notes/videos/keep.rgb"), "a folder without run.json is untouched");

            RunPrune.Apply(RunPrune.Plan(dir, 0, PruneScope.All, now, Path.Combine(dir, "20261104-080000-clean")));
            ExpectText(string.Join(",", Directory.EnumerateDirectories(dir).Select(Path.GetFileName).Order(StringComparer.Ordinal)), "20261102-090000-batch,20261104-080000-clean,notes");
            Expect(File.Exists(Path.Combine(dir, "20261102-090000-batch", "m1.log")), "--all removes a batch's members, not the batch's own files");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    static void Edges()
    {
        string dir = Copy();
        try
        {
            string solo = Path.Combine(dir, "20261101-100000-solo"), clean = Path.Combine(dir, "20261104-080000-clean");
            ExpectText(string.Join(",", RunPrune.RunFolders(solo)), solo);

            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(clean, "videos")).FullName, "empty.rgb"), []);
            var plan = RunPrune.Plan(dir, 0, PruneScope.Bulk, DateTime.UtcNow, null);
            ExpectContains(string.Join("\n", RunPrune.Lines(dir, 4, 0, PruneScope.Bulk, plan)), "20261104-080000-clean");

            Directory.Delete(Path.Combine(solo, "profile"), recursive: true);
            var (freed, errors) = RunPrune.Apply(plan);
            Expect(errors.Count == 0 && freed == 4500, $"a target already gone is skipped: freed {freed}, errors {string.Join(";", errors)}");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    static void Links()
    {
        string dir = Copy(), outside = Path.Combine(Path.GetTempPath(), "no-agentic-prune-out-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(outside, "run")).FullName, Runs.Record), "{}");
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(outside, "data")).FullName, "precious.bin"), "keep");
            string solo = Path.Combine(dir, "20261101-100000-solo");
            Directory.Delete(Path.Combine(solo, "profile"), recursive: true);
            try
            {
                Directory.CreateSymbolicLink(Path.Combine(solo, "profile"), Path.Combine(outside, "data"));
                Directory.CreateSymbolicLink(Path.Combine(dir, "linked"), outside);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new SkipException("no right to create a symbolic link: " + e.Message);
            }

            Expect(!RunPrune.RunFolders(dir).Any(f => f.Contains("linked")), "a linked folder is not searched");
            string alias = dir + "-alias";
            Directory.CreateSymbolicLink(alias, dir);
            try
            {
                var viaAlias = RunPrune.Plan(alias, 0, PruneScope.All, DateTime.UtcNow, Path.Combine(dir, "20261104-080000-clean"));
                Expect(viaAlias.Single(r => r.Folder.EndsWith("20261104-080000-clean")).Kept == RunPrune.SessionKept, "the session's run is kept through a linked root");
                ExpectContains(string.Join("\n", RunPrune.Lines(alias, 4, 0, PruneScope.All, viaAlias)), "kept: the session's run  20261104-080000-clean");
                Directory.Delete(alias);
                Directory.CreateSymbolicLink(alias, Path.Combine(dir, "20261104-080000-clean"));
                ExpectText(string.Join(",", RunPrune.RunFolders(alias)), Path.Combine(dir, "20261104-080000-clean"));
            }
            finally
            {
                Directory.Delete(alias);
            }

            var bulk = RunPrune.Plan(dir, 0, PruneScope.Bulk, DateTime.UtcNow, null);
            Expect(bulk.Single(r => r.Folder == solo).Targets.All(t => !t.EndsWith("profile")), "a linked profile is no target");
            RunPrune.Apply(RunPrune.Plan(dir, 0, PruneScope.All, DateTime.UtcNow, null));
            Expect(!Directory.Exists(solo), "--all removed the run folder");
            Expect(File.Exists(Path.Combine(outside, "data", "precious.bin")) && File.Exists(Path.Combine(outside, "run", Runs.Record)), "nothing a link points at was deleted");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    static void Arguments()
    {
        Expect(CliArguments.Validate(["prune"]) is null, "prune alone plans");
        Expect(CliArguments.Validate(["prune", "--root", "x", "--older-than", "3", "--media", "--apply"]) is null, "every prune flag");
        ExpectContains(CliArguments.Validate(["prune", "--older-than"]) ?? "", "--older-than needs a value");
        ExpectContains(CliArguments.Validate(["prune", "--force"]) ?? "", "valid arguments for prune: --root, --older-than, --media, --all, --apply");
    }
}
