using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P625 - the pure data model for the rebindable key map.
///
/// Native holds a hard-coded default map (<c>defaultinputmap.mdl</c>) plus an
/// in-game rebinding popup (<c>InputMapPopup</c>, WinTrek/trekinput.cpp:1631+).
/// The port previously shipped a hard-coded, non-configurable
/// <c>KeyBindingTable</c> (P257) that drifted from the code (P617 flags "cannot
/// rebind keys"). This file introduces the data-driven action map: every action
/// has a native TK name (from <c>trekinput.cpp:1459</c>'s command-name table),
/// a category (mirroring native's command categories), a description, an
/// effective default binding and its native default (from
/// <c>defaultinputmap.mdl</c>), and a current (possibly user-overridden)
/// binding. All input handlers resolve through <see cref="ActionMap"/>, never a
/// raw key literal - the modern "data-driven action map" approach the P625
/// brief calls for.
///
/// Purity: <see cref="KeyBinding"/> uses the MonoGame <see cref="Keys"/> enum
/// purely as a portable key identifier (it is an enum, needs no device), so
/// this file is headless-unit-testable alongside the rest of
/// <see cref="KeyBindingTable"/>.
/// </summary>
public enum InputModifiers
{
    None = 0,
    Shift = 1,
    Control = 2,
    Alt = 4,
}

/// <summary>A single (key, modifier) chord. Modifiers match native's
/// <c>ModifierShift/Control/Alt</c> bits (trekinput.cpp:25-28; the port treats
/// <c>ModifierAny</c>=8 as a plain unmodified key because MonoGame reads each
/// chord explicitly).</summary>
public readonly record struct KeyBinding(Keys Key, InputModifiers Modifiers)
{
    /// <summary>Short ASCII-safe label used by the help table and rebind UI,
    /// matching the port's existing presentation (e.g. "C+=", "Ctrl + =",
    /// "PrintScreen"). Never contains a non-ASCII glyph so the ASCII-baked
    /// spritefonts render it.</summary>
    public string Label
    {
        get
        {
            string key = KeyLabel(Key);
            if (Modifiers == InputModifiers.None)
                return key;
            var parts = new List<string>();
            if ((Modifiers & InputModifiers.Control) != 0) parts.Add("Ctrl");
            if ((Modifiers & InputModifiers.Alt) != 0) parts.Add("Alt");
            if ((Modifiers & InputModifiers.Shift) != 0) parts.Add("Shift");
            parts.Add(key);
            return string.Join(" + ", parts);
        }
    }

    /// <summary>Human key name for a MonoGame <see cref="Keys"/> value,
    /// ASCII-only and consistent with the existing help-table wording.</summary>
    public static string KeyLabel(Keys key) => key switch
    {
        Keys.Space => "Space",
        Keys.Enter => "Enter",
        Keys.Escape => "Esc",
        Keys.Back => "Backspace",
        Keys.Tab => "Tab",
        Keys.LeftShift or Keys.RightShift => "Shift",
        Keys.LeftControl or Keys.RightControl => "Ctrl",
        Keys.LeftAlt or Keys.RightAlt => "Alt",
        Keys.Up => "Up", Keys.Down => "Down", Keys.Left => "Left", Keys.Right => "Right",
        Keys.PageUp => "PageUp", Keys.PageDown => "PageDown",
        Keys.Home => "Home", Keys.End => "End", Keys.Insert => "Insert", Keys.Delete => "Delete",
        Keys.D0 => "0", Keys.D1 => "1", Keys.D2 => "2", Keys.D3 => "3", Keys.D4 => "4",
        Keys.D5 => "5", Keys.D6 => "6", Keys.D7 => "7", Keys.D8 => "8", Keys.D9 => "9",
        Keys.PrintScreen => "PrintScreen",
        Keys.OemTilde => "`",
        Keys.OemOpenBrackets => "[",
        Keys.OemCloseBrackets => "]",
        Keys.OemPlus => "=",
        Keys.OemMinus => "-",
        Keys.OemBackslash => "\\",
        Keys.OemPipe => "\\",
        Keys.OemSemicolon => ";",
        Keys.OemQuotes => "'",
        Keys.OemComma => ",",
        Keys.OemPeriod => ".",
        Keys.OemQuestion => "/",
        Keys.None => "",        // P623 — an unbound (rebindable, no default key) command
        _ => key.ToString(),
    };

    /// <summary>True when the physical <paramref name="key"/> plus the current
    /// modifier state satisfies this chord. Mirrors native's "just shift /
    /// just control / just alt" modifier matching (trekinput.cpp:543-577):
    /// a modifier is required only when this binding declares it, and the
    /// declared modifier keys must be down.</summary>
    public bool Matches(KeyboardState ks)
    {
        bool keyDown = ks.IsKeyDown(Key);
        bool wantCtrl = (Modifiers & InputModifiers.Control) != 0;
        bool wantAlt = (Modifiers & InputModifiers.Alt) != 0;
        bool wantShift = (Modifiers & InputModifiers.Shift) != 0;
        bool ctrlDown = ks.IsKeyDown(Keys.LeftControl) || ks.IsKeyDown(Keys.RightControl);
        bool altDown = ks.IsKeyDown(Keys.LeftAlt) || ks.IsKeyDown(Keys.RightAlt);
        bool shiftDown = ks.IsKeyDown(Keys.LeftShift) || ks.IsKeyDown(Keys.RightShift);
        // Required modifiers must be down. Extra un-declared modifiers are
        // tolerated (so Shift+T matches a plain-T chord while typing); this
        // mirrors native binding chords to specific modifier families.
        return keyDown
            && (!wantCtrl || ctrlDown)
            && (!wantAlt || altDown)
            && (!wantShift || shiftDown);
    }
}

