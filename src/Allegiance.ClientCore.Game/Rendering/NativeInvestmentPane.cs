using Allegiance.Core.Model;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the investment pane as the original made it: PurchasesPaneImpl (WinTrek/loadout.cpp:578-800), its items
/// (PartListItem, :276-560) and the box that explains the chosen one (PartInfoPaneImpl, :1412-1500).</summary>
internal static class NativeInvestmentPane
{
    /// <summary>One item. <paramref name="Paid"/> and <paramref name="Built"/> in percent.</summary>
    internal readonly record struct Item(string Model, string Name, string Price, int Paid, int Built, bool CanBuy, string Status, string Time,
        IReadOnlyList<string> Missing);
    internal readonly record struct Detail(string Name, int Price, uint Seconds, string Text);
    internal sealed record Actions(Action<int> Tab, Action<int> Choose, Action Invest, Action ShowAll, Action ShowComplete, Action Close);

    /// <summary>The picture is 438 high; the port adds a line for its funding keys.</summary>
    public const int Width = 450, Height = 454, PictureHeight = 438;
    /// <summary><c>SideRight(-490,-265)</c>, dialog.mdl:5365-5371.</summary>
    public const int X = -490, Y = -265;
    public const string Back = "conpurchbmp";
    // loadout.cpp:632-705: a column at (17,9) with three empty rows first.
    private static readonly (string Art, int Y, int H)[] Tabs =
    [
        ("btndronesbmp", 12, 24), ("btnstarbasebmp", 36, 27), ("btnordnancebmp", 64, 24),
        ("btnelectronicsbmp", 89, 24), ("btnresearchbmp", 114, 24), ("btnshipyardbmp", 139, 26),
    ];
    private const int ListX = 227, ListY = 9, ListW = 203, ListH = 432, RowH = 72;
    private static readonly Color InfoName = new(64, 70, 255), InfoText = new(180, 180, 180);
    // loadout.cpp:480-516: half strength over the picture; the blend is premultiplied.
    private static readonly Color Built = new(0f, .5f, 0f, .5f), Paid = new(.5f, .5f, 0f, .5f), Red = new(.5f, 0f, 0f, .5f);

    public static NativePlace Place(float viewW, float viewH) => NativePlace.Side(true, X, Y - (Height - PictureHeight), Width, Height, viewW, viewH);

    public static void Build(NativePane pane, IReadOnlyList<Item> items, int cursor, NativeListWindow list, int tab, Func<int, bool> tabOpen,
        Detail? detail, bool canInvest, bool showAll, bool showComplete, string money, string line, Actions act)
    {
        pane.Picture(Back, 0, 0, Width, PictureHeight, keyed: false);
        for (int i = 0; i < Tabs.Length; i++)
        {
            int group = i;
            pane.Button(Tabs[i].Art, 17, Tabs[i].Y, 180, Tabs[i].H, () => act.Tab(group), tabOpen(i), on: i == tab);
        }
        if (detail is { } d)
        {
            pane.Picture("conpartinfobmp", 17, 165, 180, 151);
            pane.Write(d.Name, 32, 175, InfoName, NativeFont.SmallBoldFont, 160);
            pane.Write($"Cost:           ${d.Price}", 30, 192, InfoText);
            pane.Write($"Time:          {d.Seconds} Sec.", 30, 204, InfoText);
            pane.Paragraph(d.Text, 30, 226, 154, 88, 12, InfoText);
        }
        pane.List(list, ListX, ListY, ListW, ListH, RowH, items.Count, cursor, (i, y) => Draw(pane, items[i], y, i == cursor), act.Choose);
        pane.Button("btnclosepanebmp", ListX + ListW, ListY, 16, 16, act.Close);
        pane.ScrollBar(ListX + ListW, ListY + 16, ListH - 24, list);
        pane.Button("conbtninvestbmp", 63, 315, 90, 32, act.Invest, canInvest);
        pane.Button("btnshowallbmp", 30, 360, 0, 0, act.ShowAll, on: showAll, faces: 8);
        pane.Button("btnshowcpltbmp", 30, 375, 0, 0, act.ShowComplete, on: showComplete, faces: 8);
        pane.Picture("creditboxbmp", 33, 395, 154, 43);
        pane.Write(money, 33, 410, Color.White, NativeFont.SmallBoldFont, 142, NativePane.Align.Right);
        if (line.Length == 0) return;
        pane.Fill(0, PictureHeight, Width, Height - PictureHeight, Color.Black * 0.75f);
        pane.Write(line, 6, PictureHeight + 1, HudInk.CortText, w: Width - 10);
    }

