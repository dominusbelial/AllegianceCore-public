using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using Allegiance.Core.Strategy;

namespace Allegiance.Tools.McpSpawner;

internal sealed partial class BotManager
{
    // Shared by one fleet manager. Natural deaths trigger purchases; tech notifications
    // never trigger a fleet-wide buy. The queue also bounds simultaneous dock bursts.
    private readonly LoadoutPurchasePacer _loadoutPurchasePacer = new();
    private readonly Dictionary<short, int> _fighterDispenserSlots = new();
    // P877 — per-side rotating slot counter assigning aleph-field duty to one
    // combat bot in four (strategy-level: never the whole fleet).
    private readonly Dictionary<short, int> _alephFieldSlots = new();
    internal sealed class LoadoutPurchasePacer
    {
        private readonly object _sync = new();
        private double _next = double.NegativeInfinity;
        private double _lastSent = double.NegativeInfinity;
        internal bool TrySend(double now)
        {
            lock (_sync)
            {
                if (now - _lastSent < .05) return false;
                _lastSent = now;
                return true;
            }
        }
        internal double Reserve(double now)
        {
            lock (_sync)
            {
                double slot = Math.Max(now, _next);
                _next = slot + .05; // at most 20 requests/second, including retries
                return slot;
            }
        }
    }

    internal sealed record LoadoutShop(short Civ, short DockType, TechTreeBitMask Techs, long Budget, DataStationTypeIGC? Target = null, short Side = -1,
        ResearchPlan? Plan = null, ResearchSettings? Settings = null, short[]? Opponents = null,
        GlobalAttributeSet? Attributes = null, string Epoch = "", short Pilot = -1, uint Cookie = 0,
        CivLoadoutPolicy.ObservedHull[]? ObservedTargets = null, GlobalAttributeSet? TargetAttributes = null,
        int FleetSize = 0, bool FriendlyTurret = false, bool RemoteAnchor = false, bool Conquest = false);

    // Called under the purchasing client's gate, never from the probe's tech snapshot.
    internal static LoadoutShop? CurrentLoadoutShop(ConnectionSession cs, short side, short ship)
    {
        var core = Catalog.RepresentativeCore();
        var w = cs.World;
        if (w.DevelopmentTechsFor(side) is not { } techs || w.MyMoney is not { } money
            || !w.Ships.TryGetValue(ship, out var me) || me.StationId < 0
            || !w.Stations.TryGetValue(me.StationId, out var dock) || dock.SideId != side
            || !core.StationTypes.ContainsKey(dock.StationTypeId)) return null;
        foreach (var station in w.Stations.Values.Where(s => s.SideId == side))
            if (core.StationTypes.TryGetValue(station.StationTypeId, out var type))
                techs = techs.Or(TechTreeBitMask.FromBytes(type.TtbmEffects));
        short civ = w.SideRoster?.Sides.Where(s => s.SideId == side).Select(s => (short?)s.CivId).FirstOrDefault() ?? -1;
        if (!core.Civilizations.ContainsKey(civ)) return null;
        // Conservative: do not spend an estimated refund for the existing ship.
        var target = w.Stations.Values.Where(s => s.SideId >= 0 && s.SideId != side && core.StationTypes.ContainsKey(s.StationTypeId))
            .OrderByDescending(s => core.StationTypes[s.StationTypeId].HasCapability(DataStationTypeIGC.SabmRestart))
            .ThenBy(s => s.StationId).Select(s => (DataStationTypeIGC?)core.StationTypes[s.StationTypeId]).FirstOrDefault();
        var briefing = w.ResearchBriefing;
        return new(civ, dock.StationTypeId, techs, Math.Max(0, money), target, side,
            briefing?.Plan, briefing?.Settings,
            w.SideRoster?.Sides.Where(s => s.SideId >= 0 && s.SideId != side).Select(s => s.CivId).ToArray(),
            w.GlobalAttributesFor(side), briefing?.Epoch ?? "", ship, w.Mission?.Cookie ?? 0,
            CivExecutionPlan.TryRead(briefing?.Plan, out _, out _) ? w.Ships.Values.Where(s => s.SideId >= 0 && s.SideId != side && !s.IsDead
                    && core.HullTypes.TryGetValue(s.HullId, out var hull) && hull.MaxFixedWeapons > 0)
                .DistinctBy(s => (s.SideId, s.HullId)).Select(s => new CivLoadoutPolicy.ObservedHull(s.HullId,
                    w.SideRoster?.Sides.FirstOrDefault(r => r.SideId == s.SideId).CivId ?? (short)-1,
                    w.GlobalAttributesFor(s.SideId))).ToArray() : null,
            target is { } t && w.Stations.Values.FirstOrDefault(s => s.SideId != side && s.StationTypeId == t.StationTypeId) is { } enemy
                ? w.GlobalAttributesFor(enemy.SideId) : null, FriendlyTurret: w.Ships.Values.Any(s => s.SideId == side && s.ShipId != ship
                && core.HullTypes.TryGetValue(s.HullId, out var carrier) && carrier.MaxWeapons > carrier.MaxFixedWeapons),
            RemoteAnchor: w.Stations.Values.Any(s => s.SideId == side && s.ClusterId != me.SectorId),
            Conquest: w.MissionGoals.IsConquestGame);
    }

