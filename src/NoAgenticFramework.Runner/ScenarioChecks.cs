using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>A scenario-local check: a named check's <see cref="Condition.Read"/> plus the step's <c>args</c>.</summary>
public delegate Reading ScenarioCheck(TraceRecord sample, ConditionScope scope, JsonElement args);

/// <summary>
/// Scenario-local checks (decision 4): the C# files a scenario's <c>"checks"</c> names beside it, compiled by Roslyn at lint, so a
/// compile error is a lint error with the compiler's message. Every public static method of a public static class in them is a
/// check a <c>custom</c> condition calls by its name. They run in the runner, never in the game.
/// </summary>
public static class ScenarioChecks
{
    public const string Custom = "custom";
    public static readonly string[] Fields = { "name", "args" };
    const string Shape = "public static Reading <Name>(TraceRecord sample, ConditionScope scope, JsonElement args)";
    static readonly JsonElement NoArgs = JsonDocument.Parse("{}").RootElement;

    /// <summary>Each check by its method's name, with an error for a missing file, a compile error, or a public static method of another shape.</summary>
    public static IReadOnlyDictionary<string, ScenarioCheck> Compile(IReadOnlyList<string> files, string baseDir, List<string> errors)
    {
        var checks = new Dictionary<string, ScenarioCheck>();
        int before = errors.Count;
        errors.AddRange(files.Select(f => Path.GetFullPath(Path.Combine(baseDir, f))).Where(f => !File.Exists(f)).Select(f => "checks: no file " + f));
        if (files.Count == 0 || errors.Count > before)
        {
            return checks;
        }

        // The runtime's own assemblies and the one Shared/ is compiled into, so a check reads the trace with the framework's types.
        string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(p => Path.GetDirectoryName(p) == runtime)
            .Append(typeof(Condition).Assembly.Location).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("ScenarioChecks", files.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(baseDir, f)), path: f, encoding: System.Text.Encoding.UTF8)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using MemoryStream pe = new(), pdb = new();
        var emitted = compilation.Emit(pe, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
        if (!emitted.Success)
        {
            errors.AddRange(emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => "checks: " + d));
            return checks;
        }

        // The pdb puts the file and line into the stack of a check that throws.
        foreach (var method in Assembly.Load(pe.ToArray(), pdb.ToArray()).GetExportedTypes().Where(t => t.IsAbstract && t.IsSealed)
                     .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)).Where(m => !m.IsSpecialName))
        {
            string at = $"checks: {method.DeclaringType!.Name}.{method.Name}";
            if (Delegate.CreateDelegate(typeof(ScenarioCheck), method, throwOnBindFailure: false) is not ScenarioCheck check)
            {
                errors.Add($"{at} is public static but not a check: a check is {Shape}; make a helper private");
            }
            else if (!checks.TryAdd(method.Name, check))
            {
                errors.Add($"{at}: another check is already named {method.Name}");
            }
        }

        return checks;
    }

    /// <summary>A custom condition's body, <c>{ "name": "&lt;check&gt;", "args": ... }</c> with args optional; null, with an error, for any other or a name no check has.</summary>
    public static CustomCondition? Parse(JsonElement body, string at, IReadOnlyDictionary<string, ScenarioCheck> checks, List<string> errors)
    {
        if (body.ValueKind != JsonValueKind.Object || body.EnumerateObject().Any(p => !Fields.Contains(p.Name))
            || !body.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String)
        {
            errors.Add($"{at}: needs {{ \"name\": \"<check>\", \"args\": {{ ... }} }}, args optional (valid: {string.Join(", ", Fields)})");
            return null;
        }

        if (!checks.TryGetValue(name.GetString()!, out var check))
        {
            errors.Add($"{at}.name: \"{name.GetString()}\" is no check in the scenario's \"checks\" files (checks: {(checks.Count > 0 ? string.Join(", ", checks.Keys) : "none")})");
            return null;
        }

        return new CustomCondition(name.GetString()!, check, body.TryGetProperty("args", out var args) ? args.Clone() : NoArgs);
    }
}

/// <summary>
/// <c>{ "custom": { "name": "&lt;check&gt;", "args": ... } }</c>: a scenario-local check, read like a named check on each sample,
/// with the trace up to the sample's frame in its scope. A throw is the scenario's fault, so it ends the run INCONCLUSIVE setup.
/// </summary>
public sealed class CustomCondition(string name, ScenarioCheck check, JsonElement args) : Condition
{
    public override Reading Read(TraceRecord sample, ConditionScope scope)
    {
        try
        {
            return check(sample, scope.Through(sample), args);
        }
        catch (Exception e)
        {
            throw new ScenarioCheckException($"the scenario-local check {name} threw {e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n')[0].Trim()}");
        }
    }
}

/// <summary>A scenario-local check threw; the interpreter ends the run INCONCLUSIVE setup with this message.</summary>
public sealed class ScenarioCheckException(string message) : Exception(message);
