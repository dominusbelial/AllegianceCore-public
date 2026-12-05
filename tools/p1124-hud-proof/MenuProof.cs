// Scratch-publish partial only. No capture/measurement API ships in production.
using Microsoft.JSInterop;
namespace Allegiance.ClientCore.Browser.Pages;
public partial class Menu
{
    [JSInvokable] public void ReviewOrderDesktop() => _game!.ReviewOrderDesktop();
    [JSInvokable] public object ReviewHudInfo() => _game!.ReviewHudInfo();
#if P1125_PROOF
    [JSInvokable] public void ReviewC2ResetCost() => _game!.ReviewC2ResetCost();
    [JSInvokable] public object ReviewC2Fit() => _game!.ReviewC2Fit();
    [JSInvokable] public object ReviewC2Info() => _game!.ReviewC2Info();
    [JSInvokable] public void ReviewC2Target(string kind, short id, string scenario) => _game!.ReviewC2Target(kind, id, scenario);
    [JSInvokable] public void ReviewC2Preview(bool enabled) => _game!.ReviewPreviewEnabled = enabled;
#endif
#if P1126_PROOF
    [JSInvokable] public void ReviewRadarRendezvous(float[] goal) => _game!.ReviewRadarRendezvous(goal);
    [JSInvokable] public object ReviewRadarInfo() => _game!.ReviewRadarInfo();
    [JSInvokable] public void ReviewRadarResetCost() => _game!.ReviewRadarResetCost();
    [JSInvokable] public void ReviewRadarConfigure(bool enabled,string mode,short station,float[] eye,float[] center)
        => _game!.ReviewRadarConfigure(enabled,mode,station,eye,center);
#endif
#if P1130_PROOF
    [JSInvokable] public void ReviewCommandView(string action,float[] focus) => _game!.ReviewCommandView(action,focus);
    [JSInvokable] public object ReviewCommandsInfo() => _game!.ReviewCommandsInfo();
    [JSInvokable] public void ReviewCommandsEnable(bool enabled) => _game!.ReviewCommandsEnabled=enabled;
    [JSInvokable] public void ReviewCommandsResetCost() => _game!.ReviewCommandsResetCost();
    [JSInvokable] public void ReviewCommandsSend(short recipient,short station) => _game!.ReviewCommandsSend(recipient,station);
    [JSInvokable] public void ReviewCommandsSelect(short id) => _game!.ReviewCommandsSelect(id);
    [JSInvokable] public void ReviewCommandsMapSector(short sector) => _game!.ReviewCommandsMapSector(sector);
    [JSInvokable] public void ReviewCommandsRipcord(short sector) => _game!.ReviewCommandsRipcord(sector);
#endif
#if P1129_PROOF
    [JSInvokable] public object ReviewC4Info() => _game!.ReviewC4Info();
    [JSInvokable] public void ReviewC4Enable(bool enabled) => _game!.ReviewC4Enabled=enabled;
    [JSInvokable] public void ReviewC4ResetCost() => _game!.ReviewC4ResetCost();
#endif
#if P1127_PROOF
    [JSInvokable] public object ReviewChatInfo() => _game!.ReviewChatInfo();
    [JSInvokable] public void ReviewChatSettings(bool history,bool filterAll) => _game!.ReviewChatSettings(history,filterAll);
    [JSInvokable] public void ReviewChatEnable(bool enabled) => _game!.ReviewChatEnabled=enabled;
    [JSInvokable] public void ReviewChatResetCost() => _game!.ReviewChatResetCost();
#endif
    [JSInvokable] public void ReviewC1Enable(bool enabled) => _game!.ReviewC1Enabled = enabled;
}
