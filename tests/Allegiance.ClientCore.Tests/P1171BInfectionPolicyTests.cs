using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Server;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>P1171b — the rules of the infection bots, without a game around them.</summary>
public sealed class P1171BInfectionPolicyTests(ITestOutputHelper output)
{
    private static InfectionRetreat.View Infected(int percent = 60) => new(percent, Cures: true, Striking: false,
        InfectedSeconds: 10, TravelSeconds: 20, Hull: .7, HullLoss: 0, PercentGain: 0);

    [Fact]
    public void The_switch_is_on_by_default_and_reads_the_infecting_guns()
    {
        var plain = InfectionBotOptions.Read(_ => null);
        Assert.True(plain.Enabled);
        Assert.Equal([(short)1010], plain.InfectingParts);
        var off = InfectionBotOptions.Read(name => name == "ALLEGIANCE_BOT_INFECTION" ? "0" : "7, 9");
        Assert.False(off.Enabled);
        Assert.Equal([(short)7, (short)9], off.InfectingParts.Order());
        Assert.Throws<ArgumentException>(() => InfectionBotOptions.Read(n => n == "ALLEGIANCE_BOT_INFECTION" ? "yes" : null));
        Assert.Throws<ArgumentException>(() => InfectionBotOptions.Read(n => n == "ALLEGIANCE_BOT_INFECTING_PARTS" ? "lance" : null));
    }

    [Theory]
    [InlineData(1, InfectionAnswer.Healthy)] [InlineData(49, InfectionAnswer.Healthy)]
    [InlineData(50, InfectionAnswer.Dock)] [InlineData(95, InfectionAnswer.Dock)]
    public void A_half_infected_bot_docks(int percent, object expected) =>
        Assert.Equal(expected, InfectionRetreat.Decide(Infected(percent)));

    [Fact]
    public void It_fights_on_where_docking_does_not_help()
    {
        Assert.Equal(InfectionAnswer.CannotCure, InfectionRetreat.Decide(Infected() with { Cures = false }));
        Assert.Equal(InfectionAnswer.NoStation, InfectionRetreat.Decide(Infected() with { TravelSeconds = double.PositiveInfinity }));
        // 15 % of hull a second and four seconds of it: 70 % is enough, 50 % is not.
        Assert.Equal(InfectionAnswer.Dock, InfectionRetreat.Decide(Infected() with { HullLoss = .15 }));
        Assert.Equal(InfectionAnswer.WouldDie, InfectionRetreat.Decide(Infected() with { HullLoss = .15, Hull = .5 }));
        Assert.Equal(InfectionAnswer.WouldDie, InfectionRetreat.Decide(Infected() with { PercentGain = 10 }));
        // The same fire beside the station: it is home in a second.
        Assert.Equal(InfectionAnswer.Dock, InfectionRetreat.Decide(Infected() with { HullLoss = .15, Hull = .5, TravelSeconds = 1 }));
    }

    [Fact]
    public void One_touch_ends_no_strike()
    {
        var touched = Infected() with { Striking = true, InfectedSeconds = 0 };
        Assert.Equal(InfectionAnswer.KeepStrike, InfectionRetreat.Decide(touched));
        Assert.Equal(InfectionAnswer.KeepStrike, InfectionRetreat.Decide(touched with { Percent = 90, InfectedSeconds = 2.9 }));
        Assert.Equal(InfectionAnswer.Dock, InfectionRetreat.Decide(touched with { InfectedSeconds = 3 }));
        Assert.Equal(InfectionAnswer.Dock, InfectionRetreat.Decide(touched with { Striking = false }));
    }

    [Fact]
    public void The_estimate_follows_the_servers_rule_from_outside()
    {
        var sight = new InfectionSight();
        sight.Hit(9, 1, 0);                      // never seen: nothing to compare the hull with
        sight.See(9, 15, 1, 0);
        Assert.Equal(0, sight.Of(9, 0).Level);
        sight.See(9, 15, .9f, 1);                // the hull went down first, the hit arrives after it
        sight.Hit(9, 1, 1.1);
        sight.See(9, 15, .9f, 1.2);
        Assert.Equal(.2, sight.Of(9, 1.2).Level, 3);
        Assert.Equal(.2, sight.Of(9, 4.2).Level, 3);
        Assert.Equal(.1, sight.Of(9, 10.2).Level, 3);   // three seconds, then a sixtieth a second
        Assert.Equal(0, sight.Of(9, 30).Level);
        sight.Hit(9, 1, 31);
        sight.See(9, 15, .6f, 31.1);
        Assert.Equal(.6, sight.Of(9, 500).Level, 3);    // from half on it holds
        sight.Forget(9);
        Assert.Equal(0, sight.Of(9, 500).Level);
        sight.See(9, 15, 1, 501); sight.Hit(9, 1, 501); sight.See(9, 15, .5f, 501.1);
        sight.See(9, 16, .4f, 502);                     // another hull is another ship
        Assert.Equal(0, sight.Of(9, 502).Level);
    }

