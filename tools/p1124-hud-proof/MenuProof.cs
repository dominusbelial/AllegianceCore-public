// Scratch-publish partial only. No capture/measurement API ships in production.
using Microsoft.JSInterop;
namespace Allegiance.ClientCore.Browser.Pages;
public partial class Menu
{
    [JSInvokable] public void ReviewOrderDesktop() => _game!.ReviewOrderDesktop();
    [JSInvokable] public object ReviewHudInfo() => _game!.ReviewHudInfo();
    [JSInvokable] public void ReviewC1Enable(bool enabled) => _game!.ReviewC1Enabled = enabled;
}
