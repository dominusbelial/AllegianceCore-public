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
            session.SendPositionReq(-1); // Native NA auto selection; the server owns balance/admission.
            await WaitQuickPlayAsync(session, () =>
            {
                if (session.LastPositionRefusal is { } denied)
                    throw new InvalidOperationException("The server refused side assignment: " + denied.Reason + ".");
                return session.World.MySideId is >= 0 && session.World.MyShipId is not null;
            });
            _game?.ConfigureFlightDirectoryChat(Http, LobbyUri("").ToString(), _account?.Id);
            _game?.AttachOnlineSession(session);
            _onlineState = "Hangar";
            await WaitQuickPlayAsync(session, () => _game?.Hangar.Shop is { AffordabilityKnown: true }
                && session.World.DevelopmentTechsFor(session.World.MySideId!.Value) is not null);
            flow.RosterReady();
            while (flow.Current == QuickPlayFlow.Step.Buy)
            {
                QuickPlayAlive();
                try
                {
                    var shop = _game!.Hangar.Shop!;
                    if (!AutoLaunchLoadout.SelectDefault(shop))
                        throw new InvalidOperationException("No affordable default ship is available at this station.");
                    // Reset immediately before sending: a dock-sync ACK is not a purchase receipt.
                    session.ResetBuyLoadoutAcks();
                    session.SendBuyLoadout(shop.EffectiveHullId, fLaunch: false, parts: shop.ChosenParts);
                    await WaitQuickPlayAsync(session, () => session.BuyLoadoutAcks.Count > 0);
                    if (!session.BuyLoadoutAcks[^1].FBoughtEverything)
                        throw new InvalidOperationException("The server refused the default ship purchase.");
                    flow.Purchased();
                }
                catch (Exception error) when (_quickPlayActive && !_disposed)
                { flow.Refused(RequestError(error)); }
            }
            while (flow.Current == QuickPlayFlow.Step.Launch)
            {
                QuickPlayAlive();
                try
                {
                    // Manual U/HTML Launch uses this same no-purchase undock after buying.
                    session.SendPlayerReady(true, session.World.MyShipId!.Value); ++_readySends;
                    await WaitOnlineForStartAsync(session);
                    _game?.BeginFlight();
                    session.SendDocked();
                    await WaitQuickPlayAsync(session, () => session.World.Ships.TryGetValue(session.World.MyShipId!.Value, out var ship)
                        && ship.StationId < 0 && ship.Latest is not null);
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
