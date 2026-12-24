using System.Globalization;
using Allegiance.SinglePlayer.Challenges;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// MA-037 — the weekly challenge screens without graphics: the page of one challenge, the list of all of them and the
/// result, plus the one line during the match. Every screen style draws these same texts and rows. Native has no
/// challenges, so all of it is a port addition.
/// </summary>
public sealed class ChallengeScreenModel
{
    public enum View { Page, List, Result }
    public enum Command { None, Start, List, Page, Leave }
    /// <summary>What a line is for; the drawing gives it its ink.</summary>
    public enum Tone { Body, Strong, Dim, Warning }
    public readonly record struct Line(string Text, Tone Tone);

    public const string StartNote = "Everybody gets the same start. After that the bots answer to you and to the clock, so no two matches are alike.";
    public const float RowStep = 30f, TextStep = 23f;
    private const float ParagraphGap = 10f;
    private const int MaxProblems = 4;

    public IReadOnlyList<ChallengeEntry> Entries { get; private set; } = [];
    public View Current { get; private set; } = View.Page;
    /// <summary>The highlighted row of the current view.</summary>
    public int Selected { get; private set; }
    private int _entry, _first;

    public ChallengeEntry? Entry => _entry < Entries.Count ? Entries[_entry] : null;
    public Challenge? Challenge => Entry?.Challenge;
    public ChallengeResult? Last { get; private set; }
    private bool _newBest;
    private string _reason = "", _startCode = "";

    /// <summary>The shipped ones first, this week's on top, then the player's own files.</summary>
    public void Load(IReadOnlyList<ChallengeEntry> entries)
    {
        Entries = entries;
        _entry = 0;
        Open(View.Page);
    }

    public void Open(View view)
    {
        Current = view;
        Selected = view == View.List ? _entry : 0;
    }

    public void ShowResult(ChallengeStatus status, ChallengeResult result, bool newBest, string startCode)
    {
        Last = result;
        _newBest = newBest;
        _reason = status.Reason;
        _startCode = startCode;
        Open(View.Result);
    }

    // ── rows ────────────────────────────────────────────────────────────────

    public (string Label, Command Command)[] Buttons => Current switch
    {
        View.Page when Challenge is null => [("All challenges", Command.List), ("Back", Command.Leave)],
        View.Page => [("Start", Command.Start), ("All challenges", Command.List), ("Back", Command.Leave)],
        View.Result => [("Try again", Command.Start), ("Back to the challenge", Command.Page)],
        _ => [],
    };

    public int RowCount => Current == View.List ? Entries.Count + 1 : Buttons.Length;

    public void Move(int delta) => Selected = IntroScreenModel.MoveSelection(Selected, RowCount, delta);
    /// <summary>The page keys and the wheel stop at the ends.</summary>
    public void Step(int delta) => Select(Selected + delta);
    public void Select(int row) => Selected = Math.Clamp(row, 0, RowCount - 1);

    /// <summary>ENTER, a click or the pad's A on the highlighted row. The caller carries out Start and Leave.</summary>
    public Command Activate()
    {
        if (Current != View.List)
        {
            var command = Buttons[Selected].Command;
            if (command is Command.List or Command.Page) Open(command == Command.List ? View.List : View.Page);
            return command;
        }
        if (Selected < Entries.Count) _entry = Selected;
        Open(View.Page);
        return Command.Page;
    }

    /// <summary>ESC or the pad's B: one step back. True when the player leaves the challenges.</summary>
    public bool Back()
    {
        if (Current == View.Page) return true;
        Open(View.Page);
        return false;
    }

    // ── words ───────────────────────────────────────────────────────────────

    public string Title => Current switch
    {
        View.List => "All Challenges",
        View.Result => Last is { Reached: true } ? "Goal reached" : "Goal not reached",
        _ => Challenge?.Name ?? "This file cannot be played",
    };

    public string Subtitle => Current switch
    {
        View.List => "A new one is picked every Monday, 00:00 UTC. You can play any of them.",
        View.Result => Challenge?.Name ?? "",
        _ => Entry is { } entry ? Where(entry) : "",
    };

    private static string Where(ChallengeEntry entry) => entry.ThisWeek ? "This week's challenge"
        : entry.Shipped ? "Weekly challenge" : "Your own file: " + entry.Source;

    public IReadOnlyList<Line> Lines(IReadOnlyDictionary<string, ChallengeResult>? best)
    {
        var lines = new List<Line>();
        if (Current == View.Result)
        {
            lines.Add(new(_reason, Tone.Strong));
            if (Last is { } last)
                lines.Add(new($"Time {ChallengeResult.Clock(last.Seconds)} | Your kills {last.Kills} | Your losses {last.Losses}", Tone.Body));
            lines.Add(new(_newBest ? "This is your best result so far." : BestLine(best), Tone.Body));
            lines.Add(new($"Start code {_startCode}", Tone.Dim));
        }
        else if (Current == View.Page && Challenge is { } challenge)
        {
            lines.Add(new(challenge.Story, Tone.Body));
            lines.Add(new($"You: {challenge.You.Race}, {Pilots(challenge.You.Pilots)} with you | Enemy: {challenge.Enemy.Race}, {Pilots(challenge.Enemy.Pilots)} | Bots: {challenge.BotSkill}", Tone.Body));
            lines.Add(new("Goal: " + ChallengeGoals.Sentence(challenge), Tone.Strong));
            lines.Add(new(BestLine(best), Tone.Body));
            lines.Add(new(StartNote, Tone.Dim));
        }
        else if (Current == View.Page && Entry is { } entry)
        {
            foreach (var problem in entry.Problems.Take(MaxProblems)) lines.Add(new(problem.ToString(), Tone.Warning));
            if (entry.Problems.Count > MaxProblems) lines.Add(new($"And {entry.Problems.Count - MaxProblems} more.", Tone.Warning));
        }
        return lines;
    }

