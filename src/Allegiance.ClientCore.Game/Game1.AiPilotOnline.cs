using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// AP1D — the AI pilot on a server that allows it (<c>allowAiPilot</c>; the message is <c>AI_PILOTS</c>). The server says so when the player
/// joins, so the key answers at once and the ship is handed over in the same frame; the server hears of it and may still say no, then it
/// ends. Taking back needs no answer: the player flies in that frame, and the server is told. Port addition, no native counterpart.
/// </summary>
public sealed partial class Game1
{
    private const double AiPilotAnswerSeconds = 5;
    private AiPilot? _onlinePilot;
    private (ConnectionSession Session, string Core) _onlinePilotFor;
    private bool _aiOnline;
    private ushort _aiAsked;
    private double _aiAskedAt;

    /// <summary>Other people play here: the server decides. That is every game but the offline skirmish.</summary>
    private bool AiPilotNeedsServer => _skirmish is null || _skirmish.Options.HostLan;

    private AiPilot? PilotForThisGame()
    {
        if (_skirmish is { } battle) return battle.AiPilot;
        string core;
        lock (_session.Gate) core = _session.World.Mission?.StaticCoreFile ?? "";
        if (_onlinePilot is not null && _onlinePilotFor == (_session, core)) return _onlinePilot;
        EndOnlinePilot();
        _onlinePilotFor = (_session, core);
        return _onlinePilot = AiPilot.ForServer(_serverArtworkPath ?? ExternalPaths.Resolve(ExternalResourceKind.Artwork), core);
    }

    private void TellServerAiFlies()
    {
        _aiOnline = AiPilotNeedsServer;
        if (!_aiOnline) return;
        _aiAsked = _session.SendAiPilot(true);
        _aiAskedAt = _nowSeconds;
    }

    private void TellServerIFly()
    {
        if (_aiOnline && !_session.Lost) _session.SendAiPilot(false);
        _aiOnline = false;
    }

    /// <summary>Under the session's gate.</summary>
    private string? WhyServerEndsAiPilot()
    {
        if (!_aiOnline) return null;
        var world = _session.World;
        if (!world.AiPilotAllowed) return "this server does not allow it.";
        if (world.AiPilotAnswer == _aiAsked) return world.AiPilotGranted ? null : "the server does not allow it now.";
        return _nowSeconds - _aiAskedAt > AiPilotAnswerSeconds ? "the server does not answer." : null;
    }

    /// <summary>The end of every update: the brain lives as long as the connection it was made for.</summary>
    private void WatchOnlinePilot()
    {
        if (_onlinePilot is not null && (!ReferenceEquals(_onlinePilotFor.Session, _session) || !_session.Connected || _session.Lost || _skirmish is not null)) EndOnlinePilot();
    }

    private void EndOnlinePilot()
    {
        _onlinePilot?.Dispose();
        (_onlinePilot, _onlinePilotFor) = (null, default);
    }

    /// <summary>What a team mate ordered and the AI has not finished is the player's now: it stands on the HUD as the accepted order, and
    /// nothing of it is carried out until the player does so.</summary>
    private void SayOpenOrder(PilotOrder? order)
    {
        if (order is not null) SayAboutAiPilot($"Open order from {order.Giver}: {order.Text}");
    }
}