    // PartListItem::DrawItem, DrawShade and DrawText, loadout.cpp:276-600.
    private static void Draw(NativePane pane, Item item, int y, bool chosen)
    {
        const int x = ListX;
        pane.Picture($"i{item.Model.ToLowerInvariant()}bmp", x + 10, y + 2, keyed: false);
        if (chosen) pane.Picture("investhighlightbmp", x + 10, y + 2);
        pane.Picture("conshadebracketsbmp", x, y);
        int full = ListW - 23, h = RowH - 13;
        if (item.Built == 0 && !item.CanBuy) pane.Fill(x + 8, y + 2, full, h, Red);
        else
        {
            int built = full * Math.Clamp(item.Built, 0, 100) / 100, paid = full * Math.Clamp(item.Paid, 0, 100) / 100;
            pane.Fill(x + 8, y + 2, built, h, Built);
            pane.Fill(x + 8 + built, y + 2, paid - built, h, Paid);
        }
        void Text(string text, int dx, int dy, NativeFont font = NativeFont.SmallFont, int w = 0) =>
            pane.Write(text, x + dx, y + dy, Color.White, font, w, shadow: true);
        Text(item.Price, 147, 1);
        Text(item.Status, 11, 42);
        Text(item.Name, 11, 1, w: 134);
        if (item.Missing.Count == 0)
        {
            if (!item.CanBuy) Text("obsolete", 16, 10, NativeFont.SmallBoldFont);
            else Text(item.Time, 16, 19);
            return;
        }
        for (int i = 0; i < Math.Min(5, item.Missing.Count); i++) Text(item.Missing[i], 16, 10 + 9 * i);
        if (item.Missing.Count > 5) Text("......", 156, 46);
    }

    /// <summary>What still has to be bought before this can be: <c>PartListItem::BuildPrereqList</c>, loadout.cpp:78-168. Empty for something
    /// that can be bought and for something that is out of date.</summary>
    public static IReadOnlyList<InvestmentBucket> Missing(StaticCore core, InvestmentBucket wanted, TechTreeBitMask techs,
        IReadOnlyList<InvestmentBucket> all, Func<InvestmentBucket, bool> complete, Func<InvestmentBucket, bool> open)
    {
        byte[]? Required(InvestmentBucket b) => b.ItemType switch
        {
            BucketItemType.BitDevelopment => core.Developments.TryGetValue(b.DevelopmentId, out var d) ? d.TtbmRequired : null,
            BucketItemType.BitStationType => core.StationTypes.TryGetValue(b.StationTypeId, out var s) ? s.TtbmRequired : null,
            BucketItemType.BitDroneType => core.DroneTypes.TryGetValue(b.DroneTypeId, out var d) ? d.TtbmRequired : null,
            _ => null,
        };
        byte[]? Effects(InvestmentBucket b) => b.ItemType switch
        {
            BucketItemType.BitDevelopment => core.Developments.TryGetValue(b.DevelopmentId, out var d) ? d.TtbmEffects : null,
            BucketItemType.BitStationType => core.StationTypes.TryGetValue(b.StationTypeId, out var s) ? s.TtbmEffects : null,
            BucketItemType.BitDroneType => core.DroneTypes.TryGetValue(b.DroneTypeId, out var d) ? d.TtbmEffects : null,
            _ => null,
        };
        if (Required(wanted) is not { } required) return [];
        var side = techs.ToBytes();
        var lacks = new byte[required.Length];
        for (int i = 0; i < lacks.Length; i++) lacks[i] = (byte)(required[i] & ~side[i]);
        static bool Meets(byte[] a, byte[] b) { for (int i = 0; i < a.Length; i++) if ((a[i] & b[i]) != 0) return true; return false; }

        var result = new List<InvestmentBucket>();
        var remain = (byte[])lacks.Clone();
        foreach (var b in all)
        {
            if (complete(b) || !open(b) || Effects(b) is not { } effects || !Meets(effects, lacks)) continue;
            for (int i = 0; i < remain.Length; i++) remain[i] &= (byte)~effects[i];
            result.Add(b);
        }
        // A station that only follows on another one in the list says nothing new (:119-141).
        result.RemoveAll(later => later.ItemType == BucketItemType.BitStationType && result.Any(first =>
            first.Id != later.Id && first.ItemType == BucketItemType.BitStationType
            && core.StationTypes[first.StationTypeId].SuccessorStationTypeId == later.StationTypeId));
        // Something only a certain kind of base has (:142-167).
        if (result.Count == 0 && remain.Any(b => b != 0) && wanted.ItemType != BucketItemType.BitDevelopment)
            foreach (var b in all)
                if (b.Id != wanted.Id && b.ItemType == BucketItemType.BitStationType
                    && core.StationTypes.TryGetValue(b.StationTypeId, out var station) && Meets(station.TtbmLocal, remain)) result.Add(b);
        return result;
    }
}
