using Allegiance.TestInfra;
using System.Reflection;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>AP1B — which key moment the AI pilot chooses, how long it stays with it, and what it knows.</summary>
public sealed class AP1BKeyMomentTests
{
    private const double Step = 0.5;
    private static readonly MomentFacts Alone = new() { Flying = 100, CrossedAleph = true };
    private static readonly MomentFacts Fight = Alone with { Friends = 5, Wing = 4, Foes = 4, FoesNear = 3, Foe = 20, FoeDistance = 1200, Friend = 30 };

    private static KeyMoment First(MomentFacts facts) => new KeyMoments().Pick(facts, 0).Kind;

    [Fact]
    public void The_greatest_moment_wins()
    {
        // Each line adds one thing to see, and each is greater than all before.
        var facts = Alone;
        void Now(KeyMoment expected, MomentFacts next) { facts = next; Assert.Equal(expected, First(facts)); }
        Now(KeyMoment.None, facts);
        Now(KeyMoment.Gather, facts with { Friends = 4, Wing = 4, Friend = 30 });
        Now(KeyMoment.Front, facts with { Foes = 3, FoesNear = 1, Foe = 20, FoeDistance = 3500 });
        Now(KeyMoment.Launch, facts with { Flying = 3 });
        Now(KeyMoment.Duel, facts with { FoeDistance = 2000 });
        Now(KeyMoment.FirstAleph, facts with { CrossedAleph = false, AlephDistance = 900 });
        Now(KeyMoment.EscortBomber, facts with { Bomber = 40, BomberHops = 1 });
        Now(KeyMoment.PodRescue, facts with { CanRescue = true, Pod = 50, PodDistance = 1500 });
        Now(KeyMoment.BombRun, facts with { BomberAtBase = true });
        Now(KeyMoment.NovaBomb, facts with { HasNova = true, Crowd = 6 });
        Now(KeyMoment.BaseKill, facts with { Base = 60, BaseHere = true, BaseHull = 0.4f });
        Now(KeyMoment.FlightHome, facts with { Hull = 0.2f });
        Now(KeyMoment.BaseKill, facts with { BaseHull = 0.05f });   // the last shots are worth the ship
        Assert.Equal(KeyMoment.HealBomber, First(Fight with { HasNanite = true, Bomber = 40, BomberHull = 0.5f }));
        Assert.Equal(KeyMoment.ManTurret, First(new() { Place = PilotPlace.Hangar, Carrier = 40 }));
        Assert.Equal(KeyMoment.ManTurret, First(new() { Place = PilotPlace.Turret, Carrier = 40 }));
        Assert.Equal(KeyMoment.FlightHome, First(new() { Place = PilotPlace.Pod }));
        Assert.Equal(KeyMoment.None, First(new() { Place = PilotPlace.Hangar }));
        foreach (var kind in Enum.GetValues<KeyMoment>().Where(k => k != KeyMoment.None)) Assert.True(KeyMoments.Priority(kind) > 0, $"{kind}");
    }

    [Fact]
    public void A_battle_beside_the_ship_comes_before_a_bomber_far_away()
    {
        var far = Fight with { Bomber = 40, BomberHops = 1 };
        Assert.Equal(KeyMoment.Duel, First(far));
        Assert.Equal(KeyMoment.Duel, First(far with { BomberHops = 0, BomberDistance = 6000 }));
        Assert.Equal(KeyMoment.EscortBomber, First(far with { BomberHops = 0, BomberDistance = 800 }));    // it needs the guard here
        Assert.Equal(KeyMoment.EscortBomber, First(far with { FoesNear = 1 }));                            // one enemy is no battle
        Assert.Equal(KeyMoment.EscortBomber, First(far with { FoesNear = 0, Foes = 0, Foe = -1, FoeDistance = float.MaxValue }));
        Assert.Equal(KeyMoment.BombRun, First(far with { BomberAtBase = true }));                          // the attack on the base decides the match
        var calm = far with { FoesNear = 1, FoeDistance = 3500 };
        Assert.Equal(KeyMoment.EscortBomber, First(calm with { BomberGuards = KeyMoments.EnoughGuards - 1 }));
        Assert.Equal(KeyMoment.Front, First(calm with { BomberGuards = KeyMoments.EnoughGuards }));        // others are closer to it
        Assert.Equal(KeyMoment.EscortBomber, First(Alone with { Bomber = 40, BomberHops = 1, BomberGuards = 9 }));   // nothing better to do
        var moments = new KeyMoments();
        Assert.Equal(KeyMoment.EscortBomber, moments.Pick(far with { FoesNear = 0, Foe = -1 }, 0).Kind);
        Assert.Equal(KeyMoment.Duel, moments.Pick(far, KeyMoments.MinHold + 1).Kind);                      // it comes past a battle on the way
    }

