using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsTeamOracle;

/// <summary>
/// The genuine session (RS-H54 item 3). `client &lt;port&gt;` drives the
/// UNCHANGED client transport (`Allegiance.Core.Transport.TcpTransport` plus the
/// shipped `LogonRequest`/`PositionReq`/`MissionParamsMsg` codecs): two clients
/// log on, pick different sides, receive the join burst, then the first changes
/// a mission parameter (the concession goal + the per-team cap) exactly as the
/// shipped game-settings screen would re-send the block it read from
/// MISSIONDEF. `server &lt;fixture&gt;` boots the unchanged C# server on a real TCP
/// port and runs the same two clients in-process. The Rust harness
/// (`examples/team_serve`) serves the same stream from `session::team`; the
/// Python driver compares the two after normalising the named per-run fields.
/// </summary>
internal static class Live
{
    private sealed class Client : ITransportSite
    {
        private readonly TcpTransport _transport;
        private readonly ConcurrentQueue<(ushort Fmid, string Hex)> _frames = new();

        public Client() => _transport = new TcpTransport(this);

        public ushort Port { get; private set; }

        public void Connect(string host, ushort port, string name)
        {
            Port = port;
            _transport.Join(host, port, name);
        }

        public void Send(byte[] message) =>
            _transport.Send(ConnectionId.Server, FedPacket.Pack(new[] { message }), guaranteed: true);

        public int Count(ushort fmid) => _frames.Count(f => f.Fmid == fmid);

        public byte[]? First(ushort fmid) =>
            _frames.Where(f => f.Fmid == fmid).Select(f => Convert.FromHexString(f.Hex))
                .FirstOrDefault();

        public JsonArray Dump()
        {
            var array = new JsonArray();
            foreach (var (fmid, hex) in _frames)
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

    public static int ClientMode(string portText, string ignored, TextWriter stdout)
    {
        var port = ushort.Parse(portText);
        var output = RunScenario("127.0.0.1", port);
        stdout.Write(Program.Print(output));
        stdout.Flush();
        return 0;
    }

    public static int Server(string fixturePath, TextWriter stdout)
    {
        JsonNode root = Program.Parse(fixturePath);
        using var server = Program.Boot(root["config"]!);
        if (server.BoundPort == 0) throw new InvalidOperationException("server did not bind a port");
        var running = 1;
        var pump = new Thread(() =>
        {
            while (Volatile.Read(ref running) == 1)
            {
                try { server.TickSim(); }
                catch (Exception e) { Console.Error.WriteLine($"[live] tick: {e.Message}"); }
                Thread.Sleep(5);
            }
        }) { IsBackground = true };
        pump.Start();
        JsonObject output;
        try
        {
            output = RunScenario("127.0.0.1", server.BoundPort);
        }
        finally
        {
            Volatile.Write(ref running, 0);
            pump.Join(2000);
        }
        stdout.Write(Program.Print(output));
        stdout.Flush();
        return 0;
    }

    /// <summary>Two unchanged clients: A takes side 0, B side 1, both wait for
    /// their launch burst, then A re-sends the MISSIONDEF params block with the
    /// concession goal and a smaller per-team cap.</summary>
    private static JsonObject RunScenario(string host, ushort port)
    {
        var a = new Client();
        var b = new Client();
        try
        {
            a.Connect(host, port, "TeamPilotA");
            SendLogon(a, "TeamPilotA");
            WaitUntil(() => a.Count(LogonAck.Fmid) > 0, 8000);
            a.Send(new PositionReq { SideId = 0 }.Encode());
            WaitUntil(() => a.Count(GameState.Fmid) > 0, 8000);

            b.Connect(host, port, "TeamPilotB");
            SendLogon(b, "TeamPilotB");
            WaitUntil(() => b.Count(LogonAck.Fmid) > 0, 8000);
            b.Send(new PositionReq { SideId = 1 }.Encode());
            WaitUntil(() => b.Count(GameState.Fmid) > 0, 8000);

            // A changes a mission parameter: the shipped client re-sends the
            // whole MissionParams block it read out of MISSIONDEF with the
            // user's edits applied (newgamescreen.cpp:968-1130).
            var def = a.First(MissionDef.Fmid) ?? throw new InvalidOperationException("no MISSIONDEF");
            var decoded = MissionDef.Decode(def);
            var parameters = decoded.Params!;
            parameters.NMaxPlayersPerTeam = 2;
            parameters.IGoalConquestPercentage = 100;
            int before = a.Count(MissionDef.Fmid);
            a.Send(parameters.Encode());
            WaitUntil(() => a.Count(MissionDef.Fmid) > before, 8000);
            WaitUntil(() => b.Count(MissionDef.Fmid) > 2, 8000);
            Thread.Sleep(200);
            return new JsonObject { ["a"] = a.Dump(), ["b"] = b.Dump() };
        }
        finally
        {
            a.Dispose();
            b.Dispose();
        }
    }

    private static void SendLogon(Client client, string name)
    {
        client.Send(new LogonRequest
        {
            CharacterName = name,
            FedsrvVer = LogonRequest.MsgVer,
            Time = 100,
            DwCookie = uint.MaxValue,
            CrcFileList = -1,
        }.Encode());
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
