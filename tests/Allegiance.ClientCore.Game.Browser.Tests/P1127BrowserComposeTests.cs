using Allegiance.TestInfra;
using Allegiance.ClientCore.MonoGame.Chat;

namespace Allegiance.ClientCore.Browser.Tests;

public sealed class P1127BrowserComposeTests
{
    [Fact]
    public void Consumed_DOM_keys_scroll_history_while_typing_without_repeating_on_updates()
    {
        using var fixture = new P1127ChatFixture();
        fixture.SeedLines();
        Assert.True(fixture.Game.FlightComposeKeys(["Enter"]));
        fixture.Game.FlightComposeKeys([]);
        fixture.Game.FlightChatText("still composing");
        Assert.True(fixture.Game.FlightComposeKeys(["PageUp"]));
        int offset = fixture.Capture().Offset;
        Assert.True(offset > 0);
        fixture.Head.Call("UpdateFlightChat", default(Microsoft.Xna.Framework.Input.KeyboardState));
        fixture.Head.Call("UpdateFlightChat", default(Microsoft.Xna.Framework.Input.KeyboardState));
        Assert.Equal(offset, fixture.Capture().Offset);
        fixture.Game.FlightComposeKeys([]);
        Assert.True(fixture.Game.FlightComposeKeys(["PageDown"]));
        Assert.Equal(0, fixture.Capture().Offset);
        Assert.Equal("still composing", fixture.Capture().Input);
        Assert.Empty(fixture.Transport.Messages);
    }
}
