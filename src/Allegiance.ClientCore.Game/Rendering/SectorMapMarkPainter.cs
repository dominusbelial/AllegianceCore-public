using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NumericsVec2 = System.Numerics.Vector2;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// SM1 — draws the <see cref="SectorMapMarks"/> over the finished map, small or expanded, in native's order: the order, then the
/// ripcord, teleport or build mark, then the ships (<c>WinTrek/sectormap.cpp:1101-1265</c>). Native keeps a place for each round the
/// sector (chat above, order left, ripcord below, ships right), and so do both looks.
/// </summary>
internal sealed class SectorMapMarkPainter(SpriteBatch batch, Texture2D white, MdlTexture2D? icons, GraphicsDevice? device) : IDisposable
{
    /// <summary>One turn of the light on a ripcord ring.</summary>
    public const int SweepMs = 2600;
    /// <summary>How long a plate stays lit after its number changed.</summary>
    public const int PulseMs = 700;
    /// <summary>Native's <c>nMaxPop</c> (<c>WinTrek/sectormap.cpp:1230</c>).</summary>
    public const int NativeMaxShips = 7;

    private readonly SectorMapShapes? _shapes = device is null ? null : new(device);
    private Func<short, Color?>? _ownerColor;
    private readonly List<Rectangle> _taken = [];   // blocks of this picture so far
    private readonly Color[] _colors = new Color[SectorMapMarks.MaxSides];

    /// <summary>The map being drawn.</summary>
    public readonly record struct Map(IReadOnlyList<StarmapLayout.ClusterSite> Sites, StarmapLayout Layout, bool Mini, bool FlashOn,
        MinimapLayout.Bounds Panel, IReadOnlyList<MinimapLayout.Label>? Labels, int ScreenHeight);

    /// <summary>Look <c>a</c>: the rings, inside the map's own batch and before the sectors, so that no ring crosses a name or an owner's
    /// colour.</summary>
    public void DrawRings(in SectorMapMarkFrame frame, IReadOnlyList<StarmapLayout.ClusterSite> sites, StarmapLayout layout, bool mini)
    {
        if (frame.Look == SectorMapLook.Classic || _shapes is null) return;
        for (int i = 0; i < sites.Count; i++)
            if (layout.TryGetPoint(sites[i].Id, out var point))
                DrawReach(frame.Marks, frame.Marks.Reach(sites[i].Id), (int)MathF.Round(point.X), (int)MathF.Round(point.Y), Radius(mini));
    }

    private static int Radius(bool mini) => mini ? 9 : 14;   // clear of the owner's ring

    /// <summary>Call first: settles the teams' colours. With the colour-blind palette the owners' rings of the map take the same ones.</summary>
    public Func<short, Color?>? Prepare(in SectorMapMarkFrame frame, Func<short, Color?>? ownerColor)
    {
        SectorMapColors.Resolve(frame.Marks, frame.ColorBlindSafe, adjust: frame.Look != SectorMapLook.Classic, _colors);
        return frame.ColorBlindSafe && ownerColor is not null ? _ownerColor ??= side => (uint)side < _colors.Length ? _colors[side] : null : ownerColor;
    }

