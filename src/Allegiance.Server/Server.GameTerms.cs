using Allegiance.Core;
using Allegiance.Core.Content;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

/// <summary>
/// MA-042 — rulesets and content a player must have, checked at logon and at resume. Port-only; the nearest native
/// thing is the lobby's file-list CRC (<c>Allegiance/src/lobby/client.cpp:272-288</c>). A server that needs nothing
/// never comes past the first line of <see cref="RefuseForTerms"/>, so its traffic is what it was.
/// </summary>
public sealed partial class Server
{
    /// <summary>The core is the same for all games of a server, and its hash is taken once, at boot.</summary>
    private IReadOnlyList<ContentPack> _neededContent = [];
    private bool _hasTerms;
    private readonly PerPeerRateLimiter _termsLog = new();

    private void ResolveGameTerms(StaticCore core)
    {
        _neededContent = InstalledContent.Needed(_config.ArtPath, _config.StaticCore, core);
        _hasTerms = _neededContent.Count > 0;
        foreach (var game in _config.Games)
        {
            var terms = TermsOf(game);
            if (terms.IsEmpty) continue;
            _hasTerms = true;
            _ = terms.Encode();   // a core whose name cannot be sent stops the boot here, not the first logon
            Console.WriteLine($"[boot] '{game.Name}' needs {terms.Summary}; players without are told so before they join");
        }
    }

    private GameTerms TermsOf(GameConfig game) => new()
    {
        Rulesets = [.. game.ZombieEnabled ? [KnownRulesets.Zombie] : Array.Empty<Ruleset>(),
            .. Ruleset.TryParse(game.Ruleset, out var named) ? [named] : Array.Empty<Ruleset>()],
        Content = _neededContent,
    };

    /// <summary>True when the logon was refused and answered. The refusal carries the requirements: a client that knows
    /// the block answers it with its own on the same connection, every other client shows the sentence.</summary>
    private bool RefuseForTerms(ConnectionId from, LogonRequest req)
    {
        if (!_hasTerms || _peerShips.ContainsKey(from) || _pendingSideSelect.ContainsKey(from)
            || ResolveJoinMission(req.DwCookie) is not { } mission) return false;
        var needs = TermsOf(GameSettingsSafe(mission));
        if (GameTermsCheck.Refusal(needs, req.Terms) is not { } reason) return false;
        // A client below the owner's minimum is told that instead: the sentence names the build to get.
        bool tooOld = !CheckClientVersion(req, out string older);
        SendPeer(from, FedPacket.Pack([new LogonAck
        {
            CharNameOrFailureReason = tooOld ? older : reason,
            TimeServer = req.Time + 1,
            Terms = tooOld ? null : needs,
        }.Encode()]));
        var log = _termsLog.Ticket(from.Value);
        if (log.Emit)
            Console.WriteLine($"[logon] {from} '{ConsoleText(req.CharacterName)}' "
                + (req.Terms is null && !tooOld ? $"asked for {needs.Summary}" : $"refused: {ConsoleText(tooOld ? older : reason, 512)}"));
        else if (log.Summarize)
            Console.WriteLine($"[logon] {from}: {log.Suppressed} more logons without the needed rules or content (rate-limited)");
        return true;
    }
}
