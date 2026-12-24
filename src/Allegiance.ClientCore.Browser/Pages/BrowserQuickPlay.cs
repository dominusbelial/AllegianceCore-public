using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.Browser.Pages;

/// <summary>First eligible directory row, then first running open mission in wire order.
/// Unknown running/capacity information fails closed. All ordinary browser gates apply.</summary>
public static class BrowserQuickPlay
{
    public sealed record Choice(BrowserServer Server, BrowserMission? Mission);

    public static Choice? First(Uri page, IEnumerable<BrowserServer> servers, string? clientVersion,
        bool guest, string? serverId = null)
    {
        foreach (var server in servers)
        {
            if (serverId is not null && server.Id != serverId) continue;
            if (BrowserJoinPolicy.Refusal(page, server, clientVersion is not null, guest) is not null
                || server.PasswordRequired || server.MaxPlayers <= 0 || server.PlayerCount >= server.MaxPlayers
                || !VersionAllowed(clientVersion, server.MinClientVersion)) continue;
            if (server.Missions is { Length: > 0 } missions)
            {
                foreach (var mission in missions)
                    if (!mission.PasswordRequired && BrowserJoinPolicy.Lacks(server, mission) is null && Open(mission.Game, mission.PlayerCount))
                        return new(server, mission);
            }
            else if (BrowserJoinPolicy.Lacks(server, null) is null && Open(server.Game, server.PlayerCount)) return new(server, null);
        }
        return null;
    }

    private static bool Open(BrowserMissionGame? game, int players) =>
        game is not null && QuickPlaySteps.GameOpen(game.InProgress, players, game.MaxPlayersPerGame);

    private static bool VersionAllowed(string? client, string? minimum) => string.IsNullOrEmpty(minimum)
        || Version.TryParse(client?.TrimStart('v', 'V'), out var actual)
        && Version.TryParse(minimum.TrimStart('v', 'V'), out var required) && actual >= required;
}
