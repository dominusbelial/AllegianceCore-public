using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>DF1 — what the screen does when your own ship is hit (<c>visuals.damageFlash.look</c>), in the order of its choices.
/// All three are the port's own: native only blinks the hull and shield gauges (<c>Artwork/dialog.mdl:2403-2506</c>,
/// <c>WinTrek/WinTrek.cpp:8937-8955</c>), and those blink the same with every choice.</summary>
public enum DamageFlashLook
{
    /// <summary>The whole view turns red, a quarter of a second on and off for two seconds (P228).</summary>
    Full,
    /// <summary>Red light at the edges of the screen that fades smoothly; the middle stays clear.</summary>
    Edge,
    /// <summary>Nothing, as in native.</summary>
    Off,
}

/// <summary>DF1 — the red light at the edges of the screen: its shape and its picture.</summary>
public static class DamageGlow
{
    public const int Width = 384, Height = 216;

    /// <summary>How much of the scene the light hides in the outermost corner at full strength.</summary>
    public const float MaxOpacity = 0.5f;

    private static readonly Vector3 Red = new(0.86f, 0.045f, 0.03f);

    public static DamageFlashLook Look(VisualOptions? options) => (DamageFlashLook)(options?.Choice(VisualFlags.DamageFlashLookKey)
        ?? VisualFlags.Find(VisualFlags.DamageFlashLookKey)?.DefaultChoiceIndex ?? 0);

    /// <summary>What the frame carries: null is the full red view, 0 draws nothing.</summary>
    public static float? ForFrame(DamageFlashLook look, float strength) => look switch
    {
        DamageFlashLook.Full => null,
        DamageFlashLook.Edge => strength,
        _ => 0f,
    };

    /// <summary>The light at a place of the screen, 0..1. <paramref name="x"/> and <paramref name="y"/> run from -1 to 1.
    /// Nothing within two thirds of the way to an edge.</summary>
    public static float At(float x, float y)
    {
        x = MathF.Abs(x);
        y = MathF.Abs(y);
        float d = MathF.Pow(x * x * x * x + y * y * y * y, 0.25f);   // a rounded frame; 1 in the middle of an edge, 1.19 in a corner
        float t = Math.Clamp((d - 0.68f) / 0.51f, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>The picture, stretched over the whole view. A fixed grain of half a step hides the bands of a wide, dark gradient.</summary>
    public static Texture2D Create(GraphicsDevice device)
    {
        var pixels = new Color[Width * Height];
        uint seed = 0x9E3779B9;
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                float light = At((x + 0.5f) / Width * 2f - 1f, (y + 0.5f) / Height * 2f - 1f);
                if (light <= 0f) continue;
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                float grain = (seed & 0xFFFF) / 65535f - 0.5f;
                float a = Math.Clamp(light * 255f + grain, 0f, 255f);
                pixels[y * Width + x] = new Color((byte)(Red.X * a + 0.5f), (byte)(Red.Y * a + 0.5f), (byte)(Red.Z * a + 0.5f), (byte)(a + 0.5f));
            }
        var texture = new Texture2D(device, Width, Height, false, SurfaceFormat.Color);
        texture.SetData(pixels);
        return texture;
    }
}
