using Allegiance.ClientCore.State;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the game state as the original made it: a heading, a tile for each way to win and the clock (effect/gamestate.cpp:46-255;
/// what the tiles say: WinTrek.cpp:1566-1684, :1986-2098). Its place: dialog.mdl:5048-5060, :5362.</summary>
internal static class NativeGameStatePane
{
    internal readonly record struct Row(string Rank, string Name, Color Ink, IReadOnlyList<string> Values);

    /// <summary>One way to win. <paramref name="Rule"/> is empty for the kills when they do not decide the match.</summary>
    internal readonly record struct Tile(string Art, string Rule, IReadOnlyList<Row> Rows);

    /// <summary>One team or one pilot with what the tiles count.</summary>
    internal readonly record struct Entry(string Name, Color Ink, bool Mine, int Conquest, int Territory, int Artifacts, int Flags,
        int Kills, int Ejects, int Deaths);

    public const int Width = 332, Bar = 25, Title = 33, Line = 14;
    public const string Head = "gamestateheaderbmp", FootArt = "gamestatefooterbmp";
    // gamestate.cpp:226-242.
    private static readonly Color Light = Color.White, Back = new(13, 13, 13);

    public static int Height(IReadOnlyList<Tile> tiles) => 2 * Bar + 1 + tiles.Sum(TileHeight);

    // Title, the rule and the rows in a border of 1 above and below, a border of 1 around it all, and the white line under it.
    private static int TileHeight(Tile t) => 2 + Title + 2 + Line * (1 + t.Rows.Count) + 1;

    public static NativePlace Place(int height, float viewW, float viewH) =>
        NativePlace.Side(false, 36, 33 - height / 2, Width, height, viewW, viewH);

    /// <summary>The best team and the own one, then the best pilot and the player: FillWinCondition, WinTrek.cpp:1986-2098.</summary>
    public static IReadOnlyList<Row> Rank(IReadOnlyList<Entry> all, Func<Entry, Entry, bool> greater, Func<Entry, IReadOnlyList<string>> values)
    {
        int mine = -1;
        for (int i = 0; i < all.Count; i++) if (all[i].Mine) { mine = i; break; }
        Entry? top = null;
        int rank = 1;
        for (int i = 0; i < all.Count; i++)
        {
            if (i == mine) continue;
            if (top is not { } best || greater(all[i], best)) top = all[i];
            if (mine >= 0 && greater(all[i], all[mine])) rank++;
        }
        Row Of(int place, Entry e) => new($"#{place}", e.Name, e.Ink, values(e));
        if (mine < 0) return top is { } only ? [Of(1, only)] : [];
        if (top is not { } other) return [Of(1, all[mine])];
        return rank == 1 ? [Of(1, all[mine]), Of(2, other)] : [Of(1, other), Of(rank, all[mine])];
    }

    public static IReadOnlyList<Tile> Tiles(MissionParamsMsg? rules, IReadOnlyList<Entry> sides, IReadOnlyList<Entry> pilots, int sectors)
    {
        var tiles = new List<Tile>();
        if (rules is { IGoalConquestPercentage: > 0 and var share })
            tiles.Add(new("wctitleconquestbmp", share == 100 ? "1st team to own all of the starbases wins" : $"1st team to own {share}% of the starbases wins",
                Rank(sides, (a, b) => a.Conquest > b.Conquest, e => [$"{e.Conquest}% owned"])));
        if (rules is { IGoalTerritoryPercentage: not 100 and var part })
            tiles.Add(new("wctitleterritorybmp", $"1st team to own {(50 + sectors * part) / 100} sectors wins",
                Rank(sides, (a, b) => a.Territory > b.Territory, e => [e.Territory == 1 ? "1 sector owned" : $"{e.Territory} sectors owned"])));
        // The original reads the progress of the reinforcements from the team's own purchases; a client knows only its own team's.
        if (rules is { FGoalTeamMoney: not 0f }) tiles.Add(new("wctitleprosperitybmp", "First team to purchase reinforcements wins", []));
        if (rules is { NGoalArtifactsCount: > 0 and var relics })
            tiles.Add(new("wctitleartifactsbmp", $"First team to own {relics} artifacts wins",
                Rank(sides, (a, b) => a.Artifacts > b.Artifacts, e => [$"{e.Artifacts} owned"])));
        if (rules is { NGoalFlagsCount: > 0 and var flags })
            tiles.Add(new("wctitlecapturebmp", $"First team to capture {flags} flags wins",
                Rank(sides, (a, b) => a.Flags > b.Flags, e => [$"{e.Flags} captured"])));
        static bool Better(Entry a, Entry b) => a.Kills == b.Kills ? a.Deaths < b.Deaths : a.Kills > b.Kills;
        static IReadOnlyList<string> Counts(Entry e) => [$"{e.Kills} kills", $"{e.Ejects} ejects", $"{e.Deaths} deaths"];
        int limit = rules?.NGoalTeamKills ?? 0;
        tiles.Add(new(limit != 0 ? "wctitledeathmatchbmp" : "wctitledeathsbmp", limit != 0 ? $"1st team to kill {limit} ships wins" : "",
            [.. Rank(sides, Better, Counts), .. Rank(pilots, Better, Counts)]));
        return tiles;
    }

    /// <summary><paramref name="measure"/>: how wide a text is in the small font. A column is as wide as its widest text and 4
    /// (effect/efimage.cpp:343-372).</summary>
    public static void Build(NativePane pane, IReadOnlyList<Tile> tiles, string clock, Func<string, float> measure, Action close)
    {
        pane.Fill(0, Bar, Width, pane.Height - 2 * Bar, Light);
        pane.Fill(1, Bar + 1, Width - 2, pane.Height - 2 * Bar - 1, Back);
        pane.Picture(Head, 0, 0, Width, Bar);
        int y = Bar + 1;
        foreach (var tile in tiles)
        {
            pane.Picture(tile.Art, 1, y + 1);
            int text = y + 1 + Title + 1;
            pane.Write(tile.Rule, 4, text, Color.White, w: Width - 8);
            var columns = tile.Rows.Select(r => (string[])[r.Rank, r.Name, .. r.Values]).ToList();
            float x = 4f;
            for (int c = 0; columns.Count > 0 && c < columns[0].Length; c++)
            {
                for (int r = 0; r < columns.Count; r++)
                    pane.Write(columns[r][c], (int)x, text + Line * (r + 1), tile.Rows[r].Ink, w: Math.Max(1, Width - 4 - (int)x));
                x += columns.Max(r => measure(r[c])) + 4f;
            }
            y += TileHeight(tile);
            pane.Fill(0, y - 1, Width, 1, Light);
        }
        pane.Picture(FootArt, 0, pane.Height - Bar, Width, Bar);
        pane.Write(clock, 50, pane.Height - Bar + 3, Color.White);
        pane.Button("btnclosepanebmp", Width - 23, 4, 16, 16, close);
    }
}
