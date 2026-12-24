using System.Net.Sockets;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>MA007 — every sentence the desktop's quick play can show. Each failure is one
/// plain sentence that says what happened.</summary>
public static class QuickPlayText
{
    public const string UpdateAdvice = "Update the game, then try again.";
    public const string NoAnswer = "The server did not answer in time.";
    public const string Lost = "The connection to the server was lost.";
    public const string StartTimeout = "The match has not started yet.";

    public static string NothingToJoin(QuickPlayChoice.Reject why) => why switch
    {
        QuickPlayChoice.Reject.NoServers => "No servers are online right now.",
        QuickPlayChoice.Reject.NotRunning => "No match is running right now.",
        QuickPlayChoice.Reject.Password => "Every running match is private and needs a password.",
        QuickPlayChoice.Reject.Full => "Every open match is full right now.",
        QuickPlayChoice.Reject.NeedsUpdate => "The open matches need a newer version of the game.",
        QuickPlayChoice.Reject.NeedsContent => "The open matches need rules or content your game does not have. Play Online says what.",
        QuickPlayChoice.Reject.NoAccess => "No open match accepts this kind of player.",
        QuickPlayChoice.Reject.NeedsSignIn => SignIn,
        _ => "No listed server can be joined.",
    };

    /// <summary>Shown on the main menu's sign-in line (F2 is that screen's sign-in key).</summary>
    public const string SignIn = "Quick play: the open matches need an account. Press F2 to sign in.";

    public static string Directory(Exception error) => error switch
    {
        HttpRequestException { StatusCode: { } status } => $"The lobby answered with an error (HTTP {(int)status}).",
        HttpRequestException => "The lobby could not be reached.",
        OperationCanceledException or TimeoutException => "The lobby did not answer in time.",
        JsonException or NotSupportedException => "The lobby sent a server list this game cannot read.",
        _ => "The server list could not be loaded.",
    };

    public static string Join(Exception error, string server) => error switch
    {
        TimeoutException or OperationCanceledException => $"{server} did not answer in time.",
        SocketException => $"{server} could not be reached.",
        IOException => $"The connection to {server} was lost.",
        HttpRequestException or JsonException => "The lobby could not confirm your account.",
        // The session raises exactly this type with the server's own LOGONACK reason.
        InvalidOperationException => Sentence(JoinRefusalText.From(error.Message, null, UpdateAdvice).Message),
        _ => $"Joining {server} did not work.",
    };

    /// <summary>The server's DELPOSITIONREQ answer to the join or to the side request.</summary>
    public static string Refused(DelPositionReqReason reason) => reason switch
    {
        DelPositionReqReason.BadPassword => "That match is private and needs a password.",
        DelPositionReqReason.TeamFull => "Both teams are full.",
        DelPositionReqReason.TeamBalance => "Joining now would make the teams uneven.",
        DelPositionReqReason.NoMission => "That match has ended.",
        DelPositionReqReason.NoBase or DelPositionReqReason.SideGone => "No team in that match can take new players.",
        DelPositionReqReason.LobbyLocked or DelPositionReqReason.NoJoiners => "That match is not taking new players.",
        DelPositionReqReason.InvalidRank => "Your rank does not fit that match.",
        DelPositionReqReason.WrongSquad => "That match is only for certain squads.",
        DelPositionReqReason.OutOfLives => "You have no lives left in that match.",
        DelPositionReqReason.Banned => "You are banned from that match.",
        _ => "The server refused to give you a place.",
    };

    public static string Departed(QuitSideReason reason, string? message)
        => reason == QuitSideReason.ServerShutdown && !string.IsNullOrWhiteSpace(message)
            ? message : ClientWorld.OwnBootMessage(reason) ?? "The server removed you from the match.";

    /// <summary>The notice in the hangar when only the purchase or the launch failed.</summary>
    public static string HangarNotice(string? reason)
        => "Quick play stopped here. " + (reason ?? "The launch did not finish.") + " You can buy and launch yourself.";

    private static string Sentence(string text)
        => text.Length == 0 ? "The server refused the join." : text[^1] is '.' or '!' or '?' ? text
            : char.ToUpperInvariant(text[0]) + text[1..] + ".";
}
