using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Port orchestration, off by default (<c>finale_nova_bomb_every</c>): a few scouts carry one Nova Bomb each, once in a
/// match, and drop it in the middle of a crowd of enemies in the battle sector. Scouts used to take it for a scanner and
/// dropped dozens; this is the weapon on purpose. None falls after the final attack has begun: one bomb would kill the
/// gathered wing.</summary>
internal sealed partial class BotManager
{
    /// <summary>A crowd: this many visible enemies within this many metres. The blast reaches 3,000 m.</summary>
    internal const int NovaCrowd = 6;
    internal const float NovaCrowdRange = 1800f;

    private sealed partial class ActiveBot { public bool NovaDropped; }

    private static bool NovaDuty(ActiveBot bot) => !bot.NovaDropped && !bot.MedevacScout
        && bot.Role.Equals("scout", StringComparison.OrdinalIgnoreCase)
        && bot.Finale is { TriggeredAt: null, Rotated: false, GameOverAt: null } run
        && run.Settings.NovaBombEvery > 0 && bot.ShipId % run.Settings.NovaBombEvery == 0;

    /// <summary>Quiet before the attack: a bomb at the last moment took 118 ships of the wing that was setting off, and a
    /// side that loses a hundred ships comes back as one crowd a minute later.</summary>
    internal const double NovaQuietSeconds = 90;
    internal static bool NovaTime(double age, double attackMinutes) => age < attackMinutes * 60 - NovaQuietSeconds;

    /// <summary>The loadout with one Nova Bomb in place of the scanner probes. Without a legal way the loadout itself.</summary>
    internal static TechLoadoutSelector.Selection WithNovaBomb(StaticCore core, short civ, TechTreeBitMask techs, short dock,
        long budget, TechLoadoutSelector.Selection fit)
    {
        foreach (var (id, launcher) in core.Launchers.OrderBy(l => l.Key))
        {
            if (!core.ProbeTypes.TryGetValue(launcher.ExpendabletypeId, out var probe) || !TechLoadoutSelector.IsBombProbe(core, probe)) continue;
            List<ExpandedPartData> parts = [.. fit.Parts.Where(p => TechLoadoutSelector.Part(core, p.PartId).EquipmentType != EquipmentType.Dispenser),
                new(id, 1, 0, ExpandedPartData.FullyMounted)];
            if (!TechLoadoutSelector.Legal(core, civ, techs, dock, fit.HullId, parts)) continue;
            long price = Math.Max(0, core.HullTypes[fit.HullId].Price)
                + parts.Sum(p => TechLoadoutSelector.PartPrice(TechLoadoutSelector.Part(core, p.PartId), p.Amount));
            if (price <= budget) return fit with { Parts = parts, Price = price, Reason = $"nova bomb duty; {fit.Reason}" };
        }
        return fit;
    }

    /// <summary>Called under the session's lock with a bomb mounted.</summary>
    private static void MaybeDropNovaBomb(ActiveBot bot, ConnectionSession cs, double now, short sector, Vector3 position, short part)
    {
        if (bot.Lease is not null ? bot.NovaDropped : !NovaDuty(bot) || sector != bot.TargetSector || !NovaTime(now - bot.Finale!.Created, bot.Finale.Settings.AfterMinutes)) return;
        int crowd = cs.World.Ships.Values.Count(s => s.SideId >= 0 && s.SideId != bot.Side && !s.IsNotVisible && !s.IsDead
            && s.SectorId == sector && s.Latest is { } pose && !Catalog.IsLifepodHull(s.HullId)
            && (pose.Position - position).LengthSquared() < NovaCrowdRange * NovaCrowdRange);
        if (crowd < NovaCrowd) return;
        cs.SendFireExpendable(EquipmentType.Dispenser);
        bot.NovaDropped = true;
        bot.VoiceWish = VoiceEvent.NovaBomb;
        WeaponCoverage.Global.RecordDispenserDrop(bot.ShipId, part);
        Console.WriteLine($"[sc4] nova bomb dropped bot={bot.Name} side={bot.Side} sector={sector} enemies={crowd}");
    }
}
