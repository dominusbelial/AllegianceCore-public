using System.Reflection;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.StaticCoreText;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Allegiance.Tools.Core2Txt;
using Xunit.Abstractions;
using Srv = Allegiance.Server.Server;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1158: play the crystal fighter. A real server on the built PCrys001.igc, two real client
/// sessions, the crystal race on either side: buy, launch, fire both Lances, dock, eject and
/// restart. The other race can buy neither the fighter nor the Lance.
/// </summary>
[Collection("LiveNetwork")]
[Trait("Requires", "Artwork")]
public sealed class P1158CrystalFighterLiveTests(ITestOutputHelper output, P1158CrystalFighterLiveTests.Overlay overlay) : IClassFixture<P1158CrystalFighterLiveTests.Overlay>
{
    private const short Fighter = 1500, Lance = 1010, Crystal = 150, Dreghklar = 1;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>The artwork folder the builder makes: stock links, the core, the stand-in model.</summary>
    public sealed class Overlay : IDisposable
    {
        private string? _dir;
        public string Dir => _dir ??= Make();
        private static string Make()
        {
            var repo = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(repo!.FullName, "AllegianceCore.slnx"))) repo = repo.Parent;
            string dir = Path.Combine(StaticCoreRoundtrip.ScratchRoot(), "p1158-" + Guid.NewGuid().ToString("N"));
            ExpansionBuilder.WriteOverlay(Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "PCore001.igc"),
                Path.Combine(repo.FullName, "expansions", "crystal"), dir, null);
            return dir;
        }
        public void Dispose() { if (_dir is not null) Directory.Delete(_dir, true); }
    }

    private sealed class Pilot(ConnectionSession session, short side)
    {
        public ConnectionSession Session => session;
        public short Side => side;
        public short ShipId { get { lock (session.Gate) return session.World.MyShipId!.Value; } }
        public T Read<T>(Func<State.ClientWorld, T> f) { lock (session.Gate) return f(session.World); }
    }

    private static LogonRequest Request(string name, ulong id) => new()
    {
        CharacterName = name, ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 1158u, DwCookie = uint.MaxValue, CrcFileList = -1,
        SteamAuthTicket = new byte[16], SteamID = id, DrmHash = "p1158",
    };

    private static void Pump(Srv server, Func<bool> done, string what, int ticks = 4000)
    {
        for (int i = 0; i < ticks; i++)
        {
            if (done()) return;
            server.TickSim();
            Thread.Sleep(1);
        }
        Assert.True(done(), $"timed out: {what}");
    }

    private static Ship ServerShip(Srv server, short id) =>
        server.Missions[0].Sectors.SelectMany(s => s.Models.OfType<Ship>()).Single(s => s.Id == id);

    /// <summary>The hangar's offer, computed the way Game1 does it (Game1.Panes.cs:103).</summary>
    private static (ShopCatalog Offer, ShipEntityView Me) Hangar(Pilot p) => p.Read(w =>
    {
        var me = w.Ships[w.MyShipId!.Value];
        var type = w.MissionCore!.StationTypes[w.Stations[me.StationId].StationTypeId];
        return (ShopCatalog.FromCore(w.MissionCore)!.FilteredFor(type.TtbmLocal, w.DevelopmentTechsFor(p.Side)),
            new ShipEntityView(me.HullId, me.Loadout?.ToArray() ?? []));
    });
    private sealed record ShipEntityView(short HullId, ExpandedPartData[] Loadout);

    private void BuyAndLaunch(Srv server, Pilot p, short hull)
    {
        var (offer, me) = Hangar(p);
        Assert.Contains(offer.Hulls, h => h.HullId == hull);
        var shop = new ShopModel(offer, me.HullId, me.Loadout, 0, new ShopCustomLoadouts());
        shop.CycleHullTo(hull);
        if (hull == Fighter)
            Assert.Equal([0, 1], shop.ChosenParts.Where(x => x.PartId == Lance).Select(x => (int)x.MountId).Order());
        p.Session.SendBuyLoadout(shop.EffectiveHullId, fLaunch: true, parts: shop.ChosenParts.ToArray());
        Pump(server, () => p.Read(w => w.Ships[w.MyShipId!.Value] is { StationId: -1 } s && s.HullId == hull)
            && ServerShip(server, p.ShipId).StationId is null, $"side {p.Side} buys and launches hull {hull}");
    }

    /// <summary>Hold two ships nose to tail in clear space so every shot can hit.</summary>
    private static void Hold(Srv server, Ship ship, Sector sector, Vector3 at, Vector3 facing)
    {
        // The server's own warp arrival, so that the pilot's client changes sector too.
        if (!ReferenceEquals(ship.Sector, sector))
            typeof(Srv).GetMethod("OnShipWarped", Private)!.Invoke(server, [ship, ship.Sector, sector]);
        var o = new Orientation();
        o.Set(facing);
        ship.SetOrientation(o);
        ship.Position = at;
        ship.Velocity = Vector3.Zero;
    }

    private static void Dock(Srv server, Pilot p, string what)
    {
        p.Session.CommandControls(ControlData.Neutral);
        var ship = ServerShip(server, p.ShipId);
        var mission = server.Missions[0];
        var home = mission.Sectors.SelectMany(s => s.Stations).First(s => s.SideId == p.Side);
        var sector = mission.Sectors.Single(s => s.Id == home.ClusterId);
        Assert.Same(sector, ship.Sector);
        ship.Position = DockTestPlacement.Inside(mission, home, ship.HullType);
        ship.Velocity = Vector3.Zero;
        Pump(server, () => p.Read(w => w.Ships[w.MyShipId!.Value].StationId != -1), what);
    }

    [SkippableTheory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void Buy_launch_fire_both_lances_dock_eject_and_restart(short crystalSide, bool research)
    {
        Require.Artwork();
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(new ServerConfig
        {
            ArtPath = overlay.Dir, StaticCore = "PCrys001.igc", Port = 0, UpdatesPerSecond = 20,
            Games = [new() { Name = "P1158", Map = "XXV_simple.igc", MapSeed = 1, Teams = 2, AllowDevelopments = research,
                CivIds = crystalSide == 0 ? [Crystal, Dreghklar] : [Dreghklar, Crystal], SideNames = ["Alpha", "Bravo"] }],
        });
        var mission = server.Missions[0];
        mission.Stage = MissionStage.Started;
        Assert.Equal(Crystal, mission.Sides[crystalSide].Civilization.CivilizationId);

        var hits = new List<(short Victim, short Attacker, byte Type, float Raw, double Removed)>();
        object host = typeof(Srv).GetField("_host", Private)!.GetValue(server)!;
        host.GetType().GetField("StrategyDamage")!.SetValue(host, (Action<Ship, Model?, HitSource, byte, float, double>)(
            (victim, attacker, _, type, raw, removed) => { if (attacker is Ship a) hits.Add((victim.Id, a.Id, type, raw, removed)); }));

        string? coreAsked = null;
        var sessions = new List<ConnectionSession>();
        Pilot Join(string name, ulong id, short side)
        {
            var s = new ConnectionSession();
            sessions.Add(s);
            // The client loads the core the server names, from the same overlay.
            s.World.MissionCoreResolver = n =>
            {
                coreAsked = n;
                return StaticCore.Load(IgcReader.ParseFile(Path.Combine(overlay.Dir, Path.GetFileNameWithoutExtension(n) + ".igc")));
            };
            s.InstalledTerms = needs => Allegiance.Core.Content.InstalledContent.Answer(overlay.Dir, needs);   // MA-042
            s.Connect(server.BoundPort, name);
            s.SendLogonRequest(Request(name, id));
            Pump(server, () => { lock (s.Gate) return s.World.SideRoster is not null; }, name + " sees the sides");
            s.SendPositionReq(side);
            Pump(server, () => { lock (s.Gate) return s.World.MySideId == side && s.World.MyShipId is { } me
                && s.World.Ships.TryGetValue(me, out var e) && e.StationId != -1 && s.World.MissionCore is not null
                && s.World.DevelopmentTechsFor(side) is not null; }, name + " is docked");
            return new Pilot(s, side);
        }
        try
        {
            var hive = Join("p1158_hive", 98900000000011580ul, crystalSide);
            var other = Join("p1158_other", 98900000000011581ul, (short)(1 - crystalSide));
            Assert.Equal("PCrys001", Path.GetFileNameWithoutExtension(coreAsked));

            // ── the other race: not offered, and refused when asked for anyway ──
            var (offer, before) = Hangar(other);
            Assert.DoesNotContain(offer.Hulls, h => h.HullId == Fighter);
            Assert.DoesNotContain(offer.Parts, x => x.PartId == Lance);
            other.Session.SendBuyLoadout(Fighter, fLaunch: true, parts: [new(Lance, 1, 0, ExpandedPartData.FullyMounted)]);
            for (int i = 0; i < 100; i++) { server.TickSim(); Thread.Sleep(1); }
            var refused = ServerShip(server, other.ShipId);
            Assert.NotEqual(Fighter, refused.HullType.HullId);
            Assert.DoesNotContain(refused.Parts, x => x.PartId == Lance);

            // ── buy and launch ──
            short enemyHull = Hangar(other).Offer.Hulls.Where(h => h.MaxFixedWeapons > 0 && h.Price == 0
                && h.HasCapability(DataHullTypeIGC.HabmFighter)).MinBy(h => h.HullId).HullId;
            BuyAndLaunch(server, hive, Fighter);
            BuyAndLaunch(server, other, enemyHull);
            var attacker = ServerShip(server, hive.ShipId);
            var target = ServerShip(server, other.ShipId);
            Assert.Equal("cryfig01", attacker.HullType.ModelName);
            Assert.Equal([0, 1], attacker.Parts.Where(x => x.PartId == Lance).Select(x => (int)x.MountId).Order());

            // ── fire both Lances for a few minutes of game time ──
            // Clear space in the hive's home sector, so that both can dock from the sector they are in.
            var arena = attacker.Sector!;
            Vector3 a = new(0, 0, 9000), b = new(0, 0, 8850);
            var muzzles = new HashSet<int>();
            int seen = 0;
            for (int tick = 0; tick < 3600; tick++)
            {
                Hold(server, attacker, arena, a, b - a);
                Hold(server, target, arena, b, a - b);
                // Neither may die yet: this part counts shots.
                attacker.SetFraction(1); target.SetFraction(1);
                attacker.SetShieldFraction(1); target.SetShieldFraction(1);
                if (tick % 5 == 0)
                    foreach (var p in new[] { hive, other }) p.Session.CommandControls(ControlData.Neutral, ShipControlState.AllWeapons);
                server.TickSim();
                Thread.Sleep(1);
                lock (other.Session.Gate)
                    foreach (var shot in other.Session.World.TakeNewProjectiles().Where(s => s.ProjectileTypeId == Lance && s.LauncherId == attacker.Id))
                    {
                        seen++;
                        muzzles.Add(Math.Sign(shot.Position.X - a.X));
                    }
            }
            var lanceHits = hits.Where(h => h.Attacker == attacker.Id && h.Victim == target.Id).ToList();
            var returned = hits.Where(h => h.Attacker == target.Id && h.Victim == attacker.Id).ToList();
            output.WriteLine($"side {crystalSide} research {research}: {lanceHits.Count} Lance hits, {seen} Lance shots seen by the other client, {returned.Count} hits back from hull {enemyHull}; muzzle sides: {string.Join(',', muzzles.Order())}");
            Assert.All(lanceHits, h => Assert.Equal((3, 12.8f), (h.Type & 0xF, h.Raw)));
            Assert.InRange(lanceHits.Count, 300, 730);       // energy, not cadence, limits long fire
            Assert.Equal([-1, 1], muzzles.Order());          // both guns, seen by the other client
            Assert.NotEmpty(returned);
            Assert.Equal(0, server.SimPassStageFailures);
            Assert.True(float.IsFinite(attacker.Position.X) && attacker.Energy >= 0);

            // ── dock and come out again ──
            Dock(server, hive, "crystal fighter docks");
            BuyAndLaunch(server, hive, Fighter);

            // ── ejected by an ordinary kill, home in the borrowed pod, and back in a new fighter ──
            attacker = ServerShip(server, hive.ShipId);
            attacker.ReceiveDamage(1, attacker.HitPoints * 100, mission.LastUpdate, attacker.Position, Vector3.Zero, target);
            short pod = mission.Sides[crystalSide].Civilization.Lifepod;
            Pump(server, () => ServerShip(server, hive.ShipId).HullType.HullId == pod, "the pilot is in a pod");
            Pump(server, () => hive.Read(w => w.Ships[w.MyShipId!.Value].HasPendingEject || w.Ships[w.MyShipId!.Value].HullId == pod), "the client sees the ejection");
            Dock(server, hive, "pod docks at home");
            BuyAndLaunch(server, hive, Fighter);
            Assert.Equal(0, server.SimPassStageFailures);
        }
        finally { sessions.ForEach(s => s.Dispose()); }
    }
}