/// <summary>
/// P625 - one rebindable command. <see cref="Name"/> is the native TK name from
/// the command-name table (trekinput.cpp:1459) where one exists, or an idm_
/// /port name otherwise; <see cref="Category"/> groups it for the help overlay
/// and the rebind popup exactly as native's <c>g_pCommandInfo</c> categories
/// do (trekinput.cpp:1441-1621). <see cref="Default"/> is the binding the port
/// ships (its effective default); <see cref="NativeDefault"/> is the binding
/// <c>defaultinputmap.mdl</c> assigns, exposed on the rebind popup as
/// "Restore native".
/// </summary>
public sealed record InputActionDef(
    string Name,
    string Category,
    string Description,
    KeyBinding Default,
    KeyBinding? NativeDefault = null,
    IReadOnlyList<KeyBinding>? Alternate = null)
{
    /// <summary>What a player reads (<see cref="InputActionNames"/>). <see cref="Name"/> is for the settings file and the code.</summary>
    public string Title { get; } = InputActionNames.Of(Name, Description);
}

/// <summary>
/// P625/P941 - the live, data-driven action map. Owns the current binding of every
/// action, applies user overrides from a JSON settings file over the
/// <see cref="InputActionCatalog"/>.Definitions defaults, performs conflict
/// detection, exposes reset-to-defaults, and resolves a
/// <see cref="KeyboardState"/> to per-action press/held predicates that every
/// Game1 input handler uses in place of raw <c>XnaKeys</c> literals.
///
/// <para>P941/P949 — the map also owns the selected <see cref="InputLayout"/>: a
/// fresh profile starts on the <see cref="InputLayout.Port"/> layout (keyboard
/// steering, the default since P949), native's <c>defaultinputmap.mdl</c> stays a
/// selectable preset, and a keymap file always records the preset it was saved
/// with so a saved profile's bindings do not move under the player.</para>
/// </summary>
public sealed partial class ActionMap
{
    /// <summary>Active lesson's translated-key approval (WinTrek.cpp:8753-8769).</summary>
    public Func<string, bool>? ActionFilter { get; set; }
    private readonly IReadOnlyDictionary<string, InputActionDef> _defs;
    private readonly Dictionary<string, KeyBinding> _current;
    /// <summary>MA-020 — the player's own ship look key from the file, while no remodel pack is installed. The action
    /// does not exist then, but saving the map must not lose it.</summary>
    private int[]? _parkedLookKey;

    /// <summary>P941/P949 — the selected default layout preset.</summary>
    public InputLayout Layout { get; private set; }

    /// <summary>P941 — the layout's effective default per action (the target of
    /// <see cref="ResetToDefaults"/> and the baseline <see cref="ToJson"/> diffs
    /// against). Regenerated when the preset changes.</summary>
    private Dictionary<string, KeyBinding> _defaults;