    internal static TechLoadoutSelector.Selection? PickTechLoadout(LoadoutShop shop, Showcase.HullRole role,
        DataStationTypeIGC? target = null, bool allowRoleFallback = true, bool support = false, bool defensiveMines = false,
        bool medevacScout = false, bool varied = false, long varietySeed = LoadoutVariety.DefaultSeed,
        bool preferTurretBomber = false, bool boarding = false, bool alephFieldMines = false, bool preserveFinaleFit = false,
        bool economyFree = false)
    {
        var core = Catalog.RepresentativeCore();
        // P1133 — an economy-free deathmatch buys the best legal FIGHTER loadout the
        // side can afford: the civ plan's coverage rotation (support/turret duties)
        // and every role exception are skipped so one pilot = one fighter.
        if (economyFree) role = Showcase.HullRole.Fighter;
        if (!economyFree && CivExecutionPlan.TryRead(shop.Plan, out double coverageShare, out _)
            && !boarding && !medevacScout && !defensiveMines && !alephFieldMines
            && !preserveFinaleFit
            && PickCivLoadout(shop, role, target, coverageShare, support) is { } strategic) return strategic;
        // Native capture capability is acquired through the same legality and
        // purchase path as the fleet; a locked boarder temporarily flies fighter.
        if (boarding && TechLoadoutSelector.Select(core, shop.Civ, Showcase.HullRole.Fighter,
                shop.Techs, shop.DockType, budget: shop.Budget, boarding: true) is { } transport)
            return transport with { Reason = "conquest boarding hull; " + transport.Reason };
        // P779b-1 — the medevac exception is scout-only: its Dispenser slot takes
        // the side's best rescue-capable probe launcher instead of a scanner.
        bool rescueProbe = medevacScout && role == Showcase.HullRole.Scout;
        // P1160b — a race with a fighter of its own flies it instead of a mine-laying scout. In a 5v5 the mine layer
        // and the boarder are the only two fighter seats, so nobody would fly the new ship at all.
        if (defensiveMines && TechLoadoutSelector.HasNewFighter(core, shop.Civ, shop.Techs, shop.DockType, shop.Budget))
            defensiveMines = false;
        // P796 — varied rotation within the SAME legality. Mandated exceptions
        // keep the best selector: bomber strike loadouts (anti-base), support
        // nanite loadouts, medevac scouts (rescue-probe ranking), P877 aleph
        // field layers (longest-lived mine) and the mine layer fallback below
        // (a defensive layer MUST carry mines).
        // P877 — an aleph-field layer MUST carry the longest-lived legal mine
        // (field-grade, Showcase.PreLaidMineMinLifespan), so it keeps the best
        // selector with the aleph ranking instead of the variety rotation —
        // same reasoning as the defensive mine layers below.
        if (varied && !support && !rescueProbe && !alephFieldMines && role != Showcase.HullRole.Bomber)
        {
            var state = LoadoutVariety.Begin(shop.Side);
            TechLoadoutSelector.Selection? variedSelection;
            if (defensiveMines && allowRoleFallback)
            {
                variedSelection = TechLoadoutSelector.SelectVaried(core, shop.Civ, Showcase.HullRole.Scout, shop.Techs,
                    shop.DockType, state, budget: shop.Budget, preferMines: true);
                if (variedSelection is null || !variedSelection.Parts.Any(p => Showcase.IsMineLauncher(core, p.PartId)))
                    variedSelection = null;   // a defensive layer without mines is a duty failure — take the best layer
            }
            else
            {
                variedSelection = TechLoadoutSelector.SelectVaried(core, shop.Civ, role, shop.Techs,
                    shop.DockType, state, target ?? shop.Target, shop.Budget);
            }
            if (variedSelection is not null)
            {
                LoadoutVariety.Record(shop.Side, variedSelection);
                return variedSelection;
            }
            // varied found nothing legal/affordable — fall through to best.
        }
        if (defensiveMines && allowRoleFallback && !support)
        {
            var layer = TechLoadoutSelector.Select(core, shop.Civ, Showcase.HullRole.Scout, shop.Techs,
                shop.DockType, budget: shop.Budget, preferMines: true);
            if (layer is not null && layer.Parts.Any(p => Showcase.IsMineLauncher(core, p.PartId)))
                return layer with { Reason = $"requested role={role}; defensive mine duty (one in three fighter slots); {layer.Reason}" };
        }
        var selected = support ? TechLoadoutSelector.SelectSupport(core, shop.Civ, shop.Techs, shop.DockType, shop.Budget)
            : TechLoadoutSelector.Select(core, shop.Civ, role, shop.Techs, shop.DockType, target ?? shop.Target, shop.Budget,
                rescueProbe: rescueProbe, strikePref: preferTurretBomber ? TechLoadoutSelector.StrikeHullPref.TurretCarrier
                    : TechLoadoutSelector.StrikeHullPref.Best, alephFieldMines: alephFieldMines);
        if (support && selected is null) selected = TechLoadoutSelector.Select(core, shop.Civ, role, shop.Techs, shop.DockType, budget: shop.Budget);
        if (selected is not null || !allowRoleFallback)
        {
            // P877 — surface the duty in the purchase reason when a field-grade
            // mine was actually mounted (dormant otherwise — no false coverage).
            if (alephFieldMines && selected is { } aleph && aleph.Parts.Any(p => Showcase.IsFieldGradeMine(core, p.PartId)))
                selected = aleph with { Reason = $"requested role={role}; aleph-field duty (one in four combat slots); {aleph.Reason}" };
            return selected;
        }
        // P821: keep the requested duty's scores and equipment priorities even
        // when this civ has no hull carrying that classifier label. All native
        // purchase gates still apply. Requested role survives until next life.
        var duty = TechLoadoutSelector.FallbackDuty(role);
        if (varied && !support && !rescueProbe && !defensiveMines)
        {
            var variety = LoadoutVariety.Begin(shop.Side);   // one ordinal per purchase, shared by both pools
            foreach (var pool in TechLoadoutSelector.FallbackPools(duty))
            {
                selected = TechLoadoutSelector.SelectVaried(core, shop.Civ, duty, shop.Techs, shop.DockType,
                    variety, budget: shop.Budget,
                    preferMines: role != Showcase.HullRole.Scout, fallbackPool: pool);
                if (selected is not null) { LoadoutVariety.Record(shop.Side, selected); break; }
            }
        }
        selected ??= TechLoadoutSelector.SelectRoleFallback(core, shop.Civ, role, shop.Techs, shop.DockType,
            shop.Budget, rescueProbe);
        return selected is null ? null : selected with
        {
            Reason = $"requested role={role} unavailable/over budget; temporary {TechLoadoutSelector.Classify(core.HullTypes[selected.HullId])}; nearest duty={duty}; {selected.Reason}"
        };
    }

