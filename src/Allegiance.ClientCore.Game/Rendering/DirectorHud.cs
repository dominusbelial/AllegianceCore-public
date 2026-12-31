using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>DH1 — how much the director shows over its picture.</summary>
public enum DirectorHudLevel
{
    /// <summary>The own ship, the target, the way, the last message and the marks on the target.</summary>
    Full = 0,
    /// <summary>Only the marks on the target.</summary>
    Marks = 1,
    /// <summary>The picture alone.</summary>
    Off = 2,
}

/// <summary>DH1 — a part of the picture that is bright when it has something to say and nearly gone when not.</summary>
public sealed class QuietFade(double hold, float rest)
{
    private double _woken = double.NegativeInfinity, _last = double.NaN;

    public float Value { get; private set; }

    public void Wake(double now) => _woken = now;

    /// <summary>Quickly up, slowly down. <paramref name="shown"/> false: down to nothing.</summary>
    public float Step(double now, bool shown = true, bool awake = false)
    {
        if (awake) _woken = now;
        float dt = double.IsNaN(_last) ? 0f : (float)Math.Clamp(now - _last, 0, 0.1);
        _last = now;
        float goal = !shown ? 0f : now - _woken < hold ? 1f : rest;
        Value = goal > Value ? MathF.Min(goal, Value + dt * 4f) : MathF.Max(goal, Value - dt * (shown ? 0.6f : 2.5f));
        return Value;
    }
}

/// <summary>DH1 — the gauges of one ship: the values glide, and any loss makes them bright.</summary>
public sealed class DirectorGauge
{
    public const float LowHull = 0.35f;
    private const float Loss = 0.004f;

    private readonly QuietFade _fade = new(5, 0.35f);
    private int _subject = int.MinValue;
    private float _hull, _shield;
    private double _last = double.NaN;

    public float Hull { get; private set; }
    public float Shield { get; private set; }
    public float Fuel { get; private set; }
    public float Alpha => _fade.Value;
    public bool Low => _hull < LowHull;

    /// <summary>One picture. Null for <paramref name="subject"/>: there is nothing to show, and the last values fade away.</summary>
    public void Step(double now, int? subject, float hull = 0f, float shield = 0f, float fuel = 0f)
    {
        float dt = double.IsNaN(_last) ? 0f : (float)Math.Clamp(now - _last, 0, 0.1);
        _last = now;
        if (subject is not { } id) { _fade.Step(now, shown: false); _subject = int.MinValue; return; }
        (hull, shield, fuel) = (Clean(hull), Clean(shield), Clean(fuel));
        if (id != _subject)
        {
            (_subject, Hull, Shield, Fuel) = (id, hull, shield, fuel);
            _fade.Wake(now);
        }
        else if (hull < _hull - Loss || shield < _shield - Loss) _fade.Wake(now);
        (_hull, _shield) = (hull, shield);
        float glide = 1f - MathF.Exp(-dt * 9f);
        Hull += (hull - Hull) * glide; Shield += (shield - Shield) * glide; Fuel += (fuel - Fuel) * glide;
        _fade.Step(now, awake: hull < LowHull);
    }

    private static float Clean(float value) => float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
}

/// <summary>DH1 — one message of the chat, as the last line of a film: it comes, stays and goes, and never stacks up.</summary>
public sealed class DirectorSubtitle
{
    public sealed record Line(string Sender, string Text, Color Ink, int Rank);

    /// <summary>Whom a message is for: the higher one is shown first.</summary>
    public const int ForAll = 0, FromOwnSide = 1, ForOwnGroup = 2, ForThePlayer = 3;
    public const double Stays = 6, In = 0.25, Out = 0.9, Least = 1.8, Waits = 4;

    private Line? _shown, _next;
    private double _since, _offered;

    /// <summary>A new message. One of less weight than the one that waits is left out.</summary>
    public void Offer(Line line, double now)
    {
        if (_next is { } waiting && now - _offered < Waits && waiting.Rank > line.Rank) return;
        (_next, _offered) = (line, now);
    }

    public void Clear() => _shown = _next = null;

    /// <summary>What to show now and how strongly; null when there is nothing.</summary>
    public (Line Line, float Alpha)? Step(double now)
    {
        if (_shown is not null && (now - _since >= Stays || now < _since)) _shown = null;
        if (_next is { } next)
        {
            if (now - _offered > Waits || now < _offered) _next = null;
            else if (_shown is not { } shown || next.Rank > shown.Rank || next.Rank == shown.Rank && now - _since >= Least)
                (_shown, _since, _next) = (next, now, null);
        }
        if (_shown is not { } line) return null;
        double age = now - _since;
        return (line, (float)Math.Clamp(Math.Min(age / In, (Stays - age) / Out), 0, 1));
    }
}

/// <summary>DH1 — a sector on the small map: its name, its place on the big map and the colour of the side whose base stands in it.</summary>
public readonly record struct RouteSector(short Id, string Name, Vector2 Place, Color Ink);

/// <summary>DH1 — the way: the sector the ship is in and the next one, in the direction they have on the sector map. After an aleph the
/// next one glides into the place of the first.</summary>
public sealed class DirectorRoute
{
    public const double Glide = 0.8;
    private readonly QuietFade _fade = new(8, 0.45f), _way = new(double.PositiveInfinity, 0f);
    private double _moved = double.NegativeInfinity;
    private Vector2 _from;

