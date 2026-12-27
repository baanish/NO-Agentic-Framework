using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// One game process of a run: a single-player run's only one (no name, in the run folder itself), or a peer of a private
/// loopback group in <c>&lt;run&gt;/peers/&lt;name&gt;/</c> with its own profile, player.log, trace and command port. A bare peer
/// runs no plugin and has no command port: its trace is the runner's (<see cref="GroupRun.TickBare"/>).
/// </summary>
public sealed class RunPeer(PeerSpec spec, string dir)
{
    public PeerSpec Spec { get; } = spec;
    public string Name => Spec.Name;
    public bool Bare => Spec.Bare;
    public bool NeedsLog => Game is not null && !Bare;
    public string Dir { get; } = dir;
    public TraceFile Trace { get; } = new(Path.Combine(dir, Protocol.TraceFileName));
    public Channel? Channel { get; set; }
    public Process? Game { get; set; }

    /// <summary>The watch over the player's PlayerPrefs from its launch until its game has shown that it keeps to its private copy, else null.</summary>
    internal PrefsGuard? Prefs { get; set; }

    /// <summary>How long its launch waited before it could start its game, for the launches of other runs, which is no part of the scenario's timeout.</summary>
    public TimeSpan LaunchWait { get; set; }

    /// <summary><see cref="GameExit.Killed"/> once the runner has killed its game before the run's end stops it, else null.</summary>
    public string? ExitCause { get; set; }

    /// <summary>The plugins entries as placed in this peer's profile.</summary>
    public IReadOnlyList<PluginEntry> Entries { get; set; } = new List<PluginEntry>();

    /// <summary>What its ready gate found: log source and stack-frame prefixes of each plugin under test and of every loaded plugin, and the story's line per plugin under test.</summary>
    public List<(string Source, string Guid, string[] FramePrefixes)> UnderTest { get; } = new();
    public List<(string Source, string Guid, string[] FramePrefixes)> Loaded { get; } = new();
    public List<string> PluginLines { get; } = new();

    /// <summary>The log BepInEx writes for its game; empty for a bare peer, whose trace holds its whole player.log.</summary>
    public string BepInExLog { get; set; } = "";

    /// <summary>What <see cref="BepInExLog"/> held when its ready gate passed (<see cref="StartupLines"/>).</summary>
    public IReadOnlyList<TraceRecord>? Startup { get; set; } = [];

    /// <summary>A log record's first line, its source ending at the first "]" with no "[" of its own open: "[Dev] My Mod" is one name.</summary>
    static readonly Regex PairedBrackets = new(@"^\[(Fatal|Error|Warning|Message|Info|Debug)\s*:\s*((?:[^\[\]]|(?<open>\[)|(?<-open>\]))*?(?(open)(?!)))\] ?(.*)$");

    /// <summary>
    /// This session's lines in <paramref name="log"/>, a LogOutput.log, as log records at t 0, the game's own from Error up as
    /// the trace keeps them; null unless the framework's line there names <paramref name="runDir"/>, since with AppendLog on
    /// the file opens with earlier sessions, and a log BepInEx couldn't open for this one still holds the last. Null too when
    /// one of <paramref name="sources"/>, the names a check may give, doesn't read back from a line, or a line that opens as a
    /// record's has no source that ends, since such lines would pass for absent.
    /// A last line still being written is left out: the trace has it.
    /// </summary>
    internal static List<TraceRecord>? StartupLines(string log, string runDir, IEnumerable<string> sources)
    {
        if (sources.Any(s => Verdict.ParseBepInExLog($"[Info   :{s}] x", PairedBrackets) is not [var line] || line.Source != s))
        {
            return null;
        }

        var lines = Verdict.ParseBepInExLog(log[..(log.LastIndexOf('\n') + 1)].TrimEnd(), PairedBrackets);
        lines.RemoveRange(0, lines.FindLastIndex(l => l.Source == "BepInEx" && l.Text.TrimEnd() == "Chainloader started") + 1);
        return !lines.Any(l => l.Source == Protocol.PluginName && l.Text.TrimEnd() == "Active, run folder " + runDir)
            || lines.Any(l => Regex.IsMatch(l.Text, @"\n\[(Fatal|Error|Warning|Message|Info|Debug)\s*:")) ? null
            : lines.Where(l => l.Source != "Unity Log" || l.Level is "Error" or "Fatal").Select(l => new TraceRecord
            {
                Kind = RecordKinds.Log,
                Fields = new Dictionary<string, object> { [RecordFields.Level] = l.Level, [RecordFields.Source] = l.Source, [RecordFields.Text] = l.Text },
            }).ToList();
    }

    /// <summary>Its trace's time when its ready gate passed, from which a key press in its window counts against the run.</summary>
    public double ReadyT { get; set; }

    public bool Minimized { get; set; }

    /// <summary>Its window is in its cell of the group's grid (<see cref="WindowLayout.TiledClient"/>).</summary>
    public bool Placed { get; set; }

    public PeerAudio Audio { get; } = new();

    internal long LogOffset;
    internal double NextSampleT;
}

