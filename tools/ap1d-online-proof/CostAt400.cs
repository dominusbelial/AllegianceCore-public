using System.Diagnostics;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Tools.McpSpawner;

/// <summary><c>--cost</c>: what stage 4 costs the game's thread when 400 ships are in the player's world. No window, no server and no match:
/// the world is made of the messages a server sends, 60 frames a second take in its updates (every ship ten times a second), and the real
/// brain thinks beside them on its own thread. On and off in turns, so that both see the same computer.</summary>
static class CostAt400
{
    private const short Me = 1, Sectors = 4;
    private const int Ships = 400;

    private static ServerShipUpdate Pose(short id, float t)
    {
        float a = id * 0.7f + t * 0.05f, r = 600f + id * 7f;
        return ServerShipUpdate.FromValues(id, (int)(t * 1000), new ControlData(0, 0, 0, 1f), 1, new Vector3(r * MathF.Cos(a), id % 9 * 40f, r * MathF.Sin(a)),
            Orientation.Identity, new Vector3(-60f * MathF.Sin(a), 0, 60f * MathF.Cos(a)), [0, 0, 0], 1, 1, 1, 1, 1, 0, 1);
    }
    private static short SectorOf(short id) => (short)(1 + id % Sectors);
    private static DataStationIGC Station(short id, short side, short sector) => new([2000, 0, 0], [0, 1, 0], [0, 0, -1], [0, 0, 0, 0], sector, side, id, 1, 255, 255, "base");

