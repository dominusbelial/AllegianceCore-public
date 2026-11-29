// Injected only into scratch proof publishes; never part of the shipped client.
using Microsoft.JSInterop;
namespace Allegiance.ClientCore.Browser.Pages;
public partial class Menu
{
    [JSInvokable]
    public object ReviewGalaxyFallbacks() => _game!.ReviewGalaxyFallbacks();
    [JSInvokable]
    public object ReviewSkyCapture() => new { png = Convert.ToBase64String(_game!.ReviewSkyCapture()), style = _style.ToString() };
}
