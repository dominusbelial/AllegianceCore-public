using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1155 — bot probe placement. The scanner probe's coverage is the live
/// probe's own detection sphere (native <c>IprobeIGC::InScannerRange</c>,
/// <c>Igc/probeigc.h:163-189</c>: <c>ScannerRange · targetSignature · sideScanRange
/// / targetSideSignature</c>), not a fraction of the launcher's range as the old
/// <c>0.15 × ScannerRange</c> spacing assumed — with the shipped EWS probe
/// (ExpendableProbes.csv id 22: SCAN RANGE 500, LIFE SPAN 3600 s) that spacing
/// was 75 u, so nearly every drop counted as "uncovered" and probes piled up for
/// their native hour-long lifespan (<c>Igc/probeigc.cpp:133,335-338</c>).
/// The bot now also honours a live-probe budget per bot and per side per sector.
/// These drive the real production law (<c>BotManager.MaybeUseDispensers</c>)
/// against wire-applied worlds, without TCP.
/// </summary>
public sealed partial class BotFixRegressionTests
{
    private static void Probe(ClientWorld world, short id, short side, short sector, float x,
        short launcher = 0, short typeId = 22) =>
        world.Apply(new ExportProbe
        {
            Probe = new() { ProbeId = id, ProbetypeId = typeId, SideId = side, ClusterId = sector, P0 = new Vector3(x, 0, 0), ShipId = launcher },
        });

    private static void MoveBot(ClientWorld world, short id, float x, short sector = 1) =>
        world.Apply(new SetCluster { Ship = Pose(id, x), SectorId = sector });

    [Fact]
    public void P1155_Pure_coverage_and_budget_rules_match_the_native_coverage_radius()
    {
        // Probe 22 (EWS Probe 1) scans 500 u → 0.8 × 500 = 400 u of coverage.
        Assert.Equal(400f, Showcase.ProbeCoverageRadius(500f), 3);
        Assert.True(Showcase.ProbeCovers(399f, 500f));
        Assert.False(Showcase.ProbeCovers(400f, 500f));       // strictly inside, like InScannerRange's r² test
        Assert.False(Showcase.ProbeCovers(600f, 500f));
        // Probe 16 (EWS Probe 3) scans 700 u → 560 u.
        Assert.Equal(560f, Showcase.ProbeCoverageRadius(700f), 3);
        // Budget: covered never drops; a bot at its 2-probe cap never drops; a
        // side at its 4-probe sector cap never drops.
        Assert.False(Showcase.ProbeDropAllowed(covered: true, liveProbesOfBot: 0, liveProbesOfSector: 0));
        Assert.True(Showcase.ProbeDropAllowed(covered: false, liveProbesOfBot: 1, liveProbesOfSector: 3));
        Assert.False(Showcase.ProbeDropAllowed(covered: false, liveProbesOfBot: Showcase.MaxLiveProbesPerBot, liveProbesOfSector: 0));
        Assert.False(Showcase.ProbeDropAllowed(covered: false, liveProbesOfBot: 0, liveProbesOfSector: Showcase.MaxLiveProbesPerSectorPerSide));
        Assert.Equal(2, Showcase.MaxLiveProbesPerBot);
        Assert.Equal(4, Showcase.MaxLiveProbesPerSectorPerSide);
    }

    [SkippableFact]
    public void P1155_Probe_inside_a_live_probes_coverage_is_not_dropped_outside_it_is()
    {
        Require.Artwork(); using var cs = Session(); var bot = Bot(cs);
        SC4Inventory(cs, new ExpandedPartData(81, 2, 0, 240));
        Set(bot, "TargetSector", (short?)1);
        Set(bot, "Role", "Scout");

        // A teammate probe 300 u away covers the bot's spot (300 < 0.8 × 500):
        // dropping a second probe there would only duplicate its sphere.
        Probe(cs.World, 90, 0, 1, 300, launcher: 40);
        SC4Use(bot, cs, 10);
        Assert.Equal(double.NegativeInfinity, Get<double>(bot, "LastProbeAt"));

        // The same probe at 600 u leaves the bot's spot outside every owned
        // coverage sphere → the drop law fires.
        cs.World.Apply(new ProbeDestroyed { ProbeId = 90 });
        Probe(cs.World, 91, 0, 1, 600, launcher: 40);
        SC4Use(bot, cs, 20);
        Assert.Equal(20, Get<double>(bot, "LastProbeAt"));
    }

