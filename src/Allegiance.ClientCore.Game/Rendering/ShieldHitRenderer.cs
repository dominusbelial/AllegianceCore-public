using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FX3 — draws the new looks of a shield hit with ShieldHit.fx: a curved patch on the shield ellipsoid that NG2B gives
/// native's lens, around the same point. The pool decides which hits there are, for how long (native's 0.75 s) and how many a
/// ship can have (four); this only draws them. The hull hides what is behind it (NG2C). Nothing is allocated per draw.</summary>
public sealed class ShieldHitRenderer : IDisposable
{
    public const string ShaderPath = "Content/Shaders/ShieldHit.ogl.mgfxo";

    /// <summary>The own ship's hits, seen from the chase camera right behind it.</summary>
    public const float OwnShipLight = 0.55f;

    /// <summary>The light fades over this share of the shield's length where the shield dips into the hull.</summary>
    public const float SoftShare = 0.07f;

    // A patch that is large on the screen gets the fine net, or its outline shows corners.
    private const int Rings = 12, Sectors = 32, FineRings = 36, FineSectors = 112;
    private const float FinePixels = 140f;

    /// <summary>One colour for every side and weapon: the message names neither, and pale ice reads on red, purple and blue.</summary>
    internal static readonly Vector3 Ice = new(0.40f, 0.74f, 1.0f);

    /// <summary>Light on light that never passes white, so four hits stay four hits.</summary>
    internal static readonly BlendState Screen = new()
    {
        ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.InverseSourceColor,
        AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One,
    };

    private readonly Effect _effect;
    private readonly GraphicsDevice _gd;
    private readonly Texture2D _noise;
    private readonly Texture2D _farAway;
    private readonly (VertexBuffer Corners, IndexBuffer Order) _plain, _fine;
    private readonly RasterizerState _cullNone = new() { CullMode = CullMode.None };
    private readonly EffectParameter _world, _eye, _wave, _tint, _noiseTexture, _screen, _depth, _depthTexture;
    private readonly EffectTechnique _cells, _threads;

    public ShieldHitRenderer(Effect effect)
    {
        _effect = effect;
        _gd = effect.GraphicsDevice;
        _world = P("World"); _eye = P("Eye"); _wave = P("Wave"); _tint = P("Tint"); _noiseTexture = P("NoiseTexture");
        _screen = P("Screen"); _depth = P("Depth"); _depthTexture = P("DepthTexture");
        _cells = T("Cells"); _threads = T("Threads");
        _noise = AlephNoise.Create(_gd);
        _farAway = new Texture2D(_gd, 1, 1);
        _farAway.SetData([Color.White]);
        _plain = Net(Rings, Sectors);
        _fine = Net(FineRings, FineSectors);
    }

    private (VertexBuffer, IndexBuffer) Net(int rings, int sectors)
    {
        var corners = new VertexPosition[(rings + 1) * (sectors + 1)];
        var order = new short[rings * sectors * 6];
        int at = 0;
        for (int r = 0; r <= rings; r++)
            for (int s = 0; s <= sectors; s++)
            {
                float turn = MathHelper.TwoPi * s / sectors;
                corners[r * (sectors + 1) + s] = new(new Vector3(MathF.Cos(turn), MathF.Sin(turn), r / (float)rings));
                if (r == rings || s == sectors) continue;
                int a = r * (sectors + 1) + s, b = a + sectors + 1;
                order[at++] = (short)a; order[at++] = (short)b; order[at++] = (short)(a + 1);
                order[at++] = (short)(a + 1); order[at++] = (short)b; order[at++] = (short)(b + 1);
            }
        var points = new VertexBuffer(_gd, VertexPosition.VertexDeclaration, corners.Length, BufferUsage.WriteOnly);
        points.SetData(corners);
        var triangles = new IndexBuffer(_gd, IndexElementSize.SixteenBits, order.Length, BufferUsage.WriteOnly);
        triangles.SetData(order);
        return (points, triangles);
    }

    private EffectParameter P(string name) => _effect.Parameters[name] ?? throw new InvalidOperationException($"ShieldHit shader has no {name}");
    private EffectTechnique T(string name) => _effect.Techniques[name] ?? throw new InvalidOperationException($"ShieldHit shader has no technique {name}");

    /// <summary>Hits drawn by the last <see cref="Draw"/> (for proofs).</summary>
    public int LastDrawn { get; private set; }

    /// <summary>Half the angle a patch covers, seen from the ship's middle: wide on a fighter, narrow on a capital ship, where
    /// the same angle would light a whole flank. Never narrower than native's 30-degree lens.</summary>
    public static float HalfAngle(float shipRadius)
        => MathHelper.Lerp(1.15f, 0.60f, EffectLooks.Smooth(MathF.Log(10f), MathF.Log(160f), MathF.Log(MathF.Max(shipRadius, 1f))));