    [Fact]
    public void Only_hull_lost_to_lances_counts()
    {
        var sight = new InfectionSight();
        sight.See(9, 15, 1, 0);
        sight.See(9, 15, .8f, 1);                               // nobody saw a hit
        Assert.Equal(0, sight.Of(9, 1).Level);
        sight.Hit(9, 0, 2.5); sight.See(9, 15, .7f, 2.5);           // another gun
        Assert.Equal(0, sight.Of(9, 3).Level);
        sight.Hit(9, .5, 4); sight.See(9, 15, .6f, 4);          // a shooter with one Lance and one other gun
        Assert.Equal(.1, sight.Of(9, 4).Level, 3);
        sight.See(8, 15, 1, 0); sight.Hit(8, 1, 1, most: .08);   // a missile in the same moment: the Lance took 8 % at most
        sight.See(8, 15, .2f, 1);
        Assert.Equal(.16, sight.Of(8, 1).Level, 3);
        sight.See(8, 15, .1f, 1.2);                              // and that hit is used up
        Assert.Equal(.16, sight.Of(8, 1.2).Level, 3);
    }

    /// <summary>How good is the estimate? A thousand made-up fights of one to ten seconds: the real meter of the server beside what an observer
    /// works out from the hits and the visible hull (240 steps, late by up to a quarter of a second). Half of the
    /// shooters mix a Lance with an ordinary gun, whose shots look the same from outside.</summary>
    [Theory]
    [InlineData(1.0, .01, .02)]
    [InlineData(0.5, .10, .22)]
    public void The_estimate_is_close_when_every_gun_is_a_Lance(double lances, double meanAtMost, double nineInTenAtMost)
    {
        var random = new Random(1171);
        var errors = new List<double>();
        for (int fight = 0; fight < 1000; fight++)
        {
            var sight = new InfectionSight();
            double hull = 1, level = 0, lastHit = 0, now = 0, seen = 1, length = 1 + 9 * random.NextDouble();   // stopped at any level, not only at full
            sight.See(9, 15, 1, 0);
            var late = new Queue<(double At, double Hull)>();
            for (; now < length && hull > .1 && level < 1; now += .1)
            {
                if (random.NextDouble() < .15)
                {
                    double lost = .02 + .03 * random.NextDouble();
                    bool lance = random.NextDouble() < lances;
                    hull -= lost;
                    if (lance)
                    {
                        if (level < .5 && now - lastHit > 3) level = Math.Max(0, level - (now - lastHit - 3) / 60);
                        level = Math.Min(1, level + lost / InfectionSight.FullAtHullShare);
                        lastHit = now;
                    }
                    sight.Hit(9, lances, now, most: .075);
                }
                late.Enqueue((now + .25 * random.NextDouble(), hull));
                while (late.TryPeek(out var next) && next.At <= now) seen = late.Dequeue().Hull;
                sight.See(9, 15, (float)(Math.Floor(seen * 240) / 240), now);
            }
            for (int i = 0; i < 5; i++) sight.See(9, 15, (float)(Math.Floor(hull * 240) / 240), now + i * .1);
            double truth = level < .5 ? Math.Max(0, level - Math.Max(0, now - lastHit - 3) / 60) : level;
            errors.Add(Math.Abs(sight.Of(9, now).Level - truth));
        }
        errors.Sort();
        output.WriteLine($"lance share {lances}: mean error {errors.Average():P1}, nine in ten within {errors[900]:P1}, worst {errors[^1]:P1}");
        Assert.InRange(errors.Average(), 0, meanAtMost);
        Assert.InRange(errors[900], 0, nineInTenAtMost);
    }

    /// <summary>The numbers the driver assumes are the server's defaults. When those change, so must these.</summary>
    [Fact]
    public void The_assumed_numbers_are_the_servers_defaults()
    {
        var rules = new ZombieModeConfig();
        Assert.Equal(InfectionSight.FullAtHullShare, rules.FullAtHullShare);
        Assert.Equal(InfectionSight.HoldAtLevel, rules.HoldAtLevel);
        Assert.Equal(InfectionSight.FadeDelaySeconds, rules.FadeDelaySeconds);
        Assert.Equal(InfectionSight.FadeSeconds, rules.FadeSeconds);
        Assert.Equal(rules.InfectingPartIds.Order(), InfectionBotOptions.Read(_ => null).InfectingParts.Order());
    }

