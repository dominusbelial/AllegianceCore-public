using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Microsoft.JSInterop;

namespace Allegiance.ClientCore.Browser.Pages;

public partial class Menu
{
    private bool _quickPlayActive;
    private QuickPlayFlow? _quickPlay;
    private string QuickPlayHref => BrowserEntry.ReturnTarget(new Uri(Nav.Uri).AbsolutePath, Entry.Server, play: true);
    private void QuickPlayMenu() => Nav.NavigateTo(new Uri(Nav.Uri).AbsolutePath, forceLoad: true);
    private void QuickPlayAlive()
    {
        if (!_quickPlayActive || _disposed) throw new OperationCanceledException("Quick play was cancelled.");
    }

    private async Task QuickPlayAsync()
    {
        if (_onlineBusy || _quickPlayActive) return;
        if (_session is not null) await CloseOnlineAsync();
        _quickPlayActive = true;
        var flow = _quickPlay = new QuickPlayFlow();
        try
        {
            await OpenOnlineAsync();
            QuickPlayAlive();
            if (_onlineError is not null) throw new InvalidOperationException(_onlineError);
            if (_account is null && _browserEnabled) await PlayGuestAsync();
            QuickPlayAlive();
            if (_onlineError is not null) throw new InvalidOperationException(_onlineError);
            if (_account is null && (!_guest || !_browserEnabled)) throw new InvalidOperationException("Guest play is unavailable. Open Menu to sign in.");
            var choice = BrowserQuickPlay.First(Http.BaseAddress!, _servers, _clientVersion, _account is null, Entry.Server)
                ?? throw new InvalidOperationException("No running, open browser game is available.");
            await JoinServerAsync(choice.Server, choice.Mission);
            QuickPlayAlive();
            if (_onlineError is not null || _session is not { } session)
                throw new InvalidOperationException(_onlineError ?? "The game could not be joined.");
            flow.Joined();
            _onlineBusy = true;
            await WaitQuickPlayAsync(session, () => session.World.SideRoster is not null);
            session.SendPositionReq(QuickPlaySteps.ServerPicksSide); // Native NA auto selection; the server owns balance/admission.
            await WaitQuickPlayAsync(session, () =>
            {
                if (session.LastPositionRefusal is { } denied)
                    throw new InvalidOperationException("The server refused side assignment: " + denied.Reason + ".");
                return QuickPlaySteps.Seated(session);
            });
            _game?.ConfigureFlightDirectoryChat(Http, LobbyUri("").ToString(), _account?.Id);
            _game?.AttachOnlineSession(session);
            _onlineState = "Hangar";
            await WaitQuickPlayAsync(session, () => QuickPlaySteps.ShopReady(session, _game?.Hangar.Shop));
            flow.RosterReady();
            while (flow.Current == QuickPlayFlow.Step.Buy)
            {
                QuickPlayAlive();
                try
                {
                    if (!QuickPlaySteps.SendDefaultPurchase(session, _game!.Hangar.Shop!))
                        throw new InvalidOperationException(QuickPlaySteps.NoAffordableShip);
                    await WaitQuickPlayAsync(session, () => QuickPlaySteps.PurchaseAnswer(session) is not null);
                    if (QuickPlaySteps.PurchaseAnswer(session) != true)
                        throw new InvalidOperationException(QuickPlaySteps.PurchaseRefused);
                    flow.Purchased();
                }
                catch (Exception error) when (_quickPlayActive && !_disposed)
                { flow.Refused(RequestError(error)); }
            }
            if (flow.Current == QuickPlayFlow.Step.Launch) await WaitOwnShipArtAsync(session);
            while (flow.Current == QuickPlayFlow.Step.Launch)
            {
                QuickPlayAlive();
                try
                {
                    // Manual U/HTML Launch uses this same no-purchase undock after buying.
                    session.SendPlayerReady(true, session.World.MyShipId!.Value); ++_readySends;
                    await WaitOnlineForStartAsync(session);
                    _game?.BeginFlightWaiting();
                    session.SendDocked();
                    await WaitQuickPlayAsync(session, () => QuickPlaySteps.Airborne(session));
                    flow.Launched();
                    _onlineState = "Flight";
                    await JsRuntime.InvokeVoidAsync("gameFlight.activate");
                }
                catch (Exception error) when (_quickPlayActive && !_disposed)
                { flow.Refused(RequestError(error)); }
            }
            if (flow.Current == QuickPlayFlow.Step.Hangar)
            {
                _onlineState = "Hangar";
                _onlineError = flow.Reason;
                _game?.HangarLaunchFinished(false, flow.Reason);
            }
        }
        catch (OperationCanceledException) when (!_quickPlayActive || _disposed) { }
        catch (Exception error) when (!_disposed)
        {
            flow.Refused(RequestError(error));
            _onlineError = flow.Reason;
            _onlineState = "QuickPlayFailed";
        }
        finally
        {
            _quickPlayActive = false;
            _onlineBusy = false;
            if (!_disposed) StateHasChanged();
        }
    }

    /// <summary>The first thing a newcomer sees is the own ship: fetch its model before the launch, or it is a plain block.
    /// A slow line launches after ten seconds anyway.</summary>
    private async Task WaitOwnShipArtAsync(ConnectionSession session)
    {
        if (_game is not { } game || session.World.MyShipId is not { } id
            || !session.World.Ships.TryGetValue(id, out var own)) return;
        string pack = "hull-" + own.HullId;
        if (game.BattlePackExists?.Invoke(pack) == false) return;
        long until = Environment.TickCount64 + 10_000;
        await WaitQuickPlayAsync(session, () =>
        {
            game.RequestBattlePack?.Invoke(pack);
            return game.BattlePackReady?.Invoke(pack) != false || Environment.TickCount64 > until;
        });
    }

    private async Task WaitQuickPlayAsync(ConnectionSession session, Func<bool> condition)
    {
        await WaitOnlineAsync(session, () =>
        {
            if (!_quickPlayActive || !ReferenceEquals(_session, session))
                throw new OperationCanceledException("Quick play was cancelled.");
            return condition();
        });
    }
}
