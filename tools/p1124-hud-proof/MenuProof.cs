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
    [JSInvokable] public void ReviewC1Enable(bool enabled) => _game!.ReviewC1Enabled = enabled;
}