    /// <param name="layout">P941/P949 — the preset to start from. A fresh profile
    /// passes <see cref="InputLayout.Port"/> (the default); tests or services that
    /// want native's stock map pass <see cref="InputLayout.Native"/> explicitly.</param>
    public ActionMap(IReadOnlyCollection<InputActionDef> defs, InputLayout layout = InputLayout.Port)
    {
        _defs = defs.ToDictionary(d => d.Name, d => d);
        Layout = layout;
        _defaults = InputLayouts.Defaults(layout, defs).ToDictionary(kv => kv.Key, kv => kv.Value);
        _current = defs.ToDictionary(d => d.Name, d => _defaults[d.Name]);
    }

    public IReadOnlyCollection<InputActionDef> Definitions => _defs.Values.ToList();

    /// <summary>P941 — switch the default layout preset. Every action returns to
    /// its default under the new layout (native's own map behaves the same way:
    /// <c>LoadMap(DEFAULTINPUTMAP_FILE)</c> rebuilds the whole map,
    /// trekinput.cpp:484-598); user overrides saved on top of the old preset are
    /// the caller's to re-apply.</summary>
    public void SetLayout(InputLayout layout)
    {
        Layout = layout;
        _parkedLookKey = null;
        _defaults = InputLayouts.Defaults(layout, _defs.Values).ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var name in _current.Keys.ToList())
            _current[name] = _defaults[name];
    }

    /// <summary>Current binding of an action (never null; falls back to the
    /// definition default if somehow absent).</summary>
    public KeyBinding BindingOf(string action)
        => _current.TryGetValue(action, out var kb) ? kb : _defaults[action];

    /// <summary>P941 — the action's native mouse/wheel binding (null when native
    /// binds it to the keyboard only, or the action is port-only).</summary>
    public MouseButtonBinding? MouseButtonOf(string action)
        => InputLayouts.MouseMap.TryGetValue(action, out var m) ? m : null;

    /// <summary>P941 — the label the F6 list and the F1 help overlay show: the
    /// action's keyboard chord, or — when native gives the action NO keyboard
    /// chord — the mouse/wheel button it is bound to instead (FireWeapon,
    /// FireMissile, TargetCenter). Empty when unbound either way.</summary>
    public string LabelOf(string action)
    {
        var chord = BindingOf(action);
        if (chord.Key != Keys.None)
#if SMALLGAME
            return Allegiance.ClientCore.MonoGame.BrowserKeyboardBindings.Label(action, chord);
#else
            return chord.Label;
#endif
        return MouseButtonOf(action) is { } m ? m.Label : "";
    }

    /// <summary>P624 — an action's alternate chords (hardware-layout aliases,
    /// e.g. ThrottleFull's ISO/EU backslash scancode OemPipe alongside its
    /// OemBackslash default). Empty when the action has none. Alternates match
    /// in <see cref="IsDown"/> exactly like the primary binding. P941 adds the
    /// native layout's second chords (native binds '['/INSERT and ']'/DELETE to
    /// the command verbs, defaultinputmap.mdl:12-15).</summary>
    public IReadOnlyList<KeyBinding> AlternatesOf(string action)
    {
        var alternates = new List<KeyBinding>();
        if (_defs.TryGetValue(action, out var def) && def.Alternate is { } alts) alternates.AddRange(alts);
        if (Layout == InputLayout.Native) alternates.AddRange(InputLayouts.Alternates(action));
        return alternates;
    }

    /// <summary>An action is "held" right now when its chord (or any alternate
    /// chord) is down.</summary>
    public bool IsDown(KeyboardState ks, string action)
    {
        var kb = BindingOf(action);
        if (kb.Matches(ks)) return true;
        // Query the two immutable sources directly: constructing AlternatesOf's
        // combined list for every held-key poll allocated in idle chat frames.
        if (_defs.TryGetValue(action, out var definition) && definition.Alternate is { } alternates)
            for (int i = 0; i < alternates.Count; i++)
                if (alternates[i].Matches(ks)) return true;
        if (Layout == InputLayout.Native)
        {
            var native = InputLayouts.Alternates(action);
            for (int i = 0; i < native.Count; i++) if (native[i].Matches(ks)) return true;
        }
        return false;
    }

    /// <summary>Game command dispatch: a registered modified chord takes
    /// precedence over a less specific chord on the same key. Plain keys still
    /// tolerate extra modifiers when no more specific action owns them.
    /// Native trekinput.cpp:543-577 checks the modifier family before Any.</summary>
    public bool IsDownMostSpecific(KeyboardState ks, string action)
    {
        if (ActionFilter?.Invoke(action) == false) return false;
        if (!IsDown(ks, action)) return false;
        var binding = BindingOf(action);
        foreach (var other in _current)
        {
            if (other.Key == action) continue;
            var chord = other.Value;
            if (chord.Key == binding.Key && chord.Modifiers != binding.Modifiers
                && (chord.Modifiers & binding.Modifiers) == binding.Modifiers && chord.Matches(ks)) return false;
        }
        return true;
    }

    /// <summary>Raw predicate for callers that need the chord itself.</summary>
    public bool ChordDown(KeyboardState ks, KeyBinding chord) => chord.Matches(ks);

    /// <summary>Assign a new chord to an action, detecting whether it clashes
    /// with another action's current binding. When a clash is found the binding
    /// is NOT applied unless <paramref name="force"/> is true (the rebind UI
    /// offers to swap, mirroring native's InputMapPopup conflict handling).
    /// Returns the name of the conflicting action, or null when free.</summary>
    public string? SetBinding(string action, KeyBinding kb, bool force = false)
    {
        if (!_defs.ContainsKey(action))
            throw new ArgumentException($"unknown action '{action}'", nameof(action));

        string? conflict = null;
        bool clash(KeyBinding a, KeyBinding b) => a.Key == b.Key && a.Modifiers == b.Modifiers;
        foreach (var other in _current)
        {
            if (other.Key == action) continue;
            if (clash(other.Value, kb)) { conflict = other.Key; break; }
            foreach (var alt in AlternatesOf(other.Key))
                if (clash(alt, kb)) { conflict = other.Key; break; }
            if (conflict != null) break;
        }

        if (conflict != null && !force)
            return conflict;

        _current[action] = kb;
        return null;
    }

    /// <summary>Swap this action's binding with another action's (native's
    /// offer when you rebind onto an occupied key).</summary>
    public void SwapBindings(string a, string b)
    {
        var ka = BindingOf(a);
        var kb = BindingOf(b);
        _current[a] = kb;
        _current[b] = ka;
    }

    /// <summary>Whether some action has another key than the layout gives it.</summary>
    public bool HasOwnKeys => _current.Any(kv => kv.Value != _defaults[kv.Key]);

    /// <summary>Restore every action to the CURRENT layout's default (the Port
    /// preset for a fresh profile, native's stock map when the player picked
    /// "Classic Allegiance").</summary>
    public void ResetToDefaults()
    {
        _parkedLookKey = null;
        foreach (var name in _current.Keys.ToList())
            _current[name] = _defaults[name];
    }

    /// <summary>Build the help-overlay table groups from the LIVE bindings so a
    /// rebind is reflected immediately (the P625 requirement). Order follows
    /// the catalogue; groups are keyed by category in first-appearance order.
    /// P941 — an action bound only to a native mouse button/wheel (FireWeapon,
    /// FireMissile, TargetCenter) is included too, labelled with that button, so
    /// the F1 overview states how to fire (native mouseButtonCommandMap).</summary>
    public IReadOnlyList<KeyBindingTable.Group> ToHelpGroups()
    {
        var groups = new List<KeyBindingTable.Group>();
        // P623 — commands with NO bound key (Keys.None: the unbound class
        // commands, TK_TargetHostile, the wheel-map MouseWheel convenience) are
        // registered + F6-rebindable but omitted from the help overlay — its
        // EveryCell/NoDuplicateKeys invariants forbid empty/duplicate key cells,
        // and a blank key row is noise.
        foreach (var def in _defs.Values
                     .OrderBy(d => _Order(d.Category))
                     .Where(d => BindingOf(d.Name).Key != Keys.None || MouseButtonOf(d.Name) is not null))
        {
            var title = def.Category;
            var group = groups.FirstOrDefault(g => g.Title == title);
            if (group == default)
            {
                group = new KeyBindingTable.Group(title, new List<KeyBindingTable.Entry>());
                groups.Add(group);
            }
            var entries = group.Entries.ToList();
            entries.Add(new KeyBindingTable.Entry(LabelOf(def.Name), def.Description));
            // Replace the immutable record's entry list by rebuilding the group.
            groups[groups.IndexOf(group)] = group with { Entries = entries };
        }
        return groups;
    }

    private static int _Order(string category)
    {
        int i = Array.IndexOf(InputActionCatalog.CategoryOrder, category);
        return i >= 0 ? i : int.MaxValue;
    }

    /// <summary>
    /// Serialize the layout preset plus only the user overrides (differences from
    /// that layout's defaults) as compact JSON, so a fresh default change on
    /// upgrade still flows through. Format (P941):
    /// <c>{"layout":"native|port","bindings":{"Action":[key,mods]}}</c>.
    /// </summary>
    public string ToJson() => System.Text.Json.JsonSerializer.Serialize(
        new PersistedMap(
            Layout == InputLayout.Native ? "native" : "port",
            _current.Where(kv => kv.Value != _defaults[kv.Key])
                    .Select(kv => (kv.Key, Chord: new[] { (int)kv.Value.Key, (int)kv.Value.Modifiers }))
                    .Concat(_parkedLookKey is { } parked ? [(InputActionCatalog.SwitchShipLook, parked)] : [])
                    .ToDictionary(kv => kv.Key, kv => kv.Chord)),
#if BROWSER
        PersistenceJson.Default.PersistedMap);
