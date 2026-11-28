using Allegiance.ClientCore.Session;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

internal readonly record struct HomeSectorKey(uint Cookie, long Generation, string? Match, short Side, short Sector);
internal sealed record HomeTraffic(HomeSectorKey Key, int Undocked, short[] Exits)
{
    // Workers report only their own pilots, so counts are additive. An aleph sighting is shared.
    internal static HomeTraffic[] Merge(IEnumerable<HomeTraffic> reports) => reports.GroupBy(r => r.Key)
        .Select(g => new HomeTraffic(g.Key, g.Sum(r => r.Undocked),
            g.SelectMany(r => r.Exits).Distinct().Order().ToArray())).ToArray();
}

internal sealed class HomeRoster
{
    private readonly Dictionary<short, int> _leads = [], _screens = [];

    // Called on the full side roster before partitioning, including recovery plans.
    internal HomeSlot? Assign(bool enabled, int count, short side, int ordinal, string role)
    {
        if (!enabled || count <= HomeDeparture.Capacity) return null;
        bool lead = role.Equals("scout", StringComparison.OrdinalIgnoreCase) && _leads.GetValueOrDefault(side) < 4;
        bool screen = !lead && !role.Equals("support", StringComparison.OrdinalIgnoreCase)
            && !role.Equals("boarder", StringComparison.OrdinalIgnoreCase) && _screens.GetValueOrDefault(side) < 2;
        if (lead) _leads[side] = _leads.GetValueOrDefault(side) + 1;
        if (screen) _screens[side] = _screens.GetValueOrDefault(side) + 1;
        return new(ordinal, lead, screen);
    }
}
internal sealed record HomeSlot(int Ordinal, bool ScoutLead, bool Screen)
{
    internal bool Priority => ScoutLead || Screen;
}

internal sealed class HomeDeparture(HomeSlot slot, Func<HomeSectorKey, HomeTraffic?> siblings)
{
    // Bot admission target. Leave headroom below PCore001's 72 single-pilot threshold
    // for miners, probes, other pilots and grants in flight between worker samples.
    internal const int Capacity = 48;
    internal bool BoughtDocked;
    internal bool Screen => slot.Screen;
    internal HomeSectorKey? Key { get; private set; }
    internal short? Exit { get; private set; }
    internal bool Cleared { get; set; }
    private double? _waitingSince;
    private double _recheck;
    internal double MaxWait => 60 + slot.Ordinal % 120;

    internal bool Hold(int local, int shared, double now)
    {
        if (slot.Priority || Math.Max(local, shared) < Capacity) return false;
        _waitingSince ??= now;
        return now - _waitingSince < MaxWait;
    }

    internal void Reset()
    {
        Key = null;
        ResetSortie();
    }

    internal void ResetSortie()
    {
        Exit = null;
        Cleared = false;
        _waitingSince = null;
        _recheck = 0;
    }

    // Caller owns the purchasing peer's world gate.
    internal bool HoldAtDock(ConnectionSession cs, short side, short ship, double now)
    {
        var w = cs.World;
        if (w.Mission is not { } mission || !w.Ships.TryGetValue(ship, out var me)
            || !w.Stations.TryGetValue(me.StationId, out var station) || station.SideId != side
            || !w.Clusters.TryGetValue(station.ClusterId, out var cluster) || !cluster.HomeSector) return false;
        var key = new HomeSectorKey(mission.Cookie, w.MissionGeneration, w.ResearchBriefing?.Epoch, side, station.ClusterId);
        if (key != Key) { ResetSortie(); Key = key; }
        if (now < _recheck) return true;
        int local = w.Ships.Values.Count(s => s.SectorId == key.Sector && s.StationId < 0
            && !s.Unknown && !s.IsNotVisible && s.State != ShipStatusMessage.StateDocked);
        if (!Hold(local, siblings(key)?.Undocked ?? 0, now)) return false;
        _recheck = now + .5;
        return true;
    }

    internal short? SelectExit(short[] known)
    {
        if (slot.Screen || known.Length == 0) return null;
        if (Exit is not { } old || Array.IndexOf(known, old) < 0)
            Exit = known[(slot.Ordinal / 3) % known.Length];
        return Exit;
    }
}
