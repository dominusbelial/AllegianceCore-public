using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>AP1B — who is after the own ship: an enemy in sight that fires at it, or stays with its nose on it. For the director only, and
/// only from what this client sees.</summary>
public sealed class Chaser
{
    /// <param name="Fires">It has a missile or shots on their way to the own ship.</param>
    public readonly record struct Enemy(int Id, Vector3 Position, Vector3 Forward, bool Fires);

    /// <summary>A nose on the ship counts within this distance and after this time; the last sign of it holds a little longer.</summary>
    internal const float Reach = 1500f, FireReach = 3000f, NoseCos = 0.97f;
    internal const double AimSeconds = 1.0, KeepSeconds = 2.5;

    private int _id = -1, _aims = -1;
    private double _aimsSince, _lastSign = double.NegativeInfinity;

    public void Forget() => (_id, _aims, _lastSign) = (-1, -1, double.NegativeInfinity);

    /// <summary>The number of the ship that is after the own one, or null. The one that was goes on being it while there are signs.</summary>
    public int? Watch(double now, Vector3 own, IReadOnlyList<Enemy> enemies)
    {
        int firing = -1, aiming = -1; float nearestFire = FireReach, nearestAim = Reach; bool here = false, sign = false, aimsStill = false;
        for (int i = 0; i < enemies.Count; i++)
        {
            var enemy = enemies[i];
            var to = own - enemy.Position;
            float distance = to.Length();
            bool aims = distance is > 1f and < Reach && Vector3.Dot(enemy.Forward, to) > NoseCos * distance;
            if (enemy.Id == _id) (here, sign) = (distance < FireReach, enemy.Fires || aims);
            aimsStill |= aims && enemy.Id == _aims;
            if (enemy.Fires && distance < nearestFire) (firing, nearestFire) = (enemy.Id, distance);
            if (aims && distance < nearestAim) (aiming, nearestAim) = (enemy.Id, distance);
        }
        if (!aimsStill) (_aims, _aimsSince) = (aiming, now);
        if (_id >= 0 && here)
        {
            if (sign) _lastSign = now;
            if (now - _lastSign < KeepSeconds) return _id;
        }
        _id = firing >= 0 ? firing : _aims >= 0 && now - _aimsSince >= AimSeconds ? _aims : -1;
        _lastSign = now;
        return _id >= 0 ? _id : null;
    }

    /// <summary>Whether a shot at <paramref name="at"/> will pass the ship closely.</summary>
    internal static bool ComesClose(Vector3 at, Vector3 velocity, Vector3 own, Vector3 ownVelocity, float room)
    {
        var from = own - at;
        var speed = velocity - ownVelocity;
        float square = speed.LengthSquared();
        if (square < 1f) return false;
        float t = Vector3.Dot(from, speed) / square;
        return t is > 0f and < 2f && (from - speed * t).LengthSquared() < room * room;
    }
}
