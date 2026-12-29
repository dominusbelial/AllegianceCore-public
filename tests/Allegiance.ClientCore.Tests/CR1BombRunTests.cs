using System.Diagnostics;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>CR1 — repair scouts for every bomber, a nose that follows its target, and the Teleport base each side builds.</summary>
public sealed class CR1BombRunTests(ITestOutputHelper output)
{
    [Fact]
    public void Every_bomber_gets_its_nanite_pilots_and_a_persons_one_more()
    {
        short[] bombers = [40, 41, 47];
        for (int programs = 1; programs <= 4; programs++)
        {
            var all = Enumerable.Range(0, programs).SelectMany(i => BotManager.HeroNanitePlaces(bombers, 40, 2, i, programs)).ToList();
            Assert.Equal([3, 2, 2], bombers.Select(b => all.Count(p => p == b)));
        }
        Assert.Equal(new short[] { 40, 41, 47, 40, 41, 47, 40 }, BotManager.HeroNanitePlaces(bombers, 40, 2, 0, 1));   // everybody's first pilot comes first
        Assert.Equal(6, BotManager.HeroNanitePlaces(bombers, null, 2, 0, 1).Count);
        Assert.Empty(BotManager.HeroNanitePlaces(bombers, 40, 0, 0, 1));
    }

    [SkippableTheory]
    [InlineData((short)3)] [InlineData((short)18)]
    public void Scouts_repair_when_everything_is_unlocked(short civ)
    {
        Require.Artwork();
        var core = Catalog.RepresentativeCore();
        var chosen = TechLoadoutSelector.SelectSupport(core, civ, core.ComputeRequiredTechUnion(), core.Civilizations[civ].InitialStationTypeId, 1_000_000)!;
        Assert.True(TechLoadoutSelector.IsScoutShip(core.HullTypes[chosen.HullId]));
        Assert.Contains("Scout", chosen.HullName);
        Assert.True(TechLoadoutSelector.IsOwnHull(core, civ, core.HullTypes[chosen.HullId]));
    }

    [SkippableFact]
    public void A_scout_with_a_spare_mount_has_a_normal_gun_too_and_fires_one_at_a_time()
    {
        Require.Artwork();
        var core = Catalog.RepresentativeCore();
        IReadOnlyList<ExpandedPartData> Guns(short civ) => [.. TechLoadoutSelector.SelectSupport(core, civ, core.ComputeRequiredTechUnion(), core.Civilizations[civ].InitialStationTypeId, 1_000_000)!
            .Parts.Where(p => core.PartTypes[p.PartId].Type is DataPartTypeIGC.Weapon)];
        float Power(ExpandedPartData part) => core.ProjectileTypes[((DataPartTypeIGC.Weapon)core.PartTypes[part.PartId].Type).ProjectileTypeId].Power;
        var guns = Guns(3);
        Assert.Equal(2, guns.Count);
        Assert.True(Power(guns[0]) < 0 && Power(guns[1]) > 0 && guns[0].MountId != guns[1].MountId);
        Assert.Equal(ShipControlState.OneWeapon | guns[0].MountId, BotManager.NaniteFire(guns, guns[0].PartId, true));
        Assert.Equal(ShipControlState.AllWeapons, BotManager.NaniteFire(guns.Take(1), guns[0].PartId, false));
        var hulls = new HashSet<int>();
        foreach (var civ in SkirmishOptions.Civilizations.Select(c => (short)c.Id))
        {
            var chosen = TechLoadoutSelector.SelectSupport(core, civ, core.ComputeRequiredTechUnion(), core.Civilizations[civ].InitialStationTypeId, 1_000_000)!;
            var hull = core.HullTypes[chosen.HullId];
            output.WriteLine($"{civ}: {hull.Name} ({hull.HullId}, {hull.ModelName}), {hull.MaxFixedWeapons} fixed mount(s), {Guns(civ).Count} gun(s)");
            Assert.Equal(Math.Min(2, (int)hull.MaxFixedWeapons), Guns(civ).Count);
            Assert.True(TechLoadoutSelector.IsScoutShip(hull) && TechLoadoutSelector.IsOwnHull(core, civ, hull), $"race {civ} repairs with {hull.Name} {hull.HullId}");
            hulls.Add(hull.MaxFixedWeapons);
        }
        Assert.Contains(1, hulls);
    }

