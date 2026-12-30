namespace Allegiance.Tools.McpSpawner;

/// <summary>AP1B — what the AI pilot is doing that is worth watching. The order says nothing; <see cref="KeyMoments.Priority"/> does.</summary>
internal enum KeyMoment
{
    None, Launch, FirstAleph, Front, Duel, PodRescue, NovaBomb, Gather, EscortBomber, HealBomber, ManTurret, BombRun, BaseKill, FlightHome,
}

internal enum PilotPlace { Flying, Pod, Hangar, Turret }

/// <summary>Everything the choice of a moment may know. All of it comes from the player's own client: friends as its team list has them,
/// enemies only while that client may show them. Ids are -1 when there is none, distances are metres, hulls 0 to 1.</summary>
internal readonly record struct MomentFacts()
{
    public PilotPlace Place { get; init; }
    public float Hull { get; init; } = 1f;
    /// <summary>Seconds since this ship left the hangar.</summary>
    public double Flying { get; init; }
    /// <summary>Armed friends in space in this sector, and those within <see cref="KeyMoments.WingRange"/>.</summary>
    public int Friends { get; init; }
    public int Wing { get; init; }
    /// <summary>Visible armed enemies in this sector, and those within <see cref="KeyMoments.WingRange"/>.</summary>
    public int Foes { get; init; }
    public int FoesNear { get; init; }
    public short Foe { get; init; } = -1;
    public float FoeDistance { get; init; } = float.MaxValue;
    /// <summary>The nearest armed friend; perhaps in the next sector.</summary>
    public short Friend { get; init; } = -1;
    /// <summary>It is going somewhere, or we are where we want to be: worth flying beside.</summary>
    public bool FriendMoves { get; init; } = true;
    public bool CanRescue { get; init; }
    public short Pod { get; init; } = -1;
    public float PodDistance { get; init; } = float.MaxValue;
    public bool HasNanite { get; init; }
    /// <summary>A friendly bomber in flight, how many alephs away, and whether an enemy base we know stands in its sector.</summary>
    public short Bomber { get; init; } = -1;
    public int BomberHops { get; init; }
    /// <summary>Armed friends, no bombers, that are closer to it than we are.</summary>
    public int BomberGuards { get; init; }
    /// <summary>Metres to it while it is in this sector.</summary>
    public float BomberDistance { get; init; } = float.MaxValue;
    public float BomberHull { get; init; } = 1f;
    public bool BomberAtBase { get; init; }
    /// <summary>The own ship is a bomber.</summary>
    public bool FliesBomber { get; init; }
    /// <summary>An enemy base this client knows, and whether it stands in this sector.</summary>
    public short Base { get; init; } = -1;
    public bool BaseHere { get; init; }
    public float BaseHull { get; init; } = 1f;
    /// <summary>A bomb is on board; so many visible enemies stand close together.</summary>
    public bool HasNova { get; init; }
    public int Crowd { get; init; }
    public short Carrier { get; init; } = -1;
    /// <summary>Metres to the aleph the ship is about to fly through.</summary>
    public float AlephDistance { get; init; } = float.MaxValue;
    public bool CrossedAleph { get; init; }
    /// <summary>Alephs to the nearest own base where a ship can dock; 99 when there is none.</summary>
    public int HomeHops { get; init; }

    /// <summary>More of them than of us, so that one ship more does not turn the fight.</summary>
    public bool Outnumbered => FoesNear >= 3 && FoesNear > 2 * (Wing + 1);
    /// <summary>Several enemies and friends fight around the ship.</summary>
    public bool InBattle => FoesNear >= 3 && Wing >= 2 && Foe >= 0 && FoeDistance < KeyMoments.DuelRange;
    /// <summary>There is somebody here to fight, or to fly with.</summary>
    public bool BattleHere => Friends > 0 || Foes > 0;
}

/// <summary>
/// AP1B — chooses the key moment, one at a time. Pure: it sees <see cref="MomentFacts"/> and a clock, nothing else.
/// <list type="bullet">
/// <item>A moment lasts at least <see cref="MinHold"/>, unless its reason is gone for <see cref="Grace"/> or the ship must go home.</item>
/// <item>Only a clearly greater one (<see cref="Margin"/>) takes its place, and what was left rests for a while: so nothing flickers.</item>
/// <item>After its longest time a moment gives way to any other.</item>
/// <item>After <see cref="HungryAfter"/> without one the pilot is content with less: any fight and any company in the sector will do. So
/// where there is a battle, no gap reaches <see cref="LongestGap"/>. On the way through empty sectors only the alephs count.</item>
/// </list>
/// </summary>
internal sealed class KeyMoments
{
    internal const double MinHold = 6, Grace = 3, Rest = 12, HungryAfter = 25, LongestGap = 40;
    internal const int Margin = 10;
    internal const float WingRange = 4000f, DuelRange = 2500f, RescueRange = 2500f, RescueQuiet = 1500f, GuardRange = 1500f;
    internal const int EnoughGuards = 4;
    internal const float HomeHull = 0.35f, DyingBase = 0.12f, HealBelow = 0.9f;