    private static void ApplyTechLoadout(ActiveBot bot, TechLoadoutSelector.Selection selected)
    {
        bot.HullId = selected.HullId;
        bot.HullName = selected.HullName;
        bot.Parts = selected.Parts;
        bot.WeaponPartId = Catalog.FirstWeaponPartId(selected.Parts);
        var core = Catalog.RepresentativeCore();
        bot.LauncherPartId = selected.Parts.Where(p => core.Launchers.TryGetValue(p.PartId, out var l)
                && core.MissileTypes.ContainsKey(l.ExpendabletypeId)).Select(p => (short?)p.PartId).FirstOrDefault();
        bot.MissileReadyTime = bot.LauncherPartId is { } id ? Catalog.LauncherReadyTime(id) : 0;
        bot.MineDispenserPartId = FindMineDispenser(selected.Parts);
        bot.PendingTechLoadout = selected;
        ApplyCivCoverageDuty(bot, selected.CoverageDuty);
    }

    private static bool RepickRelaunchLoadout(ActiveBot bot, ConnectionSession cs)
    {
        if (!bot.TechLoadouts) return true;
        lock (cs.Gate)
        {
            if (CurrentLoadoutShop(cs, bot.Side, bot.ShipId) is not { } shop) return false;
            if (bot.CivOriginalRole is { } original && !bot.FinaleBomberActive && !bot.FinaleBomberReserved)
                ApplyCivCoverageDuty(bot, null);
            shop = shop with { FleetSize = bot.CivFleetSize };
            TechLoadoutSelector.Selection? selected = null;
            if (bot.LoadoutRefused && bot.PreviousLegalLoadout is { } previous
                && previous.Price <= shop.Budget && TechLoadoutSelector.Legal(Catalog.RepresentativeCore(), shop.Civ,
                    shop.Techs, shop.DockType, previous.HullId, previous.Parts,
                    boarding: ConquestGame(cs) && bot.Role.Equals("boarder", StringComparison.OrdinalIgnoreCase)))
                selected = previous with { Reason = $"refusal fallback to previous legal loadout; {previous.Reason}" };
            // AP1E — the player's own ship first. Refused by the server: the pilot's choice, this once.
            bool own = selected is null && bot.Chosen is not null && !bot.LoadoutRefused
                && (selected = ChosenLoadout(bot.Chosen, shop, cs.World.Ships[bot.ShipId].HullId)) is not null;
            if (selected is null)
            {
                if (bot.LoadoutRefused && bot.PendingTechLoadout is { } denied)
                    shop = shop with { Budget = Math.Min(shop.Budget, denied.Price - 1) };
                selected = PickEarlyStrikeFit(bot, shop);   // MA-034 — null without early strikes
                selected ??= PickFinalePreparationFit(bot, shop);   // FP1 — the ship the preparation chose
            }
            if (selected is null)
            {
                DataStationTypeIGC? target = null;
                if (bot.FinaleBomberActive && bot.Finale is { } run && run.Plans.TryGetValue(bot.Side, out var plan))
                    target = Catalog.RepresentativeCore().StationTypes[plan.TargetTypeId];
                bool economyFree = bot.EconomyFree;
                Showcase.HullRole role = Showcase.HullRole.Fighter;
                if (Enum.TryParse<Showcase.HullRole>(bot.Role, true, out var parsedRole)) role = parsedRole;
                selected = PickTechLoadout(shop, economyFree ? Showcase.HullRole.Fighter : role, target,
                    allowRoleFallback: !bot.FinaleBomberActive, support: !economyFree && IsSupport(bot),
                    defensiveMines: !economyFree && bot.DefensiveMineDuty, medevacScout: !economyFree && bot.MedevacScout,
                    alephFieldMines: !economyFree && bot.AlephFieldDuty,
                    varied: !economyFree && bot.Variety, varietySeed: bot.VarietySeed,
                    preferTurretBomber: !economyFree && role == Showcase.HullRole.Bomber && !bot.FinaleBomberActive,
                    boarding: !economyFree && ConquestGame(cs) && bot.Role.Equals("boarder", StringComparison.OrdinalIgnoreCase),
                    preserveFinaleFit: bot.FinaleBomberActive, economyFree: economyFree);
                if (selected is null && bot.FinaleBomberActive && target is { } station
                    && (cs.World.ResearchBriefing?.TechMode == "research" || ConquestGame(cs)))
                {
                    selected = TechLoadoutSelector.SelectAvailableStrike(Catalog.RepresentativeCore(), shop.Civ,
                        shop.Techs, shop.DockType, station, shop.Budget);
                    selected ??= PickTechLoadout(shop, role, target, allowRoleFallback: true) is { } available
                        ? available with { Reason = (ConquestGame(cs)
                            ? "conquest: awaiting a legal station-damaging loadout; continuing with available combat equipment; "
                            : "research finale: no legal station-damaging loadout; proceeding with best available combat loadout; bounded server finale armed; ") + available.Reason }
                        : null;
                }
            }
            if (selected is null)
            {
                string warning = $"[loadout] {bot.Name}: no legal affordable {bot.Role} at dockType={shop.DockType}, techBits={shop.Techs.PopCount}, wallet={shop.Budget}; waiting";
                if (bot.GrantWarning != warning) Console.WriteLine(warning);
                bot.GrantWarning = warning;
                return false;
            }
            if (ResonatorDuty(bot))
                selected = WithResonator(Catalog.RepresentativeCore(), shop.Civ, shop.Techs, shop.DockType, shop.Budget, selected);
            if (!own && (NovaDuty(bot) || WantsNovaBomb(bot)))
                selected = WithNovaBomb(Catalog.RepresentativeCore(), shop.Civ, shop.Techs, shop.DockType, shop.Budget, selected);
            ApplyTechLoadout(bot, selected);
            Console.WriteLine($"[loadout] {bot.Name}: dockType={shop.DockType}; {selected.Reason}");
            return true;
        }
    }
}