    [Fact]
    public void It_does_not_charge_alone()
    {
        var many = Alone with { Friends = 1, Wing = 1, Foes = 9, FoesNear = 9, Foe = 20, FoeDistance = 900, Friend = 30 };
        Assert.True(many.Outnumbered);
        Assert.Equal(KeyMoment.Gather, First(many));                                              // to the others, not at them
        Assert.Equal(KeyMoment.None, First(many with { Friend = -1 }));
        Assert.NotEqual(KeyMoment.BaseKill, First(many with { Base = 60, BaseHere = true, BaseHull = 0.3f }));
        Assert.NotEqual(KeyMoment.NovaBomb, First(many with { Wing = 0, HasNova = true, Crowd = 9 }));
        Assert.Equal(KeyMoment.BombRun, First(Alone with { FliesBomber = true, Base = 60 }));       // it waits for its wing on the way
        Assert.Equal(KeyMoment.BombRun, First(many with { FliesBomber = true, Base = 60 }));        // fighters are for its gunners
        Assert.Equal(KeyMoment.FlightHome, First(many with { FliesBomber = true, Base = 60, Hull = 0.3f }));
        Assert.Equal(KeyMoment.FlightHome, First(Fight with { Hull = 0.3f }));
        Assert.Equal(KeyMoment.Gather, First(Fight with { Hull = 0.3f, HomeHops = 3 }));           // too far: behind the friends
        Assert.Equal(KeyMoment.FlightHome, First(Alone with { Hull = 0.3f, HomeHops = 3 }));
        Assert.NotEqual(KeyMoment.PodRescue, First(Fight with { CanRescue = true, Pod = 50, PodDistance = 500 }));   // enemies at the pod
        Assert.DoesNotContain(First(Fight with { HasNanite = true }), new[] { KeyMoment.Duel, KeyMoment.Front });   // a nanite gun cannot fight
    }

    [Fact]
    public void Two_that_take_turns_do_not_flicker()
    {
        var moments = new KeyMoments();
        int changes = 0;
        var last = KeyMoment.None;
        var began = 0.0;
        // The enemy flies in and out of the duel's range twice a second, for five minutes.
        for (int i = 0; i < 600; i++)
        {
            double now = i * Step;
            var kind = moments.Pick(Fight with { FoeDistance = i % 2 == 0 ? 2400 : 2600, Foe = (short)(20 + i % 3) }, now).Kind;
            Assert.NotEqual(KeyMoment.None, kind);
            if (kind == last) continue;
            if (last != KeyMoment.None) Assert.True(now - began >= KeyMoments.MinHold, $"{last} lasted {now - began} s");
            (last, began) = (kind, now);
            changes++;
        }
        Assert.InRange(changes, 1, 12);
    }

