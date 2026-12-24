using Allegiance.TestInfra;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>CB2 — the bar with the mouse on it, driven through the head's own mouse and key
/// readers. The same file is compiled against the desktop and the browser head.</summary>
internal sealed class CB2Bar : IDisposable
{
    private delegate void StepKeys(ref KeyboardState keys);
    public sealed class Sink : IUiSoundSink
    {
        public readonly List<string> Calls = [];
        public void PlayMouseOver() => Calls.Add("over");
        public void PlayMapClick() => Calls.Add("click");
        public void PlayError() => Calls.Add("?");
        public void PlayPositiveClick() => Calls.Add("?");
        public void PlayMountPart() => Calls.Add("?");
        public void PlayVoice(string assetStem) => Calls.Add("?");
        public void PlayPersonalJump() => Calls.Add("?");
    }

    public readonly P1131CommandViewFixture View;
    public readonly Sink Sounds = new();
    private readonly Func<MouseState, bool, int, int, float, bool> _handle;
    private readonly Action<MouseState, float> _menuMouse;
    private readonly Func<MouseState> _read;
    private readonly StepKeys _menuKeys;
    private readonly bool _browser = typeof(Game1).GetField("_mouseButtons", P1124HudInfoFixture.Hidden) is not null;

    public CB2Bar(string style = "Classic", int width = 800)
    {
        View = new(style, width);
        View.Key("ViewCommand");
        var head = View.Head;
        head.Set("_uiSoundOverride", Sounds);
        if (!_browser) head.Set("_proofEnabled", true);
        _handle = head.Bind<Func<MouseState, bool, int, int, float, bool>>("HandleCommandBarMouseAt");
        _menuMouse = head.Bind<Action<MouseState, float>>("StepWingMenuMouse");
        _read = head.Bind<Func<MouseState>>("ReadCommandMouse");
        _menuKeys = head.Bind<StepKeys>("StepWingMenuKeys");
    }

    public CommandBarWingMenu Menu => (CommandBarWingMenu)View.Head.Call("get_WingMenu")!;
    public string Word => ((CommandBarHover)View.Head.Call("get_CommandBarHover")!).Text;
    public int Wing => (int)View.Head.Get("_commandWing")!;

    /// <summary>One frame in the order both heads use: the menu first, then the bar with what the
    /// menu leaves. Returns the mouse the rest of the client sees; <paramref name="buttons"/> has
    /// 1 for left, 2 for right.</summary>
    public MouseState Frame(Point at, int buttons = 0, float progress = 1f)
    {
        ButtonState Of(int bit) => (buttons & bit) != 0 ? ButtonState.Pressed : ButtonState.Released;
        var raw = new MouseState(at.X, at.Y, 0, Of(1), default, Of(2), default, default);
        var head = View.Head;
        if (_browser) { head.Set("_mouseButtons", buttons); head.Set("_flightPointerX", at.X); head.Set("_flightPointerY", at.Y); }
        else head.Set("_proofMouse", (MouseState?)raw);
        _menuMouse(raw, progress);
        var seen = _read();
        bool left = seen.LeftButton == ButtonState.Pressed;
        _handle(seen, left, View.Width, View.Height, progress);
        head.Set("_ptrLeftWasDown", left);
        return _read();
    }

    /// <summary>One frame of the keyboard; what the rest of the client may see of it.</summary>
    public KeyboardState Keyboard(params Keys[] keys)
    {
        if (_browser)
        {
            string[] codes = [.. keys.Select(k => k switch { Keys.Up => "ArrowUp", Keys.Down => "ArrowDown",
                Keys.Left => "ArrowLeft", Keys.Right => "ArrowRight", Keys.W => "KeyW", _ => k.ToString() })];
            bool eaten = ((Func<string[], bool>)Delegate.CreateDelegate(typeof(Func<string[], bool>), View.Head.Game, "FlightComposeKeys"))(codes);
            return eaten ? default : new(keys);
        }
        var state = new KeyboardState(keys);
        _menuKeys(ref state);
        return state;
    }

    public Point At(int x, int y) => new((int)CommandBarLayout.Left(View.Width, 1) + x, (int)CommandBarLayout.Top(View.Height, 1) + y);
    // dialog.mdl:41-48,79-87
    public Point Verb(int column) => At(2 + 30 * column + 15, 50);
    public Point Recipient(int column) => At(4 + 53 * column + 26, 18);
    public Point WingButton => At(243, 18);
    public Point Row(int row) => new(Menu.X + 20, Menu.Y + 1 + 14 * row + 7);
    public void OpenMenu() { Frame(WingButton); Frame(WingButton, 1); Frame(WingButton); Sounds.Calls.Clear(); }
    public string Heard() { string heard = string.Join(' ', Sounds.Calls); Sounds.Calls.Clear(); return heard; }
    public void Dispose() => View.Dispose();
}

