using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>DH1 — everything the small HUD shows.</summary>
public class DirectorHudScene
{
    public readonly DirectorGauge Own = new(), Target = new();
    public readonly DirectorMarks Marks = new();
    public readonly DirectorRoute Route = new();
    public readonly DirectorSubtitle Subtitle = new();
    public string TargetName = "", TargetDistance = "";
}

/// <summary>DH1 — draws the director's small HUD. All sizes are those of a screen with 1080 lines.</summary>
public sealed class DirectorHudView(GraphicsDevice _gd, SpriteBatch _batch, ModernHudRenderer _text) : IDisposable
{
    private readonly DirectorHudLines _lines = new(_gd);

    private const float Small = 13f, Label = 15f, Said = 18f, Number = 24f;
    private int _prepared;

    public void Dispose() => _lines.Dispose();

    /// <summary>The letters in the four sizes for this window. It takes some 40 ms, once: at the start of a battle, not at the first F2.</summary>
    public void Prepare()
    {
        int height = _gd.Viewport.Height;
        if (_prepared == height) return;
        _prepared = height;
        foreach (float size in (ReadOnlySpan<float>)[Small, Label, Said, Number]) _text.PrepareSharp(size * height / 1080f);
    }

    public void Draw(DirectorHudScene hud, (Vector2 At, float Radius)? mark, bool full, double now)
    {
        var vp = _gd.Viewport;
        float unit = vp.Height / 1080f;
        var lines = _lines;
        if (mark is { } target) DrawMarks(lines, hud.Marks, target.At, target.Radius, vp.Height, unit);
        if (!full) { lines.Flush(); return; }

        DrawArcs(lines, hud.Own, new(0, vp.Height), false, hud.Own.Low ? DirectorHud.EnemyInk : DirectorHud.HullInk, unit);
        DrawArcs(lines, hud.Target, new(vp.Width, vp.Height), true, DirectorHud.EnemyInk, unit);
        var (here, next) = Places(hud.Route, vp.Width, unit, now);
        DrawWay(lines, hud.Route, here, next, unit, now);
        lines.Flush();

        _batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        float bottom = vp.Height;
        if (hud.Own.Alpha is > 0f and var own)
        {
            SharpText($"{MathF.Round(hud.Own.Hull * 100f):0}", new(14 * unit, bottom - 62 * unit), Number, 0f, hud.Own.Low ? DirectorHud.EnemyInk : Color.White, own * 0.95f, unit);
            SharpText("HULL", new(14 * unit, bottom - 32 * unit), Small, 0f, Color.White, own * 0.7f, unit);
        }
        if (hud.Target.Alpha is > 0f and var other)
        {
            SharpText($"{MathF.Round(hud.Target.Hull * 100f):0}", new(vp.Width - 14 * unit, bottom - 62 * unit), Number, 1f, Color.White, other * 0.95f, unit);
            SharpText("TARGET", new(vp.Width - 14 * unit, bottom - 32 * unit), Small, 1f, Color.White, other * 0.7f, unit);
            SharpText($"{hud.TargetName}   {hud.TargetDistance}", new(vp.Width - 144 * unit, bottom - 33 * unit), Label, 1f, Color.White, other * 0.8f, unit);
        }
        DrawNames(hud.Route, here, next, vp.Width, unit);
        if (hud.Subtitle.Step(now) is { } said) DrawSubtitle(said.Line, said.Alpha, vp, unit);
        _batch.End();
    }

