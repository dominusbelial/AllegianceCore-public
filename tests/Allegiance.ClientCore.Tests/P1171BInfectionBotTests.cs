using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Content;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

// P1171b — the infection bots in worlds made of the server's own messages.
public sealed partial class BotFixRegressionTests
{
    /// <summary>The first gun of the stock fighter plays the Lance, so the installed artwork is enough.</summary>
    private static short P1171bLance => Catalog.FirstWeaponPartId(Catalog.NativePreferredLoadout(15, "Fighter").Parts)!.Value;

    private static void P1171bZombieRules(ConnectionSession cs, params Ruleset[] rules) =>
        Set(cs, "<RequiredTerms>k__BackingField", new GameTerms { Rulesets = rules.Length == 0 ? [KnownRulesets.Zombie] : rules });

    private static object? P1171bZombie(BotManager manager, object bot, bool enabled = true)
    {
        Set(manager, "_infectionOptions", new InfectionBotOptions(enabled, new HashSet<short> { P1171bLance }));
        Call("RefreshZombieGame", manager, bot, Get<ConnectionSession>(bot, "Cs"));
        return Get<object?>(bot, "Zombie");
    }

    private static void P1171bMap(ClientWorld world) =>
        world.Apply(new ClusterInfo { Clusters = [new(1, true), new(2, false)], Warps = [new(1, 2)] });

    private static void P1171bInfect(ClientWorld world, int percent, bool carried = false) => world.Apply(new InfectionUpdate
        { ShipId = 1, LevelPercent = (byte)percent, HoldPercent = 50, Holding = percent >= 50, Carried = carried, HiveSideId = 1 });

    private static void P1171bMount(ClientWorld world, short ship, params short[] guns) => world.Apply(new Allegiance.Core.Wire.LoadoutChange
        { SidShip = ship, HullId = 15, Parts = [.. guns.Select((part, i) => new ExpandedPartData { PartId = part, MountId = (byte)i, Amount = 1 })] });

    /// <summary>An enemy pilot in sector 1 at (x, 0, 0).</summary>
    private static void P1171bPilot(ClientWorld world, short id, string name, float hull = 1, float x = 300, short side = 1)
    {
        world.Apply(new ExportShip { ShipId = id, SideId = side, HullId = 15, CharacterName = name });
        world.Apply(new PlayerInfo { ShipId = id, ISide = side, CharacterName = name });
        world.Apply(new ShipStatusMessage { ShipId = id, HullId = 15, SectorId = 1, StationId = -1, ParentId = -1 });
        P1171bLook(world, id, hull, x);
    }

    private static void P1171bLook(ClientWorld world, short id, float hull, float x = 300) =>
        world.Apply(new SingleShipUpdate { OidTarget = id, Ship = KillPose(id, hull, x) });

    /// <summary>A hive bot (ship 1, side 0) with a Lance.</summary>
    private static (BotManager Manager, object Bot, object Zombie) P1171bHive(ConnectionSession cs)
    {
        P1171bZombieRules(cs);
        P1171bMount(cs.World, 1, P1171bLance);
        var bot = Bot(cs); var manager = Manager(bot);
        Set(bot, "WeaponPartId", (short?)P1171bLance);
        var zombie = P1171bZombie(manager, bot)!;
        Assert.True(Get<bool>(zombie, "Hunts"));
        return (manager, bot, zombie);
    }

    /// <summary>What <c>SampleCombatStats</c> and the hunt do with a hit, then with the hull it cost.</summary>
    private static void P1171bLanceHit(BotManager manager, object bot, short target, float hullAfter, double now, short shooter = 1, bool shield = false)
    {
        var cs = Get<ConnectionSession>(bot, "Cs");
        Call("UpdateInfectionHunt", manager, bot, cs, now - .05);
        for (int i = 0; i < 60; i++)   // a burst: one stock shot takes about a hundredth of the hull
            cs.World.Apply(new ProjectileHullHit { SourceId = shooter, TargetId = target, ClusterId = 1, AbsorbedByShield = shield });
        foreach (var hit in cs.World.TakeNewHullHits()) Call("NoteLanceHit", null, bot, cs.World, hit, now);
        P1171bLook(cs.World, target, hullAfter);
        Call("UpdateInfectionHunt", manager, bot, cs, now);
    }