    private static ConnectionSession World(out short bomber)
    {
        var session = new ConnectionSession { World = { ShowBotPilotNames = true } };
        var world = session.World;
        var hulls = Catalog.RepresentativeCore().HullTypes.Values;
        short fighter = hulls.Where(h => Showcase.ClassifyHull(h) == Showcase.HullRole.Fighter && !Catalog.IsLifepodHull(h.HullId)).Min(h => h.HullId);
        bomber = hulls.Where(h => Showcase.ClassifyHull(h) == Showcase.HullRole.Bomber && GunnerPolicy.TurretCapacity(h) > 0).Min(h => h.HullId);
        world.Apply(new SetCluster { SectorId = SectorOf(Me), Ship = Pose(Me, 0) });
        world.Apply(new ClusterInfo { Clusters = [.. Enumerable.Range(1, Sectors).Select(i => new ClusterInfo.ClusterEntry((short)i, i == 1))], Warps = [new(1, 2), new(2, 3), new(3, 4)] });
        typeof(ClientWorld).GetProperty("MySideId")!.SetValue(world, (short?)0);
        for (short i = 1; i <= Sectors; i++) world.Apply(new ExportCluster { Cluster = new(0, [0, 1, 0], 0, 0, 0, i, 0, 0, "Sector " + i, "", "", 0, 0, 0, true, false) });
        world.Apply(new ExportStation { Station = Station(500, 0, 1) });
        world.Apply(new ExportStation { Station = Station(501, 1, 4) });
        for (short id = Me; id <= Ships; id++)
        {
            short side = (short)(id % 2 == 1 ? 0 : 1), hull = id == Me || id % 20 == 1 ? bomber : fighter;
            string name = id == Me ? "Player" : id == 3 ? "Ann" : $"mcp-w1-b{id:D3}-{4000 + id}";
            world.Apply(new PlayerInfo { ShipId = id, ISide = side, CharacterName = name });
            world.Apply(new ExportShip { ShipId = id, SideId = side, HullId = hull, CharacterName = name });
            world.Apply(new SingleShipUpdate { OidTarget = id, Ship = Pose(id, 0) });
            world.Apply(new ShipStatusMessage { ShipId = id, HullId = hull, SectorId = SectorOf(id), StationId = -1, ParentId = -1 });
        }
        for (short i = 1; i < Sectors; i++)
        {
            world.Apply(new ExportWarp { Warp = new((short)(10 * i), (short)(10 * i + 1), 60, "", "", "aleph", [3000, 0, 0], [0, 0, -1], [0, 0, 0, 1], 0, i) });
            world.Apply(new ExportWarp { Warp = new((short)(10 * i + 1), (short)(10 * i), 60, "", "", "aleph", [-3000, 0, 0], [0, 0, -1], [0, 0, 0, 1], 0, (short)(i + 1)) });
        }
        world.Apply(new MissionStageMessage { Stage = MissionStageMessage.StageStarted });
        typeof(ConnectionSession).GetField("_transport", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(session, new Nowhere());
        return session;
    }

    /// <summary>A line that takes everything and says nothing.</summary>
    private sealed class Nowhere : ITransport
    {
        public bool IsConnected => true;
        public ConnectionId LocalId => default;
        public ushort BoundPort => 0;
        public void Host(ushort port = 0) { }
        public void Join(string address, ushort port, string playerName) { }
        public void Shutdown() { }
        public void Send(ConnectionId to, ReadOnlySpan<byte> payload, bool guaranteed) { }
        public void SendCoalescing(ConnectionId to, ReadOnlySpan<byte> payload, int key) { }
        public void SendGuaranteedCoalescing(ConnectionId to, ReadOnlySpan<byte> payload, int key) { }
    }

    public static int Run()
    {
        string artwork = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        using var session = World(out _);
        using var pilot = AiPilot.ForServer(artwork, "PCore001") ?? throw new InvalidOperationException("no core");
        List<double> off = [], on = [], ordered = [];
        double[] free = [], obeying = [];
        var clock = Stopwatch.StartNew();
        long frame = 0;
        for (int round = 0; round < 3; round++)   // under 30 s: a session that hears nothing for longer counts as lost
            foreach (var list in new[] { off, on, ordered })
            {
                var lease = list == off ? null : pilot.HandOver(session);
                if (list == ordered) lock (session.Gate) session.World.Apply(new QueuedCommandUpdate { CommandId = OrderChange.CidAttack, TargetType = IgcObjectType.Station, TargetId = 501, SenderId = 3 });
                double shown = -1;
                for (double from = clock.Elapsed.TotalSeconds; clock.Elapsed.TotalSeconds - from < 2.7; frame++)
                {
                    double next = clock.Elapsed.TotalMilliseconds + 1000 / 60d;
                    float t = (float)clock.Elapsed.TotalSeconds;
                    long began = Stopwatch.GetTimestamp();
                    lock (session.Gate)
                    {
                        for (short id = (short)(2 + frame % 6); id <= Ships; id += 6) session.World.Apply(new SingleShipUpdate { OidTarget = id, Ship = Pose(id, t) });
                        // Twenty people let the AI fly, and every quarter of a second one of them changes their mind: the most the server sends.
                        if (frame % 15 == 0) session.World.Apply(new AiPilots { Allowed = true, Flying = lease is not null, ShipIds = [.. Enumerable.Range(0, 20).Select(i => (short)(5 + 2 * ((frame / 15 + i) % 40)))] });
                    }
                    var own = Pose(Me, t);
                    lease?.ShowPose(Me, own.Position, own.Velocity, own.Orientation);
                    if (lease is not null && lease.TryRead(Environment.TickCount64, out var controls, out int state)) session.CommandControls(controls, state);
                    if (list == ordered && lease!.OpenOrder is not null && shown < 0) shown = clock.Elapsed.TotalSeconds - from;
                    if (clock.Elapsed.TotalMilliseconds > 0 && frame > 60) list.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
                    double rest = next - clock.Elapsed.TotalMilliseconds;
                    if (rest > 0) Thread.Sleep(TimeSpan.FromMilliseconds(rest));
                }
                if (list == on) free = pilot.PassTimes();
                if (list == ordered) { obeying = pilot.PassTimes(); Console.WriteLine($"[cost] order open: {lease!.OpenOrder?.Text ?? "none"}, first seen after {shown:F2} s"); }
                lease?.Revoke();
                Thread.Sleep(100);
            }
        if (session.Lost) throw new InvalidOperationException("the session was lost: the brain stood still for a part of the time");
        Console.WriteLine($"[cost] {session.World.Ships.Count} ships");
        foreach (var (name, list) in new[] { ("frame work, AI off       ", off.ToArray()), ("frame work, AI on        ", on.ToArray()), ("frame work, AI obeys Ann ", ordered.ToArray()), ("brain, own moments       ", free), ("brain, a person's order  ", obeying) })
        {
            if (list.Length == 0) throw new InvalidOperationException(name + " has no samples");
            var ms = list.Order().ToArray();
            Console.WriteLine(FormattableString.Invariant($"[cost] {name}: {ms.Length,5}x  median {ms[ms.Length / 2]:F3} ms   95 % {ms[(int)(ms.Length * .95)]:F3} ms   99 % {ms[(int)(ms.Length * .99)]:F3} ms   longest {ms[^1]:F2} ms"));
        }
        var names = new List<double>();
        for (int i = 0; i < 2000; i++)
        {
            long began = Stopwatch.GetTimestamp();
            lock (session.Gate) session.World.Apply(new AiPilots { Allowed = true, ShipIds = i % 2 == 0 ? [] : [.. Enumerable.Range(0, 20).Select(n => (short)(5 + 2 * n))] });
            names.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds * 1000);
        }
        names.Sort();
        Console.WriteLine(FormattableString.Invariant($"[cost] the list of AI pilots, 20 names changed: median {names[1000]:F1} us, 95 % {names[1900]:F1} us"));
        return 0;
    }
}
