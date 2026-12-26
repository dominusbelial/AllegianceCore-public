using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Content;
using Allegiance.Core.Identity;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>P1171b — bots that understand infection: the infected one goes home to be cured, the hive finishes what it
/// began. The rules are in <c>InfectionPolicy.cs</c>. Outside zombie games <see cref="ActiveBot.Zombie"/> stays null
/// and nothing here runs.</summary>
internal sealed partial class BotManager
{
    private readonly InfectionBotOptions? _infectionOptions = InfectionBotOptions.Read(DriverEnvironment.Get);
    private static readonly string[] BotCallsigns = BotNameRules.Defaults();

    private sealed partial class ActiveBot
    {
        public ZombiePilot? Zombie;
    }

    /// <summary>One bot's zombie game. It is filled from that bot's own connection only; nothing is shared between bots,
    /// because one process may fly both sides.</summary>
    private sealed class ZombiePilot(InfectionBotOptions options)
    {
        public readonly InfectionBotOptions Options = options;

        // Its own infection.
        public bool Retreating;
        public double? InfectedAt, DockedAt;
        public int LastPercent;
        public InfectionAnswer Answer;
        public readonly Queue<(double At, float Hull, int Percent)> Recent = new();

        // The hive's side of it.
        public bool Hunts;                                     // flies for the hive and has a Lance
        public (short Part, int Mount)[] Guns = [];
        public readonly InfectionSight Sight = new();
        public readonly Dictionary<short, double> LeaveAlone = [];   // given up, until when
        public readonly Dictionary<short, bool> NearBase = [];       // where each enemy ship was last seen
        public short? Victim;
        public double ChaseBegun, SeenAt, NearBaseFor, LastTick, BestGuess;
        public (short Ship, double Begun, double At, double Guess)? Destroyed;
        public long KillCursor = -1;

        public void NewLife()
        {
            Clean();
            Victim = null;
        }

        /// <summary>No infection of its own. Its chase has nothing to do with that.</summary>
        public void Clean()
        {
            Retreating = false;
            InfectedAt = DockedAt = null;
            LastPercent = 0;
            Answer = InfectionAnswer.Healthy;
            Recent.Clear();
        }
    }

    private static void LogInfection(ActiveBot bot, string text) =>
        Console.WriteLine($"[infection-bot] side {bot.Side} {bot.Name} (ship {bot.ShipId}) {text}");

    /// <summary>The server names the zombie rules at logon (MA-042); there is nothing to configure.</summary>
    private void RefreshZombieGame(ActiveBot bot, ConnectionSession cs)
    {
        if (_infectionOptions is not { Enabled: true } options
            || cs.RequiredTerms?.Rulesets.Any(r => r.Name == KnownRulesets.Zombie.Name) != true) { bot.Zombie = null; return; }
        var z = bot.Zombie ??= new(options);
        IReadOnlyList<ExpandedPartData>? parts;
        lock (cs.Gate) parts = cs.World.Ships.GetValueOrDefault(bot.ShipId)?.Loadout;
        z.Guns = Guns(parts ?? bot.Granted.Parts);
        // Where only one side is the AI's, a captured Lance makes no hive out of the other.
        z.Hunts = (_humansVsAi is null || bot.Side == _humansVsAi.AiSide) && z.Guns.Any(g => options.InfectingParts.Contains(g.Part));
    }

    private static (short Part, int Mount)[] Guns(IReadOnlyList<ExpandedPartData>? parts)
    {
        if (parts is null) return [];
        var core = Catalog.RepresentativeCore();
        return [.. parts.Where(p => p.Amount > 0 && p.MountId <= ShipControlState.SelectedWeaponMask
                && core.PartTypes.TryGetValue(p.PartId, out var part) && part.Type is DataPartTypeIGC.Weapon)
            .OrderBy(p => p.MountId).Select(p => (p.PartId, (int)p.MountId))];
    }

    // ── The infected bot ───────────────────────────────────────────────────

    /// <summary>On a strike that has left, or on the way to a place its commander named. The escort and bomber marks alone say
    /// nothing: bots carry them long before. An order to attack a ship is an ordinary fight.</summary>
    private static bool OnStrike(ActiveBot bot) => bot.FinaleBomberActive || HasFinaleDestination(bot)
        || Volatile.Read(ref bot.AcceptedRaidOrder) is not null || bot.OrderedCommand is { TargetType: not IgcObjectType.Ship };