    [Fact]
    public void A_small_step_up_changes_nothing_a_great_one_does_and_home_does_not_wait()
    {
        var moments = new KeyMoments();
        Assert.Equal(KeyMoment.Duel, moments.Pick(Fight, 0).Kind);
        for (double t = Step; t < 20; t += Step) Assert.Equal(KeyMoment.Duel, moments.Pick(Fight with { CrossedAleph = false, AlephDistance = 900 }, t).Kind);
        Assert.Equal(KeyMoment.BombRun, moments.Pick(Fight with { Bomber = 40, BomberAtBase = true }, 20).Kind);
        Assert.Equal(KeyMoment.BombRun, moments.Pick(Fight with { Bomber = 40, BomberAtBase = true, HasNova = true, Crowd = 8 }, 22).Kind);   // only begun
        Assert.Equal(KeyMoment.FlightHome, moments.Pick(Fight with { Bomber = 40, BomberAtBase = true, Hull = 0.1f }, 22.5).Kind);
        Assert.Equal(KeyMoment.FlightHome, moments.Pick(new() { Place = PilotPlace.Pod }, 23).Kind);
    }

    [Fact]
    public void Out_of_sight_for_a_blink_is_not_the_end()
    {
        var moments = new KeyMoments();
        moments.Pick(Fight, 0);
        Assert.Equal(KeyMoment.Duel, moments.Pick(Alone, 2).Kind);
        Assert.Equal(KeyMoment.Duel, moments.Pick(Fight, 3).Kind);
        Assert.Equal(KeyMoment.Duel, moments.Pick(Alone, 5).Kind);
        Assert.Equal(KeyMoment.None, moments.Pick(Alone, 7).Kind);
        Assert.Equal(KeyMoment.None, moments.Pick(Fight with { Foes = 1, FoesNear = 1, Wing = 0, Friends = 0 }, 8).Kind);   // and not the same again at once
    }

    [Fact]
    public void No_moment_lasts_for_ever_while_there_is_another()
    {
        var moments = new KeyMoments();
        var seen = new HashSet<KeyMoment>();
        for (double t = 0; t < 400; t += Step) seen.Add(moments.Pick(Fight with { Bomber = 40, BomberHops = 0, BomberDistance = 800 }, t).Kind);
        Assert.Contains(KeyMoment.EscortBomber, seen);
        Assert.Contains(KeyMoment.Duel, seen);

        // With the bomber far away the pilot stays in the battle all the time.
        (moments, seen) = (new KeyMoments(), []);
        for (double t = 0; t < 400; t += Step) seen.Add(moments.Pick(Fight with { Bomber = 40, BomberHops = 0, BomberDistance = 6000 }, t).Kind);
        Assert.Contains(KeyMoment.Duel, seen);
        Assert.Contains(KeyMoment.Front, seen);
        Assert.DoesNotContain(KeyMoment.EscortBomber, seen);
    }

    /// <summary>Forty hours of random battles: somebody is always in the sector, often far away, often too many.</summary>
    [Fact]
    public void While_a_battle_runs_no_gap_reaches_forty_seconds()
    {
        var random = new Random(20261226);
        double longest = 0;
        for (int battle = 0; battle < 200; battle++)
        {
            var moments = new KeyMoments();
            var facts = Alone;
            double lastSeen = 0;
            for (double t = 0; t < 720; t += Step)
            {
                if (random.Next(8) == 0)
                {
                    int friends = random.Next(8), foes = friends == 0 ? random.Next(1, 3) : random.Next(12), near = random.Next(foes + 1);
                    facts = new()
                    {
                        Flying = random.Next(200), Hull = 0.4f + random.NextSingle() * 0.6f, CrossedAleph = random.Next(2) == 0,
                        Friends = friends, Wing = random.Next(friends + 1), Friend = friends > 0 ? (short)30 : (short)-1,
                        Foes = foes, FoesNear = near, Foe = foes > 0 ? (short)20 : (short)-1,
                        FoeDistance = foes == 0 ? float.MaxValue : near > 0 ? 800 + random.Next(3000) : 4000 + random.Next(8000),
                        AlephDistance = random.Next(9000), Bomber = random.Next(6) == 0 ? (short)40 : (short)-1, BomberHops = random.Next(4),
                    };
                    Assert.True(facts.BattleHere);
                }
                if (moments.Pick(facts, t).Kind != KeyMoment.None) lastSeen = t;
                longest = Math.Max(longest, t - lastSeen);
            }
        }
        Assert.InRange(longest, 0, KeyMoments.LongestGap);
    }

