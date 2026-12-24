using System.Globalization;
using Allegiance.Core;
using Allegiance.Core.Model;

namespace Allegiance.Tools.McpSpawner;

/// <summary>P1171b — how bots play a zombie game (port-only, no native rule). <c>ALLEGIANCE_BOT_INFECTION=0</c> gives
/// the bots from before, for comparison. The server never says which guns infect, so a host whose
/// <c>zombieMode.infectingPartIds</c> are not the default names them in <c>ALLEGIANCE_BOT_INFECTING_PARTS</c>.</summary>
internal sealed record InfectionBotOptions(bool Enabled, IReadOnlySet<short> InfectingParts)
{
    internal static InfectionBotOptions Read(Func<string, string?> environment)
    {
        string on = environment("ALLEGIANCE_BOT_INFECTION") ?? "1";
        if (on is not ("0" or "1")) throw new ArgumentException("ALLEGIANCE_BOT_INFECTION must be 0 or 1");
        var parts = new HashSet<short>();
        foreach (string text in (environment("ALLEGIANCE_BOT_INFECTING_PARTS") ?? "1010").Split(',', StringSplitOptions.TrimEntries))
            parts.Add(short.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out short id) ? id
                : throw new ArgumentException("ALLEGIANCE_BOT_INFECTING_PARTS needs comma-separated part ids"));
        return new(on == "1", parts);
    }
}

/// <summary>What a bot decides about its own infection.</summary>
internal enum InfectionAnswer { Healthy, KeepStrike, CannotCure, NoStation, WouldDie, Dock }

/// <summary>P1171b — when an infected bot flies home. Everything here is the bot's own: its meter as the server tells it
/// (<c>INFECTION_UPDATE</c>), its own hull, its own map.</summary>
internal static class InfectionRetreat
{
    internal const int DockAtPercent = 50;
    /// <summary>On a strike the infection must also be this old: one hit, however hard, ends no strike.</summary>
    internal const double StrikeSeconds = 3;
    /// <summary>Whoever shoots now keeps hitting about this long while the ship turns and runs.</summary>
    internal const double EscapeSeconds = 4;
    /// <summary>Losses are measured over this time.</summary>
    internal const double LossWindowSeconds = 2;
    internal const double LaunchWaitSeconds = 20;
    internal const float LaunchClearDistance = 3000;

    /// <param name="Cures">False for an infection brought back after quitting (P1168b), and for a cure.</param>
    /// <param name="TravelSeconds">To the nearest station that takes this hull; infinite when there is none.</param>
    /// <param name="HullLoss">Hull share lost per second just now.</param>
    /// <param name="PercentGain">Meter percent gained per second just now.</param>
    internal readonly record struct View(int Percent, bool Cures, bool Striking, double InfectedSeconds,
        double TravelSeconds, double Hull, double HullLoss, double PercentGain);

    internal static InfectionAnswer Decide(in View v)
    {
        if (v.Percent < DockAtPercent) return InfectionAnswer.Healthy;
        if (!v.Cures) return InfectionAnswer.CannotCure;
        if (v.Striking && v.InfectedSeconds < StrikeSeconds) return InfectionAnswer.KeepStrike;
        if (!double.IsFinite(v.TravelSeconds)) return InfectionAnswer.NoStation;
        double underFire = Math.Min(v.TravelSeconds, EscapeSeconds);
        return v.Hull - v.HullLoss * underFire <= 0 || v.Percent + v.PercentGain * underFire >= 100
            ? InfectionAnswer.WouldDie : InfectionAnswer.Dock;
    }
}

/// <summary>P1171b — what one hive bot can tell about the infection of the ships it sees. The server tells the level to the
/// infected pilot alone, so this is the server's rule (<c>InfectionMeter</c>) worked out from outside: how much visible
/// hull disappeared while Lances were seen to hit. The numbers are the defaults of <c>ZombieModeConfig</c>; the
/// server does not send its own.</summary>
internal sealed class InfectionSight
{
    internal const double FullAtHullShare = 0.5, HoldAtLevel = 0.5, FadeDelaySeconds = 3, FadeSeconds = 60;
    // A hit and the hull it cost arrive in different messages, in either order. So hull that disappears belongs to the
    // hits of the last moment, whichever they were.
    private const double HitCountsSeconds = 0.75, DropWaitsSeconds = 0.6;

    private sealed class Entry
    {
        public short HullId;
        public float Hull;
        public double Level, FirstHit, LastHit;
        public readonly List<(double At, double LanceShare, double Left)> Hits = [];
        public double Drop, DropAt = double.NegativeInfinity;
    }

    internal readonly record struct Guess(double Level, double SecondsSinceFirstHit, double SecondsSinceHit);

    private readonly Dictionary<short, Entry> _ships = [];

    /// <summary>A hull hit seen on this ship. <paramref name="lanceShare"/> is the share of the shooter's guns that are Lances:
    /// a hit does not say which gun it came from. <paramref name="most"/> is the hull share one such shot can take; what
    /// goes beyond it was a missile or a mine at the same moment.</summary>
    internal void Hit(short ship, double lanceShare, double now, double most = 1)
    {
        if (_ships.TryGetValue(ship, out var e)) e.Hits.Add((now, lanceShare, lanceShare * most));   // never seen: no hull to compare with
    }

