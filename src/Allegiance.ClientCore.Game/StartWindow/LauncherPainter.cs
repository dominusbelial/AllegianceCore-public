using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.StartWindow;

/// <summary>LA1 — draws the launcher: rounded plates and text on whole pixels, for a layout in units of a desktop at 100 %. The shapes are
/// computed for the scale in use, and the fonts were made for it, so nothing is stretched.</summary>
public sealed class LauncherPainter : IDisposable
{
    private readonly GraphicsDevice _gd;
    private readonly SpriteBatch _batch;
    private readonly Dictionary<(string Name, int Size), Texture2D> _shapes = [];
    private readonly Texture2D _white;
    public float Scale { get; }
    public SpriteFont Text { get; }
    public SpriteFont Bold { get; }
    public SpriteFont Title { get; }
    public SpriteFont Name { get; }

    public LauncherPainter(GraphicsDevice gd, SpriteBatch batch, ContentManager content, float scale)
    {
        (_gd, _batch, Scale) = (gd, batch, scale);
        string step = LauncherWindow.Step(scale);
        SpriteFont Font(string name)
        {
            var font = content.Load<SpriteFont>($"Fonts/Launcher/{name}{step}");
            font.DefaultCharacter ??= '?';
            return font;
        }
        (Text, Bold, Title, Name) = (Font("Text"), Font("Bold"), Font("Title"), Font("Name"));
        _white = new Texture2D(gd, 1, 1);
        _white.SetData([Color.White]);
    }

    public void Begin() => _batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
    public void End() => _batch.End();

    private int Px(float units) => (int)MathF.Round(units * Scale);
    private Rectangle Pixels(IntroRect r) => new(Px(r.X), Px(r.Y), Px(r.Right) - Px(r.X), Px(r.Bottom) - Px(r.Y));

    /// <summary>White with an edge smoothed over one pixel; <paramref name="inside"/> is the distance into the shape in pixels.</summary>
    private Texture2D Shape(string name, int size, Func<float, float, float> inside)
    {
        if (_shapes.TryGetValue((name, size), out var made)) return made;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = Color.White * Math.Clamp(inside(x + .5f, y + .5f) + .5f, 0f, 1f);
        made = new Texture2D(_gd, size, size);
        made.SetData(pixels);
        return _shapes[(name, size)] = made;
    }

    public void Plate(IntroRect place, float radius, Color colour) => Plate(Pixels(place), Px(radius), colour);

    private void Plate(Rectangle r, int radius, Color colour)
    {
        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
        if (radius < 1) { _batch.Draw(_white, r, colour); return; }
        var disc = Shape("disc", radius * 2, (x, y) => radius - MathF.Sqrt((x - radius) * (x - radius) + (y - radius) * (y - radius)));
        for (int i = 0; i < 4; i++)
        {
            int right = i & 1, low = i >> 1;
            _batch.Draw(disc, new Rectangle(right == 0 ? r.X : r.Right - radius, low == 0 ? r.Y : r.Bottom - radius, radius, radius), new Rectangle(right * radius, low * radius, radius, radius), colour);
        }
        _batch.Draw(_white, new Rectangle(r.X + radius, r.Y, r.Width - radius * 2, r.Height), colour);
        _batch.Draw(_white, new Rectangle(r.X, r.Y + radius, radius, r.Height - radius * 2), colour);
        _batch.Draw(_white, new Rectangle(r.Right - radius, r.Y + radius, radius, r.Height - radius * 2), colour);
    }

    /// <summary>A plate with an edge line; both colours opaque.</summary>
    public void Plate(IntroRect place, float radius, Color colour, Color edge, float line = 1)
    {
        var r = Pixels(place);
        int wide = Math.Max(1, Px(line));
        Plate(r, Px(radius), edge);
        r.Inflate(-wide, -wide);
        Plate(r, Math.Max(0, Px(radius) - wide), colour);
    }

    /// <summary>Soft light, strongest in the middle.</summary>
    public void Glow(IntroRect place, Color colour)
    {
        const int size = 256;
        var glow = Shape("glow", size, (x, y) =>
        {
            float far = MathF.Min(1, MathF.Sqrt((x - 128) * (x - 128) + (y - 128) * (y - 128)) / 128);
            return (1 - far * far * (3 - 2 * far)) - .5f;
        });
        _batch.Draw(glow, Pixels(place), colour);
    }

    public void Picture(Texture2D picture, IntroRect place, float opacity) => _batch.Draw(picture, Pixels(place), Color.White * opacity);

    /// <summary>An arrow head; -1 points left, 1 right.</summary>
    public void Arrow(float centreX, float centreY, int direction, Color colour)
    {
        int size = Math.Max(8, Px(12));
        float m = size / 2f, reach = size * .3f, thick = MathF.Max(.8f, .95f * Scale);
        var arrow = Shape("arrow", size, (x, y) =>
        {
            // Distance to the line from the tip outwards, the same above and below.
            float px = x - (m + reach * .5f), py = MathF.Abs(y - m), along = Math.Clamp((-px + py) / 2f, 0f, reach);
            return thick - MathF.Sqrt((px + along) * (px + along) + (py - along) * (py - along));
        });
        _batch.Draw(arrow, new Vector2(Px(centreX) - size / 2, Px(centreY) - size / 2), null, colour, 0, Vector2.Zero, 1, direction < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
    }

    /// <summary>In units.</summary>
    public float Wide(SpriteFont font, string text) => font.MeasureString(FontText.Safe(font, text)).X / Scale;

    public string Fit(SpriteFont font, string text, float room)
    {
        text = FontText.Safe(font, text);
        if (Wide(font, text) <= room) return text;
        while (text.Length > 0 && Wide(font, text + "...") > room) text = text[..^1];
        return text.TrimEnd() + "...";
    }

    /// <param name="align">0 at the left of the place, 0.5 in its middle, 1 at its right. Always in the middle of its height.</param>
    public void Write(SpriteFont font, string text, IntroRect place, Color colour, float align = 0)
    {
        text = Fit(font, text, place.Width);
        var size = font.MeasureString(text);
        _batch.DrawString(font, text, new Vector2(MathF.Round(place.X * Scale + (place.Width * Scale - size.X) * align), MathF.Round((place.Y + place.Height / 2) * Scale - size.Y / 2)), colour);
    }

    public void Dispose()
    {
        _white.Dispose();
        foreach (var shape in _shapes.Values) shape.Dispose();
    }
}