    [SkippableFact]
    public void P1171b_An_infected_bot_docks_is_cured_waits_and_launches_again()
    {
        Require.Artwork(); using var cs = Session(true);
        P1171bZombieRules(cs);
        P1171bMap(cs.World);
        cs.World.Apply(new SetCluster { SectorId = 1, Ship = KillPose(1, .7f, 2000) });
        cs.World.Apply(new ExportStation { Station = Station(90, 0, 1) });
        var bot = Bot(cs); var manager = Manager(bot); var sender = P700Sender(bot);
        var zombie = P1171bZombie(manager, bot)!;
        Set(bot, "TargetId", (short?)77);

        P1171bInfect(cs.World, 30);
        Assert.False((bool)Call("TryDriveInfectionRetreat", manager, bot, cs, 1.0)!);
        Assert.Equal((short?)77, Get<short?>(bot, "TargetId"));

        P1171bInfect(cs.World, 60);
        Assert.True((bool)Call("TryDriveInfectionRetreat", manager, bot, cs, 5.0)!);
        var hull = Catalog.RepresentativeCore().HullTypes[15];
        Assert.InRange((double)Call("FinaleTravelSeconds", null, Catalog.RepresentativeCore(), cs.World, cs.World.Ships[1], (short)1, new Vector3(0, 0, 0), 0f)!,
            2000 / hull.Speed, 4000 / hull.Speed);   // all the way to the door, not to a rally point before it
        Assert.Null(Get<short?>(bot, "TargetId"));
        var flight = P700LastControls(sender).Payload;
        Assert.Equal(0, flight.StateM & ShipControlState.AllWeapons);
        Assert.True(flight.Controls.Yaw != 0 || flight.Controls.Pitch != 0 || flight.Controls.Throttle != 0);
        Assert.False((bool)Call("HoldInfectionDock", manager, bot, cs, 5.0)!);

        // Docked: first the cure, then a while for the enemy outside, then the ordinary launch.
        cs.World.Apply(new DockedNotify { StationId = 90 });
        P1171bPilot(cs.World, 9, "pilot", x: 500);
        Assert.True((bool)Call("HoldInfectionDock", manager, bot, cs, 10.0)!);
        cs.World.Apply(new InfectionUpdate { ShipId = 1, Reason = InfectionReason.Docked });
        Assert.True((bool)Call("HoldInfectionDock", manager, bot, cs, 11.0)!);
        Assert.False(Get<bool>(zombie, "Retreating"));
        Assert.False(Get<bool>(bot, "MissionLaunchPending"));
        P1171bLook(cs.World, 9, 1, x: 9000);
        Assert.False((bool)Call("HoldInfectionDock", manager, bot, cs, 12.0)!);
        Assert.True(Get<bool>(bot, "MissionLaunchPending"));
    }

    [SkippableFact]
    public void P1171b_The_wait_in_the_dock_ends_even_with_an_enemy_outside()
    {
        Require.Artwork(); using var cs = Session(true);
        P1171bZombieRules(cs);
        cs.World.Apply(new ExportStation { Station = Station(90, 0, 1) });
        var bot = Bot(cs); var manager = Manager(bot);
        Set(P1171bZombie(manager, bot)!, "Retreating", true);
        cs.World.Apply(new DockedNotify { StationId = 90 });
        P1171bPilot(cs.World, 9, "pilot", x: 500);
        Assert.True((bool)Call("HoldInfectionDock", manager, bot, cs, 10.0)!);
        Assert.True((bool)Call("HoldInfectionDock", manager, bot, cs, 29.0)!);
        Assert.False((bool)Call("HoldInfectionDock", manager, bot, cs, 31.0)!);
        Assert.True(Get<bool>(bot, "MissionLaunchPending"));
    }

