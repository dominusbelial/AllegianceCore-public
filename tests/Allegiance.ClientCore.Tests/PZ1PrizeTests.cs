using System.Collections.Concurrent;
using System.Text.Json;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using static Allegiance.Core.TreasureMountPicker;

namespace Allegiance.ClientCore.Tests;

/// <summary>PZ1 — what a prize is worth to a ship, who takes it, and the switch.</summary>
public sealed class PZ1PrizeTests
{
    internal static StaticCore Core => Catalog.RepresentativeCore();
    internal static DataPartTypeIGC Part(string name) => Core.PartTypes.Values.First(p => p.Name == name);
    internal static DataPartTypeIGC AmmoPack => Core.PartTypes.Values.First(p => p.Type is DataPartTypeIGC.Pack { PackType: 0 });
    internal static DataPartTypeIGC FuelPack => Core.PartTypes.Values.First(p => p.Type is DataPartTypeIGC.Pack { PackType: 1 });
    /// <summary>A fighter with two fixed mounts or more, energy and ammunition.</summary>
    internal static DataHullTypeIGC Fighter => Core.HullTypes.Values.First(h => h.Name == "Enh Fighter");
    internal static DataPartTypeIGC Gun(bool ammo, bool best = false)
    {
        var fit = Core.PartTypes.Values.Where(p => p.Type is DataPartTypeIGC.Weapon w && w.CAmmoPerShot > 0 == ammo && Fighter.CanMountPart(p, 0)
            && PrizePolicy.Score(Core, Fighter, p) > 0).OrderBy(p => PrizePolicy.Score(Core, Fighter, p)).ToArray();
        return best ? fit[^1] : fit[0];
    }
    internal static ExpandedPartData At(DataPartTypeIGC part, int mount, short amount = 1) => new(part.PartId, amount, unchecked((byte)mount), ExpandedPartData.FullyMounted);
    private static DataPartTypeIGC Missiles => Core.Launchers.Keys.Select(id => Core.TryBuildExpendableLauncher(id, out var l) ? l : default).First(l => l.Type is DataPartTypeIGC.MissileLauncher);
    private static int[] Fixed => [.. Enumerable.Range(0, Fighter.Hardpoints.Length).Where(m => Fighter.Hardpoints[m].Fixed && Fighter.CanMountPart(Gun(true), m))];
    internal static ExpandedPartData[] Armed(bool ammo) => [.. Fixed.Select(m => At(Gun(ammo), m))];
    private static PrizePolicy.Pilot Pilot(ExpandedPartData[] mounted, ExpandedPartData[]? cargo = null, float ammo = 1, float fuel = 1) =>
        new(Fighter, mounted, cargo ?? [], Ammo: ammo, Fuel: fuel);

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Energy_weapons_do_not_want_ammunition()
    {
        Require.Artwork();
        var energy = Pilot(Armed(ammo: false), ammo: 0);
        Assert.False(PrizePolicy.UsesAmmo(Core, energy));
        Assert.False(PrizePolicy.NeedsAmmo(Core, energy));
        Assert.False(PrizePolicy.GunsEmpty(Core, energy));
        Assert.False(PrizePolicy.Wants(Core, energy, TreasureCode.Part, AmmoPack.PartId, 500));
        Assert.False(PrizePolicy.Wants(Core, energy, TreasureCode.Powerup, (int)PowerupCode.Ammo, 0));
        Assert.Equal(MountNA, PrizePolicy.Place(Core, energy, AmmoPack, 500));
        var rounds = Pilot(Armed(ammo: true), ammo: 0);
        Assert.True(PrizePolicy.NeedsAmmo(Core, rounds));
        Assert.True(PrizePolicy.Wants(Core, rounds, TreasureCode.Part, AmmoPack.PartId, 500));
        Assert.True(PrizePolicy.Refills(Core, rounds, TreasureCode.Part, AmmoPack.PartId, ammo: true, fuel: false));
        Assert.False(PrizePolicy.Refills(Core, rounds, TreasureCode.Part, FuelPack.PartId, ammo: true, fuel: false));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Guns_are_empty_only_when_every_gun_needs_rounds_and_no_missile_is_left()
    {
        Require.Artwork();
        Assert.True(PrizePolicy.GunsEmpty(Core, Pilot(Armed(ammo: true), ammo: 0)));
        Assert.False(PrizePolicy.GunsEmpty(Core, Pilot(Armed(ammo: true), ammo: 0.5f)));
        Assert.False(PrizePolicy.GunsEmpty(Core, Pilot([], ammo: 0)));
        Assert.False(PrizePolicy.GunsEmpty(Core, Pilot([At(Gun(true), 0), At(Gun(false), 1)], ammo: 0)));
        Assert.False(PrizePolicy.GunsEmpty(Core, Pilot([.. Armed(ammo: true), At(Missiles, 0, 4)], ammo: 0)));
        Assert.True(PrizePolicy.GunsEmpty(Core, Pilot([.. Armed(ammo: true), At(Missiles, 0, 0)], ammo: 0)));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Fuel_is_for_ships_with_a_booster()
    {
        Require.Artwork();
        var booster = Part("Booster 2");
        Assert.False(PrizePolicy.NeedsFuel(Core, Pilot(Armed(false), fuel: 0)));
        Assert.Equal(MountNA, PrizePolicy.Place(Core, Pilot(Armed(false), fuel: 0), FuelPack, 100));
        Assert.True(PrizePolicy.NeedsFuel(Core, Pilot([.. Armed(false), At(booster, 0)], fuel: 0)));
        Assert.False(PrizePolicy.NeedsFuel(Core, Pilot([.. Armed(false), At(booster, 0)], [At(FuelPack, -1, 100)], fuel: 0)));   // it has a pack
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_useful_part_goes_to_an_empty_mount_and_a_better_one_to_the_hold_and_from_there_to_the_mount()
    {
        Require.Artwork();
        var (weak, strong) = (Gun(ammo: true), Gun(ammo: true, best: true));
        Assert.True(PrizePolicy.Score(Core, Fighter, strong) > PrizePolicy.Score(Core, Fighter, weak) * PrizePolicy.Better);
        Assert.Equal(0, PrizePolicy.Place(Core, Pilot([]), weak));
        Assert.True(PrizePolicy.Wants(Core, Pilot([]), TreasureCode.Part, weak.PartId, 0));   // a gun from a wreck comes with amount 0

        var full = Pilot(Armed(ammo: true));
        Assert.Equal(-1, PrizePolicy.Place(Core, full, strong));
        Assert.True(PrizePolicy.Wants(Core, full, TreasureCode.Part, strong.PartId, 0));
        Assert.False(PrizePolicy.Wants(Core, full, TreasureCode.Part, weak.PartId, 0));   // no better than what it has: no detour
        var swap = PrizePolicy.Swap(Core, Pilot(Armed(ammo: true), [At(strong, -1)]));
        Assert.Equal((EquipmentType.Weapon, (sbyte)-1, (sbyte)0), swap);
        Assert.Null(PrizePolicy.Swap(Core, Pilot(Armed(ammo: true), [At(weak, -1)])));
        Assert.Null(PrizePolicy.Swap(Core, Pilot([.. Fixed.Select(m => At(strong, m))], [At(weak, -1)])));   // never back again
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_last_place_in_the_hold_is_for_a_pack_and_a_full_hold_declines()
    {
        Require.Artwork();
        var strong = Gun(ammo: true, best: true);
        ExpandedPartData[] four = [.. Enumerable.Range(1, 4).Select(i => At(Part("Sm Shield 2"), -i))];
        Assert.Equal(MountNA, PrizePolicy.Place(Core, Pilot(Armed(ammo: true), four), strong));
        Assert.Equal(-5, PrizePolicy.Place(Core, Pilot(Armed(ammo: true), four), AmmoPack, 300));
        Assert.Equal(-5, PrizePolicy.Place(Core, Pilot(Armed(ammo: false), four), Gun(ammo: false, best: true)));   // no pack to keep it for
        Assert.Equal(MountNA, PrizePolicy.Place(Core, Pilot(Armed(ammo: true), [.. four, At(AmmoPack, -5, 10)]), AmmoPack, 300));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_refused_mount_is_never_chosen()
    {
        Require.Artwork();
        // Every hull a pilot can buy, every part a wreck can leave, empty, armed and loaded: what is answered is what the server takes
        // (Server.HandleTreasureAck: CanMountPart, and the place empty or the same part).
        var parts = Core.PartTypes.Values.Concat(Core.Launchers.Keys.Select(id => Core.TryBuildExpendableLauncher(id, out var l) ? l : default).Where(l => l.Type is not null)).ToArray();
        int answers = 0;
        foreach (var hull in Core.HullTypes.Values.Where(h => h.GroupId >= 0 && h.HasCapability(DataHullTypeIGC.HabmRescue)))
        {
            var mounted = new List<ExpandedPartData>();
            var cargo = new List<ExpandedPartData>();
            for (int round = 0; round < 3; round++)
                foreach (var part in parts)
                {
                    sbyte mount = PrizePolicy.Place(Core, new(hull, mounted, cargo), part, 1);
                    if (mount == MountNA) continue;
                    answers++;
                    Assert.True(hull.CanMountPart(part, mount), $"{hull.Name}: {part.Name} at {mount}");
                    var home = mount < 0 ? cargo : mounted;
                    int there = home.FindIndex(p => unchecked((sbyte)p.MountId) == mount && (mount < 0 || (Core.PartTypes.TryGetValue(p.PartId, out var t) || Core.TryBuildExpendableLauncher(p.PartId, out t)) && t.EquipmentType == part.EquipmentType));
                    if (there >= 0) Assert.Equal(part.PartId, home[there].PartId);
                    else home.Add(At(part, mount));
                }
        }
        Assert.True(answers > 100);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_powerup_is_taken_when_it_fills_something_and_a_flag_is_no_prize()
    {
        Require.Artwork();
        var full = Pilot(Armed(ammo: true));
        Assert.False(PrizePolicy.Wants(Core, full, TreasureCode.Powerup, 0x1F, 0));
        Assert.True(PrizePolicy.Wants(Core, full with { HullLeft = 0.5f }, TreasureCode.Powerup, 0x1F, 0));
        Assert.True(PrizePolicy.Wants(Core, full with { Ammo = 0.5f }, TreasureCode.Powerup, 0x1F, 0));
        Assert.True(PrizePolicy.Wants(Core, full, TreasureCode.Cash, 500, 500));
        Assert.False(PrizePolicy.Wants(Core, full, TreasureCode.Flag, 1, 0));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void An_opened_pack_never_asks_for_more_than_is_in_it()
    {
        Require.Artwork();
        var guns = Armed(ammo: true);   // the hull holds 600 rounds
        Assert.Null(PrizePolicy.Reload(Core, Pilot(guns, ammo: 0), fuel: false));
        Assert.Equal(new ReloadData(-1, -1), PrizePolicy.Reload(Core, Pilot(guns, [At(AmmoPack, -1, 100)], ammo: 0), fuel: false));
        Assert.Equal(new ReloadData(-1, -1), PrizePolicy.Reload(Core, Pilot(guns, [At(AmmoPack, -1, Fighter.MaxAmmo)], ammo: 0), fuel: false));
        Assert.Equal(new ReloadData(Fighter.MaxAmmo, -1), PrizePolicy.Reload(Core, Pilot(guns, [At(AmmoPack, -1, 1000)], ammo: 0), fuel: false));
        Assert.Equal(-2, PrizePolicy.Reload(Core, Pilot(guns, [At(AmmoPack, -1, 100), At(AmmoPack, -2, 100)], ammo: 0), fuel: false)!.Value.Mount);
        Assert.Null(PrizePolicy.Reload(Core, Pilot(guns, [At(FuelPack, -1, 100)], ammo: 0), fuel: false));
    }

    [Fact]
    public void Of_two_pilots_exactly_one_takes_the_prize_and_two_pictures_can_only_differ_in_a_narrow_band()
    {
        for (float a = 100; a <= 1400; a += 13)
            for (float b = 100; b <= 1400; b += 17)
                foreach (var (late, lateToo) in new[] { (0f, 0f), (-25f, -25f), (-25f, 25f), (25f, -25f), (25f, 25f) })
                    foreach (var (comesA, comesB) in new[] { (true, true), (true, false), (false, true), (false, false) })
                    {
                        bool first = !PrizePolicy.Yields(new(3, comesA, a), new(8, comesB, b + late));
                        bool second = !PrizePolicy.Yields(new(8, comesB, b), new(3, comesA, a + lateToo));
                        // Each program knows its own ship exactly and the other one late: up to 25 m wrong either way.
                        if (late == 0 && lateToo == 0 || comesA != comesB || Math.Abs(a - b - PrizePolicy.Lead) > 25) Assert.True(first != second, $"{a} {b} {late} {lateToo}");
                    }
        Assert.False(PrizePolicy.Yields(new(3, true, 500), new(8, true, 470)));   // the review's pair: both used to give way
        Assert.True(PrizePolicy.Yields(new(8, true, 470), new(3, true, 500)));
        Assert.False(PrizePolicy.Yields(new(8, true, 500), new(3, false, 200)));  // the nearer one flies away from it
        PrizePolicy.Rival[] three = [new(3, true, 500), new(8, true, 480), new(9, true, 440)];
        Assert.Single(three, me => three.All(mate => mate == me || !PrizePolicy.Yields(me, mate)));
    }

    [Fact]
    public void A_bomber_on_a_run_only_takes_what_lies_beside_its_line()
    {
        var ahead = new Vector3(0, 0, 70);
        Assert.True(PrizePolicy.InPassing(new(200, 0, 1000), ahead));
        Assert.True(PrizePolicy.InPassing(new(0, 200, 300), ahead));
        Assert.False(PrizePolicy.InPassing(new(300, 0, 1000), ahead));
        Assert.False(PrizePolicy.InPassing(new(0, 0, -100), ahead));
        Assert.False(PrizePolicy.InPassing(new(0, 0, 1600), ahead));
        Assert.False(PrizePolicy.InPassing(new(0, 0, 100), default));
    }

    [Fact]
    public void The_switch()
    {
        static bool Read(string json) => BotManager.ReadPrizes(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!);
        Assert.False(Read("{}"));   // the recording scenario asks for nothing
        Assert.True(Read("""{"bot_prizes":true}"""));
        Assert.Throws<ArgumentException>(() => Read("""{"bot_prizes":1}"""));
        Assert.True(BotManager.ReadPrizes(SkirmishBotsHost.SpawnArguments([60, 60], false, null)));
        Assert.False(BotManager.ReadPrizes(SkirmishBotsHost.SpawnArguments([60, 60], false, null, startSeed: 1)));   // a challenge keeps its rules
        Assert.Equal([null, false, true, null], new[] { null, "off", "On", "maybe" }.Select(BotManager.PrizesForced));
    }

    // ---- the answer on the wire ----

    private sealed class Site : ITransportSite
    {
        public readonly TaskCompletionSource<ConnectionId> Joined = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly BlockingCollection<sbyte> Answers = [];
        public void OnPeerJoined(ConnectionId id, string name) => Joined.TrySetResult(id);
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }
        public void OnReceive(ConnectionId id, ReadOnlySpan<byte> bytes)
        {
            foreach (var m in FedPacket.Unpack(bytes.ToArray()))
                if (BitConverter.ToUInt16(m, 2) == TreasureAck.Fmid) Answers.Add(unchecked((sbyte)TreasureAck.Decode(m).MountId));
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public async Task A_bot_answers_an_offer_with_a_place_the_server_takes_and_with_the_switch_off_declines_as_before()
    {
        Require.Artwork();
        var site = new Site(); var host = new TcpTransport(site);
        using var session = new ConnectionSession();
        try
        {
            host.Host(0); session.Connect(host.BoundPort, "PZ1");
            var peer = await site.Joined.Task.WaitAsync(TimeSpan.FromSeconds(10));
            bool on = true;
            short gun = Gun(true).PartId, shield = Part("Sm Shield 2").PartId;
            lock (session.Gate)
            {
                P718InterfaceMessageTests.Seed(session);
                session.World.PartTypeResolver = id => Core.PartTypes.TryGetValue(id, out var p) ? p : null;
                session.TreasureMountSource = new BotManager.PrizeSource(session, () => on);
                P718InterfaceMessageTests.Feed(session, new EnterGame(), new ExportShip { ShipId = 10, SideId = 0, HullId = Fighter.HullId, CharacterName = "Me", Parts = [new(gun, 1, 0)] });
            }
            sbyte Offer(short part, short amount)
            {
                host.Send(peer, FedPacket.Pack(new AcquireTreasure { TreasureCode = (byte)TreasureCode.Part, TreasureId = part, Amount = amount }.Encode()), true);
                Assert.True(site.Answers.TryTake(out sbyte mount, TimeSpan.FromSeconds(10)));
                return mount;
            }
            void Granted(short part, sbyte mount, short amount)
            {
                lock (session.Gate) P718InterfaceMessageTests.Feed(session, new AddPart { ShipID = 10, NewPartData = new(part, amount, unchecked((byte)mount)) });
            }
            sbyte first = Offer(gun, 0);
            Assert.Equal(1, first);
            Granted(gun, first, 0);   // amount 0: the client must know of it, or its next answer names the same mount and the server drops the part
            Assert.NotEqual(first, Offer(gun, 0));
            Assert.Equal(0, Offer(shield, 0));
            Assert.Equal(-1, Offer(AmmoPack.PartId, 200));
            on = false;
            Assert.Equal(MountNA, Offer(shield, 0));
        }
        finally { host.Shutdown(); }
    }

    [Fact]
    public void A_part_with_amount_0_is_a_part_but_an_empty_magazine_is_not()
    {
        using var session = new ConnectionSession();
        P718InterfaceMessageTests.Seed(session);
        static DataPartTypeIGC Of(short id, DataPartTypeIGC.Subtype type) => new(0, 0, "", "", "", "", 0, [], [], 0, 0, id, -1, 1, "", type);
        session.World.PartTypeResolver = id => id switch
        {
            1 => Of(1, new DataPartTypeIGC.Shield(1, 1, 0, 0, 0)), 2 => Of(2, new DataPartTypeIGC.MissileLauncher(0)), 3 => Of(3, new DataPartTypeIGC.Pack(0, 10)), _ => null,
        };
        P718InterfaceMessageTests.Feed(session, new EnterGame(), new ExportShip { ShipId = 10, SideId = 0, HullId = 5, CharacterName = "Me", Parts = [] },
            new AddPart { ShipID = 10, NewPartData = new(1, 0, 0) }, new AddPart { ShipID = 10, NewPartData = new(2, 0, 0) }, new AddPart { ShipID = 10, NewPartData = new(3, 0, 255) });
        Assert.Equal(1, Assert.Single(session.World.Ships[10].Loadout!).PartId);
        Assert.Empty(session.World.Ships[10].Cargo!);
    }
}

/// <summary>PZ1 — the pilot itself, in a world made of the messages a bot gets.</summary>
public sealed partial class BotFixRegressionTests
{
    private static ServerShipUpdate PrizePose(short id, Vector3 at, Vector3 v, float ammo = 1) => ServerShipUpdate.FromValues(id, 0, default, 1, at, Orientation.Identity, v,
        [0, 0, 0], 1, 1, ammo, 1, 1, 0, 1);

    private static ConnectionSession PrizeSession(Vector3 velocity, bool ammoGuns = true, float ammo = 1, short id = 1)
    {
        var cs = Session(true);
        PrizeShip(cs, id, 0, default, velocity, ammo, ammoGuns, own: true);
        return cs;
    }

    private static void PrizeShip(ConnectionSession cs, short id, short side, Vector3 at, Vector3 velocity, float ammo = 1, bool ammoGuns = true, bool own = false)
    {
        cs.World.Apply(new ExportShip { ShipId = id, SideId = side, HullId = PZ1PrizeTests.Fighter.HullId, CharacterName = "Pilot " + id,
            Parts = [.. PZ1PrizeTests.Armed(ammoGuns).Select(p => new PartData(p.PartId, 1, p.MountId))] });
        if (own) cs.World.Apply(new SetCluster { SectorId = 1, Ship = PrizePose(id, at, velocity, ammo) });
        cs.World.Apply(new ShipStatusMessage { ShipId = id, SectorId = 1, HullId = PZ1PrizeTests.Fighter.HullId, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
        PrizeMoves(cs, id, at, velocity, ammo);
    }

    private static void PrizeMoves(ConnectionSession cs, short id, Vector3 at, Vector3 velocity, float ammo = 1)
    {
        var ship = cs.World.Ships[id];
        typeof(ShipEntity).GetProperty("Latest")!.SetValue(ship, PrizePose(id, at, velocity, ammo));
        typeof(ShipEntity).GetProperty("SectorId")!.SetValue(ship, (short)1);
        typeof(ShipEntity).GetProperty("LastUpdateTick")!.SetValue(ship, 1u);
        typeof(ShipEntity).GetProperty("LatestArrivalTime")!.SetValue(ship, Environment.TickCount64 / 1000.0);
    }

    private static void Prize(ConnectionSession cs, short id, Vector3 at, TreasureCode code = TreasureCode.Cash, short payload = 500, short amount = 500) =>
        cs.World.Apply(new TreasureSpawn { Data = new([at.X, at.Y, at.Z], [0, 0, 0], 60, 0, id, payload, 1, amount, code, true) });

    private static (BotManager Manager, object Bot) PrizePilot(ConnectionSession cs, bool on = true, short id = 1)
    {
        var bot = Bot(cs, id);
        var manager = Manager(bot);
        Set(manager, "_prizes", on);
        return (manager, bot);
    }

    private static bool Takes(BotManager manager, object bot, ConnectionSession cs, double now = 1) => (bool)Call("TryTakePrize", manager, bot, cs, (short)1, now)!;
    private static readonly Vector3 Ahead = new(0, 0, 100);

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Prize_on_the_way_is_taken_in_one_approach()
    {
        Allegiance.TestInfra.Require.Artwork();
        using var cs = PrizeSession(Ahead);
        var (manager, bot) = PrizePilot(cs);
        Prize(cs, 70, new(0, 0, -900));
        Assert.False(Takes(manager, bot, cs));   // behind
        Prize(cs, 71, new(100, 0, 900));
        Assert.False(Takes(manager, bot, cs, 1.1));   // it looks four times a second, not at every decision
        Assert.True(Takes(manager, bot, cs, 2));
        Assert.Equal((short?)71, Get<short?>(bot, "Prize"));
        PrizeMoves(cs, 1, new(0, 0, 1000), Ahead);
        Assert.False(Takes(manager, bot, cs, 3));   // missed: flies on
        PrizeMoves(cs, 1, new(0, 0, 0), Ahead);
        Assert.False(Takes(manager, bot, cs, 4));   // and does not come back for it
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Prize_numbers_below_zero_are_prizes_too()
    {
        Allegiance.TestInfra.Require.Artwork();
        using var cs = PrizeSession(Ahead);
        var (manager, bot) = PrizePilot(cs);
        Prize(cs, -5549, new(0, 0, 900));   // the server's numbers wrap in a long match
        Assert.True(Takes(manager, bot, cs, 1));
        Assert.True(Takes(manager, bot, cs, 1.05));
        Assert.Equal((short?)-5549, Get<short?>(bot, "Prize"));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Prize_waits_for_a_fight_an_order_and_every_duty()
    {
        Allegiance.TestInfra.Require.Artwork();
        using var cs = PrizeSession(Ahead);
        Prize(cs, 71, new(0, 0, 900));
        void No(string why, Action<object> given)
        {
            var (manager, bot) = PrizePilot(cs);
            given(bot);
            Assert.False(Takes(manager, bot, cs), why);
        }
        var (free, idle) = PrizePilot(cs);
        Assert.True(Takes(free, idle, cs));   // the same prize, with nothing else to do
        No("bomb run", b => Set(b, "MissionBase", (short)5));
        No("escort", b => Set(b, "HeroShip", (short?)5));
        No("final strike", b => Set(b, "FinaleEscort", true));
        No("flag", b => Set(b, "FlagTask", Enum.Parse(typeof(BotManager).GetNestedType("FlagDuty", System.Reflection.BindingFlags.NonPublic)!, "Raid")));
        No("order", b => Set(b, "OrderedTargetId", (short?)9));
        No("under fire", b => Get<IDictionary<short, double>>(b, "RecentAttackers")[9] = 0.9);
        PrizeShip(cs, 9, 1, new(800, 0, 800), default);
        No("enemy near", b => { });
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Prize_is_given_up_when_an_order_a_fight_or_a_nearer_mate_comes()
    {
        Allegiance.TestInfra.Require.Artwork();
        void GivesUp(Action<ConnectionSession, object> then)
        {
            using var cs = PrizeSession(Ahead);
            Prize(cs, 71, new(0, 0, 1200));
            var (manager, bot) = PrizePilot(cs);
            Assert.True(Takes(manager, bot, cs));
            Assert.True(Takes(manager, bot, cs, 2));
            then(cs, bot);
            Assert.False(Takes(manager, bot, cs, 3));
            Assert.Null(Get<short?>(bot, "Prize"));
        }
        GivesUp((_, bot) => Set(bot, "OrderedTargetId", (short?)9));
        GivesUp((cs, _) => PrizeShip(cs, 9, 1, new(900, 0, 0), default));
        GivesUp((cs, _) => PrizeShip(cs, 5, 0, new(0, 0, 900), Ahead));
        GivesUp((_, bot) => Set(bot, "PrizeSteeredAt", 0.5));   // something else flew the ship meanwhile, a jump for example
        GivesUp((cs, _) => cs.World.Apply(new DestroyTreasure { TreasureId = 71 }));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Prize_a_bomber_on_its_run_takes_spare_bombs_from_its_way_and_nothing_else()
    {
        Allegiance.TestInfra.Require.Artwork();
        var core = PZ1PrizeTests.Core;
        // A bomber with a missile it can carry a spare magazine of.
        var hull = core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmRescue) && Showcase.ClassifyHull(h) == Showcase.HullRole.Bomber);
        var bomb = core.Launchers.Values.Where(l => core.MissileTypes.ContainsKey(l.ExpendabletypeId)).Select(l => TechLoadoutSelector.Part(core, l.PartId))
            .First(p => Enumerable.Range(0, 4).Any(m => hull.CanMountPart(p, m)) && TechLoadoutSelector.SupportScore(core, p, Showcase.HullRole.Bomber) > 0);
        byte mount = (byte)Enumerable.Range(0, 4).First(m => hull.CanMountPart(bomb, m));
        var other = core.Launchers.Values.Where(l => core.MissileTypes.ContainsKey(l.ExpendabletypeId) && l.PartId != bomb.PartId).Select(l => TechLoadoutSelector.Part(core, l.PartId))
            .First(p => hull.CanMountPart(p, mount) && TechLoadoutSelector.SupportScore(core, p, Showcase.HullRole.Bomber) > 0);
        void Run(bool goes, Vector3 at, short part, bool order = false, bool enemy = false, bool atBase = false)
        {
            using var cs = Session(true);
            cs.World.Apply(new ExportShip { ShipId = 1, SideId = 0, HullId = hull.HullId, CharacterName = "Bomber", Parts = [new PartData(bomb.PartId, 2, mount)] });
            cs.World.Apply(new SetCluster { SectorId = 1, Ship = PrizePose(1, default, Ahead) });
            cs.World.Apply(new ShipStatusMessage { ShipId = 1, SectorId = 1, HullId = hull.HullId, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
            PrizeMoves(cs, 1, default, Ahead);
            Prize(cs, 71, at, TreasureCode.Part, part, 2);
            if (enemy) PrizeShip(cs, 9, 1, new(800, 0, 800), default);
            if (atBase) cs.World.Apply(new ExportStation { Station = new DataStationIGC([0, 0, 6000], [0, 1, 0], [0, 0, 1], [0, 0, 0], 1, 1, 44, core.StationTypes.Keys.First(), 100, 100, "Theirs") });
            var (manager, bot) = PrizePilot(cs);
            Set(bot, "MissionBase", (short)5);
            Set(bot, "TargetId", (short?)44);
            if (order) Set(bot, "OrderedTargetId", (short?)44);
            Assert.Equal(goes, Takes(manager, bot, cs));
            Assert.Equal((short?)44, Get<short?>(bot, "TargetId"));   // the run goes on
        }
        Run(true, new(150, 0, 900), bomb.PartId);
        Run(true, new(150, 0, 900), bomb.PartId, order: true);   // the order is the run itself
        Run(false, new(450, 0, 900), bomb.PartId);
        Run(false, new(0, 0, -300), bomb.PartId);
        Run(false, new(150, 0, 900), other.PartId);
        Run(false, new(150, 0, 900), bomb.PartId, enemy: true);
        Run(false, new(150, 0, 900), bomb.PartId, atBase: true);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Prize_switch_off_leaves_the_pilot_alone()
    {
        Allegiance.TestInfra.Require.Artwork();
        using var cs = PrizeSession(Ahead, ammo: 0);
        Prize(cs, 71, new(0, 0, 900));
        Prize(cs, 72, new(0, 0, 800), TreasureCode.Part, PZ1PrizeTests.AmmoPack.PartId, 300);
        var (manager, bot) = PrizePilot(cs, on: false);
        Assert.False(Takes(manager, bot, cs));
        Assert.False(Takes(manager, bot, cs, 9));
        Assert.Null(Get<short?>(bot, "Prize"));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Prize_low_ship_turns_for_a_pack_that_is_close_and_safe()
    {
        Allegiance.TestInfra.Require.Artwork();
        var behind = new Vector3(0, 0, -1500);
        using (var cs = PrizeSession(Ahead, ammo: 0.1f))
        {
            Prize(cs, 72, behind, TreasureCode.Part, PZ1PrizeTests.AmmoPack.PartId, 300);
            var (manager, bot) = PrizePilot(cs);
            Assert.True(Takes(manager, bot, cs));
            Assert.True(Takes(manager, bot, cs, 1.5));   // it holds on although the pack is behind
        }
        using (var full = PrizeSession(Ahead, ammo: 0.9f))
        {
            Prize(full, 72, behind, TreasureCode.Part, PZ1PrizeTests.AmmoPack.PartId, 300);
            var (manager, bot) = PrizePilot(full);
            Assert.False(Takes(manager, bot, full));
        }
        using (var energy = PrizeSession(Ahead, ammoGuns: false, ammo: 0))
        {
            Prize(energy, 72, new(0, 0, 500), TreasureCode.Part, PZ1PrizeTests.AmmoPack.PartId, 300);
            var (manager, bot) = PrizePilot(energy);
            Assert.False(Takes(manager, bot, energy));
        }
        using (var guarded = PrizeSession(Ahead, ammo: 0.1f))
        {
            Prize(guarded, 72, behind, TreasureCode.Part, PZ1PrizeTests.AmmoPack.PartId, 300);
            PrizeShip(guarded, 9, 1, new(0, 0, -2800), default);
            var (manager, bot) = PrizePilot(guarded);
            Assert.False(Takes(manager, bot, guarded));
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(1000, 3000, false)]
    [InlineData(3000, 1000, true)]
    [InlineData(0, 1000, true)]   // no pack at all
    public void Prize_empty_ship_goes_for_the_nearer_of_a_pack_and_home(float pack, float home, bool goesHome)
    {
        Allegiance.TestInfra.Require.Artwork();
        using var cs = PrizeSession(Ahead, ammo: 0);
        PrizeShip(cs, 9, 1, new(900, 0, 900), default);   // an enemy near: it cannot fight, so it goes all the same
        if (pack > 0) Prize(cs, 72, new(-pack, 0, -100), TreasureCode.Part, PZ1PrizeTests.AmmoPack.PartId, 300);
        var garrison = PZ1PrizeTests.Core.StationTypes.Values.First(t => t.HasCapability(DataStationTypeIGC.SabmLand));
        cs.World.Apply(new ExportStation { Station = new DataStationIGC([0, 0, -home], [0, 1, 0], [0, 0, 1], [0, 0, 0], 1, 0, 44, garrison.StationTypeId, 100, 100, "Home") });
        var (manager, bot) = PrizePilot(cs);
        Takes(manager, bot, cs, 1);
        Takes(manager, bot, cs, 2);
        Assert.True(Takes(manager, bot, cs, 3));
        Assert.Equal(goesHome, Get<bool>(bot, "DryGoesHome"));
        Assert.Equal(goesHome ? null : (short?)72, Get<short?>(bot, "Prize"));
        if (!goesHome) return;
        typeof(ShipEntity).GetProperty("StationId")!.SetValue(cs.World.Ships[1], (short)44);   // docked: buy and launch again
        Assert.True(Takes(manager, bot, cs, 9));
        Assert.True(Get<bool>(bot, "MissionLaunchPending"));
        Assert.False(Get<bool>(bot, "DryGoesHome"));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Prize_goes_to_one_bot_of_two_worker_processes()
    {
        Allegiance.TestInfra.Require.Artwork();
        // Two programs, each with its own connection, its own pilot and its own picture of the other's ship, which is some metres old.
        foreach (float lead in new[] { -300f, -60, -10, 0, 10, 60, 300 })
        {
            using var first = PrizeSession(Ahead, id: 1);
            using var second = Session(true);
            second.World.Apply(new ExportShip { ShipId = 2, SideId = 0, HullId = 15, CharacterName = "two" });
            var two = new Vector3(100, 0, lead);
            PrizeShip(second, 2, 0, two, Ahead, own: true);
            PrizeShip(second, 1, 0, new(0, 0, -15), Ahead);
            PrizeShip(first, 2, 0, two - new Vector3(0, 0, 15), Ahead);
            Prize(first, 71, new(50, 0, 900)); Prize(second, 71, new(50, 0, 900));
            var (a, one) = PrizePilot(first, id: 1);
            var (b, other) = PrizePilot(second, id: 2);
            Set(a, "<Partition>k__BackingField", new WorkerPartition(0, 2));
            Set(b, "<Partition>k__BackingField", new WorkerPartition(1, 2));
            bool goes = Takes(a, one, first), goesToo = Takes(b, other, second);
            Assert.False(goes && goesToo, $"both go with a lead of {lead}");
            Assert.True(goes || goesToo, $"nobody goes with a lead of {lead}");
        }
    }
}
