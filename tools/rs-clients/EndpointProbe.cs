using System.Text.Json;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace RsClients;

internal sealed record ObservedMessage(ushort Fmid, string Hex);
internal sealed record EndpointObservation(string Consumer, string Transport, bool Validated, string? Callsign,
    bool Joined, short ShipId, IReadOnlyList<ObservedMessage> Frames);

// Uses shipped encoders, transports and decoders. No copied protocol implementation.
internal sealed class EndpointProbe : ITransportSite, IDisposable
{
    private readonly object _gate = new();
    private readonly List<ObservedMessage> _frames = [];
    private readonly ITransport _transport;
    private readonly Action<byte[]>? _packet;
    private Exception? _failure;
    private bool _lost;
    private ushort _terminal;
    private bool _captureComplete;
    private int _receivedBytes;

    internal EndpointProbe(EndpointOptions options, Action<byte[]>? packet = null)
    {
        _packet = packet;
        _transport = options.Endpoint.Scheme switch
        {
            "tcp" => new TcpTransport(this),
            "udp" => new UdpTransport(this),
            _ => new WebSocketTransport(this, WebSocketEndpoint.FromConfiguration(options.Endpoint.AbsoluteUri), options.Origin),
        };
    }

    internal async Task<EndpointObservation> Observe(EndpointOptions options, string consumer)
    {
        _terminal = options.LogonOnly ? LogonAck.Fmid : EnterGame.Fmid;
        using var deadline = new CancellationTokenSource(options.Timeout);
        await _transport.JoinAsync(options.Endpoint.Host, (ushort)options.Endpoint.Port, options.Name, deadline.Token);
        if (_transport.ProtocolName != options.Endpoint.Scheme) throw new IOException("Selected transport changed unexpectedly");
        Send(new LogonRequest
        {
            CharacterName = options.Name, ZoneTicket = options.TicketFile is { } ticket ? File.ReadAllBytes(ticket) : [],
            MissionPassword = options.Password, FedsrvVer = LogonRequest.MsgVer,
            ClientVersion = options.ClientVersion,
            DwCookie = uint.MaxValue, CrcFileList = -1, Time = 100,
        });
        byte[] ackBytes = await Wait(LogonAck.Fmid, deadline.Token);
        var ack = LogonAck.Decode(ackBytes);
        if (!ack.FValidated) throw new InvalidOperationException("LOGONACK refused: " + ack.CharNameOrFailureReason);
        if (!options.LogonOnly)
        {
            Send(new PositionReq { SideId = options.Side });
            await Wait(EnterGame.Fmid, deadline.Token);
        }
        ObservedMessage[] frames;
        lock (_gate)
        {
            // Stop the observation at the join boundary, excluding later broadcasts.
            int end = _frames.FindIndex(f => f.Fmid == (options.LogonOnly ? LogonAck.Fmid : EnterGame.Fmid));
            frames = _frames.Take(end + 1).ToArray();
        }
        Send(new Logoff());
        return new(consumer, _transport.ProtocolName, true, ack.CharNameOrFailureReason, !options.LogonOnly, ack.ShipID, frames);
    }

    internal static async Task<int> Run(string[] args, string consumer, params string[] extras)
    {
        if (args.Contains("--endpoint-help")) { Console.WriteLine(EndpointOptions.Help); return 0; }
        try
        {
            var options = EndpointOptions.Parse(args, extras);
            using var probe = new EndpointProbe(options);
            Write(await probe.Observe(options, consumer), options.Output);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"ENDPOINT_FAIL {consumer}: {error.GetType().Name}: {error.Message}");
            return 1;
        }
    }

    internal static void Write(object observation, string? output)
    {
        string json = JsonSerializer.Serialize(observation, new JsonSerializerOptions { WriteIndented = true });
        if (output is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            File.WriteAllText(output, json + "\n");
        }
        Console.WriteLine(json);
    }

    private void Send(IFedMessage message) => _transport.Send(ConnectionId.Server, FedPacket.Pack([message.Encode()]), true);

    private async Task<byte[]> Wait(ushort fmid, CancellationToken token)
    {
        while (true)
        {
            lock (_gate)
            {
                if (_failure is { } failure) throw new IOException("Endpoint receive failed", failure);
                var frame = _frames.FirstOrDefault(f => f.Fmid == fmid);
                if (frame is not null) return Convert.FromHexString(frame.Hex);
                if (fmid == EnterGame.Fmid && _frames.FirstOrDefault(f => f.Fmid == DelPositionReq.Fmid) is { } refusal
                    ) throw new InvalidOperationException("Mission join refused: " + DelPositionReq.Decode(Convert.FromHexString(refusal.Hex)).Reason);
                if (_lost) throw new IOException("Endpoint closed before the expected message");
            }
            await Task.Delay(5, token);
        }
    }

    public void OnReceive(ConnectionId from, ReadOnlySpan<byte> data)
    {
        try
        {
            var messages = FedPacket.Unpack(data);
            lock (_gate)
            {
                if (_captureComplete) return;
                _receivedBytes += data.Length;
                if (_receivedBytes > 16 * 1024 * 1024) throw new InvalidDataException("Endpoint observation exceeds 16 MiB");
                if (_frames.Count + messages.Length > 10000) throw new InvalidDataException("Endpoint observation exceeds 10000 messages");
                _packet?.Invoke(data.ToArray());
                foreach (byte[] message in messages)
                {
                    ushort fmid = FedMessageHeader.Read(message).Fmid;
                    _frames.Add(new(fmid, Convert.ToHexString(message).ToLowerInvariant()));
                    if (fmid == _terminal) { _captureComplete = true; break; }
                }
            }
        }
        catch (Exception error) { lock (_gate) _failure = error; }
    }
    public void OnPeerJoined(ConnectionId id, string name) { }
    public void OnPeerLeft(ConnectionId id) { }
    public void OnSessionLost() { lock (_gate) _lost = true; }
    public void Dispose() => _transport.Shutdown();
}