    private static string Pilots(int n) => string.Create(CultureInfo.InvariantCulture, $"{n} pilot{(n == 1 ? "" : "s")}");

    private string BestLine(IReadOnlyDictionary<string, ChallengeResult>? best) => "Best result: " + (BestOf(Challenge, best)?.Line ?? "none yet");

    private static ChallengeResult? BestOf(Challenge? challenge, IReadOnlyDictionary<string, ChallengeResult>? best)
        => challenge is not null && best is not null && best.TryGetValue(challenge.Key, out var result) ? result : null;

    /// <summary>The list row of an entry: its name, and at the right what is known about it.</summary>
    public static (string Name, string Note) ListRow(ChallengeEntry entry, IReadOnlyDictionary<string, ChallengeResult>? best)
    {
        if (entry.Challenge is not { } challenge) return (entry.Source, "Cannot be played");
        string name = entry.ThisWeek ? challenge.Name + " (this week)" : entry.Shipped ? challenge.Name : $"{challenge.Name} ({entry.Source})";
        return (name, BestOf(challenge, best)?.Line ?? "Not tried yet");
    }

    /// <summary>Under the list. The full path is in docs/CHALLENGES.md; the folder is never made here.</summary>
    public const string FolderNote = "Your own files go into the folder \"challenges\" beside your player.json.";

    public string Hint => Current == View.List ? "UP/DOWN or mouse select   ENTER or click open   ESC back" : "UP/DOWN or mouse select   ENTER or click choose   ESC back";

    // ── geometry, shared by drawing and pointer ─────────────────────────────

    /// <summary>The text block starts here and must end above <see cref="ButtonsTop"/>.</summary>
    public static float TextTop(float height) => Math.Max(116f, height * .24f);
    public float ButtonsTop(float height) => Math.Min(height - 62f - Buttons.Length * RowStep, TextTop(height) + 12 * TextStep + 12f);

    /// <summary>Spreads the text over the room above the buttons: a gap between the paragraphs where the window has it,
    /// and closer, smaller lines where a long text would run into the buttons.</summary>
    public (float Step, float Gap, float Scale) TextFit(int lines, int paragraphs, float height)
    {
        float room = ButtonsTop(height) - 8f - TextTop(height);
        if (lines * TextStep + paragraphs * ParagraphGap <= room) return (TextStep, ParagraphGap, 1f);
        float step = Math.Min(TextStep, room / Math.Max(1, lines));
        return (step, 0f, Math.Min(1f, step / 20f));   // the font needs 20 pixels
    }

    public static int VisibleRows(float height) => Math.Max(1, (int)((height - 88f - 116f) / RowStep));

    /// <summary>The rows of the list that fit, with the highlighted one among them. The buttons always fit.</summary>
    public (int First, int Count) Window(float height)
    {
        if (Current != View.List) return (0, RowCount);
        int visible = VisibleRows(height);
        _first = Math.Clamp(_first, Math.Max(0, Selected - visible + 1), Selected);
        _first = Math.Clamp(_first, 0, Math.Max(0, RowCount - visible));
        return (_first, Math.Min(visible, RowCount - _first));
    }

    public IntroRect Row(int place, float width, float height)
    {
        float wide = Math.Min(width - 80f, Current == View.List ? 900f : 320f);
        float top = Current == View.List ? 116f : ButtonsTop(height);
        return new((width - wide) / 2f, top + place * RowStep, wide, RowStep - 4f);
    }

    public int Hit(float x, float y, float width, float height)
    {
        var (first, count) = Window(height);
        int place = IntroScreenModel.HitRow(Enumerable.Range(0, count).Select(i => Row(i, width, height)).ToArray(), x, y);
        return place < 0 ? -1 : first + place;
    }

    // ── the line during the match ───────────────────────────────────────────

    public static string MatchLine(Challenge challenge, ChallengeStatus status)
    {
        if (status.Decided) return (status.Outcome == ChallengeOutcome.Reached ? "GOAL REACHED - " : "GOAL NOT REACHED - ") + status.Reason;
        var (goal, facts) = (challenge.Goal, status.Facts);
        string text = ChallengeGoals.Short(goal);
        if (goal.Type == ChallengeGoalType.Kills) text += Count("", facts.SideKills, goal.Count);
        if (goal.Type == ChallengeGoalType.Money) text += Count("", facts.YourMoney, goal.Count);
        if (challenge.Options.KillsToWin > 0)
            text += $"   Kills {facts.SideKills} : {facts.SideLosses} of {challenge.Options.KillsToWin}";
        if (goal.YourKills > 0) text += "   " + Count("Your kills", facts.YourKills, goal.YourKills);
        if (goal.YourLosses is { } losses) text += "   " + Count("Your losses", facts.YourLosses, losses);
        // Rounded up, so that 0:00 is only shown when the time is really over.
        return text + "   " + (status.SecondsLeft is { } left ? ChallengeResult.Clock(Math.Ceiling(left)) + " left" : ChallengeResult.Clock(facts.Seconds));
    }

    private static string Count(string what, int have, int need) => string.Create(CultureInfo.InvariantCulture, $"{what} {have}/{need}");
}
