using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;

namespace Allegiance.Tools.McpSpawner;

internal sealed partial class BotManager
{
    // MA-034 — strikes before the final phase. A side that has seen an enemy base it can destroy sends part of its
    // pilots to the dock for legal station weapons, holds them at home until enough are armed, and then flies the
    // same massed wave as the finale (BotManager.StrikeMass.cs). After the wave everybody returns to ordinary duty
    // and the side looks again. The final phase starts at its usual time and takes over whatever is under way.

    /// <summary>The most bombers this wave may ask for. Without early strikes: the configured wing, even when the
    /// side has fewer pilots. With them: never more than the side has, less a home guard before the final phase.</summary>
    private static int FinaleWingCap(FinaleRun run, FinalePlan plan, short side)
    {
        int combatants = run.Bots.Count(b => b.Side == side && !IsSupport(b) && IsParticipating(b));
        if (run.Settings.EarlyStrikes && (plan.EarlyWave || run.TriggeredAt is null))
            return EarlyStrikePolicy.WingCap(combatants, Math.Min(run.Settings.MaxWing, StrikeVolley.MaxPlannedBombers));
        return Math.Clamp(Math.Min(run.Settings.MaxWing, run.Settings.EarlyStrikes ? combatants : Math.Max(combatants, run.Settings.Bombers)),
            1, StrikeVolley.MaxPlannedBombers);
    }

    /// <summary>The finale's age. An early-strike run is registered at once, so its clock starts where the ordinary
    /// registration would have: when every side has seen an enemy base, or after the same scouting grace.</summary>
    private static double FinaleAge(FinaleRun run, double now)
    {
        if (run.ClockFrom is null && (run.Plans.Values.All(p => p.ObservedTarget)
            || now - run.Created >= ScoutOpening.PendingArmGraceSeconds)) run.ClockFrom = now;
        return run.ClockFrom is { } from ? now - from : 0;
    }

