using Allegiance.TestInfra;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>CB1 — one face per command-bar button, and the clicks that go with it. The same
/// file is compiled against the desktop and the browser head.</summary>
[Collection("P1125")]
public sealed class CB1CommandBarTests
{
    private static readonly CommandBarButton[] Buttons =
    [
        .. Enumerable.Range(0, 4).Select(c => new CommandBarButton(CommandBarPart.Recipient, c)),
        new(CommandBarPart.Wing, 0),
        .. Enumerable.Range(0, 9).Select(c => new CommandBarButton(CommandBarPart.Verb, c)),
    ];

    // The authored geometry written out (dialog.mdl:41-48,79-87), not read back from the layout.
    private static Rectangle Area(CommandBarButton b)
    {
        int[] recipients = [0, 53, 106, 159, 212], verbs = [0, 32, 62, 92, 122, 152, 182, 212, 242, 268];
        return b.Part switch
        {
            CommandBarPart.Recipient => new(4 + recipients[b.Column], 8, recipients[b.Column + 1] - recipients[b.Column], 21),
            CommandBarPart.Verb => new(2 + verbs[b.Column], 38, verbs[b.Column + 1] - verbs[b.Column], 30),
            _ => new(216, 8, 54, 21),
        };
    }

    // engine/button.cpp:244-300 for a ButtonNormal sheet.
    [Theory]
    [InlineData(true, false, false, false, 0)]   // normal
    [InlineData(true, false, true, false, 2)]    // mouse over
    [InlineData(true, true, true, false, 1)]     // pressed
    [InlineData(true, false, false, true, 1)]    // selected
    [InlineData(true, false, true, true, 2)]     // selected, mouse over
    [InlineData(true, true, true, true, 0)]      // selected, pressed
    [InlineData(false, false, false, false, 3)]  // disabled
    [InlineData(false, false, true, false, 3)]
    [InlineData(false, true, true, false, 3)]
    public void Each_state_has_its_native_row(bool enabled, bool down, bool inside, bool selected, int row)
        => Assert.Equal(row, CommandBarButtons.Face(enabled, down, inside, selected));

    [Fact]
    public void Every_source_is_one_row_of_its_sheet_and_the_size_of_its_button()
    {
        for (int face = 0; face < 4; face++)
        {
            for (int c = 0; c < 4; c++)
            {
                var area = Area(new(CommandBarPart.Recipient, c));
                Assert.Equal(new Rectangle(area.X - 4, 21 * face, area.Width, 21), CommandBarButtons.RecipientSource(c, face));
            }
            for (int c = 0; c < 9; c++)
            {
                var area = Area(new(CommandBarPart.Verb, c));
                Assert.Equal(new Rectangle(area.X - 2, 30 * face, area.Width, 30), CommandBarButtons.VerbSource(c, face));
            }
        }
        Assert.Equal(new Rectangle(0, 0, 54, 21), CommandBarButtons.WingSource(CommandBarButtons.WingUp));
        Assert.Equal(new Rectangle(0, 21, 54, 21), CommandBarButtons.WingSource(CommandBarButtons.WingInside));
    }

    [Fact]
    public void Every_point_of_the_panel_belongs_to_the_button_drawn_there()
    {
        for (int y = -2; y < 95; y++)
            for (int x = -2; x < 277; x++)
            {
                var drawn = Buttons.Where(b => Area(b).Contains(x, y)).ToArray();
                Assert.True(drawn.Length <= 1, $"{x},{y}: two buttons");
                Assert.Equal(drawn.SingleOrDefault(), CommandBarLayout.HitTest(x, y));
                Assert.Equal(x >= 0 && x < 274 && y >= 0 && y < 92, CommandBarLayout.InPanel(x, y));
            }
    }

    // Igc/shipIGC.h:1559-1602; ids Igc/igc.h:902-910.
    [Theory]
    [InlineData(Ship.PilotTypeMiner, new short[] { OrderChange.CidGoto, OrderChange.CidJoin, OrderChange.CidMine })]
    [InlineData(Ship.PilotTypeWingman, new short[] { OrderChange.CidGoto, OrderChange.CidAttack, OrderChange.CidPickup, OrderChange.CidRepair })]
    [InlineData(Ship.PilotTypeLayer, new short[] { OrderChange.CidGoto, OrderChange.CidJoin, OrderChange.CidBuild })]
    [InlineData(Ship.PilotTypeBuilder, new short[] { OrderChange.CidGoto, OrderChange.CidJoin, OrderChange.CidBuild })]
    [InlineData(Ship.PilotTypeCarrier, new short[] { OrderChange.CidGoto, OrderChange.CidJoin })]
    public void Drones_accept_their_native_verbs(byte pilot, short[] legal)
    {
        int bits = CommandBarButtons.LegalVerbs(pilot);
        for (int c = 0; c < 9; c++)
        {
            short id = CommandBarLayout.VerbCommandId(c);
            Assert.Equal(legal.Contains(id), (bits & 1 << id) != 0);
        }
    }

