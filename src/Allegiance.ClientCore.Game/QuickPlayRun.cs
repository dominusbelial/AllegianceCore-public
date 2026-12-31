using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>What a quick-play run needs from the client that hosts it. Every member is
/// called on the game thread; the tasks may finish anywhere.</summary>
public interface IQuickPlayHost
{
    long NowMilliseconds { get; }
    string? InstalledVersion { get; }
    bool SignedIn { get; }
    int? DelayMilliseconds(ServerListing server);
    /// <summary>MA-042: this game asks for rules or content that is not installed.</summary>
    bool LacksContent(ServerListing game) => false;
    Task<IReadOnlyList<ServerListing>> FetchServersAsync(CancellationToken cancellation);
    /// <summary>Start the client's normal connect and logon. The result is the server's
    /// refusal of the mission join, or null when admitted.</summary>
    Task<DelPositionReq?> Join(ServerListing server);
    ConnectionSession Session { get; }
    /// <summary>The docked ship's shop, or null while the world is not ready for one.</summary>
    ShopModel? DockedShop();
    /// <summary>Log off, close and replace the session. Completes when nothing is left open.</summary>
    Task LeaveAsync();
}

/// <summary>
/// MA007 — one desktop quick-play attempt: server list, choice, join, side, ship, launch.
/// It feeds the same <see cref="QuickPlayFlow"/> (and so the same limited retries) as the
/// browser and performs the same <see cref="QuickPlaySteps"/>; the desktop has no async page,
/// so <see cref="Update"/> polls once per frame and never blocks.
/// </summary>
public sealed class QuickPlayRun(IQuickPlayHost host)
{
    public enum Outcome { Running, Cancelling, Cancelled, NeedsSignIn, Failed, Hangar, Flight }
    private enum Phase { List, Join, Roster, Seat, Dock, Shop, Purchase, Start, Undock }

    /// <summary>Start in a fighter where the station offers one, not in the first ship of its list.</summary>
    public bool FighterFirst { get; init; }

    private readonly CancellationTokenSource _listCancellation = new();
    private Task<IReadOnlyList<ServerListing>>? _list;
    private Task<DelPositionReq?>? _join;
    private Task? _leaving;
    private Phase _phase;
    private long _deadline;
    private int? _countdown;

    public QuickPlayFlow Flow { get; } = new();
    public Outcome State { get; private set; }
    public ServerListing? Server { get; private set; }
    /// <summary>One sentence about a failure (or why the hangar was the last stop).</summary>
    public string? Reason { get; private set; }
    /// <summary>False while a finished or cancelled attempt is still logging off. A new
    /// connection must wait for it, or the server could still hold the callsign.</summary>
    public bool Settled => _leaving is null;
    public const int Steps = 5;
    public int StepNumber => _phase switch
    {
        Phase.List => 1, Phase.Join => 2, Phase.Roster or Phase.Seat or Phase.Dock => 3,
        Phase.Shop or Phase.Purchase => 4, _ => 5,
    };

    /// <summary>The current step in plain words.</summary>
    public string StepText => State == Outcome.Cancelling ? "Leaving the server..." : _phase switch
    {
        Phase.List => "Looking for a match...",
        Phase.Join => $"Joining {ServerName}...",
        Phase.Roster or Phase.Seat or Phase.Dock => "Waiting for the server to pick your team...",
        Phase.Shop or Phase.Purchase => Flow.BuyAttempts > 1 ? "Buying your ship (second try)..." : "Buying your ship...",
        Phase.Start => _countdown is > 0 and { } seconds ? $"The match starts in {seconds}..." : "Waiting for the match to start...",
        _ => Flow.LaunchAttempts > 1 ? "Launching (second try)..." : "Launching...",
    };

    private string ServerName => string.IsNullOrWhiteSpace(Server?.Name) ? "the server" : Server.Name.Trim();

    public void Update()
    {
        if (_leaving is not null)
        {
            if (!_leaving.IsCompleted) return;
            if (_leaving.Exception is { } error) Console.WriteLine($"[quickplay] leaving: {error.GetBaseException().Message}");
            _leaving = null;
            if (State == Outcome.Cancelling) State = Outcome.Cancelled;
        }
        // Several steps can finish in one frame; each pass either advances or waits.
        while (State == Outcome.Running && Step()) { }
    }

    /// <summary>Stop at any step. A connection is logged off and closed before the run ends.</summary>
    public void Cancel()
    {
        if (State != Outcome.Running) return;
        State = Outcome.Cancelling;
        _listCancellation.Cancel();
        if (_join is null) State = Outcome.Cancelled;
        else _leaving = host.LeaveAsync();
    }

    private bool Step()
    {
        if (_phase == Phase.List) return StepList();
        if (_phase == Phase.Join) return StepJoin();
        var session = host.Session;
        lock (session.Gate)
        {
            if (session.World.OwnMissionDeparture is { } departure)
                return Stop(QuickPlayText.Departed(departure.Reason, departure.Message));
            if (session.Lost || session.IsDisposed) return Stop(session.LossReason ?? QuickPlayText.Lost);
            return StepSession(session);
        }
    }