    [SkippableFact]
    public void P1171b_An_infected_bot_fights_on_when_docking_is_no_answer()
    {
        Require.Artwork(); using var cs = Session(true);
        P1171bZombieRules(cs);
        P1171bMap(cs.World);
        cs.World.Apply(new SetCluster { SectorId = 1, Ship = KillPose(1, .7f, 2000) });
        var bot = Bot(cs); var manager = Manager(bot); P700Sender(bot);
        var zombie = P1171bZombie(manager, bot)!;
        InfectionAnswer Answer(double now)
        {
            bool dock = (bool)Call("TryDriveInfectionRetreat", manager, bot, cs, now)!;
            var answer = Get<InfectionAnswer>(zombie, "Answer");
            Assert.Equal(dock, answer == InfectionAnswer.Dock);
            return answer;
        }
        P1171bInfect(cs.World, 60);
        cs.World.Apply(new ExportStation { Station = Station(91, 1, 1) });     // theirs
        Assert.Equal(InfectionAnswer.NoStation, Answer(1));
        cs.World.Apply(new ExportStation { Station = Station(90, 0, 1) });
        P1171bInfect(cs.World, 60, carried: true);
        Assert.Equal(InfectionAnswer.CannotCure, Answer(2));
        P1171bInfect(cs.World, 60);
        Assert.Equal(InfectionAnswer.Dock, Answer(3));
        // Once under way it stays under way, whatever happens on the road.
        cs.World.Apply(new SingleShipUpdate { OidTarget = 1, Ship = KillPose(1, .1f, 1900) });
        P1171bInfect(cs.World, 90);
        Assert.Equal(InfectionAnswer.Dock, Answer(3.5));
        // The ship is lost: nothing of the retreat is left for the next one.
        Call("NoteInfectionDeath", null, bot);
        Assert.False(Get<bool>(zombie, "Retreating"));
        Assert.Null(Get<double?>(zombie, "InfectedAt"));
    }

    [SkippableFact]
    public void P1171b_A_strike_goes_on_through_the_first_hit()
    {
        Require.Artwork(); using var cs = Session(true);
        P1171bZombieRules(cs);
        P1171bMap(cs.World);
        cs.World.Apply(new SetCluster { SectorId = 1, Ship = KillPose(1, .9f, 2000) });
        cs.World.Apply(new ExportStation { Station = Station(90, 0, 1) });
        var bot = Bot(cs); var manager = Manager(bot); P700Sender(bot);
        P1171bZombie(manager, bot);
        Set(bot, "OrderedCommand", new QueuedCommandState(OrderChange.CidAttack, IgcObjectType.Station, 100));
        Set(bot, "TargetId", (short?)77);
        P1171bInfect(cs.World, 55);
        Assert.False((bool)Call("TryDriveInfectionRetreat", manager, bot, cs, 1.0)!);
        Assert.False((bool)Call("TryDriveInfectionRetreat", manager, bot, cs, 3.9)!);
        Assert.Equal((short?)77, Get<short?>(bot, "TargetId"));
        Assert.True((bool)Call("TryDriveInfectionRetreat", manager, bot, cs, 4.1)!);
    }

    [SkippableFact]
    public void P1171b_A_hive_bot_chases_the_pilot_it_or_a_teammate_began_to_infect()
    {
        Require.Artwork(); using var cs = Session(true);
        var (manager, bot, zombie) = P1171bHive(cs);
        P1171bPilot(cs.World, 9, "one"); P1171bPilot(cs.World, 10, "two");
        P1171bPilot(cs.World, 5, "mate", side: 0); P1171bMount(cs.World, 5, P1171bLance);
        Call("UpdateInfectionHunt", manager, bot, cs, 1.0);
        Assert.Null(Get<short?>(zombie, "Victim"));
        P1171bLanceHit(manager, bot, 9, .9f, 2);
        Assert.Equal((short?)9, Get<short?>(zombie, "Victim"));
        // The whole decision pass keeps one chase; it does not begin it again each time.
        for (double now = 2.05; now < 2.9; now += .05)
        {
            Call("UpdateInfectionHunt", manager, bot, cs, now);
            Assert.False((bool)Call("TryDriveInfectionRetreat", manager, bot, cs, now)!);
        }
        Assert.Equal((short?)9, Get<short?>(zombie, "Victim"));
        Assert.Equal(2, Get<double>(zombie, "ChaseBegun"));
        P1171bLanceHit(manager, bot, 10, .7f, 3, shooter: 5);
        Assert.Equal((short?)10, Get<short?>(zombie, "Victim"));     // the teammate's victim is much fuller

        // Twenty seconds without a hit, and it is left alone for a while, though it is still the fullest.
        Call("UpdateInfectionHunt", manager, bot, cs, 22.9);
        Assert.Equal((short?)10, Get<short?>(zombie, "Victim"));
        Call("UpdateInfectionHunt", manager, bot, cs, 23.1);
        Assert.NotEqual((short?)10, Get<short?>(zombie, "Victim"));
    }

