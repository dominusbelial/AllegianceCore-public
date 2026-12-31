using System;
using System.Collections.Generic;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// BB3 — draws <see cref="ShockRing"/> around the Volumetric fireballs, which have no ring of their own (the two older
/// tiers draw theirs with their sprites). Call <see cref="Gather"/> once per view, then either <see cref="Draw"/> or
/// the pair <see cref="DrawFar"/> and <see cref="DrawNear"/>.
/// <para>The stock raymarched fireball only adds light, as native's decals do, so the order does not matter; the
/// displaced spheres write depth, so the ring goes after them. With the ejecta look the fireball and its smoke do hide
/// what is behind them, but write no depth. There the ring is drawn as two shares that add up to exactly one ring:
/// the part behind the blast before the fire and smoke, the part in front after them, with a gradual change across the
/// fireball's depth. A hard cut would show as a line through the middle of a ring seen from above.</para>
/// </summary>
public sealed class ShockRingRenderer : IDisposable
{
    /// <summary>The split ring is a grid of this many cells a side, so that the shares can vary over it; a small one has fewer.</summary>
    public const int Cells = 12;

    private readonly ParticleBillboardBatcher _batcher;
    private readonly Texture2D? _texture;   // owned by ExplosionAssets
    private readonly ParticleQuadBuffers _geometry = new();
    private VertexPositionColorTexture[] _vertices = new VertexPositionColorTexture[1024];
    private short[] _indices = new short[4096];
    private readonly List<ParticleBillboardBatcher.AxisQuad> _rings = [];
    private readonly List<float> _fireballs = [];   // each ring's fireball radius
    private readonly List<ParticleBillboardBatcher.AxisQuad> _heavy = [];
    private readonly List<float> _heavyFireballs = [];

    /// <summary><c>visuals.stationRing.look</c>: a destroyed base gets the thick ring (<see cref="HeavyShockRing"/>).</summary>
    public bool HeavyStations { get; set; }

    public ShockRingRenderer(GraphicsDevice gd, Texture2D? texture)
    {
        _batcher = new ParticleBillboardBatcher(gd);
        _texture = texture;
    }

    /// <summary>Collect the ring of every blast that has one now, seen from <paramref name="cameraEye"/>.</summary>
    public void Gather(IReadOnlyList<ExplosionEntity> explosions, short sector, long nowLocalMs, Vector3 cameraEye, in Matrix view) =>
        Collect(explosions, sector, nowLocalMs, cameraEye, view, _rings, _fireballs, HeavyStations ? _heavy : null, _heavyFireballs);

    /// <summary><see cref="Gather"/> without a graphics device.</summary>
    public static void Collect(IReadOnlyList<ExplosionEntity> explosions, short sector, long nowLocalMs, Vector3 cameraEye,
        in Matrix view, List<ParticleBillboardBatcher.AxisQuad> rings, List<float> fireballs,
        List<ParticleBillboardBatcher.AxisQuad>? heavy = null, List<float>? heavyFireballs = null)
    {
        rings.Clear();
        fireballs.Clear();
        heavyFireballs?.Clear();
        heavy?.Clear();
        for (int i = 0; i < explosions.Count; i++)
        {
            var blast = explosions[i];
            if (blast.ClusterId != sector || blast.LooksOnly || !ExplosionPresets.IsKnown(blast.Type)) continue;
            var preset = ExplosionPresets.For(blast.Type);
            float elapsed = Math.Max(0f, (nowLocalMs - blast.ReceivedLocalMs) / 1000f);
            bool thick = heavy is not null && HeavyShockRing.For(blast.Type);
            if ((thick ? HeavyShockRing.At(preset, elapsed) : ExplosionSampler.ShockwaveAt(preset, elapsed)) is not { } wave) continue;
            var centre = PoseConverter.ToXna(blast.Position + blast.Velocity * elapsed) - cameraEye;
            if (ShockRing.At(blast, preset, wave, centre, view) is not { } ring) continue;
            if (thick) { heavy!.Add(ring); heavyFireballs?.Add(preset.RadiusExplosion); }   // and the original's own on its front
            rings.Add(ring);
            fireballs.Add(preset.RadiusExplosion);
        }
    }

    /// <summary>The rings of the last <see cref="Gather"/>.</summary>
    public IReadOnlyList<ParticleBillboardBatcher.AxisQuad> Rings => _rings;

    /// <summary>Whole rings, exactly as the Enhanced tier draws them.</summary>
    public void Draw(Matrix view, Matrix projection)
    {
        if (_texture is not null) _batcher.DrawAxisQuads(_rings, _texture, view, projection);
        DrawHeavy(view, projection, far: null);
    }

    /// <summary>The share of each ring that lies behind the middle of its blast.</summary>
    public void DrawFar(Matrix view, Matrix projection) => DrawShare(view, projection, far: true);

    /// <summary>The rest of each ring.</summary>
    public void DrawNear(Matrix view, Matrix projection) => DrawShare(view, projection, far: false);

    /// <summary>How much of the ring belongs behind the blast at a point <paramref name="depth"/> farther from the
    /// camera than its middle: none in front of the fireball, all behind it, half level with its middle.</summary>
    public static float FarShare(float depth, float fireball) => Math.Clamp(0.5f + depth / (2f * fireball), 0f, 1f);

