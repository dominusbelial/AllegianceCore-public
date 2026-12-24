using Allegiance.Core;
using Allegiance.Core.Content;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Session;

/// <summary>MA-042 — the client's half of the handshake for rulesets and content.</summary>
public sealed partial class ConnectionSession
{
    private LogonRequest? _sentLogon;
    private bool _termsAnswered;

    /// <summary>What is installed here, of the things a server asks for. The browser client, which has no artwork
    /// folder, sets its own.</summary>
    public Func<GameTerms, GameTerms> InstalledTerms { get; set; } = InstalledContent.Answer;

    /// <summary>What the server of this connection said it needs; null for an ordinary game, which says nothing.</summary>
    public GameTerms? RequiredTerms { get; private set; }

    /// <summary>Why the link could not be restored, when the server said so; null for an ordinary loss.</summary>
    public string? LossReason { get; private set; }

    private sealed class TermsRefusedException(string message) : Exception(message);

    private void SendLogon(LogonRequest request)
    {
        lock (_gate) _sentLogon = request;
        Send(FedPacket.Pack([request.Encode()]), logon: true);
    }

    /// <summary>The server refused and named what it needs: say once, on the same connection, what is installed. False
    /// when that was already said, so the refusal stands.</summary>
    private bool AnswerTerms(GameTerms needs)
    {
        if (_termsAnswered || _sentLogon is not { } request || _transport is not { } transport) return false;
        _termsAnswered = true;
        // Reading a core and its models takes a moment; the game thread waits for this gate.
        _ = Task.Run(() =>
        {
            GameTerms has;
            try { has = InstalledTerms(needs); }
            catch (Exception e)
            {
                Console.WriteLine($"[logon] cannot check the installed content: {e.Message}");
                has = new() { Rulesets = KnownRulesets.All };
            }
            lock (_gate)
            {
                if (_disposed || _lost || !ReferenceEquals(_transport, transport) || !ReferenceEquals(_sentLogon, request)) return;
                request.Terms = has;
                try { Send(FedPacket.Pack([request.Encode()]), logon: true); }
                finally { request.Terms = null; }   // the next server is told only when it asks
            }
        });
        return true;
    }
}
