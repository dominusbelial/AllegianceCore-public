using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// AP1B — the AI pilot's key moments (port addition, no native counterpart). <see cref="KeyMoments"/> chooses, this reads what the
/// player's client sees, flies with what every bot already has (the bomber team, the turret gunner, the pod pickup, the way home, the
/// native attack law) and calls the others with a person's means: quick chat and queued orders. Only for a bot with a
/// <see cref="ActiveBot.Lease"/>; no other bot comes here.
/// </summary>
internal sealed partial class BotManager
{
    private const float PodCallsWithin = 8000f, GatherRing = 350f, StandsStill = 30f;
    private const double DockedTurretSeconds = 30, BoardAnswerSeconds = 4;
    // Lines of the native quick chat table (quickchat.mdl): Attack!, Cover me, Defend bombers., Go Go Go!, I need a pick up... Help,
    // On my way., Regroup, That's the bomb, baby., Thanks for the lift!
    private const short CallAttack = 239, CallCover = 22, CallDefendBombers = 143, CallGo = 26, CallPickup = 21, CallOnMyWay = 77,
        CallRegroup = 29, CallBomb = 229, CallThanks = 216;

    // One player, one voice: these outlive a hand-over, so quick presses of the key repeat nothing.
    private readonly CallPace _playerCalls = new();
    private bool _playerCrossed;

    private sealed partial class ActiveBot
    {
        public readonly KeyMoments Moments = new();
        public CallPace Calls = new();
        public MomentFacts Facts;
        public KeyMoments.Choice MomentShown;
        public string Doing = "";
        public Vector3 CrowdAt;
        public double MomentCheckAt = double.NegativeInfinity, FlyingSince = double.NaN, BoardAskedAt = double.NegativeInfinity, CarrierDockedSince = double.NaN;
        public double PodAsksAt = double.NegativeInfinity;
        public short MomentSector = -1, BoardAsked = -1;
        public bool CrossedAleph, RoleChosen, MannedLastLife;
        public int CrowdSeen, Sorties;
        public double GoalSince = double.NegativeInfinity;
    }

    /// <summary>Before each pass: twice a second look around and choose, and say what the pilot does.</summary>
    private void UpdateMoment(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (now >= bot.MomentCheckAt || DockedWhereSent(bot, cs) || bot is { Orders.Open: not null, MomentShown.Kind: not KeyMoment.None })
        {
            bot.MomentCheckAt = now + 0.5;
            if (LookAround(bot, cs, now) is not { } facts) return;
            if (bot.Facts.Place == PilotPlace.Pod && facts.Place != PilotPlace.Pod && bot.SeeksLift)
            {
                bot.SeeksLift = false;
                if (bot.Calls.MayCall(CallThanks, now)) QuickCall(bot, cs, CallThanks);
            }
            bot.Facts = facts;
            _playerCrossed |= bot.CrossedAleph;
            if (KeepPilotOrder(bot, cs, now))   // AP1D — a person's order comes first
            {
                if (bot.MomentShown.Kind != KeyMoment.None) { LeaveMoment(bot); bot.Moments.GiveUp(now); bot.MomentShown = default; }
                bot.Doing = now < bot.LeavingShownUntil ? bot.WaitText : Doing(bot);
                return;
            }
            var chosen = bot.Moments.Pick(facts, now);
            if (chosen != bot.MomentShown)
            {
                bool other = chosen.Kind != bot.MomentShown.Kind;
                LeaveMoment(bot);
                bot.MomentShown = chosen;
                if (other)
                {
                    Console.WriteLine(FormattableString.Invariant($"[ai-pilot] moment {chosen.Kind} {chosen.Subject}"));
                    CallOthers(bot, cs, chosen, now);
                }
            }
        }
        bot.Doing = now < bot.LeavingShownUntil ? bot.WaitText : Doing(bot);
    }

    /// <summary>What a ship that is taken over in flight has behind it: its launch, and perhaps its first aleph.</summary>
    private static void BeginMoments(ActiveBot bot, ClientWorld world, ShipEntity me, CallPace calls, bool crossed)
    {
        bot.Calls = calls;
        bot.CrossedAleph = crossed || me.SectorId >= 0 && !world.Stations.Values.Any(s => s.SideId == bot.Side && s.ClusterId == me.SectorId);
        if (me.StationId < 0 && me.ParentId < 0 && !Catalog.IsLifepodHull(me.HullId)) bot.FlyingSince = double.NegativeInfinity;
    }

