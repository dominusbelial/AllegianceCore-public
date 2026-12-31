using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Wire;
using Allegiance.Core.Sim;

namespace Allegiance.Tools.McpSpawner;

/// <summary>CR1: a carrier does not dogfight. It stays on the home side of the battle, out of reach of the guns, shoots its long-range
/// missiles, and keeps still so that ships can land on it and pods can reach it.</summary>
internal static class CarrierPolicy
{
    /// <summary>From the middle of the fight, and the least from any enemy. Both lie inside a carrier's scan range of 3600 m.</summary>
    internal const float StandOff = 3000f, KeepAway = 2200f;
    /// <summary>It stays where it is until its place has moved so far; then it goes all the way.</summary>
    internal const float Drift = 700f, There = 150f;
    /// <summary>For a ship that comes to land the pilot neither turns nor flies on: the way into the bay would swing away from it. That is
    /// one that has set off, or a damaged one of another bot program or a player's so near. An enemy within <see cref="Pressed"/> ends it.</summary>
    internal const float Landing = 800f, Pressed = 1000f, Damaged = 0.7f;

    /// <summary>A ship so near is landing or has just been launched.</summary>
    internal const float Busy = 300f;

    public static bool Steady(bool expected, float nearestLander, float nearestEnemy) => (expected || nearestLander < Landing) && nearestEnemy > Pressed;

    /// <summary>Where to wait. <paramref name="home"/> is the base or the aleph towards home; null when there is none in reach.</summary>
    public static Vector3 Place(Vector3 at, Vector3? home, IReadOnlyList<Vector3> enemies)
    {
        var fight = Vector3.Zero;
        foreach (var enemy in enemies) fight += enemy / enemies.Count;
        var back = (home ?? at) - fight;
        if (back.Length() < 100f) back = at - fight;
        if (back.Length() < 1f) back = new Vector3(0, 0, 1);
        back = back.Normalize();
        float reach = StandOff;
        foreach (var enemy in enemies)      // the wing of the fight may stretch towards home
            if ((enemy - fight) * back is var along && (enemy - fight - back * along).Length() is var beside && beside < KeepAway)
                reach = Math.Max(reach, along + MathF.Sqrt(KeepAway * KeepAway - beside * beside));
        return fight + back * Math.Min(reach, 2 * StandOff);
    }
}

internal sealed partial class BotManager
{
    private sealed partial class ActiveBot { public Vector3? CarrierPlace; public bool CarrierMoves; public double CarrierLogAt = double.NegativeInfinity; }

    /// <summary>True when the bot holds its carrier back this tick. A carrier in a base attack flies with its wing as before.</summary>
    private bool TryHoldCarrier(ActiveBot bot, ConnectionSession cs, short sector, double now)
    {
        if (sector < 0 || bot.FinaleBomberActive || !HullCan(ActualHullId(bot), DataHullTypeIGC.HabmCarrier)) { bot.CarrierPlace = null; return false; }
        var enemies = new List<Vector3>();
        short target = -1;
        Vector3 at, aim = default;
        Orientation facing;
        Vector3? home = null;
        float lander = float.MaxValue;
        lock (cs.Gate)
        {
            var world = cs.World;
            if (!world.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose) return false;
            at = pose.Position; facing = pose.Orientation;
            float nearest = float.MaxValue;
            foreach (var ship in world.Ships.Values)
            {
                if (ship.SideId == bot.Side && ship.SectorId == sector && ship.ShipId != bot.ShipId && ship.ParentId < 0 && ship.StationId < 0
                    && ship.Latest is { HullFraction: > 0f and < CarrierPolicy.Damaged } friend && CanLandOnCarrier(ship.HullId))
                    lander = Math.Min(lander, (friend.Position - at).Length());
                if (ship.SideId == bot.Side || ship.SectorId != sector || ship.IsNotVisible || ship.Latest is not { HullFraction: > 0f } l
                    || HullCan(ship.HullId, DataHullTypeIGC.HabmLifepod)) continue;
                enemies.Add(l.Position);
                float d = (l.Position - at).Length();
                if (d >= (ship.ShipId == bot.TargetId ? nearest * 1.3f : nearest)) continue;     // a lock needs time on one target
                (nearest, target, aim) = (d, ship.ShipId, l.Position);
            }
            if (enemies.Count > 0)
            {
                int fewest = int.MaxValue;
                foreach (var station in DockableHomes(bot, cs))
                    if (station.Position is { Length: 3 } && world.Graph?.FindShortestPath(sector, station.ClusterId) is { Count: > 0 } path && path.Count < fewest)
                    {
                        fewest = path.Count;
                        home = path.Count == 1 ? Vec3(station.Position)
                            : PodReturnNavigation.NextWarp(world.Warps, sector, station.ClusterId, at, Vec3(station.Position)) is { Position: { Length: 3 } mouth } ? Vec3(mouth) : null;
                    }
            }
        }
        bool steady = CarrierPolicy.Steady(CarrierQueue.IsExpected(bot.ShipId, now), lander, enemies.Count == 0 ? float.MaxValue : (aim - at).Length());
        if (steady && (enemies.Count == 0 || bot.TargetSector is { } on && on != sector))     // on its way, or nobody to shoot at
        {
            bot.LastCluster = sector;
            cs.CommandControls(new ControlData(0f, 0f, 0f, -1f), 0);
            return true;
        }
        if (bot.TargetSector is { } goal && goal != sector) { bot.CarrierPlace = null; return false; }
        if (enemies.Count == 0) { bot.CarrierPlace = null; bot.TargetId = null; return false; }
        var place = CarrierPolicy.Place(at, home, enemies);
        if (bot.CarrierPlace is not { } old || (old - place).Length() > CarrierPolicy.Drift) (bot.CarrierPlace, bot.CarrierMoves) = (place, true);
        float away = (bot.CarrierPlace!.Value - at).Length();
        if (away < CarrierPolicy.There) bot.CarrierMoves = false;
        else if (away > CarrierPolicy.Drift) bot.CarrierMoves = true;

        bot.TargetId = target;
        bot.LastCluster = sector;
        if (now - bot.LastTargetAt > 3)
        {
            cs.SendOrderChange(bot.ShipId, OrderChange.CmdQueued, OrderChange.CmdCurrent, IgcObjectType.Ship, target);
            bot.LastTargetAt = now;
        }
        if (now - bot.CarrierLogAt > 15)
        {
            bot.CarrierLogAt = now;
            Console.WriteLine($"[carrier] side={bot.Side} ship={bot.ShipId} sector={sector} nearest enemy {(aim - at).Length():F0} m, {(bot.CarrierMoves ? $"{away:F0} m to its place" : "holds")}");
        }
        float ahead = (aim - at).Normalize() * facing.GetForward();
        MaybeFireMissile(bot, cs, now, aimOk: ahead > 0f);
        if (steady) { cs.CommandControls(new ControlData(0f, 0f, 0f, -1f), 0); return true; }
        if (bot.CarrierMoves) { CombatFlyTo(bot, bot.CarrierPlace.Value, 60f, 400f, 0); return true; }
        var turn = AutopilotSteering.Pursue(at, facing, aim);
        bool guns = ahead > 0.998f && bot.WeaponPartId is { } gun && TryWeaponBallistics(gun, out _, out float range, out _, out _) && (aim - at).Length() < range;
        cs.CommandControls(new ControlData(turn.Yaw, turn.Pitch, 0f, -1f), guns ? ShipControlState.AllWeapons : 0);
        return true;
    }
}
