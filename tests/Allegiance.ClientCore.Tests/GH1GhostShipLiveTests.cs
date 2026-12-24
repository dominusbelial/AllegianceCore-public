using System.Reflection;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Xunit.Abstractions;
using Cfg = global::Allegiance.Server.ServerConfig;
using Gm = global::Allegiance.Server.GameConfig;
using Srv = global::Allegiance.Server.Server;

namespace Allegiance.ClientCore.Tests;

/// <summary>GH1 — over a real server and connection, with every position update held back so that kills and departures
/// overtake it: a ship that left stays away, and a ship that comes back is drawn again, whichever way it comes.</summary>
[Collection("LiveNetwork")]
[Trait("Tier", "Live")]   // paced against wall time
[Trait("Requires", "Artwork")]
public sealed partial class GH1GhostShipLiveTests(ITestOutputHelper output)
{
    private const int LagMs = 400;
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static object? Call(Srv server, string method, params object?[] args) =>
        typeof(Srv).GetMethod(method, Any)!.Invoke(server, args);

    private static void Kill(Ship ship)
    {
        var table = ship.Mission!.Core.Constants.DamageConstants;
        byte type = ship.Mission!.Core.ProjectileTypes.Values.Select(p => p.DamageType)
            .First(t => t < table.Length && ship.HullType.DefenseType < table[t].Length && table[t][ship.HullType.DefenseType] > 0);
        ship.ReceiveDamage(type, ship.HitPoints * 1e6f, ship.Mission!.LastUpdate, ship.Position, ship.Position, launcher: null);
    }

    private sealed class Stage : IDisposable
    {
        public readonly Srv Server = new();
        public readonly List<Ship> Ships = [];
        private readonly List<IDisposable> _open = [];
        public DataStationIGC Garrison;
        public Sector Home = null!;
        public short VictimSide;

        public Stage(bool enemy)
        {
            Server.ShipSpawner = (core, mission, id) =>
            {
                Garrison = mission.Sectors.SelectMany(s => s.Stations).First(st => st.SideId == mission.Sides[0].Id);
                Home = mission.Sectors.First(s => s.Stations.Contains(Garrison));
                var pod = core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmLifepod));
                VictimSide = enemy ? mission.Sides[1].Id : mission.Sides[0].Id;
                var ship = new Ship(id, pod, Near(Ships.Count * 60), Vector3.Zero, Orientation.Identity)
                    { SideId = Ships.Count == 0 ? VictimSide : mission.Sides[0].Id };
                mission.PlaceShip(ship, Home);
                Ships.Add(ship);
                return (ship, Home);
            };
            Server.Boot(new Cfg
            {
                ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
                SideSelectAutoSeatSeconds = 30, Reconnect = new() { Enabled = true, GraceSeconds = 10 },
                Games = [new Gm { Name = "GH1", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
            });
            foreach (var m in Server.Missions) m.Stage = MissionStage.Started;
        }

        public Vector3 Near(float along) => new(Garrison.Position[0] + along, Garrison.Position[1], Garrison.Position[2] + 1500f);

        /// <summary>One 50 ms tick per 50 ms: the lag is wall time.</summary>
        public void Tick(int count = 1)
        {
            for (int i = 0; i < count; i++)
            {
                long start = Environment.TickCount64;
                Server.TickSim();
                Thread.Sleep((int)Math.Max(1, 50 - (Environment.TickCount64 - start)));
            }
        }

        public int Until(Func<bool> done, int ticks, string what)
        {
            for (int n = 0; ; n++)
            {
                if (done()) return n;
                Assert.True(n < ticks, what);
                Tick();
            }
        }

        public (ConnectionSession Session, GH1LagProxy Proxy) Join(string name, int lag)
        {
            var proxy = new GH1LagProxy(Server.BoundPort, lag);
            var session = new ConnectionSession();
            _open.Add(session); _open.Add(proxy);
            session.EnableAutoReconnect(10);
            session.Connect(proxy.Port, name);
            session.SendLogonRequest(new()
            {
                CharacterName = name, ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "pw", FedsrvVer = LogonRequest.MsgVer,
                Time = 1, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = 8210000000000000100ul + (ulong)name[0], DrmHash = "gh1",
            });
            Until(() => session.Ack is not null, 200, "no LOGONACK");
            session.SendPositionReq(-1);
            Until(() => { lock (session.Gate) return session.World.MyShipId is not null; }, 200, "not seated");
            return (session, proxy);
        }

        public void Dispose() { foreach (var x in _open) x.Dispose(); Server.Dispose(); }
    }

