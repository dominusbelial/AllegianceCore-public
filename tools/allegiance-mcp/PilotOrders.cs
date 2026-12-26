using Allegiance.ClientCore.State;

namespace Allegiance.Tools.McpSpawner;

/// <summary>AP1D — which order the AI pilot carries out. Pure: it knows orders and a clock, not the game.
/// <list type="bullet">
/// <item>A person's order comes before a bot's; among persons the newest one counts.</item>
/// <item>The first order is taken at once. After a change the next waits <see cref="Pause"/> seconds, twice as long with every further change
/// within <see cref="Window"/>, up to <see cref="LongestPause"/>; of those that wait only the newest is kept. So a flood of orders does not
/// turn the ship in circles.</item>
/// <item>The same order again changes nothing.</item>
/// </list>
/// One player, one memory: it outlives a hand-over, so quick presses of the key do not start the count again.</summary>
internal sealed class PilotOrders
{
    internal const double Pause = 3, LongestPause = 30, Window = 60, TargetGone = 3, HoldPlace = 30, LongestDuty = 300, AnswerPause = 3;

    internal readonly record struct Order(QueuedCommandState Command, string Giver);

    private readonly Queue<double> _changes = new();
    private readonly Dictionary<short, double> _answered = [];
    private double _changedAt = double.NegativeInfinity;

    public Order? Open { get; private set; }
    public Order? Next { get; private set; }
    /// <summary>When the open order began.</summary>
    public double Since { get; private set; }
    /// <summary>It has been flown: the ship left the hangar with it.</summary>
    public bool Flown { get; set; }
    /// <summary>Since when its target cannot be found, and since when the ship is at its place. NaN: not.</summary>
    public double GoneSince { get; set; } = double.NaN;
    public double ThereSince { get; set; } = double.NaN;

    /// <summary>A new pilot: nothing is open.</summary>
    public void Begin() { Open = Next = null; }

    public double PauseNow(double now)
    {
        while (_changes.TryPeek(out double at) && now - at > Window) _changes.Dequeue();
        return _changes.Count == 0 ? 0 : Math.Min(LongestPause, Pause * Math.Pow(2, Math.Min(_changes.Count - 1, 8)));
    }

    public void Take(Order order, double now)
    {
        if (Open is { } open && Same(open, order)) { Open = order; Next = null; return; }
        Next = order;
        Step(now);
    }

    /// <summary>True when another order begins now.</summary>
    public bool Step(double now)
    {
        if (Next is not { } next || now - _changedAt < PauseNow(now)) return false;
        (Open, Next) = (next, null);
        (Since, _changedAt) = (now, now);
        _changes.Enqueue(now);
        Flown = false;
        GoneSince = ThereSince = double.NaN;
        return true;
    }

    /// <summary>Done, impossible or withdrawn. What waits comes next.</summary>
    public void End() => Open = null;
    public void DropNext() => Next = null;

    /// <summary>One answer in <see cref="AnswerPause"/> seconds for each giver.</summary>
    public bool MayAnswer(short giver, double now)
    {
        if (_answered.TryGetValue(giver, out double at) && now - at < AnswerPause) return false;
        _answered[giver] = now;
        return true;
    }

    private static bool Same(Order a, Order b) => a.Command with { SenderId = -1 } == b.Command with { SenderId = -1 }
        && (a.Command.TargetType != Allegiance.Core.IgcObjectType.Buoy || a.Command.SenderId == b.Command.SenderId);
}
