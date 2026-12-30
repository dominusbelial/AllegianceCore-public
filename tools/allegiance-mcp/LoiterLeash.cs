using Allegiance.ClientCore.Session;
using Allegiance.Core.Collision;

namespace Allegiance.Tools.McpSpawner;

/// <summary>How far out a pilot without a target may go. Waiting is slow flight straight ahead: after three minutes the ship was past the
/// sector's edge, where the hull is eaten up.</summary>
internal static class LoiterLeash
{
    /// <summary>At least this far, and <see cref="Beyond"/> further than the outermost aleph or station.</summary>
    public const float Least = 4000f, Beyond = 1500f;
    /// <summary>A ship on its way back turns to other things at this part of the reach.</summary>
    public const float BackTo = 0.6f;

    public static float Reach(float outermost) => MathF.Max(Least, outermost + Beyond);

    /// <summary>Whether the ship has to fly back towards the middle.</summary>
    public static bool Back(bool onItsWay, float away, float reach) => away > (onItsWay ? reach * BackTo : reach);
}

internal sealed partial class BotManager
{
    private sealed partial class ActiveBot { public short LoiterBackIn = -1; }

    private static bool LoitersTooFarOut(ActiveBot bot, ConnectionSession cs, Vector3 at)
    {
        short sector = CsSector(cs);
        float away = at.Length();
        if (away <= LoiterLeash.Least * LoiterLeash.BackTo) { bot.LoiterBackIn = -1; return false; }
        bool back = LoiterLeash.Back(bot.LoiterBackIn == sector, away, SectorReach(cs, sector));
        bot.LoiterBackIn = back ? sector : (short)-1;
        return back;
    }

    /// <summary>How far out ships go in this sector, from the alephs and stations this pilot knows.</summary>
    private static float SectorReach(ConnectionSession cs, short sector)
    {
        float outermost = 0f;
        lock (cs.Gate)
        {
            foreach (var warp in cs.World.Warps.Values)
                if (warp.ClusterId == sector && warp.Position is { Length: 3 } p) outermost = MathF.Max(outermost, Vec3(p).Length());
            foreach (var station in cs.World.Stations.Values)
                if (station.ClusterId == sector && station.Position is { Length: 3 } p) outermost = MathF.Max(outermost, Vec3(p).Length());
        }
        return LoiterLeash.Reach(outermost);
    }
}
