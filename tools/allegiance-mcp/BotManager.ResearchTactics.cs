using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Model;

namespace Allegiance.Tools.McpSpawner;

internal sealed partial class BotManager
{
    internal volatile bool SustainableRaidEnabled;

    private (ResearchTactics.Pilot[] Pilots, ResearchTactics.Target[] Targets, int StrikeRoster, bool FinaleTriggered, ActiveBot[] Bots, Dictionary<short, SustainableRaid.MemberObservation>? Members) ResearchTacticalSnapshot(short side, string? raidEpoch)
    {
        // Only the research thread owns side policies. Life evidence is still
        // collected while a sortie runs, but fitting and route searches stop.
        bool collectRaidFits = raidEpoch is not null && (_researchTactics is null
            || !_researchTactics.TryGetValue(side, out var tactics) || tactics.Epoch != raidEpoch
            || tactics.Policy.NeedsRaidFits);
        ActiveBot[] bots;
        int strikeRoster;
        bool finaleTriggered;
        bool AvailableForTactics(ActiveBot b) => !b.IsPod && !BusyForPlayer(b) && !LeadsMission(b) && !(b.HeroWing && MissionLeader(side) >= 0)   // BM1
             && !b.FinaleBomberActive && !b.FinaleBomberReserved
            && !b.FinaleRefitting && !((FlagsGame(b.Cs!) || KillsGame(b.Cs!)) && b.FlagTask != FlagDuty.None);
        HashSet<ActiveBot>? available = null;
        lock (_gate)
        {
            finaleTriggered = raidEpoch is not null && _bots.Any(b => b.Side == side && b.Finale is { Rotated: false, TriggeredAt: not null });
            // On a raid pass keep the owner's life/duty evidence even when a
            // separate coordinator owns its orders. The legacy roster still
            // includes docked strike pilots and excludes finale reservations.
            bots = _bots.Where(b => b.Side == side && b.Cs is not null && IsParticipating(b)
                && (raidEpoch is not null || AvailableForTactics(b))).ToArray();
            if (raidEpoch is not null) available = bots.Where(AvailableForTactics).ToHashSet();
            strikeRoster = _bots.Count(b => b.Side == side && b.Cs is not null && !b.IsPod && IsParticipating(b)
                && !b.FinaleBomberActive && !b.FinaleBomberReserved && !b.FinaleRefitting
                && IsStrikeCapable(b.FinaleBomberActive, b.Role, b.HullId));
        }
        Dictionary<short, SustainableRaid.MemberObservation>? members = raidEpoch is null ? null : [];
        var pilots = new List<ResearchTactics.Pilot>();
        var targets = new List<ResearchTactics.Target>();
        foreach (var bot in bots)
        {
            var cs = bot.Cs!;
            lock (cs.Gate)
            {
                if (!cs.World.Ships.TryGetValue(bot.ShipId, out var own)) continue;
                if (members is not null && cs.World.ResearchBriefing?.Epoch == raidEpoch)
                    members[bot.ShipId] = new(RaidMemberState(bot, own), bot.Deaths);
                if (available is not null && !available.Contains(bot) || own.IsDead
                    || own.StationId >= 0 || own.ParentId >= 0 || own.Latest is not { HullFraction: > 0 } pose) continue;
                bool support = IsSupport(bot);
                if (support && !HasNanite(bot)) continue;
                var loadout = StrikeVolley.FromParts(Catalog.RepresentativeCore(), own.HullId,
                    bot.Granted.HullId == own.HullId && bot.Granted.Parts is { Count: > 0 } granted ? granted : bot.Parts);
                pilots.Add(new(bot.ShipId, own.SectorId, pose.Position, support,
                    IsStrikeCapable(bot.FinaleBomberActive, bot.Role, own.HullId),
                    loadout, loadout?.CloakCapable == true, collectRaidFits && FreshRaidPicture(cs.World) && cs.World.ResearchBriefing?.Epoch == raidEpoch
                        ? ObserveRaidFit(bot, cs.World, own) : null));
                // Team pilots report only what their ordinary clients can see.
                var observed = ObserveTacticalTargets(cs.World, side);
                if (KillsGame(cs) && !ConquestGame(cs))
                    observed = observed.Where(t => t.Type != IgcObjectType.Station).ToArray();
                targets.AddRange(observed);
            }
        }
        return (pilots.ToArray(), targets.ToArray(), strikeRoster, finaleTriggered, bots, members);
    }

    /// <summary>Native broadcasts economic-victory BUCKET_STATUS mission-wide
    /// (FedSrv/FedSrv.CPP:7182-7196; FedSrv/fsmission.cpp:808-830).
    /// Resolve enemy bucket ids using public civ + mission research settings;
    /// never inspect another side's private commander connection.</summary>
    internal static double ObserveEnemyProsperity(ClientWorld world, short side, StaticCore core)
    {
        var goals = world.MissionGoals;
        if (!goals.IsProsperityGame || world.ResearchBriefing is not { } briefing) return 0;
        int price = (int)(goals.TeamMoney * core.Constants.FloatConstants[12]);
        if (price <= 0) return 0;
        double progress = 0;
        foreach (var (other, civ) in world.SideCivilizations)
        {
            if (other == side || world.AreAllied(side, other) || !core.Civilizations.TryGetValue(civ.CivId, out var data)) continue;
            var initial = world.InitialTechsFor(other) ?? briefing.Settings.StartingTechs(data);
            var bucket = BucketCatalog.Describe(core, initial, GlobalAttributeSet.FromArray(data.GasBaseAttributes), goals.TeamMoney)
                .FirstOrDefault(b => b.DevelopmentId == Mission.TeamMoneyDevelopmentId);
            if (bucket is not null && world.BucketFundingOf(other, bucket.Id) is { } funding)
                progress = Math.Max(progress, Math.Clamp((double)funding.InvestedMoney / price, 0, 1));
        }
        return progress;
    }

