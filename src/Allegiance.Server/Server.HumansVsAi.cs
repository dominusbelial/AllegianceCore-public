using Allegiance.Core.Model;
using Allegiance.Core.Transport;

namespace Allegiance.Server;

/// <summary>P1156 — Humans vs AI (port-only, <c>games[].humansVsAi</c>). The rule judges requests only: a move the
/// server makes itself (<see cref="TryJoinSide"/>, conversion, the seats kept for the next match) is never refused.</summary>
public sealed partial class Server
{
    /// <summary>True when this requester may not ask for this side. Native has the same rule for its drone games: only
    /// the bot login may join team 0 (FedSrv/FedSrv.CPP:6676-6688). A name never counts. Every side but the human one
    /// is closed, so a team the host adds in the lobby is no way around it.</summary>
    private bool BotsOnlySide(GameConfig game, short sideId, ConnectionId? requester, Mission? mission = null, string? name = null) =>
        game.HumansVsAi is { } mode && sideId != mode.HumanSide
        && !(requester is { } conn && _botAuthenticated.Contains(conn))
        && !(mission is not null && HiveSeatOf(mission, requester, name) == sideId);   // P1168b: a converted pilot comes back to the hive

    private void ValidateHumansVsAi()
    {
        foreach (var game in _config.Games)
            if (game.HumansVsAi is { } mode)
            {
                mode.Validate(game, _config.BotAuthenticationSecret);
                Console.WriteLine($"[boot] humansVsAi human={mode.HumanSide} ai={mode.AiSide}");
            }
    }
}