    private static void LeaveMoment(ActiveBot bot)
    {
        bot.HeroShip = null;
        if (bot.MomentShown.Kind == KeyMoment.FlightHome && !bot.IsPod) bot.PodStationId = bot.PodProbeId = -1;
        if (bot.MomentShown.Kind != KeyMoment.None) bot.TargetId = null;
    }

    private static string Doing(ActiveBot bot) => bot is { Orders.Open: not null, Cs: { } cs } && ShownOrder(bot, cs) is { } order ? $"{order.Text}, ordered by {order.Giver}" : bot.MomentShown.Kind switch   // AP1D
    {
        KeyMoment.FlightHome when bot.Facts.Place == PilotPlace.Pod => bot.SeeksLift ? "flying to a rescue ship" : "in the pod, flying home",
        KeyMoment.FlightHome => "flying home for repairs",
        KeyMoment.BombRun when bot.Facts.FliesBomber => "leading the bomb run",
        KeyMoment.FirstAleph when bot.CrossedAleph => "through an aleph",
        KeyMoment.None => bot.Facts.Place == PilotPlace.Hangar ? bot.Wait == HangarWait.Waiting && bot.WaitText.Length > 0 ? bot.WaitText : "buying the next ship" : bot.Facts.BattleHere ? "looking for a fight" : "on the way to the front",
        var kind => KeyMoments.Text(kind),
    };

    /// <summary>For the player's screen and camera.</summary>
    private static PilotMoment ShownMoment(ActiveBot bot)
    {
        var (kind, subject) = bot.MomentShown;
        bool station = kind == KeyMoment.BaseKill || kind == KeyMoment.BombRun && bot.Facts.FliesBomber;
        return new(kind == KeyMoment.None ? "" : kind.ToString(), bot.Doing, station ? (short)-1 : subject, station ? subject : (short)-1);
    }

    /// <summary>An enemy this client may show: alive, here, and seen by the side or the own scanner at this moment.</summary>
    internal static bool PilotSees(ShipEntity ship) => ship.Visible && ship.SideId >= 0;