    internal readonly record struct Choice(KeyMoment Kind, short Subject);
    private readonly record struct Offer(KeyMoment Kind, short Subject, int Priority);

    private readonly List<Offer> _offers = [];
    private readonly double[] _rests = new double[Enum.GetValues<KeyMoment>().Length];
    private double _began, _seen, _ended = double.NaN;
    private bool _small;

    public Choice Current { get; private set; }
    /// <summary>Seconds without a moment.</summary>
    public double Gap(double now) => Current.Kind != KeyMoment.None || double.IsNaN(_ended) ? 0 : now - _ended;
    public double Lasts(double now) => Current.Kind == KeyMoment.None ? 0 : now - _began;

    internal static int Priority(KeyMoment kind) => kind switch
    {
        KeyMoment.FlightHome => 110,   // stay alive
        KeyMoment.BaseKill => 100,
        KeyMoment.NovaBomb => 90,
        KeyMoment.HealBomber => 85,
        KeyMoment.BombRun => 75,
        KeyMoment.ManTurret => 70,
        KeyMoment.PodRescue => 65,
        KeyMoment.EscortBomber => 55,
        KeyMoment.FirstAleph => 50,
        KeyMoment.Duel => 45,
        KeyMoment.Launch => 40,
        KeyMoment.Front => 35,
        KeyMoment.Gather => 25,
        _ => 0,
    };

    /// <summary>After so long another moment may follow, however small.</summary>
    internal static double Longest(KeyMoment kind) => kind switch
    {
        KeyMoment.Launch => 15, KeyMoment.PodRescue => 20, KeyMoment.FirstAleph or KeyMoment.NovaBomb => 30, KeyMoment.Gather => 40,
        KeyMoment.Duel or KeyMoment.Front or KeyMoment.HealBomber => 60, KeyMoment.EscortBomber => 120,
        _ => double.PositiveInfinity,
    };

    /// <summary>For the line on the player's screen; the box holds about 32 letters after "AI PILOT: ".</summary>
    internal static string Text(KeyMoment kind) => kind switch
    {
        KeyMoment.Launch => "launching with the fleet",
        KeyMoment.FirstAleph => "through the first aleph",
        KeyMoment.Front => "fighting at the front",
        KeyMoment.Duel => "in a duel",
        KeyMoment.PodRescue => "picking up a pilot",
        KeyMoment.NovaBomb => "bringing a Nova Bomb",
        KeyMoment.Gather => "gathering with the wing",
        KeyMoment.EscortBomber => "escorting the bombers",
        KeyMoment.HealBomber => "repairing a bomber",
        KeyMoment.ManTurret => "manning a bomber's turret",
        KeyMoment.BombRun => "on the bomb run",
        KeyMoment.BaseKill => "attacking the enemy base",
        KeyMoment.FlightHome => "flying home",
        _ => "",
    };

    private void Collect(in MomentFacts f, bool hungry)
    {
        _offers.Clear();
        void Add(KeyMoment kind, short subject = -1, int raise = 0) => _offers.Add(new(kind, subject, Priority(kind) + raise));
        switch (f.Place)
        {
            case PilotPlace.Pod: Add(KeyMoment.FlightHome); return;
            case PilotPlace.Turret: Add(KeyMoment.ManTurret, f.Carrier); return;
            case PilotPlace.Hangar: if (f.Carrier >= 0) Add(KeyMoment.ManTurret, f.Carrier); return;
        }
        // A nanite gun repairs and a bomber drops bombs: neither looks for a duel. A ship that is badly hurt goes home when that is
        // near, else behind its friends: minutes of flight in a wreck are neither safe nor worth watching.
        bool hurt = f.Hull < HomeHull, even = !f.Outnumbered && !hurt, fights = even && !f.HasNanite && !f.FliesBomber;
        if (hurt && f.HomeHops < 99 && (f.HomeHops <= 1 || f.Friend < 0)) Add(KeyMoment.FlightHome);
        if (f.BaseHere && !f.HasNanite && f.Friends >= 2 && f.Friends + 1 >= f.Foes && (f.BaseHull < 0.5f || f.BomberAtBase))
            Add(KeyMoment.BaseKill, f.Base, f.BaseHull < DyingBase ? 20 : 0);   // the last shots are worth the ship
        if (f.HasNova && f.Crowd >= BotManager.NovaCrowd && f.Wing > 0) Add(KeyMoment.NovaBomb);
        if (f.Bomber >= 0)
        {
            if (f.HasNanite && f.BomberHops == 0 && f.BomberHull < HealBelow) Add(KeyMoment.HealBomber, f.Bomber);
            // A fighter beside a battle helps there first; it leaves only a bomber that is close by not alone (Domingo 2026-12-29).
            // Nor does it cross the map for a bomber that enough others are closer to.
            bool helps = fights && f.BomberDistance > GuardRange && (f.InBattle || f.BomberGuards >= EnoughGuards);
            if (!f.FliesBomber && f.BomberHops <= 2) Add(f.BomberAtBase ? KeyMoment.BombRun : KeyMoment.EscortBomber, f.Bomber, helps && !f.BomberAtBase ? -30 : 0);
        }
        // The bomber pushes on whatever comes at it: the fighters are for its gunners and its escort (Domingo 2026-12-30). For its wing it waits on the way.
        if (f.FliesBomber && f.Base >= 0) Add(KeyMoment.BombRun, f.Base);
        if (f.CanRescue && f.Pod >= 0 && f.PodDistance < RescueRange && f.FoeDistance > RescueQuiet) Add(KeyMoment.PodRescue, f.Pod);
        if ((!f.CrossedAleph || hungry) && f.AlephDistance < 3000f) Add(KeyMoment.FirstAleph);
        if (fights && f.Foe >= 0 && (hungry || f.FoeDistance < DuelRange)) Add(KeyMoment.Duel, f.Foe);
        if (f.Flying < 15 && f.Wing > 0) Add(KeyMoment.Launch);
        if (fights && f.Foes >= (hungry ? 1 : 2) && f.Friends >= (hungry ? 0 : 2)) Add(KeyMoment.Front);
        if (!even && f.Friend >= 0) Add(KeyMoment.Gather, f.Friend, 25);   // back to the others: before a duel, after a rescue
        else if (f.FriendMoves && (f.Wing >= 3 || hungry && f.Friends > 0)) Add(KeyMoment.Gather, f.Friend);
    }

