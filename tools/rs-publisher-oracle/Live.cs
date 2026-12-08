using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core.Model;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Cfg = Allegiance.Server.ServerConfig;
using Srv = Allegiance.Server.Server;

namespace RsPublisherOracle;

/// <summary>
/// RS-H60 genuine session (item 3), C# arm. Boots the UNCHANGED production
/// server on the RS-H53 map fixture — keeping the production
/// <c>BroadcastPublisher</c> attached — runs the UNCHANGED client
/// (`Allegiance.Core.Transport.TcpTransport` plus the shipped encoders)
/// through logon and join, then feeds the scripted broadcast frames through
/// the server's real publisher (Rent/queue/Submit by reflection, exactly the
/// way <c>Server.BeginBroadcastSnapshot</c>/<c>CompleteBroadcastSnapshot</c>
/// do it) one snapshot per tick. The frames the client receives are printed
/// as JSON for <c>live.py</c> to compare against the Rust arm.
///
/// `frame <count>` prints the scripted PING(35) frames' hex (one per line),
/// so both arms feed the very same literal bytes.
/// </summary>
internal static class Live
{
    internal const BindingFlags F = BindingFlags.Instance | BindingFlags.Static
        | BindingFlags.NonPublic | BindingFlags.Public;

    internal static object Get(object target, string name) =>
        target.GetType().GetField(name, F)!.GetValue(target);

    internal static void Set(object target, string name, object value) =>
        target.GetType().GetField(name, F)!.SetValue(target, value);

    internal static object Call(object target, string name, params object[] args) =>
        target.GetType().GetMethod(name, F)!.Invoke(target, args);

    private static readonly Type PublisherType =
        typeof(Srv).Assembly.GetType("Allegiance.Server.BroadcastPublisher")!;
    private static readonly Type SnapshotType =
        typeof(Srv).Assembly.GetType("Allegiance.Server.BroadcastSnapshot")!;
    private static readonly Type DeliveryType =
        typeof(Srv).Assembly.GetType("Allegiance.Server.BroadcastDelivery")!;
    private static readonly Type PacketType =
        typeof(Srv).Assembly.GetType("Allegiance.Server.BroadcastPacket")!;
    private static readonly Type CategoryType =
        typeof(Srv).Assembly.GetType("Allegiance.Server.BroadcastCategory")!;

    /// <summary>The scripted frames: PING(35) with a fixed TimeServer
    /// marker, packed exactly as the production publisher would offer them.</summary>
    internal static int Frame(string[] args, TextWriter stdout)
    {
        var count = int.Parse(args[0]);
        for (var i = 0; i < count; i++)
        {
            var ping = new Ping { TimeClient = 0, TimeServer = (uint)(1000 + i), Fmg = 0 };
            stdout.WriteLine(Convert.ToHexString(FedPacket.Pack(new[] { ping.Encode() })).ToLowerInvariant());
        }
        return 0;
    }

    private sealed class Client : ITransportSite
    {
        private readonly TcpTransport _transport;
        private readonly ConcurrentQueue<(ushort Fmid, string Hex)> _frames = new();

        internal Client() => _transport = new TcpTransport(this);

        internal void Connect(ushort port) => _transport.Join("127.0.0.1", port, "PubPilot");

        internal void Send(byte[] message) =>
            _transport.Send(ConnectionId.Server, FedPacket.Pack(new[] { message }), guaranteed: true);

        internal int Count(ushort fmid) => _frames.Count(f => f.Fmid == fmid);

        internal int CountHex(string hex) => _frames.Count(f => f.Hex == hex);

        internal JsonArray Dump()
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

        internal void Dispose() => _transport.Shutdown();
    }

    /// <summary>`client <port>`: drive the UNCHANGED client against any
    /// listener (the Rust harness), waiting long enough for the scripted
    /// publisher feed, then log off. Prints the received stream as JSON.</summary>
    internal static int ClientMode(string portText, TextWriter stdout)
    {
        var client = new Client();
        try
        {
            client.Connect(ushort.Parse(portText));
            client.Send(new LogonRequest
            {
                CharacterName = "PubPilot",
                FedsrvVer = LogonRequest.MsgVer,
                Time = 100,
                DwCookie = uint.MaxValue,
                CrcFileList = -1,
            }.Encode());
            WaitUntil(() => client.Count(LogonAck.Fmid) > 0, 5000);
            client.Send(new PositionReq { SideId = 0 }.Encode());
            WaitUntil(() => client.Count(EnterGame.Fmid) > 0, 5000);
            // The harness feeds one scripted frame per 50 ms sim tick; wait
            // for the full script before the graceful logoff.
            Thread.Sleep(400);
            client.Send(new Logoff().Encode());
            WaitUntil(() => client.Count(Logoff.Fmid) >= 1, 3000);
            Thread.Sleep(150);
        }
        finally
        {
            client.Dispose();
        }
        stdout.Write(JsonSerializer.Serialize(client.Dump(), new JsonSerializerOptions { WriteIndented = true }));
        stdout.Flush();
        return 0;
    }

