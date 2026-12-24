using Allegiance.Core.Content;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Browser.Pages;

/// <summary>
/// P1061 — one closed decision for whether this page may open a server's advertised
/// WebSocket route. A public lobby page and the game route must be the same HTTPS
/// origin (the TLS proxy routes both). Signed-in joins need a verified ticket
/// issuer; guests need explicit admission. The starter core must match, and a
/// server that enforces a minimum client
/// version needs a build identity this browser can actually report. The password is
/// not a refusal: the player types the game password, and the server still checks it.
/// </summary>
public static class BrowserJoinPolicy
{
    public static string? Refusal(Uri page, BrowserServer server, bool hasClientVersion, bool guest = false)
    {
        if (server.Route(page.IsLoopback) is not { } route)
            return "Joining this server is not available in the browser (no web route).";
        Uri game;
        try
        {
            game = page.IsLoopback
                ? WebSocketEndpoint.FromLoopbackDirectoryListing(route).Uri
                : WebSocketEndpoint.FromServerListing(route).Uri;
        }
        catch (ArgumentException) { return "Joining this server is not available in the browser (invalid web route)."; }
        // Outside loopback development the page itself must be the secure public origin.
        if (!string.Equals(page.Scheme, "https", StringComparison.OrdinalIgnoreCase) && !page.IsLoopback)
            return "Online play needs the HTTPS lobby page.";
        // Same origin as this page; a route to another host would leave the policy's
        // connect-src and the TLS proxy's single-origin shape.
        if (!string.Equals(game.Host, page.Host, StringComparison.OrdinalIgnoreCase) || game.Port != page.Port)
            return "The game route is not on this lobby's origin.";
        if (!page.IsLoopback && !string.Equals(game.Scheme, "wss", StringComparison.OrdinalIgnoreCase))
            return "The game route must be secure.";
        if (guest && !server.AcceptsGuests)
            return "Sign in to join";
        if (!guest && (!server.Verified || string.IsNullOrEmpty(server.IdentityServerId)))
            return "Unverified identity servers are not available in the browser.";
        if (GameTerms.FromListing(null, server.Content) is { } needs) return NeedsDesktop(needs);
        if (!string.Equals(server.CoreFile, "PCore001.igc", StringComparison.OrdinalIgnoreCase))
            return "This core is not available in the browser starter pack.";
        if (!string.IsNullOrEmpty(server.MinClientVersion) && !hasClientVersion)
            return "This server requires client " + server.MinClientVersion
                + "; this browser generation does not report a build version. Republish it with a client version.";
        return null;
    }

    /// <summary>MA-042 — what this page can play: every ruleset of its build, and no content beyond the starter pack.</summary>
    public static GameTerms Installed(GameTerms needs) => new() { Rulesets = KnownRulesets.All };

    /// <summary>MA-042 — why one game cannot be joined although its server can; null when it can.</summary>
    public static string? Lacks(BrowserServer server, BrowserMission? mission)
    {
        if (server.Terms(mission) is not { } needs) return null;
        if (needs.Content.Count > 0) return NeedsDesktop(needs);
        return GameTermsCheck.Refusal(needs, Installed(needs))?.Replace("Update your game to join", "Reload this page to join");
    }

    private static string NeedsDesktop(GameTerms needs) =>
        $"This server needs {string.Join(" and ", GameTermsCheck.Items(needs.Content).Select(i => i.Label))}, which the browser game does not have. Use the desktop game to join.";
}
