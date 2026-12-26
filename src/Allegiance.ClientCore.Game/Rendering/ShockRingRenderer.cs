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
    /// <summary>The split ring is a grid of this many cells a side, so that the shares can vary over it.</summary>
    public const int Cells = 12;

    private readonly ParticleBillboardBatcher _batcher;
    private readonly Texture2D? _texture;   // owned by ExplosionAssets
    private readonly ParticleQuadBuffers _geometry = new();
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
            if (blast.ClusterId != sector || !ExplosionPresets.IsKnown(blast.Type)) continue;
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
        _geometry.Get(Cells * Cells, out var verts, out var indices);
        for (int i = 0; i < _rings.Count; i++)
        {
            FillShare(_rings[i], _fireballs[i], forward, far, verts, indices);
            _batcher.DrawQuads(verts, indices, Cells * Cells, _texture, view, projection, _batcher.Additive);
        }
    }

    /// <summary>One share of <paramref name="ring"/> as a grid with the same corners and texture coordinates as the
    /// whole quad.</summary>
    public static void FillShare(in ParticleBillboardBatcher.AxisQuad ring, float fireball, Vector3 forward, bool far,
        VertexPositionColorTexture[] verts, short[] indices)
    {
        int v = 0, at = 0;
        for (int row = 0; row < Cells; row++)
            for (int column = 0; column < Cells; column++)
            {
                verts[v] = Corner(ring, column, row, fireball, forward, far);
                verts[v + 1] = Corner(ring, column + 1, row, fireball, forward, far);
                verts[v + 2] = Corner(ring, column + 1, row + 1, fireball, forward, far);
                verts[v + 3] = Corner(ring, column, row + 1, fireball, forward, far);
                indices[at] = (short)v; indices[at + 1] = (short)(v + 1); indices[at + 2] = (short)(v + 2);
                indices[at + 3] = (short)v; indices[at + 4] = (short)(v + 2); indices[at + 5] = (short)(v + 3);
                v += 4; at += 6;
            }
    }

    private static VertexPositionColorTexture Corner(in ParticleBillboardBatcher.AxisQuad ring, int column, int row,
        float fireball, Vector3 forward, bool far)
    {
        float u = column / (float)Cells, v = row / (float)Cells;
        var offset = ring.AxisA * (2f * u - 1f) + ring.AxisB * (2f * v - 1f);
        return new(ring.CentreEye + offset, Share(ring.Col, Vector3.Dot(offset, forward), fireball, far), new Vector2(u, v));
    }

    public void Dispose() => _batcher.Dispose();
}
