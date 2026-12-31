using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// LA1 — the size of the menus. They are laid out in the pixels of a small window and were drawn like that on every screen: a tiny column
/// on a big one. Now a page is laid out for the window divided by this zoom, and drawn through a matrix that enlarges it; whatever is
/// clicked is divided by the same number. At 1080 lines and below the zoom is 1 and every call is the one it always was.
/// <para>Only pages use it, through <see cref="Use"/>. The flight HUD, the hangar, the chat and the radar follow the desktop scale and the
/// player's HUD size (<see cref="ModernHudScale"/>).</para>
/// </summary>
public static class MenuZoom
{
    /// <summary>The window height at which the menus have their old size.</summary>
    public const float FullHeight = 1080f;
    /// <summary>No page gets less width than this: it is what the menus are made for.</summary>
    public const float LeastWidth = 1280f;
    /// <summary>The sharpest font is twice as big; beyond that text would only blur.</summary>
    public const float Most = 2f;

    /// <summary>1 up to 1080 lines, then with the height: 1.33 at 1440, 2 at 2160 and above. A narrow window gets less.</summary>
    public static float For(int width, int height) => Math.Clamp(MathF.Min(height / FullHeight, width / LeastWidth), 1f, Most);

    /// <summary>The window as the pages see it.</summary>
    public static Viewport Page(Viewport window, float zoom)
        => zoom <= 1f ? window : new Viewport(0, 0, (int)MathF.Ceiling(window.Width / zoom), (int)MathF.Ceiling(window.Height / zoom));

    [ThreadStatic] private static float _now;
    /// <summary>What is being drawn right now; 1 outside of a page.</summary>
    public static float Now => _now > 1f ? _now : 1f;

    public static Scope Use(float zoom)
    {
        var scope = new Scope(_now);
        _now = zoom;
        return scope;
    }

    public readonly struct Scope(float before) : IDisposable
    {
        public void Dispose() => _now = before;
    }

    // ── sharp text ──────────────────────────────────────────────────────────

    private sealed record Twin(SpriteFont Font, float Times);
    private static readonly ConditionalWeakTable<SpriteFont, Twin[]> Twins = new();

    /// <summary>The same font in bigger sizes, smallest first.</summary>
    public static void Register(SpriteFont font, params SpriteFont[] bigger)
    {
        float width = font.MeasureString("M").X;
        Twins.AddOrUpdate(font, [.. bigger.Select(f => new Twin(f, f.MeasureString("M").X / width))]);
    }

    /// <summary>The font to draw with and what is left to scale, for text that is to come out <paramref name="times"/> as big. 1 when a font of that
    /// size exists: then its pixels are used as they are.</summary>
    public static (SpriteFont Font, float Left) Sharp(SpriteFont font, float times)
    {
        if (!Twins.TryGetValue(font, out var twins) || twins.Length == 0 || times <= 1f) return (font, times);
        var best = twins[^1];
        foreach (var twin in twins) if (twin.Times >= times * 0.98f) { best = twin; break; }
        float left = times / best.Times;
        return (best.Font, MathF.Abs(left - 1f) < 0.02f ? 1f : left);
    }

    // ── what the pages call ─────────────────────────────────────────────────

    /// <summary><see cref="SpriteBatch.Begin"/> for a page.</summary>
    public static void BeginPage(this SpriteBatch batch, SpriteSortMode sort = SpriteSortMode.Deferred, BlendState? blend = null,
        SamplerState? sampler = null, DepthStencilState? depth = null, RasterizerState? raster = null)
    {
        if (Now <= 1f) batch.Begin(sort, blend, sampler, depth, raster);
        // Smooth, or pictures and lines would get uneven steps between the whole sizes.
        else batch.Begin(sort, blend, SamplerState.LinearClamp, depth, raster, transformMatrix: Matrix.CreateScale(Now, Now, 1f));
    }

    /// <summary><see cref="SpriteBatch.DrawString(SpriteFont, string, Vector2, Color)"/> for a page.</summary>
    public static void Text(this SpriteBatch batch, SpriteFont font, string text, Vector2 at, Color ink)
    {
        if (Now <= 1f) batch.DrawString(font, text, at, ink);
        else Enlarged(batch, font, text, at, ink, 1f);
    }

    public static void Text(this SpriteBatch batch, SpriteFont font, string text, Vector2 at, Color ink, float turn, Vector2 origin, float scale,
        SpriteEffects effects, float layer)
    {
        if (Now <= 1f || turn != 0f || origin != Vector2.Zero || effects != SpriteEffects.None) batch.DrawString(font, text, at, ink, turn, origin, scale, effects, layer);
        else Enlarged(batch, font, text, at, ink, scale);
    }

    private static void Enlarged(SpriteBatch batch, SpriteFont font, string text, Vector2 at, Color ink, float scale)
    {
        float zoom = Now;
        var (sharp, left) = Sharp(font, zoom * scale);
        if (sharp != font && text.Contains('\n'))
        {
            // The bigger font's own line height is not exactly the enlarged one the page counted with.
            foreach (string line in text.Split('\n')) { Enlarged(batch, font, line, at, ink, scale); at.Y += font.LineSpacing * scale; }
            return;
        }
        // On whole pixels of the screen, or the letters come out soft.
        at = new(MathF.Round(at.X * zoom) / zoom, MathF.Round(at.Y * zoom) / zoom);
        batch.DrawString(sharp, text, at, ink, 0f, Vector2.Zero, left / zoom, SpriteEffects.None, 0f);
    }
}
