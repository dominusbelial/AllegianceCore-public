using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CS1 — how a chaff is drawn (<c>visuals.chaff.look</c>), in the order of its choices.</summary>
public enum ChaffLook
{
    /// <summary>Native's one spinning picture at native's size, <see cref="ChaffRenderer"/>. The default.</summary>
    Classic,
    /// <summary>A — a small cloud of bright foil glints that tumble and fade.</summary>
    Glints,
}

/// <summary>One chaff of a frame.</summary>
/// <param name="Radius">Native's growing radius, <see cref="ChaffAnimation.CurrentRadius"/>.</param>
/// <param name="Life">Its whole life in seconds.</param>
/// <param name="Seed">Its own number: the same chaff always scatters the same way.</param>
public readonly record struct ChaffView(Vector3 Pos, float Radius, string Stem, float Roll, float Age, float Life, uint Seed);

/// <summary>One glint of a chaff, relative to its middle.</summary>
/// <param name="Offset">In world units.</param>
/// <param name="Half">Half its length; the width is this times <paramref name="Facing"/>.</param>
/// <param name="Facing">0 edge on .. 1 flat towards the eye.</param>
/// <param name="Light">0..1.</param>
public readonly record struct ChaffGlint(Vector3 Offset, float Half, float Facing, float Angle, float Light, Vector3 Rgb);

/// <summary>CS1 — the pure numbers of look A. It never reaches further out than the port's chaff did before CS1: two radii.</summary>
public static class ChaffGlints
{
    public const int Count = 20;

    /// <summary>How far from the middle anything of look A may reach, for each unit of native's radius.</summary>
    public const float ReachPerRadius = 2f;

    /// <summary>The smallest half length on the screen, in pixels: a far chaff still sparkles.</summary>
    public const float MinHalfPixels = 7f;

    private const float FadeIn = 0.06f, FadeOutFrom = 0.7f;

    public static ChaffLook Of(VisualOptions? options) => (ChaffLook)(options?.Choice(VisualFlags.ChaffLookKey) ?? 0);

    public static uint Seed(long receivedMs, Vector3 at)
        => unchecked((uint)receivedMs * 2654435761u ^ (uint)BitConverter.SingleToInt32Bits(at.X) * 73856093u ^ (uint)BitConverter.SingleToInt32Bits(at.Z) * 19349663u);

    /// <summary>0..1 over a chaff's life: it comes up at once and goes out over the last part.</summary>
    public static float Fade(float age, float life)
        => MathHelper.Clamp(age / FadeIn, 0f, 1f) * MathHelper.Clamp((life - age) / MathF.Max(life * (1f - FadeOutFrom), 1e-3f), 0f, 1f);

    /// <param name="unitsPerPixel">World units that one pixel covers at the chaff's distance.</param>
    public static ChaffGlint At(in ChaffView chaff, int index, float unitsPerPixel)
    {
        float reach = ReachPerRadius * chaff.Radius;
        if (index == 0)   // the light of all the foil together: what is left of a chaff far away
        {
            float flicker = 0.75f + 0.25f * MathF.Sin(chaff.Age * 31f + chaff.Seed % 7u);
            return new(Vector3.Zero, reach, 1f, chaff.Roll, 0.6f * flicker * Fade(chaff.Age, chaff.Life), new Vector3(0.9f, 0.95f, 1f));
        }
        uint n = chaff.Seed + (uint)index * 747796405u;
        float z = Next(ref n) * 2f - 1f, turn = Next(ref n) * MathHelper.TwoPi, flat = MathF.Sqrt(1f - z * z);
        float share = 0.25f + 0.75f * Next(ref n), rate = 5f + 7f * Next(ref n), phase = Next(ref n) * MathF.PI;
        float large = 0.45f + 0.5f * Next(ref n), angle = Next(ref n) * MathF.PI, tone = Next(ref n);
        float half = MathF.Min(MathF.Max(large * chaff.Radius, MinHalfPixels * unitsPerPixel), reach * 0.6f);
        float facing = MathF.Abs(MathF.Cos(phase + rate * chaff.Age));
        // A foil strip flashes for the moment it lies flat towards the eye and is dim the rest of the time.
        float flash = facing * facing; flash *= flash; flash *= flash;
        var rgb = tone < 0.6f ? new Vector3(0.93f, 0.97f, 1f) : tone < 0.85f ? new Vector3(1f, 0.9f, 0.68f) : new Vector3(0.7f, 0.85f, 1f);
        return new(new Vector3(MathF.Cos(turn) * flat, MathF.Sin(turn) * flat, z) * (share * (reach - half)), half, MathF.Max(facing, 0.12f),
            angle + chaff.Roll * (tone - 0.5f), (0.35f + 0.65f * flash) * Fade(chaff.Age, chaff.Life), rgb);
    }

    private static float Next(ref uint state)
    {
        state = unchecked(state * 747796405u + 2891336453u);
        uint word = unchecked(((state >> (int)((state >> 28) + 4)) ^ state) * 277803737u);
        return ((word >> 22) ^ word) * (1f / 4294967296f);
    }
}