    /// <summary>`live-server <frames.json>`: the frames file is a JSON array
    /// of hex frames, one per publisher tick.</summary>
    internal static int Server(string framesPath, TextWriter stdout)
    {
        var frames = JsonSerializer.Deserialize<string[]>(File.ReadAllText(framesPath))!;
        var server = new Srv { SimulationRandom = new Random(20261207) };
        var game = new GameConfig
        {
            Name = "RS-H60 publisher",
            Map = "XXV_simple.igc",
            Teams = 2,
            CivIds = [1, 3],
            SideNames = ["Alpha", "Bravo"],
            MaxPlayersPerTeam = 1,
        };
        var config = new Cfg
        {
            ArtPath = ArtRoot(),
            StaticCore = "PCore001.igc",
            Port = 0,
            UpdatesPerSecond = 20,
            Games = [game],
        };
        server.Boot(config);
        // Unlike the RS-H53 harness, the publisher STAYS attached: the
        // scripted deliveries below go through the production snapshot
        // pipeline to the real transport.
        Set(server, "_shutdown", false);
        typeof(Srv).GetProperty("TestPeerAddressOverride", F)!
            .SetValue(server, new Func<ConnectionId, IPAddress>(_ => IPAddress.Loopback));
        Set(server, "_staticMaps", new StaticMapRecord[]
        {
            new("XXV_simple", "25AnniSimple", 2),
            new("xxv_special", "25AnniSpecial", 2),
        });
        // The RS-H53 harness pinned the mission stage the same way; without
        // it ENTER_GAME(128) stays deferred (mission NotStarted).
        server.Missions[0].Stage = (Allegiance.Core.Sim.MissionStage)2;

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

        var client = new Client();
        try
        {
            client.Connect(server.BoundPort);
            // The unchanged client session: logon, side 0, wait ENTER_GAME.
            client.Send(new LogonRequest
            {
                CharacterName = "PubPilot",
                FedsrvVer = LogonRequest.MsgVer,
                Time = 100,
                DwCookie = uint.MaxValue,
                CrcFileList = -1,
            }.Encode());
            WaitUntil(() => client.Count(LogonAck.Fmid) > 0, 5000);
            client.Send(new PositionReq { SideId = 0 }.Encode());
            WaitUntil(() => client.Count(EnterGame.Fmid) > 0, 5000);

            // The seated peer's connection id (the only seated peer here).
            var peerShips = (IDictionary)Get(server, "_peerShips")!;
            if (peerShips.Count != 1)
                throw new InvalidOperationException($"expected one seated peer, got {peerShips.Count}");
            var peer = (ConnectionId)peerShips.Keys.Cast<object>().First();

            // One publisher snapshot per scripted frame — the production
            // Rent/queue/Submit path (Server.BroadcastSnapshot.cs:143-183).
            for (var i = 0; i < frames.Length; i++)
            {
                var bytes = Convert.FromHexString(frames[i]);
                var packet = Activator.CreateInstance(PacketType, F, null, new object[] { bytes }, null)!;
                var delivery = Activator.CreateInstance(DeliveryType, F, null,
                    new object[] { peer, packet, 0, true, Enum.ToObject(CategoryType, (byte)0), 0 }, null)!;
                var snapshot = Call(Get(server, "_broadcastPublisher")!, "Rent", 1000L + i)!;
                ((IList)SnapshotType.GetField("Deliveries", F)!.GetValue(snapshot)!).Add(delivery);
                Call(Get(server, "_broadcastPublisher")!, "Submit", snapshot);
                // A slow, ordered feed: the next tick only after this frame
                // reached the client. The client records the message without
                // the packet CRC (FedPacket.Unpack strips it), so compare
                // against the frame minus its trailing 4 CRC bytes.
                var messageHex = frames[i][..^8];
                WaitUntil(() => client.CountHex(messageHex) > 0, 5000);
            }

            Thread.Sleep(100);
            client.Send(new Logoff().Encode());
            WaitUntil(() => client.Count(Logoff.Fmid) >= 1, 3000);
            Thread.Sleep(150);
        }
        finally
        {
            Volatile.Write(ref running, 0);
            pump.Join(2000);
            client.Dispose();
        }
        stdout.Write(JsonSerializer.Serialize(client.Dump(), new JsonSerializerOptions { WriteIndented = true }));
        stdout.Flush();
        return 0;
    }

    private static void WaitUntil(Func<bool> condition, int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > milliseconds)
                throw new TimeoutException("the client stream did not arrive");
            Thread.Sleep(5);
        }
    }

    private static string ArtRoot() =>
        Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH") is { } path && path.Length > 0
            ? path
            : "/srv/corpus/Artwork";
}