    /// <summary>The own client's picture, in numbers. Null while there is no ship to look from.</summary>
    private static MomentFacts? LookAround(ActiveBot bot, ConnectionSession cs, double now)
    {
        var core = Catalog.RepresentativeCore();
        lock (cs.Gate)
        {
            var world = cs.World;
            if (world.MyShipId is not { } my || !world.Ships.TryGetValue(my, out var me)) return null;
            var place = me.StationId >= 0 ? PilotPlace.Hangar : me.ParentId >= 0 ? PilotPlace.Turret
                : Catalog.IsLifepodHull(me.HullId) ? PilotPlace.Pod : PilotPlace.Flying;
            if (place != PilotPlace.Flying) bot.FlyingSince = double.NaN;
            else if (double.IsNaN(bot.FlyingSince))
            {
                bot.FlyingSince = now;
                bot.MissionGathersSince = double.NaN;   // each bomber waits for its own wing
                bot.RoleChosen = bot.MannedLastLife = false;
                bot.Wait = HangarWait.None;
                bot.Role = "fighter";   // it was for the shop; which moments follow is for the ship to say
            }
            if (place is PilotPlace.Pod or PilotPlace.Hangar) { bot.MomentSector = -1; }
            if (place == PilotPlace.Turret) return new MomentFacts { Place = place, Carrier = me.ParentId };
            if (place == PilotPlace.Pod) return new MomentFacts { Place = place };
            if (place == PilotPlace.Hangar)
                return new MomentFacts
                {
                    Place = place,
                    Carrier = bot.Chosen is { HullId: >= 0 } || bot.MannedLastLife || bot.RelaunchAttempts > 0 ? (short)-1
                        : StrikeBomberWithOpenTurret([.. world.Ships.Values], me.StationId, bot.Side, my) ?? -1,
                };
            if (me.Latest is not { } pose || me.SectorId < 0) return null;

            short sector = me.SectorId;
            if (bot.MomentSector >= 0 && bot.MomentSector != sector) bot.CrossedAleph = true;
            bot.MomentSector = sector;
            var at = pose.Position;
            int friends = 0, wing = 0, foes = 0, near = 0;
            short foe = -1, friend = -1, pod = -1, bomber = -1;
            float foeAt = float.MaxValue, friendAt = float.MaxValue, podAt = float.MaxValue, bomberHull = 1f;
            int bomberHops = int.MaxValue;
            bool bomberAtBase = false;
            var enemies = new List<Vector3>();
            var hopsTo = new Dictionary<short, int> { [sector] = 0 };
            int Hops(short to)
            {
                if (!hopsTo.TryGetValue(to, out int hops))
                    hopsTo[to] = hops = world.Graph?.FindShortestPath(sector, to) is { Count: >= 2 } way ? way.Count - 1 : 99;
                return hops;
            }
            bool Known(DataStationIGC s) => s.SideId >= 0 && s.SideId != bot.Side && !world.AreAllied(bot.Side, s.SideId) && s.Position is { Length: 3 };
            foreach (var ship in world.Ships.Values)
            {
                if (ship.ShipId == my || ship.SideId < 0 || ship.StationId >= 0 || ship.ParentId >= 0 || ship.IsDead || ship.SectorId < 0) continue;
                bool ours = ship.SideId == bot.Side || world.AreAllied(bot.Side, ship.SideId), lifepod = Catalog.IsLifepodHull(ship.HullId);
                if (!ours && !PilotSees(ship)) continue;
                if (!lifepod && CombatTargetSelector.ClassifyTargetId(ship.HullId) == BotTargetClass.MinerDrone) continue;
                bool here = ship.SectorId == sector && ship.Latest is not null && !ship.IsGone;
                float d = here ? (ship.Latest!.Position - at).Length() : float.MaxValue;
                if (!ours)
                {
                    if (!here || lifepod) continue;
                    foes++;
                    if (d < KeyMoments.WingRange) near++;
                    if (d < foeAt) (foeAt, foe) = (d, ship.ShipId);
                    enemies.Add(ship.Latest!.Position);
                }
                else if (lifepod) { if (ship.SideId == bot.Side && d < podAt && !bot.TriedPods.Contains(ship.ShipId)) (podAt, pod) = (d, ship.ShipId); }
                else
                {
                    if (here) { friends++; if (d < KeyMoments.WingRange) wing++; }
                    if (here ? d < friendAt : friendAt == float.MaxValue && friend < 0 && Hops(ship.SectorId) == 1) (friendAt, friend) = (d, ship.ShipId);
                    if (!HeroBomber(world, ship, bot.Side)) continue;
                    int hops = Hops(ship.SectorId);
                    // The one we are with stays the one; else the nearest.
                    if (bot.MomentShown.Subject == ship.ShipId && bot.MomentShown.Kind is KeyMoment.EscortBomber or KeyMoment.HealBomber or KeyMoment.BombRun && hops <= 2) hops = -1;
                    if (hops >= bomberHops) continue;
                    (bomber, bomberHops, bomberHull) = (ship.ShipId, hops, ship.Latest?.HullFraction ?? 1f);
                    short with = ship.SectorId;
                    bomberAtBase = world.Stations.Values.Any(s => s.ClusterId == with && Known(s));
                }
            }
            if (bomber >= 0 && bomberHops < 0) bomberHops = Hops(world.Ships[bomber].SectorId);

            int guards = 0;
            if (bomber >= 0 && world.Ships[bomber] is { Latest: { } hers } escorted)
            {
                float mine = escorted.SectorId == sector ? (hers.Position - at).LengthSquared() : float.MaxValue;
                foreach (var ship in world.Ships.Values)
                    if (ship.ShipId != my && ship.ShipId != bomber && ship.SideId == bot.Side && ship.SectorId == escorted.SectorId && ship is { StationId: < 0, ParentId: < 0, IsDead: false, Latest: { } theirs }
                        && !Catalog.IsLifepodHull(ship.HullId) && !FliesBomber(ship.HullId) && CombatTargetSelector.ClassifyTargetId(ship.HullId) != BotTargetClass.MinerDrone
                        && (theirs.Position - hers.Position).LengthSquared() < mine) guards++;
            }

            int crowd = 0;
            foreach (var middle in enemies)
            {
                int around = enemies.Count(e => (e - middle).LengthSquared() < NovaCrowdRange * NovaCrowdRange);
                if (around > crowd) (crowd, bot.CrowdAt) = (around, middle);
            }
            bot.CrowdSeen = Math.Max(bot.CrowdSeen, crowd);

            DataStationIGC? target = null;
            int far = int.MaxValue;
            foreach (var s in world.Stations.Values)
                if (Known(s) && Hops(s.ClusterId) is var hops && hops < 99 && (hops < far || hops == far && s.StationId < target!.Value.StationId)) (target, far) = (s, hops);
            if (bot.LedBase >= 0 && world.Stations.TryGetValue(bot.LedBase, out var led) && Known(led) && Hops(led.ClusterId) < 99) (target, far) = (led, Hops(led.ClusterId));   // AP1D
            float mouth = float.MaxValue;
            // Before the first one any aleph will do; later the one on the way.
            short next = bot.CrossedAleph && bot.TargetSector is { } to && to != sector && world.Graph?.FindShortestPath(sector, to) is { Count: >= 2 } way ? way[1] : (short)-1;
            foreach (var w in world.Warps.Values)
                if (w.ClusterId == sector && (!bot.CrossedAleph || world.Warps.TryGetValue(w.DestinationId, out var other) && other.ClusterId == next)) mouth = MathF.Min(mouth, (Vec3(w.Position) - at).Length());
            return new MomentFacts
            {
                Place = place, Hull = pose.HullFraction, Flying = now - bot.FlyingSince,
                Friends = friends, Wing = wing, Foes = foes, FoesNear = near, Foe = foe, FoeDistance = foeAt, Friend = friend,
                FriendMoves = friend < 0 || HasNanite(bot) || bot.TargetSector == sector || world.Ships[friend] is var mate
                    && (mate.SectorId != sector || mate.Latest is not { } its || its.Velocity.Length() >= StandsStill),
                CanRescue = HullCan(me.HullId, DataHullTypeIGC.HabmRescue), Pod = pod, PodDistance = podAt,
                HasNanite = HasNanite(bot), Bomber = bomber, BomberHops = bomber < 0 ? 0 : bomberHops, BomberHull = bomberHull, BomberAtBase = bomberAtBase,
                BomberGuards = guards, BomberDistance = bomber >= 0 && world.Ships[bomber] is { Latest: { } there } guarded && guarded.SectorId == sector ? (there.Position - at).Length() : float.MaxValue,
                FliesBomber = FliesBomber(me.HullId),
                Base = target?.StationId ?? -1, BaseHere = far == 0,
                BaseHull = far == 0 && world.StationLive.TryGetValue(target!.Value.StationId, out var live) ? live.HullFraction : 1f,
                HasNova = !bot.NovaDropped && CarriesNovaBomb(core, me), Crowd = crowd,
                AlephDistance = bot.TargetSector is { } goal && goal != sector ? mouth : float.MaxValue, CrossedAleph = bot.CrossedAleph,
                HomeHops = world.Stations.Values.Where(s => s.SideId == bot.Side && core.StationTypes.TryGetValue(s.StationTypeId, out var type)
                    && type.HasCapability(DataStationTypeIGC.SabmRestart)).Select(s => Hops(s.ClusterId)).DefaultIfEmpty(99).Min(),
            };
        }
    }

