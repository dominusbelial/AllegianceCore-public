using System.Net.Sockets;
using Allegiance.ClientCore.State;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Session;

/// <summary>MA-018 — what a person sees of the P813c reconnect: the frozen world, the time left, a way to stop, and
/// how it ended. MA-018B: the server's answer to the logon says whether it holds the ship, and for how long.</summary>
public sealed partial class ConnectionSession
{
    // Pauses between tries double from the first to the last value; a five-second window gets about seven tries.
    private const int FirstRetryDelayMs = 250, LongestRetryDelayMs = 1000;
    // A connection that is lost again this soon starts at the longest pause, so a server that accepts and drops
    // cannot be dialled in a tight loop.
    private const int UnstableMs = 10_000;
    private const int AnswerWaitMs = 1500, ClockWaitMs = 750;

    // A ping without an answer for this long means that the line is dead, not slow.
    private const int PingAnswerMs = 1000;

    private volatile bool _reconnectWhenOffered;
    private long? _unansweredSince;   // the first ping since the server was last heard, guarded by _gate
    private volatile bool _reconnectPending;
    private volatile bool _worldHeld;
    private int _reconnectRound;
    private long _reconnectDeadline;
    private long _lastRestoredTick = -UnstableMs;
    private ReconnectEnding? _ending;
    private string? _endingReason;
    private bool _nameInUse, _unreachable;
    private uint? _serverClockMs, _clockBeforeLoss;

    /// <summary>A person watches this session: keep the world as it was until the server lets us back in, send no
    /// game messages meanwhile, and work out why a return failed. Off for bots, whose loops expect an empty world.</summary>
    public bool ReconnectForPlayer { get; set; }

    /// <summary>True from the loss until <see cref="Ending"/> is known (or the session is <see cref="Lost"/>).</summary>
    public bool ReconnectPending => _reconnectPending;

    /// <summary>Counts losses that led to a reconnect, so a quick one between two frames is still noticed.</summary>
    public int ReconnectRound => Volatile.Read(ref _reconnectRound);

    /// <summary>How long the server of this connection holds a lost ship; null when it did not say.</summary>
    public double? OfferedReconnectSeconds { get; private set; }

    /// <summary>MA-018B — reconnect if, and for as long as, the server offers it. The logon carries the resume token
    /// before the answer is known; a server without the feature ignores it.</summary>
    public void ReconnectWhenOffered()
    {
        lock (_gate)
        {
            _autoReconnect = false;
            _reconnectWhenOffered = true;
            ReconnectForPlayer = true;
        }
    }

    private void TakeReconnectOffer(uint? milliseconds)   // holds _gate
    {
        double? seconds = milliseconds / 1000.0;
        if (seconds is not null && seconds != OfferedReconnectSeconds) Console.WriteLine($"[reconnect] the server holds a lost ship for {seconds:0.##}s");
        OfferedReconnectSeconds = seconds;
        if (!_reconnectWhenOffered) return;   // off, or a window set by hand
        if (seconds is { } window) _reconnectWindowSeconds = window;
        _autoReconnect = seconds is not null;
    }

    /// <summary>Counted from the moment the line dropped, as well as that can be known (<see cref="LineDroppedTick"/>).
    /// It can reach zero while tries go on: the server's own count starts when the server notices, which on a silent
    /// line is up to half a minute later.</summary>
    public double ReconnectSecondsLeft =>
        _reconnectPending ? Math.Max(0, (Volatile.Read(ref _reconnectDeadline) - Environment.TickCount64) / 1000.0) : 0;

    /// <summary>How the last reconnect ended; null before the first and while one runs.</summary>
    public ReconnectEnding? Ending { get { lock (_gate) return _ending; } }
    public string? EndingReason { get { lock (_gate) return _endingReason; } }

    /// <summary>Do not reconnect: the next server offers no grace time.</summary>
    public void DisableAutoReconnect()
    {
        _autoReconnect = _reconnectWhenOffered = false;
        ReconnectForPlayer = false;
    }

    /// <summary>The player stops the attempt. False when it had already ended.</summary>
    public bool CancelReconnect()
    {
        Action? notification;
        lock (_gate)
        {
            if (_disposed || !_reconnectPending) return false;
            _lost = true;
            EndReconnect(ReconnectEnding.Cancelled);
            _ = ShutdownAsync();
            notification = SessionLost;
        }
        notification?.Invoke();
        return true;
    }

    /// <summary>When the line dropped, read at the moment the loss is noticed. In flight the server never pauses, and
    /// an unanswered ping proves silence: then it is the last time the server was heard. Otherwise the server just had
    /// nothing to say, and the close that was noticed is the drop itself.</summary>
    private long LineDroppedTick()   // holds _gate
    {
        long now = Environment.TickCount64;
        bool flying = _world.MyShipId is { } me && _world.Ships.TryGetValue(me, out var own) && own.StationId < 0;
        return flying || now - _unansweredSince >= PingAnswerMs ? _lastServerMessageTick : now;
    }

