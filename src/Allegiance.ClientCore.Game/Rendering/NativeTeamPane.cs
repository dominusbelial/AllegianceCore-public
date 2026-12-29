using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the team pane as the original made it, small and large: Artwork/teampane.mdl, painted by WinTrek/teampane.cpp
/// (PlayerPainter :108-245, TeamPainter :248-420, TeamPanelPainter :423-500, ExpandedPlayerPainter :1757-1955).</summary>
internal static class NativeTeamPane
{
    /// <summary>One team. <paramref name="Id"/> chooses the picture of its tab.</summary>
    internal readonly record struct Side(short Id, string Name, string Players, string CivIcon);

    /// <summary>One pilot. <paramref name="Money"/> is null where the original shows none: drones and other teams.</summary>
    internal readonly record struct Pilot(string Name, string Rank, short Kills, short Deaths, string Sector, string HullIcon, string Wing,
        string? Money, string? OrderIcon, bool Docked, bool Leader, bool Asks);

    internal sealed record Actions(Action<int> Tab, Action<int> Choose, Action<TeamPaneSort.Key> Sort, Action<string> Press, Action Wing,
        Action Resize, Action Close);

    /// <summary><c>SideRight(-750,-150)</c>, dialog.mdl:5364-5365: both sizes hang from the same point.</summary>
    public const int X = -750, Y = -150;
    /// <summary>The port's line with the vote and its keys, below the picture.</summary>
    public const int Foot = 18;
    public const int LargeWidth = 709, LargeHeight = 393, SmallWidth = 215, SmallHeight = 400;
    public const string LargeBack = "eteampane.png", SmallBack = "teampanebmp";
    private const string Heading = "eteampaneheader.png";
    private static readonly int[] Columns = [129, 158, 202, 294, 333, 405, 457, 490];
    // teampane.mdl:12: the name and the kills; the other columns of the small pane have no width.
    private static readonly int[] SmallColumns = [118, 167];
    private static readonly string[] Colours = ["yellow", "blue", "purple", "green", "red", "white"];
    // teampane.cpp:153, :1830.
    private static readonly Color InBase = new(0.617f, 0f, 0.156f);

    public static NativePlace Place(bool small, float viewW, float viewH) => small
        ? NativePlace.Side(true, X, Y - Foot, SmallWidth, SmallHeight + Foot, viewW, viewH)
        : NativePlace.Side(true, X, Y - Foot, LargeWidth, LargeHeight + Foot, viewW, viewH);

    /// <summary>The plate behind a faction's emblem, teampane.cpp:455-484.</summary>
    internal static string Icon(short side) => side >= 0 && side < Colours.Length ? $"iconteam{Colours[side]}bmp" : "";
    private static string Tab(short side) => side >= 0 && side < Colours.Length ? $"btnteam{Colours[side]}bmp" : "btnteamlobbybmp";

    public static void Large(NativePane pane, IReadOnlyList<Side> sides, int shown, IReadOnlyList<Pilot> pilots, int cursor,
        NativeListWindow list, TeamPaneSort.Key sort, bool canGive, bool canStop, string foot, Actions act)
    {
        pane.Picture(LargeBack, 0, 0, LargeWidth, LargeHeight);
        for (int i = 0; i < sides.Count && i < 7; i++)
        {
            int tab = i, y = 160 + 18 * i;
            Name(pane, sides[i], 5, y, chosen: i == shown);
            pane.Click(5, y, 163, 18, () => act.Tab(tab));
        }
        if (shown >= 0 && shown < sides.Count)
        {
            var side = sides[shown];
            Name(pane, side, 5, 112, chosen: false);
            if (Icon(side.Id) is { Length: > 0 } icon) pane.Picture(icon, 100, 12);
            if (side.CivIcon.Length > 0) pane.Picture(side.CivIcon, 102, 14);
        }
        pane.Header(Heading, 175, 90, 47, 4, Columns, i => i == (int)sort ? 1 : 0, i => act.Sort((TeamPaneSort.Key)i));
        const int left = 180;
        pane.List(list, left, 153, 446, 180, 14, pilots.Count, cursor, (i, y) =>
        {
            var p = pilots[i];
            if (i == cursor) pane.Fill(left, y, 446, 14, NativePane.Chosen);
            var (font, ink) = p.Docked ? (NativeFont.SmallBoldFont, InBase) : (NativeFont.SmallFont, Color.White);
            if (p.OrderIcon is { } order) pane.Picture(order, left + Columns[6] + 2, y - 1, h: 15);
            if (p.Leader) pane.Picture("iconleaderbmp", left, y, 16, 14);
            pane.Write(p.Name, left + 17, y + 1, ink, font, 103);
            pane.Write(p.Wing, left + Columns[4] + 2, y + 1, ink, font);
            pane.Write(p.Rank, left + Columns[0] + 2, y + 1, ink, font);
            pane.Write(p.Deaths.ToString(), left + Columns[1] + 27, y + 1, ink, font);
            pane.Write(p.Kills.ToString(), left + Columns[1] + 2, y + 1, ink, font);
            pane.Write(p.Sector, left + Columns[2] + 2, y, ink, font, Columns[3] - Columns[2] - 2);
            if (p.HullIcon.Length > 0) pane.Picture(p.HullIcon, left + Columns[3] + 10, y - 1, h: 15);
            if (p.Money is { } money) pane.Write(money, left + Columns[5] + 2, y + 1, ink, font);
        }, act.Choose);
        pane.ScrollBar(677, 150, 175, list);
        bool chosen = cursor >= 0 && cursor < pilots.Count, asks = chosen && pilots[cursor].Asks;
        pane.Button("btndonate.png", 18, 343, 110, 32, () => act.Press("InvestAutoDonate"), chosen && canGive);
        if (canStop) pane.Button("btnstopdonate.png", 18, 313, 110, 32, () => act.Press("InvestToggleDonate"), chosen);
        pane.Button("btninvestnew.png", 130, 343, 110, 32, () => act.Press("InvestDonate"), chosen && canGive);
        pane.Button(asks ? "btnaccept.png" : "btntakemeto.png", 242, 343, 110, 32, () => act.Press("TeamPaneAct"), chosen);
        // The port has no vote or command to throw a pilot out of the team.
        pane.Button("btnboot.png", 354, 343, 110, 32, () => { }, false);
        pane.Button("btnchangewing2.png", 466, 343, 110, 32, act.Wing, faces: 2);
        pane.Button("btnclosepanebmp", 677, 87, 16, 16, act.Close);
        pane.Button("btncollapseteampane.png", 677, 107, 16, 16, act.Resize);
        Below(pane, foot, LargeWidth, LargeHeight);
    }