/// <summary>CS1 — draws every chaff of a frame in look A with one draw call. The glint's picture is made here: no artwork, no shader file.</summary>
public sealed class ChaffGlintRenderer : IDisposable
{
    /// <summary>More chaff than this at once in one view keep their first ones; a launcher needs seconds for one.</summary>
    public const int MaxChaff = 256;
    private const int Size = 64;

    private readonly GraphicsDevice _gd;
    private readonly BasicEffect _effect;
    private readonly Texture2D _picture;
    private readonly BlendState _additive = new()
    { ColorSourceBlend = Blend.SourceAlpha, AlphaSourceBlend = Blend.SourceAlpha, ColorDestinationBlend = Blend.One, AlphaDestinationBlend = Blend.One };
    private readonly VertexPositionColorTexture[] _corners = new VertexPositionColorTexture[MaxChaff * ChaffGlints.Count * 4];
    private readonly short[] _indices = new short[MaxChaff * ChaffGlints.Count * 6];
    private int _quads;

    public ChaffGlintRenderer(GraphicsDevice gd)
    {
        _gd = gd;
        _picture = new Texture2D(gd, Size, Size);
        var pixels = new Color[Size * Size];
        for (int i = 0; i < pixels.Length; i++)
        {
            float x = MathF.Abs((i % Size + 0.5f) / Size * 2f - 1f), y = MathF.Abs((i / Size + 0.5f) / Size * 2f - 1f), r = x * x + y * y;
            float light = MathF.Exp(-r * 30f) + 0.22f * MathF.Exp(-r * 5f) * (1f - MathF.Min(r, 1f)) + 0.8f * MathF.Exp(-y * 26f) * MathF.Pow(1f - x, 2.2f) + 0.4f * MathF.Exp(-x * 30f) * MathF.Pow(1f - y, 3f);
            byte v = (byte)(255f * MathHelper.Clamp(light, 0f, 1f));
            pixels[i] = new Color(v, v, v, (byte)255);
        }
        _picture.SetData(pixels);
        _effect = new BasicEffect(gd) { TextureEnabled = true, VertexColorEnabled = true, Texture = _picture };
        for (int q = 0; q < MaxChaff * ChaffGlints.Count; q++)
        {
            int v = q * 4, i = q * 6;
            _indices[i] = _indices[i + 3] = (short)v; _indices[i + 1] = (short)(v + 1);
            _indices[i + 2] = _indices[i + 4] = (short)(v + 2); _indices[i + 5] = (short)(v + 3);
        }
    }

    /// <summary>Queue one chaff; <see cref="Draw"/> shows all of them.</summary>
    public void Add(in ChaffView chaff, Vector3 cameraEye, in Matrix view, in Matrix projection)
    {
        if (_quads >= MaxChaff * ChaffGlints.Count || chaff.Radius <= 0f) return;
        var centre = chaff.Pos - cameraEye;
        float depth = -Vector3.Transform(centre, view).Z;
        if (depth <= 0f) return;
        float unitsPerPixel = 2f * depth / (projection.M22 * MathF.Max(_gd.Viewport.Height, 1));
        ProjectileSpriteRenderer.BillboardBasis(view, out var right, out var up);
        for (int i = 0; i < ChaffGlints.Count; i++)
        {
            var glint = ChaffGlints.At(chaff, i, unitsPerPixel);
            var at = centre + glint.Offset;
            float c = MathF.Cos(glint.Angle), s = MathF.Sin(glint.Angle);
            var along = (right * c + up * s) * glint.Half;
            var across = (up * c - right * s) * (glint.Half * (0.35f + 0.65f * glint.Facing));
            var colour = new Color(glint.Rgb.X, glint.Rgb.Y, glint.Rgb.Z, glint.Light);
            int v = _quads++ * 4;
            _corners[v] = new(at - along + across, colour, Vector2.Zero);
            _corners[v + 1] = new(at + along + across, colour, Vector2.UnitX);
            _corners[v + 2] = new(at + along - across, colour, Vector2.One);
            _corners[v + 3] = new(at - along - across, colour, Vector2.UnitY);
        }
    }

    public void Draw(in Matrix view, in Matrix projection)
    {
        if (_quads == 0) return;
        _effect.View = view; _effect.Projection = projection; _effect.World = Matrix.Identity;
        _gd.BlendState = _additive; _gd.DepthStencilState = DepthStencilState.DepthRead; _gd.RasterizerState = RasterizerState.CullNone;
        _effect.CurrentTechnique.Passes[0].Apply();
        _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _corners, 0, _quads * 4, _indices, 0, _quads * 2);
        _gd.BlendState = BlendState.Opaque; _gd.DepthStencilState = DepthStencilState.Default; _gd.RasterizerState = RasterizerState.CullCounterClockwise;
        _quads = 0;
    }

    public void Dispose() { _effect.Dispose(); _picture.Dispose(); _additive.Dispose(); }
}
