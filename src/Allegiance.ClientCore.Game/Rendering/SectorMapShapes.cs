using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// SM1 — the small shapes of look <c>a</c> of the sector map. Each is computed once for the exact number of pixels it is drawn with, so
/// that nothing is stretched and the edges stay sharp on every screen. All stand in one picture, so that a whole map of marks is one
/// draw call. No artwork, and the same in the browser.
/// </summary>
internal sealed class SectorMapShapes(GraphicsDevice device) : IDisposable
{
    public enum Shape { Plate, Figures, Ring, Sweep, Disc, Arrow, HollowArrow }

    private const int Size = 1024;
    private readonly Dictionary<(Shape, int), Rectangle> _places = [];
    private int _x, _y, _row;
    /// <summary>The picture with all shapes.</summary>
    public Texture2D Texture { get; } = new(device, Size, Size, false, SurfaceFormat.Color);

    /// <summary>The width of one figure of this height.</summary>
    public static int FigureWidth(int height) => (int)MathF.Round(height * 0.56f + Stroke(height));
    private static float Stroke(int height) => MathF.Max(1.2f, height * 0.17f);
    public static int FigureGap(int height) => Math.Max(1, (int)MathF.Round(height * 0.1f));

    /// <summary>A plate of n × n pixels, ten figures side by side of n pixels height, or a round shape of n pixels across.</summary>
    public Rectangle Get(Shape shape, int n)
    {
        if (_places.TryGetValue((shape, n), out var place)) return place;
        int width = shape == Shape.Figures ? FigureWidth(n) * 10 : n;
        if (_x + width > Size) { _x = 0; _y += _row; _row = 0; }
        // Full only after dozens of window sizes: start again. What was drawn from it is not yet on the screen, hence one odd frame.
        if (_y + n > Size) { _places.Clear(); _x = _y = _row = 0; }
        var pixels = new Color[width * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = Color.White * Math.Clamp(Coverage(shape, n, x + 0.5f, y + 0.5f), 0f, 1f);
        place = new(_x, _y, width, n);
        Texture.SetData(0, place, pixels, 0, pixels.Length);
        _x += width + 2; _row = Math.Max(_row, n + 2);
        return _places[(shape, n)] = place;
    }

    // Distance to the edge in pixels, plus a half: the share of the pixel that is covered.
    internal static float Coverage(Shape shape, int n, float x, float y)
    {
        float middle = n / 2f, dx = x - middle, dy = y - middle, r = MathF.Sqrt(dx * dx + dy * dy);
        float line = MathF.Max(1.2f, n * 0.055f), rim = MathF.Abs(r - (middle - line / 2f - 0.5f));
        switch (shape)
        {
            case Shape.Plate:
            {
                float corner = n * 0.28f;
                float qx = MathF.Max(MathF.Abs(dx) - (middle - corner), 0f), qy = MathF.Max(MathF.Abs(dy) - (middle - corner), 0f);
                return corner - MathF.Sqrt(qx * qx + qy * qy) + 0.5f;
            }
            case Shape.Figures:
            {
                int cell = FigureWidth(n), figure = Math.Min(9, (int)x / cell);
                return Figure(figure, n, x - figure * cell);
                float Figure(int digit, int height, float px)
                {
                    float stroke = Stroke(height), best = float.MaxValue;
                    float w = cell - stroke, h = height - stroke;
                    foreach (var path in Strokes[digit])
                        for (int i = 2; i < path.Length; i += 2)
                            best = MathF.Min(best, ToLine(px - stroke / 2f, y - stroke / 2f,
                                path[i - 2] * w, path[i - 1] * h, path[i] * w, path[i + 1] * h));
                    return stroke / 2f - best + 0.5f;
                }
            }
            case Shape.Ring: return line / 2f - rim + 0.5f;
            case Shape.Sweep:
            {
                // Bright at the front, fading over a third of the ring behind it.
                float behind = MathF.Atan2(dy, dx) / MathHelper.TwoPi;
                if (behind < 0f) behind += 1f;
                float glow = Math.Clamp(1f - (1f - behind) / 0.36f, 0f, 1f);
                return Math.Clamp(line * 0.75f - rim + 0.5f, 0f, 1f) * glow * glow;
            }
            case Shape.Disc: return Math.Clamp(1f - r / middle, 0f, 1f) * 1.4f;
            default:
            {
                // An arrow head that points to the right: how far inside its three sides.
                float tip = n - 0.5f, slope = 0.62f, scale = 1f / MathF.Sqrt(1f + slope * slope);
                float inside = MathF.Min(x - 0.5f, ((tip - x) * slope - MathF.Abs(dy)) * scale);
                return shape == Shape.Arrow ? inside + 0.5f : MathF.Min(inside, MathF.Max(1.1f, n * 0.16f) - inside) + 0.5f;
            }
        }
    }

    private static float ToLine(float x, float y, float ax, float ay, float bx, float by)
    {
        float dx = bx - ax, dy = by - ay;
        float t = Math.Clamp(((x - ax) * dx + (y - ay) * dy) / MathF.Max(1e-6f, dx * dx + dy * dy), 0f, 1f);
        float ex = x - ax - t * dx, ey = y - ay - t * dy;
        return MathF.Sqrt(ex * ex + ey * ey);
    }

    // The figures 0 to 9 as strokes in a box of 1 × 1, x and y in turn.
    private static readonly float[][][] Strokes =
    [
        [[.5f, 0, .85f, .08f, 1, .3f, 1, .7f, .85f, .92f, .5f, 1, .15f, .92f, 0, .7f, 0, .3f, .15f, .08f, .5f, 0]],
        [[.12f, .22f, .58f, 0, .58f, 1]],
        [[0, .24f, .15f, .06f, .5f, 0, .85f, .06f, 1, .27f, .86f, .5f, 0, 1, 1, 1]],
        [[0, .1f, .3f, 0, .7f, 0, .96f, .12f, .96f, .35f, .7f, .48f, .4f, .48f], [.7f, .48f, 1, .62f, 1, .86f, .7f, 1, .3f, 1, 0, .9f]],
        [[.76f, 1, .76f, 0, 0, .7f, 1, .7f]],
        [[.94f, 0, .1f, 0, .04f, .46f, .55f, .4f, .9f, .5f, 1, .7f, .86f, .93f, .5f, 1, .15f, .96f, 0, .86f]],
        [[.9f, .08f, .55f, 0, .18f, .12f, 0, .45f, 0, .72f, .15f, .93f, .5f, 1, .85f, .93f, 1, .72f, .85f, .5f, .5f, .43f, .15f, .5f, 0, .68f]],
        [[0, 0, 1, 0, .36f, 1]],
        [[.5f, 0, .85f, .08f, .92f, .25f, .8f, .42f, .5f, .48f, .2f, .42f, .08f, .25f, .15f, .08f, .5f, 0],
         [.5f, .48f, .87f, .58f, 1, .75f, .85f, .94f, .5f, 1, .15f, .94f, 0, .75f, .13f, .58f, .5f, .48f]],
        [[.1f, .92f, .45f, 1, .82f, .88f, 1, .55f, 1, .28f, .85f, .07f, .5f, 0, .15f, .07f, 0, .28f, .15f, .5f, .5f, .57f, .85f, .5f, 1, .32f]],
    ];

    public void Dispose() => Texture.Dispose();
}