    /// <summary>Patch space to the camera-relative world: a unit sphere whose +z points at the hit becomes the ship's shield
    /// ellipsoid. The same surface as <see cref="ShieldFlareCapMath.TransformCapPosition"/>, where the apex is (0,0,-1).</summary>
    public static Matrix PatchWorld(in ShieldFlareView hit, Vector3 cameraEye)
    {
        var o = hit.ShipOrientation;
        var local = o.TimesInverse(hit.HitWorldPos - hit.Center);
        var to = new Vector3(local.X / hit.Ellipse.X, local.Y / hit.Ellipse.Y, local.Z / hit.Ellipse.Z);
        to = to.LengthSquared() > 1e-12f ? Vector3.Normalize(to) : Vector3.Forward;
        // The net lies the same way on the ship whatever side is hit, so neighbouring hits have nearly the same net.
        var side = Vector3.Normalize(Vector3.Cross(MathF.Abs(to.Y) > 0.9f ? Vector3.UnitZ : Vector3.UnitY, to));
        var up = Vector3.Cross(to, side);
        float scale = hit.Radius > 0f ? hit.MeshRadius / hit.Radius : 1f;
        var size = new Vector3(hit.Ellipse.X, hit.Ellipse.Y, hit.Ellipse.Z) * scale;
        Vector3 World(Vector3 v)
        {
            var w = o.Times(new SimVec(v.X * size.X, v.Y * size.Y, v.Z * size.Z));
            return new(w.X, w.Y, w.Z);
        }
        Vector3 x = World(side), y = World(up), z = World(to);
        return new Matrix(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f,
            hit.Center.X - cameraEye.X, hit.Center.Y - cameraEye.Y, hit.Center.Z - cameraEye.Z, 1f);
    }

    /// <summary>What is left of one hit's light when its ship has several: the net and rings of four hits together are not
    /// four times as bright as one, and each still shows.</summary>
    public static float Share(int hitsOnShip) => 1f / (1f + 0.16f * Math.Max(0, hitsOnShip - 1));

    /// <param name="ownShip">The pilot's own ship id; its hits are drawn dimmer.</param>
    public void Draw(ShieldHitLook look, List<ShieldFlareView> hits, short ownShip, Vector3 cameraEye, in Matrix view, in Matrix projection,
        SoftParticleContext? soft = null)
    {
        LastDrawn = 0;
        if (hits.Count == 0 || look == ShieldHitLook.Classic) return;
        var (blend, depth, raster) = (_gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState);
        var sampler = _gd.SamplerStates[0];
        _gd.BlendState = Screen;
        _gd.DepthStencilState = ShieldFlareRenderer.FlareDepth;
        _gd.RasterizerState = _cullNone;
        _effect.CurrentTechnique = look == ShieldHitLook.Cells ? _cells : _threads;
        _noiseTexture.SetValue(_noise);
        // Without true depth (Enhanced holds something else there, LinearDepth.DepthWorldView) the hull cuts the light sharply.
        var scene = soft is { TrueDepth: true, Depth: not null } ? soft : null;
        var secondSampler = _gd.SamplerStates[1];
#if BROWSER
        bool mirrored = DepthTextureBinding.RowsMirrored(_gd);
#else
        bool mirrored = _gd.RenderTargetCount == 0;   // DepthTextureBinding.RowsMirrored, which allocates
#endif
        var inverse = DepthTextureBinding.InvViewport(_gd.Viewport.Width, _gd.Viewport.Height, mirrored);
        _screen.SetValue(new Vector4(inverse, 0f, mirrored ? 1f : 0f));
        _depthTexture.SetValue(scene?.Depth ?? _farAway);
        // The world is camera-relative; an eye of a headset sits a little beside its origin.
        var axes = CameraAxes.From(view);
        var eye = -(axes.Right * view.M41 + axes.Up * view.M42 + axes.Backward * view.M43);
        for (int i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];
            var world = PatchWorld(hit, cameraEye);
            float distance = (world.Translation - eye).Length();
            float reach = MathF.Max(hit.MeshRadius, 0.1f);
            if (Vector3.Dot(world.Translation - eye, axes.Backward) > reach * 1.2f) continue;   // behind the camera
            float angle = HalfAngle(hit.Radius);
            float pixels = reach * angle * projection.M22 * _gd.Viewport.Height * 0.5f / MathF.Max(distance, reach);
            int same = 0;
            for (int j = 0; j < hits.Count; j++) if (hits[j].Target == hit.Target) same++;
            var local = Vector3.Transform(eye, Matrix.Invert(world));
            _world.SetValue(world * view * projection);
            _eye.SetValue(new Vector4(local, EffectLooks.Smooth(14f, 70f, pixels)));
            _wave.SetValue(new Vector4(1f - Math.Clamp(hit.RemainingFrac, 0f, 1f), hit.Seed * 0.618034f % 1f, angle,
                Share(same) * (hit.Target == ownShip ? OwnShipLight : 1f)));
            _tint.SetValue(new Vector4(Ice, 6.5f / angle));
            _depth.SetValue(scene is { } s ? new Vector4(s.Near, s.Far - s.Near, 1f / (reach * SoftShare), 0f) : new Vector4(0f, 1e9f, 1f, 0f));
            _effect.CurrentTechnique.Passes[0].Apply();
            bool fine = pixels > FinePixels;
            var net = fine ? _fine : _plain;
            _gd.SetVertexBuffer(net.Corners);
            _gd.Indices = net.Order;
            _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, fine ? FineRings * FineSectors * 2 : Rings * Sectors * 2);
            LastDrawn++;
        }
        _gd.BlendState = blend;
        _gd.DepthStencilState = depth;
        _gd.RasterizerState = raster;
        if (scene is { } bound) DepthTextureBinding.UnbindDepth(_gd, bound.Depth);   // or the next depth pass reads what it writes
        _gd.SamplerStates[0] = sampler;
        _gd.SamplerStates[1] = secondSampler;
    }

    public void Dispose()
    {
        _noise.Dispose(); _farAway.Dispose(); _cullNone.Dispose();
        _plain.Corners.Dispose(); _plain.Order.Dispose(); _fine.Corners.Dispose(); _fine.Order.Dispose();
    }
}