    [SkippableFact]
    public void P1171b_A_shielded_hit_or_another_gun_begins_no_chase()
    {
        Require.Artwork(); using var cs = Session(true);
        var (manager, bot, zombie) = P1171bHive(cs);
        P1171bPilot(cs.World, 9, "one");
        P1171bPilot(cs.World, 5, "mate", side: 0); P1171bMount(cs.World, 5);
        P1171bLanceHit(manager, bot, 9, 1, 2, shield: true);
        P1171bLanceHit(manager, bot, 9, .8f, 5, shooter: 5);
        Assert.Null(Get<short?>(zombie, "Victim"));
    }

    [SkippableTheory]
    [InlineData(false)] [InlineData(true)]
    public void P1171b_Known_bots_are_not_chased_for_infection(bool loginsSent)
    {
        Require.Artwork(); using var cs = Session(true);
        var (manager, bot, zombie) = P1171bHive(cs);
        // With the server's list the list decides; without it, the callsign that everybody can read.
        if (loginsSent) cs.World.Apply(new BotLogins { ShipIds = [1, 9] });
        P1171bPilot(cs.World, 9, loginsSent ? "looks like a person" : "mcp-b009-1");
        P1171bPilot(cs.World, 10, loginsSent ? "mcp-fan" : "person");
        P1171bLanceHit(manager, bot, 9, .7f, 2);
        Assert.Null(Get<short?>(zombie, "Victim"));
        P1171bLanceHit(manager, bot, 10, .9f, 3);
        Assert.Equal((short?)10, Get<short?>(zombie, "Victim"));
    }

    [SkippableFact]
    public void P1171b_A_chase_ends_at_their_base_and_out_of_sight()
    {
        Require.Artwork(); using var cs = Session(true);
        var (manager, bot, zombie) = P1171bHive(cs);
        cs.World.Apply(new ExportStation { Station = Station(91, 1, 1, 400) });
        P1171bPilot(cs.World, 9, "one");
        P1171bLanceHit(manager, bot, 9, .8f, 1);
        for (double now = 2; now < 12.5; now++) Call("UpdateInfectionHunt", manager, bot, cs, now);
        Assert.Equal((short?)9, Get<short?>(zombie, "Victim"));
        for (double now = 13; now < 15; now++) Call("UpdateInfectionHunt", manager, bot, cs, now);
        Assert.Null(Get<short?>(zombie, "Victim"));

        using var other = Session(true);
        (manager, bot, zombie) = P1171bHive(other);
        P1171bPilot(other.World, 9, "one");
        P1171bLanceHit(manager, bot, 9, .8f, 1);
        other.World.Apply(new ShipDelete { ShipId = 9, Sdr = ShipDelete.SdrLeftSector });
        Call("UpdateInfectionHunt", manager, bot, other, 5.0);
        Assert.Equal((short?)9, Get<short?>(zombie, "Victim"));
        Call("UpdateInfectionHunt", manager, bot, other, 6.5);
        Assert.Null(Get<short?>(zombie, "Victim"));
    }

    [SkippableFact]
    public void P1171b_A_bot_on_other_duty_does_not_hunt()
    {
        Require.Artwork(); using var cs = Session(true);
        var (manager, bot, zombie) = P1171bHive(cs);
        P1171bPilot(cs.World, 9, "one");
        Set(bot, "FinaleBomberActive", true);
        P1171bLanceHit(manager, bot, 9, .8f, 1);
        Assert.Null(Get<short?>(zombie, "Victim"));
        Set(bot, "FinaleBomberActive", false);
        Call("UpdateInfectionHunt", manager, bot, cs, 2.0);
        Assert.Equal((short?)9, Get<short?>(zombie, "Victim"));
        // Sent after that very pilot it goes on; sent after another ship, or to a place, it does as it is told.
        Set(bot, "OrderedCommand", new QueuedCommandState(OrderChange.CidAttack, IgcObjectType.Ship, 9));
        Call("UpdateInfectionHunt", manager, bot, cs, 3.0);
        Assert.Equal((short?)9, Get<short?>(zombie, "Victim"));
        Set(bot, "OrderedCommand", new QueuedCommandState(OrderChange.CidAttack, IgcObjectType.Ship, 77));
        Call("UpdateInfectionHunt", manager, bot, cs, 4.0);
        Assert.Null(Get<short?>(zombie, "Victim"));
        Set(bot, "OrderedCommand", new QueuedCommandState(OrderChange.CidGoto, IgcObjectType.Station, 100));
        Call("UpdateInfectionHunt", manager, bot, cs, 5.0);
        Assert.Null(Get<short?>(zombie, "Victim"));
    }