    private bool StepList()
    {
        if (_list is null)
        {
            _list = host.FetchServersAsync(_listCancellation.Token);
            Arm(QuickPlaySteps.AnswerMilliseconds);
        }
        if (!_list.IsCompleted)
        {
            if (!Expired) return false;
            _listCancellation.Cancel();
            return Stop(QuickPlayText.Directory(new TimeoutException()));
        }
        IReadOnlyList<ServerListing> listed;
        try { listed = _list.GetAwaiter().GetResult(); }
        catch (Exception error)
        {
            Console.WriteLine($"[quickplay] server list: {error.Message}");
            return Stop(QuickPlayText.Directory(error));
        }
        var (server, why) = QuickPlayChoice.Choose(listed, host.InstalledVersion, host.SignedIn, host.DelayMilliseconds, host.LacksContent);
        if (server is null)
        {
            if (why == QuickPlayChoice.Reject.NeedsSignIn)
            {
                Reason = QuickPlayText.SignIn;
                State = Outcome.NeedsSignIn;
                return false;
            }
            return Stop(QuickPlayText.NothingToJoin(why));
        }
        Server = server;
        Enter(Phase.Join, 0);   // the session owns the join's own deadline
        return true;
    }

    private bool StepJoin()
    {
        _join ??= host.Join(Server!);
        if (!_join.IsCompleted) return false;
        DelPositionReq? refusal;
        try { refusal = _join.GetAwaiter().GetResult(); }
        catch (Exception error)
        {
            Console.WriteLine($"[quickplay] join: {error.Message}");
            return Stop(QuickPlayText.Join(error, ServerName));
        }
        if (refusal is { } refused) return Stop(QuickPlayText.Refused(refused.Reason));
        if (host.Session.World.JoinError is { } unusable) return Stop(unusable);
        Flow.Joined();
        Enter(Phase.Roster);
        return true;
    }

    private bool StepSession(ConnectionSession session)
    {
        switch (_phase)
        {
            case Phase.Roster:
                if (QuickPlaySteps.Seated(session)) { Enter(Phase.Dock); return true; }
                if (session.World.SideRoster is null) return WaitOrRefuse(QuickPlayText.NoAnswer);
                // Native's NA side request: the server owns balance and admission.
                session.SendPositionReq(QuickPlaySteps.ServerPicksSide);
                Enter(Phase.Seat);
                return true;
            case Phase.Seat:
                if (session.LastPositionRefusal is { } refused) return Stop(QuickPlayText.Refused(refused.Reason));
                if (!QuickPlaySteps.Seated(session)) return WaitOrRefuse(QuickPlayText.NoAnswer);
                Enter(Phase.Dock);
                return true;
            case Phase.Dock:
                if (!session.World.Ships.ContainsKey(session.World.MyShipId!.Value)) return WaitOrRefuse(QuickPlayText.NoAnswer);
                // From here a failure leaves a seated, docked player: the hangar is a real place to land.
                Flow.RosterReady();
                Enter(Phase.Shop);
                return true;
            case Phase.Shop:
                if (host.DockedShop() is not { } shop || !QuickPlaySteps.ShopReady(session, shop))
                    return WaitOrRefuse(QuickPlayText.NoAnswer);
                if (!QuickPlaySteps.SendDefaultPurchase(session, shop, FighterFirst)) return Refuse(QuickPlaySteps.NoAffordableShip);
                Enter(Phase.Purchase);
                return true;
            case Phase.Purchase:
                if (QuickPlaySteps.PurchaseAnswer(session) is not { } bought) return WaitOrRefuse(QuickPlayText.NoAnswer);
                if (!bought) return Refuse(QuickPlaySteps.PurchaseRefused);
                Flow.Purchased();
                BeginLaunch(session);
                return true;
            case Phase.Start:
                if (QuickPlaySteps.MissionStarted(session))
                {
                    // A DOCKED before STAGE_STARTED is ignored (FedSrv/FedSrv.CPP:7031-7034).
                    session.SendDocked();
                    Enter(Phase.Undock);
                    return true;
                }
                if (session.World.CountdownRemainingSeconds() is var seconds && seconds != _countdown)
                {
                    _countdown = seconds;
                    Arm(QuickPlaySteps.StartMilliseconds);
                }
                return WaitOrRefuse(QuickPlayText.StartTimeout);
            default:
                if (!QuickPlaySteps.Airborne(session)) return WaitOrRefuse(QuickPlayText.NoAnswer);
                Flow.Launched();
                State = Outcome.Flight;
                return false;
        }
    }

    private void BeginLaunch(ConnectionSession session)
    {
        session.SendPlayerReady(true, session.World.MyShipId!.Value);
        _countdown = session.World.CountdownRemainingSeconds();
        Enter(Phase.Start, QuickPlaySteps.StartMilliseconds);
    }

    private bool WaitOrRefuse(string reason) => Expired && Refuse(reason);

    /// <summary>The flow decides: one more try, the hangar, or a failed attempt.</summary>
    private bool Refuse(string reason)
    {
        Flow.Refused(reason);
        Console.WriteLine($"[quickplay] {_phase}: {reason} -> {Flow.Current}");
        switch (Flow.Current)
        {
            case QuickPlayFlow.Step.Buy: Enter(Phase.Shop); return true;
            case QuickPlayFlow.Step.Launch: BeginLaunch(host.Session); return true;
            case QuickPlayFlow.Step.Hangar:
                Reason = Flow.Reason;
                State = Outcome.Hangar;
                return false;
            default: return Stop(reason);
        }
    }

    /// <summary>End the attempt with one sentence and leave nothing connected.</summary>
    private bool Stop(string reason)
    {
        Flow.Disconnected(reason);
        Reason = reason;
        State = Outcome.Failed;
        Console.WriteLine($"[quickplay] failed at {_phase}: {reason}");
        if (_join is not null) _leaving = host.LeaveAsync();
        return false;
    }

    private bool Expired => host.NowMilliseconds >= _deadline;
    private void Arm(int milliseconds) => _deadline = host.NowMilliseconds + milliseconds;
    private void Enter(Phase phase, int milliseconds = QuickPlaySteps.AnswerMilliseconds) { _phase = phase; Arm(milliseconds); }
}
