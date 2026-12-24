using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Threading.Channels;
using Allegiance.Lobby.Identity;

namespace Allegiance.Lobby.Events;

/// <summary>
/// MA-054 — posts one short message to the operator's address when an event is
/// published and one when it is cancelled. Requests only put the message in a bounded
/// queue; this service sends them one after the other, so order is kept and a slow or
/// dead receiver delays nobody. The queue is in memory on purpose: a restart can lose a
/// waiting message, but can never repeat one.
/// </summary>
/// <remarks>
/// The address is a secret. It does not go through <c>IHttpClientFactory</c> (which logs
/// request addresses), and exceptions are never logged, because their texts name the host.
/// </remarks>
public sealed class EventMessageSender : BackgroundService
{
    private const int MaxWaiting = 64;

    private readonly Uri? _target;
    private readonly bool _allowPrivate;
    private readonly EventMessageTiming _timing;
    private readonly string _lobby;
    private readonly TimeProvider _time;
    private readonly ILogger<EventMessageSender> _log;
    private readonly Channel<EventMessage> _queue = Channel.CreateBounded<EventMessage>(MaxWaiting);

    public EventMessageSender(EventMessageSettings settings, EventMessageTiming timing, IdentitySettings identity,
        TimeProvider time, ILogger<EventMessageSender> log)
    {
        _target = settings.Target(out var problem);
        _allowPrivate = settings.AllowPrivateAddresses;
        _timing = timing;
        _lobby = identity.PublicUrl.TrimEnd('/');
        _time = time;
        _log = log;
        if (problem is not null) _log.LogError("Event messages are off. Lobby:EventMessage:Url cannot be used: {Problem}.", problem);
        else if (_target is not null) _log.LogInformation("Event messages are on.");
    }

    public void Published(EventContracts.ZoneEvent e)
    {
        if (_target is not null) Enqueue(EventMessage.Published(e, _lobby));
    }

    public void Cancelled(EventContracts.ZoneEvent e)
    {
        if (_target is not null && !EventMessage.HasStarted(e, _time.GetUtcNow().UtcDateTime)) Enqueue(EventMessage.Cancelled(e, _lobby));
    }

    private void Enqueue(EventMessage message)
    {
        if (!_queue.Writer.TryWrite(message))
            _log.LogWarning("Event message ({Status}) dropped: {Count} are already waiting.", message.Status, MaxWaiting);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_target is null) return;
        using var http = CreateClient();
        int unsent = 0;
        try
        {
            await foreach (var message in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                unsent = 1;
                await SendAsync(http, message, stoppingToken);
                unsent = 0;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            while (_queue.Reader.TryRead(out _)) unsent++;
            if (unsent > 0) _log.LogWarning("The lobby stopped with {Count} event message(s) not confirmed as sent.", unsent);
        }
    }

    private async Task SendAsync(HttpClient http, EventMessage message, CancellationToken stop)
    {
        for (int attempt = 0; ; attempt++)
        {
            string? failure = await TryAsync(http, message, stop);
            if (failure is null)
            {
                _log.LogInformation("Event message ({Status}) sent.", message.Status);
                return;
            }
            if (attempt == _timing.Pauses.Count)
            {
                _log.LogWarning("Event message ({Status}) not sent after {Tries} tries: {Failure}.", message.Status, attempt + 1, failure);
                return;
            }
            await Task.Delay(_timing.Pauses[attempt], _time, stop);
        }
    }

    /// <summary>One try. Returns <c>null</c> on success, else a reason that is safe to log.</summary>
    private async Task<string?> TryAsync(HttpClient http, EventMessage message, CancellationToken stop)
    {
        using var limit = new CancellationTokenSource(_timing.PerTry, _time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop, limit.Token);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _target) { Content = JsonContent.Create(message) };
            // A length instead of chunks: some receivers refuse chunked bodies.
            await request.Content.LoadIntoBufferAsync(both.Token);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, both.Token);
            int status = (int)response.StatusCode;
            return status switch
            {
                >= 200 and < 300 => null,
                >= 300 and < 400 => $"it answered with a redirect ({status}), which is not followed",
                _ => $"it answered {status}",
            };
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            throw new OperationCanceledException(stop);
        }
        catch (Exception) when (limit.IsCancellationRequested)
        {
            return "no answer in time";
        }
        catch (Exception e)
        {
            // Everything ends here: an exception that escaped would stop the whole lobby.
            for (Exception? x = e; x is not null; x = x.InnerException)
                if (x is RefusedAddressException)
                    return "its address is private or link-local (Lobby:EventMessage:AllowPrivateAddresses is off)";
            return e is HttpRequestException { HttpRequestError: var kind } ? $"no connection ({kind})" : $"no connection ({e.GetType().Name})";
        }
    }

    private HttpClient CreateClient() => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        // Through a proxy the address check below would see only the proxy.
        UseProxy = false,
        // No tracing header, and no trace record holding the address.
        ActivityHeadersPropagator = null,
        // The answer's body is never read; close instead of draining it.
        MaxResponseDrainSize = 0,
        // Events are rare: a new connection, and so a new address check, each time.
        PooledConnectionLifetime = TimeSpan.Zero,
        ConnectCallback = ConnectAsync,
    }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Resolves the name once and connects to exactly the addresses that were
    /// checked, so a second DNS answer cannot lead somewhere else.</summary>
    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        string host = context.DnsEndPoint.Host;
        var found = IPAddress.TryParse(host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, ct);
        bool plain = _target!.Scheme == Uri.UriSchemeHttp;
        var usable = found.Where(a => plain ? IPAddress.IsLoopback(a) : _allowPrivate || IsPublic(a)).ToArray();
        if (usable.Length == 0) throw new RefusedAddressException();
        for (int i = 0; ; i++)
        {
            var socket = new Socket(usable[i].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(usable[i], context.DnsEndPoint.Port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception e)
            {
                socket.Dispose();
                if (e is not SocketException || i == usable.Length - 1) throw;
            }
        }
    }

    /// <summary>Is this an address on the public internet (not loopback, private,
    /// link-local, shared, multicast, reserved, or an IPv6 form wrapping one)?</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        byte[] b = address.GetAddressBytes();
        if (b.Length == 4)
            return !(b[0] is 0 or 10 or 127 or >= 224
                || b[0] == 100 && (b[1] & 0xc0) == 64
                || b[0] == 169 && b[1] == 254
                || b[0] == 172 && (b[1] & 0xf0) == 16
                || b[0] == 192 && (b[1] == 168 || b[1] == 0 && b[2] == 0)
                || b[0] == 198 && (b[1] & 0xfe) == 18);
        // NAT64 (64:ff9b::/96) and 6to4 (2002::/16) carry an IPv4 address.
        if (b.AsSpan(0, 12).SequenceEqual((ReadOnlySpan<byte>)[0, 0x64, 0xff, 0x9b, 0, 0, 0, 0, 0, 0, 0, 0])) return IsPublic(new IPAddress(b.AsSpan(12)));
        if (b[0] == 0x20 && b[1] == 0x02) return IsPublic(new IPAddress(b.AsSpan(2, 4)));
        // Global unicast is 2000::/3; Teredo (2001::/32) tunnels to hidden addresses.
        return (b[0] & 0xe0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0);
    }

    private sealed class RefusedAddressException : Exception;
}