    /// <summary>The level is told to the infected pilot alone. One process may fly both sides, so the hive bot is given every
    /// chance to peek: the victim is a bot of the same manager whose own client knows it is at 95 %.</summary>
    [SkippableFact]
    public void P1171b_A_hive_bot_never_learns_the_true_level()
    {
        Require.Artwork();
        string Play(int trueLevel)
        {
            using var cs = Session(true); using var victims = Session(true);
            victims.World.Apply(new SetCluster { SectorId = 1, Ship = KillPose(9) });
            if (trueLevel > 0) victims.World.Apply(new InfectionUpdate { ShipId = victims.World.MyShipId!.Value, LevelPercent = (byte)trueLevel, HoldPercent = 50, Holding = true, HiveSideId = 0 });
            Assert.Equal(trueLevel > 0, victims.World.Infection.Active);
            var (_, bot, zombie) = P1171bHive(cs);
            var victim = Bot(victims, 9); var manager = Manager(bot, victim);
            P1171bZombie(manager, bot);
            P1171bPilot(cs.World, 9, "one");
            var seen = new System.Text.StringBuilder();
            void Note(double now) => seen.Append(Get<short?>(zombie, "Victim")).Append(' ').Append(Get<InfectionSight>(zombie, "Sight").Of(9, now)).Append('\n');
            Call("UpdateInfectionHunt", manager, bot, cs, 1.0); Note(1);
            P1171bLanceHit(manager, bot, 9, .9f, 2); Note(2);
            P1171bLanceHit(manager, bot, 9, .8f, 3); Note(3);
            // Another pilot's meter is not in the hive bot's own world either: the client drops it.
            if (trueLevel > 0) cs.World.Apply(new InfectionUpdate { ShipId = 9, LevelPercent = (byte)trueLevel, HoldPercent = 50, HiveSideId = 0 });
            Call("UpdateInfectionHunt", manager, bot, cs, 4.0); Note(4);
            return seen.ToString();
        }
        string blind = Play(0);
        Assert.Contains("9 Guess", blind);
        Assert.Equal(blind, Play(95));
    }

