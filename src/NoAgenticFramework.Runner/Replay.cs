using System.Security.Cryptography;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

internal static class Replay
{
    static ScenarioException Refuse(string why) => new([$"replay refused: {why}"]);

    public static string Fingerprint(Scenario scenario)
    {
        static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        return Hash(scenario.SourceFile!) + (scenario.BuiltIn ? "" : Hash(scenario.MissionFile));
    }

    public static (Scenario Scenario, RunOptions Options) Load(string folder, string? install, RunOptions options, Func<string, RunOptions, Scenario> load)
    {
        try
        {
            using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, Runs.Record)));
            var run = record.RootElement;
            if (!run.TryGetProperty("seed", out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int seed) || seed < 0)
                throw Refuse("the source needs --seed");
            if (run.GetProperty("launch_kind").GetString() != "run" || run.GetProperty("input").GetString() != "locked"
                || !run.TryGetProperty("replay_ready", out var ready) || !ready.GetBoolean())
                throw Refuse("use a completed offline run with one seed pin, no takeover, no recording errors and no extra game arguments");
            if (install is null || run.GetProperty("game_build").GetString() is not { } build
                || build is "unknown (unknown)" or "unknown ()" || build != Game.Build(install))
                throw Refuse("the game build is unknown or differs from the source; use --game-dir to select the original installation");
            var artifacts = run.GetProperty("artifacts").GetProperty("own");
            if (artifacts.GetProperty("runner").GetProperty("sha256").GetString() != ArtifactManifest.Identify(typeof(Replay).Assembly.Location).Sha256
                || artifacts.GetProperty("framework").GetProperty("sha256").GetString() != ArtifactManifest.Identify(Program.FrameworkDll).Sha256)
                throw Refuse("the runner or plugin differs from the source build");
            if (!SpeedPlan.TryParse(run.GetProperty("replay_speed").GetRawText(), out var speed))
                throw Refuse("invalid source speed");
            options = options with
            {
                Seed = seed, Speed = new SpeedFlag(speed, "replay"), Headless = run.GetProperty("headless").GetBoolean(),
                Potato = run.GetProperty("potato").GetBoolean(), Units = run.GetProperty("units").GetString(),
                NoRawInput = !run.GetProperty("game_args").EnumerateArray().Any(a => a.GetString() == "-rawinput"),
            };
            if (run.TryGetProperty("replay_window", out var window))
            {
                if (window.EnumerateArray().Select(n => n.GetInt32()).ToArray() is not [> 0 and var width, > 0 and var height])
                    throw Refuse("invalid source window size");
                options = options with { Window = (width, height) };
            }
            string path = run.GetProperty("scenario_file").GetString()!;
            if (ScenarioFile.ParseRoot(File.ReadAllText(path)).TryGetProperty("checks", out var checks) && checks.GetArrayLength() != 0)
                throw Refuse("scenario-local C# checks can change outside the scenario file");
            var scenario = load(path, options);
            if (scenario.Tier != Profile.Clean || scenario.Plugins.Count != 0 || scenario.Peers.Count != 0)
                throw Refuse("use clean single player without mods: the seed does not control mod code");
            if (run.GetProperty("scenario_hash").GetString() != Fingerprint(scenario))
                throw Refuse("the scenario or mission changed since the source run");
            var steps = Stamp(scenario.Steps, File.ReadLines(Path.Combine(folder, StepStamps.ReplayFile)));
            return (scenario with { Steps = steps }, options);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException or IOException or UnauthorizedAccessException)
        {
            throw Refuse($"cannot read the source run: {e.Message}");
        }
    }

    internal static Step[] Stamp(IReadOnlyList<Step> steps, IEnumerable<string> lines)
    {
        var result = steps.ToArray();
        using var rows = lines.GetEnumerator();
        long last = 0;
        int count = 0;
        var marks = new HashSet<string>();
        for (int i = 0; i < result.Length; i++)
        {
            var step = result[i];
            if (!StepStamps.Recorded(step.Kind, step.Args)) continue;
            string[] args = step.Args.Where(a => !a.StartsWith(CommandArgs.AtStep + "=", StringComparison.Ordinal)).ToArray();
            if (step.Kind == CommandNames.Mark && !marks.Add(args.Single()))
                throw Refuse("give each mark a unique label so a queued mark cannot reset an earlier since check");
            if (!CommandNames.Stamped.Contains(step.Kind)) throw Refuse($"{step.Kind} cannot run on a physics step");
            if (StepStamps.Refusal(step.Kind, args.Select(a => a.Split('=')[0])) is { } why) throw Refuse(why);
            if (++count > StepStamps.Limit) throw Refuse($"at most {StepStamps.Limit} commands can be queued together");
            if (!rows.MoveNext()) throw Refuse($"missing {step.Kind} in {StepStamps.ReplayFile}");
            using var row = JsonDocument.Parse(rows.Current);
            var command = row.RootElement;
            if (command.GetProperty("name").GetString() != step.Kind || !command.GetProperty("args").EnumerateArray().Select(a => a.GetString()).SequenceEqual(args))
                throw Refuse($"command {count} does not match the scenario's {step.Kind}");
            if (command.GetProperty("at_step").ValueKind == JsonValueKind.Null || args.Length == step.Args.Count)
                throw Refuse($"{step.Kind} ran between physics steps; record it with at_step=next");
            long at = command.GetProperty("at_step").GetInt64();
            if (at < 1 || at < last || command.GetProperty("step").GetInt64() != at) throw Refuse($"invalid physics step for command {count}");
            result[i] = step with { Args = [.. args, $"{CommandArgs.AtStep}={at}"], Replayed = true };
            last = at;
        }
        if (rows.MoveNext()) throw Refuse("the log has commands outside the scenario");
        return result;
    }
}