    [SkippableFact]
    public void P1155_Per_bot_probe_budget_stops_further_drops_until_one_is_gone()
    {
        Require.Artwork(); using var cs = Session(); var bot = Bot(cs);
        SC4Inventory(cs, new ExpandedPartData(81, 5, 0, 240));
        Set(bot, "TargetSector", (short?)1);
        Set(bot, "Role", "Scout");
        MoveBot(cs.World, 1, 8000);                          // the bot flies far from its probes

        // Two real drops fill the bot's own budget (the law records the hull it
        // deployed from, so a later respawn cannot refresh the budget).
        SC4Use(bot, cs, 10);
        Assert.Equal(10, Get<double>(bot, "LastProbeAt"));
        Probe(cs.World, 90, 0, 1, 0, launcher: 1);
        SC4Use(bot, cs, 20);
        Assert.Equal(20, Get<double>(bot, "LastProbeAt"));
        Probe(cs.World, 91, 0, 2, 0, launcher: 1);           // another sector still counts
        Assert.Contains((short)1, Get<HashSet<short>>(bot, "ProbeLaunchers"));

        SC4Use(bot, cs, 30);
        Assert.Equal(20, Get<double>(bot, "LastProbeAt"));   // budget spent → no drop

        // A respawn re-allocates the ship id and clears the drop pacing; the
        // budget must still count the probes the earlier hull launched.
        Set(bot, "ShipId", (short)2);
        typeof(ClientWorld).GetProperty("MyShipId", Fields)!.SetValue(cs.World, (short?)2);
        Seat(cs.World, 2, sector: 1, x: 8000);
        SC4Inventory(cs, new ExpandedPartData(81, 5, 0, 240));   // the new hull's accepted loadout
        Call("ResetNewLife", null, bot, 40.0, false);
        SC4Use(bot, cs, 50);
        Assert.Equal(double.NegativeInfinity, Get<double>(bot, "LastProbeAt"));

        // One probe gone → one slot free → the next eligible tick drops.
        cs.World.Apply(new ProbeDestroyed { ProbeId = 90 });
        SC4Use(bot, cs, 60);
        Assert.Equal(60, Get<double>(bot, "LastProbeAt"));
    }

    [SkippableFact]
    public void P1155_Per_side_sector_budget_stops_probe_stacking()
    {
        Require.Artwork(); using var cs = Session(); var bot = Bot(cs);
        SC4Inventory(cs, new ExpandedPartData(81, 5, 0, 240));
        Set(bot, "TargetSector", (short?)1);
        Set(bot, "Role", "Scout");

        // Four own-side scouting probes watched by teammates already fill the
        // sector budget (all far outside coverage, none launched by this bot).
        for (short i = 0; i < Showcase.MaxLiveProbesPerSectorPerSide; i++)
            Probe(cs.World, (short)(40 + i), 0, 1, 5000 + 100 * i, launcher: (short)(41 + i));
        SC4Use(bot, cs, 10);
        Assert.Equal(double.NegativeInfinity, Get<double>(bot, "LastProbeAt"));

        // The same side's probe in ANOTHER sector does not consume this sector's
        // budget (already full here, so still no drop) …
        Probe(cs.World, 50, 0, 2, 9000, launcher: 60);
        SC4Use(bot, cs, 20);
        Assert.Equal(double.NegativeInfinity, Get<double>(bot, "LastProbeAt"));

        // … but the sector is released as soon as one of its probes dies.
        cs.World.Apply(new ProbeDestroyed { ProbeId = 43 });
        SC4Use(bot, cs, 30);
        Assert.Equal(30, Get<double>(bot, "LastProbeAt"));
    }

    [SkippableFact]
    public void P1155_Simulated_forty_five_minutes_keep_the_bot_probe_count_bounded()
    {
        Require.Artwork(); using var cs = Session(); var bot = Bot(cs);
        SC4Inventory(cs, new ExpandedPartData(81, 30, 0, 240));
        Set(bot, "TargetSector", (short?)1);
        Set(bot, "Role", "Scout");
        DefenseEnemy(cs.World, 9, 15, 1500);                  // contested sector: the drop gate holds

        // 45 simulated minutes at 1 s ticks with a scout flying 200 u/s. Every
        // drop the law fires is echoed back as the server's EXPORT(probe) would
        // (same side/sector/launcher/type), so the live-probe set the law reads
        // is the real one. A 3600 s lifespan never expires inside the run.
        short nextProbeId = 100;
        int dropped = 0;
        double last = double.NegativeInfinity;
        for (int second = 0; second <= 45 * 60; second++)
        {
            double now = second;
            MoveBot(cs.World, 1, 200f * second);
            SC4Use(bot, cs, now);
            double at = Get<double>(bot, "LastProbeAt");
            if (at == last) continue;
            last = at;
            dropped++;
            Assert.True(dropped <= Showcase.MaxLiveProbesPerBot,
                $"probe drops grew past the per-bot budget: {dropped} at t={now}s");
            Probe(cs.World, nextProbeId++, 0, 1, 200f * second, launcher: 1);
        }

        // Bounded, not linear: the old 0.15 × range spacing (~337 drops in this
        // run) is gone; the bot stops at its own two-probe budget.
        Assert.Equal(Showcase.MaxLiveProbesPerBot, dropped);
        Assert.True(cs.World.Probes.Count <= Showcase.MaxLiveProbesPerBot,
            $"live probes: {cs.World.Probes.Count}");
    }
}
