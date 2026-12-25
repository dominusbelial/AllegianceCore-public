using Allegiance.Core.Sim;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Teammates pick up lifepods. A ship whose hull can rescue sends a friendly pod home at once by touching it (native
/// shipIGC.h:2114), so a pilot takes a pod that lies on the way, and a pod flies to a rescuer that is close.</summary>
internal sealed partial class BotManager
{
    internal const float PickupAhead = 1500f, PickupBeside = 400f, PodSeeksShip = 1500f, PickupEnemyRange = 1500f;
    internal const double PickupGiveUp = 8;

    private sealed partial class ActiveBot { public short PickupPod = -1; public double PickupSince; public bool SeeksLift; public readonly HashSet<short> TriedPods = []; }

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

    /// <summary>Where to fly to meet a moving body.</summary>
    internal static Vector3 MeetingPoint(Vector3 offset, Vector3 velocity, float speed) => velocity * Math.Min(6f, offset.Length() / Math.Max(40f, speed));

    /// <summary>True when the pilot flies to a pod this tick.</summary>
    private bool TryPickUpPod(ActiveBot bot, ConnectionSession cs, short sector, double now)
    {
        if (sector < 0 || bot.IsPod || bot.FinaleBomberActive || bot.FinaleEscort || !HullCan(ActualHullId(bot), DataHullTypeIGC.HabmRescue)) return false;
        Vector3 at, goal = default;
        Orientation facing;
        short best = -1;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose) return false;
            at = pose.Position; facing = pose.Orientation;
            float speed = pose.Velocity.Length(), nearest = float.MaxValue;
            foreach (var (id, ship) in cs.World.Ships)
            {
                if (ship.SectorId != sector || ship.Latest is not { } l || l.HullFraction <= 0f) continue;
                var offset = l.Position - at;
                float d = offset.Length();
                if (ship.SideId != bot.Side) { if (d < PickupEnemyRange && !HullCan(ship.HullId, DataHullTypeIGC.HabmLifepod)) return false; continue; }   // a fight comes first
                if (id == bot.ShipId) continue;
                if (!HullCan(ship.HullId, DataHullTypeIGC.HabmLifepod)) { bot.TriedPods.Remove(id); continue; }   // flies again
                if (d >= nearest || id != bot.PickupPod && bot.TriedPods.Contains(id)
                    || !(id == bot.PickupPod ? offset * pose.Velocity >= 0f : PodOnTheWay(offset, pose.Velocity)) || NearerRescuer(cs, bot, sector, l.Position, d)) continue;
                nearest = d; best = id;
                goal = l.Position + MeetingPoint(offset, l.Velocity, speed);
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
            Console.WriteLine($"[pickup] side={bot.Side} ship={bot.ShipId} goes for pod={best} sector={sector}");
        }
        else if (now - bot.PickupSince > PickupGiveUp) { bot.PickupPod = -1; return false; }
        cs.CommandControls(AutopilotSteering.Pursue(at, facing, goal), 0);
        bot.LastCluster = sector;
        return true;
    }

    /// <summary>Another teammate who can rescue is closer to the pod; that one takes it.</summary>
    private static bool NearerRescuer(ConnectionSession cs, ActiveBot bot, short sector, Vector3 pod, float mine)
    {
        foreach (var (id, ship) in cs.World.Ships)
            if (id != bot.ShipId && ship.SideId == bot.Side && ship.SectorId == sector && ship.Latest is { } l && l.HullFraction > 0f
                && (l.Position - pod).Length() < mine && HullCan(ship.HullId, DataHullTypeIGC.HabmRescue)) return true;
        return false;
    }

    /// <summary>A pod flies to a rescuer that is close and closer than its present goal in this sector.</summary>
    private bool PodSeeksRescuer(ActiveBot bot, ConnectionSession cs, short sector)
    {
        Vector3 at, goal = default;
        Orientation facing;
        float nearest = PodSeeksShip;
        bool found = false;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose) return false;
            at = pose.Position; facing = pose.Orientation;
            if (sector == bot.PodStationSector) nearest = Math.Min(nearest, (bot.PodStationCenter - at).Length());
            foreach (var (id, ship) in cs.World.Ships)
            {
                if (id == bot.ShipId || ship.SideId != bot.Side || ship.SectorId != sector || ship.Latest is not { } l || l.HullFraction <= 0f) continue;
                var offset = l.Position - at;
                float d = offset.Length();
                if (d >= nearest || !ComesCloser(offset, l.Velocity) || !HullCan(ship.HullId, DataHullTypeIGC.HabmRescue)) continue;
                nearest = d; found = true;
                goal = l.Position + MeetingPoint(offset, l.Velocity, pose.Velocity.Length());
            }
        }
        if (found && !bot.SeeksLift) bot.VoiceWish ??= VoiceEvent.NeedsPickup;
        if (!found && bot.SeeksLift && bot.VoiceCalledForLift) bot.VoiceWish ??= VoiceEvent.PickupMissed;   // called, and nobody came
        bot.SeeksLift = found;
        if (!found) return false;
        cs.CommandControls(AutopilotSteering.Pursue(at, facing, goal), 0);
        return true;
    }
}
