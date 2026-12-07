using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsLogonOracle;

/// <summary>
/// The genuine short session (RS-H34 item 3). `client &lt;port&gt;` drives the
/// UNCHANGED client transport (`Allegiance.Core.Transport.TcpTransport` plus
/// `LogonRequest.Encode`) against any listener and prints the message stream it
/// received. `server` boots the unchanged C# server on a real TCP port and runs
/// the same client against it in-process. The Rust harness
/// (`examples/logon_serve`) serves the same stream from `session::logon`; the
/// Python driver compares the two after normalising the named per-run field
/// (the PING echo's server time).
/// </summary>
internal static class Live
{
    private static readonly HashSet<ushort> Observed = [2, 3, 10, 11, 35, 42, 124, 211];

    private sealed class Client : ITransportSite
    {
        private readonly TcpTransport _transport;
        private readonly ConcurrentQueue<(ushort Fmid, string Hex)> _frames = new();

        public Client() => _transport = new TcpTransport(this);

        public void Connect(ushort port) => _transport.Join("127.0.0.1", port, "LivePilot");

        public void Send(byte[] message) =>
            _transport.Send(ConnectionId.Server, FedPacket.Pack(new[] { message }), guaranteed: true);

        public int Count(ushort fmid) => _frames.Count(f => f.Fmid == fmid);

        public JsonArray Dump()
        {
            var array = new JsonArray();
            foreach (var (fmid, hex) in _frames)
                if (Observed.Contains(fmid))
                    array.Add(new JsonObject { ["fmid"] = (int)fmid, ["hex"] = hex });
            return array;
        }

        public void OnPeerJoined(ConnectionId id, string name) { }
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }

        public void OnReceive(ConnectionId from, ReadOnlySpan<byte> data)
        {
            byte[][] messages;
            try { messages = FedPacket.Unpack(data); }
            catch (FedCrcException) { return; }
            foreach (var message in messages)
            {
                ushort fmid;
                try { fmid = FedMessageHeader.Read(message).Fmid; }
                catch (ArgumentException) { continue; }
                _frames.Enqueue((fmid, Convert.ToHexString(message).ToLowerInvariant()));
            }
        }

        public void Dispose() => _transport.Shutdown();
    }

    public static int ClientMode(string portText, TextWriter stdout)
    {
        var client = new Client();
        client.Connect(ushort.Parse(portText));
        RunSession(client);
        stdout.Write(Program.Print(client.Dump()));
        stdout.Flush();
        client.Dispose();
        return 0;
    }

    public static int Server(TextWriter stdout)
    {
        JsonNode config = new JsonObject
        {
            ["maps"] = new JsonArray(),
            ["missions"] = new JsonArray(new JsonObject
            {
                ["cookie"] = 1,
                ["over"] = false,
                ["password"] = "",
                ["sides"] = new JsonArray(
                    new JsonObject { ["id"] = 0, ["civId"] = 1, ["name"] = "Alpha",
                        ["rgba"] = new JsonArray(1060945085, 1059102881, 0, 1065353216) },
                    new JsonObject { ["id"] = 1, ["civId"] = 3, ["name"] = "Bravo",
                        ["rgba"] = new JsonArray(0, 1057655435, 1062853082, 1065353216) }),
            }),
        };
        using var server = Program.Boot(config);
        if (server.BoundPort == 0) throw new InvalidOperationException("server did not bind a port");
        // The production server drains transport events and dispatches inbound
        // packets on the sim thread; pump it like a live server would.
        var running = 1;
        var pump = new Thread(() =>
        {
            while (Volatile.Read(ref running) == 1)
            {
                try { server.TickSim(); } catch (Exception e) { Console.Error.WriteLine($"[live] tick: {e.Message}"); }
                Thread.Sleep(5);
            }
        }) { IsBackground = true };
        pump.Start();
        var client = new Client();
        try
        {
            client.Connect(server.BoundPort);
            RunSession(client);
        }
        finally
        {
            Volatile.Write(ref running, 0);
            pump.Join(2000);
        }
        stdout.Write(Program.Print(client.Dump()));
        stdout.Flush();
        client.Dispose();
        return 0;
    }

    /// <summary>The unchanged client's short session: logon, wait for the ack,
    /// ping twice across the throttle interval, then a graceful logoff.</summary>
    private static void RunSession(Client client)
    {
        var request = new LogonRequest
        {
            CharacterName = "LivePilot",
            FedsrvVer = LogonRequest.MsgVer,
            Time = 100,
            DwCookie = uint.MaxValue,
            CrcFileList = -1,
        };
        client.Send(request.Encode());
        WaitUntil(() => client.Count(LogonAck.Fmid) > 0, 5000);
        client.Send(new Ping { TimeClient = 1, TimeServer = 0, Fmg = 0 }.Encode());
        Thread.Sleep(1100);
        client.Send(new Ping { TimeClient = 2, TimeServer = 0, Fmg = 0 }.Encode());
        try { WaitUntil(() => client.Count(Ping.Fmid) >= 2, 3000); }
        catch (TimeoutException)
        {
            Console.Error.WriteLine($"[live] frames so far: {client.Dump().ToJsonString()}");
            throw;
        }
        Thread.Sleep(100);
        client.Send(new Logoff().Encode());
        try { WaitUntil(() => client.Count(Logoff.Fmid) >= 1, 3000); }
        catch (TimeoutException)
        {
            Console.Error.WriteLine($"[live] frames so far: {client.Dump().ToJsonString()}");
            throw;
        }
        Thread.Sleep(150);
    }

    private static void WaitUntil(Func<bool> condition, int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > milliseconds)
                throw new TimeoutException("client stream did not arrive");
            Thread.Sleep(5);
        }
    }
}