/// <summary>
/// The runner's side of decision 11's private loopback group: the peers and their launch arguments, peer.json, the outside
/// check of the game port's binds, and a bare peer's trace.
/// </summary>
public static class GroupRun
{
    /// <summary>A single-player run's one peer, in the run folder; or a group's, the host first, each in <c>peers/&lt;name&gt;</c>.</summary>
    public static List<RunPeer> Peers(Scenario scenario, string runDir) => scenario.Peers.Count == 0
        ? new() { new RunPeer(new PeerSpec("", GroupRules.Host, scenario.Tier, scenario.Plugins, scenario.Config), runDir) }
        : scenario.Peers.Select(p => new RunPeer(p, Directory.CreateDirectory(Path.Combine(runDir, "peers", p.Name)).FullName)).ToList();

    /// <summary>
    /// Why a group run refuses <c>--resolution</c>, or null: two or more windowed peers tile the host monitor's work area, so
    /// the size would be dropped. A group whose only windowed peer is the host takes it.
    /// </summary>
    public static string? ResolutionRefusal(Scenario scenario, (int Width, int Height)? resolution) =>
        scenario.Peers.Count(p => !p.Headless) is var windowed and > 1 && resolution is not null
        ? $"--resolution sizes one game's window, but this group's {windowed} windowed peers tile the monitor's work area, one cell per peer; drop --resolution, or give every client \"headless\": true"
        : null;

    internal static string? SteamRefusal(bool group, bool steam) => group && steam
        ? "--steam cannot be combined with scenario peers: Steam starts one copy of the game per account; run the group without it"
        : null;

    internal static string? SpeedRefusal(bool group, SpeedChoice speed) => group && speed.Speed > 1
        ? $"a group refuses time, so {speed.Why} cannot speed it up; drop it or run with --realtime"
        : null;

    /// <summary>The arguments that make a peer the group's host, on loopback UDP (LagUdp with <c>"lag"</c>), or one of its
    /// clients, with the run token as password.</summary>
    public static string[] NetArgs(RunPeer peer, string mission, int port, string token, bool lag) => peer.Spec.Role == GroupRules.Host
        ? ["-autoHost", "-mission", mission, "-state", "Multiplayer", "-socket", lag ? GroupRules.LagUdp : GroupRules.Udp, "-port", $"{port}"]
        : ["-autoConnect", GroupRules.BindAddress, token, "-port", $"{port}"];

    /// <summary>peer.json, which turns a framework peer's gate into the group's (<see cref="GroupRules.Gate"/>).</summary>
    public static void WritePeerFile(RunPeer peer, string token, int port, int peers, (double? LatencyMs, double? Drop)? lag) =>
        File.WriteAllText(Path.Combine(peer.Dir, GroupRules.PeerFile), JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            [GroupRules.Name] = peer.Name, [GroupRules.Role] = peer.Spec.Role, [GroupRules.Token] = token, [GroupRules.Port] = port, [GroupRules.Peers] = peers,
            [GroupRules.LatencyMs] = lag?.LatencyMs, [GroupRules.Drop] = lag?.Drop,
        }));

    /// <summary>A UDP port nothing holds on loopback right now: an ephemeral one, far from the game's default 7777.</summary>
    public static int FreeUdpPort()
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
    }

    /// <summary>
    /// The address of every UDP socket on the game port, from the system's own tables, whichever process holds it. The host's
    /// dual-stack socket on ::ffff:127.0.0.1 reads as 127.0.0.1, and the stock bind on every interface as 0.0.0.0 and ::.
    /// </summary>
    public static List<string> PortBinds(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Where(e => e.Port == port).Select(e => e.Address.ToString()).ToList();

    /// <summary>The game port held on any address but the bind patch's, which kills the group; null while it is held on loopback alone or not at all.</summary>
    public static string? OutsideBind(int port) => PortBinds(port).FirstOrDefault(a => a != GroupRules.BindAddress) is { } outside
        ? $"the game port is bound on {outside}:{port}, not on {GroupRules.BindAddress}:{port} alone" : null;

    /// <summary>
    /// A bare peer's trace, written by the runner since no framework runs in it: each new line of its player.log as a log
    /// record, then a sample of <see cref="GroupRules.PeerAlive"/> ten times a second, both on wall seconds since the group's
    /// launch, so a step reads a bare peer as it reads any other.
    /// </summary>
    public static void TickBare(RunPeer peer, DateTime start)
    {
        double t = Math.Round((DateTime.UtcNow - start).TotalSeconds, 2);
        string log = Path.Combine(peer.Dir, Runs.PlayerLog);
        if (t < peer.NextSampleT || !File.Exists(log))
        {
            return;
        }

        peer.NextSampleT = t + 1.0 / Protocol.TraceHz;
        var records = new List<string>();
        using (var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var bytes = new byte[Math.Max(0, stream.Length - peer.LogOffset)];
            stream.Position = peer.LogOffset;
            stream.ReadExactly(bytes);
            int end = Array.LastIndexOf(bytes, (byte)'\n');
            peer.LogOffset += end + 1;
            records.AddRange(System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Max(0, end)).Split('\n').Where(l => l.Trim().Length > 0)
                .Select(line => JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    [RecordFields.Kind] = RecordKinds.Log, [RecordFields.SimTime] = t, [RecordFields.Level] = "Info", [RecordFields.Source] = Runs.PlayerLog,
                    [RecordFields.Text] = line.TrimEnd('\r'),
                })));
        }

        records.Add(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            [RecordFields.Kind] = RecordKinds.Sample, [RecordFields.SimTime] = t, [GroupRules.Peer] = new Dictionary<string, bool> { [SampleFields.Alive] = !peer.Game!.HasExited },
        }));
        File.AppendAllLines(Path.Combine(peer.Dir, Protocol.TraceFileName), records);
    }
}
