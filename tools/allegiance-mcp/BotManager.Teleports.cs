using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// CR1 — each side builds a Teleport base in its home sector (port addition, <c>teleports</c>, off by default, on in the skirmish): damaged ships
/// ripcord to it. A bot pays for the constructor and sends it to a rock near the home base, as any player of the side may
/// (FedSrv.CPP:7146-7200, 3190-3191). Where the match has a research plan the bot commander builds, and this does nothing.
/// </summary>
internal sealed partial class BotManager
{
    /// <summary>Seconds without a base after which the next rock is tried, and those a paid constructor may take beyond its building time.</summary>
    private const double TeleportBuildSeconds = 240, TeleportLateSeconds = 60, TeleportOrderSeconds = 10, TeleportGoneSeconds = 60;

    private sealed class TeleportSide
    {
        public long Generation = -1;
        public double PaidAt = double.NegativeInfinity, LateAt, OrderedAt = double.NegativeInfinity, RockSince, SeenAt;
        public HashSet<short> Before = [];
        public readonly HashSet<short> Avoided = [];
        public short Builder = -1, Rock = -1, Build;
        public bool Stands;
    }

    private sealed partial class ActiveBot { public bool DropsTeleportProbes; }

    private bool _teleports;
    private double _teleportCheckAt = double.NegativeInfinity;
    private readonly Dictionary<short, TeleportSide> _teleportSides = [];   // decision thread

    internal static bool ReadTeleports(IDictionary<string, System.Text.Json.JsonElement> args) => args.TryGetValue("teleports", out var flag)
        && (flag.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False ? flag.GetBoolean()
            : throw new ArgumentException("spawn_scenario: teleports must be true or false"));

    internal void SetTeleports(bool on) => _teleports = on;

    private static bool IsTeleport(StaticCore core, short stationType) =>
        core.StationTypes.TryGetValue(stationType, out var type) && type.HasCapability(DataStationTypeIGC.SabmRipcord);

    private void TeleportTick(ActiveBot[] bots, double now)
    {
        if (!_teleports || now - _teleportCheckAt < 2 || Partition is { Index: > 0 }) return;
        _teleportCheckAt = now;
        foreach (var side in bots.Where(b => b.Cs is not null && IsParticipating(b)).GroupBy(b => b.Side)) BuildTeleport(side.Key, [.. side], now);
    }

    private void BuildTeleport(short side, ActiveBot[] bots, double now)
    {
        if (!_teleportSides.TryGetValue(side, out var state)) _teleportSides[side] = state = new();
        var core = Catalog.RepresentativeCore();
        foreach (var cs in bots.Select(b => b.Cs!))
            lock (cs.Gate)
            {
                var world = cs.World;
                if (!world.WorldReady || world.MySideId != side) continue;
                if (world.ResearchBriefing is not null || world.GameOverResult is not null || world.Mission?.Stage != MissionStageMessage.StageStarted) return;
                if (state.Generation != world.MissionGeneration) _teleportSides[side] = state = new() { Generation = world.MissionGeneration };
                bool stands = world.Stations.Values.Any(s => s.SideId == side && IsTeleport(core, s.StationTypeId));
                if (stands != state.Stands)
                {
                    Console.WriteLine($"[teleport] side={side} {(stands ? "has a teleport base" : "lost its teleport base")}");
                    if (!stands) _teleportSides[side] = state = new() { Generation = world.MissionGeneration };
                    state.Stands = stands;
                }
                if (stands) return;

                // Outside research games the server does not say what a constructor builds: it is the one that came after the payment.
                short builder = Constructors(world, core, side).Where(id => !state.Before.Contains(id)).FirstOrDefault((short)-1);
                if (builder >= 0 && double.IsFinite(state.PaidAt)) { SendTeleportBuilder(cs, core, state, side, builder, now); return; }
                // It vanishes when it begins to build, and the base stands a moment after the building ends.
                if (state.Builder >= 0 && (world.BuildingEffects.ContainsKey(state.Rock) || now - state.SeenAt < TeleportGoneSeconds))
                {
                    if (world.BuildingEffects.ContainsKey(state.Rock)) state.SeenAt = now;
                    return;
                }
                if (state.Builder >= 0) (state.Builder, state.Rock, state.PaidAt) = (-1, -1, double.NegativeInfinity);   // shot down: another one
                if (double.IsFinite(state.PaidAt) && now < state.LateAt) return;
                if (TeleportToBuy(world, core, side) is not { } bucket) return;
                long missing = bucket.Price - (world.BucketFundingFor(side).TryGetValue(bucket.Id, out var paid) ? paid.InvestedMoney : 0);
                if (missing > 0 && (world.MyMoney ?? 0) < missing) continue;   // the next pilot may have it
                state.Before = [.. Constructors(world, core, side)];
                state.Build = bucket.StationType!.Value.AabmBuild;
                (state.PaidAt, state.LateAt) = (now, now + bucket.TimeToBuildSec + TeleportLateSeconds);
                if (missing > 0) cs.SendBucketDonate(bucket.Id, (int)missing);
                Console.WriteLine($"[teleport] side={side} pays {missing} for '{bucket.Name}' (type {bucket.StationTypeId}), ready in {bucket.TimeToBuildSec} s");
                return;
            }
    }

    private static IEnumerable<short> Constructors(ClientWorld world, StaticCore core, short side) =>
        world.Ships.Values.Where(s => s.SideId == side && !s.IsDead && !s.IsGone && core.HullTypes.TryGetValue(s.HullId, out var hull)
            && hull.HasCapability(DataHullTypeIGC.HabmBuilder)).Select(s => s.ShipId).Order();