#else
        new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
#endif

    /// <summary>One persisted keymap document (P941): the layout preset the
    /// overrides sit on top of, plus the overrides themselves. The JSON names are
    /// the contract with older/newer client builds and with hand-written files.</summary>
#if BROWSER
    [System.Text.Json.Serialization.JsonSourceGenerationOptions(WriteIndented = true)]
    [System.Text.Json.Serialization.JsonSerializable(typeof(PersistedMap))]
    [System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, int[]>), TypeInfoPropertyName = "Bindings")]
    private partial class PersistenceJson : System.Text.Json.Serialization.JsonSerializerContext;
#endif

    private sealed record PersistedMap(
        [property: System.Text.Json.Serialization.JsonPropertyName("layout")] string Layout,
        [property: System.Text.Json.Serialization.JsonPropertyName("bindings")] Dictionary<string, int[]> Bindings);

    /// <summary>
    /// Apply persisted bindings. Accepts both the P941 document
    /// (<c>{"layout":...,"bindings":{...}}</c>) and the pre-P941 flat override
    /// map (<c>{"Action":[key,mods]}</c>). A legacy flat file has no layout
    /// marker and was written by a pre-P941 port client whose untouched chords
    /// were the Port layout, so it loads as <see cref="InputLayout.Port"/> (P949)
    /// with the player's own rebinds on top — a saved profile is never changed.
    /// Unknown action names and out-of-range key codes are skipped defensively so
    /// a hand-edited or stale file can't crash the client.
    /// </summary>
    public void ApplyJson(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return;

            bool hasBindings = doc.RootElement.TryGetProperty("bindings", out var bindings);
            if (hasBindings)
            {
                var layout = InputLayout.Port;
                if (doc.RootElement.TryGetProperty("layout", out var l)
                    && l.ValueKind == System.Text.Json.JsonValueKind.String
                    && string.Equals(l.GetString(), "native", StringComparison.OrdinalIgnoreCase))
                    layout = InputLayout.Native;
                SetLayout(layout);
            }
            else
            {
                // Legacy (< P941) flat override file: only the player's rebinds,
                // on the layout those untouched chords came from — Port. Native's
                // stock map stays one F6 preset switch away.
                SetLayout(InputLayout.Port);
            }

#if BROWSER
            var map = System.Text.Json.JsonSerializer.Deserialize(hasBindings ? bindings.GetRawText() : json,
                PersistenceJson.Default.Bindings);
#else
            var map = hasBindings
                ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int[]>>(bindings.GetRawText())
                : System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int[]>>(json);
#endif
            if (map == null) return;
            foreach (var (action, kv) in map)
            {
                if (!_defs.ContainsKey(action))
                {
                    if (action == InputActionCatalog.SwitchShipLook) _parkedLookKey = kv;
                    continue;
                }
                if (kv == null || kv.Length < 2) continue;
                var key = (Keys)kv[0];
                var mods = (InputModifiers)kv[1];
                if (!Enum.IsDefined(typeof(Keys), key)) continue;
                // Apply even if it conflicts - the user explicitly chose it; the
                // rebind UI warns live. This matches native persisting whatever
                // the player settled on.
                _current[action] = new KeyBinding(key, mods);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[keymap] ignoring unparsable keymap override JSON: {ex.Message}");
        }
    }
}
