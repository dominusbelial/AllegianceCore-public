using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

public class P728CommanderTests
{
    private static InvestmentBucket View(Bucket b) => new(b.Id, b.ItemType, b.Name, b.Price, b.TimeToBuild,
        b.HullIdDrone, b.DroneType?.DroneTypeId ?? -1, b.Development?.DevelopmentId ?? -1, b.StationType?.StationTypeId ?? -1);

    [SkippableFact]
    public void Investment_buyability_matches_authoritative_side_for_every_civilization_and_tech_change()
    {
        Require.Artwork();
        var core = CatalogCore();
        var map = MissionMap.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "m2xspiderw.igc")));
        int checkedBuckets = 0;
        foreach (var civ in core.Civilizations.Values)
        {
            var mission = Mission.Assemble(core, map, [new SideSpec(0, "human", civ.CivilizationId)], new NullIgcSite());
            var side = mission.Sides[0];
            var stations = mission.Sectors.SelectMany(s => s.StationRuntimes).Where(s => s.SideId == 0).Select(s => s.Type).ToArray();
            var initial = side.DevelopmentTechs;
            foreach (var mask in new[] { initial, core.Developments.Values.Aggregate(initial, (mask, d) => mask.Or(TechTreeBitMask.FromBytes(d.TtbmEffects))) })
            {
                side.DevelopmentTechs = mask;
                foreach (var b in side.Buckets)
                {
                    Assert.Equal(side.CanBuy(b), InvestmentTechGates.CanBuy(core, View(b), mask, stations));
                    checkedBuckets++;
                }
            }
        }
        Assert.True(checkedBuckets > 1000);
    }

    private static StaticCore CatalogCore() => StaticCore.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "PCore001.igc")));

    [Fact]
    public void Native_predecessors_hide_later_attribute_levels_until_completion_and_show_all_preserves_gates()
    {
        var gas = Enumerable.Repeat(1f, 25).ToArray(); gas[0] = 1.1f;
        var first = new DataDevelopmentIGC(100, 10, "", "", "speed 1", "", 0, new byte[50], new byte[50], gas, 10, 0);
        var second = first with { DevelopmentId = 11, Price = 200, Name = "speed 2" };
        var developments = new Dictionary<short, DataDevelopmentIGC> { [10] = first, [11] = second };
        InvestmentBucket Def(DataDevelopmentIGC d, short id) => new(id, BucketItemType.BitDevelopment, d.Name, d.Price, d.TimeToBuild, -1, -1, d.DevelopmentId, -1);
        var defs = new[] { Def(first, 2), Def(second, 3) };
        var predecessors = InvestmentTechGates.Predecessors(developments, defs);
        Assert.Equal((short)2, predecessors[3]);
        var current = defs[1];
        var previous = defs[0];
        var before = new InvestmentPaneModel(defs, null, true, true, 100000, predecessors: predecessors);
        Assert.DoesNotContain(current, before.Items);
        var funded = new Dictionary<short, ClientWorld.BucketFunding> { [previous.Id] = new(previous.Price, previous.TimeToBuildSec * 1000L) };
        var after = new InvestmentPaneModel(defs, funded, true, true, 100000, predecessors: predecessors);
        Assert.Contains(current, after.Items);
        var locked = new InvestmentPaneModel(defs, null, true, true, 100000, showAll: true, canBuy: _ => false, predecessors: predecessors);
        Assert.Contains(current, locked.Items);
        Assert.False(locked.CanInvest(current));
    }

    [Theory]
    [InlineData(-1, false)] [InlineData(0, true)] [InlineData(1, true)]
    [InlineData(2, false)] [InlineData(3, false)] [InlineData(4, false)] [InlineData(5, false)] [InlineData(255, false)]
    public void Native_tabs_hide_internal_buckets_and_disabled_paths_even_with_show_all(int group, bool visible)
    {
        var settings = new ResearchSettings { AllowSupremacyPath = false, AllowTacticalPath = false,
            AllowExpansionPath = false, AllowShipyardPath = false };
        Assert.Equal(visible, InvestmentTechGates.VisibleGroup(group, settings));
        if (group is >= 0 and <= 5) Assert.True(InvestmentTechGates.VisibleGroup(group, new()));
    }

    [Fact]
    public void Hiding_completed_rows_keeps_the_cursor_and_displayed_selection_consistent()
    {
        var a = new InvestmentBucket(1, BucketItemType.BitDevelopment, "a", 100, 1, -1, -1, 10, -1);
        var b = a with { Id = 2, DevelopmentId = 11 };
        var model = new InvestmentPaneModel([a, b], new Dictionary<short, ClientWorld.BucketFunding> { [2] = new(100, 1000) },
            true, true, 1000, cursor: 99, hideCompleted: true);
        Assert.Equal(0, model.Cursor);
        Assert.Equal(a, model.Current);
        Assert.Single(InvestmentLayout.Build(model), r => r.Kind == ShopLayout.Kind.Item && r.Highlight);
    }

    [Fact]
    public void Drone_cap_uses_exact_drone_identity_when_two_types_share_a_hull()
    {
        var a = new InvestmentBucket(1, BucketItemType.BitDroneType, "a", 100, 1, 501, 10, -1, -1);
        var b = a with { Id = 2, DroneTypeId = 11 };
        var model = new InvestmentPaneModel([a, b], null, true, true, 1000,
            droneCountByTypeId: new Dictionary<short, int> { [10] = 4 });
        Assert.False(model.CanInvest(a));
        Assert.True(model.CanInvest(b));
    }

    [SkippableFact]
    public void Docked_shop_refreshes_unlocked_offers_and_wallet_without_discarding_pending_loadout()
    {
        Require.Artwork();
        var core = CatalogCore();
        var catalog = ShopCatalog.FromCore(core)!;
        var hulls = catalog.Hulls.Where(h => h.GroupId >= 0).Take(2).ToArray();
        Assert.Equal(2, hulls.Length);
        var pending = new[] { new ExpandedPartData(1, 1, 0, 255) };
        var shop = new ShopModel(catalog with { Hulls = [hulls[0]] }, hulls[0].HullId, pending, 0);
        Assert.DoesNotContain(shop.BuyableHulls, h => h.HullId == hulls[1].HullId);
        var parts = shop.ChosenParts.ToArray();
        shop.RefreshOffers(catalog with { Hulls = hulls }, 100000);
        Assert.Contains(shop.BuyableHulls, h => h.HullId == hulls[1].HullId);
        Assert.Equal(parts, shop.ChosenParts);
        Assert.Equal(100000, shop.MyMoney);
        shop.RefreshMoney(123);
        Assert.Equal(123, shop.MyMoney);
    }

    private static ClientWorld FundingWorld()
    {
        var w = new ClientWorld();
        w.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromValues(10, 0, default, 0, Vector3.Zero, Orientation.Identity, Vector3.Zero, [0, 0, 0], 1, 1, 1, 1, 1, 0, 1) });
        foreach (short id in new short[] { 10, 11, 12 }) w.Apply(new ExportShip { ShipId = id, SideId = id == 12 ? (short)1 : (short)0, CharacterName = $"p{id}" });
        // P774 — funding recipients come from the ships' own PLAYERINFO(10)
        // humans (`s.Player is { IsHuman: true }`, the native IsHuman()
        // clintlib.h:343), not from the retired score-roster snapshot (209).
        w.Apply(new PlayerInfo { ShipId = 10, ISide = 0, CharacterName = "p10" });
        w.Apply(new PlayerInfo { ShipId = 11, ISide = 0, CharacterName = "p11" });
        w.Apply(new PlayerInfo { ShipId = 12, ISide = 1, CharacterName = "p12" });
        w.Apply(new ExportShip { ShipId = -1, SideId = 0 });
        w.Apply(new SetMoney { ShipId = 10, Money = 250 });
        return w;
    }

    /// <summary>P774 — a same-side DRONE (its PLAYERINFO carries a real
    /// dtidDrone, native FedSrv.CPP:2088-2090; IsHuman() is dtidDrone == NA,
    /// clintlib.h:343) is never a gift/auto-donate recipient, while the human
    /// teammate with a PLAYERINFO is.</summary>
    [Fact]
    public void Funding_recipients_are_PLAYERINFO_humans_not_drones()
    {
        var w = FundingWorld();
        // The drone's ship id (5) sorts BEFORE every human, so a missing drone
        // filter would make it pilots[0] — the first recipient.
        w.Apply(new ExportShip { ShipId = 5, SideId = 0, CharacterName = "drone5" });
        w.Apply(new PlayerInfo { ShipId = 5, ISide = 0, CharacterName = "drone5", DtidDrone = 4 });
        var input = new InvestmentFundingInput();
        var map = new ActionMap(InputActionCatalog.Definitions);
        // The recipient list initialises to pilots[0] on the first Step: p11
        // (ship 11) — never the drone (5) nor the enemy-side p12.
        input.Step(default, map, w, true);
        Assert.Equal((short)11, input.Recipient);
        // Walk the whole cycle (InvestNextPilot, TAB): the drone never appears.
        var seen = new HashSet<short>();
        for (int i = 0; i < 6; i++)
        {
            input.Step(new(Keys.Tab), map, w, true);
            input.Step(default, map, w, true);
            seen.Add(input.Recipient!.Value);
        }
        Assert.Equal(new HashSet<short> { 11 }, seen);
    }

    [Fact]
    public void Funding_controls_gift_native_amounts_toggle_only_for_leader_and_obey_rebinding_and_suppression()
    {
        var w = FundingWorld();
        var input = new InvestmentFundingInput();
        var map = new ActionMap(InputActionCatalog.Definitions);
        Assert.Equal(100, input.Step(new(Keys.D), map, w, true).Gift!.MoneyGiven);
        Assert.Null(input.Step(new(Keys.D), map, w, true).Gift);
        input.Step(default, map, w, true);
        var large = input.Step(new(Keys.E), map, w, true).Gift!;
        Assert.Equal(250, large.MoneyGiven); Assert.Equal(11, large.ShipID); Assert.Equal(250, w.MyMoney);
        Assert.Null(input.Step(new(Keys.X), map, w, true).Auto);
        input.Step(default, map, w, true);
        w.Apply(new SetTeamLeader { SideId = 0, ShipId = 10 });
        Assert.Equal(-1, input.Step(new(Keys.X), map, w, true).Auto!.Amount);
        Assert.Equal(250, input.Step(new(Keys.A), map, w, true).Auto!.Amount);
        var keep = input.Step(new(Keys.C), map, w, true).Auto!;
        Assert.Equal(-1, keep.SidDonateTo); Assert.Equal(0, keep.Amount);
        map.SetBinding("InvestDonate", new(Keys.F18, InputModifiers.None), force: true);
        input.Step(new(Keys.F18), map, w, false);
        Assert.Null(input.Step(new(Keys.F18), map, w, true).Gift);
        input.Step(default, map, w, true);
        Assert.Equal(11, input.Step(new(Keys.F18), map, w, true).Gift!.ShipID);
    }

    [Fact]
    public void Constructor_build_intention_waits_for_remote_arrival_and_cancels_on_new_order_or_side()
    {
        var world = FundingWorld();
        world.Apply(new ExportAsteroid { Asteroid = new DataAsteroidIGC(1, [0, 0, 0], [0, 1, 0], [0, 0, 1], [0, 0, 0],
            1, 1, 0x20, 30, 100, 100, "", "", "", 3, "Si1", 255) });
        var queue = new CommanderBuildOrders();
        Assert.Equal(OrderChange.CidGoto, queue.Begin(world, 11, 30));
        Assert.Empty(queue.Tick(world));
        world.Apply(new ShipStatusMessage { ShipId = 11, SectorId = 3, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
        Assert.Equal(new[] { ((short)11, (short)30) }, queue.Tick(world));
        Assert.Empty(queue.Tick(world));
        Assert.Equal(OrderChange.CidBuild, queue.Begin(world, 11, 30));
        world.Apply(new ShipStatusMessage { ShipId = 11, SectorId = 1, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
        queue.Begin(world, 11, 30); queue.Cancel(11);
        world.Apply(new ShipStatusMessage { ShipId = 11, SectorId = 3, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
        Assert.Empty(queue.Tick(world));
        world.Apply(new ShipStatusMessage { ShipId = 11, SectorId = 1, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
        queue.Begin(world, 11, 30);
        world.Apply(new JoinSide { ShipId = 10, SideId = 1 });
        Assert.Empty(queue.Tick(world));
    }

    [Fact]
    public void Npc_constructor_gets_the_single_native_build_order_across_sectors()
    {
        var world = FundingWorld();
        world.Apply(new ExportAsteroid { Asteroid = new DataAsteroidIGC(1, [0, 0, 0], [0, 1, 0], [0, 0, 1], [0, 0, 0],
            1, 1, 0x20, 30, 100, 100, "", "", "", 3, "Si1", 255) });
        var queue = new CommanderBuildOrders();
        // P1151 — an NPC constructor is a drone (PLAYERINFO dtidDrone != NA):
        // native's single c_cidBuild is sent at once and the DRONE plans its own
        // travel across the aleph (shipIGC.h:1695-1707 has no cluster test).
        world.Apply(new PlayerInfo { ShipId = 11, ISide = 0, CharacterName = "drone11", DtidDrone = 6 });
        Assert.Equal(OrderChange.CidBuild, queue.Begin(world, 11, 30));
        Assert.Empty(queue.Tick(world));   // nothing queued: the order already carried the build
        // A HUMAN-flown Builder hull keeps the port's goto-then-build intention
        // (it can only build where it is).
        world.Apply(new PlayerInfo { ShipId = 11, ISide = 0, CharacterName = "p11" });   // dtidDrone == NA
        Assert.Equal(OrderChange.CidGoto, queue.Begin(world, 11, 30));
    }

    [Theory]
    [InlineData(false, (int)Game1.TargetKind.Ship, OrderChange.CidAttack)]
    [InlineData(true, (int)Game1.TargetKind.Ship, OrderChange.CidDefend)]
    [InlineData(false, (int)Game1.TargetKind.Station, OrderChange.CidAttack)]
    // P757: native's station branch gives Goto only when the station can land the
    // ship — non-fighter + CapLand, fighter lifepod + (Rescue|Land), or fighter +
    // Land (shipIGC.h:2124-2135). This test passes NO station capabilities, so the
    // ladder cannot fire and the native default Defend stands. (The old
    // approximation returned Goto here; P757b fixed the non-fighter fall-through.)
    [InlineData(true, (int)Game1.TargetKind.Station, OrderChange.CidDefend)]
    public void Combat_pilots_receive_native_command_chat_defaults(bool friendly, int kind, short command)
    {
        var order = Game1.CommandOrderResolver.ResolveDefaultOrder(DataHullTypeIGC.HabmFighter,
            commandeeIsLayer: false, commandeeHasParent: false,
            target: new Game1.CommandTargetProfile((Game1.TargetKind)kind, 123, friendly,
                TargetHullAbm: null, StationSabm: null, ProbeEabm: null));
        Assert.Equal(command, order!.Value.CommandId);
        Assert.Equal(123, order.Value.ObjectId);
    }

    [Fact]
    public void Sideless_targets_keep_the_goto_default()
    {
        // Native consults the MODEL's side (shipIGC.h:2073): a warp or asteroid has
        // none, so it never becomes Attack — the default Goto survives
        // (:2159-2161 'else if (psideHim != NULL)').
        foreach (var kind in new[] { Game1.TargetKind.Warp, Game1.TargetKind.Asteroid })
        {
            var order = Game1.CommandOrderResolver.ResolveDefaultOrder(DataHullTypeIGC.HabmFighter,
                commandeeIsLayer: false, commandeeHasParent: false,
                target: new Game1.CommandTargetProfile(kind, 55, Friendly: null,
                    TargetHullAbm: null, StationSabm: null, ProbeEabm: null));
            Assert.Equal(OrderChange.CidGoto, order!.Value.CommandId);
        }
    }
}