    [Fact]
    public void A_player_accepts_every_verb_but_mine_and_build()
    {
        int bits = CommandBarButtons.LegalVerbs(PlayerInfo.PilotTypePlayer);
        for (int c = 0; c < 9; c++)
        {
            short id = CommandBarLayout.VerbCommandId(c);
            Assert.Equal(id is not (OrderChange.CidMine or OrderChange.CidBuild), (bits & 1 << id) != 0);
        }
    }

    private sealed class Bar : IDisposable
    {
        public readonly P1131CommandViewFixture View;
        private readonly Func<MouseState, bool, int, int, float, bool> _handle;
        public Bar(string style, int width)
        {
            View = new(style, width);
            View.Key("ViewCommand");
            _handle = View.Head.Bind<Func<MouseState, bool, int, int, float, bool>>("HandleCommandBarMouseAt");
        }
        public object? Get(string name) => View.Head.Get(name);
        public bool Mouse(Point at, bool left)
        {
            int x = (int)CommandBarLayout.Left(View.Width, 1) + at.X, y = (int)CommandBarLayout.Top(View.Height, 1) + at.Y;
            bool taken = _handle(new(x, y, 0, left ? ButtonState.Pressed : ButtonState.Released, default, default, default, default),
                left, View.Width, View.Height, 1f);
            View.Head.Set("_ptrLeftWasDown", left);
            return taken;
        }
        public void Click(CommandBarButton b) { var p = Area(b).Center; Mouse(p, true); Mouse(p, false); }
        public void Dispose() => View.Dispose();
    }

    [Theory]
    [InlineData("Classic", 800)][InlineData("Classic", 1920)][InlineData("Modern", 800)][InlineData("Modern", 1920)]
    public void A_verb_acts_when_let_go_and_not_when_dragged_off(string style, int width)
    {
        using var bar = new Bar(style, width);
        var attack = Area(new(CommandBarPart.Verb, 0)).Center;
        object? before = bar.Get("_commandVerb");
        Assert.True(bar.Mouse(attack, true));
        Assert.Equal(before, bar.Get("_commandVerb"));
        Assert.True(bar.Mouse(new(attack.X, 80), true));
        Assert.True(bar.Mouse(new(attack.X, 80), false));
        Assert.Equal(before, bar.Get("_commandVerb"));

        bar.Click(new(CommandBarPart.Verb, 0));
        Assert.Equal(OrderChange.CidAttack, bar.Get("_commandVerb"));
    }

    [Fact]
    public void A_disabled_verb_takes_the_click_and_does_nothing()
    {
        using var bar = new Bar("Classic", 800);
        object? before = bar.Get("_commandVerb");
        var build = Area(new(CommandBarPart.Verb, 8)).Center;   // the player's own ship cannot build
        Assert.True(bar.Mouse(build, true));
        Assert.True(bar.Mouse(build, false));
        Assert.Equal(before, bar.Get("_commandVerb"));
    }

    [Fact]
    public void The_selected_recipient_moves_with_a_click_and_stays_when_a_wing_is_chosen()
    {
        using var bar = new Bar("Modern", 1920);
        Assert.Equal(0, bar.Get("_commandRecipientTab"));
        for (int c = 3; c >= 0; c--)
        {
            bar.Click(new(CommandBarPart.Recipient, c));
            Assert.Equal(c, bar.Get("_commandRecipientTab"));
        }
        bar.Click(new(CommandBarPart.Recipient, 2));
        int wing = (int)bar.Get("_commandWing")!;
        bar.Click(new(CommandBarPart.Wing, 0));
        Assert.Equal((wing + 1) % 9, bar.Get("_commandWing"));
        Assert.Equal(2, bar.Get("_commandRecipientTab"));
    }

    [Fact]
    public void Empty_panel_keeps_the_click_and_the_map_beside_it_gets_it()
    {
        using var bar = new Bar("Classic", 1920);
        Assert.True(bar.Mouse(new(100, 33), true));     // between the two rows
        bar.Mouse(new(100, 33), false);
        Assert.False(bar.Mouse(new(-1, 33), true));
        bar.Mouse(new(-1, 33), false);
        Assert.False(bar.Mouse(new(274, 33), true));
    }
}