    /// <summary>Once a second per run, under the run lock, until the final phase starts.</summary>
    private void EarlyStrikeTick(FinaleRun run, ActiveBot[] bots, double now)
    {
        if (!run.Settings.EarlyStrikes) return;
        foreach (var (side, plan) in run.Plans.OrderBy(kv => kv.Key))
        {
            if (HumanCommands(side) || !ShowcaseFinale.SideSelected(run.Settings.Side, side)
                || (HasMultipleEnemies && !MultiSideActive(side))) continue;
            if (plan.EarlyWave)
            {
                if (plan.KilledAt is not null) EndEarlyStrike(run, plan, side, now, "base destroyed");
                else if (plan.GoTime is { } go && now > go)
                {
                    // Released bombers press on after the volley window; a dead one does not fly back alone.
                    foreach (var lost in run.Bots.Where(b => b.Side == side && b.IsPod && plan.GoMembers.Contains(b.ShipId)).ToArray())
                    { plan.GoMembers.Remove(lost.ShipId); ReleaseEarlyBot(lost); }
                    if (plan.WaveEndLogged && (plan.GoMembers.Count == 0 || now >= go + EarlyStrikePolicy.AttackSeconds))
                        EndEarlyStrike(run, plan, side, now, "wave spent");
                }
                else if (plan.GoTime is null && now >= plan.EarlyRecallAt) EndEarlyStrike(run, plan, side, now, "recalled, wing too small at the target");
                continue;
            }
            if (plan.TargetId == FinalePlan.NoTarget) continue;
            var wing = bots.Where(b => b.Side == side && !IsSupport(b)).ToArray();
            if (plan.PrearmAt is not { } since)
            {
                if (now < plan.EarlyCheckAt) continue;
                plan.EarlyCheckAt = now + EarlyStrikePolicy.CheckSeconds;
                PrepareEarlyStrike(run, plan, side, wing, now);
                continue;
            }
            if (!plan.TargetHeldBySide) { EndEarlyStrike(run, plan, side, now, "target gone"); continue; }
            ReserveEarlyWing(plan, wing, now);   // replaces pilots that left the match
            ResumeEarlyRefits(run, plan, wing, now);
            var ready = ReadyForEarlyStrike(plan, wing, out double travel);
            ready = StrongestEarlyWing(plan, ready);
            if (ready.Length > plan.EarlyArmedPeak) { plan.EarlyArmedPeak = ready.Length; plan.EarlyGrowthAt = now; }
            var need = EarlyStrikeNeed(run, plan, side, plan.TargetTypeId, ready.Select(b => FinaleGrantedStrikeLoadout(b)).ToArray());
            int cap = FinaleWingCap(run, plan, side);
            bool opening = false;
            if (run.Settings.RepeatedRuns)
            {
                need = EarlyStrikePolicy.OneRun(need, cap);
                cap = Math.Min(cap, Math.Max(1, plan.EarlyWing));
                opening = need is { LoadoutCount: > 0, CanKill: true } && ready.Length >= Math.Max(2, need.KillBombers)
                    && run.Kills.Any(k => k.Side == side && now - k.At <= EarlyStrikePolicy.OpeningSeconds);
            }
            if (opening || EarlyStrikePolicy.ShouldLaunch(true, ready.Length, need, cap, now - plan.EarlyGrowthAt, now - since))
            {
                plan.EarlyWave = true;
                run.EarlySides.Add(side);
                // Refits still at the dock would only trickle after the wave.
                foreach (var late in wing.Where(b => b.FinaleBomberReserved && !ready.Contains(b))) ReleaseEarlyBot(late);
                ArmFinaleSide(run, side, ready, now);
                int escorts = run.Settings.RepeatedRuns ? SendEarlyEscorts(run, plan, wing, ready, now) : 0;
                plan.EarlyRecallAt = now + 1.5 * travel + EarlyStrikePolicy.GatherSeconds;
                Console.WriteLine($"[early-strike] side={side} launch t={now - run.Created:F0}s target=station#{plan.TargetId} "
                    + $"sector={plan.Sector} armed={ready.Length} kill={need.KillBombers} wanted={plan.EarlyWing} "
                    + $"prepared={now - since:F0}s flight={travel:F0}s home={wing.Length - ready.Length - escorts}"
                    + (run.Settings.RepeatedRuns ? $" escorts={escorts}{(opening ? " opening=true" : "")}" : ""));
            }
            else if (now - since >= EarlyStrikePolicy.PrepareSeconds && ready.Length == 0 || now - since >= EarlyStrikePolicy.GiveUpSeconds)
                EndEarlyStrike(run, plan, side, now, $"stood down, {ready.Length} armed of {need.KillBombers}");
        }
    }