    /// <summary>The side's own kind of Teleport when it can buy that, else the cheapest. The caller holds the gate.</summary>
    internal static BucketCatalog.BucketView? TeleportToBuy(ClientWorld world, StaticCore core, short side)
    {
        if (world.InitialTechsFor(side) is not { } initial || world.DevelopmentTechsFor(side) is not { } techs
            || world.SideRoster?.Sides.Where(s => s.SideId == side).Select(s => (short?)s.CivId).FirstOrDefault() is not { } civ
            || !core.Civilizations.TryGetValue(civ, out var race)) return null;
        var stations = world.Stations.Values.Where(s => s.SideId == side && core.StationTypes.ContainsKey(s.StationTypeId)).Select(s => core.StationTypes[s.StationTypeId]).ToArray();
        return PickTeleport(core, BucketCatalog.Describe(core, initial, GlobalAttributeSet.FromArray(race.GasBaseAttributes)), stations, initial, techs);
    }

    internal static BucketCatalog.BucketView? PickTeleport(StaticCore core, IReadOnlyList<BucketCatalog.BucketView> buckets, DataStationTypeIGC[] stations,
        TechTreeBitMask initial, TechTreeBitMask techs)
    {
        TechTreeBitMask With(TechTreeBitMask mask) => stations.Aggregate(mask, (sum, s) => sum.Or(TechTreeBitMask.FromBytes(s.TtbmEffects)));
        var (own, all) = (With(initial), With(techs));
        return buckets.Where(b => b.ItemType == BucketItemType.BitStationType && b.StationType is { } type && IsTeleport(core, type.StationTypeId)
                && !type.HasCapability(DataStationTypeIGC.SabmLand) && type.AabmBuild != 0 && core.DroneTypes.ContainsKey(type.ConstructionDroneTypeId)
                && SuccessorUpgrade.StationSuccessor(core, type, techs).StationTypeId == type.StationTypeId
                && stations.Any(s => TechTreeBitMask.RequiredTechsBuyable(type.TtbmRequired, s.TtbmLocal, all)))
            .OrderBy(b => TechTreeBitMask.FromBytes(b.StationType!.Value.TtbmRequired).IsSubsetOf(own) ? 0 : 1).ThenBy(b => b.Price).ThenBy(b => b.StationTypeId).FirstOrDefault();
    }

    /// <summary>To the rock nearest to the home base. The caller holds the gate.</summary>
    private static void SendTeleportBuilder(ConnectionSession cs, StaticCore core, TeleportSide state, short side, short builder, double now)
    {
        var world = cs.World;
        (state.Builder, state.SeenAt) = (builder, now);
        if (world.BuildingEffects.ContainsKey(state.Rock)) { state.RockSince = now; return; }
        if (state.Rock >= 0 && (now - state.RockSince > TeleportBuildSeconds || !world.Asteroids.ContainsKey(state.Rock)))
        {
            state.Avoided.Add(state.Rock);
            state.Rock = -1;
        }
        if (state.Rock < 0)
        {
            var homes = world.Stations.Values.Where(s => s.SideId == side && s.Position is { Length: 3 } && core.StationTypes.TryGetValue(s.StationTypeId, out var type)
                && type.HasCapability(DataStationTypeIGC.SabmLand)).ToArray();
            state.Rock = world.Asteroids.Values.Where(a => (a.AabmCapabilities & state.Build) != 0 && a.Position is { Length: 3 } && !state.Avoided.Contains(a.AsteroidId)
                    && !world.BuildingEffects.ContainsKey(a.AsteroidId))
                .SelectMany(a => homes.Where(h => h.ClusterId == a.ClusterId).Select(h => (a.AsteroidId, Way: (Vec3(a.Position) - Vec3(h.Position)).Length())))
                .OrderBy(r => r.Way).ThenBy(r => r.AsteroidId).Select(r => r.AsteroidId).FirstOrDefault((short)-1);
            if (state.Rock < 0) return;
            (state.RockSince, state.OrderedAt) = (now, double.NegativeInfinity);
            Console.WriteLine($"[teleport] side={side} constructor {builder} goes to rock {state.Rock}");
        }
        if (now - state.OrderedAt < TeleportOrderSeconds) return;
        state.OrderedAt = now;
        cs.SendChat("", ChatTarget.Individual, oidRecipient: builder, commandId: OrderChange.CidBuild, otTarget: (short)IgcObjectType.Asteroid, oidTarget: state.Rock);
    }

    /// <summary>A scout that leaves its base drops a teleport probe there as long as the sector has nothing else to ripcord to.</summary>
    private static bool WantsTeleportProbe(ClientWorld world, StaticCore core, short side, short sector, Vector3 position, bool enemy)
    {
        if (enemy || world.Stations.Values.Any(s => s.SideId == side && s.ClusterId == sector && IsTeleport(core, s.StationTypeId))) return false;
        if (!world.Stations.Values.Any(s => s.SideId == side && s.ClusterId == sector && s.Position is { Length: 3 } && core.StationTypes.TryGetValue(s.StationTypeId, out var type)
            && type.HasCapability(DataStationTypeIGC.SabmLand) && (Vec3(s.Position) - position).Length() < type.Radius + 1500f)) return false;
        // The next one when the last can no longer take a ship that only now begins its countdown.
        return !world.Probes.Values.Any(p => p.SideId == side && p.ClusterId == sector && core.ProbeTypes.TryGetValue(p.ProbetypeId, out var type) && type.DtRipcord >= 0
            && world.SimulationTimeSeconds - p.Time0ServerSeconds < type.Lifespan - 25);
    }
}