    public Choice Pick(in MomentFacts facts, double now)
    {
        if (double.IsNaN(_ended)) _ended = now;
        bool idle = Current.Kind == KeyMoment.None;
        if (idle) _small = now - _ended >= HungryAfter;   // what a hungry pilot began, it may also go on with
        Collect(facts, hungry: _small);
        Offer? held = null, best = null;
        foreach (var offer in _offers)
        {
            if (offer.Kind == Current.Kind) { if (held is null || offer.Subject == Current.Subject) held = offer; continue; }
            bool free = facts.Place is PilotPlace.Pod or PilotPlace.Turret || offer.Kind is KeyMoment.FlightHome or KeyMoment.BaseKill
                || idle && now - _ended >= HungryAfter && facts.Place == PilotPlace.Flying;
            if (!free && now < _rests[(int)offer.Kind]) continue;
            if (best is not { } top || offer.Priority > top.Priority) best = offer;
        }
        if (idle) { if (best is { } first) Begin(first, now); return Current; }

        double lasted = now - _began;
        if (held is { } still)
        {
            _seen = now;
            bool must = best is { Kind: KeyMoment.FlightHome };
            if (best is { } next && (must || lasted >= MinHold && (next.Priority >= still.Priority + Margin || lasted >= Longest(Current.Kind)))) Begin(next, now);
            else if (Current.Kind is KeyMoment.Gather or KeyMoment.FirstAleph && lasted >= Longest(Current.Kind) && !facts.Outnumbered) End(now);   // enough of it: on to the front
            else if (still.Subject != Current.Subject) Current = new(still.Kind, still.Subject);   // the same moment, another ship
            return Current;
        }
        if (now - _seen < Grace && Current.Kind is not (KeyMoment.ManTurret or KeyMoment.FlightHome) && facts.Place == PilotPlace.Flying && best is not { Kind: KeyMoment.FlightHome })
            return Current;   // out of sight for a moment
        if (best is { } following) Begin(following, now);
        else End(now);
        return Current;
    }

    /// <summary>The driver could not do it: something else, and not this again at once.</summary>
    public void GiveUp(double now) { if (Current.Kind != KeyMoment.None) End(now, 3 * Rest); }

    private void Begin(Offer offer, double now)
    {
        if (Current.Kind != KeyMoment.None) _rests[(int)Current.Kind] = now + Rest;
        Current = new(offer.Kind, offer.Subject);
        _began = _seen = now;
    }

    private void End(double now, double rest = Rest)
    {
        _rests[(int)Current.Kind] = now + rest;
        Current = default;
        _ended = now;
    }
}

/// <summary>AP1B — how often the AI pilot calls or orders others: as often as a person who also has to fly, and never the same twice in a row.</summary>
internal sealed class CallPace
{
    internal const double BetweenCalls = 15, BetweenOrders = 45, SameAgain = 60;
    internal const int MostAsked = 3;
    private readonly Dictionary<short, double> _said = [];
    private double _called = double.NegativeInfinity, _ordered = double.NegativeInfinity;

    public bool MayCall(short line, double now)
    {
        if (now - _called < BetweenCalls || _said.TryGetValue(line, out double at) && now - at < SameAgain) return false;
        _called = _said[line] = now;
        return true;
    }

    public bool MayOrder(double now)
    {
        if (now - _ordered < BetweenOrders) return false;
        _ordered = now;
        return true;
    }
}