    // Every base this side has seen, against the station weapons its docks sell now.
    private void PrepareEarlyStrike(FinaleRun run, FinalePlan plan, short side, ActiveBot[] wing, double now)
    {
        if (wing.FirstOrDefault(b => !b.IsPod) is not { } buyer) return;
        var core = Catalog.RepresentativeCore();
        var known = ObservedFinaleStations(side, run.Bots.Where(b => b.Side == side).ToArray(), [])
            .Where(s => core.StationTypes.ContainsKey(s.StationTypeId) && s.Position is { Length: 3 }
                && (!HasMultipleEnemies || MultiSideActive(s.SideId)) && KnownRoute(buyer, s.ClusterId)).ToArray();
        var weapons = new Dictionary<short, StrikeVolley.Loadout?>();
        foreach (short type in known.Select(s => s.StationTypeId).Distinct())
            weapons[type] = EarlyStrikeShop(buyer, core.StationTypes[type])?.Loadout is { } sold
                ? StrikeVolley.FromParts(core, sold.HullId, sold.Parts) : null;
        var pick = EarlyStrikePolicy.PickTarget(known.Select(s => new EarlyStrikePolicy.Option(s.StationId,
            core.StationTypes[s.StationTypeId].HasCapability(DataStationTypeIGC.SabmRestart),
            EarlyStrikeNeed(run, plan, side, s.StationTypeId, [weapons[s.StationTypeId]]))), FinaleWingCap(run, plan, side));
        if (pick is not { } chosen)
        {
            string hold = known.Length == 0 ? "no route to a known base"
                : weapons.Values.All(w => w is null) ? "no station weapon for sale" : "every known base too strong for the wing";
            if (hold != plan.EarlyHoldLogged)
                Console.WriteLine($"[early-strike] side={side} hold t={now - run.Created:F0}s: {hold} known={known.Length} cap={FinaleWingCap(run, plan, side)}");
            plan.EarlyHoldLogged = hold;
            return;
        }
        var target = known.First(s => s.StationId == chosen.Station);
        plan.TargetId = target.StationId; plan.TargetSide = target.SideId;
        plan.Sector = target.ClusterId; plan.TargetTypeId = target.StationTypeId;
        plan.TargetPosition = Vec3(target.Position);
        plan.ObservedTarget = plan.TargetHeldBySide = true;
        plan.EarlyWing = FinaleWingCap(run, plan, side);
        if (run.Settings.RepeatedRuns)
            plan.EarlyWing = EarlyStrikePolicy.Useful(EarlyStrikePolicy.OneRun(chosen.Need, plan.EarlyWing), plan.EarlyWing);
        plan.EarlyArmedPeak = 0;
        plan.PrearmAt ??= now;
        plan.EarlyGrowthAt = now;
        plan.EarlyHoldLogged = null;
        ReserveEarlyWing(plan, wing, now);
        Console.WriteLine($"[early-strike] side={side} prepare t={now - run.Created:F0}s target=station#{plan.TargetId} sector={plan.Sector} "
            + $"wing={plan.EarlyWing} kill={chosen.Need.KillBombers} cap={FinaleWingCap(run, plan, side)} pilots={wing.Length}");
    }