    /// <summary>The colour of one share at that point. The two always add up to <paramref name="colour"/>.</summary>
    public static Color Share(Color colour, float depth, float fireball, bool far)
    {
        float share = FarShare(depth, fireball);
        byte r = (byte)(colour.R * share), g = (byte)(colour.G * share), b = (byte)(colour.B * share);
        return far ? new Color(r, g, b, colour.A)
            : new Color((byte)(colour.R - r), (byte)(colour.G - g), (byte)(colour.B - b), colour.A);
    }

    private void DrawHeavy(Matrix view, Matrix projection, bool? far)
    {
        if (_texture is null || !HeavyStations || _heavy.Count == 0) return;
        var forward = CameraAxes.From(view).Forward;
        _geometry.Get(HeavyShockRing.Quads, out var verts, out var indices);
        for (int i = 0; i < _heavy.Count; i++)
        {
            HeavyShockRing.Fill(_heavy[i], _heavyFireballs[i], forward, far, verts, indices);
            _batcher.DrawQuads(verts, indices, HeavyShockRing.Quads, _texture, view, projection, _batcher.Additive);
        }
    }

    private void DrawShare(Matrix view, Matrix projection, bool far)
    {
        DrawHeavy(view, projection, far);
        if (_texture is null || _rings.Count == 0) return;
        var forward = CameraAxes.From(view).Forward;
        // HX1 — all rings in one draw: they only add light, so their order does not matter.
        int vertices = 0, indices = 0;
        for (int i = 0; i < _rings.Count; i++)
        {
            int cells = CellsFor(_rings[i], view, projection);
            if (cells == 0) continue;
            int more = (cells + 1) * (cells + 1);
            if (vertices + more > short.MaxValue) Flush();
            if (_vertices.Length < vertices + more) Array.Resize(ref _vertices, Math.Max(2 * _vertices.Length, vertices + more));
            if (_indices.Length < indices + cells * cells * 6) Array.Resize(ref _indices, Math.Max(2 * _indices.Length, indices + cells * cells * 6));
            FillShare(_rings[i], _fireballs[i], forward, far, cells, _vertices.AsSpan(vertices, more), _indices.AsSpan(indices, cells * cells * 6), vertices);
            vertices += more;
            indices += cells * cells * 6;
        }
        Flush();

        void Flush()
        {
            if (indices > 0) _batcher.DrawTriangles(_vertices, vertices, _indices, indices / 3, _texture, view, projection, _batcher.Additive);
            vertices = indices = 0;
        }
    }

    /// <summary>Cells a side for this ring: none when it lies outside the picture, fewer than <see cref="Cells"/> when it is small there.</summary>
    public static int CellsFor(in ParticleBillboardBatcher.AxisQuad ring, in Matrix view, in Matrix projection)
    {
        float reach = MathF.Sqrt(ring.AxisA.LengthSquared() + ring.AxisB.LengthSquared());
        var c = Vector3.TransformNormal(ring.CentreEye, view);   // camera-relative: the view only turns
        float depth = -c.Z;
        if (depth < -reach) return 0;
        // Outside one side of the picture; an eye's picture in VR is not symmetric.
        static bool Beyond(float at, float depth, float reach, float slope) => at - slope * depth > reach * MathF.Sqrt(1f + slope * slope);
        if (Beyond(c.X, depth, reach, (1f + projection.M31) / projection.M11) || Beyond(-c.X, depth, reach, (1f - projection.M31) / projection.M11)
            || Beyond(c.Y, depth, reach, (1f + projection.M32) / projection.M22) || Beyond(-c.Y, depth, reach, (1f - projection.M32) / projection.M22)) return 0;
        if (depth <= reach) return Cells;
        float share = reach * projection.M22 / (depth - reach);   // of half the picture's height
        return share < 0.03f ? 2 : share < 0.12f ? 4 : Cells;
    }

    /// <summary>One share of <paramref name="ring"/> as a grid with the same corners and texture coordinates as the
    /// whole quad. The indices count from <paramref name="first"/>.</summary>
    public static void FillShare(in ParticleBillboardBatcher.AxisQuad ring, float fireball, Vector3 forward, bool far, int cells,
        Span<VertexPositionColorTexture> verts, Span<short> indices, int first)
    {
        int v = 0, at = 0;
        for (int row = 0; row <= cells; row++)
        {
            var along = ring.AxisB * (2f * row / cells - 1f);
            for (int column = 0; column <= cells; column++, v++)
            {
                var offset = ring.AxisA * (2f * column / cells - 1f) + along;
                verts[v] = new(ring.CentreEye + offset, Share(ring.Col, Vector3.Dot(offset, forward), fireball, far),
                    new Vector2(column / (float)cells, row / (float)cells));
                if (row == cells || column == cells) continue;
                int corner = first + v, below = corner + cells + 1;
                indices[at] = (short)corner; indices[at + 1] = (short)(corner + 1); indices[at + 2] = (short)(below + 1);
                indices[at + 3] = (short)corner; indices[at + 4] = (short)(below + 1); indices[at + 5] = (short)below;
                at += 6;
            }
        }
    }

    public void Dispose() => _batcher.Dispose();
}