    private static bool FliesBomber(short hull) =>
        Catalog.RepresentativeCore().HullTypes.TryGetValue(hull, out var type) && Showcase.ClassifyHull(type) == Showcase.HullRole.Bomber;

    private static bool CarriesNovaBomb(Allegiance.Core.Model.StaticCore core, ShipEntity me)
    {
        foreach (var part in me.Loadout ?? [])
            if (part.Amount > 0 && (core.PartTypes.TryGetValue(part.PartId, out var type) || core.TryBuildExpendableLauncher(part.PartId, out type))
                && type.Type is DataPartTypeIGC.ProbeLauncher launcher && core.ProbeTypes.TryGetValue(launcher.ExpendableTypeId, out var probe)
                && TechLoadoutSelector.IsBombProbe(core, probe)) return true;
        return false;
    }

    // ---- flying the moment ----

    /// <summary>True when the moment has the controls this tick. The others (launch, first aleph, front) are what the bot does anyway.</summary>
    private bool TryDriveMoment(ActiveBot bot, ConnectionSession cs, double now)
    {
        var (kind, subject) = bot.MomentShown;
        short sector = CsSector(cs);
        if (sector < 0 || !TryCsPose(cs, bot.ShipId, out var at, out var facing)) return false;
        bool flown = kind switch
        {
            KeyMoment.FlightHome => FlyHomeForRepairs(bot, cs, now),
            KeyMoment.EscortBomber or KeyMoment.HealBomber or KeyMoment.BombRun when !bot.Facts.FliesBomber => WithTheBomber(bot, cs, subject, now),
            KeyMoment.BombRun => LeadTheBombRun(bot, cs, subject, sector, now, bot.Facts.Wing, HeroWingPatience),
            KeyMoment.BaseKill => HitTheBase(bot, cs, subject, now),
            KeyMoment.Duel => Engage(bot, cs, subject, now),
            KeyMoment.NovaBomb => FlyInto(bot, bot.CrowdAt),
            KeyMoment.PodRescue => FetchPod(bot, cs, subject, at, facing, now, bot.Moments.Lasts(now), KeyMoments.Longest(KeyMoment.PodRescue)),
            KeyMoment.Gather => FlyWithTheWing(bot, cs, subject, sector),
            _ => false,
        };
        if (!flown && bot.HeroShip is null && bot.Facts.HasNanite) flown = ServeWithNanites(bot, cs, sector, now);
        if (!flown && bot.Facts.FliesBomber && !bot.EconomyFree && !KillsGame(cs)) flown = PushOn(bot, cs, sector, now);
        if (flown) bot.LastCluster = sector;
        return flown;
    }

