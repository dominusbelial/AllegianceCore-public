using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

namespace Allegiance.Server;

/// <summary>P1166 — the infection meter of zombie games (port-only, <c>games[].zombieMode</c>). Hull damage
/// from the configured guns fills a per-ship meter; on a converted pilot's ship it is the curing guns that do
/// (P1189, <c>Server.Cure.cs</c>). What the pilot is told is in
/// <c>Server.InfectionGauge.cs</c>.</summary>
public sealed partial class Server
{
    private readonly Dictionary<Mission, InfectionMeter> _infection = new();
    private bool _zombieMode;

    /// <summary>Raised once per full meter, on the sim thread after the mission tick and before the tick's
    /// broadcast, just before the ship ends (<c>Server.Conversion.cs</c>).
    /// A ship that died, docked or changed hull in the same tick is not reported.</summary>
    internal event Action<InfectionFull>? InfectionFilled;

    /// <summary>How infected a ship is now, for P1170's gauge. Zero outside zombie games.</summary>
    internal InfectionLevel InfectionOf(Ship ship) =>
        ship.Mission is { } mission && _infection.TryGetValue(mission, out var meter) ? meter.Of(ship, _simNow) : default;

    private void ResolveZombieMode(StaticCore core)
    {
        _infection.Clear();
        _infectionSent.Clear();
        _infectionEnds.Clear();
        _infectionReturns.Clear();
        _zombieMode = _config.Games.Any(g => g.ZombieEnabled);
        foreach (var game in _config.Games.Where(g => g.ZombieEnabled))
        {
            var rules = game.ZombieMode!;
            Console.WriteLine($"[boot] *** ZOMBIE MODE (games[].zombieMode.enabled=true) *** '{game.Name}': infecting parts "
                + $"{string.Join(',', rules.InfectingPartIds)}, full at {rules.FullAtHullShare:P0} of the hull; allowDefections forced off");
            Console.WriteLine(rules.CuringPartIds.Any(id => core.PartTypes.TryGetValue(id, out var part) && part.Type is DataPartTypeIGC.Weapon)
                ? $"[boot] zombieMode: curing parts {string.Join(',', rules.CuringPartIds)}"
                : $"[boot] zombieMode: no curing gun in {_config.StaticCore}; nobody can be cured");
            foreach (short id in rules.InfectingPartIds)
                if (!core.PartTypes.TryGetValue(id, out var part) || part.Type is not DataPartTypeIGC.Weapon)
                    Console.WriteLine($"[boot] WARNING: zombieMode part {id} is not a gun in {_config.StaticCore}; it will never infect anyone");
        }
    }

    // Inside the hit loop: only count.
    private void OnHullDamaged(double now, Ship victim, Model? launcher, short weaponPartId, float hullLost)
    {
        if (weaponPartId < 0 || launcher is not Ship attacker
            || victim.Mission is not { Stage: MissionStage.Started } mission) return;
        var game = GameSettingsSafe(mission);
        if (!game.ZombieEnabled) return;
        bool cures = game.ZombieMode!.CuringPartIds.Contains(weaponPartId);
        if (!cures && !game.ZombieMode.InfectingPartIds.Contains(weaponPartId)) return;
        // With friendly fire on, a Lance still cannot recruit its own side.
        if (attacker.SideId is null || attacker.SideId == victim.SideId
            || AlliedSides(mission, attacker.SideId, victim.SideId) || game.ZombieMode.IsImmune(victim)) return;
        // P1189 — a converted pilot can only be cured, everybody else only infected.
        var converted = ConvertedPilot(mission, victim);
        if (cures != converted is not null) return;
        if (!_infection.TryGetValue(mission, out var meter))
            _infection[mission] = meter = new InfectionMeter(game.ZombieMode);
        meter.Hit(now, victim, attacker, weaponPartId, hullLost, converted?.HomeSide);
    }

    private void ClearInfection(Ship ship, InfectionEnd why)
    {
        if (ship.Mission is { } mission && _infection.TryGetValue(mission, out var meter)
            && meter.Clear(ship, _simNow) is > 0 and var level)
            LogInfectionEnd(ship, why, level);
    }

    private void AdvanceInfection(double now)
    {
        foreach (var mission in _missions) OfferCure(mission);   // P1189
        foreach (var (mission, meter) in _infection.ToArray())
        {
            if (!_missions.Contains(mission)) { EndInfectionMatch(mission); _infectionReturns.Remove(mission); continue; }
            meter.Sweep(now, LogInfectionEnd);
            CarryInfections(mission, meter, now);   // P1168b
            foreach (var full in meter.TakeFilled())
            {
                if (InfectionOf(full.Victim).Level < 1) continue;   // an earlier handler ended this ship or the match
                Console.WriteLine(FormattableString.Invariant(
                    $"[infection] ship {full.Victim.Id} side {full.Victim.SideId}: {(full.Cure ? "cure" : "infection")} meter full {full.Seconds:0.0}s after the first hit, by ship {full.Attacker.Id} side {full.HiveSideId} with part {full.WeaponPartId}"));
                SendFullInfection(full.Victim);   // P1170
                InfectionFilled?.Invoke(full);
                EndInfectedShip(full, meter);
            }
        }
    }

    private void LogInfectionEnd(Ship ship, InfectionEnd why, double level)
    {
        _infectionEnds[ship] = EndCarriedInfection(ship, why);   // P1170 tells the pilot
        Console.WriteLine(FormattableString.Invariant(
            $"[infection] ship {ship.Id}: meter cleared at {level:P0} ({why.ToString().ToLowerInvariant()})"));
    }
}
