using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Pilots shoot an enemy rescue probe that is close: it sends the enemy's lifepods home at once
/// (native shipIGC.cpp:896-909), so the enemy is back in the fight sooner (Domingo 2026-12-29).</summary>
internal sealed partial class BotManager
{
    internal const float RescueProbeRange = 2000f;
    internal const int RescueProbeShooters = 2;
    internal const double RescueProbeGiveUp = 25;

    private sealed partial class ActiveBot { public short RescueProbe; public double RescueProbeSince; public readonly HashSet<short> TriedRescueProbes = []; }

    /// <summary>The nearest enemy rescue probe in reach that has a free place. A pilot stays with the one already chosen.</summary>
    internal static short? PickRescueProbe(IEnumerable<(short Id, short Side, Vector3 Position, short Abilities)> probes, Vector3 at,
        short current, Func<short, bool> isFriendly, Func<short, int> shooters, Func<short, bool> tried)
    {
        short? best = null;
        float nearest = RescueProbeRange;
        foreach (var (id, side, position, abilities) in probes)
        {
            if ((abilities & (DataProbeTypeIGC.EabmRescue | DataProbeTypeIGC.EabmRescueAny)) == 0 || side < 0 || isFriendly(side)
                || shooters(id) >= RescueProbeShooters || id != current && tried(id)) continue;
            float d = id == current ? 0f : (position - at).Length();
            if (d >= nearest) continue;
            nearest = d; best = id;
        }
        return best;
    }

    /// <summary>True when the pilot attacks a rescue probe this tick.</summary>
    private bool TryShootRescueProbe(ActiveBot bot, ConnectionSession cs, Vector3 at, short sector, double now)
    {
        if (bot.IsPod || bot.EconomyFree || bot.DefendingInPlace || bot.FinaleBomberActive || bot.FinaleEscort || bot.Zombie is not null || KillsGame(cs)
            || string.Equals(bot.Role, "bomber", StringComparison.OrdinalIgnoreCase)) return false;
        short? pick;
        lock (cs.Gate)
        {
            if (cs.World.Probes.Count == 0) return false;
            var types = Catalog.RepresentativeCore().ProbeTypes;
            pick = PickRescueProbe(cs.World.Probes.Values.Where(p => p.ClusterId == sector)
                    .Select(p => (p.ProbeId, p.SideId, p.Position, types.TryGetValue(p.ProbetypeId, out var type) ? type.EabmCapabilities : (short)0)),
                at, bot.RescueProbe, side => side == bot.Side || cs.World.AreAllied(bot.Side, side),
                id => _tickEngagers.GetValueOrDefault(id), bot.TriedRescueProbes.Contains);
        }
        if (pick is not { } probe || HasVisibleAttacker(bot, cs, sector, now)) { bot.RescueProbe = 0; return false; }
        if (probe != bot.RescueProbe)
        {
            bot.RescueProbe = probe; bot.RescueProbeSince = now;
            bot.LastTargetAt = double.MinValue;
            Console.WriteLine($"[rescue-probe] side={bot.Side} ship={bot.ShipId} attacks probe={probe} sector={sector}");
        }
        else if (now - bot.RescueProbeSince > RescueProbeGiveUp)
        {
            bot.TriedRescueProbes.Add(probe); bot.RescueProbe = 0;   // out of reach, for example behind a rock
            return false;
        }
        bot.TargetId = probe;
        _tickEngagers[probe] = _tickEngagers.GetValueOrDefault(probe) + 1;
        EngageShipAt(bot, cs, probe, now, 0, 0, probeTarget: true);
        return true;
    }
}
