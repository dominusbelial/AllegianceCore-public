using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1150 — the one pure custom-loadout digit rule both clients step
/// (<see cref="CustomLoadoutDigits"/>, native <c>LoadoutImpl::OnKey</c>,
/// <c>WinTrek/load.cpp:2219-2250</c>): the desktop docked block
/// (<c>Game1.Panes.cs HandleCustomLoadoutKeys</c>) and the browser hangar
/// (<c>BrowserHangarModel.HandleDigitKeys</c>) cannot drift because the verb decision,
/// the press edge and the two chat lines live here.
/// </summary>
public sealed class P1150CustomLoadoutDigitsTests
{
    private static KeyboardState Press(params Keys[] keys) => new(keys);

    [Fact]
    public void Control_saves_and_a_plain_digit_restores_in_natives_branch_order()
    {
        // load.cpp:2228 — bControl wins whatever shift/alt do.
        Assert.Equal(CustomLoadoutDigits.Verb.Save, CustomLoadoutDigits.Classify(true, false, false, false));
        Assert.Equal(CustomLoadoutDigits.Verb.Save, CustomLoadoutDigits.Classify(true, true, false, false));
        Assert.Equal(CustomLoadoutDigits.Verb.Save, CustomLoadoutDigits.Classify(true, false, true, false));
        // load.cpp:2236 — only !bShift && !bAlt restores.
        Assert.Equal(CustomLoadoutDigits.Verb.Restore, CustomLoadoutDigits.Classify(false, false, false, false));
        Assert.Equal(CustomLoadoutDigits.Verb.None, CustomLoadoutDigits.Classify(false, true, false, false));
        Assert.Equal(CustomLoadoutDigits.Verb.None, CustomLoadoutDigits.Classify(false, false, true, false));
        Assert.Equal(CustomLoadoutDigits.Verb.None, CustomLoadoutDigits.Classify(false, true, true, false));
        // P1015 — a digit the screen binds to another verb is that verb, but Ctrl still saves.
        Assert.Equal(CustomLoadoutDigits.Verb.None, CustomLoadoutDigits.Classify(false, false, false, true));
        Assert.Equal(CustomLoadoutDigits.Verb.Save, CustomLoadoutDigits.Classify(true, false, false, true));
    }

    [Fact]
    public void Step_fires_on_the_press_edge_for_top_row_digits_only()
    {
        var digits = new CustomLoadoutDigits();

        // Ctrl is frame-global in native (load.cpp:2228 reads bControl once), so a
        // frame with two top-row digits saves both — native slot numbers kept.
        var pressed = digits.Step(Press(Keys.D3, Keys.LeftControl, Keys.D7), screenBindsDigitToOtherVerb: false);
        Assert.Equal(
            [new CustomLoadoutDigits.Digit(3, CustomLoadoutDigits.Verb.Save),
             new CustomLoadoutDigits.Digit(7, CustomLoadoutDigits.Verb.Save)],
            pressed);

        // Held digits do not fire again (native ks.bDown edge).
        Assert.Empty(digits.Step(Press(Keys.D3, Keys.LeftControl, Keys.D7), false));

        // Release, then a fresh press fires again; no Ctrl now restores instead.
        Assert.Empty(digits.Step(Press(), false));
        Assert.Equal([new CustomLoadoutDigits.Digit(7, CustomLoadoutDigits.Verb.Restore)],
            digits.Step(Press(Keys.D7), false));
        Assert.Empty(digits.Step(Press(), false));
        Assert.Equal([new CustomLoadoutDigits.Digit(3, CustomLoadoutDigits.Verb.Save)],
            digits.Step(Press(Keys.D3, Keys.RightControl), false));

        // Numpad digits are not slots (native ks.vk - 48 reads the top row only).
        Assert.Empty(digits.Step(Press(Keys.NumPad1, Keys.LeftControl), false));
        Assert.Empty(digits.Step(Press(Keys.NumPad1), false));

        // Shift/Alt digits do nothing; Ctrl+Shift+digit is still native's save.
        Assert.Empty(digits.Step(Press(Keys.D4, Keys.LeftShift), false));
        Assert.Empty(digits.Step(Press(Keys.D5, Keys.LeftAlt), false));
        Assert.Equal([new CustomLoadoutDigits.Digit(2, CustomLoadoutDigits.Verb.Save)],
            digits.Step(Press(Keys.D2, Keys.LeftControl, Keys.RightShift), false));
    }

