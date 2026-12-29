using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — draws a <see cref="NativePane"/> with the original's pictures and fonts. The pictures are read once, when a pane is first
/// opened; without them (<see cref="Has"/>) the caller keeps the port's own pane in the classic colours.</summary>
internal sealed partial class NativePanePainter(SpriteBatch batch, Texture2D white, NativeFonts fonts, IAssetSource assets) : IDisposable
{
    private readonly Dictionary<(string, bool), Texture2D?> _whole = [];
    private readonly Dictionary<(string, bool, int, int), Texture2D?> _faces = [];

    public bool Has(params string[] art) => art.All(a => Whole(a, true) is not null);

    /// <summary>How wide a text is in the pane's own pixels.</summary>
    public float Width(string text, NativeFont font = NativeFont.SmallFont)
    {
        var (face, size) = fonts.Get(font, 1f);
        return face.MeasureString(NativePane.Plain(text)).X * size;
    }

    public void Draw(NativePane pane, NativePlace place)
    {
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend,
            place.Scale == 1f ? SamplerState.PointClamp : SamplerState.LinearClamp);
        try { foreach (var mark in pane.Marks) Draw(mark, place); }
        finally { batch.End(); }
    }

    private void Draw(in NativePane.Mark m, NativePlace at)
    {
        if (m.Art is { } art)
        {
            if (Face(art, m.Keyed, Math.Max(0, m.Face), m.Faces) is not { } picture) return;
            // A pane cuts its picture at its own size and never stretches it; the thumb of a scroll bar repeats its picture (efpane.cpp:221-245).
            int w = m.Box.Width == 0 ? picture.Width : Math.Min(m.Box.Width, picture.Width - m.From);
            if (w <= 0) return;
            int h = m.Box.Height == 0 ? picture.Height : m.Box.Height;   // a button's place may be higher than its face
            for (int y = 0; y < h; y += picture.Height)
            {
                int part = Math.Min(picture.Height, h - y);
                batch.Draw(picture, at.Out(new Rectangle(m.Box.X, m.Box.Y + y, w, part)), new Rectangle(m.From, 0, w, part), m.Ink);
                if (m.Face >= 0) break;
            }
            return;
        }
        if (m.Text is not { } text)
        {
            batch.Draw(white, at.Out(m.Box), m.Ink);
            return;
        }
        var (font, size) = fonts.Get(m.Font, at.Scale * m.Size);
        if (m.Wrap > 0)
        {
            int y = m.Box.Y;
            foreach (string line in Lines(text, font, size, m.Box.Width * at.Scale))
            {
                if (m.Box.Height > 0 && y + m.Wrap > m.Box.Bottom) break;
                Line(line, m, at, font, size, y);
                y += m.Wrap;
            }
        }
        else Line(m.Box.Width > 0 ? Cut(text, font, size, m.Box.Width * at.Scale) : text, m, at, font, size, m.Box.Y);
    }

    private void Line(string text, in NativePane.Mark m, NativePlace at, SpriteFont font, float size, int y)
    {
        if (text.Length == 0) return;
        float spare = m.Align == NativePane.Align.Left ? 0f : m.Box.Width * at.Scale - font.MeasureString(text).X * size;
        var where = new Vector2(MathF.Round(at.X + m.Box.X * at.Scale + (m.Align == NativePane.Align.Center ? spare / 2f : spare)),
            MathF.Round(at.Y + y * at.Scale));
        if (m.Shadow)
            batch.DrawString(font, text, where + new Vector2(MathF.Max(1f, MathF.Round(at.Scale))), NativePane.TextShadow, 0f, Vector2.Zero, size, SpriteEffects.None, 0f);
        batch.DrawString(font, text, where, m.Ink, 0f, Vector2.Zero, size, SpriteEffects.None, 0f);
    }

    private static string Cut(string text, SpriteFont font, float size, float width)
    {
        while (text.Length > 1 && font.MeasureString(text).X * size > width + 1f) text = text[..^1];
        return text;
    }

    internal static IEnumerable<string> Lines(string text, SpriteFont font, float size, float width)
    {
        foreach (string paragraph in text.Split('\n'))
        {
            string line = "";
            foreach (string word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && font.MeasureString(longer).X * size > width) { yield return line; line = word; }
                else line = longer;
            }
            yield return line;
        }
    }

    /// <summary>One face of a picture as a texture of its own, so that a neighbour never shines through at its edge.</summary>
    private Texture2D? Face(string art, bool keyed, int face, int faces)
    {
        if (faces == 1) return Whole(art, keyed);
        if (_faces.TryGetValue((art, keyed, face, faces), out var known)) return known;
        Texture2D? cut = null;
        if (Whole(art, keyed) is { } whole)
        {
            int h = whole.Height / faces;
            var pixels = new Color[whole.Width * h];
            whole.GetData(0, new Rectangle(0, Math.Min(face, faces - 1) * h, whole.Width, h), pixels, 0, pixels.Length);
            cut = new Texture2D(batch.GraphicsDevice, whole.Width, h);
            cut.SetData(pixels);
        }
        return _faces[(art, keyed, face, faces)] = cut;
    }

    private Texture2D? Whole(string art, bool keyed)
    {
        if (_whole.TryGetValue((art, keyed), out var known)) return known;
        Texture2D? texture = null;
        try
        {
            if (Read(art) is { } read)
            {
                var pixels = read.Pixels;
                // Exact black is the colour key (engine/VRAMManager.cpp:432).
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = keyed && pixels[i].R == 0 && pixels[i].G == 0 && pixels[i].B == 0 ? Color.Transparent
                        : Color.FromNonPremultiplied(pixels[i].R, pixels[i].G, pixels[i].B, pixels[i].A);
                texture = new Texture2D(batch.GraphicsDevice, read.Width, pixels.Length / read.Width);
                texture.SetData(pixels);
            }
            else Console.WriteLine($"[monogame] classic pane art '{art}' is not in the artwork folder");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            Console.WriteLine($"[monogame] classic pane art '{art}' cannot be read: {ex.Message}");
        }
        return _whole[(art, keyed)] = texture;
    }

    /// <summary>A picture by the name the original's scripts use: a surface file, a script that names an image file, or the image file.</summary>
    private (int Width, Color[] Pixels)? Read(string art)
    {
        string file = art;
        if (!art.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            if (HangarArt.ResolvePath(assets, art) is not { } path) return null;
            byte[] data = AssetSources.ReadAllBytes(assets, path);
            if (data.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(data) == MdlTextureDecoder.MdlMagic)
            {
                var surface = MdlTextureDecoder.Decode(data, flipVertical: false);
                var opaque = new Color[surface.Width * surface.Height];
                for (int i = 0; i < opaque.Length; i++)
                    opaque[i] = new Color(surface.Rgba[i * 4], surface.Rgba[i * 4 + 1], surface.Rgba[i * 4 + 2], (byte)255);
                return (surface.Width, opaque);
            }
            var named = ImageFile().Match(Encoding.UTF8.GetString(data));
            if (!named.Success) return null;
            file = named.Groups[1].Value;
        }
        if (assets is IAssetNameResolver names && names.ResolveName(file) is { } spelled) file = spelled;
        if (!assets.Exists(file)) return null;
        using var stream = assets.OpenRead(file);
        using var image = Texture2D.FromStream(batch.GraphicsDevice, stream);
        var pixels = new Color[image.Width * image.Height];
        image.GetData(pixels);
        return (image.Width, pixels);
    }

    [GeneratedRegex("ImportImageFromFile\\s*\\(\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex ImageFile();

    public void Dispose()
    {
        foreach (var texture in _whole.Values.Concat(_faces.Values)) texture?.Dispose();
        _whole.Clear();
        _faces.Clear();
    }
}