    [Theory]
    [InlineData(200, 23)] [InlineData(60, 13)] [InlineData(5, 1)]
    public void A_skirmish_has_enough_repair_pilots_for_its_bombers(int side, int pilots)
    {
        var args = SkirmishBotsHost.SpawnArguments([side, side], paceHome: false, earlyStrikeDeadline: null);
        double share = BotManager.SupportSettings.Read(_ => null, args).Share;
        Assert.InRange(Enumerable.Range(0, side).Count(n => BotManager.SupportSlot(n, side, share)), pilots - 1, pilots + 14);
        Assert.Equal(.3, BotManager.SupportSettings.Read(_ => "0.3", args).Share);
    }

    [Fact]
    public void The_nose_turns_with_the_line_to_a_crossing_target()
    {
        var look = new Orientation();
        look.Set(new Vector3(0, 0, 1), new Vector3(0, 1, 0));
        var offset = new Vector3(0, 0, 300);
        var still = BotManager.SteerWithTarget(look, new Vector3(0, 0, 1), offset, Vector3.Zero, 1f, 1f);
        Assert.Equal((0f, 0f), (still.Yaw, still.Pitch));
        // The sign is the one the law without it takes once the target has moved that way.
        foreach (var motion in new[] { new Vector3(90, 0, 0), new Vector3(-90, 0, 0), new Vector3(0, 90, 0), new Vector3(0, -90, 0) })
        {
            var follow = BotManager.SteerWithTarget(look, new Vector3(0, 0, 1), offset, motion, 1f, 1f);
            var late = BotManager.SteerWithTarget(look, (offset + motion).Normalize(), offset, Vector3.Zero, 1f, 1f);
            Assert.Equal((MathF.Sign(late.Yaw), MathF.Sign(late.Pitch)), (MathF.Sign(follow.Yaw), MathF.Sign(follow.Pitch)));
            Assert.Equal(.3f, MathF.Max(MathF.Abs(follow.Yaw), MathF.Abs(follow.Pitch)), .01f);
        }
    }
}

[Collection("LiveNetwork"), Trait("Tier", "Live")]
public sealed class CR1TeleportLiveTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Both_sides_build_a_teleport_base_at_home()
    {
        Require.Artwork();
        var config = new SkirmishOptions { Size = SkirmishSize.Small, TechMode = "unlocked", StartCountdownSeconds = 1 }.CreateConfig();
        config.Games[0].CivIds = [3, 18];
        using var server = new Allegiance.Server.Server();
        server.Boot(config);
        var gate = new object();
        using var stop = new CancellationTokenSource();
        var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { lock (gate) server.TickSim(); Thread.Sleep(10); } }) { IsBackground = true };
        ticker.Start();
        try
        {
            using var manager = new BotManager("127.0.0.1", server.BoundPort);
            var result = McpTools.Handle("spawn_scenario", JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                """{"preset":"showcase","count_a":4,"count_b":4,"staging":true,"finale_after_minutes":0,"base_truce_minutes":30,"teleports":true}""")!, manager);
            Assert.False(result.IsError ?? false, JsonSerializer.Serialize(result));
            var found = new Dictionary<short, string>();
            for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < 150 && found.Count < 2; Thread.Sleep(200))
                lock (gate)
                    foreach (var sector in server.Missions[0].Sectors)
                        foreach (var station in sector.StationRuntimes)
                            if (station.Type.HasCapability(DataStationTypeIGC.SabmRipcord) && station.SideId is var side
                                && sector.StationRuntimes.Any(s => s.SideId == side && s.Type.HasCapability(DataStationTypeIGC.SabmLand))
                                && found.TryAdd(side, $"{station.Type.Name} ({station.Type.StationTypeId})"))
                                output.WriteLine($"side {side}: {found[side]} in {sector.Name} at {server.SimNow:F0} s of the match, after {watch.Elapsed.TotalSeconds:F0} s");
            Assert.Equal(2, found.Count);
            lock (gate) Assert.All(server.Missions[0].Sides, s => Assert.InRange(s.Buckets.Where(b => b.StationType is { } t && t.HasCapability(DataStationTypeIGC.SabmRipcord)).Sum(b => b.InvestedMoney), 0, 0));   // one constructor, not two
        }
        finally { stop.Cancel(); ticker.Join(5000); }
    }
}
