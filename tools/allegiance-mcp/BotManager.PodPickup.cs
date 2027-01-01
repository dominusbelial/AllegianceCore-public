using Allegiance.Core.Sim;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Teammates pick up lifepods. A ship whose hull can rescue sends a friendly pod home at once by touching it (native
/// shipIGC.h:2114), so a pilot takes a pod that lies on the way, and a pod flies to a rescuer that is close.</summary>
internal sealed partial class BotManager
{
    internal const float PickupAhead = 1500f, PickupBeside = 400f, PodSeeksShip = 600f, PickupEnemyRange = 1500f, FetchRange = 3500f;
    internal const double PickupGiveUp = 8, LiftAgain = 30;

    private sealed partial class ActiveBot { public short PickupPod = -1; public double PickupSince; public bool SeeksLift; public readonly HashSet<short> TriedPods = [];
        public bool Fetches; public double FetchLookAt = double.NegativeInfinity, PickupUntil;
        public short LiftShip = -1; public double LiftSince; public readonly Dictionary<short, double> TriedLifts = []; }

    /// <summary>A ship that is really there. The world keeps the last place of one that was shot down, docked or boarded another; pods
    /// flew to a carrier's wreck and waited at it for as long as their air lasted.</summary>
    internal static bool InFlight(ShipEntity ship) => !ship.IsNotVisible && ship.StationId < 0 && ship.ParentId < 0;

    /// <summary>On the way: ahead within 30 degrees of the flight, or close by and not behind. A pilot who misses a pod flies on.</summary>
    internal static bool PodOnTheWay(Vector3 offset, Vector3 velocity)
    {
        float d = offset.Length();
        float speed = velocity.Length(), along = offset * velocity;
        return d <= PickupBeside ? along >= 0f : d <= PickupAhead && speed > 1f && along >= 0.866f * d * speed;
    }

    private static bool HullCan(short hullId, short ability) => Catalog.RepresentativeCore().HullTypes.TryGetValue(hullId, out var h) && h.HasCapability(ability);

    /// <summary>A pod does not chase a ship that flies away from it.</summary>
    internal static bool ComesCloser(Vector3 offset, Vector3 shipVelocity) => shipVelocity.Length() < 20f || offset * shipVelocity < 0f;

    /// <summary>Steers so that the first pass touches: to the point where the other will be (native common.cpp:1430-1446), against the own
    /// sideways drift, and slower while the turn still to make does not fit into the way left. Pilot and pod both fly by this rule.</summary>
    internal static ControlData FlyToMeet(ShipState me, ShipState it, float maxSpeed, float turnRate)
    {
        const float seenLate = 0.1f, turnRoom = 1.5f, straight = 0.12f;
        var at = me.Position + me.Velocity * seenLate;
        var offset = it.Position + it.Velocity * seenLate - at;
        float time = NavMath.SolveForImpact(offset, it.Velocity, maxSpeed, 0f, out _);
        if (!(time < 30f)) time = MathF.Min(6f, offset.Length() / maxSpeed);     // it is faster and flies away
        var way = offset + it.Velocity * time;
        float d = way.Length();
        if (d < 1f) return new ControlData(0f, 0f, 0f, 1f);
        var direction = way / d;
        var drift = me.Velocity - direction * (me.Velocity * direction);
        var nose = (direction * maxSpeed - drift).Normalize();
        var turn = AutopilotSteering.Pursue(at, me.Facing, at + nose * 1000f);
        float angle = MathF.Acos(Math.Clamp(me.Facing.GetForward() * direction, -1f, 1f));
        float speed = angle < straight ? maxSpeed : d * turnRate / (angle * turnRoom);
        return new ControlData(turn.Yaw, turn.Pitch, 0f, Math.Clamp(2f * speed / maxSpeed - 1f, -1f, 1f));
    }

    internal readonly record struct ShipState(Vector3 Position, Orientation Facing, Vector3 Velocity);

    private static ControlData FlyToMeet(short hullId, ShipState me, ShipState it) =>
        Catalog.RepresentativeCore().HullTypes.TryGetValue(hullId, out var hull)
            ? FlyToMeet(me, it, MathF.Max(20f, hull.Speed), MathF.Max(0.05f, hull.MaxTurnRates[0])) : AutopilotSteering.Pursue(me.Position, me.Facing, it.Position);

    /// <summary>How long a pilot tries: what both need to come together, with time for one turn.</summary>
    internal static double PickupTime(float distance, float speed) => 6 + 2.0 * distance / (Math.Max(40f, speed) + 60f);

    /// <summary>A ship that does not come for the pod flies on as it does: can the pod be on its line in time?</summary>
    internal static bool PassesWithinReach(Vector3 offset, Vector3 shipVelocity, float podSpeed)
    {
        float v2 = shipVelocity.LengthSquared();
        if (v2 < 400f) return true;     // it stands still
        float time = -(offset * shipVelocity) / v2;
        return time is > 0f and < 12f && (offset + shipVelocity * time).Length() <= podSpeed * 0.5f * MathF.Max(0f, time - 1.5f);
    }

    /// <summary>True when the pilot flies to a pod this tick.</summary>
    private bool TryPickUpPod(ActiveBot bot, ConnectionSession cs, short sector, double now)
    {
        if (sector < 0 || bot.IsPod || bot.FinaleBomberActive || bot.FinaleEscort || !HullCan(ActualHullId(bot), DataHullTypeIGC.HabmRescue)
            || HullCan(ActualHullId(bot), DataHullTypeIGC.HabmCarrier)) return false;   // the pods come to a carrier
        Vector3 at;
        ShipState mine, pod = default;
        short best = -1;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose) return false;
            at = pose.Position; mine = new(at, pose.Orientation, pose.Velocity);
            float speed = MaxSpeed(ActualHullId(bot)), nearest = float.MaxValue;
            foreach (var (id, ship) in cs.World.Ships)
            {
                if (ship.SectorId != sector || !InFlight(ship) || ship.Latest is not { } l || l.HullFraction <= 0f) continue;
                var offset = l.Position - at;
                float d = offset.Length();
                if (ship.SideId != bot.Side) { if (d < PickupEnemyRange && !HullCan(ship.HullId, DataHullTypeIGC.HabmLifepod)) return false; continue; }   // a fight comes first
                if (id == bot.ShipId) continue;
                if (!HullCan(ship.HullId, DataHullTypeIGC.HabmLifepod)) { bot.TriedPods.Remove(id); continue; }   // flies again
                if (d >= nearest || id != bot.PickupPod && bot.TriedPods.Contains(id)
                    || id != bot.PickupPod && !PodOnTheWay(offset, pose.Velocity)
                    || id != bot.PickupPod && NearerRescuer(cs, bot, sector, l.Position, d)) continue;
                nearest = d; best = id;
                pod = new(l.Position, l.Orientation, l.Velocity);
            }
            if (best >= 0 && best != bot.PickupPod) { bot.Fetches = false; bot.PickupUntil = now + PickupTime(nearest, speed); }
            else if (best < 0 && PodToFetch(bot, cs.World, sector, at, now) is { } far)
            {
                best = far.ShipId;
                pod = new(far.Latest!.Position, far.Latest.Orientation, far.Latest.Velocity);
                bot.Fetches = true;
                bot.PickupUntil = now + PickupTime((pod.Position - at).Length(), speed);
            }
        }
        if (best < 0)
        {
            bot.PickupPod = -1;   // picked up or missed: fly on, no second try
            return false;
        }
        if (best != bot.PickupPod)
        {
            bot.PickupPod = best; bot.PickupSince = now;
            bot.TriedPods.Add(best);
            bot.VoiceWish ??= VoiceEvent.PicksUp;
            Console.WriteLine($"[pickup] side={bot.Side} ship={bot.ShipId} {(bot.Fetches ? "fetches" : "goes for")} pod={best} sector={sector}");
        }
        else if (now > bot.PickupUntil) { bot.PickupPod = -1; return false; }
        Pickups[bot.ShipId] = (best, now);
        cs.CommandControls(FlyToMeet(ActualHullId(bot), mine, pod), 0);
        bot.LastCluster = sector;
        return true;
    }

    /// <summary>Another teammate who can rescue is closer to the pod; that one takes it.</summary>
    private static bool NearerRescuer(ConnectionSession cs, ActiveBot bot, short sector, Vector3 pod, float mine)
    {
        foreach (var (id, ship) in cs.World.Ships)
            if (id != bot.ShipId && ship.SideId == bot.Side && ship.SectorId == sector && InFlight(ship) && ship.Latest is { } l && l.HullFraction > 0f
                && (l.Position - pod).Length() < mine && HullCan(ship.HullId, DataHullTypeIGC.HabmRescue)) return true;
        return false;
    }

    /// <summary>A pod nobody passes: the nearest teammate with no enemy about goes and gets it. The caller holds the gate and has
    /// already seen that no enemy is near this bot.</summary>
    private static ShipEntity? PodToFetch(ActiveBot bot, ClientWorld world, short sector, Vector3 at, double now)
    {
        if (now < bot.FetchLookAt || bot.TargetSector is { } goal && goal != sector || bot.Role.Equals("bomber", StringComparison.OrdinalIgnoreCase)) return null;
        bot.FetchLookAt = now + 1;
        ShipEntity? pod = null;
        float nearest = FetchRange;
        foreach (var ship in world.Ships.Values)
            if (ship.SideId == bot.Side && ship.SectorId == sector && InFlight(ship) && ship.ShipId != bot.ShipId && ship.Latest is { HullFraction: > 0f } l
                && HullCan(ship.HullId, DataHullTypeIGC.HabmLifepod) && !bot.TriedPods.Contains(ship.ShipId) && (l.Position - at).Length() is var d && d < nearest)
                (pod, nearest) = (ship, d);
        if (pod?.Latest is not { } pose || EnemyNear(world, bot.Side, sector, pose.Position)) return null;
        foreach (var ship in world.Ships.Values)
            if (ship.ShipId != bot.ShipId && ship.SideId == bot.Side && ship.SectorId == sector && InFlight(ship) && ship.Latest is { HullFraction: > 0f } l
                && (l.Position - pose.Position).Length() < nearest && HullCan(ship.HullId, DataHullTypeIGC.HabmRescue)
                && !HullCan(ship.HullId, DataHullTypeIGC.HabmCarrier) && !EnemyNear(world, bot.Side, sector, l.Position)) return null;   // that one goes
        return pod;
    }

    private static bool EnemyNear(ClientWorld world, short side, short sector, Vector3 at)
    {
        foreach (var ship in world.Ships.Values)
            if (ship.SideId != side && ship.SectorId == sector && ship.Latest is { HullFraction: > 0f } l && !ship.IsNotVisible
                && (l.Position - at).LengthSquared() < PickupEnemyRange * PickupEnemyRange && !HullCan(ship.HullId, DataHullTypeIGC.HabmLifepod)) return true;
        return false;
    }

    /// <summary>Full speed at a small thing that rescues on touch. A pod beside it that cannot turn in tightly enough at speed brakes
    /// and turns first; it would circle for good.</summary>
    internal static ControlData FlyIntoIt(Vector3 at, Orientation facing, Vector3 velocity, Vector3 goal)
    {
        var controls = AutopilotSteering.Pursue(at, facing, goal);
        var offset = goal - at;
        float d = offset.Length(), speed = velocity.Length();
        bool past = d < 250f && d > 1f && speed > 10f && offset * velocity < 0.97f * d * speed;
        return past && offset * facing.GetForward() < 0.97f * d ? new ControlData(controls.Yaw, controls.Pitch, 0f, -1f) : controls;
    }

    /// <summary>A pod flies to a friendly carrier in its sector, which takes in every pod that touches it, to a pilot who comes for it, or
    /// to one that is about to pass close by. It follows a passing ship once and for a few seconds: in a battle some teammate always comes
    /// nearer, and a pod that turned to each in turn got nowhere.</summary>
    private bool PodSeeksRescuer(ActiveBot bot, ConnectionSession cs, short sector, double now)
    {
        Vector3 at;
        ShipState mine, lift = default;
        float nearest = float.MaxValue, way = float.MaxValue;
        bool found = false;
        short passing = -1;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose) return false;
            at = pose.Position; mine = new(at, pose.Orientation, pose.Velocity);
            if (sector == bot.PodStationSector) nearest = way = (bot.PodStationCenter - at).Length();
            foreach (var (id, ship) in cs.World.Ships)
            {
                if (id == bot.ShipId || ship.SideId != bot.Side || ship.SectorId != sector || !InFlight(ship) || ship.Latest is not { } l || l.HullFraction <= 0f
                    || !HullCan(ship.HullId, DataHullTypeIGC.HabmRescue)) continue;
                var offset = l.Position - at;
                float d = offset.Length();
                bool comes = Pickups.TryGetValue(id, out var fetch) && fetch.Pod == bot.ShipId && now - fetch.At < 1;
                bool carrier = HullCan(ship.HullId, DataHullTypeIGC.HabmCarrier);
                if (!comes && !carrier)
                {
                    if (d >= Math.Min(PodSeeksShip, way) || !ComesCloser(offset, l.Velocity)
                        || id != bot.LiftShip && !PassesWithinReach(offset, l.Velocity, MaxSpeed(me.HullId))
                        || id != bot.LiftShip && bot.TriedLifts.TryGetValue(id, out var tried) && now - tried < LiftAgain
                        || id == bot.LiftShip && now - bot.LiftSince > PickupGiveUp) continue;
                }
                if (d >= nearest || !comes && !carrier && id != bot.LiftShip && NearerPod(cs.World, bot, sector, l.Position, d)) continue;
                nearest = d; found = true;
                passing = comes || carrier ? (short)-1 : id;
                lift = new(l.Position, l.Orientation, l.Velocity);
            }
        }
        if (passing != bot.LiftShip)
        {
            bot.LiftShip = passing;
            if (passing >= 0) { bot.LiftSince = now; bot.TriedLifts[passing] = now; }
        }
        if (found && !bot.SeeksLift) bot.VoiceWish ??= VoiceEvent.NeedsPickup;
        if (!found && bot.SeeksLift && bot.VoiceCalledForLift) bot.VoiceWish ??= VoiceEvent.PickupMissed;   // called, and nobody came
        bot.SeeksLift = found;
        if (!found) return false;
        cs.CommandControls(FlyToMeet(ActualHullId(bot), mine, lift), 0);
        return true;
    }

    /// <summary>Another pod is closer to that ship: only the nearest turns to it, or the whole group would swing about together.</summary>
    private static bool NearerPod(ClientWorld world, ActiveBot bot, short sector, Vector3 at, float mine)
    {
        foreach (var ship in world.Ships.Values)
            if (ship.ShipId != bot.ShipId && ship.SideId == bot.Side && ship.SectorId == sector && InFlight(ship) && ship.Latest is { HullFraction: > 0f } l
                && HullCan(ship.HullId, DataHullTypeIGC.HabmLifepod) && (l.Position - at).Length() < mine) return true;
        return false;
    }

    /// <summary>Which pilot flies to which pod, so that the pod comes to meet it.</summary>
    private System.Collections.Concurrent.ConcurrentDictionary<short, (short Pod, double At)>? _pickups;
    private System.Collections.Concurrent.ConcurrentDictionary<short, (short Pod, double At)> Pickups => LazyInitializer.EnsureInitialized(ref _pickups);
}
