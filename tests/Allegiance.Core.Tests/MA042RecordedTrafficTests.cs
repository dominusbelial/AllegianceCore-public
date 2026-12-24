using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>MA-042 — with no ruleset and no expansion core, everything on the wire is what it was before the
/// handshake existed. <c>Fixtures/MA042BaseTraffic.txt</c> was recorded on commit c0f4041dc, the last one without it.
/// A change to flight or hits also changes these packets: record again with <c>ALLEGIANCE_MA042_RECORD</c>, on the commit before yours to compare.
/// It holds a hash per packet, not the packets: those contain original game data.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class MA042RecordedTrafficTests
{
    [SkippableFact]
    public async Task Nothing_set_is_byte_identical_to_the_commit_before()
    {
        var now = new List<string>();
        now.AddRange(ServerSide());
        now.AddRange(await ClientSide());
        now.AddRange(await Directory());
        Assert.True(now.Count > 100, $"only {now.Count} packets");
        if (Environment.GetEnvironmentVariable("ALLEGIANCE_MA042_RECORD") is { Length: > 0 } path)
        {
            File.WriteAllLines(path, now);
            return;
        }
        using var stream = typeof(MA042RecordedTrafficTests).Assembly.GetManifestResourceStream("Allegiance.Core.Tests.Fixtures.MA042BaseTraffic.txt")!;
        using var reader = new StreamReader(stream);
        Assert.Equal((await reader.ReadToEndAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries), now);
    }

    private static string Line(string stream, ReadOnlySpan<byte> bytes) =>
        $"{stream} {bytes.Length} {Convert.ToHexString(SHA256.HashData(bytes))[..16]}";

    /// <summary>Four logons, a fight, a duplicate name, a wrong version, a drop and a resume.</summary>
    private static List<string> ServerSide()
    {
        using var w = new World(null, configure: c => c.Reconnect = new ReconnectConfig { Enabled = true, GraceSeconds = 30 });
        var (human, hive, _) = w.Fight();
        w.Hit(human, hive, 0.2f);
        w.Tick(10);
        w.Send(5, Logon("HUMAN", 0));
        w.Send(6, new LogonRequest { CharacterName = "OLD", FedsrvVer = 1, DwCookie = uint.MaxValue });
        w.Send(7, Logon("RETURNS", 77));
        short id = LogonAck.Decode(w.SentTo(7, LogonAck.Fmid)[^1]).ShipID;
        w.Send(7, new PositionReq { SideId = 0 });
        for (int i = 0; i < 400 && w.Server.Ships.All(s => s.Ship.Id != id); i++) w.Tick();
        typeof(Allegiance.Server.Server).GetMethod("ReleasePeer", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(w.Server, [new ConnectionId(7)]);
        w.Tick(5);
        w.Send(8, Logon("RETURNS", 77));
        Assert.Equal(id, LogonAck.Decode(w.SentTo(8, LogonAck.Fmid)[^1]).ShipID);
        w.Tick(5);
        // GH1 came after the recording: "this ship entered your sector", one guaranteed message in a packet of its own.
        return [.. w.Wire.OrderBy(p => p.Conn).Select(p => (p.Conn, Packet: Convert.FromHexString(p.Hex))).Where(p => !IsArrival(p.Packet))
            .Select(p => Line($"server>{p.Conn}", p.Packet))];
    }

    private static bool IsArrival(byte[] packet) => packet.Length >= 6
        && BitConverter.ToUInt16(packet, 2) == SingleShipUpdate.Fmid && BitConverter.ToInt16(packet, 4) == SingleShipUpdate.ArrivalTarget
        && packet.Length - FedPacket.CrcWidth == BitConverter.ToUInt16(packet, 0);

    private static LogonRequest Logon(string name, uint token) => new()
    { CharacterName = name, FedsrvVer = LogonRequest.MsgVer, DwCookie = uint.MaxValue, CrcFileList = -1, ResumeToken = token, ClientVersion = "2.0.0" };

    /// <summary>What the client sends to join, and to an answer it has always understood.</summary>
    private static async Task<List<string>> ClientSide()
    {
        var sent = new List<string>();
        await using var session = new ConnectionSession();
        typeof(ConnectionSession).GetProperty("TransportFactoryForTesting", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(session, (Func<ITransportSite, ITransport>)(site => new Wire(data =>
            {
                lock (sent) sent.Add(Line("client", data));
                if (FedMessageHeader.Read(FedPacket.Unpack(data)[0]).Fmid != LogonRequest.Fmid) return;
                site.OnReceive(ConnectionId.Server, FedPacket.Pack([
                    new LogonAck { CharNameOrFailureReason = "PILOT", FValidated = true, ShipID = 9 }.Encode(),
                    new DelPositionReq { ShipId = 9, SideId = -1, Reason = DelPositionReqReason.BadPassword }.Encode()]));
            })));
        var refusal = await session.JoinAsync(1, "PILOT", Logon("PILOT", 0));
        Assert.Equal(DelPositionReqReason.BadPassword, refusal?.Reason);
        return sent;
    }

    /// <summary>What a server tells the lobby and the local network, and what the lobby tells the players.</summary>
    private static async Task<List<string>> Directory()
    {
        byte[] body = [];
        using var http = new HttpClient(new Answer(async request =>
        {
            body = await request.Content!.ReadAsByteArrayAsync();
            return new HttpResponseMessage { Content = new StringContent("""{"id":"i","token":"t"}""", Encoding.UTF8, "application/json") };
        })) { BaseAddress = new Uri("http://lobby.test/") };
        var game = new LobbyGameParams(true, 3, true, false, true, true, false, false, false, false, false, false, -1, 1000);
        using (var beat = new LobbyHeartbeat(http, new LobbyConfig { Url = "http://lobby.test", DisplayName = "Base" }, () => 2,
            "Mission", "PCore001.igc", "1", 6073, liveGameParams: () => game, startTimer: false))
        {
            beat.LiveMissions = () => [new LobbyMissionListing(4, "Mission", 2, game)];
            await beat.PumpAsync();
        }
        var registered = System.Text.Json.JsonSerializer.Deserialize<Allegiance.Lobby.RegisterRequest>(body, System.Text.Json.JsonSerializerOptions.Web)!;
        registered.Address = "192.0.2.1";
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var registry = new Allegiance.Lobby.ServerRegistry(clock);
        Assert.NotNull(registry.Register(registered));
        var listed = registry.List()[0] with { Id = "i" };

        using var lan = new DiscoveryResponder(() => new DiscoverySnapshot("Base", "XXV_simple.igc", 2, 0, "1", 6073), 0);
        byte[] ask = Allegiance.Core.Discovery.DiscoveryProtocol.EncodeRequest("AB");
        string answer = Encoding.UTF8.GetString(lan.ProcessRequest(ask, ask.Length)!).Replace($"\"ResponderPort\":{lan.BoundPort}", "\"ResponderPort\":0", StringComparison.OrdinalIgnoreCase);
        return [Line("register", body), Line("listing", System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(listed, System.Text.Json.JsonSerializerOptions.Web)),
            Line("lan", Encoding.UTF8.GetBytes(answer))];
    }

    private sealed class Answer(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => answer(request);
    }

    /// <summary>A connection that is only a list of what was sent.</summary>
    internal sealed class Wire(Action<byte[]> sent) : ITransport
    {
        public bool IsConnected { get; private set; }
        public ConnectionId LocalId => default;
        public ushort BoundPort => 0;
        public void Host(ushort port = 0) { }
        public void Join(string address, ushort port, string playerName) => IsConnected = true;
        public void Shutdown() => IsConnected = false;
        public void Send(ConnectionId target, ReadOnlySpan<byte> data, bool guaranteed) => sent(data.ToArray());
        public void SendCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int coalesceKey) => sent(data.ToArray());
        public void SendGuaranteedCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int coalesceKey) => sent(data.ToArray());
    }
}