    public static void Small(NativePane pane, IReadOnlyList<Side> sides, int shown, IReadOnlyList<Pilot> pilots, int cursor,
        NativeListWindow list, TeamPaneSort.Key sort, string foot, Actions act)
    {
        pane.Picture(SmallBack, 0, 0, SmallWidth, SmallHeight, keyed: false);
        pane.Picture("strteambmp", 10, 8);
        if (shown >= 0 && shown < sides.Count)
        {
            // The team's own colour behind its name (GetSideUIColor, teampane.cpp:514-541).
            pane.Fill(50, 10, 109, 12, SideInk(sides[shown].Id));
            pane.Write(sides[shown].Name, 52, 10, Color.White, w: 105);
        }
        void Next() => act.Tab(sides.Count == 0 ? 0 : (shown + 1) % sides.Count);
        pane.Click(50, 8, 109, 16, Next);
        pane.Button("btncdownarrowbmp", 159, 8, 16, 16, Next);
        pane.Button("btnclosepanebmp", 188, 8, 16, 16, act.Close);
        pane.Button("btnexpandbmp", 188, 28, 16, 16, act.Resize);
        pane.Header("teampaneheaderbmp", 14, 44, 47, 4, SmallColumns,
            i => sort == (i == 0 ? TeamPaneSort.Key.Name : TeamPaneSort.Key.Kills) ? 1 : 0,
            i => act.Sort(i == 0 ? TeamPaneSort.Key.Name : TeamPaneSort.Key.Kills));
        const int left = 13;
        pane.List(list, left, 104, 160, 225, 28, pilots.Count, cursor, (i, y) =>
        {
            var p = pilots[i];
            if (i == cursor) pane.Fill(left, y, 160, 28, NativePane.Chosen);
            if (p.Leader) pane.Picture("iconleaderbmp", left, y + 1, 16, 14);
            pane.Write(p.Name, left + 17, y + 2, p.Docked ? InBase : Color.White, p.Docked ? NativeFont.SmallBoldFont : NativeFont.SmallFont, 102);
            pane.Write(p.Kills.ToString(), left + 120, y + 2, Color.White);
            pane.Write(p.Deaths.ToString(), left + 143, y + 2, Color.White);
            if (p.Money is { } money) pane.Write("$: " + money, left + 19, y + 14, Color.White);
        }, act.Choose);
        pane.ScrollBar(183, 109, 220, list);
        bool chosen = cursor >= 0 && cursor < pilots.Count, asks = chosen && pilots[cursor].Asks;
        pane.Button(asks ? "btnaccept.png" : "btntakemeto.png", 41, 338, 110, 32, () => act.Press("TeamPaneAct"), chosen);
        Below(pane, foot, SmallWidth, SmallHeight);
    }

    private static void Name(NativePane pane, Side side, int x, int y, bool chosen)
    {
        pane.Picture(Tab(side.Id), x, y, 163, 18);
        if (chosen) pane.Picture("arrowbmp", x + 157, y);
        pane.Write(side.Name, x + 1, y + 2, Color.White, w: 104);
        pane.Write(side.Players, x + 115, y + 2, Color.White);
    }

    private static void Below(NativePane pane, string text, int width, int top)
    {
        if (text.Length == 0) return;
        pane.Fill(0, top, width, Foot, Color.Black * 0.75f);
        pane.Write(text, 6, top + 2, HudInk.CortText, w: width - 10);
    }

    internal static Color SideInk(short side) => side switch
    {
        0 => new(152, 108, 15), 1 => new(11, 26, 119), 2 => new(130, 15, 103), 3 => new(27, 143, 16), 4 => new(146, 13, 18),
        5 => new(57, 207, 132), _ => new(131, 131, 140),
    };
}
