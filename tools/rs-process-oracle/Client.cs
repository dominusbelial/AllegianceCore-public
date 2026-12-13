using System.Text.Json;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace RsProcessOracle;

// Uses shipped transport and encoders; the oracle does not reimplement ADU2,
// RFC6455, FedMsg framing or CRC. It records packet boundaries before decode.
internal sealed class Client : ITransportSite, IDisposable
{
    private readonly object _gate = new();
    private readonly List<byte[]> _packets = [];
    private readonly ITransport _transport;
    private Exception? _failure;
    private bool _lost;
    private readonly Uri _uri;
    private bool _configured;
    private uint _missionCookie=uint.MaxValue;
    private string? _password;
    private string _name="Process Pilot";
    internal Client(Uri uri)
    {
        _uri = uri;
        _transport = uri.Scheme switch
        {
            "tcp" => new TcpTransport(this),
            "udp" => new UdpTransport(this),
            "ws" => new WebSocketTransport(this, WebSocketEndpoint.FromConfiguration(uri.AbsoluteUri), "http://localhost"),
            _ => throw new ArgumentException("tcp, ws or udp required"),
        };
    }
    public void OnReceive(ConnectionId from, ReadOnlySpan<byte> bytes)
    {
        try
        {
            _ = FedPacket.Unpack(bytes);
            lock (_gate) _packets.Add(bytes.ToArray());
        }
        catch (Exception error) { lock (_gate) _failure = error; }
    }
    public void OnSessionLost() { lock (_gate) _lost = true; }
    public void OnPeerJoined(ConnectionId id, string name) { }
    public void OnPeerLeft(ConnectionId id) { }
    private void Send(IFedMessage message) => _transport.Send(ConnectionId.Server, FedPacket.Pack([message.Encode()]), true);
    internal async Task<short> Join(bool resumed = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await _transport.JoinAsync(_uri.Host, (ushort)_uri.Port, "Process Pilot", timeout.Token);
        Send(new LogonRequest { CharacterName = _name, ZoneTicket = [], FedsrvVer = LogonRequest.MsgVer,
            DwCookie = _missionCookie, MissionPassword = _password, CrcFileList = -1, Time = 100, ResumeToken = 0x69A00001 });
        var ack = LogonAck.Decode(await Wait(LogonAck.Fmid, timeout.Token));
        if (!ack.FValidated) throw new InvalidOperationException(ack.CharNameOrFailureReason);
        if (!resumed) Send(new PositionReq { SideId = 0 });
        await Wait(_configured ? GameState.Fmid : EnterGame.Fmid, timeout.Token);
        return ack.ShipID;
    }
    internal async Task EchoPing()
    {
        Send(new Ping { TimeClient = 200, Fmg = 1 });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        _ = await Wait(Ping.Fmid, timeout.Token);
    }
    private async Task Logoff()
    {
        Send(new Logoff());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        _ = await Wait(Allegiance.Core.Wire.Logoff.Fmid, timeout.Token);
    }
    internal string[] Snapshot(ushort terminal)
    {
        lock (_gate)
        {
            var result = new List<string>();
            foreach (var packet in _packets)
            {
                result.Add(Program.Hex(packet));
                if (FedPacket.Unpack(packet).Any(m => FedMessageHeader.Read(m).Fmid == terminal)) break;
            }
            return result.ToArray();
        }
    }
    private async Task<byte[]> Wait(ushort fmid, CancellationToken token)
    {
        while (true)
        {
            lock (_gate)
            {
                if (_failure is not null) throw _failure;
                foreach (var packet in _packets)
                    foreach (var message in FedPacket.Unpack(packet))
                        if (FedMessageHeader.Read(message).Fmid == fmid) return message;
                if (_lost) throw new IOException("Transport lost before expected message " + fmid);
            }
            await Task.Delay(2, token);
        }
    }
    public void Dispose() => _transport.Shutdown();
    internal static async Task<int> Run(string[] args)
    {
        var uri = new Uri(args[0]);
        using var first = new Client(uri);
        first._configured = args.Contains("--configured");
        int nameArg=Array.IndexOf(args,"--name");if(nameArg>=0)first._name=args[nameArg+1];
        int cookieArg=Array.IndexOf(args,"--cookie");if(cookieArg>=0)first._missionCookie=uint.Parse(args[cookieArg+1]);
        int passwordArg=Array.IndexOf(args,"--password");if(passwordArg>=0)first._password=args[passwordArg+1];
        short ship = await first.Join();
        var joined = first.Snapshot(first._configured ? GameState.Fmid : EnterGame.Fmid);
        if (args.Contains("--periodic-asteroids"))
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var asteroids = await first.Wait(AsteroidsUpdate.Fmid, deadline.Token);
            File.WriteAllText(args[1], JsonSerializer.Serialize(new { transport=uri.Scheme,ship,
                asteroids=Program.Hex(asteroids) })+"\n");
            await first.Logoff();
            return 0;
        }
        if (args.Contains("--periodic"))
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var warning = await first.Wait(ShipWarningUpdate.Fmid, deadline.Token);
            File.WriteAllText(args[1], JsonSerializer.Serialize(new { transport=uri.Scheme,ship,
                warning=Program.Hex(warning) })+"\n");
            await first.Logoff();
            return 0;
        }
        if (args.Contains("--join-only"))
        {
            File.WriteAllText(args[1], JsonSerializer.Serialize(new { transport=uri.Scheme,ship,
                resumed=(short?)null,sameSeat=(bool?)null,connections=new[]{joined} }, new JsonSerializerOptions { WriteIndented=true })+"\n");
            int holdArg=Array.IndexOf(args,"--hold-seconds");if(holdArg>=0)await Task.Delay(TimeSpan.FromSeconds(double.Parse(args[holdArg+1],System.Globalization.CultureInfo.InvariantCulture)));
            if (!args.Contains("--park")) await first.Logoff();
            return 0;
        }
        // Close without LOGOFF: this must park, not free the ship ID.
        first.Dispose();
        await Task.Delay(200);
        using var second = new Client(uri);
        short resumed = await second.Join(true);
        var rejoined = second.Snapshot(EnterGame.Fmid);
        // The external H70 adapter independently drives ConnectionSession.
        var result = new { transport = uri.Scheme, ship, resumed, sameSeat = ship == resumed,
            connections = new[] { joined, rejoined } };
        File.WriteAllText(args[1], JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        if (!args.Contains("--park")) await second.Logoff();
        return ship == resumed ? 0 : 1;
    }
}