    public RouteSector? Here { get; private set; }
    public RouteSector? Next { get; private set; }
    public float Alpha => _fade.Value;
    /// <summary>How much of the next sector and the line to it is there.</summary>
    public float WayAlpha => _way.Value;

    public void Step(double now, RouteSector? here, RouteSector? next)
    {
        if (here is null) { _fade.Step(now, shown: false); return; }
        if (here.Value.Id != Here?.Id)
        {
            bool travelled = Next is { } to && to.Id == here.Value.Id && Here is not null;
            _from = travelled ? Direction(Here!.Value.Place, Next!.Value.Place) : default;
            _moved = travelled ? now : double.NegativeInfinity;
            if (travelled) Next = null;
            _fade.Wake(now);
        }
        Here = here;
        if (next is not null)
        {
            if (next.Value.Id != Next?.Id) _fade.Wake(now);
            Next = next;
            _way.Wake(now);
        }
        _way.Step(now, next is not null);
        if (next is null && _way.Value <= 0f) Next = null;
        _fade.Step(now);
    }

    /// <summary>Where the picture still has to go, in lengths of the line: from 1 to 0 after an aleph.</summary>
    public Vector2 Rest(double now)
    {
        float t = (float)Math.Clamp((now - _moved) / Glide, 0, 1);
        return _from * ((1f - t) * (1f - t) * (1f - t));
    }

    /// <summary>From one sector to the other as on the sector map; to the right when both are at one place.</summary>
    public static Vector2 Direction(Vector2 from, Vector2 to)
    {
        var way = to - from;
        float length = way.Length();
        return length > 1e-4f && float.IsFinite(length) ? way / length : Vector2.UnitX;
    }
}

/// <summary>DH1 — a line of text that is there for a moment after it changes and then leaves the picture.</summary>
public sealed class DirectorNotice
{
    public const double Stays = 4;
    private readonly QuietFade _fade = new(Stays, 0f);
    private int _key;
    private bool _on;

    /// <param name="film">Only the director hides it; everywhere else it is there.</param>
    public float Step(double now, bool film, int key, bool must = false)
    {
        if (!film) { _on = false; return 1f; }
        if (!_on || key != _key) _fade.Wake(now);
        (_on, _key) = (true, key);
        return _fade.Step(now, awake: must);
    }

    /// <summary>The same for a text with a running clock or count in it: digits do not make it new.</summary>
    public static int KeyOf(string? text)
    {
        var key = new HashCode();
        foreach (char c in text ?? "") if (!char.IsDigit(c)) key.Add(c);
        return key.ToHashCode();
    }
}

/// <summary>DH1 — the marks on the target: corners round it and four petals that close in while a missile locks.</summary>
public sealed class DirectorMarks
{
    public const float Come = 0.3f, Flash = 0.35f;
    private int _target = int.MinValue;
    private double _since, _locked = double.NegativeInfinity, _last = double.NaN;
    private float _gap = 1f;

    /// <summary>0 to 1 while the corners close round a new target.</summary>
    public float Age { get; private set; }
    /// <summary>How far out the petals are: 1 at the start of a lock, 0 when it is full.</summary>
    public float Gap => _gap;
    public float Petals { get; private set; }
    public bool Locked { get; private set; }
    /// <summary>1 at the moment of the full lock, then quickly 0.</summary>
    public float Lit { get; private set; }

    public void Step(double now, int? target, float lockFraction)
    {
        float dt = double.IsNaN(_last) ? 0f : (float)Math.Clamp(now - _last, 0, 0.1);
        _last = now;
        if (target is not { } id) { _target = int.MinValue; (Age, Petals, Locked, Lit, _gap) = (0f, 0f, false, 0f, 1f); return; }
        if (id != _target) (_target, _since, _gap, Petals, Locked, _locked) = (id, now, 1f, 0f, false, double.NegativeInfinity);
        Age = (float)Math.Clamp((now - _since) / Come, 0, 1);
        float fraction = float.IsFinite(lockFraction) ? Math.Clamp(lockFraction, 0f, 1f) : 0f;
        bool locked = fraction >= 1f;
        if (locked && !Locked) _locked = now;
        Locked = locked;
        Lit = (float)Math.Clamp(1 - (now - _locked) / Flash, 0, 1);
        _gap += (1f - fraction - _gap) * (1f - MathF.Exp(-dt * 14f));
        Petals = Math.Clamp(Petals + (fraction > 0f ? dt : -dt) * 6f, 0f, 1f);
    }

    /// <summary>Half the side of the square, and how strong it is: a target that fills the picture needs no marks.</summary>
    public static (float Half, float Alpha) Square(float radius, float height)
    {
        float unit = height / 1080f, half = MathF.Max(radius * 1.12f + 5f * unit, 15f * unit);
        return (half, Math.Clamp((0.42f * height - half) / (0.14f * height), 0f, 1f));
    }
}

public static class DirectorHud
{
    public static readonly Color HullInk = new(255, 179, 92), ShieldInk = new(111, 199, 255), FuelInk = new(159, 226, 154),
        EnemyInk = new(255, 106, 92), LockingInk = new(255, 194, 74), LockedInk = new(109, 255, 138);

    public static DirectorHudLevel Next(DirectorHudLevel level) => level switch
    {
        DirectorHudLevel.Full => DirectorHudLevel.Marks,
        DirectorHudLevel.Marks => DirectorHudLevel.Off,
        _ => DirectorHudLevel.Full,
    };

    public static string Distance(float metres) => metres >= 1000f
        ? (metres / 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " km"
        : (MathF.Round(metres / 10f) * 10f).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " m";
}