    /// <summary>A bomber between two moments, or while no enemy base is known: on towards the base or the front, else beside a friend. It never
    /// turns to a fighter; what follows in the decision pass would.</summary>
    private bool PushOn(ActiveBot bot, ConnectionSession cs, short sector, double now)
    {
        if (bot.Facts.Base >= 0 && LeadTheBombRun(bot, cs, bot.Facts.Base, sector, now, bot.Facts.Wing, HeroWingPatience)) return true;
        bot.TargetId = null;
        if (bot.TargetSector is { } goal && goal != sector)
        {
            List<short>? path;
            lock (cs.Gate) path = cs.World.Graph?.FindShortestPath(sector, goal);
            if (path is { Count: >= 2 } && TransitWarp(cs, bot, sector, path[1])) return true;
        }
        if (bot.Facts.Friend >= 0 && FlyWithTheWing(bot, cs, bot.Facts.Friend, sector)) return true;
        LoiterCombat(bot, now);
        return true;
    }

    private bool FlyHomeForRepairs(ActiveBot bot, ConnectionSession cs, double now)
    {
        bot.TargetId = null;
        DrivePodHome(bot, cs, now);
        return true;
    }

    /// <summary>The bomber team's own flying (<see cref="TryDriveHeroTeam"/>), which follows through alephs; the next line of the
    /// decision pass does it.</summary>
    private static bool WithTheBomber(ActiveBot bot, ConnectionSession cs, short bomber, double now)
    {
        bot.HeroShip = bomber;
        bot.HeroNanite = HasNanite(bot);
        return false;
    }

    private bool HitTheBase(ActiveBot bot, ConnectionSession cs, short station, double now)
    {
        bot.TargetId = station;
        EngageShipAt(bot, cs, station, now, 0, 0, stationTarget: true);
        return true;
    }

    /// <summary>With a bomber of its own: not alone. It waits one sector before the base until two friends are near, or for <paramref name="patience"/>
    /// seconds (BM1: a mission goes on without them).</summary>
    private bool LeadTheBombRun(ActiveBot bot, ConnectionSession cs, short station, short sector, double now, int wing, double patience)
    {
        short goal;
        lock (cs.Gate) { if (!cs.World.Stations.TryGetValue(station, out var target)) return false; goal = target.ClusterId; }
        if (goal == sector) return HitTheBase(bot, cs, station, now);
        bot.TargetId = null;
        List<short>? path;
        lock (cs.Gate) path = cs.World.Graph?.FindShortestPath(sector, goal);
        if (path is not { Count: >= 2 }) return false;
        if (path.Count == 2 && wing < 2)
        {
            if (double.IsNaN(bot.MissionGathersSince)) bot.MissionGathersSince = now;
            if (now - bot.MissionGathersSince < patience) { LoiterCombat(bot, now); return true; }
        }
        return TransitWarp(cs, bot, sector, path[1]);
    }

    private static bool Engage(ActiveBot bot, ConnectionSession cs, short enemy, double now)
    {
        lock (cs.Gate) if (!cs.World.Ships.TryGetValue(enemy, out var ship) || !PilotSees(ship)) return false;
        bot.TargetId = enemy;
        EngageShipAt(bot, cs, enemy, now, 0, 0);
        return true;
    }

    private static bool FlyInto(ActiveBot bot, Vector3 crowd)
    {
        bot.TargetId = null;
        CombatFlyTo(bot, crowd, 0f, 1f, ShipControlState.AfterburnerButton);
        return true;
    }

