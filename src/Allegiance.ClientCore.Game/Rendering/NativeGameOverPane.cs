using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the end of a match as the original showed it: a screen of its own, Artwork/gameoverscreen.mdl, painted by
/// WinTrek/gameoverscreen.cpp:59-291.</summary>
internal static class NativeGameOverPane
{
    internal readonly record struct Chat(string Text, Color Ink);

    public const int Width = 800, Height = 600, ListRow = 14, ListRows = 12;
    public const string Back = "gameoverscreenbmp";
    /// <summary>gameoverscreen.mdl:96: <c>yellowText</c>.</summary>
    private static readonly Color Title = new(0.878f, 0.573f, 0f);
    private static readonly int[] PlayerColumns = [28, 119, 198, 251, 323, 371, 434, 482, 538, 570];
    private static readonly int[] PlayerHeading = [28, 135, 195, 245, 316, 365, 428, 476, 532, 570];
    private static readonly int[] SideColumns = [53, 207, 262, 329, 386, 461, 508, 571];
    // hoverString, gameoverscreen.mdl:114-139.
    private static readonly string[] PlayerHints =
    [
        "Shows where the player is ranked by the current sort order.", "Shows the name of the player.",
        "Shows the player's rank at the end of the game.", "Shows the number of stations the player destroyed during the game.",
        "Shows the number of stations the player captured during the game.", "Shows the number of points the player earned during the game.",
        "Shows the number of kills the player assisted in.", "Shows the number of kills of the player.",
        "Shows the number of times the player's ship was destroyed.", "Shows the amount of time that the player played, in hours and minutes.",
    ];
    private static readonly string[] SideHints =
    [
        "Shows the ranking of the team by the current sort order.", "Shows the name of the team.",
        "Shows the number of stations the team destroyed during the game.", "Shows the number of stations the team captured during the game.",
        "Shows the number of flags the team captured during the game.", "Shows the number of artifacts the team recovered during the game.",
        "Shows the number of kills the team scored during the game.", "Shows the number of times the team's ships were destroyed during the game.",
    ];

    /// <summary>gameoverscreen.cpp:349-361.</summary>
    public static string TitleOf(GameOverOutcome outcome) => outcome switch
    {
        GameOverOutcome.Victory => "You are victorious!", GameOverOutcome.Defeat => "You have been defeated.", _ => "The game is a draw.",
    };

