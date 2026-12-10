using System.Net;
using System.Net.Sockets;

namespace Allegiance.Tools.ReconnectFault;

// Exact owned sockets only. The upstream may be a remote external endpoint.
internal sealed class EndpointFaultProxy : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly string _host;
    private readonly ushort _port;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly HashSet<TcpClient> _live = [];
    private readonly List<Task> _forward = [];
    private readonly Task _accept;
    internal ushort Port { get; }

    internal EndpointFaultProxy(string host, ushort port)
    {
        _host = host; _port = port;
        _listener.Start(); Port = (ushort)((IPEndPoint)_listener.LocalEndpoint).Port;
        _accept = Accept();
    }
    private async Task Accept()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                lock (_gate) _live.Add(client);
                _forward.RemoveAll(task => task.IsCompleted);
                _forward.Add(Forward(client));
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException) when (_stop.IsCancellationRequested) { }
    }
    private async Task Forward(TcpClient client)
    {
        using var upstream = new TcpClient();
        lock (_gate) _live.Add(upstream);
        try
        {
            await upstream.ConnectAsync(_host, _port, _stop.Token);
            client.NoDelay = true; upstream.NoDelay = true;
            Task outward = client.GetStream().CopyToAsync(upstream.GetStream(), _stop.Token);
            Task inward = upstream.GetStream().CopyToAsync(client.GetStream(), _stop.Token);
            await Task.WhenAny(outward, inward);
            client.Dispose(); upstream.Dispose();
            await Task.WhenAll(outward, inward);
        }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException or OperationCanceledException) { }
        finally
        {
            client.Dispose();
            lock (_gate) { _live.Remove(client); _live.Remove(upstream); }
        }
    }
    internal void DropAll()
    {
        lock (_gate)
        {
            foreach (var socket in _live) socket.Dispose();
            _live.Clear();
        }
    }
    public void Dispose()
    {
        _stop.Cancel(); _listener.Stop(); DropAll();
        _accept.GetAwaiter().GetResult();
        Task.WhenAll(_forward).GetAwaiter().GetResult();
        _stop.Dispose();
    }
}