[Collection("P1125")]
public sealed class CB2CommandBarTests
{
    private static readonly Point Map = new(5, 200);

    // ---- the pill ----

    [Theory]
    [InlineData("Classic", 800)][InlineData("Classic", 1920)][InlineData("Modern", 800)][InlineData("Modern", 1920)]
    public void The_pill_names_the_order_under_the_mouse_grey_or_not(string style, int width)
    {
        using var bar = new CB2Bar(style, width);
        // dialog.mdl:55-66. The player's own ship cannot mine or build: those two are grey.
        string[] names = ["Attack", "Capture", "Defend", "Pickup", "Goto", "Repair", "Join", "Mine", "Build"];
        for (int c = 0; c < names.Length; c++) { bar.Frame(bar.Verb(c)); Assert.Equal(names[c], bar.Word); }
        bar.Frame(Map); Assert.Equal("", bar.Word);
        for (int c = 0; c < 4; c++) { bar.Frame(bar.Recipient(c)); Assert.Equal("", bar.Word); }
        bar.Frame(bar.WingButton); Assert.Equal("", bar.Word);
        bar.Frame(bar.At(100, 33)); Assert.Equal("", bar.Word);     // between the two rows
        bar.Frame(bar.Verb(2)); Assert.Equal("Defend", bar.Word);
        bar.Frame(bar.Verb(2), progress: .5f); Assert.Equal("", bar.Word);   // the bar slides away
    }

    [Fact]
    public void The_pill_follows_a_held_verb_and_keeps_the_word_when_it_is_let_go_beside_the_bar()
    {
        using var bar = new CB2Bar();
        bar.Frame(bar.Verb(0)); bar.Frame(bar.Verb(0), 1);
        var above = bar.At(2 + 30 * 3 + 15, -40);
        bar.Frame(above, 1); Assert.Equal("Pickup", bar.Word);      // effect/efpane.cpp:861-880
        bar.Frame(above); Assert.Equal("Pickup", bar.Word);         // engine/pane.cpp:699-714
        bar.Frame(Map); Assert.Equal("Pickup", bar.Word);
        bar.Frame(bar.Verb(6)); Assert.Equal("Join", bar.Word);
        bar.Frame(Map); Assert.Equal("", bar.Word);
    }

    [Fact]
    public void Between_two_columns_the_word_stays_as_native_leaves_it()
    {
        var hover = new CommandBarHover();
        hover.Step(10, true, false); Assert.Equal("Attack", hover.Text);
        hover.Step(32, true, false); Assert.Equal("Attack", hover.Text);
        hover.Step(33, true, false); Assert.Equal("Capture", hover.Text);
        hover.Step(33, false, false); Assert.Equal("", hover.Text);
    }

    // ---- the sounds ----

    [Fact]
    public void Each_button_sounds_once_when_the_mouse_enters_it_and_a_grey_one_never()
    {
        using var bar = new CB2Bar();
        foreach (var at in new[] { bar.Verb(0), bar.Verb(1), bar.Recipient(0), bar.Recipient(3), bar.WingButton })
        {
            bar.Frame(at); Assert.Equal("over", bar.Heard());
            bar.Frame(at + new Point(1, 1)); Assert.Equal("", bar.Heard());
        }
        foreach (int grey in new[] { 7, 8 }) { bar.Frame(bar.Verb(grey)); Assert.Equal("", bar.Heard()); }
        bar.Frame(Map); Assert.Equal("", bar.Heard());
        bar.Frame(bar.Verb(0)); Assert.Equal("over", bar.Heard());
    }

    [Fact]
    public void A_verb_that_becomes_usable_under_the_mouse_sounds()
    {
        using var bar = new CB2Bar();
        bar.Frame(bar.Verb(8)); Assert.Equal("", bar.Heard());
        bar.View.Head.Set("_commandee", new Game1.AutopilotTarget(Game1.TargetKind.Ship, 130, "Builder"));
        bool builds = ((int)bar.View.Head.Call("LegalCommandVerbs")! & 1 << OrderChange.CidBuild) != 0;
        Assert.True(builds);
        bar.Frame(bar.Verb(8)); Assert.Equal("over", bar.Heard());
        bar.Frame(bar.Verb(8)); Assert.Equal("", bar.Heard());
    }