    /// <summary>SC9 — a strike pilot is an anti-base-capable hull, not a requested
    /// role: the same <c>c_habmThreatToStation</c> bit the loadout selector uses to
    /// classify bombers (<c>TechLoadoutSelector.cs:52</c>; native
    /// <c>src/Igc/hullTypeIGC.h:243-246</c>, decoded at
    /// <c>src/Allegiance.Core/Data/DataHullTypeIGC.cs:203,235</c>). A bomber that
    /// relaunched on a temporary Scout/Fighter (BotManager.TechLoadouts.cs:88) is an
    /// ordinary non-strike pilot, and the same helper decides the side's roster.</summary>
    internal static bool IsStrikeCapable(bool finaleBomber, string role, short hullId)
        => (finaleBomber || role.Equals("bomber", StringComparison.OrdinalIgnoreCase))
            && Catalog.RepresentativeCore().HullTypes.TryGetValue(hullId, out var hull)
            && hull.HasCapability(DataHullTypeIGC.HabmThreatToStation);

    internal static ResearchTactics.Target[] ObserveTacticalTargets(ClientWorld world, short side)
    {
        var targets = new List<ResearchTactics.Target>();
        var core = Catalog.RepresentativeCore();
        foreach (var station in world.Stations.Values.Where(s => s.SideId >= 0 && (world.SideRoster?.Sides.Length is not > 2 || world.IsSideActive(s.SideId)) && s.Position is { Length: 3 }))
        {
            bool friendly = station.SideId == side || world.AreAllied(side, station.SideId);
            // SC7 — the Garrison (toughest hull) is the station-type CLASS 0
            // (stationtypeigc.h GetClassID returns m_data.classID; every civ's
            // initial station — its garrison — is class 0, verified across the
            // showcase race matrix). We deprioritise it for strikes.
            bool garrison = core.StationTypes.TryGetValue(station.StationTypeId, out var st) && st.ClassId == 0;
            // SC9 — "damaged" is hull OR shield: a station whose shield was knocked
            // down is the best target (StationLiveState(HullFraction, ShieldFraction),
            // src/Allegiance.ClientCore/State/ClientLiveState.cs:54). Unknown live
            // state stays undamaged with -1 fractions for the log.
            float hullFraction = -1, shieldFraction = -1;
            if (world.StationLive.TryGetValue(station.StationId, out var live))
            {
                hullFraction = live.HullFraction;
                shieldFraction = live.ShieldFraction;
            }
            bool damaged = hullFraction >= 0 && (hullFraction < 1 || shieldFraction < 1);
            // P801 — the real station type drives the volley requirement (native
            // armor/shield/regen + defense bytes; stationIGC.cpp:138-210).
            targets.Add(new(station.StationId, IgcObjectType.Station, station.ClusterId, Vec3(station.Position), friendly,
                damaged, Garrison: garrison, Hull: hullFraction, Shield: shieldFraction,
                StationTypeId: station.StationTypeId,
                Profile: StrikeVolley.Profile(core, station.StationTypeId), Side: station.SideId));
        }
        foreach (var ship in world.Ships.Values.Where(s => s.SideId >= 0 && (world.SideRoster?.Sides.Length is not > 2 || world.IsSideActive(s.SideId)) && !s.IsDead && !s.Unknown && !s.IsNotVisible
            && s.StationId < 0 && s.ParentId < 0 && s.SectorId >= 0 && s.Latest is { HullFraction: > 0 }
            && !Catalog.IsLifepodHull(s.HullId)))
            targets.Add(new(ship.ShipId, IgcObjectType.Ship, ship.SectorId, ship.Latest!.Position,
                ship.SideId == side || world.AreAllied(side, ship.SideId), ship.Latest.HullFraction < 1,
                CombatTargetSelector.ClassifyTargetId(ship.HullId) == BotTargetClass.Bomber,
                Miner: core.HullTypes.TryGetValue(ship.HullId, out var hull) && hull.HasCapability(DataHullTypeIGC.HabmMiner), Side: ship.SideId));
        // SC7 — warps (alephs) as rally points. DestinationSector = the FAR side
        // (the partner warp's cluster), so the strike policy can pick the aleph
        // that LEADS INTO the target sector. Warps are neutral/shared -> Friendly.
        foreach (var warp in world.Warps.Values)
        {
            short dest = -1;
            if (world.Warps.TryGetValue(warp.DestinationId, out var partner)) dest = partner.ClusterId;
            targets.Add(new(warp.WarpId, IgcObjectType.Warp, warp.ClusterId, Vec3(warp.Position), true,
                DestinationSector: dest));
        }
        return targets.ToArray();
    }
}
