namespace Allegiance.Tools.McpSpawner;

internal sealed record BackfillPilot(string Name, short Side, bool Bot, bool Protected, string Role, bool Owned, bool Ready = true,
    bool Striking = false);
internal sealed record BackfillDecision(short Side, int Humans, int Bots, string Action, string? Name = null);

/// <summary>Port orchestration, not a native rule. Monotonic wall time keeps the
/// reconnect grace independent of simulation acceleration and intermissions.</summary>
internal sealed class BackfillSeats(int seats, double graceSeconds = 30)
{
    private readonly int _seats = seats;
    private readonly Dictionary<short, double> _deficitSince = new();
    private readonly HashSet<short> _seen = new();
    private readonly Dictionary<short, int> _humans = new();
    private readonly Dictionary<short, int> _targets = new();
    private readonly HashSet<short> _leftByHuman = new();   // sides whose vacancy began with a human leaving

    internal void NewMatch() { _deficitSince.Clear(); _seen.Clear(); _leftByHuman.Clear(); }
    /// <param name="target">P1156b — this side's own number of seats. A raised target is no vacant seat somebody may
    /// return to, so it is filled without the grace.</param>
    /// <param name="keep">P1172 — bots above the target stay up to this size: the target is about to rise to it.</param>
    /// <param name="nobodyMissing">P1172 — every human counted lately is still in the game, so one who left this side
    /// changed sides (converted or cured) and nobody returns to that seat: no grace.</param>
    internal BackfillDecision? Decide(short side, IReadOnlyList<BackfillPilot> roster, double now, int? target = null,
        int keep = 0, bool nobodyMissing = false)
    {
        int seats = target ?? _seats;
        bool raised = _targets.TryGetValue(side, out int before) && seats > before;
        _targets[side] = seats;
        var pilots = roster.Where(p => p.Side == side).ToArray();
        int humans = pilots.Count(p => !p.Bot && p.Ready), bots = pilots.Count(p => p.Bot);
        bool first = _seen.Add(side);
        bool humanLeft = humans < _humans.GetValueOrDefault(side, humans);
        _humans[side] = humans;
        int total = humans + bots;
        if (total >= seats)
        {
            _deficitSince.Remove(side);
            _leftByHuman.Remove(side);
            if (total <= Math.Max(seats, keep)) return null;
            var drop = DropOrder(pilots).FirstOrDefault();
            return drop is null ? new(side, humans, bots, "protected") : new(side, humans, bots, "quit", drop.Name);
        }
        // Human counts intentionally survive NewMatch: a departure during the
        // two-second roster settling window is not a cold-start vacant seat.
        if (humanLeft)
        {
            if (!_deficitSince.ContainsKey(side)) _leftByHuman.Add(side);
            _deficitSince[side] = now;
        }
        else if (raised) _deficitSince[side] = now - graceSeconds;
        if (!_deficitSince.TryGetValue(side, out double since))
            _deficitSince[side] = since = first && !humanLeft ? now - graceSeconds : now;
        if (nobodyMissing && _leftByHuman.Contains(side)) since = now - graceSeconds;
        return now - since >= graceSeconds ? new(side, humans, bots, "join") : null;
    }

    internal static IEnumerable<BackfillPilot> DropOrder(IEnumerable<BackfillPilot> pilots) => pilots
        .Where(p => p.Bot && p.Owned && !p.Protected)
        .OrderBy(p => p.Striking)
        .ThenBy(p => p.Role.Equals("fighter", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
        .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase);
}
