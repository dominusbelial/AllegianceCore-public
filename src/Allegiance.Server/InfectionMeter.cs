using Allegiance.Core.Sim;

namespace Allegiance.Server;

/// <summary>Why a ship's infection ended.</summary>
internal enum InfectionEnd { Docked, Death, ShipChanged, Faded }

/// <summary>P1166 — a pilot's meter is full. <paramref name="HiveSideId"/> is the attacker's side when the
/// filling hit landed; <paramref name="Seconds"/> is the time from the first infecting hit. With
/// <paramref name="Cure"/> (P1189) it is a cure, and the side is the one the pilot was converted from.</summary>
internal readonly record struct InfectionFull(Ship Victim, Ship Attacker, short HiveSideId, short WeaponPartId, double Time, double Seconds, bool Cure = false);

/// <summary>P1166 — how infected a ship is: 0 clean, 1 full. A holding meter no longer fades; it holds from
/// <paramref name="HoldAt"/>. <paramref name="HiveSideId"/> is the side of the last infecting hit, or of the
/// one that filled it. <paramref name="Cure"/> (P1189): the ship is being cured, and the side is the pilot's old one.</summary>
internal readonly record struct InfectionLevel(double Level, bool Holding, double HoldAt = 0, short HiveSideId = -1, bool Cure = false);

/// <summary>P1166 — the infection table of one mission: how much hull the infecting guns have taken from each
/// ship. P1189 — a ship has one meter, which either infects or cures, so both can never be pending. Knows only the meter; <c>Server.Infection.cs</c> decides which hits count. Sim thread only.</summary>
internal sealed class InfectionMeter(ZombieModeConfig rules)
{
    // Hull is a float fraction, so ten hits of 5 % add up to slightly less than half.
    private const double Rounding = 1e-5;

    private sealed class Entry
    {
        public double Level, FirstHit, LastHit;
        public short HullId, HiveSideId;
        public short? SideId;
        public bool Full, Cure;
    }

    private readonly Dictionary<Ship, Entry> _ships = new(ReferenceEqualityComparer.Instance);
    private readonly List<InfectionFull> _filled = [];

    public int Count => _ships.Count;

    /// <summary>P1168 — how this match's full meters ended, for the log.</summary>
    public int Converted, WouldHaveConverted, NoSeat, Cured;
    public string Tally => $"{Converted} converted, {WouldHaveConverted} computer pilots would have, {NoSeat} had no side to join, {Cured} cured";

    /// <param name="cureTo">P1189 — null for an infecting hit, or the side a curing one brings the pilot back to.</param>
    public void Hit(double now, Ship victim, Ship attacker, short weaponPartId, double hullLost, short? cureTo = null)
    {
        if ((cureTo ?? attacker.SideId) is not { } hive) return;
        bool cure = cureTo is not null;
        if (!_ships.TryGetValue(victim, out var e) || !Current(victim, e) || e.Cure != cure || LevelAt(e, now) <= 0)
        {
            _filled.RemoveAll(f => ReferenceEquals(f.Victim, victim));
            _ships[victim] = e = new Entry { FirstHit = now, HullId = victim.HullType.HullId, SideId = victim.SideId, Cure = cure };
        }
        else e.Level = LevelAt(e, now);
        e.LastHit = now;
        if (e.Full) return;
        e.HiveSideId = hive;
        e.Level += hullLost / rules.FullAtHullShare;
        if (e.Level < 1 - Rounding) return;
        e.Level = 1;
        e.Full = true;
        _filled.Add(new(victim, attacker, hive, weaponPartId, now, now - e.FirstHit, cure));
    }

    public InfectionLevel Of(Ship ship, double now)
    {
        if (!_ships.TryGetValue(ship, out var e) || !Current(ship, e)) return default;
        double level = LevelAt(e, now);
        return level <= 0 ? default : new(level, Holds(level), rules.HoldAtLevel, e.HiveSideId, e.Cure);
    }

    /// <summary>P1168b — give a ship the infection its pilot brought back; the three-second wait starts again.</summary>
    public void Restore(Ship ship, double level, short hiveSideId, bool cure, double now) =>
        _ships[ship] = new Entry { Level = level, FirstHit = now, LastHit = now, HullId = ship.HullType.HullId, SideId = ship.SideId, HiveSideId = hiveSideId, Cure = cure };

    /// <summary>Forget a ship, with any full meter not yet taken. Returns the level it had.</summary>
    public double Clear(Ship ship, double now)
    {
        if (!_ships.Remove(ship, out var e)) return 0;
        _filled.RemoveAll(f => ReferenceEquals(f.Victim, ship));
        return LevelAt(e, now);
    }

    /// <summary>Drop ships that faded clean, docked, left space, or changed hull or side.</summary>
    public void Sweep(double now, Action<Ship, InfectionEnd, double>? ended = null)
    {
        foreach (var (ship, e) in _ships)
        {
            double level = LevelAt(e, now);
            var end = !Current(ship, e) ? InfectionEnd.ShipChanged : level <= 0 ? InfectionEnd.Faded : (InfectionEnd?)null;
            if (end is null) continue;
            Clear(ship, now);   // Dictionary allows Remove while enumerating
            ended?.Invoke(ship, end.Value, level);
        }
    }

    /// <summary>The meters that filled since the last call. Each fill is handed out once.</summary>
    public InfectionFull[] TakeFilled()
    {
        if (_filled.Count == 0) return [];
        InfectionFull[] filled = [.. _filled];
        _filled.Clear();
        return filled;
    }

    private bool Holds(double level) => level >= rules.HoldAtLevel - Rounding;

    private double LevelAt(Entry e, double now) => Holds(e.Level) ? e.Level
        : Math.Max(0, e.Level - Math.Max(0, now - e.LastHit - rules.FadeDelaySeconds) / rules.FadeSeconds);

    private static bool Current(Ship ship, Entry e) => !ship.Dead && ship.Sector is not null && ship.StationId is null
        && ship.HullType.HullId == e.HullId && ship.SideId == e.SideId;
}
