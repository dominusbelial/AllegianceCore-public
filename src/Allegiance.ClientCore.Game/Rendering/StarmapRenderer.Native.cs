using Allegiance.ClientCore.MonoGame.Assets;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NumericsVec2 = System.Numerics.Vector2;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the sector map of the Classic HUD: the original's panel, sectors, owner marks and font instead of the port's teal ones.</summary>
public sealed partial class StarmapRenderer
{
    private readonly NativeFonts? _nativeFonts;
    private readonly MinimapPanelArt? _panel;

    /// <summary>The Classic HUD shows the original's marks whatever <c>sectorMap.look</c> says; the option is for the other skins.</summary>
    private static SectorMapMarkFrame? NativeMarks(SectorMapMarkFrame? marks) =>
        HudInk.Classic && marks is { } frame ? frame with { Look = SectorMapLook.Classic } : marks;

    /// <summary>The small map's writing: the original's smallFont where its panel is drawn, otherwise the port's line.</summary>
    private (SpriteFont Font, float Scale) MiniFont() => HudInk.NativePlaces && _nativeFonts is { } fonts
        ? fonts.Get(NativeFont.SmallFont, _miniPanelHeight / MinimapGeometry.NativeHeight) : (_small, 1f);

    private float _miniPanelHeight = MinimapGeometry.NativeHeight;

    /// <summary>For the layout of the small map, by whoever lays it out: a click must find the sectors where they are drawn.</summary>
    public NumericsVec2 MeasureMini(string text)
    {
        var (font, scale) = MiniFont();
        var size = font.MeasureString(text) * scale;
        return new(size.X, size.Y);
    }

    private void DrawMiniText(in MinimapLayout.Label label, Color ink)
    {
        var (font, scale) = MiniFont();
        _sb.DrawString(font, label.Text, new Vector2(label.Rectangle.X, label.Rectangle.Y), ink, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    private bool DrawNativePanel(MinimapLayout mini)
    {
        if (!HudInk.NativePlaces || _panel is not { AllLoaded: true } art) return false;
        float s = mini.Panel.Height / MinimapGeometry.NativeHeight;
        _sb.Draw(art.Panel!, Box(mini.Panel.X, mini.Panel.Y, mini.Panel.Width, mini.Panel.Height), Color.White);
        // Point(110,120), y up (dialog.mdl:1711).
        _sb.Draw(art.Expand!, Box(mini.Panel.X + 110f * s, mini.Panel.Bottom - 136f * s, 21f * s, 16f * s), Color.White);
        _sb.Draw(art.Map!, Box(mini.MapArea.X, mini.MapArea.Y, mini.MapArea.Width, mini.MapArea.Height), Color.White);
        return true;
    }

    private static Rectangle Box(float x, float y, float w, float h) =>
        new((int)MathF.Round(x), (int)MathF.Round(y), (int)MathF.Round(w), (int)MathF.Round(h));

    /// <summary>One sector as the original draws it: the white outline, and over it the owner's and the second owner's colour
    /// (sectormap.cpp:1059-1093, :1172-1190). The original marks the sector the player looks at; that is the player's own here, in yellow.</summary>
    private bool DrawNativeSector(NumericsVec2 at, short id, bool isYou, IReadOnlyDictionary<short, SectorMapQueries.ClusterOwners>? owners,
        Func<short, Color?>? sideColor, bool mini, int screenHeight)
    {
        int k = SectorMapMarkPainter.ClassicScale(mini, screenHeight);
        if (!TintedBitmap("sectoremptybmp", at, k, isYou ? YouRing : Color.White)) return false;
        if (owners is not null && sideColor is not null && owners.TryGetValue(id, out var own))
        {
            if (sideColor(own.Owner) is { } owner) TintedBitmap("sectorownerbmp", at, k, owner);
            if (own.Secondary is { } second && sideColor(second) is { } invader) TintedBitmap("sectorinvaderbmp", at, k, invader);
        }
        if (isYou) TintedBitmap("sectorselbmp", at, k, YouRing);
        return true;
    }

    private bool TintedBitmap(string stem, NumericsVec2 c, int k, Color tint)
    {
        if (_icons?.Get(stem) is not { } picture) return false;
        _sb.Draw(picture, new Rectangle((int)c.X - picture.Width * k / 2, (int)c.Y - picture.Height * k / 2, picture.Width * k, picture.Height * k),
            null, tint, 0f, Vector2.Zero, SpriteEffects.FlipVertically, 0f);
        return true;
    }

    /// <summary>The original's three pictures of the small map (<c>CortUI/classic</c>, dialog.mdl:1690-1732).</summary>
    private sealed class MinimapPanelArt : IDisposable
    {
        public Texture2D? Panel { get; private init; }
        public Texture2D? Map { get; private init; }
        public Texture2D? Expand { get; private init; }
        public bool AllLoaded => Panel is not null && Map is not null && Expand is not null;

        public static MinimapPanelArt Load(GraphicsDevice device, IAssetSource assets) => new()
        {
            Panel = Picture(device, assets, "minimappanel"), Map = Picture(device, assets, "sectormapbg"),
            Expand = Picture(device, assets, "minimapexpandbtn"),
        };

        private static Texture2D? Picture(GraphicsDevice device, IAssetSource assets, string name)
        {
            string file = $"CortUI/classic/{name}.png";
            try
            {
                if (!assets.Exists(file)) return null;
                using var stream = assets.OpenRead(file);
                var picture = Texture2D.FromStream(device, stream);
                var pixels = new Color[picture.Width * picture.Height];
                picture.GetData(pixels);
                ClearSurround(pixels, picture.Width, picture.Height);
                picture.SetData(pixels);
                return picture;
            }
            catch (Exception e)
            {
                Console.WriteLine($"[monogame] sector-map art '{name}' unavailable: {e.Message}");
                return null;
            }
        }

        public void Dispose() { Panel?.Dispose(); Map?.Dispose(); Expand?.Dispose(); }
    }

    /// <summary>The black around a panel, up to its white line, is not part of it: the original's console is added to the view, where black
    /// is nothing. The dark inside of the line stays.</summary>
    internal static void ClearSurround(Color[] pixels, int width, int height)
    {
        var open = new Stack<int>();
        void Visit(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return;
            int at = y * width + x;
            if (pixels[at].A == 0 || Math.Max(pixels[at].R, Math.Max(pixels[at].G, pixels[at].B)) > 12) return;
            pixels[at] = Color.Transparent;
            open.Push(at);
        }
        for (int x = 0; x < width; x++) { Visit(x, 0); Visit(x, height - 1); }
        for (int y = 0; y < height; y++) { Visit(0, y); Visit(width - 1, y); }
        while (open.TryPop(out int at))
        {
            int x = at % width, y = at / width;
            Visit(x - 1, y); Visit(x + 1, y); Visit(x, y - 1); Visit(x, y + 1);
        }
    }
}