    /// <summary>The real match showed it: alone with one friend, "gathering" came every 28 s and went after 3.</summary>
    [Fact]
    public void A_small_moment_lasts_too()
    {
        var moments = new KeyMoments();
        var one = Alone with { Friends = 1, Wing = 1, Friend = 30 };
        double began = -1, ended = 0;
        int times = 0;
        for (double t = 0; t < 600; t += Step)
        {
            bool on = moments.Pick(one, t).Kind == KeyMoment.Gather;
            if (on && began < 0) { began = t; times++; Assert.True(t - ended <= KeyMoments.LongestGap); }
            if (!on && began >= 0) { Assert.InRange(t - began, 30, 41); (began, ended) = (-1, t); }
        }
        Assert.InRange(times, 8, 10);
        Assert.Equal(KeyMoment.None, After(one with { FriendMoves = false }, 60));   // not beside one who stands still
    }

    private static KeyMoment After(MomentFacts facts, double seconds)
    {
        var moments = new KeyMoments();
        for (double t = 0; t < seconds; t += Step) moments.Pick(facts, t);
        return moments.Pick(facts, seconds).Kind;
    }

    [Fact]
    public void On_a_long_way_an_aleph_is_something_to_see_and_does_not_last()
    {
        var mouth = Alone with { AlephDistance = 2000 };
        Assert.Equal(KeyMoment.None, After(mouth, 20));
        Assert.Equal(KeyMoment.FirstAleph, After(mouth, 30));
        Assert.Equal(KeyMoment.None, After(mouth, 60));
        Assert.Equal(KeyMoment.None, After(mouth with { CrossedAleph = false }, 40));
    }

    [Fact]
    public void Every_moment_has_a_short_text()
    {
        foreach (var kind in Enum.GetValues<KeyMoment>().Where(k => k != KeyMoment.None))
            Assert.InRange(KeyMoments.Text(kind).Length, 5, 25);
    }

    [Fact]
    public void It_calls_no_more_than_a_person_would()
    {
        var pace = new CallPace();
        int calls = 0, orders = 0;
        for (double t = 0; t < 600; t += Step)
        {
            if (pace.MayCall((short)(t % 5), t)) calls++;
            if (pace.MayOrder(t)) orders++;
        }
        Assert.InRange(calls, 10, 40);
        Assert.InRange(orders, 5, 14);
        Assert.True(pace.MayCall(22, 700));
        Assert.False(pace.MayCall(22, 700 + CallPace.BetweenCalls));   // the same words again so soon
        Assert.True(pace.MayCall(26, 700 + CallPace.BetweenCalls));
    }

    [Theory]
    [InlineData(1, false, false, false, 9, "fighter")] [InlineData(1, false, true, false, 9, "support")] [InlineData(2, false, true, true, 9, "bomber")]
    [InlineData(2, false, false, true, 2, "fighter")] [InlineData(2, false, false, true, 3, "bomber")] [InlineData(2, true, true, true, 9, "scout")]
    public void The_next_ship_fits_what_it_saw(int sortie, bool crowd, bool bomber, bool known, int friends, string role) =>
        Assert.Equal(role, BotManager.NextRole(sortie, crowd, bomber, known, friends));

    // ---- what it knows ----

    private const short Me = 1, Mate = 3, Foe = 2;
    private static short? _fighter;
    private static short Fighter => _fighter ??= Catalog.RepresentativeCore().HullTypes.Values
        .Where(h => Showcase.ClassifyHull(h) == Showcase.HullRole.Fighter && CombatTargetSelector.ClassifyTargetId(h.HullId) != BotTargetClass.MinerDrone && !Catalog.IsLifepodHull(h.HullId))
        .Min(h => h.HullId);
    private static ServerShipUpdate Pose(short id, Vector3 at) => ServerShipUpdate.FromValues(id, 0, new ControlData(0, 0, 0, 0), 1, at,
        Orientation.Identity, default, [0, 0, 0], 1, 1, 1, 1, 1, 0, 1);