    [Fact]
    public void A_click_sounds_when_it_acts_and_only_then()
    {
        using var bar = new CB2Bar();
        foreach (var at in new[] { bar.Verb(0), bar.Recipient(2) })
        {
            bar.Frame(at); bar.Heard();
            bar.Frame(at, 1); Assert.Equal("", bar.Heard());
            bar.Frame(at, 1); bar.Frame(at); Assert.Equal("click", bar.Heard());
        }
        // Slide off, back and off again: silent all the way, and nothing happens.
        bar.Frame(bar.Verb(1)); bar.Heard();
        bar.Frame(bar.Verb(1), 1); bar.Frame(bar.Verb(3), 1); bar.Frame(bar.Verb(1), 1); bar.Frame(Map, 1); bar.Frame(Map);
        Assert.Equal("", bar.Heard());
        // Let go on another button, that one is entered.
        bar.Frame(bar.Verb(1)); bar.Heard(); bar.Frame(bar.Verb(1), 1); bar.Frame(bar.Verb(3), 1); Assert.Equal("", bar.Heard());
        bar.Frame(bar.Verb(3)); bar.Frame(bar.Verb(3)); Assert.Equal("over", bar.Heard());
        // Grey.
        bar.Frame(bar.Verb(7)); bar.Frame(bar.Verb(7), 1); bar.Frame(bar.Verb(7)); Assert.Equal("", bar.Heard());
    }

    [Fact]
    public void A_selection_dragged_over_the_bar_wakes_nothing()
    {
        using var bar = new CB2Bar();
        bar.View.Head.Set("_ptrLeftDown", true);
        bar.View.Head.Set("_ptrLeftWasDown", true);
        bar.Frame(bar.Verb(0), 1);
        Assert.Equal("", bar.Heard());
        Assert.Equal("", bar.Word);
    }

    // ---- the wing menu ----

    [Theory]
    [InlineData("Classic", 800)][InlineData("Classic", 1920)][InlineData("Modern", 800)][InlineData("Modern", 1920)]
    public void The_wing_button_opens_natives_menu_at_the_mouse_and_on_the_screen(string style, int width)
    {
        using var bar = new CB2Bar(style, width);
        int wing = bar.Wing;
        bar.Frame(bar.WingButton); Assert.False(bar.Menu.IsOpen); bar.Heard();
        bar.Frame(bar.WingButton, 1);
        Assert.True(bar.Menu.IsOpen);                                // on the press
        Assert.Equal("", bar.Heard());                               // which is silent
        // Igc/common.cpp:23-35, in order.
        Assert.Equal(["command", "attack", "defend", "escort", "search", "alpha", "bravo", "charlie", "delta", "echo"], CommandBarLayout.WingNames);
        Assert.Equal((78, 143), (CommandBarWingMenu.Width, CommandBarWingMenu.Height));
        Assert.Equal((bar.WingButton.X, bar.WingButton.Y - 143), (bar.Menu.X, bar.Menu.Y));   // no room below
        Assert.True(bar.Menu.X + 78 <= bar.View.Width && bar.Menu.Y >= 0);
        Assert.Equal(0, bar.Menu.Selected);
        bar.Frame(bar.WingButton); bar.Frame(bar.WingButton);
        Assert.True(bar.Menu.IsOpen);                                // letting go chooses nothing
        Assert.Equal(wing, bar.Wing);
    }

    [Theory]
    [InlineData(10, 10, 10, 10)]         // room below and to the right
    [InlineData(790, 10, 712, 10)]       // past the right edge
    [InlineData(10, 470, 10, 327)]       // past the bottom
    public void The_menu_stays_on_the_screen(int x, int y, int left, int top)
    {
        var menu = new CommandBarWingMenu();
        menu.Open(new(x, y, 0, default, default, default, default, default), 800, 480);
        Assert.Equal((left, top), (menu.X, menu.Y));
        menu.Open(new(x, 100, 0, default, default, default, default, default), 800, 120);
        Assert.Equal(0, menu.Y);
    }

    [Fact]
    public void A_row_is_marked_by_the_mouse_and_chosen_by_letting_go_on_it()
    {
        using var bar = new CB2Bar();
        bar.OpenMenu();
        for (int row = 0; row < 10; row++) { bar.Frame(bar.Row(row)); Assert.Equal(row, bar.Menu.Selected); }
        bar.Frame(bar.Row(6)); bar.Frame(bar.Row(6), 1);
        Assert.True(bar.Menu.IsOpen); Assert.Equal("", bar.Heard());
        bar.Frame(bar.Row(6));
        Assert.False(bar.Menu.IsOpen);
        Assert.Equal((6, 10), (bar.Wing, bar.View.Head.Get("_commandRecipientColumn")));
        Assert.Equal("click", bar.Heard());
        bar.OpenMenu();
        Assert.Equal(6, bar.Menu.Selected);                          // the choice is marked next time
    }

