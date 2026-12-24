using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Microsoft.JSInterop;

namespace Allegiance.ClientCore.Browser.Pages;

/// <summary>MA-018 — the reconnect message on the page, in the same words as the desktop.</summary>
public partial class Menu
{
    private const int ReconnectDoneMilliseconds = 4000;
    private ReconnectNotice? _reconnectNotice;
    private int _reconnectSeen;
    private bool _reconnectWaiting;
    private long _reconnectHideAt;

    private void ResetReconnect(ConnectionSession? session)
    {
        _reconnectNotice = null; _reconnectWaiting = false;
        _reconnectSeen = session?.ReconnectRound ?? 0;
    }

    private void RefreshReconnect(ConnectionSession session)
    {
        if (session.ReconnectRound != _reconnectSeen)
        {
            _reconnectSeen = session.ReconnectRound;
            if (_onlineState is not ("Sides" or "Hangar" or "Flight")) return;
            _reconnectWaiting = true;
            _ = JsRuntime.InvokeVoidAsync("gameFlight.release");   // the pointer must be free for the button
        }
        if (_reconnectWaiting)
        {
            if (session.ReconnectPending) { _reconnectNotice = ReconnectNotice.Waiting(session.ReconnectSecondsLeft); return; }
            _reconnectWaiting = false;
            if (session.Ending is not { } ending) { _reconnectNotice = null; return; }
            _reconnectNotice = ReconnectNotice.Ended(ending, session.EndingReason);
            _reconnectHideAt = Environment.TickCount64 + ReconnectDoneMilliseconds;
            if (ending == ReconnectEnding.ShipLost)
            {
                _game?.AttachOnlineSession(null);
                _onlineState = "Sides";
            }
            else if (!session.Lost && _onlineState == "Flight") _ = JsRuntime.InvokeVoidAsync("gameFlight.activate");
        }
        else if (session is { Lost: true, Ending: ReconnectEnding.NotOffered } && _onlineState is "Sides" or "Hangar" or "Flight")
        {
            if (_reconnectNotice?.Failed == true) return;
            _reconnectNotice = ReconnectNotice.Ended(ReconnectEnding.NotOffered);
            _ = JsRuntime.InvokeVoidAsync("gameFlight.release");
        }
        else if (_reconnectNotice is { Actions.Count: 0 } && Environment.TickCount64 >= _reconnectHideAt) _reconnectNotice = null;
    }

    private async Task ReconnectActionAsync(ReconnectAction action)
    {
        if (_session is not { } session) { _reconnectNotice = null; return; }
        if (action == ReconnectAction.Continue) { _reconnectNotice = null; return; }
        if (action == ReconnectAction.Cancel && !session.CancelReconnect()) return;   // it has just ended by itself
        bool again = action == ReconnectAction.JoinAgain, password = session.Ending == ReconnectEnding.WrongPassword;
        _reconnectNotice = null; _reconnectWaiting = false;
        ++_onlineGeneration;
        _game?.AttachOnlineSession(null);
        _session = null;
        _onlineState = "Servers"; _onlineError = null;
        await StopSectorStreamingAsync();
        await session.LeaveAsync();
        await session.DisposeAsync();
        if (password) { _joinPassword = ""; _onlineError = "Type the new game password, then join again."; }
        else if (again) await RetryStagingAsync();
        StateHasChanged();
    }
}
