using Allegiance.ClientCore.Session;
using Allegiance.Core.Collision;

namespace Allegiance.Tools.McpSpawner;

internal sealed partial class BotManager
{
    internal HomeDeparture CreateDeparture(HomeSlot slot) => new(slot, FreshHomeTraffic);

    private HomeTraffic? FreshHomeTraffic(HomeSectorKey key)
    {
        var decisions = FreshCoordination;
        return decisions?.Epoch == CoordinationEpoch ? decisions.Home?.FirstOrDefault(r => r.Key == key) : null;
    }

    private static HomeTraffic[]? HomeReports(ActiveBot[] bots)
    {
        Dictionary<HomeSectorKey, int>? counts = null;
        Dictionary<HomeSectorKey, SortedSet<short>>? exits = null;
        foreach (var bot in bots)
        {
            if (bot.Departure?.Key is not { } key || bot.Cs is not { } cs || !IsParticipating(bot)) continue;
            lock (cs.Gate)
            {
                if (cs.World.Mission?.Cookie != key.Cookie || cs.World.MissionGeneration != key.Generation
                    || cs.World.ResearchBriefing?.Epoch != key.Match || cs.World.MySideId != key.Side) continue;
                counts ??= [];
                exits ??= [];
                counts.TryAdd(key, 0);
                if (cs.World.Ships.TryGetValue(bot.ShipId, out var me) && me.SectorId == key.Sector
                    && me.StationId < 0 && !me.IsNotVisible) counts[key]++;
                if (!exits.TryGetValue(key, out var mouths)) exits[key] = mouths = [];
                foreach (var w in cs.World.Warps.Values)
                    if (w.ClusterId == key.Sector) mouths.Add(w.WarpId);
            }
        }
        return counts?.Select(p => new HomeTraffic(p.Key, p.Value, exits![p.Key].ToArray())).ToArray();
    }

    private bool DriveHomeDeparture(ActiveBot bot, ConnectionSession cs, short sector, double now, PreparedEngagement? prep)
    {
        var departure = bot.Departure;
        if (departure?.Key is not { } key || departure.Cleared || sector < 0) return false;
        if (cs.World.MySideId != key.Side || cs.World.Mission?.Cookie != key.Cookie
            || cs.World.MissionGeneration != key.Generation) { departure.Reset(); return false; }
        if (sector != key.Sector) { departure.Cleared = true; return false; }
        if (bot.OrderedCommand is not null || bot.OrderedTargetId is not null || HasFinaleDestination(bot)
            || bot.DefenseSector is not null || bot.FinaleEscort || bot.FlagTask != FlagDuty.None) return false;
        if (departure.Screen && !LeavesFightersToGunners(bot, cs))
        {
            EngageCombat(bot, now, prep);
            bot.LastCluster = sector;
            return true;
        }
        if (bot.Role.Equals("support", StringComparison.OrdinalIgnoreCase)) return false;
        Vector3 mouth;
        lock (cs.Gate)
        {
            // Only fly to a mouth whose geometry this client has received. The supervisor
            // supplies a consistent ordering to siblings with different partial views.
            var known = cs.World.Warps;
            var shared = FreshHomeTraffic(key);
            short? chosen = shared is null ? null : departure.SelectExit(shared.Exits);
            if (chosen is null || !known.ContainsKey(chosen.Value))
            {
                var local = known.Values.Where(w => w.ClusterId == sector && w.Position is { Length: 3 })
                    .Select(w => w.WarpId).Order().ToArray();
                chosen = departure.SelectExit(local);
            }
            if (chosen is not { } id || !known.TryGetValue(id, out var warp)
                || warp.ClusterId != sector || warp.Position is not { Length: 3 }) return false;
            mouth = Vec3(warp.Position);
        }
        FlyWarpLeg(bot, mouth);
        bot.LastCluster = sector;
        return true;
    }
}
