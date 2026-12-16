using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P1150 — the digit half of native <c>LoadoutImpl::OnKey</c>
/// (<c>WinTrek/load.cpp:2219-2250</c>), shared by the desktop docked screen
/// (<c>Game1.Panes.cs</c> <c>HandleCustomLoadoutKeys</c>, used by both the old shop and
/// the Loadout V2 screen) and the browser hangar
/// (<see cref="BrowserHangarModel"/> — <c>Game.Browser/HangarLoadout.cs</c>
/// <c>HandleDigitKeys</c>) so the two implementations cannot drift.
///
/// <para><b>Native rule.</b> Only the top row counts (<c>int num = ks.vk - 48</c>,
/// load.cpp:2223) and only <c>0 .. MAX_CUSTOM_LOADOUTS-1</c> are slots
/// (<c>clintlib.h:825</c>: <c>MAX_CUSTOM_LOADOUTS = 10</c>). With <c>bControl</c>
/// held the pending loadout is saved into that slot (load.cpp:2228-2235) — shift
/// and alt are irrelevant there, so Ctrl+Shift+digit is the same save; a plain
/// digit with neither shift nor alt restores the slot (load.cpp:2236-2247). A
/// digit the shown screen binds to another verb is that verb (P1015: the Loadout
/// V2 column-focus keys).</para>
///
/// <para><b>Caller-owned guards.</b> The three native guards stay at the call
/// sites, where each client knows them: <c>ks.bDown</c> is the press edge this
/// class produces; <c>m_pship-&gt;GetParentShip() == NULL</c> (not a turret gunner
/// or observer) and <c>!GetConsoleData()-&gt;IsTakingKeystrokes()</c> (the chat
/// composer does not own the keys) are checked before the call.</para>
/// </summary>
public sealed class CustomLoadoutDigits
{
    /// <summary>Native <see cref="MaxCustomLoadouts"/> — <c>MAX_CUSTOM_LOADOUTS</c>,
    /// <c>clintlib.h:825</c>.</summary>
    public const int SlotCount = 10;

    /// <summary>What one freshly pressed top-row digit means.</summary>
    public enum Verb
    {
        /// <summary>Not a slot action this frame (shift/alt, or the digit belongs to another verb).</summary>
        None,
        /// <summary>Ctrl+digit — save the pending loadout into the slot.</summary>
        Save,
        /// <summary>Plain digit — restore the slot into the pending loadout.</summary>
        Restore,
    }

    /// <summary>One pressed top-row digit and the native verb it triggers.</summary>
    public readonly record struct Digit(int Slot, Verb Verb);

    private readonly bool[] _down = new bool[SlotCount];

    /// <summary>
    /// Classify one digit in native's branch order: <c>bControl</c> wins (save,
    /// whatever shift/alt do); otherwise only a digit with no shift and no alt is
    /// a restore, and a digit that the screen binds to another verb is nothing
    /// (load.cpp:2228-2247; P1015 focus digits).
    /// </summary>
    public static Verb Classify(bool control, bool shift, bool alt, bool digitHasOtherVerb)
        => control ? Verb.Save
         : !shift && !alt && !digitHasOtherVerb ? Verb.Restore
         : Verb.None;

    /// <summary>
    /// The top-row digits pressed since the previous call, with their verb. The
    /// press latch is per digit, exactly like native's <c>ks.bDown</c> edge: a
    /// held digit fires once and must be released before it fires again.
    /// </summary>
    /// <param name="keys">This frame's held keys (top row only — numpad digits are
    /// not slots, native <c>ks.vk - 48</c>).</param>
    /// <param name="screenBindsDigitToOtherVerb">True while the shown screen binds
    /// the digit to a plain-key verb (the Loadout V2 focus keys, P1015).</param>
    /// <param name="digitHasOtherVerb">The per-digit test of that binding, or null
    /// when no screen-level verb competes with the digits.</param>
    public IReadOnlyList<Digit> Step(KeyboardState keys, bool screenBindsDigitToOtherVerb,
        Func<Keys, bool>? digitHasOtherVerb = null)
    {
        bool control = keys.IsKeyDown(Keys.LeftControl) || keys.IsKeyDown(Keys.RightControl);
        bool shift = keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift);
        bool alt = keys.IsKeyDown(Keys.LeftAlt) || keys.IsKeyDown(Keys.RightAlt);

        List<Digit>? pressed = null;
        for (int slot = 0; slot < SlotCount; slot++)
        {
            var key = Keys.D0 + slot;
            bool down = keys.IsKeyDown(key);
            bool edge = down && !_down[slot];
            _down[slot] = down;
            if (!edge) continue;

            bool otherVerb = screenBindsDigitToOtherVerb && digitHasOtherVerb?.Invoke(key) == true;
            var verb = Classify(control, shift, alt, otherVerb);
            if (verb == Verb.None) continue;
            (pressed ??= []).Add(new Digit(slot, verb));
        }
        return pressed ?? (IReadOnlyList<Digit>)Array.Empty<Digit>();
    }

    /// <summary>
    /// Native's two chat lines — <c>trekClient.PostText(false, "Saved %s loadout %d", ...)</c>
    /// (load.cpp:2233) and <c>"Loaded %s loadout %d"</c> (load.cpp:2245) — with the
    /// hull name both clients resolve the same way (<c>GetBaseHullType()-&gt;GetName()</c>).
    /// </summary>
    public static string ChatLine(Verb verb, string hull, int slot) => verb switch
    {
        Verb.Save => $"Saved {hull} loadout {slot}",
        Verb.Restore => $"Loaded {hull} loadout {slot}",
        _ => "",
    };

    /// <summary>
    /// P1015 — true when <paramref name="key"/> is bound, with no modifier, to a
    /// Loadout V2 column-focus verb (<see cref="LoadoutV2Input.FocusHullsAction"/> /
    /// <see cref="LoadoutV2Input.FocusSlotsAction"/>): on the V2 screen that plain
    /// digit focuses the column and is not also a custom-loadout restore. Both
    /// clients read the same live key map.
    /// </summary>
    public static bool IsFocusDigit(ActionMap map, Keys key)
    {
        foreach (var action in new[] { LoadoutV2Input.FocusHullsAction, LoadoutV2Input.FocusSlotsAction })
        {
            var binding = map.BindingOf(action);
            if (binding.Key == key && binding.Modifiers == InputModifiers.None) return true;
        }
        return false;
    }
}
