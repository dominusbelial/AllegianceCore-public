using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// MA007 — which listed game quick play joins. One pure function over the directory rows.
/// <para>Native has no automatic choice: Play Online opens the zone club screen
/// (<c>WinTrek/introscreen.cpp:1822-1830</c>), and the game list's Join button takes whichever
/// row the player selected (<c>WinTrek/gamescreen.cpp:1299-1305</c>). The rules here are the port's.</para>
/// <para>A game is offered only when every fact needed is published and good; an unknown
/// fact excludes it. Among those left: games with people first, then the lower known delay
/// (unknown last), then directory order.</para>
/// </summary>
public static class QuickPlayChoice
{
    /// <summary>Why a row cannot be joined, in the order the rules are checked. A later value
    /// therefore means the row came closer to being joinable.</summary>
    public enum Reject
    {
        /// <summary>The directory lists nothing at all.</summary>
        NoServers,
        /// <summary>No usable address, or the game publishes no settings.</summary>
        Unusable,
        NotRunning,
        /// <summary>A private game: it asks for a password.</summary>
        Password,
        Full,
        NeedsUpdate,
        /// <summary>MA-042: it is played by rules or with content this game does not have.</summary>
        NeedsContent,
        /// <summary>Neither a guest nor this kind of account sign-in is accepted.</summary>
        NoAccess,
        /// <summary>Joinable after signing in.</summary>
        NeedsSignIn,
        /// <summary>Joinable now.</summary>
        None,
    }

    /// <summary><paramref name="Why"/> is <see cref="Reject.None"/> with a server, otherwise
    /// the reason of the row that came closest.</summary>
    public readonly record struct Result(ServerListing? Server, Reject Why);

    /// <summary>A match takes each name once, and everybody who opens a page starts as "pilot". So a visitor who chose no name gets
    /// a new one each time; after a reload the one from before may still be in the match.</summary>
    public static string VisitorName(string name)
        => name == new IntroPreferences().Pilot || name.Length == 11 && name.StartsWith("Pilot-", StringComparison.Ordinal) && name.AsSpan(6).IndexOfAnyExceptInRange('0', '9') < 0
            ? $"Pilot-{System.Security.Cryptography.RandomNumberGenerator.GetInt32(10000, 100000)}" : name;

    /// <summary>A page published for one server leads its visitors there and nowhere else, also when it is full. The lobby lists a
    /// WebSocket address only for a server approved by an account; the page's <paramref name="route"/> is its publisher's own word
    /// and always wins, so another server with the same name cannot lead visitors away.</summary>
    public static IReadOnlyList<ServerListing> Only(IReadOnlyList<ServerListing> directory, string? name, string? route = null)
        => string.IsNullOrWhiteSpace(name) ? directory : [.. directory.Where(s => s.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
            .Select(s => string.IsNullOrWhiteSpace(route) ? s : s with { WebSocketUrl = route })];

    public static Result Choose(IEnumerable<ServerListing> directory, string? installedVersion, bool signedIn,
        Func<ServerListing, int?>? delayMilliseconds = null, Func<ServerListing, bool>? lacksContent = null)
    {
        var why = Reject.NoServers;
        ServerListing? best = null;
        (int Empty, int Delay) bestRank = default;
        foreach (var server in directory)
        {
            bool serverFull = server.MaxPlayers > 0 && server.PlayerCount >= server.MaxPlayers;
            foreach (var game in ServerListing.ExpandMissions([server]))
            {
                var reject = Check(game, serverFull, installedVersion, signedIn, lacksContent);
                if (reject > why) why = reject;
                if (reject != Reject.None) continue;
                int delay = delayMilliseconds?.Invoke(game) is { } known and >= 0 ? known : int.MaxValue;
                var rank = (game.PlayerCount > 0 ? 0 : 1, delay);
                // Strictly better only: a tie keeps the earlier directory row.
                if (best is not null && rank.CompareTo(bestRank) >= 0) continue;
                (best, bestRank) = (game, rank);
            }
        }
        return new(best, why);
    }

    private static Reject Check(ServerListing game, bool serverFull, string? installedVersion, bool signedIn,
        Func<ServerListing, bool>? lacksContent)
    {
        bool reachable = game.PlayerHosted ? !string.IsNullOrWhiteSpace(game.Id)
            : !string.IsNullOrWhiteSpace(game.Address) && game.Port is > 0 and <= ushort.MaxValue;
        if (!HostPlatform.HasSockets) reachable = game.WebSocketUrl is not null;
        if (!reachable || game.Game is not { MaxPlayersPerGame: > 0 } settings) return Reject.Unusable;
        if (!settings.InProgress) return Reject.NotRunning;
        if (game.PasswordRequired) return Reject.Password;
        if (serverFull || !game.HasOpenTeamSlots
            || !QuickPlaySteps.GameOpen(settings.InProgress, game.PlayerCount, settings.MaxPlayersPerGame)) return Reject.Full;
        if (game.RequiresNewerClient(installedVersion)) return Reject.NeedsUpdate;
        if (lacksContent?.Invoke(game) == true) return Reject.NeedsContent;
        bool takesAccounts = game.Verified && !string.IsNullOrEmpty(game.IdentityServerId);
        if (game.AcceptsGuests || signedIn && takesAccounts) return Reject.None;
        return takesAccounts ? Reject.NeedsSignIn : Reject.NoAccess;
    }
}
