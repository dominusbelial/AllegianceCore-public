using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsSocialOracle;

/// <summary>
/// The genuine session (RS-H55 item 3). Two UNCHANGED clients
/// (`Allegiance.Core.Transport.TcpTransport` plus the shipped
/// `LogonRequest`/`PositionReq`/`ChatMessage`/`Vote`/`PlayerReady` codecs) log
/// on, take the same side, chat (everyone/team/whisper), start a `#resign`
/// ballot and vote on it, then mark ready. `client &lt;port&gt;` drives them
/// against the Rust harness; `server &lt;fixture&gt;` boots the unchanged C#
/// server on a real TCP port and runs the same clients in-process.
/// </summary>
internal static class Live
{
    private sealed class Client : ITransportSite
    {
        private readonly TcpTransport _transport;
        private readonly ConcurrentQueue<(ushort Fmid, string Hex)> _frames = new();

        public Client() => _transport = new TcpTransport(this);

        public void Connect(string host, ushort port, string name) =>
            _transport.Join(host, port, name);

        public void Send(byte[] message) =>
            _transport.Send(ConnectionId.Server, FedPacket.Pack(new[] { message }), guaranteed: true);

        public int Count(ushort fmid) => _frames.Count(f => f.Fmid == fmid);

        public List<byte[]> Frames(ushort fmid) =>
            _frames.Where(f => f.Fmid == fmid).Select(f => Convert.FromHexString(f.Hex)).ToList();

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

    public static int ClientMode(string portText, TextWriter stdout)
    {
        var output = RunScenario("127.0.0.1", ushort.Parse(portText));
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

    private static JsonObject RunScenario(string host, ushort port)
    {
        var a = new Client();
        var b = new Client();
        try
        {
            a.Connect(host, port, "SocPilotA");
            SendLogon(a, "SocPilotA");
            WaitUntil(() => a.Count(LogonAck.Fmid) > 0, 8000);
            a.Send(new PositionReq { SideId = 0 }.Encode());
            WaitUntil(() => a.Count(GameState.Fmid) > 0, 8000);

            b.Connect(host, port, "SocPilotB");
            SendLogon(b, "SocPilotB");
            WaitUntil(() => b.Count(LogonAck.Fmid) > 0, 8000);
            // B takes the other side first (the join bursts H53/H54 validate),
            // then switches to A's side so a same-side whisper is reachable.
            b.Send(new PositionReq { SideId = 1 }.Encode());
            WaitUntil(() => b.Count(GameState.Fmid) > 0, 8000);
            b.Send(new PositionReq { SideId = 0 }.Encode());
            // A learns B's side-0 ship from the switch's JOIN_SIDE(125).
            WaitUntil(() => a.Frames(JoinSide.Fmid)
                .Any(frame => JoinSide.Decode(frame).SideId == 0), 8000);
            var ships = a.Frames(JoinSide.Fmid)
                .Select(frame => JoinSide.Decode(frame))
                .Where(join => join.SideId == 0)
                .Select(join => join.ShipId)
                .Distinct()
                .ToList();
            short target = ships.Count > 0 ? ships[0] : (short)-1;

            // One send per 150 ms so the cross-connection delivery order is
            // deterministic on both servers (each send is processed before the
            // next one is issued).
            a.Send(Chat(0, -1, "hello all"));
            Thread.Sleep(150);
            b.Send(Chat(5, -1, "team hi"));
            Thread.Sleep(150);
            a.Send(Chat(6, target, "psst b"));
            Thread.Sleep(150);
            a.Send(new PlayerReady { FReady = true, ShipId = target }.Encode());
            Thread.Sleep(150);
            b.Send(new PlayerReady { FReady = true, ShipId = target }.Encode());
            // Both sides' occupied side is ready -> the ready-up countdown; the
            // lone side starts after the (1 s) countdown.
            WaitUntil(() => a.Count(EnterGame.Fmid) > 0, 15000);

            a.Send(Chat(5, -1, "#resign"));
            WaitUntil(() => a.Count(Ballot.Fmid) > 0, 8000);
            var ballot = Ballot.Decode(a.Frames(Ballot.Fmid)[0]);
            a.Send(new Vote { BallotId = ballot.BallotId, Agree = true }.Encode());
            Thread.Sleep(150);
            b.Send(new Vote { BallotId = ballot.BallotId, Agree = false }.Encode());
            WaitUntil(() => a.Count(TeamReady.Fmid) > 0, 8000);
            Thread.Sleep(400);
            return new JsonObject { ["a"] = a.Dump(), ["b"] = b.Dump() };
        }
        finally
        {
            a.Dispose();
            b.Dispose();
        }
    }

    private static byte[] Chat(int target, int recipient, string message) =>
        new ChatMessage
        {
            Message = message,
            Cd = new ChatData
            {
                ChatTarget = target,
                OidRecipient = (short)recipient,
                VoiceOver = -1,
                CommandID = -1,
            },
        }.Encode();

    private static void SendLogon(Client client, string name) =>
        client.Send(new LogonRequest
        {
            CharacterName = name,
            FedsrvVer = LogonRequest.MsgVer,
            Time = 100,
            DwCookie = uint.MaxValue,
            CrcFileList = -1,
        }.Encode());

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