    [Fact]
    public void Press_on_the_button_drag_to_a_row_and_let_go_chooses_it()
    {
        using var bar = new CB2Bar();
        bar.Frame(bar.WingButton); bar.Frame(bar.WingButton, 1); bar.Frame(bar.Row(3), 1); bar.Frame(bar.Row(3));
        Assert.False(bar.Menu.IsOpen); Assert.Equal(3, bar.Wing);
    }

    [Theory]
    [InlineData(1)][InlineData(2)]
    public void A_press_outside_closes_it_and_nothing_behind_ever_sees_that_press(int button)
    {
        using var bar = new CB2Bar();
        int wing = bar.Wing;
        foreach (var outside in new[] { Map, bar.Verb(0), bar.Recipient(3), bar.WingButton })
        {
            bar.OpenMenu();
            var verb = bar.View.Head.Get("_commandVerb");
            foreach (int down in new[] { button, button, 0 })
            {
                var seen = bar.Frame(outside, down);
                Assert.False(bar.Menu.IsOpen);
                Assert.Equal(ButtonState.Released, seen.LeftButton);
                Assert.Equal(ButtonState.Released, seen.RightButton);
            }
            Assert.Equal(verb, bar.View.Head.Get("_commandVerb"));
            Assert.Equal(wing, bar.Wing);
            Assert.DoesNotContain("click", bar.Heard());
            var next = bar.Frame(Map, button);                       // the next press is the map's again
            Assert.Equal(ButtonState.Pressed, button == 1 ? next.LeftButton : next.RightButton);
            bar.Frame(Map);
        }
    }

    [Fact]
    public void Nothing_behind_the_open_menu_sees_the_mouse()
    {
        using var bar = new CB2Bar();
        bar.OpenMenu();
        foreach (var (at, buttons) in new[] { (bar.Row(2), 0), (bar.Row(2), 1), (Map, 1), (Map, 0), (bar.Row(4), 2), (bar.Row(4), 0), (bar.Verb(0), 0) })
        {
            var seen = bar.Frame(at, buttons);
            Assert.Equal((-1, -1), (seen.X, seen.Y));
            Assert.Equal((ButtonState.Released, ButtonState.Released), (seen.LeftButton, seen.RightButton));
            Assert.Equal("", bar.Word);
            Assert.True(bar.Menu.IsOpen);
        }
        Assert.Equal("", bar.Heard());
    }

    [Fact]
    public void Arrows_go_round_enter_chooses_and_every_key_is_eaten_until_it_is_let_go()
    {
        using var bar = new CB2Bar();
        bar.Keyboard();
        bar.OpenMenu();
        foreach (var (key, row) in new[] { (Keys.Down, 1), (Keys.Down, 2), (Keys.Up, 1), (Keys.Up, 0), (Keys.Up, 9), (Keys.Down, 0), (Keys.Up, 9) })
        {
            Assert.Empty(bar.Keyboard(key).GetPressedKeys());
            Assert.Equal(row, bar.Menu.Selected);
            bar.Keyboard();
        }
        Assert.Empty(bar.Keyboard(Keys.W).GetPressedKeys()); bar.Keyboard();
        Assert.True(bar.Menu.IsOpen);
        Assert.Empty(bar.Keyboard(Keys.Enter).GetPressedKeys());
        Assert.False(bar.Menu.IsOpen);
        Assert.Equal(9, bar.Wing); Assert.Equal("click", bar.Heard());
        // Enter starts a chat: still held, it must not.
        Assert.Empty(bar.Keyboard(Keys.Enter).GetPressedKeys());
        bar.Keyboard();
        Assert.Equal([Keys.W], bar.Keyboard(Keys.W).GetPressedKeys());
    }

    [Theory]
    [InlineData(Keys.Escape)][InlineData(Keys.Left)]
    public void Escape_and_left_close_it_and_do_nothing_else(Keys key)
    {
        using var bar = new CB2Bar();
        bar.Keyboard();
        bar.OpenMenu();
        int wing = bar.Wing;
        Assert.Empty(bar.Keyboard(key).GetPressedKeys());
        Assert.False(bar.Menu.IsOpen);
        Assert.Empty(bar.Keyboard(key).GetPressedKeys());
        Assert.Equal(wing, bar.Wing); Assert.Equal("", bar.Heard());
        Assert.Equal(CameraMode.Command, bar.View.Head.Get("_cameraMode"));
    }

