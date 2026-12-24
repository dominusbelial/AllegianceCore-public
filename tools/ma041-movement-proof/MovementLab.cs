using System.Reflection;
using Allegiance.ClientCore.Flight;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv = Allegiance.Server.Server;

namespace MA041MovementProof;

/// <summary>A simulated link. Position updates are sent reliably and in order on every transport, so a
/// lost packet never goes missing: it is sent again and everything behind it waits.</summary>
/// <param name="outageEvery">Every so many seconds the line goes quiet for <paramref name="outage"/> seconds.</param>
public sealed class LabLink(double oneWay = 0.03, double jitter = 0, double loss = 0, int seed = 1, double outageEvery = 0, double outage = 0)
{
    private readonly Random _random = new(seed);
    private double _lastArrival;

    public double OneWay => oneWay;

    public double Arrival(double sent)
    {
        double at = sent + oneWay + jitter * _random.NextDouble();
        for (int i = 0; i < 8 && _random.NextDouble() < loss; i++) at += Math.Max(0.2, 3 * oneWay) * (1 << Math.Min(i, 3));
        if (outageEvery > 0 && at >= outageEvery && at % outageEvery < outage) at += outage - at % outageEvery;
        return _lastArrival = Math.Max(_lastArrival, at);
    }
}

/// <summary>What a dishonest client does to the pose it reports.</summary>
public enum Cheat { None, FasterThanTheHull, HiddenExtraDistance, Jumps }

/// <summary>One pilot: the production own-ship simulator behind a simulated link.</summary>
public sealed class LabPilot
{
    public required ConnectionId Peer;
    public required Ship Ship;
    public required string Name;
    public LabLink Up = new(), Down = new(seed: 2);
    public Cheat Cheat;
    /// <summary>The cheat is used between these simulation seconds.</summary>
    public double CheatFrom = 5, CheatUntil = double.PositiveInfinity;
    public Func<double, ControlData> Controls = _ => new(0, 0, 0, 1f);
    public OwnShipSimulator Sim = new();
    public int Resets, Clusters;
    /// <summary>Resets the server sent: received ones and those still on the way.</summary>
    public int ResetsSent => Resets + ToClient.Count(m => m.Reset);

    internal byte Cookie;
    internal double NextSend, NextJump;
    internal bool Seeded;
    internal readonly Queue<(double At, byte[] Bytes)> ToServer = new();
    internal readonly Queue<(double At, bool Reset, byte Cookie, ServerShipUpdate Pose)> ToClient = new();
}

/// <summary>MA041 — the real server and its real packet path, driven tick by tick without sockets or a
/// wall clock, so every run of a scenario is the same.</summary>
public sealed class MovementLab : IDisposable
{
    public const double Tick = 0.05;
    public readonly Srv Server;
    public readonly Mission Mission;
    public readonly Sector Sector;
    public readonly List<LabPilot> Pilots = [];
    /// <summary>Every packet the server published, in order, when set.</summary>
    public Action<uint, byte[], int, bool>? Published;
    private readonly Dictionary<uint, LabPilot> _byPeer = [];
    private readonly List<(ConnectionId, Ship, Sector)> _seats = [];
    private double _now;
    private short _nextShip = 2000;