    /// <summary>The ship as it looks now.</summary>
    internal void See(short ship, short hullId, float hull, double now)
    {
        if (!_ships.TryGetValue(ship, out var e) || e.HullId != hullId)
        {
            _ships[ship] = new() { HullId = hullId, Hull = hull };
            return;
        }
        e.Hits.RemoveAll(h => now - h.At > HitCountsSeconds);
        if (now - e.DropAt > DropWaitsSeconds) e.Drop = 0;
        if (hull < e.Hull) { e.Drop += e.Hull - hull; e.DropAt = now; }
        e.Hull = hull;
        if (e.Drop <= 0 || e.Hits.Count == 0) return;
        double lost = Math.Min(e.Drop * e.Hits.Average(h => h.LanceShare), e.Hits.Sum(h => h.Left));
        if (lost > 0)
        {
            double before = LevelAt(e, now);
            if (before <= 0) e.FirstHit = now;
            e.Level = Math.Min(1, before + lost / FullAtHullShare);
            e.LastHit = now;
            for (int i = 0; i < e.Hits.Count && lost > 0; i++)
            {
                double used = Math.Min(lost, e.Hits[i].Left);
                e.Hits[i] = e.Hits[i] with { Left = e.Hits[i].Left - used };
                lost -= used;
            }
        }
        e.Drop = 0;
    }

    internal Guess Of(short ship, double now) => _ships.TryGetValue(ship, out var e) && LevelAt(e, now) is > 0 and var level
        ? new(level, now - e.FirstHit, now - e.LastHit) : default;

    /// <summary>It docked, was destroyed, or changed sides.</summary>
    internal void Forget(short ship) => _ships.Remove(ship);
    internal void Clear() => _ships.Clear();

    private static double LevelAt(Entry e, double now) => e.Level >= HoldAtLevel - 1e-5 ? e.Level
        : Math.Max(0, e.Level - Math.Max(0, now - e.LastHit - FadeDelaySeconds) / FadeSeconds);
}

/// <summary>P1171b — whom a hive bot chases, with what, and when it stops.</summary>
internal static class InfectionHunt
{
    /// <summary>Below this a victim is an ordinary target: the first touch is no infection to finish.</summary>
    internal const double WorthFinishing = 0.05;
    internal const double NearlyFull = 0.8;
    internal const int ChasersWhenNearlyFull = 2;
    internal const double NoHitSeconds = 20, UnseenSeconds = 5, NearBaseSeconds = 12, LeaveAloneSeconds = 30;
    internal const float BaseDistance = 2000;
    private const double KeepsChasing = 0.15;
    private const float ShieldDown = 0.1f;

    internal readonly record struct Victim(short Id, double Level, float Hull, float Distance, int Chasers, int Cap);

    /// <summary>The rest of the meter needs more hull than is left: the ship is destroyed first.</summary>
    internal static bool CanStillFill(double level, float hull) => hull > (1 - level) * InfectionSight.FullAtHullShare;

    internal static bool Crowded(double level, int chasers) => level >= NearlyFull && chasers >= ChasersWhenNearlyFull;

    /// <summary>The fullest victim, with some loyalty to the one already chased.</summary>
    internal static short? Pick(IEnumerable<Victim> victims, short? current) => victims
        .Where(v => v.Level >= WorthFinishing && CanStillFill(v.Level, v.Hull) && v.Chasers < v.Cap && !Crowded(v.Level, v.Chasers))
        .OrderByDescending(v => v.Level + (v.Id == current ? KeepsChasing : 0)).ThenBy(v => v.Distance).ThenBy(v => v.Id)
        .Select(v => (short?)v.Id).FirstOrDefault();

    /// <summary>Other guns help while a shield is up, because no gun infects through one. After that they only take
    /// hull the meter needs. When it cannot fill any more, a kill is what is left.</summary>
    internal static bool LancesOnly(double level, float hull, float shield) =>
        CanStillFill(level, hull) && (level > 0 || shield <= ShieldDown);

    internal static string? GiveUp(double sinceHit, double unseen, double nearBase, double level, float hull) =>
        unseen >= UnseenSeconds ? "lost sight" : nearBase >= NearBaseSeconds ? "too long near their base"
        : sinceHit >= NoHitSeconds ? "no hit for 20 s" : level < WorthFinishing ? "faded"
        : !CanStillFill(level, hull) ? "too little hull left to fill it" : null;

    /// <summary>Below normal accuracy a hive bot's nose wanders around the lead by this much at the target. A Lance shot is
    /// so fast that the ordinary difficulty knob, which only shifts the lead, would not make it miss.</summary>
    internal static float AimError(float targetRadius, float accuracy) => accuracy >= 1 ? 0 : targetRadius * 1.8f * (1 / accuracy - 1);

    internal static Allegiance.Core.Collision.Vector3 Wander(Allegiance.Core.Collision.Vector3 aim, float distance, float error, double now, short ship)
    {
        if (error <= 0 || distance <= 1) return aim;
        var side = Allegiance.Core.Collision.Vector3.CrossProduct(aim, MathF.Abs(aim.Y) < .9f ? new(0, 1, 0) : new(1, 0, 0)).Normalize();
        var up = Allegiance.Core.Collision.Vector3.CrossProduct(side, aim);
        float a = (float)Math.Sin(now * 1.7 + ship), b = (float)Math.Cos(now * 1.1 + ship * 2.3);
        return (aim * distance + side * (error * a) + up * (error * b)).Normalize();
    }

    /// <summary>The trigger for the Lances alone: every gun when all are Lances, otherwise the first Lance's mount
    /// (<c>oneWeaponIGC</c> with the selected mount, Igc/weaponIGC.h:236-254).</summary>
    internal static int Trigger(IReadOnlyList<(short Part, int Mount)> guns, IReadOnlySet<short> lances) =>
        guns.All(g => lances.Contains(g.Part)) ? Allegiance.Core.Sim.ShipControlState.AllWeapons
            : Allegiance.Core.Sim.ShipControlState.OneWeapon | guns.First(g => lances.Contains(g.Part)).Mount;
}