    [Fact]
    public void The_menu_goes_with_the_bar()
    {
        using var bar = new CB2Bar();
        bar.OpenMenu();
        bar.View.Head.Set("_cameraMode", CameraMode.Chase);
        bar.Frame(Map);
        Assert.False(bar.Menu.IsOpen);
        Assert.Equal((5, 200), (bar.Frame(Map).X, bar.Frame(Map).Y));
    }

    [Fact]
    public void The_wheel_outside_closes_it_and_over_it_does_not()
    {
        var menu = new CommandBarWingMenu();
        MouseState Turned(int x, int y, int wheel) => new(x, y, wheel, default, default, default, default, default);
        menu.Open(Turned(10, 10, 0), 800, 480);
        menu.StepMouse(Turned(20, 20, 120)); Assert.True(menu.IsOpen);
        menu.StepMouse(Turned(300, 300, 240)); Assert.False(menu.IsOpen);
        menu.Open(Turned(10, 10, 0), 800, 480);
        menu.StepWheel(20, 20); Assert.True(menu.IsOpen);
        menu.StepWheel(300, 300); Assert.False(menu.IsOpen);
    }

    // ---- the port's lines at the foot ----

    [Fact]
    public void Weapons_and_cargo_lines_are_not_drawn_with_the_command_bar()
    {
        HudContext Context(bool command, float slide) => HudModelAdapter.Create(null, command ? CameraMode.Command : CameraMode.Cockpit,
            commandView: command, commandPaneSlide: slide, cargoLine: "CARGO", flightPartsLine: "WEAPONS").Context;
        Assert.True(Context(false, 0).FootLinesVisible);
        Assert.False(Context(true, 1).FootLinesVisible);
        Assert.False(Context(true, 0).FootLinesVisible);
        Assert.False(Context(false, .4f).FootLinesVisible);          // the bar is still sliding out
        Assert.Equal("CARGO", Context(true, 1).CargoLine);           // Jet's own compact form keeps it
    }
}

/// <summary>What the bar costs in a frame, with the measuring rules of P1060. Drawing needs a
/// window: tools/cb1-command-bar-proof measures that.</summary>
[Collection(AllocationMeasurementCollection.Name)]
public sealed class CB2CommandBarAllocationTests
{
    [Theory]
    [InlineData("own ship")][InlineData("wing")][InlineData("group")][InlineData("chat")][InlineData("open")]
    public void A_frame_of_hover_or_open_menu_allocates_nothing(string recipient)
    {
        bool open = recipient == "open";
        using var bar = new CB2Bar();
        var head = bar.View.Head;
        var handle = head.Bind<Func<MouseState, bool, int, int, float, bool>>("HandleCommandBarMouseAt");
        var step = head.Bind<Action<MouseState, float>>("StepWingMenuMouse");
        var read = head.Bind<Func<MouseState>>("ReadCommandMouse");
        if (open) bar.OpenMenu();
        var spots = open ? new[] { bar.Row(1), bar.Row(7) } : [bar.Verb(0), bar.Verb(8), bar.Recipient(1)];
        var frames = Array.ConvertAll(spots, p => new MouseState(p.X, p.Y, 0, default, default, default, default, default));
        void Run(int count)
        {
            for (int i = 0; i < count; i++)
            {
                step(frames[i % frames.Length], 1f);
                var seen = open ? read() : frames[i % frames.Length];
                handle(seen, false, 800, 480, 1f);
            }
        }
        head.Set("_uiSoundOverride", new Silent());
        if (recipient == "wing") { head.Set("_commandRecipientColumn", 4); head.Set("_commandWing", 0); }
        if (recipient == "group") bar.View.SelectRectangle();
        if (recipient == "chat") head.Set("_composeState", NativeComposeState.Chat);
        Run(500);
        long bytes;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Run(1000);
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, bytes);
        Assert.Equal(open, bar.Menu.IsOpen);
    }

    private sealed class Silent : IUiSoundSink
    {
        public void PlayMouseOver() { }
        public void PlayMapClick() { }
        public void PlayError() { }
        public void PlayPositiveClick() { }
        public void PlayMountPart() { }
        public void PlayVoice(string assetStem) { }
        public void PlayPersonalJump() { }
    }
}
