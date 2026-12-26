namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>One pilot of the popup's list.</summary>
/// <param name="CanLead">Others are shown with what they do, but cannot be chosen.</param>
/// <param name="Pays">What the commander adds for the bomber.</param>
internal readonly record struct BombRunPilot(short Ship, string Name, string Doing, bool CanLead, long Pays = 0);

/// <summary>
/// BM1 — the question to the commander who should lead a bomb run: the base, the pilots, who is marked, and the time that is left. Pure: the
/// game feeds it with pilots and the clock and carries out what it answers. It stops nothing and takes nothing but its own keys and clicks.
/// </summary>
internal sealed class BombRunPopup
{
    /// <summary>Asked for by the owner: who does nothing for ten seconds gets the suggestion.</summary>
    public const double CountdownSeconds = 10;
    /// <summary>More lines would reach into the lower part of the screen.</summary>
    public const int VisibleRows = 5;

    private readonly List<BombRunPilot> _pilots = [];
    private double _endsAt;
    private bool _chosen;

    public bool IsOpen { get; private set; }
    /// <summary>The commander opened it: it waits as long as it takes.</summary>
    public bool ByHand { get; private set; }
    public short Base { get; private set; } = -1;
    public string BaseName { get; private set; } = "";
    public IReadOnlyList<BombRunPilot> Pilots => _pilots;
    public short Marked { get; private set; } = -1;
    public BombRunPilot? MarkedPilot => _pilots.Where(p => p.Ship == Marked).Select(p => (BombRunPilot?)p).FirstOrDefault();

    public void Open(short enemyBase, string baseName, IEnumerable<BombRunPilot> pilots, short suggestion, double now, bool byHand)
    {
        (IsOpen, ByHand, Base, BaseName, _chosen, _endsAt) = (true, byHand, enemyBase, baseName, false, now + CountdownSeconds);
        _pilots.Clear();
        _pilots.AddRange(pilots);
        Marked = suggestion;
    }

    public void Close()
    {
        IsOpen = false;
        _pilots.Clear();
        (Marked, Base) = (-1, -1);
    }

    /// <summary>What the pilots do now. A pilot the commander chose stays marked while it can lead; a suggestion follows the best one.</summary>
    public void Refresh(IEnumerable<BombRunPilot> pilots, short? suggestion)
    {
        if (!IsOpen) return;
        _pilots.Clear();
        _pilots.AddRange(pilots);
        if (_chosen && MarkedPilot is { CanLead: true }) return;
        _chosen = false;
        Marked = suggestion ?? -1;
    }

    public void Hold(double seconds) => _endsAt += seconds;

    /// <summary>Whole seconds left, or null when it waits.</summary>
    public int? Left(double now) => !IsOpen || ByHand ? null : Math.Max(0, (int)Math.Ceiling(_endsAt - now));
    public float Share(double now) => (float)Math.Clamp((_endsAt - now) / CountdownSeconds, 0, 1);
    /// <summary>The time is up and somebody can lead. With nobody to lead it stays until there is one.</summary>
    public bool TimeIsUp(double now) => IsOpen && !ByHand && now >= _endsAt && MarkedPilot is { CanLead: true };

    /// <summary>The next pilot who can lead. The time begins anew: whoever chooses is not cut short.</summary>
    public void Next(double now)
    {
        var able = _pilots.Where(p => p.CanLead).ToList();
        if (able.Count > 0) Choose(able[(able.FindIndex(p => p.Ship == Marked) + 1) % able.Count].Ship, now);
    }

    public bool Choose(short ship, double now)
    {
        if (!IsOpen || !_pilots.Any(p => p.Ship == ship && p.CanLead)) return false;
        (Marked, _chosen, _endsAt) = (ship, true, now + CountdownSeconds);
        return true;
    }

    /// <summary>The first line shown; the marked pilot is always among them.</summary>
    public int FirstRow => Math.Clamp(_pilots.FindIndex(p => p.Ship == Marked) - VisibleRows + 1, 0, Math.Max(0, _pilots.Count - VisibleRows));

    public string Title(double now) => $"BOMB RUN on {BaseName}" + (Left(now) is { } left ? $" - {left} s" : "");
    public static string Row(BombRunPilot pilot) => $"{pilot.Name} - {pilot.Doing}" + (pilot.Pays > 0 ? $", you pay ${pilot.Pays}" : "");
    public string AssignText(string key) => MarkedPilot is { } p ? $"{Key(key)}{p.Name} leads" : "No pilot can lead now";
    public static string NextText(string key) => $"{Key(key)}next pilot";
    public static string NotNowText(string key) => $"{Key(key)}not now";
    private static string Key(string key) => key.Length > 0 ? key + ": " : "";
}
