using System.Collections.Concurrent;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Content;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Srv = Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

/// <summary>P1166 — zombie mode's infection meter: the hull-damage seam in Core, the rule, and the server
/// hooks around it. A stock gun, named in the test config, plays the Lance.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class P1166InfectionMeterTests
{
    internal static readonly Lazy<StaticCore> Core = new(() =>
        StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc"))));

    internal static DataPartTypeIGC Gun(StaticCore core) => core.PartTypes.Values.OrderBy(p => p.PartId).First(p =>
        p.Type is DataPartTypeIGC.Weapon w && core.ProjectileTypes.TryGetValue(w.ProjectileTypeId, out var r)
        && r is { Power: > 0, BlastPower: 0 });

    internal static DataHullTypeIGC Fighter(StaticCore core) => core.HullTypes.Values.OrderBy(h => h.HullId).First(h =>
        h.HasCapability(DataHullTypeIGC.HabmFighter) && !h.HasCapability(DataHullTypeIGC.HabmLifepod)
        && !h.HasCapability(DataHullTypeIGC.HabmMiner) && !h.HasCapability(DataHullTypeIGC.HabmBuilder)
        && h.DefenseType == 1 && h.HitPoints >= 200);

    private static DataPartTypeIGC ShieldPart(StaticCore core) => core.PartTypes.Values.First(p =>
        p.Type is DataPartTypeIGC.Shield { MaxStrength: > 0 });

    // ── the seam in Core ─────────────────────────────────────────────────────

    private sealed class Site : IIgcSite
    {
        public readonly List<(short Part, float Lost, Allegiance.Core.Sim.Model? Launcher)> Hull = [];
        public readonly List<string> Order = [];
        public void HullDamagedEvent(double now, Ship victim, Allegiance.Core.Sim.Model? launcher, short weaponPartId, float hullLost)
        { Hull.Add((weaponPartId, hullLost, launcher)); Order.Add("hull"); }
        public void KillShipEvent(double now, IShipIgc ship, IModelIgc? launcher, float amount, Vector3 p1, Vector3 p2) => Order.Add("kill");
    }

    private sealed class Field
    {
        public readonly Site Site = new();
        public readonly Sector Sector;
        public readonly Ship Attacker, Target;

        public Field(bool shielded = false)
        {
            Require.Artwork();
            var core = Core.Value;
            short civ = core.Civilizations.Keys.Min();
            var cluster = MissionMap.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "XXV_simple.igc"))).Clusters[0];
            var mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []),
                [new SideSpec(0, "Alpha", civ), new SideSpec(1, "Bravo", civ)], Site);
            mission.Stage = MissionStage.Started;
            Sector = mission.Sectors[0];
            Attacker = new Ship(101, Fighter(core), new Vector3(0f, 3000f, 0f), Vector3.Zero, Orientation.Identity) { SideId = 0 };
            Target = new Ship(102, Fighter(core), Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = 1 };
            mission.PlaceShip(Attacker, Sector);
            mission.PlaceShip(Target, Sector);
            if (shielded) Assert.NotNull(Target.MountPart(ShieldPart(core), 1, 0, 255));
        }

        /// <summary>A real round of <paramref name="part"/> flies into the target.</summary>
        public void Shoot(short part, float power, float blast = 0f)
        {
            var type = Core.Value.ProjectileTypes[((DataPartTypeIGC.Weapon)Gun(Core.Value).Type).ProjectileTypeId]
                with { Power = power, BlastPower = blast, BlastRadius = blast > 0 ? 100f : 0f, Lifespan = 5f };
            Sector.Add(new Projectile(103, Sector, type, new Vector3(0f, 0f, -(0.5f * Target.HullType.Length + 6f)),
                new Vector3(0f, 0f, 100f), new Vector3(0f, 0f, 1f), Sector.LastUpdate, Attacker) { SourcePartId = part });
            for (int i = 0; i < 10; i++) Sector.Update(Sector.LastUpdate + 0.05);
        }
    }

    [SkippableFact]
    public void Gun_round_reports_its_part_and_the_hull_share_it_removed()
    {
        var f = new Field();
        f.Shoot(77, 20f);
        var hit = Assert.Single(f.Site.Hull);
        Assert.Equal((short)77, hit.Part);
        Assert.Same(f.Attacker, hit.Launcher);
        Assert.InRange(hit.Lost, 0.001f, 0.9f);
        Assert.Equal(1f - f.Target.Fraction, hit.Lost, 5);
    }

    [SkippableFact]
    public void Blocked_damage_never_reaches_the_seam_and_overflow_reports_only_the_leak()
    {
        var f = new Field(shielded: true);
        f.Shoot(77, ((DataPartTypeIGC.Shield)ShieldPart(Core.Value).Type).MaxStrength * 0.25f);
        Assert.True(f.Target.ShieldFraction < 1f);
        Assert.Equal(1f, f.Target.Fraction);
        Assert.Empty(f.Site.Hull);

        f.Target.SetFraction(1f);
        float strength = ((DataPartTypeIGC.Shield)ShieldPart(Core.Value).Type).MaxStrength;
        var bare = new Field();
        float power = 0;
        for (int i = 1; i <= 40 && f.Site.Hull.Count == 0; i++) f.Shoot(77, power = strength * 0.25f * i);
        bare.Shoot(77, power);
        float leak = Assert.Single(f.Site.Hull).Lost;
        Assert.Equal(1f - f.Target.Fraction, leak, 5);
        Assert.InRange(leak, 0.0001f, bare.Site.Hull[0].Lost - 0.0001f);
    }

    [SkippableFact]
    public void Killing_hit_is_reported_before_the_death_and_only_for_the_hull_that_was_left()
    {
        var f = new Field();
        f.Target.SetFraction(0.1f);
        f.Shoot(77, 1e6f);
        Assert.Equal(["hull", "kill"], f.Site.Order);
        Assert.Equal(0.1f, f.Site.Hull[0].Lost, 5);
    }

    [SkippableFact]
    public void Only_guns_carry_a_part_id()
    {
        var f = new Field();
        f.Shoot(77, 5f, blast: 5f);
        Assert.Equal(2, f.Site.Hull.Count);                       // the hit and its own blast
        Assert.All(f.Site.Hull, h => Assert.Equal((short)77, h.Part));

        f.Site.Hull.Clear();
        double now = f.Sector.LastUpdate;
        foreach (var kind in new[] { HitKind.Missile, HitKind.Mine, HitKind.Collision })
        {
            f.Target.PendingHit = new(kind, null, 1, now, 77);
            f.Target.ReceiveDamage(1, 5f, now, default, default, f.Attacker);
        }
        f.Target.PendingHit = new(HitKind.Blast, null, 1, now, 77, HitKind.Missile);
        f.Target.ReceiveDamage(1, 5f, now, default, default, f.Attacker);
        f.Target.ReceiveDamage(1, 5f, now, default, default, null);
        Assert.Equal(5, f.Site.Hull.Count);
        Assert.All(f.Site.Hull, h => Assert.Equal((short)-1, h.Part));
    }

    // ── the rule ─────────────────────────────────────────────────────────────

    private static (InfectionMeter Meter, Ship Victim, Ship Hive) Meter(ZombieModeConfig? rules = null)
    {
        var f = new Field();
        return (new InfectionMeter(rules ?? new()), f.Target, f.Attacker);
    }

    [SkippableFact]
    public void Below_half_full_it_waits_three_seconds_then_fades_at_a_full_meter_a_minute()
    {
        var (meter, victim, hive) = Meter();
        meter.Hit(10, victim, hive, 1, 0.20);                     // level 0.4
        Assert.Equal(0.4, meter.Of(victim, 13).Level, 6);
        Assert.False(meter.Of(victim, 13).Holding);
        Assert.Equal(0.3, meter.Of(victim, 19).Level, 6);         // 6 s of fading = a tenth
        meter.Hit(19, victim, hive, 1, 0.05);                     // 0.3 + 0.1, and a new three-second wait
        Assert.Equal(0.4, meter.Of(victim, 22).Level, 6);
        meter.Sweep(46);
        Assert.Equal(0, meter.Of(victim, 46).Level);
        Assert.Equal(0, meter.Count);
        Assert.Empty(meter.TakeFilled());
    }

    [SkippableFact]
    public void At_half_full_or_more_it_holds_for_good()
    {
        var (meter, victim, hive) = Meter();
        for (int i = 0; i < 5; i++) meter.Hit(i, victim, hive, 1, 0.05f);
        meter.Sweep(10_000);
        Assert.True(meter.Of(victim, 10_000) is { Holding: true, Level: > 0.49 and < 0.51 });
    }

    [SkippableFact]
    public void Full_is_handed_out_once_even_with_two_attackers_and_more_hits()
    {
        var (meter, victim, hive) = Meter();
        for (int i = 0; i < 10; i++) meter.Hit(5 + i, victim, hive, 1, 0.05f);   // ten times 5 % is half the hull
        meter.Hit(14, victim, hive, 1, 0.2);
        var full = Assert.Single(meter.TakeFilled());
        Assert.Same(victim, full.Victim);
        Assert.Equal((9.0, 14.0, (short)0), (full.Seconds, full.Time, full.HiveSideId));
        meter.Hit(15, victim, hive, 1, 0.2);
        Assert.Empty(meter.TakeFilled());
        Assert.Equal(1, meter.Of(victim, 999).Level);
    }

    [SkippableFact]
    public void Another_hull_or_side_starts_clean_and_drops_an_untaken_full()
    {
        var (meter, victim, hive) = Meter();
        meter.Hit(1, victim, hive, 1, 0.5);
        victim.ChangeHull(Core.Value.HullTypes.Values.First(h => h.HullId != victim.HullType.HullId));
        Assert.Equal(0, meter.Of(victim, 1).Level);
        InfectionEnd? why = null;
        meter.Sweep(1, (_, end, _) => why = end);
        Assert.Equal(InfectionEnd.ShipChanged, why);
        Assert.Empty(meter.TakeFilled());

        meter.Hit(2, victim, hive, 1, 0.2);
        victim.SideId = 0;
        Assert.Equal(0, meter.Of(victim, 2).Level);
    }

    // ── settings ─────────────────────────────────────────────────────────────

    [Fact]
    public void Config_is_off_by_default_and_reads_from_json()
    {
        Assert.False(new GameConfig().ZombieEnabled);
        Assert.True(new GameConfig().DefectionsAllowed);
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                {"games":[{"name":"plain"},{"name":"off","zombieMode":{}},
                  {"name":"on","allowDefections":true,"zombieMode":{"enabled":true,"infectingPartIds":[7],"immuneClasses":["lifepod"]}}]}
                """);
            var games = ServerConfigLoader.Load(path, []).Games;
            Assert.Null(games[0].ZombieMode);
            Assert.False(games[1].ZombieEnabled);
            Assert.Equal([1010], games[1].ZombieMode!.InfectingPartIds);
            Assert.True(games[2].ZombieEnabled);
            Assert.False(games[2].DefectionsAllowed);
            Assert.Equal([7], games[2].ZombieMode!.InfectingPartIds);
            Assert.Equal(0.5, games[2].ZombieMode!.FullAtHullShare);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Bad_settings_are_refused()
    {
        new ZombieModeConfig { Enabled = true }.Validate();
        ZombieModeConfig[] bad =
        [
            new() { Enabled = true, InfectingPartIds = [] }, new() { InfectingPartIds = [-1] },
            new() { FullAtHullShare = 0 }, new() { FullAtHullShare = 1.1 }, new() { HoldAtLevel = double.NaN },
            new() { FadeSeconds = 0 }, new() { FadeDelaySeconds = -1 }, new() { ImmuneClasses = ["capitol"] },
        ];
        Assert.All(bad, b => Assert.Throws<InvalidDataException>(b.Validate));
    }

    [SkippableFact]
    public void Immune_classes()
    {
        Require.Artwork();
        var rules = new ZombieModeConfig();
        Ship Of(DataHullTypeIGC hull, byte pilot = Ship.PilotTypePlayer) => new(1, hull, default, default, Orientation.Identity) { PilotType = pilot };
        var hulls = Core.Value.HullTypes.Values;
        bool Immune(short capability) => rules.IsImmune(Of(hulls.First(h => h.HasCapability(capability))));
        Assert.True(Immune(DataHullTypeIGC.HabmLifepod));
        Assert.True(Immune(DataHullTypeIGC.HabmMiner));
        Assert.True(Immune(DataHullTypeIGC.HabmBuilder));
        Assert.True(Immune(DataHullTypeIGC.HabmCarrier));
        Assert.All(hulls.Where(h => h.DefenseType is 3 or 4), h => Assert.True(rules.IsImmune(Of(h)), h.Name));   // heavy, super heavy

        var fighter = Of(Fighter(Core.Value));
        Assert.False(rules.IsImmune(fighter));
        Assert.True(rules.IsImmune(Of(fighter.HullType, Ship.PilotTypeLayer)));
        fighter.ParentShip = Of(fighter.HullType);
        Assert.True(rules.IsImmune(fighter));
        Assert.False(new ZombieModeConfig { ImmuneClasses = ["capital"] }.IsImmune(fighter));
    }

    // ── the server ───────────────────────────────────────────────────────────

    internal sealed class World : IDisposable
    {
        public readonly Srv Server = new() { SpawnInitialMinersAtBoot = false, SimulationRandom = new Random(1166) };
        public readonly List<(uint Conn, string Hex)> Wire = [];
        public readonly List<InfectionFull> Full = [];
        public readonly ServerConfig Config;
        public readonly short Lance;
        private readonly ConcurrentQueue<(int Conn, byte[] Message)> _out = new();

        public World(ZombieModeConfig? zombie, bool friendlyFire = false, Action<ServerConfig>? configure = null)
        {
            Require.Artwork();
            Lance = Gun(Core.Value).PartId;
            if (zombie is not null) zombie.InfectingPartIds = [Lance];
            Config = new ServerConfig
            {
                ArtPath = TestArtRoot.Value, StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
                Broadcast = new() { MinUpdateHz = 2, ShipUpdateModel = "native", ParallelBuild = false },
                Games = [new GameConfig { Name = "P1166", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3],
                    SideNames = ["Alpha", "Bravo"], AutoStart = false,
                    MaxTeamImbalance = 0x7fff, AllowFriendlyFire = friendlyFire, ZombieMode = zombie }],
            };
            configure?.Invoke(Config);
            Server.TestUpdateCadenceClock = () => Server.SimNow;      // else the send cadence follows the wall clock
            Server.Boot(Config);
            Server.InfectionFilled += Full.Add;
            Server._testSendCapture = (c, p) =>
            {
                lock (Wire) Wire.Add(((uint)c.Value, Convert.ToHexString(p)));
                foreach (var m in FedPacket.Unpack(p)) _out.Enqueue(((int)c.Value, m));
            };
        }

        private IReadOnlyList<ContentPack> NeededContent => (IReadOnlyList<ContentPack>)typeof(Srv).GetField("_neededContent",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(Server)!;

        public static ZombieModeConfig On => new() { Enabled = true };
        public Mission Mission => Server.Missions[0];

        public void Send(int conn, IFedMessage m) => Server.TestProcessDatagram(new ConnectionId((uint)conn), FedPacket.Pack([m.Encode()]));
        public List<byte[]> SentTo(int conn, ushort fmid) =>
            [.. _out.Where(o => o.Conn == conn && FedMessageHeader.Read(o.Message).Fmid == fmid).Select(o => o.Message)];

        public Ship Seat(int conn, string name, short side)
        {
            Send(conn, new LogonRequest
            {
                CharacterName = name, ZoneTicket = null, CDKey = "", MissionPassword = "", FedsrvVer = LogonRequest.MsgVer,
                Time = 1u, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16],
                SteamAuthTicketLength = 0, SteamID = 1ul, DrmHash = "p1166",
                // MA-042: a zombie server asks for its rules; saying them at once keeps every other packet comparable.
                Terms = Config.Games[0].ZombieEnabled || NeededContent.Count > 0
                    ? new GameTerms { Rulesets = KnownRulesets.All, Content = NeededContent } : null,
            });
            var ack = LogonAck.Decode(SentTo(conn, LogonAck.Fmid)[^1]);
            Assert.True(ack.FValidated, ack.CharNameOrFailureReason);
            Send(conn, new PositionReq { SideId = side });
            for (int i = 0; i < 400 && Server.Ships.All(s => s.Ship.Id != ack.ShipID); i++) Tick();
            return Server.Ships.First(s => s.Ship.Id == ack.ShipID).Ship;
        }

        /// <summary>Two hive pilots on side 1 and a human on side 0, all flying fighters, in a started match.</summary>
        public (Ship Human, Ship Hive, Ship Hive2) Fight()
        {
            var human = Seat(1, "HUMAN", 0);
            var hive = Seat(2, "HIVE", 1);
            var hive2 = Seat(3, "HIVEB", 1);
            Mission.Stage = MissionStage.Started;
            var sector = human.Sector!;
            int n = 0;
            foreach (var ship in new[] { human, hive, hive2 }) Launch(ship, sector, new Vector3(4000 + 600 * n++, 3000, 3000));
            Tick();
            return (human, hive, hive2);
        }

        public void Launch(Ship ship, Sector sector, Vector3 at)
        {
            ship.ChangeHull(Fighter(Mission.Core));
            ship.SetFraction(1f);
            ship.StationId = null;
            if (ship.Sector != sector) Mission.PlaceShip(ship, sector);
            ship.Position = at;
            ship.Velocity = Vector3.Zero;
        }

        /// <summary>One hit of the given gun that takes <paramref name="share"/> of the full hull.</summary>
        public void Hit(Ship victim, Ship attacker, float share, short? part = null)
        {
            float before = victim.Fraction;
            float probe = Mission.Core.Constants.DamageConstants[1][victim.HullType.DefenseType];
            victim.PendingHit = new(HitKind.Gun, null, 1, Server.SimNow, part ?? Lance);
            victim.ReceiveDamage(1, share * victim.EffectiveMaxHitPoints() / probe / attacker.ExperienceMultiplier,
                Server.SimNow, victim.Position, attacker.Position, attacker);
            if (!victim.HullType.HasCapability(DataHullTypeIGC.HabmLifepod) && before > share && victim.Parts.Count == 0)
                Assert.Equal(before - share, victim.Fraction, 3);
        }

        public double Level(Ship ship) => Server.InfectionOf(ship).Level;
        public void Tick(int n = 1)
        {
            for (int i = 0; i < n; i++) { Server.TickSim(); Server.FlushBroadcastSnapshots(); }   // publishing runs on a worker
        }
        public void Dispose() => Server.Dispose();
    }

    [SkippableFact]
    public void Two_attackers_in_one_tick_fill_it_and_it_is_announced_once_after_the_tick()
    {
        using var w = new World(World.On);
        var (human, hive, hive2) = w.Fight();
        w.Hit(human, hive, 0.2f);
        w.Hit(human, hive2, 0.2f);
        Assert.Equal(0.8, w.Level(human), 3);
        w.Hit(human, hive2, 0.2f);
        w.Hit(human, hive, 0.2f);
        Assert.Empty(w.Full);                                     // never from inside the hit loop
        w.Tick(5);
        var full = Assert.Single(w.Full);
        Assert.Same(human, full.Victim);
        Assert.Same(hive2, full.Attacker);
        Assert.Equal((short)1, full.HiveSideId);
        Assert.Equal(0, w.Level(human));                          // the ship is gone (P1168)
        Assert.Equal((short)1, human.SideId);
    }

    [SkippableFact]
    public void Other_guns_shields_immune_ships_and_friendly_fire_do_not_infect()
    {
        using var w = new World(World.On, friendlyFire: true);
        var (human, hive, hive2) = w.Fight();
        w.Hit(human, hive, 0.3f, part: (short)(w.Lance + 1));
        Assert.Equal(0, w.Level(human));
        w.Hit(hive2, hive, 0.3f);
        Assert.Equal(0, w.Level(hive2));

        Assert.NotNull(human.MountPart(ShieldPart(w.Mission.Core), 1, 0, 255));
        w.Hit(human, hive, 0.01f);
        Assert.Equal(0, w.Level(human));

        human.ChangeHull(w.Mission.Core.HullTypes[w.Mission.Sides[0].Civilization.Lifepod]);
        human.PendingHit = new(HitKind.Gun, null, 1, w.Server.SimNow, w.Lance);
        human.ReceiveDamage(1, 0.01f, w.Server.SimNow, default, default, hive);
        Assert.Equal(0, w.Level(human));
    }

    [SkippableFact]
    public void Real_rounds_through_the_mission_tick_fill_the_meter()
    {
        using var w = new World(World.On);
        var (human, hive, _) = w.Fight();
        var type = w.Mission.Core.ProjectileTypes[((DataPartTypeIGC.Weapon)Gun(w.Mission.Core).Type).ProjectileTypeId]
            with { Power = 20f, Lifespan = 5f };
        float left = 1f;
        for (short i = 0; i < 40 && w.Full.Count == 0; i++)
        {
            left = human.Fraction;
            var sector = human.Sector!;
            sector.Add(new Projectile((short)(20000 + i), sector, type,
                human.Position - new Vector3(0, 0, 0.5f * human.HullType.Length + 6f), human.Velocity + new Vector3(0, 0, 100f),
                new Vector3(0, 0, 1f), sector.LastUpdate, hive) { SourcePartId = w.Lance });
            w.Tick(4);
        }
        Assert.Single(w.Full);
        Assert.InRange(left, 0.5f, 0.7f);                         // before the round that filled it
    }

    [SkippableFact]
    public void Docking_at_a_friendly_station_clears_it_even_in_the_tick_it_filled()
    {
        using var w = new World(World.On);
        var (human, hive, _) = w.Fight();
        w.Hit(human, hive, 0.4f);
        w.Tick(200);                                              // ten seconds: 80 % full holds
        Assert.Equal(0.8, w.Level(human), 3);
        w.Hit(human, hive, 0.2f);
        var home = w.Mission.Sectors.SelectMany(s => s.Stations).First(s => s.SideId == 0);
        Assert.True(w.Mission.Site.DockWithStationEvent(human, new DockStation(home)));
        Assert.Equal(home.StationId, human.StationId);
        Assert.Equal(0, w.Level(human));
        w.Tick(3);
        Assert.Empty(w.Full);
    }

    [SkippableFact]
    public void A_kill_before_full_and_a_kill_in_the_filling_tick_both_end_as_ordinary_kills()
    {
        using var w = new World(World.On);
        var (human, hive, hive2) = w.Fight();
        var sector = human.Sector!;
        w.Hit(human, hive, 0.2f);
        w.Hit(human, hive, 5f, part: (short)(w.Lance + 1));
        Assert.True(human.HullType.HasCapability(DataHullTypeIGC.HabmLifepod));   // the native eject
        Assert.Equal(0, w.Level(human));

        w.Launch(human, sector, new Vector3(4000, 3000, 3000));
        Assert.Equal(0, w.Level(human));                          // same hull type as before, still clean
        w.Hit(human, hive, 0.6f);
        Assert.Equal(1, w.Level(human));
        w.Hit(human, hive2, 5f, part: (short)(w.Lance + 1));
        w.Tick(3);
        Assert.Empty(w.Full);
    }

    [SkippableFact]
    public void The_match_ending_forgets_everybody_and_nothing_counts_before_the_start()
    {
        using var w = new World(World.On);
        var (human, hive, _) = w.Fight();
        w.Mission.Stage = MissionStage.NotStarted;
        w.Hit(human, hive, 0.3f);
        Assert.Equal(0, w.Level(human));
        w.Mission.Stage = MissionStage.Started;
        w.Hit(human, hive, 0.6f);
        var old = w.Mission;
        typeof(Srv).GetMethod("DeclareGameOver", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(w.Server, [old, (short)1, "test"]);
        Assert.Equal(MissionStage.Over, old.Stage);
        w.Tick(3);
        Assert.Empty(w.Full);
        Assert.Equal(0, w.Level(human));
    }

    [SkippableTheory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Zombie_games_refuse_a_change_of_side_whatever_allowDefections_says(bool zombie, bool moves)
    {
        using var w = new World(new ZombieModeConfig { Enabled = zombie });
        Assert.True(w.Config.Games[0].AllowDefections);
        w.Seat(4, "MATE", 0);                                     // or the quit would empty the side
        var (human, _, _) = w.Fight();
        w.Mission.Sides[1].AutoAccept = true;
        w.Send(1, new QuitSide { ShipId = human.Id, Reason = QuitSideReason.Quit });
        w.Send(1, new PositionReq { SideId = 1 });
        Assert.Equal(moves, human.SideId == 1);
        Assert.Equal(!moves, w.SentTo(1, DelPositionReq.Fmid).Any(m => DelPositionReq.Decode(m).Reason == DelPositionReqReason.NoDefections));
    }

    /// <summary>The same seeded fight with the settings absent, off and on: every packet to every peer is equal.
    /// On is compared too, below a full meter: only a full one changes the game (P1168). On may add P1170's message
    /// to the infected pilot, and nothing else.</summary>
    [SkippableFact]
    public void Packets_are_identical_with_the_flag_absent_off_and_on_below_full()
    {
        string[] Run(ZombieModeConfig? zombie)
        {
            using var w = new World(zombie);
            var (human, hive, hive2) = w.Fight();
            for (int i = 0; i < 4; i++) { w.Hit(human, i % 2 == 0 ? hive : hive2, 0.1f); w.Tick(10); }
            Assert.Equal(zombie?.Enabled == true, w.Level(human) > 0.7);
            w.Hit(human, hive, 5f);                               // kills and fills at once: an ordinary kill
            w.Tick(20);
            Assert.Empty(w.Full);
            bool Gauge((uint Conn, string Hex) p) => FedPacket.Unpack(Convert.FromHexString(p.Hex)).All(m => FedMessageHeader.Read(m).Fmid == InfectionUpdate.Fmid);
            Assert.All(w.Wire.Where(Gauge), p => Assert.Equal((true, 1u), (zombie?.Enabled == true, p.Conn)));
            return [.. w.Wire.Where(p => !Gauge(p)).OrderBy(p => p.Conn).Select(p => $"{p.Conn}:{p.Hex}")];   // stable: each peer's own stream, in order
        }
        var absent = Run(null);
        Assert.True(absent.Length > 100, $"only {absent.Length} packets");
        Assert.Equal(absent, Run(null));                          // the comparison itself is repeatable
        Assert.Equal(absent, Run(new ZombieModeConfig()));
        Assert.Equal(absent, Run(World.On));
    }

    // ── the prototype core ───────────────────────────────────────────────────

    /// <summary>The real Lance from the prototype core, fired by a real weapon. Private data: set
    /// <c>ALLEGIANCE_CRYSTAL_CORE</c> to the core file; skipped without it.</summary>
    [SkippableFact]
    public void Crystal_lance_fills_the_meter_before_it_kills()
    {
        Require.Artwork();
        string? path = Environment.GetEnvironmentVariable("ALLEGIANCE_CRYSTAL_CORE");
        Skip.If(string.IsNullOrEmpty(path) || !File.Exists(path), "ALLEGIANCE_CRYSTAL_CORE is not set");
        var core = StaticCore.Load(IgcReader.ParseFile(path!));
        var lance = core.PartTypes[1010];
        var round = core.ProjectileTypes[((DataPartTypeIGC.Weapon)lance.Type).ProjectileTypeId];
        Assert.True(round.Power > 0);
        var site = new Site();
        var cluster = MissionMap.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "XXV_simple.igc"))).Clusters[0];
        var mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []),
            [new SideSpec(0, "Humans", core.Civilizations.Keys.Min()), new SideSpec(1, "Hive", 150)], site);
        mission.Stage = MissionStage.Started;
        var sector = mission.Sectors[0];
        var victim = new Ship(101, Fighter(core), new Vector3(3000, 3000, 3000), Vector3.Zero, Orientation.Identity) { SideId = 0 };
        var hive = new Ship(102, Fighter(core), default, Vector3.Zero, Orientation.Identity) { SideId = 1 };
        hive.Position = victim.Position - hive.Orientation.GetForward() * 120f;
        mission.PlaceShip(victim, sector);
        mission.PlaceShip(hive, sector);
        Assert.NotNull(hive.MountPart(lance, 0, 0, 255));
        hive.StateM |= ShipControlState.AllWeapons;
        var meter = new InfectionMeter(new ZombieModeConfig());
        double level = 0;
        for (int i = 0; i < 600 && level < 1; i++)
        {
            hive.Energy = hive.EffectiveMaxEnergy();
            int seen = site.Hull.Count;
            sector.Update(sector.LastUpdate + 0.05);
            foreach (var hit in site.Hull.Skip(seen))
            {
                Assert.Equal((short)1010, hit.Part);
                meter.Hit(sector.LastUpdate, victim, hive, hit.Part, hit.Lost);
            }
            level = meter.Of(victim, sector.LastUpdate).Level;
        }
        Assert.Equal(1, level);
        Assert.DoesNotContain("kill", site.Order);
        Assert.Single(meter.TakeFilled());
    }
}