    public static void Build(NativePane pane, GameOverPanelInfo info, GameOverScreenRenderer.Tables tables, bool ejects, int? countdown,
        IReadOnlyList<Chat> chat, NativeListWindow list, Action<GameOverTablesLayout.PlayerColumn> sortPlayers,
        Action<GameOverTablesLayout.SideColumn> sortSides, Action back, string backKey, Action? newMatch = null)
    {
        pane.Picture(Back, 0, 0, Width, Height, keyed: false);
        pane.Write(TitleOf(info.Outcome), 100, 0, Title, NativeFont.PromptFont, 600, NativePane.Align.Center, size: 24f / 18f);
        pane.Write(info.Reason.Replace('\n', ' '), 100, 28, Color.White, NativeFont.PromptFont, 600, NativePane.Align.Center);
        if (countdown is { } left) pane.Write(left >= 60 ? $"{left / 60}:{left % 60:00}" : $"{left}", 700, 28, Color.White, NativeFont.PromptFont, 90, NativePane.Align.Right);

        int State(bool chosen, bool reverse) => chosen ? reverse ? 2 : 1 : 0;
        pane.Header(ejects ? "headerendplayersejectsbmp" : "headerendplayersbmp", 99, 55, 28, 12, PlayerHeading,
            i => State(i > 0 && i == (int)tables.PlayerSort.Column, !tables.PlayerSort.Reverse), i => sortPlayers((GameOverTablesLayout.PlayerColumn)i));
        pane.List(list, 91, 83, 570, ListRow * ListRows, ListRow, tables.PlayerRows.Count, -1, (i, y) =>
        {
            var r = tables.PlayerRows[i];
            // The original's list shows the row that was clicked; the port marks the player's own.
            if (tables.OwnName is { Length: > 0 } own && r.Name == own) pane.Fill(91, y, 570, ListRow, NativePane.Chosen);
            void Cell(int column, string text) => pane.Write(text, 91 + PlayerColumns[column] + 2, y, Color.White);
            pane.Write($"{r.Position}", 93, y, r.Position > 1 ? NativePane.Dimmed : Color.White);
            pane.Write(r.Name, 91 + PlayerColumns[0] + 4, y, tables.SideColors.TryGetValue(r.SideId, out var ink) ? ink : Color.White,
                r.Commander ? NativeFont.SmallBoldFont : NativeFont.SmallFont, PlayerColumns[1] - PlayerColumns[0] - 4);
            pane.Write(r.RankName, 91 + PlayerColumns[1] + 2, y, Color.White, w: PlayerColumns[2] - PlayerColumns[1] - 3);
            Cell(2, $"{r.BaseKills}");
            Cell(3, $"{r.BaseCaptures}");
            Cell(4, $"{r.Score}");
            Cell(5, $"{r.Assists}");
            Cell(6, $"{r.Kills}");
            Cell(7, $"{r.DeathsOrEjections}");
            Cell(8, r.TimePlayed);
        }, _ => { });
        pane.ScrollBar(673, 82, 169, list);

        pane.Header("headerendteambmp", 99, 288, 28, 12, SideColumns,
            i => State(i > 0 && i == (int)tables.SideSort.Column, !tables.SideSort.Reverse), i => sortSides((GameOverTablesLayout.SideColumn)i));
        for (int i = 0; i < Math.Min(6, tables.SideRows.Count); i++)
        {
            var r = tables.SideRows[i];
            int y = 316 + ListRow * i;
            void Cell(int column, short value) => pane.Write($"{value}", 91 + SideColumns[column] + 2, y, Color.White);
            pane.Write($"{r.Position}", 93, y, r.Position > 1 ? NativePane.Dimmed : Color.White);
            pane.Write(r.Name, 91 + SideColumns[0] + 2, y, tables.SideColors.TryGetValue(r.SideId, out var ink) ? ink : Color.White,
                w: SideColumns[1] - SideColumns[0] - 2);
            Cell(1, r.BaseKills);
            Cell(2, r.BaseCaptures);
            Cell(3, r.Flags);
            Cell(4, r.Artifacts);
            Cell(5, r.Kills);
            Cell(6, r.Deaths);
        }

        pane.Picture("gameoverchatbmp", 88, 415, 612, 136);
        for (int i = 0; i < chat.Count; i++) pane.Write(chat[i].Text, 91, 443 + 13 * i, chat[i].Ink, w: 588);
        pane.Button("btngamelobbybmp", 20, 560, 116, 32, back);
        if (newMatch is not null)
        {
            bool over1 = pane.Over(150, 566, 180, 20);
            pane.Write("Play another match", 150, 568, over1 ? Color.White : Title, NativeFont.PromptFont, 180);
            pane.Click(150, 566, 180, 20, newMatch);
        }
        string hint = pane.Over(20, 560, 116, 32) ? "Return to the game lobby" : $"{backKey}: return to the game lobby";
        int over = Column(pane, 99, 55, 196, PlayerHeading);
        if (over >= 0) hint = PlayerHints[over];
        else if ((over = Column(pane, 99, 288, 114, SideColumns)) >= 0) hint = SideHints[over];
        pane.Paragraph(hint, 550, 560, 200, 40, 13, Color.White, NativeFont.MedVerdana);
    }

    private static int Column(NativePane pane, int x, int y, int h, int[] columns)
    {
        if (!pane.Over(x, y, columns[^1], h)) return -1;
        return Array.FindIndex(columns, right => pane.Pointer!.Value.X < x + right);
    }
}
