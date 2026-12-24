namespace Allegiance.Tools.McpSpawner;

/// <summary>P1156b2 — <c>--ai-commander</c>: who runs the humans' economy in Humans vs AI.</summary>
internal enum AiCommander
{
    /// <summary>A bot, until a human takes command. It helps with that, and gives command back to a human commander who returns.</summary>
    Auto,
    /// <summary>A bot. It does not help a human to take command, and keeps it once a human commander has left. While a
    /// human commands it is as quiet as with <see cref="Auto"/>.</summary>
    On,
    /// <summary>Nobody but the humans: no commander bot, and a wingman never keeps command from them.</summary>
    Off,
}

/// <summary>P1156b2 — decides from the server's team leader whether a human commands. The server alone makes leaders:
/// first on the side, <c>#mutiny</c>, donations, succession (FedSrv/fsmission.cpp:895-986,1510-1553,6098-6143). Pure.</summary>
internal sealed class HumanSideCommand(AiCommander option)
{
    /// <summary>With <see cref="AiCommander.Auto"/> nothing is spent this long after a human commander has gone: the
    /// same grace a lost seat gets.</summary>
    internal const double ReturnSeconds = 30;
    /// <summary>A leaving player's name can outlast the news of the next leader by a moment.</summary>
    internal const double SettleSeconds = 2;

    internal static AiCommander Parse(string text) => text switch
    {
        "auto" => AiCommander.Auto, "on" => AiCommander.On, "off" => AiCommander.Off,
        _ => throw new ArgumentException("--ai-commander requires auto, on or off"),
    };

    /// <param name="Leader">The server's team leader of the human side; null while unknown.</param>
    /// <param name="Humans">Humans seated on the human side.</param>
    /// <param name="BotCommander">The seated commander bot of that side.</param>
    /// <param name="Delegated">The human leader donates everything to a bot of this side: "you do it".</param>
    internal readonly record struct View(short? Leader, IReadOnlyDictionary<short, string> Humans, short? BotCommander, bool Delegated);

    private readonly object _sync = new();
    private string? _commander;     // the last human commander who did not give command away
    private bool _wasAway;
    private double _botLeadsSince = double.NaN;
    private volatile bool _humanCommands;

    internal AiCommander Option => option;
    internal bool HumanCommands => _humanCommands;

    /// <returns>The ship the leading bot should give command to, if any.</returns>
    internal short? Update(View view, double now)
    {
        lock (_sync)
        {
            if (view.Leader is not { } leader) return null;         // between two matches: nothing changes
            if (view.Humans.TryGetValue(leader, out var name))
            {
                (_commander, _wasAway, _botLeadsSince) = (view.Delegated ? null : name, false, double.NaN);
                _humanCommands = !view.Delegated;
                return null;
            }
            if (double.IsNaN(_botLeadsSince)) _botLeadsSince = now;
            short? back = null;
            if (_commander is { } gone)
            {
                foreach (var (ship, human) in view.Humans)
                    if (human.Equals(gone, StringComparison.OrdinalIgnoreCase)) back = ship;
                if (back is null) _wasAway = true;
                else if (!_wasAway)
                {
                    // Still here, and yet a bot leads: the humans moved command to it.
                    if (now - _botLeadsSince >= SettleSeconds) _commander = null;
                    back = null;
                }
            }
            _humanCommands = option == AiCommander.Auto && _commander is not null && (back is not null || now - _botLeadsSince < ReturnSeconds);
            if (option != AiCommander.On && back is not null) return back;
            if (option == AiCommander.Off) return view.Humans.Count == 0 ? null : view.Humans.Keys.Min();
            // A wingman that inherited command could never make room for a human.
            return view.BotCommander is { } bot && bot != leader ? bot : null;
        }
    }

    /// <summary>With <see cref="AiCommander.Auto"/> the bots agree to a mutiny against their own commander, so a lone human
    /// need not wait 30 seconds. With more humans the vote is theirs alone, and it is always theirs against a human.</summary>
    internal bool AgreesToMutiny(View view, short by) => option != AiCommander.On && view.Leader is { } leader
        && !view.Humans.ContainsKey(leader) && view.Humans.Count == 1 && view.Humans.ContainsKey(by);
}
