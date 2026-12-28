using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.StartWindow;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>LA1 — the Controls tab of the start window: the key page of the game (F6) in the launcher's look, on the same map and the same
/// file. Only when a change is saved differs: at once here, as everything in the launcher; with OK there, as in the original.</summary>
public sealed partial class Game1
{
    private ControlsPage? _startControls;
    /// <summary>The key that was just taken, or its repeats, are no text for the search.</summary>
    private bool _startTypingWaits;
    private bool _startOnlyModifier;
    private string? _startKeyNote;
    private double _startSticksAt = double.NegativeInfinity;
    private (string Text, IReadOnlyList<string> Actions)? _startFound;

    private ControlsPage StartControls => _startControls ??= new(new KeyBindingController(KeyBindingStore.Instance.Map, onCommit: KeyBindingStore.Instance.Save));
    private bool StartTakesKey => _startControls?.Keys.Phase == KeyBindPhase.Capture;

    private LauncherContent ControlsContent(StartRow[] tabs, StartRow back)
    {
        var page = StartControls;
        var map = page.Keys.Map;
        string[] sections = [.. page.Groups, ControlsPage.OtherSection];
        int section = Math.Min(_start.Section, sections.Length - 1);
        LauncherGroup group;
        if (_start.Search.Trim().Length > 0)
        {
            if (_startFound?.Text != _start.Search) _startFound = (_start.Search, page.Find(_start.Search));
            var found = _startFound.Value.Actions;
            group = new(found.Count == 0 ? "Nothing found" : $"Found: {found.Count}", [.. found.Select(a => KeyRow(page, a, withGroup: true))]);
            section = -1;
        }
        else group = section == page.Groups.Length ? new(ControlsPage.OtherSection, OtherControls(map))
            : new(ControlsPage.Short(page.Groups[section]), [.. page.ActionsOf(page.Groups[section]).Select(a => KeyRow(page, a, withGroup: false))]);
        StartRow standard = new("Back to the standard keys", null, $"every key as the {LayoutName(map.Layout)} has it", _ => _start.Ask(StartQuestion.StandardKeys, _nowSeconds), Button: true);
        StartRow field = new("Find", _start.Search, "just type: a part of a name, or a key such as F6 or Ctrl+T; ESC empties it",
            _ => { if (group.Rows.Count > 0 && _start.Search.Length > 0) _start.Selected = "Key:" + group.Rows[0].Label; }, Button: true);
        return new(tabs, 1, null, back, [standard], [group],
            [.. sections.Select((name, i) => new StartRow(i < page.Groups.Length ? ControlsPage.Short(name) : name, null, null, _ => _start.ShowSection(i), Button: true))], section,
            field, _start.Search.Length > 0 ? new("Clear", null, "the groups again", _ => _start.Find(""), Button: true) : null);
    }

    private static string LayoutName(InputLayout layout) => layout == InputLayout.Native ? "classic layout" : "port's layout";

    private StartRow KeyRow(ControlsPage page, string action, bool withGroup)
    {
        string detail = page.Explain(action);
        if (withGroup) detail += $" ({ControlsPage.Short(page.GroupOf(action))})";
        if (page.Keys.Map.AlternatesOf(action) is { Count: > 0 } others) detail += "; also on " + string.Join(", ", others.Select(o => o.Label));
        return new(action, page.KeyOf(action), detail, _ => TakeKey(action), Key: true);
    }

    private List<StartRow> OtherControls(ActionMap map)
    {
        List<StartRow> rows =
        [
            new("Standard keys", map.Layout == InputLayout.Native ? "Classic" : "Port", map.Layout == InputLayout.Native
                    ? "Classic: the original's own map; you steer with the mouse or a joystick" : "Port: steer with the keys or the mouse; Classic is the original's own map",
                _ => { if (map.HasOwnKeys) _start.Ask(StartQuestion.OtherLayout, _nowSeconds); else ChangeKeyLayout(); }, Choice: true),
            .. MouseRows(),
        ];
        if (_joystickSamples.Count > 0)
            rows.Add(new("Joystick", null, $"{_joystickSamples.Count} connected; opens the game's joystick page for its axes and buttons", _ => { _keyBindVisible = true; OpenJoystickPage(); }, Button: true));
        return rows;
    }

    private void ChangeKeyLayout()
    {
        StartControls.Keys.CycleLayout();
        SaveStartKeys();
        FollowKeyLayout();
    }

    private void SaveStartKeys()
    {
        KeyBindingStore.Instance.Save();
        _startFound = null;
    }

    // ── taking a key ────────────────────────────────────────────────────────

    private void TakeKey(string action)
    {
        (_startKeyNote, _startOnlyModifier) = (null, false);
        StartControls.Keys.Pick(action);
    }

    /// <summary>True while the next key belongs to an action, not to the launcher.</summary>
    private bool UpdateTakenKey(KeyboardState ks, bool cancel)
    {
        bool taking = StartTakesKey;
        if (taking)
        {
            var keys = StartControls.Keys;
            bool ctrl = ks.IsKeyDown(Keys.LeftControl) || ks.IsKeyDown(Keys.RightControl), alt = ks.IsKeyDown(Keys.LeftAlt) || ks.IsKeyDown(Keys.RightAlt),
                shift = ks.IsKeyDown(Keys.LeftShift) || ks.IsKeyDown(Keys.RightShift);
            if (cancel) keys.Cancel();
            else if (NewlyPressedNonModifier(ks) is { } key)
            {
                keys.CaptureKey(key, ctrl, alt, shift);
                if (keys.Phase == KeyBindPhase.Conflict) _start.Ask(StartQuestion.SwapKeys, _nowSeconds);
                else SaveStartKeys();
            }
            else if (ctrl || alt || shift) _startOnlyModifier = true;
            else if (_startOnlyModifier) (_startOnlyModifier, _startKeyNote) = (false, "Ctrl, Alt and Shift cannot be chosen alone, only together with another key. Press a key, or ESC to cancel.");
            _startTypingWaits = true;
        }
        else if (_startTypingWaits && ks.GetPressedKeyCount() == 0) _startTypingWaits = false;
        _keyBindPrevKs = ks;
        return taking;
    }

    /// <summary>What is typed anywhere on the Controls tab is searched for.</summary>
    private void TypeInStartWindow(char typed)
    {
        if (_start.Page != StartPage.Controls || _start.Question != StartQuestion.None || StartTakesKey || _startTypingWaits) return;
        if (typed != '\b') _start.Find(_start.Search + typed);
        else if (_start.Search.Length > 0) _start.Find(_start.Search[..^1]);
    }

    /// <summary>A joystick that is plugged in while the tab is open gets its row.</summary>
    private void LookForSticks()
    {
        if (_start.Page != StartPage.Controls || _nowSeconds - _startSticksAt < 1) return;
        _startSticksAt = _nowSeconds;
        SampleJoysticks();
    }

    private bool AnswerAboutKeys(StartQuestion question, bool yes)
    {
        var keys = StartControls.Keys;
        switch (question)
        {
            case StartQuestion.SwapKeys: keys.Answer(yes); break;
            case StartQuestion.StandardKeys: keys.RequestReset(); keys.Answer(yes); break;
            case StartQuestion.OtherLayout: if (yes) ChangeKeyLayout(); return true;
            default: return false;
        }
        if (yes) SaveStartKeys();
        return true;
    }
}
