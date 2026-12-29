namespace Allegiance.ClientCore.MonoGame.StartWindow;

/// <summary>One setting of the start window. <paramref name="Change"/> gets -1 or 1 from LEFT, RIGHT and the arrows, 0 from ENTER or a click.</summary>
/// <param name="Percent">The filled part of a slider; null has none.</param>
/// <param name="SetPercent">A click on the slider or a drag along it.</param>
/// <param name="Choice">"off" is one of several names, so it is no switch.</param>
/// <param name="Key">The row is this action (<see cref="InputActionDef.Name"/>) and its key.</param>
/// <param name="Fixed">There is only this value: plain text, nothing to step through.</param>
/// <param name="Button">It does something and has no value to step through.</param>
/// <param name="Entry">A text the player types.</param>
/// <param name="Main">A button that matters most on its page.</param>
public sealed record StartRow(string Label, string? Value, string? Detail, Action<int> Change,
    int? Percent = null, Action<int>? SetPercent = null, bool Button = false, bool Choice = false, string? Key = null, bool Fixed = false, bool Entry = false, bool Main = false)
{
    /// <summary>Whether a switch is on; null when it is no switch. "on (inactive: ...)" is one too.</summary>
    public bool? On => Value is null || Percent is not null || Choice || Fixed || Entry || Key is not null ? null : Word(Value, "on") ? true : Word(Value, "off") ? false : null;
    private static bool Word(string value, string word)
        => value.StartsWith(word, StringComparison.OrdinalIgnoreCase) && (value.Length == word.Length || value.AsSpan(word.Length).StartsWith(" ("));

    /// <summary>A line of the options menu or the graphics panel, whose text is "name: value - explanation" in one piece.</summary>
    public static StartRow FromMenu(string text, string? detail, Action<int> change, bool choice = false)
    {
        if (detail is { Length: > 0 } && text.EndsWith(" - " + detail, StringComparison.Ordinal)) text = text[..^(detail.Length + 3)];
        int colon = text.IndexOf(": ", StringComparison.Ordinal);
        if (colon < 0) return new(text, null, detail, change, Button: true);
        string value = text[(colon + 2)..];
        // A remark behind the value, "10 (nearest first)", has more room in the line below the page.
        int remark = value.IndexOf(" (", StringComparison.Ordinal);
        if (remark > 0 && (choice || value[..remark] is not ("on" or "off") || !value.AsSpan(remark).StartsWith(" (inactive")))
            (value, detail) = (value[..remark], detail ?? value[(remark + 2)..].Replace(")", ""));
        int now = value.IndexOf(" → ", StringComparison.Ordinal);   // "Auto → Combat"
        if (now > 0) (value, detail) = (value[..now], detail ?? "now " + value[(now + 3)..]);
        return new(text[..colon], value, detail, change, Choice: choice);
    }
}

public enum StartPage { First, Normal, Controls, Advanced, Host }
public enum StartQuestion { None, KeepWindow, Defaults, SwapKeys, StandardKeys, OtherLayout, StopHost, CloseHost }

/// <summary>LA1 — the start window's state without its drawing: page, section, selection, scrolling, and the questions.</summary>
public sealed class StartWindowModel
{
    public const int KeepSeconds = 15;

    public StartPage Page { get; private set; }
    private readonly int[] _sections = new int[5];
    /// <summary>Each page remembers its own.</summary>
    public int Section => _sections[(int)Page];
    /// <summary>What was typed on the Controls page; while there is something, the list shows what fits.</summary>
    public string Search { get; private set; } = "";
    /// <summary>The first line shown of a long list.</summary>
    public int First { get; set; }
    /// <summary><see cref="LauncherItem.Id"/> of the one the keys act on.</summary>
    public string Selected { get; set; } = "Play:Play";
    /// <summary>A mouse needs no frame around the selected one; keys and pad do.</summary>
    public bool ByKeys { get; set; }

    public void Show(StartPage page, string? select = null)
    {
        (Page, First, Search, Editing) = (page, 0, "", null);
        Selected = select ?? (page == StartPage.First ? "Play:Play" : page == StartPage.Host ? HostAndPlay : $"Tab:{page}");
    }

    public void ShowSection(int section) => (_sections[(int)Page], First, Search) = (section, 0, "");

    /// <summary>The settings page beside this one, round and round.</summary>
    public StartPage Beside(int direction) => (StartPage)(((int)Page - 1 + direction + 3) % 3 + 1);

    public const string HostAndPlay = "Button:Host and play";
    /// <summary>HO1 — the id of the text that takes what is typed; null when none does.</summary>
    public string? Editing { get; set; }

    public const string SearchField = "Field:Find";

    public void Find(string text)
    {
        text = text.TrimStart();
        if (text.Length <= 24) (Search, First, Selected) = (text, 0, SearchField);
    }

    // ── the questions ───────────────────────────────────────────────────────

    private double _until;
    public StartQuestion Question { get; private set; }
    /// <summary>The careful answer is chosen at first: a player who sees nothing presses nothing wrong.</summary>
    public bool YesChosen { get; set; }
    public void Ask(StartQuestion question, double now) => (Question, YesChosen, _until) = (question, false, now + KeepSeconds);
    public int SecondsLeft(double now) => Math.Max(0, (int)Math.Ceiling(_until - now));
    public bool Expired(double now) => Question == StartQuestion.KeepWindow && now >= _until;
    public void Answered() => Question = StartQuestion.None;

    /// <summary>The box in the middle and its two answers.</summary>
    public static (IntroRect Box, IntroRect Yes, IntroRect No) QuestionPlaces(float width, float height)
    {
        var box = new IntroRect(MathF.Round((width - 560) / 2), MathF.Round((height - 210) / 2), 560, 210);
        return (box, new(box.X + 24, box.Bottom - 64, 250, 42), new(box.Right - 274, box.Bottom - 64, 250, 42));
    }
}