    /// <summary>The nearest own base that sells a bomber able to hurt the target.</summary>
    private static (DataStationIGC Station, ShowcaseFinale.StrikeLoadout Loadout)? EarlyStrikeShop(ActiveBot bot, DataStationTypeIGC target)
    {
        if (bot.Cs is not { } cs) return null;
        var core = Catalog.RepresentativeCore();
        var shops = new List<(DataStationIGC Station, int Hops, float Distance)>();
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var own)) return null;
            foreach (var s in cs.World.Stations.Values)
            {
                if (s.SideId != bot.Side || s.Position is not { Length: 3 } || !core.StationTypes.TryGetValue(s.StationTypeId, out var type)
                    || !type.HasCapability(DataStationTypeIGC.SabmRestart)) continue;
                int hops = own.SectorId == s.ClusterId ? 0 : cs.World.Graph?.FindShortestPath(own.SectorId, s.ClusterId)?.Count ?? int.MaxValue;
                shops.Add((s, hops, own.Latest is { } pose ? (Vec3(s.Position) - pose.Position).LengthSquared() : 0));
            }
        }
        foreach (var shop in shops.Where(s => s.Hops < int.MaxValue).OrderBy(s => s.Hops).ThenBy(s => s.Distance).ThenBy(s => s.Station.StationId))
            if (SelectEarlyLoadout(bot, target, shop.Station.StationId) is { } sold) return (shop.Station, sold);
        return null;
    }

    /// <summary>The bomber that needs the fewest pilots for this target: the cloaked one carries fewer rounds.</summary>
    private static ShowcaseFinale.StrikeLoadout? SelectEarlyLoadout(ActiveBot bot, DataStationTypeIGC target, short? shopAt)
    {
        var core = Catalog.RepresentativeCore();
        var profile = StrikeVolley.StationProfile.From(core, target);
        if (SelectFinaleLoadoutAt(bot, target, shopAt) is not { } best) return null;
        var heavy = SelectFinaleLoadoutAt(bot, target, shopAt, preferTurretCarrier: true);
        int Kill(ShowcaseFinale.StrikeLoadout l) => StrikeVolley.Compute(profile, [StrikeVolley.FromParts(core, l.HullId, l.Parts)],
            StrikeVolley.MaxPlannedBombers) is { LoadoutCount: > 0, CanKill: true } need ? need.KillBombers : int.MaxValue;
        return heavy is not null && Kill(heavy) < Kill(best) ? heavy : best;
    }

    // The purchase of a pilot preparing for an early strike, whatever its ordinary role. Null: it buys its usual ship.
    private static TechLoadoutSelector.Selection? PickEarlyStrikeFit(ActiveBot bot, LoadoutShop shop)
    {
        var core = Catalog.RepresentativeCore();
        if (!bot.FinaleBomberReserved || bot.Finale is not { Rotated: false, TriggeredAt: null, Settings.EarlyStrikes: true } run
            || !run.Plans.TryGetValue(bot.Side, out var plan) || plan.PrearmAt is null && !bot.FinaleRefitting
            || !core.StationTypes.TryGetValue(plan.TargetTypeId, out var target)) return null;
        var profile = StrikeVolley.StationProfile.From(core, target);
        return new[] { TechLoadoutSelector.StrikeHullPref.Best, TechLoadoutSelector.StrikeHullPref.TurretCarrier }
            .Select(pref => TechLoadoutSelector.Select(core, shop.Civ, Showcase.HullRole.Bomber, shop.Techs, shop.DockType,
                target, shop.Budget, strikePref: pref))
            .Where(s => s?.Strike is not null).MinBy(s => StrikeVolley.Compute(profile,
                [StrikeVolley.FromParts(core, s!.HullId, s.Parts)], StrikeVolley.MaxPlannedBombers).KillBombers);
    }

    // A reserved pilot inside the preparation window buys the ship the preparation chose (FP1). Null: it buys its
    // usual ship, as before — the default (finale_prearm_minutes = 0) never opens the window, so this stays dead.
    // MA-034's gate above is tried first: with both options on its early strike keeps its own choice.
    private static TechLoadoutSelector.Selection? PickFinalePreparationFit(ActiveBot bot, LoadoutShop shop)
    {
        if (!bot.FinaleBomberReserved || bot.Finale is not { Rotated: false, TriggeredAt: null } run
            || !(run.Settings.PrearmMinutes > 0) || !run.Plans.TryGetValue(bot.Side, out var plan)
            || (plan.PrearmAt is null && !bot.FinaleRefitting)
            || !Catalog.RepresentativeCore().StationTypes.ContainsKey(plan.TargetTypeId)) return null;
        var loadout = FinalePreparationLoadout(bot, run, plan,
            LiveLoneWolves(run, bot.Side) < ResearchTactics.MaxLoneWolves);
        // Money: the same shop check the ordinary purchase makes. Technology and the station are already gated
        // inside SelectFinaleLoadout/SelectEarlyLoadout (the dock type and the side's real techs).
        if (loadout is null || loadout.Price > shop.Budget) return null;
        return new TechLoadoutSelector.Selection(loadout.HullId, loadout.HullName, loadout.Parts, loadout.Price,
            $"finale preparation: {loadout.HullName} for the final attack; {loadout.TargetName}", Strike: loadout);
    }

    // A pilot that died on the way, or could not pay at the dock, came back in an ordinary ship. It tries again.
    private static void ResumeEarlyRefits(FinaleRun run, FinalePlan plan, ActiveBot[] wing, double now)
    {
        foreach (var bot in wing)
            if (bot.FinaleBomberReserved && bot.FinalePreparationRefitUsed && !bot.FinaleRefitting && !bot.IsPod
                && now >= bot.FinaleRefitCheckAt + EarlyStrikePolicy.RefitRetrySeconds && !FinaleCarriesStrikeHardware(bot, plan))
                bot.FinalePreparationRefitUsed = false;
    }

    private static StrikeVolley.Requirement EarlyStrikeNeed(FinaleRun run, FinalePlan plan, short side,
        short stationType, StrikeVolley.Loadout?[] weapons)
        => StrikeVolley.Profile(Catalog.RepresentativeCore(), stationType) is { } profile
            ? StrikeVolley.Compute(profile, weapons, FinaleWingCap(run, plan, side)
                * (run.Settings.RepeatedRuns ? EarlyStrikePolicy.MaxRuns : 1)) : default;

    /// <summary>P1156b2 — the fighters that stayed out of the wing go with it.</summary>
    private static int SendEarlyEscorts(FinaleRun run, FinalePlan plan, ActiveBot[] wing, ActiveBot[] bombers, double now)
    {
        var escorts = wing.Where(b => !b.IsPod && !b.FinaleBomberReserved && !bombers.Contains(b) && IsFinaleFighter(b))
            .OrderBy(b => b.ShipId).Take(EarlyStrikePolicy.Escorts(wing.Length, bombers.Length)).ToArray();
        foreach (var bot in escorts)
        {
            bot.FinaleEscort = true;
            OrderFinaleWingBot(bot, run, plan, now);
        }
        return plan.EscortBudget = escorts.Length;
    }

    // Bombers first, then whoever already carries station weapons. Pods join when they relaunch.
    private static void ReserveEarlyWing(FinalePlan plan, ActiveBot[] wing, double now)
    {
        int reserved = wing.Count(b => b.FinaleBomberReserved);
        if (reserved >= plan.EarlyWing) return;
        foreach (var bot in wing.Where(b => !b.FinaleBomberReserved && !b.FinaleEscort && MayBomb(b))
                     .OrderByDescending(b => FinaleCarriesStrikeHardware(b, plan))
                     .ThenByDescending(b => b.Role.Equals("bomber", StringComparison.OrdinalIgnoreCase))
                     .ThenBy(b => b.Finale?.Settings.RepeatedRuns == true && IsFinaleFighter(b))   // P1156b2: they can escort
                     .ThenBy(b => b.IsPod).ThenBy(b => b.ShipId).Take(plan.EarlyWing - reserved))
        {
            bot.FinaleBomberReserved = true;
            bot.FinalePreparationRefitUsed = false;
            bot.FinaleRefitCheckAt = now;
        }
    }

    private static ActiveBot[] ReadyForEarlyStrike(FinalePlan plan, ActiveBot[] wing, out double travel)
    {
        var core = Catalog.RepresentativeCore();
        var ready = new List<ActiveBot>();
        travel = 0;
        if (plan.TargetPosition is not { } position) return [];
        foreach (var bot in wing)
        {
            if (!bot.FinaleBomberReserved || bot.IsPod || bot.FinaleRefitting || bot.Cs is not { } cs
                || !FinaleCarriesStrikeHardware(bot, plan)) continue;
            double seconds;
            lock (cs.Gate)
                seconds = cs.World.Ships.TryGetValue(bot.ShipId, out var own) && !own.IsDead && own.StationId < 0
                    ? FinaleTravelSeconds(core, cs.World, own, plan.Sector, position) : double.PositiveInfinity;
            if (!double.IsFinite(seconds)) continue;
            ready.Add(bot);
            travel = Math.Max(travel, seconds);
        }
        return ready.ToArray();
    }

    private static ActiveBot[] StrongestEarlyWing(FinalePlan plan, ActiveBot[] ready)
    {
        if (ready.Length < 2 || StrikeVolley.Profile(Catalog.RepresentativeCore(), plan.TargetTypeId) is not { } profile) return ready;
        var kills = ready.Select(b => StrikeVolley.Compute(profile, [FinaleGrantedStrikeLoadout(b)], StrikeVolley.MaxPlannedBombers)
            is { LoadoutCount: > 0, CanKill: true } need ? need.KillBombers : 2 * StrikeVolley.MaxPlannedBombers).ToArray();
        int accepted = EarlyStrikePolicy.WeakestAccepted(kills);
        return ready.Where((_, i) => kills[i] <= accepted).ToArray();
    }

    private static bool KnownRoute(ActiveBot bot, short sector)
    {
        if (bot.Cs is not { } cs) return false;
        lock (cs.Gate)
            return cs.World.Ships.TryGetValue(bot.ShipId, out var own)
                && (own.SectorId == sector || cs.World.Graph?.FindShortestPath(own.SectorId, sector) is { Count: > 0 });
    }

    /// <summary>An armed pilot keeps its magazine and waits beside its own base.</summary>
    private static bool HoldEarlyStrikeAtHome(ActiveBot bot, ConnectionSession cs)
    {
        Vector3? home = null;
        lock (cs.Gate)
            if (cs.World.Ships.TryGetValue(bot.ShipId, out var own))
                foreach (var station in cs.World.Stations.Values)
                    if (station.SideId == bot.Side && station.ClusterId == own.SectorId && station.Position is { Length: 3 } p)
                    { home = Vec3(p); break; }
        if (home is not { } centre) return false;
        CombatFlyTo(bot, centre + new Vector3(700, 0, 0), 100, 400, 0);
        return true;
    }

    /// <summary>Back to ordinary duty with the hardware the pilot really has.</summary>
    private static void ReleaseEarlyBot(ActiveBot bot)
    {
        bot.FinaleEscort = bot.FinaleBomberActive = bot.FinaleGrantVerified = bot.FinaleLoneWolf = false;
        bot.FinaleReleaseLogged = bot.FinaleStrikeSpent = bot.FinalePreparationRefitUsed = false;
        bot.FinaleReleaseAt = null;
        bot.AcceptedAtRelease = null;
        bot.EnvelopeStation = -1;
        // A pilot on its way through the dock finishes that purchase first; ResetNewLife ends the refit.
        bot.FinaleBomberReserved = bot.FinaleRefitting;
        if (bot.FinaleRefitting) return;
        if (bot.FinaleOriginal is not null) RestoreFinaleLoadout(bot, currentHardware: !bot.IsPod);
        bot.TargetId = bot.OrderedTargetId = null;
        bot.RoutePath = null; bot.RouteIndex = -1;
        bot.Arrived = false; bot.ArrivedAt = null;
        bot.Path.Clear(); bot.PathGoal = -1;
    }

    private static void EndEarlyStrike(FinaleRun run, FinalePlan plan, short side, double now, string reason)
    {
        Console.WriteLine($"[early-strike] side={side} end t={now - run.Created:F0}s target=station#{plan.TargetId}: {reason}");
        foreach (var bot in run.Bots)
            if (bot.Side == side && (bot.FinaleBomberReserved || bot.FinaleEscort)) ReleaseEarlyBot(bot);
        run.EarlySides.Remove(side);
        if (run.EarlySides.Count == 0) run.StrikeStartedAt = null;
        plan.EarlyWave = false;
        plan.PrearmAt = null;
        plan.EarlyRecallAt = double.PositiveInfinity;
        plan.EarlyCheckAt = now + EarlyStrikePolicy.RegroupSeconds;
        plan.GoTime = null;
        plan.GoMembers.Clear();
        plan.StagingSince = null;
        if (plan.KilledAt is null && plan.TargetHeldBySide) return;
        // ResolveFinaleTargets gives the side its next seen base on the following pass.
        plan.TargetId = FinalePlan.NoTarget;
        plan.KilledAt = null;
        plan.KilledEvidence = null;
        plan.ObservedTarget = plan.TargetHeldBySide = plan.NoTargetLogged = false;
    }
}