    private bool FetchPod(ActiveBot bot, ConnectionSession cs, short pod, Vector3 at, Orientation facing, double now, double lasted, double most)
    {
        ShipState mine, its;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } own
                || !cs.World.Ships.TryGetValue(pod, out var ship) || ship.Latest is not { } pose || !Catalog.IsLifepodHull(ship.HullId)) return false;
            mine = new(own.Position, own.Orientation, own.Velocity);
            its = new(pose.Position, pose.Orientation, pose.Velocity);
        }
        if (lasted > most) { bot.TriedPods.Add(pod); return false; }   // missed it: no second try
        bot.TargetId = null;
        if (TryDodgeGoal(cs, bot, at, out var dodge)) CombatFlyTo(bot, dodge, 15f, 200f, 0);
        else cs.CommandControls(FlyToMeet(ActualHullId(bot), mine, its), 0);
        return true;
    }

    /// <summary>A repair ship between two moments: the most damaged friend near, else beside one; never at an enemy. Alone it goes on to
    /// the front, and away from there when only enemies are left.</summary>
    private bool ServeWithNanites(ActiveBot bot, ConnectionSession cs, short sector, double now)
    {
        RepairTarget? hurt = null;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose) return false;
            float worst = KeyMoments.HealBelow;
            foreach (var ship in cs.World.Ships.Values)
                if (ship.ShipId != bot.ShipId && ship.SideId == bot.Side && !ship.IsNotVisible && ship.SectorId == sector && ship.StationId < 0 && ship.ParentId < 0
                    && ship.Latest is { HullFraction: > 0f } its && its.HullFraction < worst && !Catalog.IsLifepodHull(ship.HullId)
                    && (its.Position - pose.Position).Length() < KeyMoments.WingRange)
                {
                    worst = its.HullFraction;
                    hurt = new(ship.ShipId, false, sector, its.Position, its.Velocity, HullRadius(ship.HullId), HullFraction: worst);
                }
        }
        if (hurt is { } patient) { bot.TargetId = patient.Id; FlyRepairTarget(bot, cs, patient); return true; }
        if (bot.Facts.Friends > 0 && (sector == bot.TargetSector || bot.Facts.Foes > 0)) return FlyWithTheWing(bot, cs, bot.Facts.Friend, sector);
        return bot.Facts.Foes > 0 && FlyHomeForRepairs(bot, cs, now);
    }

    /// <summary>Beside the nearest friend, or through the aleph to it. On the way to the front not beside one who stands still.</summary>
    private static bool FlyWithTheWing(ActiveBot bot, ConnectionSession cs, short friend, short sector)
    {
        // Two who follow each other would fly straight out of the sector: whoever is out too far turns back, the other one comes along.
        if (TryCsPose(cs, bot.ShipId, out var at, out _) && LoitersTooFarOut(bot, cs, at)) return false;
        Vector3 place = default;
        List<short>? path = null;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(friend, out var ship) || ship.IsDead) return false;
            if (ship.SectorId != sector) path = cs.World.Graph?.FindShortestPath(sector, ship.SectorId);
            else if (ship.Latest is { } slow && slow.Velocity.Length() < StandsStill && !bot.Facts.Outnumbered && bot.Facts.Hull >= KeyMoments.HomeHull
                && !bot.Facts.HasNanite && bot.TargetSector != sector) return false;
            else if (ship.Latest is { } pose) place = pose.Position + pose.Orientation.GetRight() * GatherRing + pose.Velocity;
            else return false;
        }
        bot.TargetId = null;
        if (path is not null) return path.Count >= 2 && TransitWarp(cs, bot, sector, path[1]);
        CombatFlyTo(bot, place, 40f, 250f, 0);
        return true;
    }

    // ---- in the hangar ----

    /// <summary>True while the pilot waits for a turret in a bomber that stands in the same hangar.</summary>
    private bool TryBoardForMoment(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (bot.MomentShown is not { Kind: KeyMoment.ManTurret, Subject: var carrier } || bot.RelaunchAttempts > 0 && !bot.RelaunchExhausted) return false;
        if (bot.BoardAsked != carrier)
        {
            (bot.BoardAsked, bot.BoardAskedAt, bot.GunnerBoardRev) = (carrier, now, cs.World.BoardFailureRevision);
            cs.SendBoardShip(carrier);
            return true;
        }
        if (now - bot.BoardAskedAt < BoardAnswerSeconds && cs.World.BoardFailureRevision == bot.GunnerBoardRev) return true;
        bot.BoardAsked = -1;
        bot.MannedLastLife = true;   // refused: fly this time
        bot.Moments.GiveUp(now);
        bot.MomentShown = default;
        return false;
    }

    /// <summary>A gunner whose ship stays in the hangar gets out and flies.</summary>
    private static void LeaveIdleTurret(ActiveBot bot, ConnectionSession cs, short carrier, double now)
    {
        bot.MannedLastLife = true;
        bot.BoardAsked = -1;
        bool docked;
        lock (cs.Gate) docked = cs.World.Ships.TryGetValue(carrier, out var ship) && ship.StationId >= 0;
        if (!docked) { bot.CarrierDockedSince = double.NaN; return; }
        if (double.IsNaN(bot.CarrierDockedSince)) bot.CarrierDockedSince = now;
        if (now - bot.CarrierDockedSince < DockedTurretSeconds) return;
        bot.CarrierDockedSince = now;
        cs.SendBoardShip(-1);
    }

    /// <summary>What the next ship is for, from what the pilot saw in the last life: a bomb for a crowd, nanites for a bomber, a bomber
    /// of its own for a base it knows, else a fighter. What the shop has not, becomes a fighter too.</summary>
    internal static string NextRole(int sortie, bool crowd, bool bomberFlies, bool baseKnown, int friends) =>
        crowd ? "scout" : bomberFlies && sortie % 2 == 1 ? "support" : baseKnown && friends >= 3 && sortie % 3 == 2 ? "bomber" : "fighter";

    private static void ChooseNextRole(ActiveBot bot, ConnectionSession cs)
    {
        if (bot.RoleChosen) return;
        bot.RoleChosen = true;
        bot.Sorties++;
        lock (cs.Gate)
        {
            var world = cs.World;
            bot.Role = NextRole(bot.Sorties, bot.CrowdSeen >= NovaCrowd && !bot.NovaDropped, world.Ships.Values.Any(s => s.ShipId != bot.ShipId && HeroBomber(world, s, bot.Side)),
                world.Stations.Values.Any(s => s.SideId >= 0 && s.SideId != bot.Side && !world.AreAllied(bot.Side, s.SideId)),
                world.Ships.Values.Count(s => s.SideId == bot.Side && s.SectorId >= 0 && s.StationId < 0 && !s.IsDead && !Catalog.IsLifepodHull(s.HullId)));
        }
        bot.CrowdSeen = 0;
        Console.WriteLine($"[ai-pilot] next ship: {bot.Role}");
    }

    /// <summary>A bomb was asked for, and this pilot buys it where the shop has it.</summary>
    private static bool WantsNovaBomb(ActiveBot bot) => bot.Lease is not null && !bot.NovaDropped && bot.Role == "scout";

    // ---- the pod ----

    /// <summary>What a person in a pod does: call, look for a ship that can take them aboard in the whole sector, and ask one to come to the
    /// aleph the pod has to fly through anyway. True when it flies to such a ship.</summary>
    private bool PodCallsForLift(ActiveBot bot, ConnectionSession cs, short sector, double now)
    {
        Vector3 at;
        ShipState mine, lift = default;
        short rescuer = -1, asks = -1;
        lock (cs.Gate)
        {
            var world = cs.World;
            if (!world.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose) return false;
            at = pose.Position;
            mine = new(at, pose.Orientation, pose.Velocity);
            float speed = MathF.Max(40f, MaxSpeed(me.HullId)), best = PodCallsWithin / speed;
            if (sector == bot.PodStationSector) best = MathF.Min(best, (bot.PodStationCenter - at).Length() / speed);
            float nearest = float.MaxValue;
            foreach (var ship in world.Ships.Values)
            {
                if (ship.ShipId == bot.ShipId || ship.SideId != bot.Side || ship.IsDead || ship.StationId >= 0 || ship.ParentId >= 0
                    || !HullCan(ship.HullId, DataHullTypeIGC.HabmRescue)) continue;
                if (ship.SectorId != sector || ship.Latest is not { } its)
                {
                    if (asks < 0 && world.Graph?.FindShortestPath(sector, ship.SectorId) is { Count: 2 }) asks = ship.ShipId;
                    continue;
                }
                var offset = its.Position - at;
                float d = offset.Length();
                if (d < nearest) (nearest, asks) = (d, ship.ShipId);
                // Both fly: how fast do we come together? One that runs away is no lift.
                float closing = speed - (d > 1f ? its.Velocity * offset / d : 0f), time = d / MathF.Max(closing, 1f);
                if (closing < speed * 0.5f || time >= best) continue;
                (best, rescuer) = (time, ship.ShipId);
                lift = new(its.Position, its.Orientation, its.Velocity);
            }
        }
        if (bot.Calls.MayCall(CallPickup, now)) QuickCall(bot, cs, CallPickup);
        if (asks >= 0 && now >= bot.PodAsksAt && bot.PodRouteWarpId >= 0 && bot.PodRouteSector == sector && bot.Calls.MayOrder(now))
        {
            bot.PodAsksAt = now + 60;
            OrderTo(cs, asks, OrderChange.CidGoto, IgcObjectType.Warp, bot.PodRouteWarpId);
        }
        bot.SeeksLift = rescuer >= 0;
        if (rescuer < 0) return false;
        if (TryDodgeGoal(cs, bot, at, out var dodge)) CombatFlyTo(bot, dodge, 15f, 200f, 0);
        else cs.CommandControls(FlyToMeet(ActualHullId(bot), mine, lift), 0);
        return true;
    }

    // ---- calling the others ----

    private static void QuickCall(ActiveBot bot, ConnectionSession cs, short line)
    {
        cs.SendChat("", ChatTarget.Team, bot.Side, voiceOver: line, absentMessage: true);
        Console.WriteLine($"[ai-pilot] calls line={line}");
    }

    /// <summary>An order as the player's own command menu sends it: a chat with a command to one ship. The server queues it; the bot
    /// that gets it accepts it as it accepts a person's.</summary>
    private static void OrderTo(ConnectionSession cs, short ship, short command, IgcObjectType type, short target)
    {
        cs.SendChat("", ChatTarget.Individual, ship, commandId: command, objectModel: true, oidTarget: target, otTarget: (short)type);
        Console.WriteLine($"[ai-pilot] orders ship={ship} command={command} target={type}#{target}");
    }

    /// <summary>At the beginning of a moment that needs others.</summary>
    private void CallOthers(ActiveBot bot, ConnectionSession cs, KeyMoments.Choice moment, double now)
    {
        var f = bot.Facts;
        (short line, short command, IgcObjectType type, short target) = moment.Kind switch
        {
            KeyMoment.Launch => (CallGo, (short)-1, IgcObjectType.Ship, (short)-1),
            KeyMoment.EscortBomber => (CallDefendBombers, OrderChange.CidDefend, IgcObjectType.Ship, moment.Subject),
            KeyMoment.BombRun when f.FliesBomber => (CallRegroup, OrderChange.CidDefend, IgcObjectType.Ship, bot.ShipId),
            KeyMoment.BombRun => (CallDefendBombers, OrderChange.CidDefend, IgcObjectType.Ship, moment.Subject),
            KeyMoment.BaseKill => (CallAttack, OrderChange.CidAttack, IgcObjectType.Station, moment.Subject),
            KeyMoment.PodRescue => (CallOnMyWay, (short)-1, IgcObjectType.Ship, (short)-1),
            KeyMoment.Gather when f.Outnumbered => (CallCover, (short)-1, IgcObjectType.Ship, (short)-1),
            KeyMoment.Gather => (CallRegroup, (short)-1, IgcObjectType.Ship, (short)-1),
            _ => ((short)-1, (short)-1, IgcObjectType.Ship, (short)-1),
        };
        if (line >= 0 && bot.Calls.MayCall(line, now)) QuickCall(bot, cs, line);
        if (command < 0 || f.Wing == 0 || !bot.Calls.MayOrder(now)) return;
        foreach (short ship in AskNearest(cs, bot, target, CallPace.MostAsked)) OrderTo(cs, ship, command, type, target);
    }

    /// <summary>The nearest armed friends without an order that this client knows of, who are neither bombers nor people.</summary>
    private static List<short> AskNearest(ConnectionSession cs, ActiveBot bot, short not, int most)
    {
        lock (cs.Gate)
        {
            var world = cs.World;
            if (!world.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose) return [];
            return [.. world.Ships.Values.Where(s => s.ShipId != bot.ShipId && s.ShipId != not && s.SideId == bot.Side && !s.IsNotVisible && s.SectorId == me.SectorId
                    && s.StationId < 0 && s.ParentId < 0 && s.Latest is not null && !Catalog.IsLifepodHull(s.HullId) && !FliesBomber(s.HullId) && !HeroPerson(world, s)
                    && CombatTargetSelector.ClassifyTargetId(s.HullId) != BotTargetClass.MinerDrone && (s.Latest.Position - pose.Position).Length() < KeyMoments.WingRange)
                .OrderBy(s => (s.Latest!.Position - pose.Position).LengthSquared()).Take(most).Select(s => s.ShipId)];
        }
    }
}
