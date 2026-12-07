using Allegiance.Core.Transport;

namespace RsWsOracle;

/// <summary>
/// The unchanged production WS client (<see cref="WebSocketTransport"/>, the
/// desktop/browser path used by the existing tests) performing a real opening
/// handshake against a caller-supplied endpoint. No client code is modified.
/// </summary>
internal static class Client
{
    private sealed class Site : ITransportSite
    {
        public void OnPeerJoined(ConnectionId id, string name) { }
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }
        public void OnReceive(ConnectionId from, ReadOnlySpan<byte> data) { }
    }

    public static int Run(string[] args)
    {
        ushort port = ushort.Parse(args[1]);
        string? origin = args.Length > 2 ? args[2] : "http://localhost";
        using var client = new WebSocketTransport(new Site(),
            WebSocketEndpoint.FromConfiguration($"ws://127.0.0.1:{port}/game"), origin);
        try
        {
            client.Join("127.0.0.1", port, "rs-h30-pilot");
            Console.WriteLine($"connected={client.IsConnected} protocol={client.ProtocolName}");
            return 0;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Console.WriteLine($"connected=False error={error.GetType().Name}");
            return 1;
        }
        finally { client.Shutdown(); }
    }
}