    public MovementLab(bool report, int seed = 0x5EED)
    {
        Server = new Srv { SpawnInitialMinersAtBoot = false, SimulationRandom = new Random(seed) };
        Server.TestUpdateCadenceClock = () => _now;
        Server.Boot(new ServerConfig
        {
            ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
            UpdatesPerSecond = 20, BenchmarkSeed = seed, MovementReport = report,
            LiveSettings = new() { TimeScale = 1.0 },
            Games = [new() { Name = "MA041", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
        });
        Mission = Server.TestMission!;
        Sector = Mission.Sectors.First(s => s.Stations.Count == 0);
        foreach (var empty in EmptySectors)
            foreach (var rock in empty.Mineable.ToArray()) empty.RemoveAsteroid(rock);
        Mission.Stage = MissionStage.Started;
        Server.TestPublicationCapture = Capture;
    }

    public IEnumerable<Sector> EmptySectors => Mission.Sectors.Where(s => s.Stations.Count == 0);

    public DataHullTypeIGC Fighter => Mission.Core.HullTypes.Values
        .Where(h => h.HasCapability(DataHullTypeIGC.HabmFighter) && !h.HasCapability(DataHullTypeIGC.HabmLifepod)
            && h.Thrust > 0 && h.Speed is > 80 and < 200).OrderBy(h => h.HullId).First()
        with { HitPoints = 1_000_000 };                                    // nobody ejects: the lab has no pods

    public LabPilot Add(string name, Vector3 at, Vector3? facing = null, short side = 0, Sector? sector = null, float speed = 0,
        DataHullTypeIGC? hull = null)
    {
        var orientation = Orientation.Identity;
        if (facing is { } f) orientation.Set(f, MathF.Abs(f.Y) > 0.9f ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0));
        var ship = new Ship(_nextShip++, hull ?? Fighter, at, orientation.GetForward() * speed, orientation) { SideId = side, Name = name };
        Mission.PlaceShip(ship, sector ?? Sector);
        var pilot = new LabPilot { Peer = new((uint)(700 + Pilots.Count)), Ship = ship, Name = name };
        Pilots.Add(pilot);
        _byPeer[pilot.Peer.Value] = pilot;
        _seats.Add((pilot.Peer, ship, sector ?? Sector));
        return pilot;
    }

    /// <summary>Seat everybody. Call once, after the last <see cref="Add"/>.</summary>
    public void Seat()
    {
        Server.TestSeedPeers(_seats);
        var names = (Dictionary<ConnectionId, string>)Private("_peerNames");
        foreach (var pilot in Pilots)
        {
            names[pilot.Peer] = pilot.Name;
            var stats = ShipDeadReckoner.HullStats.FromHull(pilot.Ship.HullType,
                pilot.Ship.GlobalAttributeFactor(GlobalAttributeSet.Thrust), pilot.Ship.GlobalAttributeFactor(GlobalAttributeSet.MaxSpeed),
                pilot.Ship.GlobalAttributeFactor(GlobalAttributeSet.TurnRate), pilot.Ship.GlobalAttributeFactor(GlobalAttributeSet.TurnTorque));
            pilot.Sim.SetHull(stats, 0f);
            pilot.Sim.Seed(pilot.Ship.Position, pilot.Ship.Velocity, pilot.Ship.Orientation, new float[3]);
            pilot.Seeded = true;
            pilot.NextSend = 0.15 * (pilot.Peer.Value % 3) / 3;
        }
    }

    private object Private(string field) =>
        typeof(Srv).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Server)!;

    /// <summary>The server's own undock, as the client's request reaches it.</summary>
    public void Undock(LabPilot pilot)
    {
        var live = ((System.Collections.IDictionary)Private("_peerShips"))[pilot.Peer]!;
        typeof(Srv).GetMethod("PerformUndock", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Server, [pilot.Peer, live]);
    }

