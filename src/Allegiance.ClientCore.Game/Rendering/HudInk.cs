using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// CH1 — a colour of the HUD, a pop-up or a panel: what the port draws it with, and what the Classic HUD draws it with. Parts that are the
/// same in every skin keep one constant of this type and come out right in both; a plain teal <see cref="Color"/> would stay teal in
/// Classic (<c>ClassicHudColourTests</c> finds those).
/// <para>The classic side is the original's console: near-black panels, <c>cortText</c> grey-violet writing, dialog yellow for what is chosen
/// (<c>Artwork/dialog.mdl</c>, <c>WinTrek/trekmdl.cpp</c>). Warm colours, white and red mean the same in both and are not changed.</para>
/// <para>Which side is drawn is one switch for the thread that draws, set together with the skin (<c>Game1.CommitHudSkinChange</c>): there is
/// nothing that could be left over. Only the built-in Classic skin sets it; Modern, Jet and the player's own skins get the port's.</para>
/// </summary>
public readonly struct HudInk
{
    /// <summary>The original's own writing, <c>cortText</c> = <c>softText</c> (dialog.mdl).</summary>
    public static readonly Color CortText = new(0.586f, 0.578f, 0.680f);
    /// <summary>The same at full strength, for names and headings.</summary>
    public static readonly Color CortBright = new(0.862f, 0.850f, 1f);
    /// <summary>The original's <c>yellowText</c>: what is chosen or addressed to the player.</summary>
    public static readonly Color DialogYellow = new(0.878f, 0.573f, 0f);

    [ThreadStatic] private static bool _classic, _nativePlaces;
    [ThreadStatic] private static Color _side;

    /// <summary>The built-in Classic HUD is being drawn.</summary>
    public static bool Classic => _classic;
    /// <summary>Its parts also stand where the original had them. Not in VR, where the zones cut the HUD out at the port's places.</summary>
    public static bool NativePlaces => _classic && _nativePlaces;
    /// <summary>The original's <c>hudColor</c>: the own side's colour at <c>g_hudBright</c> 0.85, white before there is a side
    /// (WinTrek.cpp:8674-8682).</summary>
    public static Color Side => _side.A == 0 ? new Color(0.85f, 0.85f, 0.85f) : _side;

    /// <summary>Called where the skin is changed.</summary>
    public static void Show(bool classic, bool nativePlaces = true) => (_classic, _nativePlaces) = (classic, nativePlaces);

    public static void ShowSide(HudColor? side) => _side = side is { } s ? new Color(s.R * 0.85f, s.G * 0.85f, s.B * 0.85f) : default;

    private readonly Color _modern, _native;

    /// <summary>A colour whose classic side follows from the rule.</summary>
    public HudInk(float r, float g, float b, float a = 1f) : this(new Color(r, g, b, a)) { }
    public HudInk(Color modern) : this(modern, ToClassic(modern)) { }
    /// <summary>A colour whose classic side is known.</summary>
    public HudInk(Color modern, Color classic) => (_modern, _native) = (modern, classic);

    public Color Now => _classic ? _native : _modern;
    public byte R => Now.R;
    public byte G => Now.G;
    public byte B => Now.B;
    public byte A => Now.A;
    public static implicit operator Color(HudInk ink) => ink.Now;
    public static Color operator *(HudInk ink, float by) => ink.Now * by;

    public static readonly HudInk Cyan = new(Color.Cyan);
    public static readonly HudInk LightCyan = new(Color.LightCyan);

    /// <summary>A port colour for what is drawn now.</summary>
    public static Color Of(Color modern) => _classic ? ToClassic(modern) : modern;

    /// <summary>The rule. Greens to blues are the port's own palette and become the original's; everything else stays.</summary>
    public static Color ToClassic(Color c)
    {
        int most = Math.Max(c.R, Math.Max(c.G, c.B)), least = Math.Min(c.R, Math.Min(c.G, c.B));
        if (!IsPortHue(c)) return c;
        float v = most / 255f, saturation = (most - least) / (float)most;
        if (v <= 0.18f)
        {
            // A panel. The original's are black glass.
            int grey = (c.R + c.G + c.B) / 5;
            return new Color(grey + (grey + 9) / 10, grey, grey + (grey + 4) / 5, c.A);
        }
        // The bright accents lead the eye: the original does that with yellow.
        var to = saturation >= 0.38f && v >= 0.85f ? DialogYellow : CortBright;
        if (to == DialogYellow) return new Color(to.R, to.G, to.B, c.A);
        // As light as it was, so that nothing gets harder to read.
        float level = MathF.Min(1f, (0.30f * c.R + 0.59f * c.G + 0.11f * c.B) / 255f / 0.87f);
        int green = (int)(to.G * level);
        return new Color(Math.Max(green + 1, (int)(to.R * level)), green, (int)(to.B * level), c.A);
    }

    /// <summary>Whether a colour belongs to the port's palette: green over cyan to blue, and not just grey.</summary>
    public static bool IsPortHue(Color c)
    {
        int most = Math.Max(c.R, Math.Max(c.G, c.B)), least = Math.Min(c.R, Math.Min(c.G, c.B));
        // Cool means that red is the weakest; a hair of tint is grey.
        return c.A > 0 && most > 0 && c.R == least && most - least > Math.Max(2, most * 0.03f);
    }

    // ── fonts ───────────────────────────────────────────────────────────────

    private static readonly ConditionalWeakTable<SpriteFont, SpriteFont> ClassicFonts = new();

    /// <summary>The classic partner of a port font: the original wrote its panes in Verdana, never in a typewriter face.</summary>
    public static void Pair(SpriteFont port, SpriteFont classic) => ClassicFonts.AddOrUpdate(port, classic);

    /// <summary>The font to write with now.</summary>
    public static SpriteFont Font(SpriteFont port) => _classic && ClassicFonts.TryGetValue(port, out var classic) ? classic : port;
}