    private static void DrawMarks(DirectorHudLines lines, DirectorMarks marks, Vector2 at, float radius, float height, float unit)
    {
        var (half, alpha) = DirectorMarks.Square(radius, height);
        if (alpha <= 0f) return;
        // The corners close round a new target.
        float late = (1f - marks.Age) * (1f - marks.Age);
        float side = half * (1f + 0.7f * late) + 10f * unit * late, arm = MathF.Min(13f * unit, side * 0.45f);
        Span<Vector2> corner = stackalloc Vector2[3];
        for (int i = 0; i < 4; i++)
        {
            var way = new Vector2(i is 0 or 3 ? -1 : 1, i < 2 ? -1 : 1);
            var tip = at + way * side;
            (corner[0], corner[1], corner[2]) = (tip - new Vector2(way.X * arm, 0), tip, tip - new Vector2(0, way.Y * arm));
            lines.Stroke(corner, 2f * unit, DirectorHud.EnemyInk, 0.9f * alpha * marks.Age, unit);
        }
        if (marks.Petals <= 0f) return;
        // Outside the corners; 44 px of way for the lock, and a short swell when it is full.
        float near = side + (7f + 44f * marks.Gap) * unit, length = (20f + 5f * marks.Lit) * unit, wide = (7f + 3f * marks.Lit) * unit;
        var ink = marks.Locked ? Color.Lerp(DirectorHud.LockedInk, Color.White, 0.7f * marks.Lit) : DirectorHud.LockingInk;
        float strong = (marks.Locked ? 0.95f : 0.7f) * alpha * marks.Petals;
        foreach (var way in (ReadOnlySpan<Vector2>)[Vector2.UnitX, Vector2.UnitY, -Vector2.UnitX, -Vector2.UnitY])
            lines.Petal(at, way, near, length, wide, 1.6f * unit, ink, strong, unit);
    }

    private static void DrawArcs(DirectorHudLines lines, DirectorGauge ship, Vector2 corner, bool right, Color hull, float unit)
    {
        if (ship.Alpha <= 0f) return;
        One(128, 6, ship.Hull, hull);
        One(114, 4, ship.Shield, DirectorHud.ShieldInk);
        if (!right) One(103, 2, ship.Fuel, DirectorHud.FuelInk);

        void One(float radius, float width, float part, Color ink)
        {
            // From the foot of the screen upwards, 6 to 84 degrees.
            float from = MathHelper.ToRadians(right ? 186 : -6), sweep = MathHelper.ToRadians(right ? 78 : -78);
            lines.Arc(corner, radius * unit, from, from + sweep, width * unit, Color.White, 0.17f * ship.Alpha, unit);
            if (part > 0.004f) lines.Arc(corner, radius * unit, from, from + sweep * part, width * unit, ink, 0.92f * ship.Alpha, unit, shadow: false);
        }
    }

    // ---- the way ----

    private const float WayLength = 74f, WaySide = 46f, WayTop = 54f;

    /// <summary>Both sectors in the upper right corner, as far from the edges as their names need. The direction is that of the sector map.</summary>
    private (Vector2 Here, Vector2 Next) Places(DirectorRoute route, int width, float unit, double now)
    {
        if (route.Here is not { } here) return default;
        var way = route.Next is { } to ? DirectorRoute.Direction(here.Place, to.Place) : Vector2.Zero;
        float nameHere = SharpWidth(here.Name, Small, unit), nameNext = route.Next is { } there ? SharpWidth(there.Name, Small, unit) : 0f;
        bool beside = MathF.Abs(way.X) < 0.6f && way != Vector2.Zero;   // one over the other: the names stand on the left
        float length = beside ? WayLength * unit : MathF.Max(WayLength * unit, (nameHere + nameNext) * 0.5f / MathF.Max(MathF.Abs(way.X), 0.6f) + 22f * unit);
        var step = way * length;
        float right = beside ? 0f : MathF.Max(nameHere * 0.5f, step.X + nameNext * 0.5f);
        var first = new Vector2(width - WaySide * unit - MathF.Max(right, MathF.Max(0f, step.X)), WayTop * unit - MathF.Min(0f, step.Y));
        first += route.Rest(now) * length;   // it comes from where the next sector was
        return (first, first + step);
    }