    /// <summary>End the match the way every victory does, and return the report's lines.</summary>
    public string[] EndMatch()
    {
        var before = Console.Out;
        var text = new StringWriter();
        Console.SetOut(text);
        try
        {
            typeof(Srv).GetMethod("DeclareGameOver", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(Server, [Mission, (short)0, "test"]);
        }
        finally { Console.SetOut(before); }
        return [.. text.ToString().Split('\n', StringSplitOptions.TrimEntries).Where(l => l.StartsWith("[movement]", StringComparison.Ordinal))];
    }

    private void Capture(ConnectionId peer, byte[] bytes, int key, bool guaranteed)
    {
        Published?.Invoke(peer.Value, bytes, key, guaranteed);
        if (!_byPeer.TryGetValue(peer.Value, out var pilot)) return;
        // SET_CLUSTER and SHIP_RESET always travel alone in an ordinary (key 0) packet.
        if (key != 0 || bytes.Length < 4) return;
        ushort fmid = BitConverter.ToUInt16(bytes, 2);
        if (fmid != ShipReset.Fmid && fmid != SetCluster.Fmid) return;
        foreach (var message in FedPacket.Unpack(bytes))
        {
            double at = pilot.Down.Arrival(Server.SimNow);
            if (fmid == ShipReset.Fmid) { var m = ShipReset.Decode(message); pilot.ToClient.Enqueue((at, true, m.Cookie, m.Ship)); }
            else { var m = SetCluster.Decode(message); pilot.ToClient.Enqueue((at, false, m.Cookie, m.Ship)); }
            break;
        }
    }

    public void Run(double seconds, Action<double>? eachTick = null)
    {
        int ticks = (int)Math.Round(seconds / Tick);
        for (int i = 0; i < ticks; i++)
        {
            eachTick?.Invoke(Server.SimNow);
            Step();
        }
        Server.FlushBroadcastSnapshots();
    }

    /// <summary>Pilots act, then the server ticks. Only the server's part is timed by callers.</summary>
    public void Step()
    {
        PilotsAct();
        ServerTick();
    }

    public void ServerTick()
    {
        _now += Tick;
        Server.TickSim();
    }

    public void PilotsAct()
    {
        // Packets are published on a worker. Wait for it, or a reset would sometimes come a tick later.
        Server.FlushBroadcastSnapshots();
        double now = Server.SimNow;
        foreach (var pilot in Pilots) Act(pilot, now);
    }

    private void Act(LabPilot pilot, double now)
    {
        while (pilot.ToClient.TryPeek(out var next) && next.At <= now)
        {
            pilot.ToClient.Dequeue();
            pilot.Cookie = next.Cookie;
            pilot.Sim.Seed(next.Pose.Position, next.Pose.Velocity, next.Pose.Orientation, next.Pose.TurnRates);
            if (next.Reset) pilot.Resets++; else pilot.Clusters++;
        }
        bool flying = pilot.Ship.StationId is null && pilot.Ship.Sector is not null;
        if (flying)
        {
            pilot.Sim.Step((float)Tick, pilot.Controls(now), 0);
            Misbehave(pilot, now);
            if (now >= pilot.NextSend)
            {
                pilot.NextSend = now + ShipUpdateCadence.CadenceSeconds - 1e-6;
                // The client's clock is the last PING answer, so it runs behind by the way down.
                uint time = (uint)Math.Max(1, Math.Round((now - pilot.Down.OneWay) * 1000));
                var velocity = pilot.Sim.Velocity;
                if (pilot.Cheat == Cheat.FasterThanTheHull && Cheating(pilot, now)) velocity *= 1.5f;
                var update = new ShipUpdate
                {
                    Time = time, Cookie = pilot.Cookie,
                    Payload = ClientShipUpdate.FromPose(time, pilot.Sim.Position, velocity, pilot.Sim.Orientation, 0,
                        pilot.Sim.Controls, pilot.Sim.TurnRates, 0f),
                };
                pilot.ToServer.Enqueue((pilot.Up.Arrival(now), FedPacket.Pack([update.Encode()])));
            }
        }
        while (pilot.ToServer.TryPeek(out var packet) && packet.At <= now)
        {
            pilot.ToServer.Dequeue();
            ((ITransportSite)Server.TestHost).OnReceive(pilot.Peer, packet.Bytes);
        }
    }

    private static bool Cheating(LabPilot pilot, double now) => now >= pilot.CheatFrom && now < pilot.CheatUntil;

    private static void Misbehave(LabPilot pilot, double now)
    {
        if (!Cheating(pilot, now)) return;
        var sim = pilot.Sim;
        float extra = pilot.Cheat switch
        {
            Cheat.FasterThanTheHull => 0.5f * sim.Velocity.Length() * (float)Tick,
            Cheat.HiddenExtraDistance => 0.5f * sim.Velocity.Length() * (float)Tick,      // the reported speed stays legal
            Cheat.Jumps when now >= pilot.NextJump => 1500f,
            _ => 0f,
        };
        if (extra == 0f) return;
        if (pilot.Cheat == Cheat.Jumps) pilot.NextJump = now + 8;
        sim.Seed(sim.Position + sim.Orientation.GetForward() * extra, sim.Velocity, sim.Orientation, sim.TurnRates);
    }

    public void Dispose()
    {
        var before = Console.Out;
        Console.SetOut(TextWriter.Null);
        try { Server.Dispose(); } finally { Console.SetOut(before); }
    }

    /// <summary>A wide circle at top speed.</summary>
    public static ControlData FullThrottle(double t) => new(0.05f, 0, 0, 1f);

    /// <summary>Climbing turns, straight runs and hard stops.</summary>
    public static ControlData Weave(double t, int phase = 0)
    {
        double p = (t + phase * 1.7) % 12;
        return p < 4 ? new(0.8f, 0.1f, 0, 1f) : p < 7 ? new(0, 0, 0, 1f) : p < 10 ? new(-0.7f, -0.3f, 0.4f, 0.6f) : new(0, 0, 0, -0.8f);
    }
}
