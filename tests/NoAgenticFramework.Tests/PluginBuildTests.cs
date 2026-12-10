using System.Diagnostics;
using System.Security.Cryptography;
using NoAgenticFramework.Runner;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

internal static class PluginBuildTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("the plugin builds to the same bytes from two checkout paths at two commits, and after a comment-only edit", SameBytes),
    };

    static void SameBytes()
    {
        string game = GameDir();
        string temp = Path.Combine(Path.GetTempPath(), "no-agentic-plugin-build-" + Guid.NewGuid().ToString("N"));
        try
        {
            string a = Checkout(Path.Combine(temp, "a")), b = Checkout(Path.Combine(temp, "deeper", "checkout", "b"));
            string first = Build(a, game, "1111111111111111111111111111111111111111");
            string second = Build(b, game, "2222222222222222222222222222222222222222");
            Expect(second == first, $"another checkout path at another commit built {second}, not {first}");

            string plugin = Path.Combine(b, "src", "NoAgenticFramework", "Plugin.cs");
            File.WriteAllText(plugin, "/// <summary>A comment that moves every line below it.</summary>\n//\n" + File.ReadAllText(plugin));
            string edited = Build(b, game, "2222222222222222222222222222222222222222");
            Expect(edited == first, $"a comment-only edit built {edited}, not {first}");
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }

    /// <summary>
    /// NUCLEAR_OPTION_DIR, which Build.ps1 sets to the folder it built against, else the Steam library lookup on Windows.
    /// The plugin compiles against that folder's game and BepInEx assemblies, so a folder without them skips.
    /// </summary>
    static string GameDir()
    {
        string? given = Environment.GetEnvironmentVariable("NUCLEAR_OPTION_DIR");
        string game;
        if (given is not null)
        {
            game = Path.GetFullPath(given);
        }
        else
        {
            WindowsOnly("the plugin build needs a game folder, found through Steam or NUCLEAR_OPTION_DIR");
            try { game = Game.FindGameDir(null); }
            catch (HarnessException e) { throw new SkipException(e.Message); }
        }

        if (!File.Exists(Path.Combine(game, "NuclearOption_Data", "Managed", "Assembly-CSharp.dll"))) throw new SkipException($"no game assemblies in {game}");
        return File.Exists(Path.Combine(game, "BepInEx", "core", "BepInEx.dll")) ? game : throw new SkipException($"BepInEx 5 is not installed in {game}");
    }

    /// <summary>A copy of the plugin's sources, laid out as in the repo, with no bin, obj or git folder.</summary>
    static string Checkout(string root)
    {
        foreach (string project in new[] { "NoAgenticFramework", "Shared" })
        {
            string from = Path.Combine(RepoRoot, "src", project);
            foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(from, file);
                if (relative.Split(Path.DirectorySeparatorChar)[0] is "bin" or "obj") continue;
                string to = Path.Combine(root, "src", project, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
        }

        return root;
    }

    /// <summary>Builds the copy as Build.ps1 does, with SourceRevisionId standing for the commit the SDK reads from git, and hashes the DLL.</summary>
    static string Build(string root, string game, string commit)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in new[] { "build", Path.Combine(root, "src", "NoAgenticFramework", "NoAgenticFramework.csproj"), "-c", "Release", "-nologo", $"-p:GameDir={game}", $"-p:SourceRevisionId={commit}" })
        {
            start.ArgumentList.Add(arg);
        }

        using var build = Process.Start(start)!;
        var error = build.StandardError.ReadToEndAsync();
        string output = build.StandardOutput.ReadToEnd();
        build.WaitForExit();
        Expect(build.ExitCode == 0, $"plugin build in {root} failed: {output}{error.Result}");
        return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, "src", "NoAgenticFramework", "bin", "Release", "netstandard2.1", "NoAgenticFramework.dll"))));
    }
}
