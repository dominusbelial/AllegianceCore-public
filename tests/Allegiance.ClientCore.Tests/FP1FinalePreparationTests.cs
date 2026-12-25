using System.Collections;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>FP1 — the preparation before the final phase must buy the ship it chose. A reserved pilot's dock
/// purchase is the same choice the relaunch order makes (<c>FinalePreparationLoadout</c>), not the pilot's
/// ordinary role; with <c>finale_prearm_minutes</c> = 0 nothing changes.</summary>
public sealed partial class BotFixRegressionTests
{
    private const short Fp1OwnBase = 100, Fp1EnemyBase = 101, Fp1Side = 0, Fp1FighterHull = 15;

    /// <summary>A real session world per pilot: conquest mission, all technology, a civ roster, a wallet, the
    /// side's own garrison as dock and one observed enemy garrison — the deployed combat bot shape
    /// (<c>TechLoadouts = true</c>, role fighter). No server, no TCP, no match.</summary>
    private sealed class PreparationRig : IDisposable
    {
        internal readonly ConnectionSession[] Sessions;
        internal readonly object[] Bots;
        internal readonly BotManager Manager;
        internal readonly DataStationIGC[] Stations;
        internal readonly DataStationTypeIGC Garrison;
        internal readonly double Created;

        internal PreparationRig(ShowcaseFinale.Settings settings, int perSide = 10, long wallet = 1_000_000)
        {
            var core = Catalog.RepresentativeCore();
            Garrison = core.StationTypes.Values.OrderBy(s => s.StationTypeId)
                .First(s => s.Name.Contains("Garrison", StringComparison.OrdinalIgnoreCase));
            Stations = [Station(Fp1OwnBase, Fp1Side, 1) with { StationTypeId = Garrison.StationTypeId },
                Station(Fp1EnemyBase, 1, 4) with { StationTypeId = Garrison.StationTypeId }];
            Sessions = new ConnectionSession[perSide * 2];
            Bots = new object[perSide * 2];
            for (int i = 0; i < Bots.Length; i++)
            {
                short shipId = (short)(i + 1); short side = (short)(i / perSide);
                var cs = Session(true);
                cs.World.Reset();
                cs.World.Apply(new ExportShip { ShipId = shipId, HullId = Fp1FighterHull, SideId = side, CharacterName = "pilot" });
                cs.World.Apply(new SetCluster { Ship = Pose(shipId, 3500), SectorId = 1 });
                cs.World.Apply(new ClusterInfo { Clusters = [new(1, true), new(4, false)], Warps = [new(1, 10), new(10, 4)] });
                cs.World.Apply(new ExportCluster { Cluster = new(0, [0, 1, 0], 0, 0, 0, 1, 0, 0, "Home", "", "", 0, 0, 0, true, false) });
                cs.World.Apply(new MissionDef { DwCookie = 4242, Goals = new() { ConquestPercentage = 90 } });
                cs.World.Apply(new SideTechChange { SideId = side, TtbmDevelopments = core.ComputeRequiredTechUnion().ToBytes() });
                cs.World.Apply(new SideRoster
                {
                    Sides = [new SideRoster.SideRecord(0, CivId: 25, PlayerCount: (short)perSide, "Humans"),
                        new SideRoster.SideRecord(1, CivId: 3, PlayerCount: (short)perSide, "Aliens")],
                });
                foreach (var station in Stations) cs.World.Apply(new ExportStation { Station = station });
                cs.World.Apply(new SetMoney { Money = (int)wallet, ShipId = shipId });
                cs.World.Apply(new DockedNotify { StationId = side == Fp1Side ? Fp1OwnBase : Fp1EnemyBase });
                Sessions[i] = cs;
                var bot = Bot(cs, shipId);
                Set(bot, "Name", $"pilot-{i + 1:D2}");
                Set(bot, "Side", side);
                Set(bot, "TechLoadouts", true);   // BotManager.cs:601 — every deployed combat bot
                Set(bot, "Role", "fighter");
                Set(bot, "Parts", Catalog.NativePreferredLoadout(Fp1FighterHull, "fighter").Parts);
                Set(bot, "CompletedPodCycles", 1);
                DefenseNoSocketSender(bot);
                Bots[i] = bot;
            }
            Manager = Manager(Bots);
            Manager.RegisterFinale(settings, Bots.Select(b => Get<string>(b, "Name")).ToArray(), Stations);
            Created = Get<double>(Get<object>(Bots[0], "Finale"), "Created");
        }

