using Allegiance.ClientCore.Session;
using Allegiance.Core.Collision;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Port orchestration, off by default (<c>finale_gather_seconds</c>). Without it a strike wing assembles inside the
/// enemy sector. In a 200 against 200 match on a three-sector map every bomber then crossed the battle alone and died there,
/// or at the enemy base while it waited for the rest. With it the wing and its escorts assemble in front of the aleph that
/// leads out of their home sector, leave at a shared time and attack as soon as they arrive.</summary>
internal sealed partial class BotManager
{
    /// <summary>How long the way is open at each departure. A pilot who left has <see cref="GatherLeaveSeconds"/> to be gone.</summary>
    internal const double GatherOpenSeconds = 12, GatherLeaveSeconds = 90;
    private const float GatherShortOfAleph = 1200f;

    /// <summary>Departures follow the clock of the server (AP1D; before, the computer's): the bots of one side run in several programs that
    /// do not know each other, and an AI pilot thinks on its player's computer. This way all of them leave together.</summary>
    internal static bool GatherOpen(double clockSeconds, double period) => clockSeconds % period < GatherOpenSeconds;

    /// <summary>With <c>bombers_per_side</c> a departure waits until at least three quarters of the side's bombers are there, but nobody
    /// waits longer than <see cref="GatherPatienceSeconds"/>. Every program sees the same ships, so all of them decide alike.</summary>
    internal static bool GatherComplete(int here, int most, double waited) => here >= (3 * most + 3) / 4 || waited >= GatherPatienceSeconds;

    internal const double GatherPatienceSeconds = 240;

    /// <summary>True when the tick belongs to the gathering: the pilot waits at home for the next departure.</summary>
    private bool GatherFinaleWing(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (!bot.FinaleBomberActive && !bot.FinaleEscort || bot.IsPod || bot.Finale is not { Rotated: false } run
            || run.Settings.GatherSeconds <= 0 || run.GameOverAt is not null || !FinaleSideArmed(run, bot.Side)
            || !run.Plans.TryGetValue(bot.Side, out var plan) || plan.KilledAt is not null || plan.TargetId == FinalePlan.NoTarget) return false;
        short sector = CsSector(cs);
        if (sector < 0 || sector == plan.Sector || now - bot.GatherLeftAt < GatherLeaveSeconds) return false;
        List<short>? path = null, back = null;
        bool home = false;
        lock (cs.Gate)
        {
            foreach (var station in cs.World.Stations.Values)
                if (station.SideId == bot.Side && station.ClusterId == sector) { home = true; break; }
            if (home) path = cs.World.Graph?.FindShortestPath(sector, plan.Sector);
            else if (bot.GatherLeftAt < run.TriggeredAt.GetValueOrDefault())   // caught outside by the call: join the others first
                back = cs.World.Stations.Values.Where(s => s.SideId == bot.Side)
                    .Select(s => cs.World.Graph?.FindShortestPath(sector, s.ClusterId)).Where(p => p is { Count: >= 2 }).MinBy(p => p!.Count);
        }
        if (back is not null)
        {
            bot.TargetId = null;
            bot.LastCluster = sector;
            if (!bot.GatherReturns) Console.WriteLine($"[strike] side={bot.Side} finale gather returns ship={bot.ShipId} sector={sector}");
            bot.GatherReturns = true;
            return TransitWarp(cs, bot, sector, back[1]);
        }
        // On the way already, or no way known yet: the ordinary finale transit decides.
        if (!home || path is not { Count: >= 2 } || !TryBuildWarpDestMap(cs, out var exits)
            || !TryFindWarpTo(cs, sector, path[1], exits, out var mouth, out _)) return false;
        bool open = GatherOpen(SharedClock(cs), run.Settings.GatherSeconds);
        if (bot.GatherWaitsSince is null || now - bot.GatherSeenAt > 5) bot.GatherWaitsSince = now;   // a new wait
        bot.GatherSeenAt = now;
        if (open && run.Settings.BombersPerSide > 0)   // few bombers: they go together
            lock (cs.Gate) open = GatherComplete(HeroBombers(cs.World, bot.Side, int.MaxValue).Count(id => cs.World.Ships[id] is { StationId: < 0 } s && s.SectorId == sector),
                run.Settings.BombersPerSide, now - bot.GatherWaitsSince.Value);
        if (open)
        {
            bot.GatherLeftAt = now;
            bot.GatherReturns = false;
            bot.GatherWaitsSince = null;
            Console.WriteLine($"[strike] side={bot.Side} finale gather leaves ship={bot.ShipId} role={(bot.FinaleEscort ? "escort" : "bomber")} sector={sector}");
            Say(bot, VoiceEvent.WingLeaves);
            return false;
        }
        if (FireResonator(bot, cs, mouth, sector, run.Settings.GatherSeconds, now))
        {
            bot.LastCluster = sector;
            return true;
        }
        if (bot.FinaleEscort && VisibleEnemyInSector(bot, cs, sector) is not null)   // the escorts guard the waiting bombers
        {
            EngageCombat(bot, now, null);
            bot.LastCluster = sector;
            return true;
        }
        bot.TargetId = null;
        CombatFlyTo(bot, GatherPoint(mouth, bot.ShipId), 150f, 400f, 0);
        bot.LastCluster = sector;
        return true;
    }

    /// <summary>A place of its own for each pilot, on a wide ring on the sector's side of the aleph.</summary>
    internal static Vector3 GatherPoint(Vector3 mouth, short shipId)
    {
        var inward = mouth.LengthSquared() > 1f ? (-mouth).Normalize() : new Vector3(0, 0, 1);
        // Two directions square to it and to each other.
        var side = (MathF.Abs(inward.Z) < .9f ? new Vector3(inward.Y, -inward.X, 0) : new Vector3(0, inward.Z, -inward.Y)).Normalize();
        var up = new Vector3(inward.Y * side.Z - inward.Z * side.Y, inward.Z * side.X - inward.X * side.Z, inward.X * side.Y - inward.Y * side.X);
        float angle = shipId * 2.399963f, radius = 150f + shipId % 7 * 100f, back = shipId % 5 * 90f;   // the golden angle spreads neighbours
        return mouth + inward * (GatherShortOfAleph + back) + side * (MathF.Cos(angle) * radius) + up * (MathF.Sin(angle) * radius);
    }
}