    /// <summary>The source says so too: a meter is read in the two methods about the bot's own infection and nowhere else.</summary>
    [Fact]
    public void P1171b_Only_the_infected_bots_own_code_reads_a_meter()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "tools", "allegiance-mcp"))) root = root.Parent;
        Assert.NotNull(root);
        string dir = Path.Combine(root.FullName, "tools", "allegiance-mcp");
        var readers = Directory.EnumerateFiles(dir, "*.cs").Where(f => File.ReadAllText(f).Contains("orld.Infection")).Select(Path.GetFileName);
        Assert.Equal(["BotManager.Infection.cs"], readers);
        string code = File.ReadAllText(Path.Combine(dir, "BotManager.Infection.cs"));
        Assert.DoesNotContain("orld.Infection", code[code.IndexOf("The hive bot", StringComparison.Ordinal)..]);
    }

    private static int P1171bTrigger(params short[] guns)
    {
        using var reads = new DefenseLiveReads(); using var cs = Session(true);
        P1171bZombieRules(cs);
        P1171bMount(cs.World, 1, guns);
        var bot = Bot(cs); P700Weapon(bot); var sender = P700Sender(bot); var manager = Manager(bot);
        P1171bPilot(cs.World, 9, "one", 1, 0);
        var bytes = new byte[ServerShipUpdate.Width];
        var writer = new WireWriter(bytes);
        P700Pose(9, new Vector3(0, 0, -100)).EncodeBody(ref writer);
        bytes[40] = 240;   // whole hull, no shield
        var reader = new WireReader(bytes);
        cs.World.Apply(new SingleShipUpdate { OidTarget = 9, Ship = ServerShipUpdate.DecodeBody(ref reader) });
        P1171bZombie(manager, bot);
        Call("EngageShipAt", manager, bot, cs, (short)9, 10.0, 1, 1, false);
        return P700LastControls(sender).Payload.StateM & (ShipControlState.AllWeapons | ShipControlState.OneWeapon | ShipControlState.SelectedWeaponMask);
    }

    [SkippableFact]
    public void P1171b_A_hive_bot_fires_only_its_Lances_at_a_person_without_shield()
    {
        Require.Artwork();
        short lance = P1171bLance, other = Catalog.RepresentativeCore().PartTypes.Values
            .First(p => p.Type is DataPartTypeIGC.Weapon && p.PartId != P1171bLance).PartId;
        Assert.Equal(ShipControlState.OneWeapon | 1, P1171bTrigger(other, lance));
        Assert.Equal(ShipControlState.AllWeapons, P1171bTrigger(lance, lance));
        Assert.Equal(ShipControlState.AllWeapons, P1171bTrigger(other));      // no Lance, no hive bot
    }

    [SkippableFact]
    public void P1171b_A_hive_bot_keeps_its_missiles_from_a_person_it_can_still_infect()
    {
        Require.Artwork(); using var cs = Session(true);
        var (manager, bot, _) = P1171bHive(cs);
        bool Holds(short target)
        {
            object fire = Call("LancesAt", null, bot, cs, target, 1.0)!;
            return (bool)fire.GetType().GetProperty("HoldMissiles")!.GetValue(fire)!;
        }
        P1171bPilot(cs.World, 9, "person"); P1171bPilot(cs.World, 10, "mcp-b010-1");
        Call("UpdateInfectionHunt", manager, bot, cs, 1.0);
        Assert.True(Holds(9));
        Assert.False(Holds(10));            // a bot never converts: every weapon
        P1171bLook(cs.World, 9, .4f);
        Assert.False(Holds(9));             // no longer enough hull for a whole meter
    }

    /// <summary>Off, or in any other game, there is no zombie state, and the same world gives the same controls, targets and
    /// records as a manager that never heard of infection.</summary>
    [SkippableTheory]
    [InlineData(false, true)] [InlineData(true, false)]
    public void P1171b_Off_or_outside_a_zombie_game_nothing_changes(bool zombieGame, bool enabled)
    {
        Require.Artwork();
        List<string> Play(bool options)
        {
            using var reads = new DefenseLiveReads(); using var cs = Session(true);
            DefenseMap(cs.World);
            if (zombieGame) P1171bZombieRules(cs); else P1171bZombieRules(cs, KnownRulesets.Unchanged);
            P1171bMount(cs.World, 1, P1171bLance);
            var bot = Bot(cs); P700Weapon(bot); var sender = P700Sender(bot); var manager = Manager(bot);
            Set(manager, "_engagersSnapshot", new Dictionary<short, int>());
            if (options) Assert.Null(P1171bZombie(manager, bot, enabled));
            P1171bPilot(cs.World, 9, "one", 1, 0);
            P700Move(cs.World, 9, new Vector3(0, 0, -900));
            P1171bInfect(cs.World, 70);
            var trace = new List<string>();
            for (int i = 0; i < 40; i++)
            {
                P700Move(cs.World, 9, new Vector3(i * 8, i * 3, -900 + i * 20));
                if (i % 5 == 0) cs.World.Apply(new ProjectileHullHit { SourceId = 1, TargetId = 9, ClusterId = 1 });
                Get<Dictionary<short, int>>(manager, "_tickEngagers").Clear();
                Call("DriveCombat", manager, bot, 10 + i * .1, null);
                var sent = P700LastControls(sender).Payload;
                trace.Add($"{Get<short?>(bot, "TargetId")} {sent.StateM:x} {sent.Controls.Yaw:R} {sent.Controls.Pitch:R} {sent.Controls.Throttle:R}");
                Assert.Null(Get<object?>(bot, "Zombie"));
            }
            return trace;
        }
        var before = Play(options: false);
        Assert.True(before.Distinct().Count() > 5);
        Assert.Equal(before, Play(options: true));
    }
}
