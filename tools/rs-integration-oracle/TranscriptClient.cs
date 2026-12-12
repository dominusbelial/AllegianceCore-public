using System.Text.Json;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace RsIntegrationOracle;

// One unchanged production transport/codec client, with an authored sequence of
// inputs. Preserve all packet boundaries and every byte until a named barrier.
internal sealed class TranscriptClient(Uri uri) : ITransportSite, IDisposable
{
    private readonly object gate = new();
    private readonly List<byte[]> packets = [];
    private readonly List<string> sent = [];
    private ITransport transport = null!;
    private Exception? failure;
    private bool lost;
    private bool recordingClosed;
    private short ship;
    private byte cookie;
    private ushort awaitingFmid;
    private ServerShipUpdate? pose;
    private short firstBucket = -1;

    private void Start() => transport = new TcpTransport(this);
    public void OnPeerJoined(ConnectionId id, string name) { }
    public void OnPeerLeft(ConnectionId id) { }
    public void OnSessionLost() { lock (gate) lost = true; }
    public void OnReceive(ConnectionId from, ReadOnlySpan<byte> bytes)
    {
        try
        {
            var messages = FedPacket.Unpack(bytes);
            lock (gate)
            {
                if (recordingClosed) return;
                packets.Add(bytes.ToArray());
                foreach (var message in messages)
                    switch (FedMessageHeader.Read(message).Fmid)
                    {
                        case LogonAck.Fmid: ship = LogonAck.Decode(message).ShipID; break;
                        // Keep the barrier packet itself, then close the same
                        // observation window on both backends. Later callbacks
                        // must not append a scheduler-dependent teardown tail.
                        case Ping.Fmid:
                            if (Ping.Decode(message).TimeClient == 69001) recordingClosed = true;
                            break;
                        case SetCluster.Fmid:
                            var set = SetCluster.Decode(message); cookie = set.Cookie; pose = set.Ship; break;
                        case ShipReset.Fmid:
                            var reset = ShipReset.Decode(message); cookie = reset.Cookie; pose = reset.Ship; break;
                        case SingleShipUpdate.Fmid: pose = SingleShipUpdate.Decode(message).Ship; break;
                        case BucketStatus.Fmid:
                            var bucket = BucketStatus.Decode(message);
                            if (bucket.SideId == 0 && firstBucket < 0) firstBucket = bucket.IBucket;
                            break;
                    }
            }
        }
        catch (Exception error) { lock (gate) failure = error; }
    }
    private void Send(IFedMessage message)
        => SendMany(message);
    private void SendMany(params IFedMessage[] messages)
    {
        var packet = FedPacket.Pack(messages.Select(message => message.Encode()).ToArray());
        sent.Add(Convert.ToHexStringLower(packet));
        transport.Send(ConnectionId.Server, packet, true);
    }
    private int Mark() { lock (gate) return packets.Count; }
    private async Task<byte[]> Wait(ushort fmid, int after = 0, Func<byte[], bool>? predicate = null, ushort? alternative = null)
    {
        awaitingFmid = fmid;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        while (true)
        {
            lock (gate)
            {
                if (failure is not null) throw failure;
                foreach (var packet in packets.Skip(after))
                    foreach (var message in FedPacket.Unpack(packet))
                        if ((FedMessageHeader.Read(message).Fmid == fmid || FedMessageHeader.Read(message).Fmid == alternative)
                            && (predicate is null || predicate(message))) return message;
                if (lost) throw new IOException("connection closed before FMID " + fmid);
            }
            await Task.Delay(2, timeout.Token);
        }
    }
    private async Task Barrier(uint sequence)
    {
        int after = Mark();
        Send(new Ping { TimeClient = sequence, Fmg = 1 });
        _ = await Wait(Ping.Fmid, after, message => Ping.Decode(message).TimeClient == sequence);
    }
    private async Task Join(bool refusal)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        await transport.JoinAsync(uri.Host, (ushort)uri.Port, "Coverage Pilot", timeout.Token);
        Send(new LogonRequest { CharacterName = "Coverage Pilot", ZoneTicket = [],
            FedsrvVer = refusal ? (ushort)0 : LogonRequest.MsgVer, DwCookie = uint.MaxValue, CrcFileList = -1,
            Time = 100, ResumeToken = 0x69B00001 });
        var ack = LogonAck.Decode(await Wait(LogonAck.Fmid));
        if (refusal)
        {
            if (ack.FValidated) throw new InvalidOperationException("wrong version admitted");
            return;
        }
        if (!ack.FValidated) throw new InvalidOperationException(ack.CharNameOrFailureReason);
        Send(new PositionReq { SideId = 0 });
        _ = await Wait(EnterGame.Fmid);
    }
    private async Task Act(string family)
    {
        int commandStart = Mark();
        switch (family)
        {
            case "logon-identity": return;
            case "join-team":
                Send(new PlayerReady { FReady = true, ShipId = ship });
                _ = await Wait(PlayerReady.Fmid, commandStart, message => PlayerReady.Decode(message).FReady && PlayerReady.Decode(message).ShipId == ship);
                break;
            case "social-chat":
                Send(new ChatMessage { Message = "RS-H69B public chat", SidSender = -1, ChatTarget = (int)ChatTarget.Everyone,
                    OidRecipient = -1, VoiceOver = -1, CommandID = -1, OidTarget = -1, OtTarget = -1 });
                _ = await Wait(ChatMessage.Fmid, commandStart, message => ChatMessage.Decode(message).Message == "RS-H69B public chat");
                break;
            case "economy-production":
                // A fresh wallet is empty. Wait for the production payday,
                // then exercise a real self-transfer and positive investment.
                _ = await Wait(Payday.Fmid, predicate: message => Payday.Decode(message).DMoney > 0);
                if (firstBucket < 0) throw new InvalidOperationException("fixture has no published bucket");
                commandStart = Mark();
                SendMany(new PlayerDonate { MoneyGiven = 1, ShipID = ship }, new BucketDonate { MoneyGiven = 1, IBucket = firstBucket });
                _ = await Wait(MoneyChange.Fmid, commandStart,
                    message => MoneyChange.Decode(message).DMoney == 1 && MoneyChange.Decode(message).SidFrom == ship);
                _ = await Wait(BucketStatus.Fmid, commandStart,
                    message => BucketStatus.Decode(message).IBucket == firstBucket && BucketStatus.Decode(message).MoneyTotal > 0);
                break;
            case "docking-transit":
                byte dockCookie; lock (gate) dockCookie = cookie;
                SendMany(new Docked { StationId = -1 }, new RipcordRequest { SidRipcord = -1 });
                _ = await Wait(SetCluster.Fmid, commandStart, message => SetCluster.Decode(message).Cookie > dockCookie);
                break;
            case "visibility-broadcast":
                _ = await Wait(ShipWarningUpdate.Fmid);
                _ = await Wait(AsteroidsUpdate.Fmid);
                break;
            case "flight-motion":
            case "fire-combat":
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4)))
                    while (true)
                    {
                        lock (gate) { if (pose is not null && cookie >= 2) break; }
                        await Task.Delay(2, timeout.Token);
                    }
                byte currentCookie;
                lock (gate) { currentCookie = cookie; }
                // Native timestamp zero is the existing legacy-control path.
                // Use a fixed public input, not the previous output's position.
                var orientation = new Orientation();
                orientation.Set(new Vector3(0, 0, -1));
                Send(new ShipUpdate { Time = 0, Cookie = currentCookie,
                    Payload = ClientShipUpdate.FromPose(0, new Vector3(100, 100, 100), new Vector3(0, 0, 0),
                        orientation, family == "fire-combat" ? 32768 : 0, new ControlData(0, 0, 0, 1), [0, 0, 0], 0) });
                if (family == "fire-combat") _ = await Wait(ProjectileInstance.Fmid, commandStart,
                    message => FedMessageHeader.Read(message).Fmid == GunfireBatch.Fmid
                        ? GunfireBatch.Decode(message).Records.OfType<ProjectileInstance>().Any(p => p.LauncherId == ship)
                        : ProjectileInstance.Decode(message).LauncherId == ship, GunfireBatch.Fmid);
                else { int after = Mark(); _ = await Wait(SingleShipUpdate.Fmid, after); }
                Send(new ShipUpdate { Time = 0, Cookie = currentCookie,
                    Payload = ClientShipUpdate.FromPose(0, new Vector3(100, 100, 100), new Vector3(0, 0, 0),
                        orientation, 0, new ControlData(0, 0, 0, -1), [0, 0, 0], 0) });
                break;
            case "matchplay-rotation":
                _ = await Wait(GameOver.Fmid);
                _ = await Wait(GameOverPlayers.Fmid);
                // Continue to the complete fresh incarnation's join boundary.
                _ = await Wait(MissionStageMessage.Fmid, predicate: message => MissionStageMessage.Decode(message).Stage == 0);
                // RS-F05: the session-end barrier also closes this tape, so the
                // captured reference has a fixed end rather than a teardown tail.
                break;
            case "admin-console":
            case "metrics-output":
            case "update-staging":
                break;
            default: throw new ArgumentException("unknown family " + family);
        }
        await Barrier(69001);
    }
    private object Snapshot(string family, string? error)
    {
        lock (gate) return new { family, ship, sent, packets = packets.Select(Convert.ToHexStringLower).ToArray(),
            error, receivedFmids = packets.SelectMany(FedPacket.Unpack).Select(m => FedMessageHeader.Read(m).Fmid).ToArray() };
    }
    public void Dispose() => transport?.Shutdown();

    internal static async Task<int> Run(string[] args)
    {
        using var client = new TranscriptClient(new Uri(args[0]));
        client.Start();
        string? error = null;
        try
        {
            await client.Join(args[1] == "logon-identity");
            await client.Act(args[1]);
        }
        catch (Exception failure) when (failure is OperationCanceledException or IOException or InvalidOperationException)
        {
            error = failure is OperationCanceledException ? "required-output-timeout/fmid=" + client.awaitingFmid : failure.Message;
        }
        File.WriteAllText(args[2], JsonSerializer.Serialize(client.Snapshot(args[1], error)) + "\n");
        return 0; // The differential runner classifies incomplete output explicitly.
    }
}
