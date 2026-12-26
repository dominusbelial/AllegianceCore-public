using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Port addition (Domingo 2026-12-26): the pilots who fly around a bomber go round the enemy's minefields that their side sees. In the
/// skirmish of that day three of four escorts were lost in one sector, two of them in the same field.</summary>
internal sealed partial class BotManager
{
    private const float MineMargin = 80f, MineLookAhead = 1500f;

    /// <summary>The enemy's fields in this sector. The caller holds the gate.</summary>
    private static List<(Vector3 At, float Radius)> EnemyFields(ClientWorld world, short side, short sector)
    {
        var fields = new List<(Vector3, float)>();
        var types = Catalog.RepresentativeCore().MineTypes;
        foreach (var mine in world.Mines.Values)
            if (mine.ClusterId == sector && mine.SideId != side && !world.AreAllied(side, mine.SideId) && types.TryGetValue(mine.MinetypeId, out var type))
                fields.Add((mine.Position, type.MineRadius));
        return fields;
    }

    /// <summary>Where to steer to get from <paramref name="from"/> to <paramref name="to"/> without flying through a field: the point itself, a point
    /// beside the first field in the way, or out of the field the ship is in. A goal inside a field moves to its edge.</summary>
    internal static Vector3 AroundFields(Vector3 from, Vector3 to, IReadOnlyList<(Vector3 At, float Radius)> fields)
    {
        if (fields.Count == 0) return to;
        static Vector3 Across(Vector3 way) => (MathF.Abs(way.Y) < 0.9f ? new Vector3(way.Z, 0, -way.X) : new Vector3(0, -way.Z, way.Y)).Normalize();
        foreach (var (at, radius) in fields)
        {
            float keep = radius + MineMargin;
            if ((from - at).Length() is var inside && inside < radius) return at + (inside > 1f ? (from - at) * (1f / inside) : Across(new(0, 0, 1))) * (keep + MineMargin);
            if ((to - at).Length() is var near && near < keep) to = at + (near > 1f ? (to - at) * (1f / near) : (from - at).Normalize()) * keep;
        }
        var line = to - from;
        float length = line.Length();
        if (length < 1f) return to;
        var way = line * (1f / length);
        float first = float.MaxValue;
        var goal = to;
        foreach (var (at, radius) in fields)
        {
            float keep = radius + MineMargin, along = (at - from) * way;
            if (along <= 0f || along - keep > MathF.Min(length, MineLookAhead) || along >= first) continue;
            var off = from + way * along - at;
            float miss = off.Length();
            if (miss >= keep || along > length && (to - at).Length() >= keep - 1f) continue;
            first = along;
            goal = at + (miss > 1f ? off * (1f / miss) : Across(way)) * (keep + MineMargin);
        }
        return goal;
    }
}
