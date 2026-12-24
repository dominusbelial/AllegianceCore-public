namespace Allegiance.ClientCore.MonoGame;

/// <summary>MA007 — the quick-play entry's place on the main menu and the small progress /
/// failure screen, as pure geometry. Drawing and the pointer use the same rectangles.</summary>
public static class QuickPlayScreenModel
{
    public const string EntryLabel = "Quick play";
    public const float EntryWidth = 180f;
    private const float Gap = 24f, Edge = 12f, MinEntryWidth = 90f;

    public enum Command { Cancel, TryAgain, ServerList, PlayBots }
    public static readonly Command[] Progress = [Command.Cancel];
    public static readonly Command[] Failure = [Command.TryAgain, Command.ServerList, Command.PlayBots];

    public static string Label(Command command) => command switch
    {
        Command.Cancel => "Cancel",
        Command.TryAgain => "Try again",
        Command.ServerList => "Server list",
        _ => "Play against bots",
    };

    /// <summary>The button stands right of the native column, level with Play Online, so no
    /// native row moves. Null when the window has no room beside the column.</summary>
    public static IntroRect? Entry(float w, float h, IntroEntry[] entries)
    {
        int row = Array.FindIndex(entries, e => e.Command == IntroCommand.Lobby);
        if (row < 0) return null;
        var level = IntroLayout.Compute(w, h, entries.Length).Rows[row];
        float x = level.Right + Gap;
        // SS2 — the Quick Skirmish row's arrow stands beside the column too, and may be taller than its row.
        if (IntroScreenModel.QuickSkirmishArrows(w, h, entries) is { } arrows) x = MathF.Max(x, arrows.Right.Right + Edge);
        float width = MathF.Min(EntryWidth, w - Edge - x);
        return width < MinEntryWidth ? null : new IntroRect(x, level.Y, width, level.Height);
    }

    public static float MessageY(float h) => h * 0.30f;

    /// <summary>The command rows, below a message of <paramref name="messageHeight"/> pixels.</summary>
    public static IntroRect[] Rows(float w, float h, int count, float messageHeight)
    {
        float top = MathF.Max(h * 0.46f, MessageY(h) + messageHeight + 20f);
        var rows = new IntroRect[count];
        for (int i = 0; i < count; i++)
            rows[i] = new IntroRect(w / 2f - IntroLayout.BoxWidth / 2f, top + i * IntroLayout.RowHeight,
                IntroLayout.BoxWidth, IntroLayout.RowHeight - 6f);
        return rows;
    }
}