    private static bool Drawn(ConnectionSession viewer, short ship, short sector)
    {
        lock (viewer.Gate)
            return viewer.World.Ships.TryGetValue(ship, out var e) && !e.IsNotVisible && e.PoseSectorId == sector && e.SectorId == sector
                && e.StationId == -1 && e.ParentId < 0 && e.Latest is not null;
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_ship_that_left_stays_away_and_every_way_back_shows_it(bool enemy)
    {
        Require.Artwork();
        using var s = new Stage(enemy);
        var (alpha, _) = s.Join("Alpha", 0);
        var (viewer, proxy) = s.Join("Viewer", LagMs);
        Ship a = s.Ships[0], b = s.Ships[1];
        var mission = a.Mission!;
        var elsewhere = mission.Sectors.First(x => x != s.Home);
        var problems = new List<string>();
        void Check(string way, Action leave, Action back, Ship? who = null)
        {
            var ship = who ?? a;
            s.Until(() => Drawn(viewer, ship.Id, s.Home.Id), 60, $"{way}: not in view at the start");
            s.Tick(10);
            leave();
            int hidden = s.Until(() => !Drawn(viewer, ship.Id, s.Home.Id), 20, $"{way}: never left the view");
            int ghost = 0;
            for (int i = 0; i < 16; i++) { s.Tick(); if (Drawn(viewer, ship.Id, s.Home.Id)) ghost++; }
            back();
            int shown = 0;
            while (!Drawn(viewer, ship.Id, s.Home.Id) && shown < 60) { s.Tick(); shown++; }
            // Still there once the updates sent before the return have come in as well.
            int lost = 0;
            for (int i = 0; i < 16; i++) { s.Tick(); if (!Drawn(viewer, ship.Id, s.Home.Id)) lost++; }
            string line = $"{way}: hidden after {hidden}, ghost for {ghost}, back after {shown}, lost again for {lost} ticks of 50 ms";
            output.WriteLine(line);
            if (ghost > 0 || shown > 20 || lost > 0) problems.Add(line);
        }
        void Launch() { alpha.SendDocked(-1); s.Until(() => a.StationId is null, 60, "no launch"); a.Position = s.Near(0); a.Velocity = Vector3.Zero; }
        void Move(Ship ship, Sector to, Vector3 at)
        {
            ship.Position = at; ship.Velocity = Vector3.Zero;
            Call(s.Server, "MoveShipToSector", ship, to, true);
            Call(s.Server, "SendOwnerSetCluster", ship, to);
        }
        Vector3 far = new(4000, 4000, 4000);

        Check("death, respawn and launch", () => Kill(a), enemy
            ? () => { Launch(); Move(a, s.Home, s.Near(0)); }   // the enemy pod comes back at its own base
            : Launch);
        Check("aleph", () => Move(a, elsewhere, far), () => Move(a, s.Home, s.Near(0)));
        if (!enemy)
        {
            Check("dock and launch", () =>
            {
                a.StationId = s.Garrison.StationId;
                Call(s.Server, "OnShipDocked", a, (short?)s.Garrison.SideId);
            }, Launch);
            Check("ripcord", () => Move(a, elsewhere, far), () =>
            {
                a.SetRipcordModel(new Ship.RipcordTarget((short)IgcObjectType.Station, s.Garrison.StationId, s.Home.Id));
                Call(s.Server, "PerformRipcordTeleport", a);
            });
            var carrier = s.Server.SpawnNpcShip(mission, s.Home, a.SideId!.Value, s.Near(200));
            // As after boarding in the hangar and launching together: PerformBoard itself needs both docked.
            Check("gunner aboard, then in a pod as the carrier is destroyed", () => { a.ParentShip = carrier; carrier.AddChildShip(a); }, () =>
                Call(s.Server, "KillInfectedShip", mission, carrier, b));   // the one path that gives a gunner a pod in flight
        }
        // The pilot's own pod: the ship dies, its id flies on.
        a.ChangeHull(mission.Core.HullTypes.Values.First(h => !h.HasCapability(DataHullTypeIGC.HabmLifepod)));
        s.Tick(12);
        Kill(a);
        s.Tick();
        Assert.False(a.Dead);
        Assert.True(a.HullType.HasCapability(DataHullTypeIGC.HabmLifepod));
        int noPod = 0;
        for (int i = 0; i < 20; i++) { s.Tick(); if (!Drawn(viewer, a.Id, s.Home.Id)) noPod++; }
        output.WriteLine($"ejected pod: not drawn for {noPod} of 20 ticks");
        if (noPod > 2) problems.Add($"ejected pod: not drawn for {noPod} of 20 ticks");
        var drone = s.Server.SpawnNpcShip(mission, s.Home, a.SideId!.Value, s.Near(300));
        Check("drone, through an aleph", () => Move(drone, elsewhere, far), () => Move(drone, s.Home, s.Near(300)), drone);
        Check("the viewer leaves and returns", () => { b.Position = far; Move(b, elsewhere, far); }, () => Move(b, s.Home, s.Near(60)));

        s.Tick(10);
        proxy.Drop();
        s.Until(() => { lock (viewer.Gate) return viewer.World.MyShipId is null; }, 100, "the drop was not noticed");
        s.Until(() => { lock (viewer.Gate) return viewer.World.MyShipId is not null; }, 200, "no resume");
        int resumed = s.Until(() => Drawn(viewer, a.Id, s.Home.Id), 20, "not drawn after a resumed connection");
        var (late, _) = s.Join("Late", LagMs);
        int joined = s.Until(() => Drawn(late, a.Id, s.Home.Id) && Drawn(late, drone.Id, s.Home.Id), 20, "not drawn for a player who joined later");
        output.WriteLine($"resumed connection: {resumed} ticks; joined later: {joined} ticks; {proxy.Delayed} updates held back");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.True(proxy.Delayed > 100);
    }

    /// <summary>One local match against bots. A pilot that keeps launching counts, tick by tick, ships that fly in its sector
    /// and in its scanners' view but are not drawn, and ships drawn that do not fly there.</summary>
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(LagMs)]
    public async Task Bot_match_draws_every_ship_in_view_and_no_other(int lagMs)
    {
        Require.Artwork();
        using var host = await SkirmishHost.StartAsync(new SkirmishOptions { Size = SkirmishSize.Medium, Seed = 39, StartCountdownSeconds = 3,
            TechMode = "unlocked", StartAsSpectator = false, Goals = new MissionGoals { GameLengthSeconds = 100 } });
        using var proxy = new GH1LagProxy(host.Port, lagMs);
        using var session = new ConnectionSession();
        session.Connect(proxy.Port, "gh1-pilot");
        session.SendLogonRequest(new()
        {
            CharacterName = "gh1-pilot", FedsrvVer = LogonRequest.MsgVer, ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "",
            Time = 1, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = 72702,
        });
        session.WaitForAck(10000);
        session.SendPositionReq(0);
        await MA039LiveMatchRecordingTests.Until(() => session.World.MyShipId is not null && session.World.MySideId == 0, 20, "no seat");
        var fly = MA039LiveMatchRecordingTests.Fly(session);
        var audit = new GH1ViewAudit(1 + lagMs / 1000.0);
        long end = Environment.TickCount64 + 160_000;
        bool started = false;
        int moves = 0;
        long nextMove = 0;
        // The pilot goes where the two sides meet, so that it sees ships die, leave and come back.
        void FollowTheFight(Srv server)
        {
            if (Environment.TickCount64 < nextMove) return;
            nextMove = Environment.TickCount64 + 1500;
            short me; lock (session.Gate) me = session.World.MyShipId ?? -1;
            var sectors = server.Missions[0].Sectors;
            var self = sectors.SelectMany(x => x.Models).OfType<Ship>().FirstOrDefault(x => x.Id == me);
            if (self?.Sector is not { } here || self.Dead || self.StationId is not null || self.ParentShip is not null) return;
            int Heat(Sector x)
            {
                var others = x.GetShipUpdateCandidates().Where(y => y != self).ToList();
                return 10 * Math.Min(others.Count(y => y.SideId == 0), others.Count(y => y.SideId == 1)) + others.Count;
            }
            var best = sectors.MaxBy(Heat)!;
            if (best == here || Heat(best) <= Heat(here)) return;
            self.Position = best.GetShipUpdateCandidates()[0].Position + new Vector3(600, 600, 300);
            Call(server, "MoveShipToSector", self, best, true);
            Call(server, "SendOwnerSetCluster", self, best);
            moves++;
        }
        // Bots rarely finish each other off in so short a match, so every few seconds one of the pilots in
        // view is shot down; pods first, as only they die for good.
        int kills = 0;
        long nextKill = Environment.TickCount64 + 15_000;
        void DestroyOne(Srv server)
        {
            if (Environment.TickCount64 < nextKill) return;
            nextKill = Environment.TickCount64 + 1500;
            short me; lock (session.Gate) me = session.World.MyShipId ?? -1;
            var ships = server.Missions[0].Sectors.SelectMany(x => x.GetShipUpdateCandidates()).ToList();
            var victim = ships.OrderBy(x => !x.HullType.HasCapability(DataHullTypeIGC.HabmLifepod)).FirstOrDefault(x => x.Sector == ships.FirstOrDefault(y => y.Id == me)?.Sector
                && x.Id != me && !x.IsNpc && (x.SideId == 0 || x.SeenBySide(0)));
            if (victim is null) return;
            Kill(victim);
            kills++;
        }
        while (Environment.TickCount64 < end)
        {
            bool over = host.OnSimulation(server =>
            {
                bool playing = server.Missions[0].Stage == MissionStage.Started;
                started |= playing;
                if (playing) { FollowTheFight(server); DestroyOne(server); audit.Sample(server, session); }
                return started && !playing;
            });
            if (over) break;
            fly();
            await Task.Delay(25);
        }
        output.WriteLine($"lag {lagMs} ms: pilot moved {moves} times, {kills} destroyed, {audit}\n"
            + $"arrivals {proxy.Arrivals}, {proxy.ArrivalBytes} of {proxy.Bytes} bytes sent to the pilot");
        Assert.True(audit.Samples > 200 && audit.Seen.Count > 2 && kills > 3 && audit.Returns > 2, $"too little seen: {audit}");
        Assert.True(audit.Missing.Count == 0 && audit.Ghosts.Count == 0, audit.ToString());
    }
}
