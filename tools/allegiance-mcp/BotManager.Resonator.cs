using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Port orchestration, off by default (<c>finale_resonator_every</c>): a few bombers carry an Aleph Resonator (only big
/// ships can) and fire it at the aleph shortly before the gathered wing leaves. It goes off on both sides of the aleph 15 seconds
/// after the hit, so the way is clear when the wing comes through. It hits every side alike (native warpIGC.h:65-87 names no
/// launcher), so only one with a blast smaller than the wing's distance from the aleph is taken.</summary>
internal sealed partial class BotManager
{
    /// <summary>The shots are fired in this part of the wait: flight and fuse are over when the way opens.</summary>
    internal const double ResonatorFirstShot = 50, ResonatorLastShot = 25;

    private sealed partial class ActiveBot { public double ResonatorAt = double.NegativeInfinity, ResonatorTargetAt = double.NegativeInfinity; }

    internal static bool ResonatorTime(double clockSeconds, double period) =>
        period - clockSeconds % period is <= ResonatorFirstShot and > ResonatorLastShot;

    internal static DataMissileTypeIGC? Resonator(StaticCore core, short part) =>
        core.Launchers.TryGetValue(part, out var l) && core.MissileTypes.TryGetValue(l.ExpendabletypeId, out var m) && m.HasWarpBombCapability ? m : null;

    /// <summary>The loadout with the strongest resonator that is safe for the waiting wing in place of the missiles: on the same
    /// ship, or on another bomber when that one cannot carry it. Without a legal way the loadout itself.</summary>
    internal static TechLoadoutSelector.Selection WithResonator(StaticCore core, short civ, TechTreeBitMask techs, short dock,
        long budget, TechLoadoutSelector.Selection fit)
    {
        bool Legal(short hull, IReadOnlyList<ExpandedPartData> parts) => TechLoadoutSelector.Legal(core, civ, techs, dock, hull, parts);
        var hulls = core.HullTypes.Values.Where(h => h.HullId != fit.HullId && Showcase.ClassifyHull(h) == Showcase.HullRole.Bomber)
            .OrderByDescending(h => h.HitPoints).ThenBy(h => h.HullId).Prepend(core.HullTypes[fit.HullId]).ToArray();
        foreach (short id in core.Launchers.Keys.Where(id => Resonator(core, id) is { } r && r.BlastRadius < GatherShortOfAleph)
                     .OrderByDescending(id => Resonator(core, id)!.Value.BlastRadius).ThenBy(id => id))
            foreach (var hull in hulls)
            {
                List<ExpandedPartData> parts = [new(id, 1, 0, ExpandedPartData.FullyMounted)];
                if (!Legal(hull.HullId, parts)) continue;
                foreach (var part in fit.Parts)   // the rest of the loadout, as far as this ship takes it
                    if (TechLoadoutSelector.Part(core, part.PartId).EquipmentType != EquipmentType.Magazine && Legal(hull.HullId, [.. parts, part]))
                        parts.Add(part);
                long price = Math.Max(0, hull.Price) + parts.Sum(p => TechLoadoutSelector.PartPrice(TechLoadoutSelector.Part(core, p.PartId), p.Amount));
                if (price <= budget)
                    return fit with { HullId = hull.HullId, HullName = hull.Name, Parts = parts, Price = price,
                        Reason = $"aleph resonator duty on '{hull.Name}'; {fit.Reason}" };
            }
        return fit;
    }

    private static bool CarriesResonator(ActiveBot bot) => bot.LauncherPartId is { } id && Resonator(Catalog.RepresentativeCore(), id) is not null;

    /// <summary>Every Nth bomber of the attacking wing, by ship id: the bots of one side run in several programs.</summary>
    private static bool ResonatorDuty(ActiveBot bot) => bot.Finale is { Rotated: false, GameOverAt: null } run
        && run.Settings.ResonatorEvery > 0 && run.Settings.GatherSeconds > 0 && run.Plans.ContainsKey(bot.Side)
        && (bot.FinaleBomberActive || bot.FinaleBomberReserved) && bot.ShipId % run.Settings.ResonatorEvery == 0;

    /// <summary>True when the waiting bomber aims at the aleph this tick.</summary>
    private static bool FireResonator(ActiveBot bot, ConnectionSession cs, Vector3 mouth, short sector, double period, double now)
    {
        if (!CarriesResonator(bot) || now - bot.ResonatorAt < ResonatorFirstShot
            || !ResonatorTime((DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds, period)
            || !TryCsPose(cs, bot.ShipId, out var at, out var facing)) return false;
        short warp = -1;
        bool locked;
        lock (cs.Gate)
        {
            foreach (var w in cs.World.Warps.Values)
                if (w.ClusterId == sector && (Vec3(w.Position) - mouth).Length() < 1f) warp = w.WarpId;
            var state = cs.World.MissileLock;
            locked = state.IsReady && state.IsFullLock && state.TargetType == IgcObjectType.Warp && state.TargetId == warp;
        }
        if (warp < 0) return false;
        bot.TargetId = null;
        if (now - bot.ResonatorTargetAt > 3)
        {
            bot.ResonatorTargetAt = now;
            cs.SendOrderChange(bot.ShipId, OrderChange.CidGoto, OrderChange.CmdCurrent, IgcObjectType.Warp, warp);   // no attack order for an aleph (native shipIGC.h:1638-1647)
        }
        var (yaw, pitch, _) = SteerTowardDirection(facing, (mouth - at).Normalize());
        cs.CommandControls(new ControlData(yaw, pitch, 0, -1), 0);
        if (!locked) return true;
        cs.SendFireMissile();
        bot.ResonatorAt = bot.LastFireAt = now;
        Console.WriteLine($"[strike] side={bot.Side} resonator fired ship={bot.ShipId} warp={warp} sector={sector}");
        return true;
    }
}