    [Fact]
    public void Step_defers_a_bound_focus_digit_only_on_the_screen_that_binds_it()
    {
        var digits = new CustomLoadoutDigits();
        static bool DigitOne(Keys key) => key == Keys.D1;

        // Loadout V2 shows and binds 1: plain 1 is the focus verb, not a restore.
        Assert.Empty(digits.Step(Press(Keys.D1), screenBindsDigitToOtherVerb: true, digitHasOtherVerb: DigitOne));
        // Ctrl+1 still saves (native branch order), then release and the bound digit
        // is skipped again on the following press.
        Assert.Empty(digits.Step(Press(), true, DigitOne));
        Assert.Equal([new CustomLoadoutDigits.Digit(1, CustomLoadoutDigits.Verb.Save)],
            digits.Step(Press(Keys.D1, Keys.LeftControl), true, DigitOne));
        Assert.Empty(digits.Step(Press(), true, DigitOne));
        Assert.Empty(digits.Step(Press(Keys.D1), true, DigitOne));
        // With no V2 screen (the hangar) the same plain key restores again.
        Assert.Empty(digits.Step(Press(), true, DigitOne));
        Assert.Equal([new CustomLoadoutDigits.Digit(1, CustomLoadoutDigits.Verb.Restore)],
            digits.Step(Press(Keys.D1), screenBindsDigitToOtherVerb: false, digitHasOtherVerb: DigitOne));
    }

    [Fact]
    public void Chat_lines_are_native_posttext_wording()
    {
        // load.cpp:2233 "Saved %s loadout %d" and load.cpp:2245 "Loaded %s loadout %d".
        Assert.Equal("Saved Scout loadout 3",
            CustomLoadoutDigits.ChatLine(CustomLoadoutDigits.Verb.Save, "Scout", 3));
        Assert.Equal("Loaded Scout loadout 3",
            CustomLoadoutDigits.ChatLine(CustomLoadoutDigits.Verb.Restore, "Scout", 3));
        Assert.Equal("", CustomLoadoutDigits.ChatLine(CustomLoadoutDigits.Verb.None, "Scout", 3));
    }

    [Theory]
    [InlineData(InputLayout.Port)]
    [InlineData(InputLayout.Native)]
    public void Focus_digit_is_the_plain_binding_of_a_v2_column_verb(InputLayout layout)
    {
        var map = new ActionMap(InputActionCatalog.Definitions, layout);
        // The focus verbs ship unbound (P1015 decision: Tab cycles the focus), so a
        // fresh layout binds no digit and every plain digit restores.
        Assert.False(CustomLoadoutDigits.IsFocusDigit(map, Keys.D1));
        Assert.False(CustomLoadoutDigits.IsFocusDigit(map, Keys.D2));

        Assert.Null(map.SetBinding(LoadoutV2Input.FocusHullsAction, new(Keys.D1, InputModifiers.None), force: true));
        Assert.Null(map.SetBinding(LoadoutV2Input.FocusSlotsAction, new(Keys.D2, InputModifiers.None), force: true));
        Assert.True(CustomLoadoutDigits.IsFocusDigit(map, Keys.D1));
        Assert.True(CustomLoadoutDigits.IsFocusDigit(map, Keys.D2));
        Assert.False(CustomLoadoutDigits.IsFocusDigit(map, Keys.D3));

        // A modifier on the focus binding is not the plain digit.
        Assert.Null(map.SetBinding(LoadoutV2Input.FocusHullsAction, new(Keys.D1, InputModifiers.Shift), force: true));
        Assert.False(CustomLoadoutDigits.IsFocusDigit(map, Keys.D1));
    }
}