    private void BeginReconnectRound()   // holds _gate
    {
        _ending = null;
        _endingReason = null;
        _nameInUse = _unreachable = false;
        _clockBeforeLoss = _serverClockMs;
        Volatile.Write(ref _reconnectDeadline, LineDroppedTick() + (long)(_reconnectWindowSeconds * 1000));
        _worldHeld = ReconnectForPlayer;
        _reconnectPending = true;
        Interlocked.Increment(ref _reconnectRound);
    }

    private void EndReconnect(ReconnectEnding ending, string? reason = null)   // holds _gate
    {
        _ending ??= ending;
        _endingReason ??= reason;
        _reconnectPending = false;
    }

    private int FirstDialDelayMs =>
        Environment.TickCount64 - Volatile.Read(ref _lastRestoredTick) < UnstableMs ? LongestRetryDelayMs : 0;

    /// <summary>Another try cannot change this answer.</summary>
    private sealed class ReconnectRefusedException(ReconnectEnding ending, string? reason = null) : Exception(reason ?? ending.ToString())
    {
        internal ReconnectEnding Ending => ending;
        internal string? Reason => reason;
    }

    // Server.Dispatch.cs, the logon refusals. Two of them can clear up by themselves while the server still
    // believes in the old connection: the name is in use, and the sign-in ticket is used up. The held seat is
    // looked up before both, so a later try can still get it.
    private void NoteLogonRefusal(LogonAck? ack)
    {
        if (ack is null) return;
        string reason = ack.CharNameOrFailureReason ?? "";
        _nameInUse = reason.StartsWith("character name already in use", StringComparison.Ordinal);
        if (ReconnectForPlayer && !_nameInUse && !reason.Contains("lobby join token", StringComparison.Ordinal))
            throw new ReconnectRefusedException(ReconnectEnding.Refused, reason);
    }

    private static bool Refuses(Exception error)
    {
        for (var e = error; e is not null; e = e.InnerException)
            if (e is SocketException { SocketErrorCode: SocketError.ConnectionRefused or SocketError.HostUnreachable
                or SocketError.NetworkUnreachable or SocketError.HostNotFound }) return true;
        return false;
    }

    /// <summary>The logon was accepted. A held seat answers with the same ship and the greeting of
    /// Server.ReconnectGrace.cs; anything else is an ordinary new logon, and what follows says why.</summary>
    private async Task<ReconnectEnding> ReadWelcomeAsync(ConnectionOwner owner, LogonAck ack, short? heldShip)
    {
        if (heldShip is { } held && ack.ShipID == held
            && ack.CharNameOrFailureReason?.StartsWith("Welcome back ", StringComparison.Ordinal) == true)
            return ReconnectEnding.SameShip;

        // The mission's own answer follows the logon: a refusal (FedSrv.CPP:489-515, 648-661) or the side roster.
        long until = Environment.TickCount64 + AnswerWaitMs;
        while (Environment.TickCount64 < until)
        {
            lock (_gate)
            {
                RequireOwner(owner);
                if (_lastPositionRefusal is { } refusal)
                    throw new ReconnectRefusedException(refusal.Reason switch
                    {
                        DelPositionReqReason.BadPassword => ReconnectEnding.WrongPassword,
                        DelPositionReqReason.ServerPaused or DelPositionReqReason.NoMission => ReconnectEnding.MatchOver,
                        _ => ReconnectEnding.Refused,
                    }, refusal.Reason.ToString());
                if (_world.SideRoster is not null || _world.MyShipId is not null) break;
            }
            await Task.Delay(5, owner.Token).ConfigureAwait(false);
        }

        // Mission cookies start over with the server, so they cannot show a restart. Its clock can: it only runs
        // forward, and every ping is answered with it.
        if (_clockBeforeLoss is { } before)
        {
            lock (_gate) { RequireOwner(owner); _serverClockMs = null; SendPing(); }
            until = Environment.TickCount64 + ClockWaitMs;
            while (Environment.TickCount64 < until)
            {
                lock (_gate)
                {
                    RequireOwner(owner);
                    if (_serverClockMs is { } now)
                    {
                        if (now < before) throw new ReconnectRefusedException(ReconnectEnding.ServerRestarted);
                        break;
                    }
                }
                await Task.Delay(5, owner.Token).ConfigureAwait(false);
            }
        }
        return heldShip is null ? ReconnectEnding.BackInLobby : ReconnectEnding.ShipLost;
    }
}
