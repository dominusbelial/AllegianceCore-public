namespace Allegiance.Core.MapGen;

using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

/// <summary>WP1 — every game puts the warps of a sector on new places: around a ring, in a shuffled order,
/// from a random starting angle, each moved a little. Native has the routine twice, for map files
/// (<c>Igc/missionigc.cpp:3913-3971</c>) and for generated maps (<c>Igc/mapmakerigc.cpp:362-424</c>).
/// They differ in three places only:
/// <list type="bullet">
/// <item>the ring radius: 0.6 of the universe radius for files (<c>missionigc.cpp:3954</c>), the warp's own
/// z times it for generated maps (<c>mapmakerigc.cpp:404</c>; 0.6, or 0.85 for a warp to an enemy home);</item>
/// <item>fixed warps stay put, in files only (<c>missionigc.cpp:3958</c>). They still count towards the
/// spacing and take a place in the order;</item>
/// <item>the spin is reset, in files only (<c>missionigc.cpp:3968-3969</c>). Generated warps never spin
/// (<c>mapmakerigc.cpp:687-691</c>).</item>
/// </list>
/// Native keeps the order in an array of ten and asserts (<c>missionigc.cpp:3925-3927</c>); three shipped
/// maps have sectors with twelve. The same formula runs here for any number.
/// Runs before anything else is placed, as in native, so asteroids and treasures keep clear of the new
/// places (<c>missionigc.cpp:4048</c>; <c>mapmakerigc.cpp:462</c>).</summary>
public static class WarpPlacement
{
    /// <summary>A copy of a loaded map with its warps on the places for one game.</summary>
    public static MissionMap MoveFileWarps(MissionMap map, StaticCore core, IMapRandom rng)
    {
        var warps = map.Warps.ToArray();
        Place(map.Clusters, warps, core.Constants.FloatConstants[1], mapFile: true, rng);   // c_fcidRadiusUniverse
        FreeBuriedWarps(map, warps);
        return map.WithWarps(warps);
    }

    /// <summary>The way into a warp is open when no rock comes nearer to its centre than this many times its radius.</summary>
    internal const float OpenMouth = 1.5f;

    /// <summary>A port addition. The rocks of a map file stay where they are while the warps move, and native puts a warp inside
    /// a rock without noticing: nobody can enter it, and a map with one way to the enemy can never be won (seen in one of ten
    /// games on a map with 42 rocks in its middle sector). Such a warp slides towards the middle of the sector, which it faces,
    /// until the rock lies behind it; when that is not free either, outwards. Takes no random number, so every other place is
    /// native's.</summary>
    internal static void FreeBuriedWarps(MissionMap map, IList<DataWarpIGC> warps)
    {
        for (int i = 0; i < warps.Count; i++)
        {
            var warp = warps[i];
            if (WarpName.Parse(warp.Name ?? "").Fixed) continue;
            var from = new Vector3(warp.Position[0], warp.Position[1], warp.Position[2]);
            if (Open(map, warp, from) || from.LengthSquared() < 1f) continue;
            var inward = (-from).Normalize();
            const float step = 25f;
            Vector3? free = null;
            for (float way = step; way < from.Length() / 2f && free is null; way += step)
                if (Open(map, warp, from + inward * way)) free = from + inward * way;
            for (float way = step; way < 5000f && free is null; way += step)
                if (Open(map, warp, from - inward * way)) free = from - inward * way;
            if (free is { } at) warps[i] = warp with { Position = [at.X, at.Y, at.Z] };   // on the same line: it faces the middle as before
        }
    }

    private static bool Open(MissionMap map, DataWarpIGC warp, Vector3 at)
    {
        foreach (var rock in map.Asteroids)
        {
            if (rock.ClusterId != warp.ClusterId) continue;
            float reach = rock.Radius + warp.Radius * OpenMouth;
            if ((new Vector3(rock.Position[0], rock.Position[1], rock.Position[2]) - at).LengthSquared() < reach * reach) return false;
        }
        return true;
    }

    internal static void Place(IReadOnlyList<DataClusterIGC> clusters, IList<DataWarpIGC> warps,
        float majorRadius, bool mapFile, IMapRandom rng)
    {
        var bySector = Enumerable.Range(0, warps.Count).ToLookup(i => warps[i].ClusterId);
        foreach (var cluster in clusters)
        {
            int[] sector = bySector[cluster.ClusterId].ToArray();
            int n = sector.Length;
            if (n == 0) continue;

            float displacement = 2f / 3f;
            var order = Enumerable.Range(0, n).ToArray();
            if (n > 1)
            {
                displacement = MathF.Sin(MathF.PI / n) * 2f / 3f;
                // Native's own shuffle: every index swaps with any index, so not all orders are equally likely.
                for (int i = 0; i < n; i++)
                {
                    int swap = rng.Next(0, n);
                    (order[i], order[swap]) = (order[swap], order[i]);
                }
            }

            float bias = Range(rng, 0f, 2f * MathF.PI);
            for (int i = 0; i < n; i++)
            {
                var warp = warps[sector[i]];
                float r = (mapFile ? 0.6f : warp.Position[2]) * majorRadius;
                float angle = bias + order[i] * (2f * MathF.PI) / n;
                if (mapFile && WarpName.Parse(warp.Name ?? "").Fixed) continue;

                var position = RandomPosition(rng, r * displacement);
                position = new Vector3(position.X + MathF.Cos(angle) * r, position.Y + MathF.Sin(angle) * r, position.Z * 1.2f);
                var facing = new Orientation();
                facing.Set(-position);
                var forward = facing.GetForward();
                warps[sector[i]] = warp with
                {
                    Position = [position.X, position.Y, position.Z],
                    Forward = [forward.X, forward.Y, forward.Z],
                    Rotation = mapFile ? [0f, 0f, 1f, 0f] : warp.Rotation,
                };
            }
        }
    }

    // zlib/zmath.h:114-117. A double below 1 may round up to 1f, which native's FLT_EPSILON keeps out.
    private static float Range(IMapRandom rng, float min, float max) =>
        (float)rng.NextDouble() * (max * (1f - 1.1920929e-7f) - min) + min;

    // zlib/vector.cpp:37-57: even over the volume of the ball. The distance is drawn before the direction.
    private static Vector3 RandomPosition(IMapRandom rng, float radius)
    {
        float distance = Range(rng, 0f, 1f);
        if (distance == 0f) return Vector3.Zero;
        float sinPitch = Range(rng, -1f, 1f);
        float cosPitch = MathF.Sqrt(1f - sinPitch * sinPitch);
        float yaw = Range(rng, 0f, 2f * MathF.PI);
        return new Vector3(MathF.Cos(yaw) * cosPitch, MathF.Sin(yaw) * cosPitch, sinPitch) * (radius * MathF.Cbrt(distance));
    }
}