    private static MomentFacts? Look(ConnectionSession session, CallPace? taken = null)
    {
        const BindingFlags hidden = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var type = typeof(BotManager).GetNestedType("ActiveBot", BindingFlags.NonPublic)!;
        var bot = Activator.CreateInstance(type, hidden, null, ["AI pilot", (short)1, "ship", (short)0, (short)0, "combat", 0.0], null)!;
        type.GetField("ShipId", hidden)?.SetValue(bot, Me);
        type.GetProperty("ShipId", hidden)?.SetValue(bot, Me);
        if (taken is not null)
        {
            typeof(BotManager).GetMethod("BeginMoments", hidden)!.Invoke(null, [bot, session.World, session.World.Ships[Me], taken, false]);
            Assert.Same(taken, type.GetField("Calls", hidden)!.GetValue(bot));
        }
        return (MomentFacts?)typeof(BotManager).GetMethod("LookAround", hidden)!.Invoke(null, [bot, session, 10.0]);
    }

    /// <summary>The client's memory holds more than its screen may show: a ship the side lost from sight, one that left, one that died. The
    /// pilot counts none of them.</summary>
    [SkippableFact, Trait("Requires", "Artwork")]
    public void It_knows_no_enemy_that_the_screen_does_not_show()
    {
        Require.Artwork();
        using var session = new ConnectionSession();
        var world = session.World;
        typeof(ClientWorld).GetProperty("MySideId")!.SetValue(world, (short?)0);
        world.Apply(new SetCluster { SectorId = 1, Ship = Pose(Me, default) });
        world.Apply(new ExportShip { ShipId = Me, SideId = 0, HullId = Fighter, CharacterName = "me" });
        world.Apply(new ExportShip { ShipId = Mate, SideId = 0, HullId = Fighter, CharacterName = "mate" });
        world.Apply(new ExportShip { ShipId = Foe, SideId = 1, HullId = Fighter, CharacterName = "foe" });
        world.Apply(new SingleShipUpdate { OidTarget = Mate, Ship = Pose(Mate, new(500, 0, 0)) });
        world.Apply(new SingleShipUpdate { OidTarget = Foe, Ship = Pose(Foe, new(0, 0, -900)) });
        void Spotted(short id, bool yes) => world.Apply(new ShipStatusMessage { ShipId = id, HullId = Fighter, SectorId = 1, StationId = -1, ParentId = -1, Unknown = !yes });
        Spotted(Me, true); Spotted(Mate, true); Spotted(Foe, true);

        var seen = Look(session)!.Value;
        Assert.Equal((1, 1, 1, Foe), (seen.Friends, seen.Foes, seen.FoesNear, seen.Foe));
        Assert.True(seen.Flying < 15 && !seen.CrossedAleph);   // its own launch
        var taken = Look(session, new CallPace())!.Value;      // taken over far from home, in flight
        Assert.True(taken.Flying > 15 && taken.CrossedAleph);

        Spotted(Foe, false);
        Assert.False(world.Ships[Foe].Visible);
        var hidden = Look(session)!.Value;
        Assert.Equal((1, 0, 0, (short)-1), (hidden.Friends, hidden.Foes, hidden.FoesNear, hidden.Foe));
        Assert.Equal(0, hidden.Crowd);

        Spotted(Foe, true);
        world.Apply(new ExportShip { ShipId = Foe, SideId = 1, HullId = Fighter, CharacterName = "foe" });   // as the server shows it again
        world.Apply(new SingleShipUpdate { OidTarget = Foe, Ship = Pose(Foe, new(0, 0, -900)) });
        Assert.Equal(1, Look(session)!.Value.Foes);
        typeof(ShipEntity).GetProperty("IsGone")!.SetValue(world.Ships[Foe], true);
        Assert.Equal(0, Look(session)!.Value.Foes);
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void Without_a_ship_it_waits()
    {
        Require.Artwork();
        using var session = new ConnectionSession();
        Assert.Null(Look(session));
    }
}
