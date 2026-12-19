using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace NoAgenticFramework.Shared;

/// <summary>
/// <c>run --join</c>: a scenario half that joins a host another PC runs, as the game's own <c>-autoConnect</c> would, but on
/// the framework's word, once the menu has loaded. The target is a SteamID64 (17 digits: Steam networking) or
/// <c>&lt;address&gt;:&lt;port&gt;</c> (UDP), optionally followed by a space and the host's password; or <c>@&lt;file&gt;</c>, a
/// file that holds such a target, which the plugin waits for: it writes <c>&lt;file&gt;.menu</c> once the menu has loaded, so
/// whoever starts the host knows the client is ready to join, and joins once the file appears.
/// </summary>
public static class JoinRules
{
    public const string FilePrefix = "@";
    public const string MenuSuffix = ".menu";
    public const string Steam = "Steam", Udp = "UDP";

    /// <summary>The socket, address, port (0 over Steam) and password of a target, or the reason it is none.</summary>
    public static (string Socket, string Address, int Port, string? Password, string? Error) Parse(string text)
    {
        if (text.Trim().IndexOfAny(new[] { '\r', '\n' }) >= 0)
        {
            return ("", "", 0, null, "a join target is one line: the target, then optionally a space and the password");
        }

        var parts = text.Trim().Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return ("", "", 0, null, "an empty join target; give a SteamID64 or <address>:<port>, then optionally a password");
        }

        string? password = parts.Length > 1 ? parts[1].Trim() : null;
        if (password is { Length: > 0 } && password.StartsWith("-"))
        {
            return ("", "", 0, null, "a join password may not start with '-', which the game drops");
        }

        string address = parts[0];
        if (address.Length == SteamIdDigits && ulong.TryParse(address, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return (Steam, address, 0, password, null);
        }

        // An IPv6 address comes bracketed ([::1]:7777); the game's UDP connect takes it bare.
        int colon = address.LastIndexOf(':');
        string host = colon > 0 ? address.Substring(0, colon) : "";
        if (host.Length > 2 && host[0] == '[' && host[host.Length - 1] == ']')
        {
            host = host.Substring(1, host.Length - 2);
        }

        // The host is an IP address or a DNS name, so a stray line of text with a colon in it is no target.
        return Uri.CheckHostName(host) is UriHostNameType.IPv4 or UriHostNameType.IPv6 or UriHostNameType.Dns && int.TryParse(address.Substring(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is > 0 and < 65536
            ? (Udp, host, port, password, null)
            : ("", "", 0, null, $"join target {address} is neither a SteamID64 ({SteamIdDigits} digits) nor <address>:<port>");
    }

    /// <summary>
    /// The target an address file holds once it has settled, or null to keep waiting: the same bytes on two reads in a row
    /// that decode (a UTF-8 or UTF-16 byte order mark honoured) and parse as a target. An empty, half-written or unparsable
    /// file is never final, so a writer that is slow or truncates first costs a poll, not the run.
    /// </summary>
    public static string? Settled(byte[]? previous, byte[] current)
    {
        if (previous is null || current.Length == 0 || !previous.AsSpan().SequenceEqual(current))
        {
            return null;
        }

        string text = Decode(current);
        return Parse(text).Error is null ? text : null;
    }

    /// <summary>
    /// One poll of the address file: <paramref name="read"/> is its bytes, or null when the poll could not read it (missing,
    /// or a read error), which forgets the previous read, so the first read after a gap is never the second matching one.
    /// </summary>
    public static string? Poll(ref byte[]? previous, byte[]? read)
    {
        string? settled = read is null ? null : Settled(previous, read);
        previous = read;
        return settled;
    }

    /// <summary>The largest file the runner takes for an address file: a target and a password are a few dozen bytes.</summary>
    public const int MaxAddressFileBytes = 1024;

    /// <summary>Whether bytes could be an address file's: empty (nothing written yet) or a target, decoded as the plugin decodes them.</summary>
    public static bool IsAddressFileBody(byte[] bytes) =>
        bytes.Length <= MaxAddressFileBytes && (Decode(bytes).Length == 0 || Parse(Decode(bytes)).Error is null);

    static string Decode(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd().Trim();
    }

    public const string SteamHostRestartRefusal = "restart is refused on a --steam-mp host: the game restarts in offline single player and drops every client";

    /// <summary>Why a joined client refuses a command, or null: its game runs the host's mission on the host's clock, as a group client's does.</summary>
    public static string? Refusal(string command) => command switch
    {
        CommandNames.Time => "time is refused on a --join client: its game runs on the host's clock, so a paused or sped-up client would drift from the host",
        CommandNames.Freeze or CommandNames.Unfreeze => $"{command} is refused on a --join client: its game runs on the host's clock, so a frozen client would drift from the host",
        CommandNames.Restart => "restart is refused on a --join client: the game's Restart Mission re-hosts as offline single player and leaves the host's game",
        CommandNames.Spawn => "spawn runs on the host only, which owns the world",
        _ => null,
    };

    /// <summary>
    /// The plugin's log line, logged as a warning, when the host a joined client is playing with closes its connection (Mirage's
    /// RemoteConnectionClosed), as a host does when its run ends before the client's, and when it kicks the client: neither is
    /// a failure of this client, so it is no error. A refused or failed join, or a connection that timed out, still quits with
    /// an error.
    /// </summary>
    public const string HostEnded = "Join: the host closed this client's connection";

    /// <summary>
    /// Why a joined client's run stopped when its game exited, when its framework log says the host closed the connection
    /// (<see cref="HostEnded"/>): a <c>setup:</c> stop, since a host scenario that ends before its clients ends their runs, and a
    /// kick shows in the host's own run. Null otherwise, and the exit stays the harness stop it always was.
    /// </summary>
    public static string? HostEndedStop(IEnumerable<(string Source, string Text)> log, double t) =>
        log.Any(r => r.Source == Protocol.PluginName && r.Text.StartsWith(HostEnded, StringComparison.Ordinal))
            ? $"setup: the host closed this client's connection at t={t.ToString("#,0.##", CultureInfo.InvariantCulture)}: its run ended first, or it kicked this client (the host's net.error_kicks counts its error-rate kicks); end a host scenario after its clients, with a last wait for net.connections to drop to 1"
            : null;

    /// <summary>What run.json records of a join: "file" for an @file, else the socket; never the address, the file's path or a password.</summary>
    public static string RecordKind(string join) => join.StartsWith(FilePrefix, StringComparison.Ordinal) ? "file" : Parse(join).Socket;

    /// <summary>A SteamID64 is 17 digits; any other all-digit string is no Steam target.</summary>
    const int SteamIdDigits = 17;
}