    private static void DrawWay(DirectorHudLines lines, DirectorRoute route, Vector2 here, Vector2 next, float unit, double now)
    {
        if (route.Alpha <= 0f || route.Here is not { } sector) return;
        float alpha = route.Alpha;
        if (route.Next is { } to && route.WayAlpha > 0f)
        {
            float there = alpha * route.WayAlpha;
            var way = next - here;
            var along = way / MathF.Max(way.Length(), 1f);
            Span<Vector2> line = [here + along * 11f * unit, next - along * 9f * unit];
            lines.Stroke(line, 1.4f * unit, Color.White, 0.55f * there, unit);
            // A small light travels along the line, from here to there.
            float t = (float)(now / 2.6 % 1);
            lines.Disc(Vector2.Lerp(line[0], line[1], t * t * (3f - 2f * t)), 1.8f * unit, 2.5f * unit, Color.White, there * MathF.Sin(t * MathF.PI));
            lines.Ring(next, 5.5f * unit, 1.8f * unit, to.Ink, 0.95f * there, unit);
        }
        lines.Disc(here, 9f * unit, 7f * unit, sector.Ink, 0.16f * alpha);
        lines.Disc(here, 4.2f * unit, 1.2f * unit, sector.Ink, alpha);
        lines.Ring(here, 8.5f * unit, 1.2f * unit, sector.Ink, 0.7f * alpha, unit);
    }

    private void DrawNames(DirectorRoute route, Vector2 here, Vector2 next, int width, float unit)
    {
        if (route.Alpha <= 0f || route.Here is not { } sector) return;
        bool beside = route.Next is not null && MathF.Abs(next.X - here.X) < 0.6f * (next - here).Length();
        Name(sector.Name, here, 0.95f);
        if (route.Next is { } to) Name(to.Name, next, 0.75f * route.WayAlpha);

        void Name(string name, Vector2 at, float strong) => SharpText(name, beside ? at + new Vector2(-16f, -9f) * unit : at + new Vector2(0f, 14f) * unit,
            Small, beside ? 1f : 0.5f, Color.White, strong * route.Alpha, unit);
    }

    private void DrawSubtitle(DirectorSubtitle.Line line, float alpha, Viewport vp, float unit)
    {
        const float size = Said;
        string sender = line.Sender.Length > 0 ? line.Sender + ":  " : "", text = line.Text;
        float room = vp.Width * 0.5f, name = SharpWidth(sender, size, unit);
        text = Shortened(text, t => name + SharpWidth(t, size, unit) <= room);
        var at = new Vector2((vp.Width - name - SharpWidth(text, size, unit)) * 0.5f, vp.Height - 74f * unit);
        SharpText(sender, at, size, 0f, line.Ink, alpha, unit);
        SharpText(text, at + new Vector2(name, 0f), size, 0f, Color.White, alpha * 0.95f, unit);
    }

    // ---- text ----

    /// <summary>The text, or as much of its beginning as fits, with dots behind it. On a picture too narrow for anything the shortest
    /// piece comes back: it always ends, whatever fits.</summary>
    internal static string Shortened(string text, Func<string, bool> fits)
    {
        string cut = text;
        for (int length = text.Length; length > 5 && !fits(cut);)
        {
            length = Math.Min(length - 1, length * 9 / 10);
            cut = text[..length].TrimEnd(' ', '.') + "...";
        }
        return cut;
    }

    private float SharpWidth(string text, float size, float unit) => _text.MeasureSharp(text, size * unit);

    /// <summary>Text with a soft shadow. <paramref name="size"/> is the height of the letters' box on a 1080-line screen, <paramref name="align"/>
    /// 0 for left, 1 for right.</summary>
    private void SharpText(string text, Vector2 at, float size, float align, Color ink, float alpha, float unit)
    {
        if (alpha <= 0.01f || text.Length == 0) return;
        at.X -= align * SharpWidth(text, size, unit);
        at = new(MathF.Round(at.X), MathF.Round(at.Y));
        float near = MathF.Max(1f, 1.2f * unit);
        for (int i = 0; i < 8; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathHelper.PiOver4);
            _text.DrawSharp(text, at + new Vector2(cos, sin) * near * (i % 2 == 0 ? 1f : 1.6f), Color.Black * (0.28f * alpha), size * unit);
        }
        _text.DrawSharp(text, at, ink * alpha, size * unit);
    }
}