    /// <summary>True while the bot flies home to be cured.</summary>
    private bool TryDriveInfectionRetreat(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (bot.Zombie is not { } z) return false;
        InfectionRetreat.View view;
        DataStationIGC home = default;
        lock (cs.Gate)
        {
            var world = cs.World;
            var infection = world.Infection;       // this bot's own meter; no other bot's is ever read
            if (!infection.Active || infection.Cure || !world.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose)
            {
                if (z.Retreating && !infection.Active) LogInfection(bot, "is no longer infected and fights on");
                z.Clean();
                return false;
            }
            z.InfectedAt ??= now;
            z.LastPercent = infection.Percent;
            z.Recent.Enqueue((now, pose.HullFraction, infection.Percent));
            while (z.Recent.Count > 1 && now - z.Recent.Peek().At > InfectionRetreat.LossWindowSeconds) z.Recent.Dequeue();
            if (infection.Percent < InfectionRetreat.DockAtPercent) return false;

            var core = Catalog.RepresentativeCore();
            double travel = double.PositiveInfinity;
            foreach (var station in DockableHomes(bot, cs))
            {
                double seconds = FinaleTravelSeconds(core, world, me, station.ClusterId, Vec3(station.Position), stopShort: 0);
                if (seconds < travel || double.IsFinite(seconds) && home.Position is not null && seconds == travel
                    && FlagDistance(bot, station.ClusterId, Vec3(station.Position)) < FlagDistance(bot, home.ClusterId, Vec3(home.Position)))
                    (travel, home) = (seconds, station);
            }
            var first = z.Recent.Peek();
            double span = Math.Max(.5, now - first.At);
            view = new(infection.Percent, !infection.Carried, OnStrike(bot), now - z.InfectedAt.Value, travel, pose.HullFraction,
                Math.Max(0, first.Hull - pose.HullFraction) / span, Math.Max(0, infection.Percent - first.Percent) / span);
        }
        var answer = InfectionRetreat.Decide(view);
        // Once on the way there is no turning back under fire: that would be two halves of a bad idea.
        if (z.Retreating && answer is InfectionAnswer.WouldDie or InfectionAnswer.KeepStrike) answer = InfectionAnswer.Dock;
        if (answer != z.Answer)
        {
            z.Answer = answer;
            if (BotDecisionRecorder.IsEnabled) BotDecisionRecorder.Record("Infection", "Retreat", view, new { answer });
            string why = answer switch
            {
                InfectionAnswer.Dock => $"broke off to dock at station {home.StationId}, about {view.TravelSeconds:F0} s away",
                InfectionAnswer.CannotCure => "fights on: docking would not cure it",
                InfectionAnswer.NoStation => "fights on: no station to dock at",
                InfectionAnswer.KeepStrike => "fights on: on a strike",
                _ => "fights on: would not get away",
            };
            LogInfection(bot, FormattableString.Invariant($"infected {view.Percent} %, hull {view.Hull:P0}: {why}"));
        }
        if (answer != InfectionAnswer.Dock) { z.Retreating = false; return false; }
        z.Retreating = true;
        bot.TargetId = null;
        FlyHomeToDock(bot, cs, home, now);
        return true;
    }

