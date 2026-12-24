namespace Allegiance.ClientCore.State;

/// <summary>MA-018 — how one attempt to get a lost connection back ended.</summary>
public enum ReconnectEnding
{
    SameShip,
    /// <summary>Back before the player had a ship (choosing a side), so nothing was lost.</summary>
    BackInLobby,
    ShipLost,
    MatchOver,
    SeatTaken,
    ServerRestarted,
    WrongPassword,
    TooLate,
    ServerGone,
    /// <summary>The server gave a reason of its own.</summary>
    Refused,
    Cancelled,
    /// <summary>MA-018B: this server holds no ships, so nothing was tried.</summary>
    NotOffered,
}

public enum ReconnectAction { Cancel, Continue, JoinAgain, ServerList }

/// <summary>
/// MA-018 — the words of the reconnect screens, shared by every HUD style and the browser page. Native has nothing
/// to copy: a dropped connection deletes the player at once (<c>FedSrv/FedSrv.CPP:4549-4566</c>).
/// <see cref="Announcement"/> is what a screen reader hears: it leaves out the running seconds, which would
/// otherwise be read aloud every second.
/// </summary>
public sealed record ReconnectNotice(string Title, string Message, IReadOnlyList<ReconnectAction> Actions, bool Failed = false)
{
    public const string WaitingTitle = "Connection lost, reconnecting";

    public string Announcement { get; init; } = $"{Title}. {Message}";

    public static string Label(ReconnectAction action) => action switch
    {
        ReconnectAction.Cancel => "Stop trying",
        ReconnectAction.Continue => "Choose a side",
        ReconnectAction.JoinAgain => "Join again",
        _ => "Server list",
    };

    public static ReconnectNotice Waiting(double secondsLeft)
    {
        int seconds = Math.Max(0, (int)Math.Ceiling(secondsLeft));
        const string about = "The game is frozen here. The server may hold your ship for a moment.";
        string left = seconds == 0 ? "The time may be up. Still trying." : $"{seconds} {(seconds == 1 ? "second" : "seconds")} left.";
        return new(WaitingTitle, $"{about} {left}", [ReconnectAction.Cancel])
        { Announcement = $"{WaitingTitle}. {about}" };
    }

    public static ReconnectNotice Ended(ReconnectEnding ending, string? reason = null) => ending switch
    {
        ReconnectEnding.SameShip => new("You are back", "The connection is back and you are in the same ship.", []),
        ReconnectEnding.BackInLobby => new("You are back", "The connection is back.", []),
        ReconnectEnding.ShipLost => new("You are back, but your ship is gone",
            "The server no longer has your ship. Choose a side to launch in a new one.", [ReconnectAction.Continue, ReconnectAction.ServerList]),
        ReconnectEnding.MatchOver => Failure("The match is over",
            "The match ended while you were away. Join again for the next one, or pick another server."),
        ReconnectEnding.SeatTaken => Failure("Your name is in use",
            "The server says a player with your name is already in the match. Wait a few seconds, then join again."),
        ReconnectEnding.ServerRestarted => Failure("The server restarted",
            "The match you were in is gone. Join again to play the new one, or pick another server."),
        ReconnectEnding.WrongPassword => Failure("The password has changed",
            "The server did not accept the game password. Join again and type the new one."),
        ReconnectEnding.TooLate => Failure("Too late",
            "The time to come back has run out. Join again to get a new ship, or pick another server."),
        ReconnectEnding.ServerGone => Failure("The server does not answer",
            "It may have stopped, or your network may be down. Check your network and join again, or pick another server."),
        ReconnectEnding.Refused => Failure("The server refused",
            $"It said: {(string.IsNullOrWhiteSpace(reason) ? "no reason given" : reason.Trim().TrimEnd('.'))}. Join again once that is solved, or pick another server."),
        ReconnectEnding.NotOffered => Failure("Connection lost",
            "This server does not hold your ship. Join again to get a new one, or pick another server."),
        _ => Failure("Stopped", "You stopped reconnecting. Join again, or pick another server."),
    };

    private static ReconnectNotice Failure(string title, string message) =>
        new(title, message, [ReconnectAction.JoinAgain, ReconnectAction.ServerList], Failed: true);
}
