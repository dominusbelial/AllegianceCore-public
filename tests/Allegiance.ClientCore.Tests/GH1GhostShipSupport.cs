using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Srv = global::Allegiance.Server.Server;

namespace Allegiance.ClientCore.Tests;

/// <summary>GH1 — a TCP proxy that holds back only the server's position streams, so every other message overtakes
/// them. That is what the two send lanes do to a slow client (P634), made certain instead of rare.</summary>
internal sealed class GH1LagProxy : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly ushort _server;
    private readonly int _lagMs;
    private volatile Socket? _client, _upstream;
    private volatile bool _stopped;
    public ushort Port { get; }
    public int Delayed, Arrivals;
    public long Bytes, ArrivalBytes;
    /// <summary>Every frame body the server sent, in its order. Runs on the proxy's thread.</summary>
    public Action<byte[]>? Tap;

    public GH1LagProxy(ushort server, int lagMs)
    {
        (_server, _lagMs) = (server, lagMs);
        _listener.Start();
        Port = (ushort)((IPEndPoint)_listener.LocalEndpoint).Port;
        Run(() => { while (!_stopped) Serve(_listener.AcceptTcpClient()); });
    }

    /// <summary>Cut the current connection. A new one is accepted.</summary>
    public void Drop() { _client?.Dispose(); _upstream?.Dispose(); }
    public void Dispose() { _stopped = true; _listener.Stop(); Drop(); }

    private static void Run(Action body) => new Thread(() =>
    {
        try { body(); }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or InvalidOperationException) { }
    }) { IsBackground = true }.Start();

    private void Serve(TcpClient client)
    {
        var upstream = new TcpClient();
        upstream.Connect(IPAddress.Loopback, _server);
        client.NoDelay = upstream.NoDelay = true;
        (_client, _upstream) = (client.Client, upstream.Client);
        NetworkStream down = client.GetStream(), up = upstream.GetStream();
        var held = new Queue<(long Due, byte[] Frame)>();
        Run(() => { try { down.CopyTo(up); } finally { upstream.Dispose(); } });
        Run(() =>
        {
            var head = new byte[5];
            try
            {
                while (true)
                {
                    up.ReadExactly(head);
                    var frame = new byte[5 + BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(1))];
                    head.CopyTo(frame, 0);
                    up.ReadExactly(frame.AsSpan(5));
                    Bytes += frame.Length;
                    if (frame.Length >= 11 && frame[7] == SingleShipUpdate.Fmid && frame[8] == 0
                        && BinaryPrimitives.ReadInt16LittleEndian(frame.AsSpan(9)) == -1) { Arrivals++; ArrivalBytes += frame.Length; }
                    Tap?.Invoke(frame[5..]);
                    if (IsPositionStream(frame.AsSpan(5)))
                        lock (held) { Delayed++; held.Enqueue((Environment.TickCount64 + _lagMs, frame)); }
                    else lock (down) down.Write(frame);
                }
            }
            finally { client.Dispose(); }
        });
        Run(() =>
        {
            while (client.Connected)
            {
                byte[]? frame = null;
                lock (held)
                    if (held.TryPeek(out var next) && next.Due <= Environment.TickCount64) frame = held.Dequeue().Frame;
                if (frame is null) Thread.Sleep(2);
                else lock (down) down.Write(frame);
            }
        });
    }

    private static bool IsPositionStream(ReadOnlySpan<byte> body)
    {
        // Packet: messages back to back, each with its own size and id, then a checksum.
        if (body.Length < 4) return false;
        ushort id = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
        return id is HeavyShipsUpdate.Fmid or MissileUpdate.Fmid;
    }
}

/// <summary>GH1 — compares what one client draws with what its server flies in that sector.</summary>
internal sealed class GH1ViewAudit(double limitSeconds)
{
    private readonly Dictionary<short, double> _missing = new(), _ghost = new();
    public readonly List<string> Missing = [], Ghosts = [];
    public readonly HashSet<short> Seen = [];
    public int Samples, Returns, Deaths;
    public double LongestMissing, LongestGhost;
    private readonly HashSet<short> _left = [], _dead = [];
    private short _sector = -1;

    /// <summary>Call between server ticks.</summary>
    public void Sample(Srv server, ConnectionSession session)
    {
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)) return;
            var self = server.Missions.SelectMany(m => m.Sectors).SelectMany(s => s.Models).OfType<Ship>().FirstOrDefault(s => s.Id == me);
            if (self?.Sector is not { } sector || self.SideId is not { } side || own.SectorId != sector.Id || own.IsDead) { Restart(-1); return; }
            if (_sector != sector.Id) Restart(sector.Id);
            Samples++;
            double now = server.SimNow;
            var flying = new HashSet<short>();
            foreach (var ship in sector.GetShipUpdateCandidates())
            {
                if (ship == self) continue;
                flying.Add(ship.Id);
                // Only what this side's scanners see is meant to be drawn; the client hides the rest.
                bool inView = ship.SideId == side || ship.SeenBySide(side);
                bool drawn = world.Ships.TryGetValue(ship.Id, out var e) && e.CanDrawInSector(sector.Id);
                if (drawn) { Seen.Add(ship.Id); if (_left.Remove(ship.Id)) Returns++; }
                Track(_missing, Missing, ship.Id, inView && !drawn, now, ref LongestMissing,
                    () => $"{ship.Id} {ship.HullType.Name} side {ship.SideId} dead {e?.IsDead} gone {e?.IsGone} unknown {e?.Unknown} pose {e?.PoseSectorId} parent {e?.ParentId} state {e?.State}");
            }
            foreach (var e in world.Ships.Values)
            {
                if (e.ShipId == me) continue;
                if (e.IsDead) { if (_dead.Add(e.ShipId)) Deaths++; } else _dead.Remove(e.ShipId);
                if (Seen.Contains(e.ShipId) && !flying.Contains(e.ShipId)) _left.Add(e.ShipId);
                Track(_ghost, Ghosts, e.ShipId, e.CanDrawInSector(sector.Id) && !flying.Contains(e.ShipId), now, ref LongestGhost,
                    () => $"{e.ShipId} {e.CharacterName} drawn, not flying here");
            }
        }
    }

    private void Restart(short sector) { _sector = sector; _missing.Clear(); _ghost.Clear(); }

    private void Track(Dictionary<short, double> since, List<string> found, short id, bool wrong, double now, ref double longest, Func<string> what)
    {
        if (!wrong) { since.Remove(id); return; }
        if (!since.TryGetValue(id, out double start)) { since[id] = now; return; }
        if (double.IsNaN(start)) return;
        longest = Math.Max(longest, now - start);
        if (now - start <= limitSeconds) return;
        found.Add($"t {now:F1}: {what()}");
        since[id] = double.NaN;     // once per episode
    }

    public override string ToString() => $"samples {Samples}, ships seen {Seen.Count}, returns {Returns}, deaths {Deaths}; "
        + $"missing {Missing.Count} (longest {LongestMissing:F2} s), ghosts {Ghosts.Count} (longest {LongestGhost:F2} s)"
        + string.Concat(Missing.Concat(Ghosts).Take(12).Select(x => "\n  " + x));
}