    private static InfectionHunt.Victim Victim(short id, double level, float hull = .8f, float distance = 500, int chasers = 0) =>
        new(id, level, hull, distance, chasers, Cap: 4);

    [Fact]
    public void The_hive_finishes_the_fullest_victim_and_spreads_out()
    {
        Assert.Equal((short)2, InfectionHunt.Pick([Victim(1, .3), Victim(2, .6), Victim(3, 0)], null));
        Assert.Equal((short)1, InfectionHunt.Pick([Victim(1, .5), Victim(2, .6)], 1));                 // loyal to a victim nearly as good
        Assert.Equal((short)2, InfectionHunt.Pick([Victim(1, .3), Victim(2, .6)], 1));
        Assert.Equal((short)2, InfectionHunt.Pick([Victim(1, .3), Victim(2, .3, distance: 100)], null));
        Assert.Null(InfectionHunt.Pick([Victim(1, 0), Victim(2, .04)], null));                          // the first touch is no chase
        Assert.Null(InfectionHunt.Pick([Victim(1, .4, hull: .2f)], null));                              // dies before it fills
        Assert.Equal((short)1, InfectionHunt.Pick([Victim(1, .85, chasers: 1), Victim(2, .3)], null));
        Assert.Equal((short)2, InfectionHunt.Pick([Victim(1, .85, chasers: 2), Victim(2, .3)], null));  // two are enough for the rest
        Assert.Null(InfectionHunt.Pick([Victim(1, .5, chasers: 4)], null));                             // the ordinary cap
    }

    [Theory]
    [InlineData(1, 0, 0, .3, .8, null)]
    [InlineData(19.9, 0, 0, .3, .8, null)]
    [InlineData(20, 0, 0, .3, .8, "no hit for 20 s")]
    [InlineData(1, 5, 0, .3, .8, "lost sight")]
    [InlineData(1, 0, 11.9, .3, .8, null)]
    [InlineData(1, 0, 12, .9, .8, "too long near their base")]
    [InlineData(1, 0, 0, .04, .8, "faded")]
    [InlineData(1, 0, 0, .3, .3, "too little hull left to fill it")]
    public void A_chase_ends(double sinceHit, double unseen, double nearBase, double level, float hull, string? why) =>
        Assert.Equal(why, InfectionHunt.GiveUp(sinceHit, unseen, nearBase, level, hull));

    [Fact]
    public void Lances_alone_while_the_meter_can_fill_and_no_shield_is_in_the_way()
    {
        Assert.False(InfectionHunt.LancesOnly(0, 1, .8f));    // every gun on the shield
        Assert.True(InfectionHunt.LancesOnly(0, 1, .05f));
        Assert.True(InfectionHunt.LancesOnly(.3, .8f, .8f));  // begun: the shield came back, the hull is still wanted
        Assert.False(InfectionHunt.LancesOnly(.3, .3f, 0));   // cannot fill any more
    }

    [Fact]
    public void The_trigger_leaves_the_other_guns_alone()
    {
        var lances = new HashSet<short> { 1010 };
        Assert.Equal(ShipControlState.AllWeapons, InfectionHunt.Trigger([(1010, 0), (1010, 1)], lances));
        Assert.Equal(ShipControlState.OneWeapon | 1, InfectionHunt.Trigger([(3, 0), (1010, 1)], lances));
        Assert.Equal(ShipControlState.OneWeapon, InfectionHunt.Trigger([(1010, 0), (3, 1)], lances));
    }

    [Fact]
    public void An_easy_hive_bot_misses_and_a_normal_one_aims_as_before()
    {
        var aim = new Vector3(0, 0, -1);
        Assert.Equal(0, InfectionHunt.AimError(10, 1));
        Assert.Equal(0, InfectionHunt.AimError(10, 1.5f));
        Assert.Equal(aim, InfectionHunt.Wander(aim, 500, 0, 3, 7));
        float easy = InfectionHunt.AimError(10, .55f);
        int misses = 0;
        for (int i = 0; i < 1000; i++)
        {
            var strayed = InfectionHunt.Wander(aim, 500, easy, i * .1, 7);
            Assert.Equal(1, strayed.Length(), 4);
            if ((strayed * (500 / -strayed.Z) - aim * 500).Length() > 10) misses++;
        }
        output.WriteLine($"easy: aim beside a 10 m ship {misses / 10.0:F0} % of the time");
        Assert.InRange(misses, 400, 900);
    }
}