        internal object Plan(short side = Fp1Side) => Get<IDictionary>(Run, "Plans")[side]!;

        internal object Run => Get<object>(Bots[0], "Finale");

        internal void Tick(double elapsed) => Call("UpdateFinales", Manager, Created + elapsed);

        internal void Kill(short side, double elapsed)
        {
            var bot = Bots.First(b => Get<short>(b, "Side") == side);
            Set(bot, "Kills", Get<long>(bot, "Kills") + 1);
            Get<Queue<(double, short)>>(Get<object>(bot, "Finale"), "Kills").Enqueue((Created + elapsed, side));
        }

        /// <summary>The final phase itself: maturity, five kills, the trigger at 30 minutes.</summary>
        internal void Mature() { for (int i = 0; i < 5; i++) Kill(Fp1Side, 1800); Tick(1800); }

        /// <summary>The real dock purchase of one docked pilot, the production BUY_LOADOUT sender replaced by a
        /// recorder (the P656 idiom).</summary>
        internal static List<(short Hull, bool Launch, IReadOnlyList<ExpandedPartData> Parts)> Buy(object bot,
            ConnectionSession cs, double now)
        {
            Set(bot, "PodDocked", true);
            var buys = new List<(short Hull, bool Launch, IReadOnlyList<ExpandedPartData> Parts)>();
            Action<short, bool, IReadOnlyList<ExpandedPartData>> send = (h, l, p) => buys.Add((h, l, p));
            Call("RelaunchDockedPod", null, bot, cs, now, send);
            return buys;
        }

        public void Dispose() { foreach (var cs in Sessions) cs.Dispose(); }
    }

    private static ShowcaseFinale.Settings Fp1Prearm(double prearm = 2, bool earlyStrikes = false)
        => new(AfterMinutes: 30, Side: "both", Bombers: 12, PrearmMinutes: prearm, EarlyStrikes: earlyStrikes);

    /// <summary>The arm's own hull (SelectFinaleLoadout) for this rig's target.</summary>
    private static ShowcaseFinale.StrikeLoadout Fp1StrikeLoadout(PreparationRig rig)
    {
        var core = Catalog.RepresentativeCore();
        var target = core.StationTypes[Get<short>(rig.Plan(), "TargetTypeId")];
        return (ShowcaseFinale.StrikeLoadout)Call("SelectFinaleLoadout", null, rig.Bots[0], target)!;
    }

    /// <summary>The loadout the pilot's ordinary role would buy at this dock — the pre-FP1 purchase.</summary>
    private static TechLoadoutSelector.Selection? Fp1UsualLoadout(PreparationRig rig, int index)
    {
        var bot = rig.Bots[index];
        var shop = (BotManager.LoadoutShop?)Call("CurrentLoadoutShop", null, rig.Sessions[index],
            Get<short>(bot, "Side"), Get<short>(bot, "ShipId"));
        return shop is null ? null
            : (TechLoadoutSelector.Selection?)Call("PickTechLoadout", null, shop, Showcase.HullRole.Fighter);
    }

    // The granted part list is joined into a string so purchase records compare by value.
    private static List<(short Hull, bool Launch, string Parts)> Fp1Buys(PreparationRig rig, int count, double at)
    {
        var buys = new List<(short Hull, bool Launch, string Parts)>();
        for (int i = 0; i < count; i++)
        {
            var buy = Assert.Single(PreparationRig.Buy(rig.Bots[i], rig.Sessions[i], at + 5 * i));
            buys.Add((buy.Hull, buy.Launch, string.Join(",", buy.Parts.Select(p => p.PartId))));
        }
        return buys;
    }

