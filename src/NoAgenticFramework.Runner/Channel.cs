using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// Client for the game's ServerRemoteCommands (decision 3): one TCP connection per command, a 4-byte little-endian
/// length and the JSON <c>{name, arguments}</c> out, then a 4-byte status, a 4-byte length and the body back.
/// </summary>
public class Channel(int port)
{
    const int Success = 2000;
    const int MaxCommandBytes = 2048;

    static byte[] Request(string command, IReadOnlyList<string> args) =>
        JsonSerializer.SerializeToUtf8Bytes(new { name = Protocol.CommandPrefix + command, arguments = args });

    internal static string? SizeError(string command, IReadOnlyList<string> args)
    {
        int size = Request(command, args).Length;
        return size > MaxCommandBytes ? $"{command}: {size} UTF-8 bytes, the game accepts at most {MaxCommandBytes}" : null;
    }

    public int Port { get; } = port;

    /// <summary>Sends <c>agentic.&lt;command&gt;</c> and returns its JSON reply. Throws IOException on anything but a reply.</summary>
    public virtual JsonElement Send(string command, IReadOnlyList<string> args, int timeoutMs = 15000)
    {
        using var client = new TcpClient { ReceiveTimeout = timeoutMs, SendTimeout = timeoutMs, NoDelay = true };
        try
        {
            client.Connect(IPAddress.Loopback, Port);
        }
        catch (SocketException e)
        {
            throw new IOException($"can't connect to the game on port {Port}: {e.SocketErrorCode}", e);
        }

        using var stream = client.GetStream();
        byte[] json = Request(command, args);
        stream.Write(BitConverter.GetBytes(json.Length));
        stream.Write(json);

        var head = new byte[8];
        stream.ReadExactly(head);
        int status = BitConverter.ToInt32(head, 0), length = BitConverter.ToInt32(head, 4);
        var body = new byte[length];
        stream.ReadExactly(body);
        if (status != Success)
        {
            throw new IOException($"{command}: the game answered status {status} {Encoding.UTF8.GetString(body)}");
        }

        return JsonDocument.Parse(body).RootElement.Clone();
    }

    /// <summary>A loopback port nothing listens on right now, for <c>-ServerRemoteCommands</c>.</summary>
    public static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