    public void Draw(in SectorMapMarkFrame frame, in Map map)
    {
        bool classic = frame.Look == SectorMapLook.Classic || _shapes is null;
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, classic ? SamplerState.PointClamp : SamplerState.LinearClamp);
        try
        {
            if (classic) DrawClassic(frame.Marks, map);
            else DrawPlates(frame.Marks, map);
        }
        finally { batch.End(); }
    }

    // ── classic ─────────────────────────────────────────────────────────

    /// <summary>Whole screen pixels per pixel of native's pictures. Native's sector is 8 pixels wide, that of the small map as well, that
    /// of the expanded map twice as wide.</summary>
    public static int ClassicScale(bool mini, int screenHeight) => (mini ? 1 : 2) * Math.Max(1, (int)MathF.Round(screenHeight / 1080f));

    public static string? OrderPicture(SectorOrderMark mark) => mark switch
    {
        SectorOrderMark.Accepted => "sectortargetbmp",
        SectorOrderMark.Queued => "sectorqueuedbmp",
        _ => null,
    };

    /// <summary>Native's picture for the mark; the chosen sector changes between two (<c>WinTrek/sectormap.cpp:1110-1172</c>).</summary>
    public static string? ReachPicture(SectorReachMark mark, bool flashOn) => mark switch
    {
        SectorReachMark.Pickable or SectorReachMark.Ship => "sectorripcordbmp",
        SectorReachMark.Station => "sectorripcordstationbmp",
        SectorReachMark.ChosenShip => flashOn ? "sectorripcordtargetbmp" : "sectorripcordbmp",
        SectorReachMark.ChosenStation => flashOn ? "sectorripcordstationtargetbmp" : "sectorripcordstationbmp",
        _ => null,
    };

    private void DrawClassic(SectorMapMarks marks, in Map map)
    {
        int k = ClassicScale(map.Mini, map.ScreenHeight);
        for (int i = 0; i < map.Sites.Count; i++)
        {
            short id = map.Sites[i].Id;
            if (!map.Layout.TryGetPoint(id, out var point)) continue;
            int x = (int)point.X, y = (int)point.Y;
            var order = marks.Order(id);
            var reach = marks.Reach(id);
            // The small map writes some names too; there the mark changes sides only if a name is in its place.
            bool above = !map.Mini || reach != SectorReachMark.None && Names(map, x - 3 * k, y + 5 * k, 6 * k, 5 * k) > 0;
            if (OrderPicture(order) is { } orderPicture && !Picture(orderPicture, x, y, k, above: false))
                Block(x - 8 * k, y - 2 * k, 3 * k, 4 * k, order == SectorOrderMark.Accepted ? new(0, 252, 0) : new(0, 124, 0));
            if (ReachPicture(reach, map.FlashOn) is { } reachPicture && !Picture(reachPicture, x, y, k, above))
                // Without the artwork (the browser): a bar beside the sector, two for a station, brighter when chosen.
                for (int bar = 0; bar < (reach is SectorReachMark.Station or SectorReachMark.ChosenStation ? 2 : 1); bar++)
                    Block(x - 3 * k, !above ? y + (6 + 3 * bar) * k : y - (8 + 3 * bar) * k, 6 * k, 2 * k,
                        map.FlashOn && reach >= SectorReachMark.ChosenShip ? new(248, 0, 0) : new(160, 0, 0));
            DrawDots(marks, id, x, y, k, map.Mini);
        }
    }

    // WinTrek/sectormap.cpp:1223-1262: two pixels high, one pixel a ship, a gap after every second ship.
    private void DrawDots(SectorMapMarks marks, short id, int x, int y, int k, bool mini)
    {
        int present = 0;
        for (int side = 0; side < SectorMapMarks.MaxSides; side++) if (marks.Count(id, side) > 0) present++;
        if (present == 0) return;
        int rowY = y - (present * 3 - 1) / 2 * k;
        x = Math.Max(x + 6 * k, x + Radius(mini) + 1);   // native's 6 pixels, or beside the wider ring of this map
        for (int side = 0; side < SectorMapMarks.MaxSides; side++)
        {
            int ships = Math.Min(NativeMaxShips, marks.Count(id, side));
            if (ships == 0) continue;
            for (int dot = 0; ships > 0; dot++, ships -= 2)
                Block(x + dot * 3 * k, rowY, Math.Min(ships, 2) * k, 2 * k, _colors[side]);
            rowY += 3 * k;
        }
    }

    /// <summary>How far the word above the current sector of the expanded map moves up to leave room for native's mark, which reaches
    /// ten of its pixels from the middle of the sector.</summary>
    public static float RoomAbove(in SectorMapMarkFrame? frame, short sector, int screenHeight) =>
        frame is { Look: SectorMapLook.Classic } classic && classic.Marks.Reach(sector) != SectorReachMark.None
            ? 10 * ClassicScale(mini: false, screenHeight) - 7 : 0f;

    // Native's ripcord marks stand below the sector. This port's expanded map writes the sector's name there, which native's does not,
    // so on that map they stand above it, mirrored. (MdlTexture2D loads pictures upside down, as the scene needs them.)
    private bool Picture(string stem, int x, int y, int k, bool above)
    {
        if (icons?.Get(stem) is not { } picture) return false;
        batch.Draw(picture, new Rectangle(x - picture.Width * k / 2, y - picture.Height * k / 2, picture.Width * k, picture.Height * k), null,
            Color.White, 0f, Vector2.Zero, above ? SpriteEffects.None : SpriteEffects.FlipVertically, 0f);
        return true;
    }

    private void Block(int x, int y, int width, int height, Color color) => batch.Draw(white, new Rectangle(x, y, width, height), color);

    // ── look a ──────────────────────────────────────────────────────────

    private static readonly Color OrderInk = new(92, 236, 128);
    private static readonly Color ReachInk = new(186, 172, 255);
    private static readonly Color Edge = new(3, 10, 13);

    /// <summary>The height of a plate: larger on a high screen, but never so large that it hides the next sector.</summary>
    public static int PlateHeight(bool mini, int screenHeight, float nearest)
    {
        float normal = mini ? 12f : 15f, wanted = normal * Math.Clamp(screenHeight / 1080f, 1f, 2f);
        return (int)MathF.Round(Math.Clamp(wanted, 9f, Math.Max(normal, nearest * (mini ? 0.42f : 0.3f))));
    }

    /// <summary>The width of a plate: room for the number, and longer the more ships there are, up to forty.</summary>
    public static int PlateWidth(int ships, int plateHeight)
    {
        int figure = FigureHeight(plateHeight), digits = ships >= 100 ? 3 : ships >= 10 ? 2 : 1;
        int text = digits * SectorMapShapes.FigureWidth(figure) + (digits - 1) * SectorMapShapes.FigureGap(figure);
        return text + 2 * Math.Max(2, plateHeight / 4) + (int)MathF.Round(plateHeight * 1.1f * MathF.Min(ships - 1, 39) / 39f);
    }

    private static int FigureHeight(int plateHeight) => Math.Max(6, plateHeight - 2 * Math.Max(2, (int)MathF.Round(plateHeight * 0.16f)));

    private static float Nearest(in Map map)
    {
        float best = float.MaxValue;
        for (int i = 0; i < map.Sites.Count; i++)
            if (map.Layout.TryGetPoint(map.Sites[i].Id, out var a))
                for (int j = i + 1; j < map.Sites.Count; j++)
                    if (map.Layout.TryGetPoint(map.Sites[j].Id, out var b)) best = MathF.Min(best, NumericsVec2.DistanceSquared(a, b));
        return MathF.Sqrt(best);
    }

    private void DrawPlates(SectorMapMarks marks, in Map map)
    {
        _taken.Clear();
        float nearest = Nearest(map);
        int plate = PlateHeight(map.Mini, map.ScreenHeight, nearest);
        bool bars = Crowded(marks.Sides, plate, nearest);
        int radius = Radius(map.Mini);
        for (int i = 0; i < map.Sites.Count; i++)
        {
            short id = map.Sites[i].Id;
            if (!map.Layout.TryGetPoint(id, out var point)) continue;
            int x = (int)MathF.Round(point.X), y = (int)MathF.Round(point.Y);
            int arrow = plate - (map.Mini ? 2 : 3);
            var order = marks.Order(id);
            if (order != SectorOrderMark.None)
            {
                var shape = order == SectorOrderMark.Accepted ? SectorMapShapes.Shape.Arrow : SectorMapShapes.Shape.HollowArrow;
                Shape(SectorMapShapes.Shape.Arrow, arrow + 4, x - radius - arrow - 2, y - arrow / 2 - 2, Edge * 0.8f);
                Shape(shape, arrow, x - radius - arrow, y - arrow / 2, OrderInk);
            }
            int taken = order != SectorOrderMark.None ? arrow + 3 : 0;
            if (bars) DrawBarsAt(marks, map, id, x, y, radius, taken, BarHeight(marks.Sides, nearest)); else DrawPlatesAt(marks, map, id, x, y, radius, plate, taken);
        }
    }

    private void DrawReach(SectorMapMarks marks, SectorReachMark reach, int x, int y, int radius)
    {
        if (reach == SectorReachMark.None) return;
        bool chosen = reach >= SectorReachMark.ChosenShip, station = reach is SectorReachMark.Station or SectorReachMark.ChosenStation;
        int across = 2 * radius + 4;
        if (chosen)
        {
            // The sector I am going to: always the brightest, with a slow swell instead of native's blink.
            float swell = 0.5f - 0.5f * MathF.Cos(marks.NowMs % SweepMs / (float)SweepMs * MathHelper.TwoPi);
            Round(SectorMapShapes.Shape.Disc, across + 14, ReachInk * (0.45f + 0.3f * swell));
            Round(SectorMapShapes.Shape.Ring, across, Color.White);
        }
        else Round(SectorMapShapes.Shape.Ring, across, ReachInk);
        // A station (or a probe that serves as one) has a second ring.
        if (station) Round(SectorMapShapes.Shape.Ring, across + 8, chosen ? Color.White : ReachInk);
        if (!chosen && reach != SectorReachMark.Pickable)
        {
            float angle = marks.NowMs % SweepMs / (float)SweepMs * MathHelper.TwoPi;
            int size = station ? across + 8 : across;
            batch.Draw(_shapes!.Texture, new Vector2(x, y), _shapes.Get(SectorMapShapes.Shape.Sweep, size), Color.White, angle, new Vector2(size / 2f), 1f, SpriteEffects.None, 0f);
        }

        void Round(SectorMapShapes.Shape shape, int size, Color color) =>
            Shape(shape, size, x - size / 2, y - size / 2, color);
    }

    private void DrawPlatesAt(SectorMapMarks marks, in Map map, short id, int x, int y, int radius, int plate, int leftTaken)
    {
        // Up to three teams stand in one column, more in two. The order is that of the teams, so a team keeps its place.
        Span<int> sides = stackalloc int[SectorMapMarks.MaxSides];
        int present = 0;
        for (int side = 0; side < SectorMapMarks.MaxSides; side++) if (marks.Count(id, side) > 0) sides[present++] = side;
        if (present == 0) return;
        int rows = present <= 3 ? present : (present + 1) / 2, first = 0, second = 0;
        for (int i = 0; i < present; i++)
        {
            int width = PlateWidth(marks.Count(id, sides[i]), plate);
            if (i < rows) first = Math.Max(first, width); else second = Math.Max(second, width);
        }
        int pitch = plate + 1, high = rows * pitch - 1, wide = first + (second > 0 ? second + 1 : 0);
        var (start, top) = Place(map, id, x, y, radius, leftTaken, wide, high, plate);
        for (int i = 0; i < present; i++)
        {
            int column = i < rows ? 0 : 1, row = i - column * rows;
            DrawPlate(marks, id, sides[i], start + column * (first + 1), top + row * pitch, plate);
        }
    }

    // Native's place is to the right. Where that would hide something, the block goes up, down or to the left.
    private (int X, int Y) Place(in Map map, short id, int x, int y, int radius, int leftTaken, int wide, int high, int row)
    {
        int right = x + radius + 3, left = x - radius - 3 - leftTaken - wide, best = int.MaxValue;
        (int X, int Y) at = (right, y - high / 2);
        for (int place = 0; place < 6; place++)
        {
            int atX = place < 3 ? right : left, atY = (place % 3) switch { 0 => y - high / 2, 1 => y + row / 2 + 1 - high, _ => y - row / 2 };
            atY = Math.Clamp(atY, (int)map.Panel.Y + 2, Math.Max((int)map.Panel.Y + 2, (int)map.Panel.Bottom - 2 - high));
            int cost = Hidden(map, id, atX, atY, wide, high);
            foreach (var other in _taken) if (other.Intersects(new(atX, atY, wide, high))) cost += 9;
            if (cost < best) (best, at) = (cost, (atX, atY));
        }
        _taken.Add(new(at.X, at.Y, wide, high));
        return at;
    }

    /// <summary>True when the plates of all teams of this game would not fit between two sectors. Then the whole map has bars instead: a
    /// row a team as in native, but longer with every ship up to <see cref="BarShips"/>. It follows from the map and the number of
    /// teams alone, so it never changes during a game.</summary>
    public static bool Crowded(int teams, int plate, float nearest) => (teams <= 3 ? teams : (teams + 1) / 2) * plate > nearest;
    public const int BarShips = 40;
    /// <summary>As high as the room between two sectors allows; two pixels are native's.</summary>
    public static int BarHeight(int teams, float nearest) => Math.Clamp((int)(nearest * 1.4f / Math.Max(1, teams)) - 1, 2, 4);
    public static int BarWidth(int ships, int height) => height + (int)MathF.Round(14f * (Math.Min(ships, BarShips) - 1) / (BarShips - 1));

    private void DrawBarsAt(SectorMapMarks marks, in Map map, short id, int x, int y, int radius, int leftTaken, int row)
    {
        int present = 0, wide = 0;
        for (int side = 0; side < SectorMapMarks.MaxSides; side++)
            if (marks.Count(id, side) is > 0 and var ships) { present++; wide = Math.Max(wide, BarWidth(ships, row)); }
        if (present == 0) return;
        int high = present * (row + 1) - 1;
        var (start, top) = Place(map, id, x, y, radius - 2, leftTaken, wide, high, row);
        batch.Draw(_shapes!.Texture, new Rectangle(start - 1, top - 1, wide + 2, high + 2), Solid(), Edge * 0.85f);
        for (int side = 0; side < SectorMapMarks.MaxSides; side++)
        {
            if (marks.Count(id, side) is not (> 0 and var ships)) continue;
            long since = marks.SinceChange(id, side);
            Color color = since < PulseMs ? Color.Lerp(Color.White, _colors[side], since / (float)PulseMs) : _colors[side];
            batch.Draw(_shapes.Texture, new Rectangle(start, top, BarWidth(ships, row), row), Solid(), color);
            top += row + 1;
        }
        // The middle of a plate is fully covered.
        Rectangle Solid() { var plate = _shapes.Get(SectorMapShapes.Shape.Plate, 12); return new(plate.X + 6, plate.Y + 6, 1, 1); }
    }

    // How much a block of plates would hide or lose here: over the edge is worst, then another sector, then a name.
    private static int Hidden(in Map map, short own, int x, int y, int width, int height)
    {
        int cost = 0;
        if (x < map.Panel.X + 1 || x + width > map.Panel.Right - 1) cost += 100;
        for (int i = 0; i < map.Sites.Count; i++)
            if (map.Sites[i].Id != own && map.Layout.TryGetPoint(map.Sites[i].Id, out var p)
                && p.X > x - 4 && p.X < x + width + 4 && p.Y > y - 4 && p.Y < y + height + 4) cost += 10;
        return cost + 8 * Names(map, x, y, width, height);
    }

    private static int Names(in Map map, int x, int y, int width, int height)
    {
        int hidden = 0;
        if (map.Labels is { } labels)
            for (int i = 0; i < labels.Count; i++)
            {
                var name = labels[i].Rectangle;
                if (name.X < x + width && name.Right > x && name.Y + 2 < y + height && name.Bottom - 2 > y) hidden++;
            }
        return hidden;
    }

    private void DrawPlate(SectorMapMarks marks, short id, int side, int x, int y, int plate)
    {
        int ships = marks.Count(id, side), width = PlateWidth(ships, plate);
        Color color = _colors[side];
        long since = marks.SinceChange(id, side);
        float pulse = since < PulseMs ? 1f - since / (float)PulseMs : 0f;
        // The dark edge keeps the plate apart from lines and names; my own team's edge is white.
        Bar(x - 1, y - 1, width + 2, plate + 2, side == marks.OwnSide ? Color.White : Edge);
        if (pulse > 0f) Bar(x - 2, y - 2, width + 4, plate + 4, Color.White * (0.85f * pulse));
        Bar(x, y, width, plate, Color.Lerp(color, Color.White, 0.55f * pulse));

        int figure = FigureHeight(plate), cell = SectorMapShapes.FigureWidth(figure), gap = SectorMapShapes.FigureGap(figure);
        var figures = _shapes!.Get(SectorMapShapes.Shape.Figures, figure);
        Color ink = pulse > 0.3f ? Edge : SectorMapColors.Ink(color);
        int digits = ships >= 100 ? 3 : ships >= 10 ? 2 : 1;
        int at = x + (width - digits * cell - (digits - 1) * gap) / 2 + digits * (cell + gap), top = y + (plate - figure) / 2;
        for (int rest = Math.Min(ships, 999), i = 0; i < digits; i++, rest /= 10)
        {
            at -= cell + gap;
            batch.Draw(_shapes.Texture, new Vector2(at, top), new Rectangle(figures.X + rest % 10 * cell, figures.Y, cell, figure), ink);
        }
    }

    // A plate of any length: two rounded ends and a straight middle.
    private void Bar(int x, int y, int width, int height, Color color)
    {
        var plate = _shapes!.Get(SectorMapShapes.Shape.Plate, height);
        int end = height / 2;
        batch.Draw(_shapes.Texture, new Vector2(x, y), new Rectangle(plate.X, plate.Y, end, height), color);
        if (width > 2 * end)
            batch.Draw(_shapes.Texture, new Rectangle(x + end, y, width - 2 * end, height), new Rectangle(plate.X + end, plate.Y, 1, height), color);
        batch.Draw(_shapes.Texture, new Vector2(x + width - end, y), new Rectangle(plate.Right - end, plate.Y, end, height), color);
    }

    private void Shape(SectorMapShapes.Shape shape, int size, int x, int y, Color color) =>
        batch.Draw(_shapes!.Texture, new Vector2(x, y), _shapes.Get(shape, size), color);

    public void Dispose() => _shapes?.Dispose();
}