    [SkippableTheory]
    [InlineData(2)]
    [InlineData(0)]
    public void FP1_The_dock_keeps_the_ship_the_preparation_chose(int prearm)
    {
        Require.Artwork(); using var reads = new DefenseLiveReads();
        using var rig = new PreparationRig(Fp1Prearm(prearm));
        var core = Catalog.RepresentativeCore();
        var strike = Fp1StrikeLoadout(rig);
        Assert.Equal((short)23, strike.HullId);             // the arm's own hull in this corpus
        rig.Tick(1680);                                     // 28 minutes: the preparation, not the 30-minute arm
        bool open = Get<double?>(rig.Plan(), "PrearmAt") is not null;
        Assert.Equal(prearm > 0, open);                     // FinalePrearmDue: 0 = the window never opens
        Assert.Equal(prearm > 0 ? 10 : 0, rig.Bots.Take(10).Count(b => Get<bool>(b, "FinaleBomberReserved")));
        var usual = Fp1UsualLoadout(rig, 0);
        Assert.NotNull(usual);
        Assert.NotEqual(strike.HullId, usual!.HullId);      // the ordinary path re-picked a different ship before FP1
        int boughtStrike = 0, boughtUsual = 0;
        for (int i = 0; i < 10; i++)
        {
            var bot = rig.Bots[i]; var cs = rig.Sessions[i];
            Set(bot, "PodDocked", true);
            Call("PrepareFinaleRelaunch", null, bot, rig.Created + 1681);   // the preparation's own choice
            Assert.Equal(open ? strike.HullId : Fp1FighterHull, Get<short>(bot, "HullId"));
            var buy = Assert.Single(PreparationRig.Buy(bot, cs, rig.Created + 1681 + 5 * i));
            Assert.True(buy.Launch);
            Assert.Equal(Get<IReadOnlyList<ExpandedPartData>>(bot, "Parts").ToArray(), buy.Parts.ToArray());
            if (buy.Hull == strike.HullId) boughtStrike++;
            if (buy.Hull == usual.HullId) boughtUsual++;
            Assert.Equal(Showcase.HullRole.Bomber == Showcase.ClassifyHull(core.HullTypes[buy.Hull]), open);
        }
        Assert.Equal(prearm > 0 ? 10 : 0, boughtStrike);
        Assert.Equal(prearm > 0 ? 0 : 10, boughtUsual);
    }

    [SkippableFact]
    public void FP1_A_pilot_knows_what_the_dock_sold_while_the_launch_is_pending()
    {
        Require.Artwork(); using var reads = new DefenseLiveReads();
        using var rig = new PreparationRig(Fp1Prearm() with { GatherSeconds = 150, ResonatorEvery = 1 });
        rig.Tick(1680);
        var bot = rig.Bots[0];
        var buy = Assert.Single(PreparationRig.Buy(bot, rig.Sessions[0], rig.Created + 1681));
        Assert.Contains(buy.Parts, p => BotManager.Resonator(Catalog.RepresentativeCore(), p.PartId) is not null);
        for (int tick = 1; tick < 4; tick++) Call("DrivePodHome", rig.Manager, bot, rig.Sessions[0], rig.Created + 1681 + tick);
        Assert.Equal(buy.Hull, Get<short>(bot, "HullId"));   // the plan's own ship came back here, and nobody fired a resonator
        Assert.Equal(buy.Parts.ToArray(), Get<IReadOnlyList<ExpandedPartData>>(bot, "Parts").ToArray());
        Assert.True((bool)Call("CarriesResonator", null, bot)!);
    }

