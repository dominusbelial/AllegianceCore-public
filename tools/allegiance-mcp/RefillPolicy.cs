namespace Allegiance.Tools.McpSpawner;

internal enum RefillWay { None, Carrier, Station, Ripcord }

/// <summary>
/// CR1 — when a bot breaks off to be repaired and rearmed, and by which way. Pure: it sees one <see cref="View"/>, nothing else.
/// <para>A friendly carrier does it in the field: hull, shield, fuel, energy and ammunition are full and the ship is launched again at
/// once (native <c>LandOnCarrierEvent</c>, FedSrv.CPP:12814-13031). So a ship that is hurt or has shot itself empty uses one that is near.
/// A ship about to explode takes the quickest way there is: carrier, station, or ripcord home.</para>
/// <para>Native's own computer pilots do the same: they run for the nearest repair, a carrier or a station (shipIGC.cpp:1724-1905), and
/// a wingman at 60 or 30 % hull by its orders. Carriers never run.</para>
/// </summary>
internal static class RefillPolicy
{
    /// <summary>About to explode: by any way.</summary>
    internal const float CriticalHull = 0.35f;
    /// <summary>Hurt: only to a carrier that is near.</summary>
    internal const float HurtHull = 0.6f;
    internal const float EmptyAmmo = 0.05f;
    internal const double NearSeconds = 25;
    /// <summary>A ripcording ship can neither steer nor thrust (shipIGC.cpp:2885, 2962): not while somebody hits it, and only when it saves this much.</summary>
    internal const double RipcordGain = 5, CalmSeconds = 4;
    /// <summary>An armed enemy this close ends a countdown, or keeps one from being started.</summary>
    internal const float TooNear = 1500f;
    /// <summary>Once on the way, another way must be this much shorter.</summary>
    internal const double SwitchGain = 10;
    internal const double GiveUpSeconds = 120, RestSeconds = 45, RipcordAgainSeconds = 30;
    internal const float Repaired = 0.95f;
    /// <summary>What every ship ahead costs: a carrier has one launch slot and serves about one ship in this time.</summary>
    internal const double WaitSeconds = 3;

    /// <summary>The ships that set off for this carrier before a bot count as waiting time, so that the fleet does not gather round it.</summary>
    internal sealed class Queue
    {
        /// <summary>Who has not been heard of for so long is no longer on its way.</summary>
        internal const double Forgotten = 2;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<short, (short Carrier, double Since, double Seen)> _coming = new();

        public void Comes(short ship, short carrier, double since, double now) => _coming[ship] = (carrier, since, now);
        public void Leaves(short ship) => _coming.TryRemove(ship, out _);

        /// <param name="since">When this ship set off; one that has not yet stands behind all.</param>
        /// <param name="programs">The bots are spread evenly over so many programs, and each sees only its own.</param>
        public double Wait(short ship, short carrier, double since, double now, int programs)
        {
            int ahead = 0;
            foreach (var (other, at) in _coming)
                if (other != ship && at.Carrier == carrier && now - at.Seen < Forgotten && (at.Since, other).CompareTo((since, ship)) < 0) ahead++;
            return ahead * programs * WaitSeconds;
        }
    }

    /// <param name="NeedsAmmo">It carries a gun that uses ammunition.</param>
    /// <param name="Bombs">It is on its way to a base with bombs: its load is worth more than the ship.</param>
    /// <param name="CarrierSeconds">The flight and the wait there. Infinite when there is none it can land on; the same for the others.</param>
    /// <param name="RipcordSeconds">Countdown and the flight from the arrival to the dock.</param>
    /// <param name="CalmFor">Seconds since the last hit.</param>
    internal readonly record struct View(float Hull, float Ammo, bool NeedsAmmo, bool Bombs, double CarrierSeconds, double StationSeconds,
        double RipcordSeconds, double CalmFor, RefillWay OnTheWay = RefillWay.None);

    internal static RefillWay Decide(View v)
    {
        if (v.Bombs || v.Hull <= 0) return RefillWay.None;
        bool critical = v.Hull < CriticalHull, empty = v.NeedsAmmo && v.Ammo < EmptyAmmo;
        bool going = v.OnTheWay != RefillWay.None && (v.Hull < Repaired || empty);
        if (!critical && !going)
            return (v.Hull < HurtHull || empty) && v.CarrierSeconds <= NearSeconds ? RefillWay.Carrier : RefillWay.None;

        // Whoever left the fight for a carrier that is gone since fights on, unless it must go somewhere.
        if (!critical && v.OnTheWay == RefillWay.Carrier && !double.IsFinite(v.CarrierSeconds)) return RefillWay.None;
        double Cost(RefillWay way) => way switch
        {
            RefillWay.Carrier => v.CarrierSeconds,
            RefillWay.Station => v.StationSeconds,
            RefillWay.Ripcord => v.CalmFor >= CalmSeconds || v.OnTheWay == RefillWay.Ripcord ? v.RipcordSeconds + RipcordGain : double.PositiveInfinity,
            _ => double.PositiveInfinity,
        };
        var best = RefillWay.Carrier;                       // equal: the carrier, which costs no way back
        foreach (var way in (RefillWay[])[RefillWay.Station, RefillWay.Ripcord])
            if (Cost(way) < Cost(best)) best = way;
        if (!double.IsFinite(Cost(best))) return RefillWay.None;
        return going && double.IsFinite(Cost(v.OnTheWay)) && Cost(v.OnTheWay) - Cost(best) < SwitchGain ? v.OnTheWay : best;
    }
}
