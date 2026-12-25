using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>SM1 — how the marks on the sector map are drawn (<c>visuals.sectorMap.look</c>), in the order of its choices. What they say
/// is the same in both.</summary>
public enum SectorMapLook
{
    /// <summary>Native's dots, at most seven ships a team, and native's pictures (<c>WinTrek/sectormap.cpp:1101-1265</c>).</summary>
    Classic,
    /// <summary>The port's own: a plate in the team's colour with the number of ships, and quiet rings.</summary>
    Plates,
}

/// <summary>SM1 — the marks and how to draw them, for one picture of the map.</summary>
public readonly record struct SectorMapMarkFrame(SectorMapMarks Marks, SectorMapLook Look, bool ColorBlindSafe = false)
{
    public static SectorMapLook LookOf(VisualOptions? visuals) =>
        visuals is null ? SectorMapLook.Plates : (SectorMapLook)visuals.Choice(VisualFlags.SectorMapLookKey);
}

/// <summary>SM1 — team colours for a picture that shows up to six teams beside each other.</summary>
public static class SectorMapColors
{
    /// <summary>The least distance between two teams in OKLab. Two greens of native's six come close to it.</summary>
    public const float Apart = 0.11f;
    /// <summary>The least brightness on the dark map; native's purple is below it.</summary>
    public const float Bright = 0.17f;

    /// <summary>The colours to draw with. The colour-blind palette of the HUD has one colour for native's gold and pink and one for its two
    /// greens; here the later team takes a safe colour that is still free. <paramref name="adjust"/> also lifts dark colours and
    /// pushes close ones apart.</summary>
    public static void Resolve(SectorMapMarks marks, bool colorBlindSafe, bool adjust, Span<Color> into)
    {
        for (int i = 0; i < into.Length; i++)
        {
            Color color = marks.SideColor(i);
            if (colorBlindSafe)
            {
                color = HudPalette.Side(color);
                if (into[..i].Contains(color))
                    foreach (var free in HudPalette.Safe)
                        if (!into[..i].Contains(free)) { color = free; break; }
            }
            into[i] = color;
        }
        if (!adjust) return;
        for (int i = 0; i < into.Length; i++)
        {
            Color source = into[i];
            for (int step = 0; step <= 12; step++)
            {
                Color lighter = Color.Lerp(source, Color.White, step * 0.06f);
                if (Luminance(lighter) >= Bright && IsApart(lighter, into[..i])) { into[i] = lighter; break; }
                Color darker = Color.Lerp(source, Color.Black, step * 0.04f);
                if (Luminance(darker) >= Bright && IsApart(darker, into[..i])) { into[i] = darker; break; }
            }
        }
    }

    private static bool IsApart(Color color, ReadOnlySpan<Color> others)
    {
        foreach (var other in others) if (Distance(color, other) < Apart) return false;
        return true;
    }

    public static float Luminance(Color c) => 0.2126f * Linear(c.R) + 0.7152f * Linear(c.G) + 0.0722f * Linear(c.B);
    public static float Distance(Color a, Color b) => Vector3.Distance(OkLab(a), OkLab(b));
    /// <summary>Dark or white figures, whichever reads better on this colour.</summary>
    public static Color Ink(Color plate) => Luminance(plate) > 0.18f ? new(6, 14, 18) : Color.White;

    private static float Linear(byte v)
    {
        float x = v / 255f;
        return x <= 0.04045f ? x / 12.92f : MathF.Pow((x + 0.055f) / 1.055f, 2.4f);
    }

    private static Vector3 OkLab(Color c)
    {
        float r = Linear(c.R), g = Linear(c.G), b = Linear(c.B);
        float l = MathF.Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b);
        float m = MathF.Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b);
        float s = MathF.Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b);
        return new(0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
            1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
            0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }
}