    [SkippableFact]
    public void FP1_One_short_of_the_price_falls_back_to_the_ordinary_ship_as_before()
    {
        Require.Artwork(); using var reads = new DefenseLiveReads();
        using var prepared = new PreparationRig(Fp1Prearm());
        var strike = Fp1StrikeLoadout(prepared);
        using var poor = new PreparationRig(Fp1Prearm(), wallet: strike.Price - 1);
        using var off = new PreparationRig(Fp1Prearm(prearm: 0), wallet: strike.Price - 1);
        poor.Tick(1680);
        off.Tick(1680);
        Assert.NotNull(Get<double?>(poor.Plan(), "PrearmAt"));
        // The gate itself: the strike is chosen at its price and refused one unit short of it.
        var bot = poor.Bots[0];
        var shop = new BotManager.LoadoutShop(25, poor.Garrison.StationTypeId,
            Catalog.RepresentativeCore().ComputeRequiredTechUnion(), strike.Price);
        var fit = (TechLoadoutSelector.Selection?)Call("PickFinalePreparationFit", null, bot, shop);
        Assert.NotNull(fit);
        Assert.Equal(strike.HullId, fit!.HullId);
        Assert.Null(Call("PickFinalePreparationFit", null, bot, shop with { Budget = strike.Price - 1 }));
        Assert.Null(Call("PickFinalePreparationFit", null, off.Bots[0], shop));   // prearm 0: the gate is dead
        // Through the real purchase path a wallet one short of the price buys exactly what it buys with the
        // preparation off (the path before this change), and never the finale hull.
        var poorBuys = Fp1Buys(poor, 10, poor.Created + 1681);
        var offBuys = Fp1Buys(off, 10, off.Created + 1681);
        Assert.Equal(offBuys, poorBuys);
        Assert.DoesNotContain(poorBuys, b => b.Hull == strike.HullId);
    }

    [SkippableFact]
    public void FP1_Both_options_on_leave_MA034s_early_strike_choice_in_charge()
    {
        Require.Artwork(); using var reads = new DefenseLiveReads();
        using var rig = new PreparationRig(Fp1Prearm(earlyStrikes: true));
        var strike = Fp1StrikeLoadout(rig);
        rig.Tick(1680);
        var plan = rig.Plan();
        Assert.NotNull(Get<double?>(plan, "PrearmAt"));
        var target = Catalog.RepresentativeCore().StationTypes[Get<short>(plan, "TargetTypeId")];
        var prepared = (ShowcaseFinale.StrikeLoadout?)Call("SelectEarlyLoadout", null, rig.Bots[0], target, null);
        Assert.NotNull(prepared);                            // MA-034's own ranking, not the arm's hull
        Assert.NotEqual(strike.HullId, prepared!.HullId);
        foreach (var buy in Fp1Buys(rig, 10, rig.Created + 1681))
        {
            // MA-034's dock gate is tried first (BotManager.TechLoadouts.cs:220) and the preparation makes the
            // same choice, so the early strike's ship wins with both options on.
            Assert.Equal(prepared.HullId, buy.Hull);
            Assert.NotEqual(strike.HullId, buy.Hull);
        }
    }

    [SkippableFact]
    public void FP1_After_the_final_phase_starts_the_purchases_are_the_old_ones()
    {
        Require.Artwork(); using var reads = new DefenseLiveReads();
        using var prepared = new PreparationRig(Fp1Prearm());
        using var plain = new PreparationRig(Fp1Prearm(prearm: 0));
        var strike = Fp1StrikeLoadout(prepared);
        prepared.Mature();
        plain.Mature();
        Assert.NotNull(Get<double?>(prepared.Run, "TriggeredAt"));
        Assert.NotNull(Get<double?>(plain.Run, "TriggeredAt"));
        var preparedBuys = Fp1Buys(prepared, 10, prepared.Created + 1801);
        var plainBuys = Fp1Buys(plain, 10, plain.Created + 1801);
        Assert.Equal(plainBuys, preparedBuys);              // the change is dead once the finale is armed
        Assert.All(preparedBuys, b => Assert.Equal(strike.HullId, b.Hull));   // the arm's own hull, as before
    }
}