    /// <summary>Docked after a retreat: the cure is the server's. Stay while an enemy waits outside, but not for ever,
    /// then buy and launch by the ordinary path.</summary>
    private bool HoldInfectionDock(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (bot.Zombie is not { } z || !z.Retreating && z.DockedAt is null) return false;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var me) || me.StationId < 0 || Catalog.IsLifepodHull(me.HullId))
            {
                z.DockedAt = null;
                return false;
            }
            if (z.DockedAt is null) { z.DockedAt = now; bot.TargetId = null; }
            if (cs.World.Infection.Active && now - z.DockedAt < 3) return true;   // the reading ends a moment after the dock
            if (z.Retreating)
            {
                LogInfection(bot, cs.World.Infection.Active ? "docked but was not cured" : $"cured by docking at station {me.StationId} (was {z.LastPercent} %)");
                z.Retreating = false;
            }
            if (now - z.DockedAt < InfectionRetreat.LaunchWaitSeconds && EnemyOutside(bot, cs, me.StationId)) return true;
            z.NewLife();
        }
        bot.MissionLaunchPending = true;
        return false;
    }

    private static bool EnemyOutside(ActiveBot bot, ConnectionSession cs, short stationId) =>
        cs.World.Stations.TryGetValue(stationId, out var station) && station.Position is { Length: 3 }
        && cs.World.Ships.Values.Any(s => s.SectorId == station.ClusterId && s.SideId != bot.Side
            && !cs.World.AreAllied(bot.Side, s.SideId) && FlagVisible(cs.World, s) && !Catalog.IsLifepodHull(s.HullId)
            && CombatTargetSelector.ClassifyTargetId(s.HullId) != BotTargetClass.MinerDrone
            && (s.Latest!.Position - Vec3(station.Position)).Length() < InfectionRetreat.LaunchClearDistance);

    /// <summary>The ship is gone. A bot whose meter filled loses the ship too, and stays on its side.</summary>
    private static void NoteInfectionDeath(ActiveBot bot)
    {
        if (bot.Zombie is not { } z) return;
        if (z.Retreating) LogInfection(bot, $"died on the way to dock, infected {z.LastPercent} %");
        z.NewLife();
    }

    // ── The hive bot ───────────────────────────────────────────────────────

    /// <summary>What a hive bot can fairly know: the server's list of bot logins, which it sends to every logged-in bot of a
    /// Humans vs AI game, and otherwise the callsign, which everybody can read. AP1D: the AI pilot looks out of the player's own client,
    /// where bots have pilot names; a person whose ship the AI flies has such a name for a while and stays a person.</summary>
    private static bool KnownBot(ClientWorld world, ShipEntity ship) => world.BotLoginShips?.Contains(ship.ShipId)
        ?? (world.ShowBotPilotNames ? BotPilotNames.IsBot(ship.Player?.CharacterName ?? ship.CharacterName ?? "") && !world.AiPilotShips.Contains(ship.ShipId) : (bool?)null)
        ?? BotNameRules.IsBot(BotCallsigns, ship.Player?.CharacterName ?? ship.CharacterName ?? "");

    /// <summary>A pilot whom a full meter would bring over: a person, in a hull that can be infected
    /// (<c>zombieMode.immuneClasses</c>, at their defaults).</summary>
    private static bool Convertible(ClientWorld world, ShipEntity ship, short side) =>
        ship.SideId >= 0 && ship.SideId != side && !world.AreAllied(side, ship.SideId) && ship.ParentId < 0
        && ship.Player is { IsHuman: true } && !KnownBot(world, ship)
        && Catalog.RepresentativeCore().HullTypes.TryGetValue(ship.HullId, out var hull) && hull.HasCapability(DataHullTypeIGC.HabmFighter)
        && !hull.HasCapability(DataHullTypeIGC.HabmLifepod) && !hull.HasCapability(DataHullTypeIGC.HabmMiner)
        && !hull.HasCapability(DataHullTypeIGC.HabmBuilder);

    /// <summary>A hull hit this bot's client was shown, by itself or a teammate. The caller holds the gate.</summary>
    private static void NoteLanceHit(ActiveBot bot, ClientWorld world, HullHitEntity hit, double now)
    {
        if (bot.Zombie is not { Hunts: true } z || hit.AbsorbedByShield
            || !world.Ships.TryGetValue(hit.SourceId, out var shooter)
            || !world.Ships.TryGetValue(hit.TargetId, out var target) || target.SideId == bot.Side) return;
        var guns = hit.SourceId == bot.ShipId ? z.Guns : shooter.SideId == bot.Side ? Guns(shooter.Loadout) : [];
        short[] lances = [.. guns.Select(g => g.Part).Where(z.Options.InfectingParts.Contains)];
        if (guns.Length > 0) z.Sight.Hit(hit.TargetId, (double)lances.Length / guns.Length, now, lances.Select(l => MostHull(l, target.HullId)).DefaultIfEmpty().Max());
    }

    /// <summary>The hull share one shot of this gun can take, from the game's own tables. Half as much again leaves room for
    /// damage research and a veteran shooter.</summary>
    private static double MostHull(short gun, short hullId)
    {
        var core = Catalog.RepresentativeCore();
        if (!core.PartTypes.TryGetValue(gun, out var part) || part.Type is not DataPartTypeIGC.Weapon weapon
            || !core.ProjectileTypes.TryGetValue(weapon.ProjectileTypeId, out var shot)
            || !core.HullTypes.TryGetValue(hullId, out var hull) || hull.HitPoints <= 0) return 1;
        double against = shot.DamageType < DataConstantsIGC.DmgidMax && hull.DefenseType < DataConstantsIGC.DefidMax
            ? core.Constants.DamageConstants[shot.DamageType][hull.DefenseType] : 1;
        return 1.5 * shot.Power * against / hull.HitPoints;
    }

    /// <summary>Once per decision: look at the enemy ships in view, and choose, keep or end the chase.</summary>
    private void UpdateInfectionHunt(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (bot.Zombie is not { Hunts: true } z) return;
        lock (cs.Gate)
        {
            var world = cs.World;
            double tick = Math.Clamp(now - z.LastTick, 0, 1);
            z.LastTick = now;
            if (z.KillCursor < 0) z.KillCursor = world.Events.KillSequence;
            foreach (var kill in world.Events.KillsAfter(z.KillCursor))
            {
                if (kill.ShipId == z.Victim) { z.Destroyed = (kill.ShipId, z.ChaseBegun, now, Math.Max(z.BestGuess, z.Sight.Of(kill.ShipId, now).Level)); z.Victim = null; }
                z.Sight.Forget(kill.ShipId);
            }
            z.KillCursor = world.Events.KillSequence;
            if (z.Destroyed is { } lost)
            {
                // A conversion is the victim's ship on our own roster. Without one it was only a kill.
                bool ours = world.Ships.TryGetValue(lost.Ship, out var pilot) && pilot.SideId == bot.Side;
                if (ours || now - lost.At > 3)
                {
                    LogInfection(bot, FormattableString.Invariant($"{(ours ? "filled" : "given up")} ship {lost.Ship} after {lost.At - lost.Begun:F1} s: {(ours ? "it is ours now" : "it was destroyed")}, estimate {lost.Guess:P0}"));
                    z.Destroyed = null;
                }
            }
            if (!world.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose || me.StationId >= 0) { z.Victim = null; return; }

            var bases = world.Stations.Values.Where(s => s.ClusterId == me.SectorId && s.SideId >= 0 && s.SideId != bot.Side
                && !world.AreAllied(bot.Side, s.SideId) && s.Position is { Length: 3 }).Select(s => Vec3(s.Position)).ToArray();
            var victims = new List<InfectionHunt.Victim>();
            foreach (var ship in world.Ships.Values)
            {
                if (ship.SideId < 0 || ship.SideId == bot.Side) { z.Sight.Forget(ship.ShipId); continue; }
                if (!FlagVisible(world, ship) || ship.SectorId != me.SectorId)
                {
                    // Out of view beside its own base: it has most likely docked, which cures it.
                    if (ship.StationId >= 0 || z.NearBase.Remove(ship.ShipId, out bool atBase) && atBase) z.Sight.Forget(ship.ShipId);
                    continue;
                }
                z.Sight.See(ship.ShipId, ship.HullId, ship.Latest!.HullFraction, now);
                z.NearBase[ship.ShipId] = bases.Any(b => (b - ship.Latest.Position).Length() < InfectionHunt.BaseDistance);
                if (!Convertible(world, ship, bot.Side)) continue;
                if (z.LeaveAlone.TryGetValue(ship.ShipId, out double until) && now < until) continue;
                if (OrderedShip(bot) is { } ordered && ordered != ship.ShipId) continue;
                victims.Add(new(ship.ShipId, z.Sight.Of(ship.ShipId, now).Level, ship.Latest.HullFraction,
                    (ship.Latest.Position - pose.Position).Length(), _tickEngagers.GetValueOrDefault(ship.ShipId),
                    CombatTargetSelector.CapFor(CombatTargetSelector.ClassifyTargetId(ship.HullId))));
            }

            if (z.Victim is { } chased)
            {
                bool seen = world.Ships.TryGetValue(chased, out var ship) && FlagVisible(world, ship) && ship.SectorId == me.SectorId;
                if (seen) z.SeenAt = now;
                if (seen && z.NearBase.GetValueOrDefault(chased)) z.NearBaseFor += tick;
                var guess = z.Sight.Of(chased, now);
                z.BestGuess = Math.Max(z.BestGuess, guess.Level);
                string? why = seen ? InfectionHunt.GiveUp(guess.SecondsSinceHit, 0, z.NearBaseFor, guess.Level, ship!.Latest!.HullFraction)
                    : InfectionHunt.GiveUp(0, now - z.SeenAt, 0, 1, 1);
                if (why is not null)
                {
                    if (BotDecisionRecorder.IsEnabled)
                        BotDecisionRecorder.Record("Infection", "GiveUp", new { chased, seen, guess.Level, guess.SecondsSinceHit, z.NearBaseFor }, new { why });
                    LogInfection(bot, FormattableString.Invariant($"given up ship {chased} after {now - z.ChaseBegun:F1} s: {why}, estimate {guess.Level:P0}"));
                    z.LeaveAlone[chased] = now + InfectionHunt.LeaveAloneSeconds;
                    z.Victim = null;
                    victims.RemoveAll(v => v.Id == chased);
                }
                else if (!seen) return;   // a moment out of view
            }

            if (Hunting(bot))
            {
                short? before = z.Victim, next = InfectionHunt.Pick(victims, before);
                if (next == before) return;
                if (BotDecisionRecorder.IsEnabled) BotDecisionRecorder.Record("Infection", "Chase", new { before, victims }, new { next });
                z.Victim = next;
                if (next is not { } id) return;
                (z.ChaseBegun, z.SeenAt, z.NearBaseFor, z.BestGuess) = (now, now, 0, z.Sight.Of(id, now).Level);
                LogInfection(bot, FormattableString.Invariant($"chase begun: ship {id}, estimate {z.BestGuess:P0}"));
            }
            else if (z.Victim is { } left)
            {
                LogInfection(bot, $"given up ship {left}: another duty");
                z.Victim = null;
            }
        }
    }

    /// <summary>The ship its commander sent it after: that one it may chase, no other.</summary>
    private static short? OrderedShip(ActiveBot bot) =>
        bot.OrderedTargetId ?? (bot.OrderedCommand is { TargetType: IgcObjectType.Ship } order ? order.TargetId : null);

    /// <summary>Duties that a chase never interrupts.</summary>
    private static bool Hunting(ActiveBot bot) => !OnStrike(bot) && (OrderedShip(bot) is not { } ordered || bot.Zombie?.Victim is not { } id || ordered == id)
        && !bot.IsPod && !bot.Role.Equals("bomber", StringComparison.OrdinalIgnoreCase);

    /// <summary>The victim to engage now, when this bot is free for it. A base under attack comes first.</summary>
    private static short? InfectionVictim(ActiveBot bot, ConnectionSession cs, short sector)
    {
        if (bot.Zombie is not { Hunts: true, Victim: { } id } || !Hunting(bot) || bot.DefendingInPlace && !bot.DefenseTargets.Contains(id)) return null;
        lock (cs.Gate)
            return cs.World.Ships.TryGetValue(id, out var ship) && !ship.IsNotVisible && ship.SectorId == sector && ship.Latest is not null ? id : null;
    }

    /// <summary>For the ordinary target choice: no crowd around a victim who is nearly full while there is somebody else
    /// to fight, and nobody follows one who was given up at their own base back into it.</summary>
    private List<BotTargetCandidate> LeaveCrowdedVictims(ActiveBot bot, List<BotTargetCandidate> candidates, double now)
    {
        if (bot.Zombie is not { Hunts: true } z) return candidates;
        var left = candidates.Where(c => c.IsThreat
            || !(z.LeaveAlone.TryGetValue(c.Id, out double until) && now < until && z.NearBase.GetValueOrDefault(c.Id))).ToList();
        var others = left.Where(c => !InfectionHunt.Crowded(z.Sight.Of(c.Id, now).Level, _tickEngagers.GetValueOrDefault(c.Id))).ToList();
        return others.Count > 0 ? others : left;
    }

    /// <summary>How a hive bot shoots at this ship: the gun it aims for, the trigger, whether missiles stay on the rail, and how
    /// far its aim strays.</summary>
    private readonly record struct LanceFire(short Part, int Trigger, bool Only, bool HoldMissiles, float AimError);

    private static LanceFire? LancesAt(ActiveBot bot, ConnectionSession cs, short targetId, double now)
    {
        if (bot.Zombie is not { Hunts: true } z) return null;
        var lances = z.Options.InfectingParts;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(targetId, out var ship) || ship.Latest is not { } pose) return null;
            double level = z.Sight.Of(targetId, now).Level;
            bool wanted = Convertible(cs.World, ship, bot.Side) && InfectionHunt.CanStillFill(level, pose.HullFraction);
            bool only = wanted && InfectionHunt.LancesOnly(level, pose.HullFraction, pose.ShieldFraction);
            return new(z.Guns.First(g => lances.Contains(g.Part)).Part, only ? InfectionHunt.Trigger(z.Guns, lances) : ShipControlState.AllWeapons,
                only, HoldMissiles: wanted, InfectionHunt.AimError(HullRadius(ship.HullId), bot.Difficulty.Accuracy));
        }
    }
}
