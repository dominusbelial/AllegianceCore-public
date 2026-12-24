namespace Allegiance.ClientCore.MonoGame.Rendering.Jet;

/// <summary>The control a Jet <c>CMD</c> panel point belongs to.</summary>
public enum JetCommandControlKind : byte
{
    None = 0,
    /// <summary>A recipient column (0 = Me, 1 = Sector, 2 = Team, 3 = All).</summary>
    Recipient,
    /// <summary>The wing combo (native <c>WingCombo</c>).</summary>
    Wing,
    /// <summary>A verb column (0..8, native <c>c_cidAttack</c> + column).</summary>
    Verb,
}

/// <summary>One resolved control: its kind and its column/index.</summary>
public readonly record struct JetCommandControl(JetCommandControlKind Kind, int Index)
{
    public static readonly JetCommandControl None = new(JetCommandControlKind.None, -1);
    public bool IsNone => Kind == JetCommandControlKind.None;
}

/// <summary>
/// P1040 — the Jet <c>CMD</c> console geometry (P972 §5.5 row 8, phase 3D).
/// <para><b>One source for draw and hit test</b> (P972 §6.1): the renderer draws exactly
/// these cells, and while Jet is on <c>Game1.Commanding.CommandBarHit</c> asks
/// <see cref="HitTest"/>, so a click on a drawn control can only resolve to that control.
/// The columns are <see cref="CommandBarLayout"/>'s; the heights are Jet's own (CB1).
/// </para>
/// <para>Nothing here changes the fan-out: the panel is presentation only and reports
/// the same column/verb the existing handler already consumes.</para>
/// </summary>
public static class JetCommandConsole
{
    /// <summary>Recipient cells (native <c>RecipientsBB</c> columns 53/106/159/212).</summary>
    public const int RecipientCount = 4;

    /// <summary>Verb cells (native <c>VerbsBB</c>, nine columns).</summary>
    public const int VerbCount = 9;

    /// <summary>The recipient words (native columns 0..3 map to Me/Sector/Team/All,
    /// <c>Game1.Commanding.cs:426-429</c>, <c>ConsoleOverlayMask</c> chat targets).</summary>
    private static readonly string[] RecipientWords = ["ME", "SECTOR", "TEAM", "ALL"];

    /// <summary>The verb words, by CommandID-1 (native <c>c_cdAllCommands</c> order,
    /// <see cref="HudConsoleFormat.Verb"/>); abbreviated to keep the 30 px cell legible
    /// (the authoritative word is the shared one).</summary>
    private static readonly string[] VerbWords = ["ATK", "CAP", "DEF", "PIK", "GO", "REP", "JOIN", "MINE", "BLD"];

    public static string RecipientWord(int column)
        => column >= 0 && column < RecipientWords.Length ? RecipientWords[column] : "";

    public static string VerbWord(int column)
        => column >= 0 && column < VerbWords.Length ? VerbWords[column] : "";

    /// <summary>The native panel origin at a slide progress (0 off, 1 on), in screen px.</summary>
    public static float PanelLeft(float viewportWidth, float progress)
        => CommandBarLayout.Left((int)MathF.Round(viewportWidth), progress);

    public static float PanelTop(float viewportHeight, float progress)
        => CommandBarLayout.Top((int)MathF.Round(viewportHeight), progress);

    /// <summary>The whole panel (native <c>CommandPane</c> 274×92).</summary>
    public static RectangleF Panel(float left, float top)
        => new(left, top, CommandBarLayout.PanelWidth, CommandBarLayout.PanelHeight);

    /// <summary>The recipient strip's DRAWN band: the native button bar's own row of
    /// buttons occupies the top 30 px of <c>RecipientsBB</c> (the rest of that 84 px
    /// canvas is covered by the verb bar, which is hit-tested first), so the drawn band
    /// is entirely outside the verb hit area and a click anywhere in it resolves to a
    /// recipient.</summary>
    public const float RecipientBandHeight = 30f;

    // CB1 — Jet draws taller cells than the native art's button rows, so it keeps its own
    // heights. The picker asks HitTest below while Jet is on.
    public const int RecipientHitHeight = 84;
    public const int WingCellHeight = 42;
    public const int VerbCellHeight = 54;

    /// <summary>One recipient cell in panel-local px: the hit column's own x span.</summary>
    public static RectangleF RecipientCell(int column)
    {
        if (column < 0 || column >= RecipientCount) return default;
        float left = column == 0 ? CommandBarLayout.RecipientsLeft
            : CommandBarLayout.RecipientsLeft + CommandBarLayout.RecipientColumns[column - 1];
        float right = CommandBarLayout.RecipientsLeft + CommandBarLayout.RecipientColumns[column];
        return new(left, CommandBarLayout.RecipientsTop, right - left, RecipientBandHeight);
    }

    /// <summary>The wing combo cell in panel-local px.</summary>
    public static RectangleF WingCell => new(CommandBarLayout.WingLeft, CommandBarLayout.WingTop,
        CommandBarLayout.WingWidth, WingCellHeight);

    /// <summary>One verb cell in panel-local px: the hit column's own x span, the full
    /// verb bar height (the verb bar owns that band).</summary>
    public static RectangleF VerbCell(int column)
    {
        if (column < 0 || column >= VerbCount) return default;
        float left = column == 0 ? CommandBarLayout.VerbsLeft
            : CommandBarLayout.VerbsLeft + CommandBarLayout.VerbColumns[column - 1];
        float right = CommandBarLayout.VerbsLeft + CommandBarLayout.VerbColumns[column];
        return new(left, CommandBarLayout.VerbsTop, right - left, VerbCellHeight);
    }

    /// <summary>
    /// The control at a panel-local point, in the order wing, verb, recipient (the cells
    /// overlap). <c>Game1.Commanding.CommandBarHit</c> uses this while Jet is on.
    /// </summary>
    public static JetCommandControl HitTest(float panelX, float panelY)
    {
        int x = (int)MathF.Floor(panelX), y = (int)MathF.Floor(panelY);
        if (Holds(WingCell, x, y))
            return new(JetCommandControlKind.Wing, 0);
        for (int c = 0; c < VerbCount; c++)
            if (Holds(VerbCell(c), x, y))
                return new(JetCommandControlKind.Verb, c);
        for (int c = 0; c < RecipientCount; c++)
            if (Holds(RecipientCell(c) with { Height = RecipientHitHeight }, x, y))
                return new(JetCommandControlKind.Recipient, c);
        return JetCommandControl.None;
    }

    private static bool Holds(in RectangleF cell, int x, int y) =>
        x >= cell.X && x < cell.X + cell.Width && y >= cell.Y && y < cell.Y + cell.Height;

    /// <summary>The action the production picker performs for a resolved control: the
    /// wing advances to the next name, a verb arms that native CommandID, a recipient
    /// selects that column. Pure, so the test can compare Jet's resolution with the
    /// Classic/Modern one without a graphics device.</summary>
    public static string ActionWord(in JetCommandControl control, int currentWing)
        => control.Kind switch
        {
            JetCommandControlKind.Wing => "wing " + CommandBarLayout.WingNames[
                (currentWing + 1) % CommandBarLayout.WingNames.Length],
            JetCommandControlKind.Verb => "verb " + HudConsoleFormat.Verb(CommandBarLayout.VerbCommandId(control.Index)),
            JetCommandControlKind.Recipient => "recipient " + CommandBarLayout.RecipientChatTarget(control.Index),
            _ => "none",
        };
}
