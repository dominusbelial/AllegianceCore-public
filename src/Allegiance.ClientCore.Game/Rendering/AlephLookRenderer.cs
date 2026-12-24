using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>AL1 — draws the looks of <see cref="AlephLook"/> with AlephLook.fx: one camera-facing quad per aleph, standing in
/// the plane through the aleph's centre. The depth test against that plane puts the whole aleph behind everything on the
/// near side of its centre and in front of everything beyond it, on every effects tier. Nothing is allocated per draw.</summary>
public sealed class AlephLookRenderer : IDisposable
{
    public const string ShaderPath = "Content/Shaders/AlephLook.ogl.mgfxo";

    /// <summary>Below this radius in pixels the shader takes fewer steps. By then <see cref="Detail"/> has already faded the
    /// fine structure out, so the change does not show.</summary>
    public const float FarPixels = 46f;

    private readonly Effect _effect;
    private readonly GraphicsDevice _gd;
    private readonly Texture2D _noise;
    private readonly VertexPosition[] _corners = new VertexPosition[4];
    private static readonly short[] Quad = [0, 1, 2, 2, 1, 3];
    private readonly EffectParameter _viewProj, _eye, _axisX, _axisY, _axisZ, _core, _mid, _edge, _flow, _turn, _noiseTexture, _skyTexture;
    private readonly EffectTechnique[] _near, _far;
    private readonly EffectTechnique _bentSky;
    private readonly RasterizerState _cullNone = new() { CullMode = CullMode.None };

    /// <summary>Premultiplied: light is added, and matter hides what is behind it.</summary>
    internal static readonly BlendState Over = new()
    {
        ColorSourceBlend = Blend.One, AlphaSourceBlend = Blend.One,
        ColorDestinationBlend = Blend.InverseSourceAlpha, AlphaDestinationBlend = Blend.InverseSourceAlpha,
    };

    public AlephLookRenderer(Effect effect)
    {
        _effect = effect;
        _gd = effect.GraphicsDevice;
        _noise = AlephNoise.Create(_gd);
        _viewProj = P("ViewProj"); _eye = P("Eye"); _axisX = P("AxisX"); _axisY = P("AxisY"); _axisZ = P("AxisZ");
        _core = P("Core"); _mid = P("Mid"); _edge = P("Edge"); _flow = P("Flow"); _turn = P("Turn");
        _noiseTexture = P("NoiseTexture"); _skyTexture = P("SkyTexture");
        _near = [T("Well"), T("Spiral"), T("Bent")];
        _far = [T("WellFar"), T("SpiralFar"), T("Bent")];
        _bentSky = T("BentSky");
    }

    private EffectParameter P(string name) => _effect.Parameters[name]
        ?? throw new InvalidOperationException($"AlephLook shader has no {name}");
    private EffectTechnique T(string name) => _effect.Techniques[name]
        ?? throw new InvalidOperationException($"AlephLook shader has no technique {name}");

    /// <summary>How much fine structure to draw, 0..1, for an aleph with this drawn radius in pixels.</summary>
    public static float Detail(float pixels) => Smooth(30f, 150f, pixels);

    /// <summary>How much of a look is left at this drawn radius in pixels. The classic funnel grows dim with distance by
    /// itself: its thin arms average out with the dark between them. The new looks have more matter, so they fade on purpose,
    /// down to a share at which the whole aleph is no brighter than the classic one (ALEPH_LOOK_AL1.md, "Fair play"). The
    /// star is not part of this: it is the same in every look.</summary>
    public static float Fade(AlephLook look, float pixels)
    {
        float far = look switch { AlephLook.Well => 0.055f, AlephLook.Spiral => 0.075f, _ => 0.070f };
        return MathHelper.Lerp(far, 1f, Smooth(MathF.Log(24f), MathF.Log(170f), MathF.Log(MathF.Max(pixels, 1f))));
    }

    /// <summary>How much the matter hides, 0..1. A camera behind the disc and inside the throat is the arrival view: the own
    /// ship flies ahead of it, so there the matter only glows.</summary>
    public static float Opacity(Vector3 localEye)
    {
        float distance = localEye.Length();
        float inside = 1f - Smooth(0.75f, 1.35f, distance);
        float behind = Smooth(-0.10f, 0.10f, localEye.Z);
        return 1f - 0.9f * inside * behind;
    }

    private static float Smooth(float from, float to, float v)
    {
        float t = Math.Clamp((v - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <param name="sky">Set only for the first of the two passes of <see cref="AlephLook.Bent"/>: draw this sector's sky bent
    /// around the aleph, and nothing else. It belongs to the background, before anything solid.</param>
    /// <param name="gain">Light of an optional transit pulse; 1 at rest.</param>
    public void Draw(AlephLook look, in Matrix world, in Matrix view, in Matrix projection, float worldRadius, double seconds,
        in AlephPalette palette, float gain, float destabilise, TextureCube? sky, float pixels)
    {
        var centre = world.Translation;
        // The world is camera-relative; an eye of a headset sits a little beside its origin.
        var axes = CameraAxes.From(view);
        var eye = -(axes.Right * view.M41 + axes.Up * view.M42 + axes.Backward * view.M43);
        var x = Vector3.Normalize(new(world.M11, world.M12, world.M13)) / worldRadius;
        var y = Vector3.Normalize(new(world.M21, world.M22, world.M23)) / worldRadius;
        var z = Vector3.Normalize(new(world.M31, world.M32, world.M33)) / worldRadius;
        var from = eye - centre;
        var local = new Vector3(Vector3.Dot(from, x), Vector3.Dot(from, y), Vector3.Dot(from, z));
        if (!Place(centre - eye, eye, view, projection, worldRadius * AlephLookShape.Reach)) return;

        _viewProj.SetValue(view * projection);
        _eye.SetValue(new Vector4(local, Opacity(local)));
        _axisX.SetValue(new Vector4(x, eye.X)); _axisY.SetValue(new Vector4(y, eye.Y)); _axisZ.SetValue(new Vector4(z, eye.Z));
        _core.SetValue(new Vector4(palette.Core, Math.Clamp(gain, 0f, 8f)));
        _mid.SetValue(new Vector4(palette.Mid, Math.Clamp(destabilise, 0f, 1f)));
        _edge.SetValue(new Vector4(palette.Edge, Detail(pixels)));
        _flow.SetValue(AlephFlow.Offsets(seconds));
        _turn.SetValue(new Vector4(AlephFlow.Arms(seconds), sky is null ? 0f : 1f, 0.22f, Fade(look, pixels)));
        _noiseTexture.SetValue(_noise);
        _skyTexture.SetValue(sky);
        _effect.CurrentTechnique = sky is not null ? _bentSky : (pixels < FarPixels ? _far : _near)[(int)look - 1];

        _gd.BlendState = Over;
        _gd.DepthStencilState = DepthStencilState.DepthRead;
        _gd.RasterizerState = _cullNone;
        _effect.CurrentTechnique.Passes[0].Apply();
        _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _corners, 0, 4, Quad, 0, 2, VertexPosition.VertexDeclaration);
        _gd.Textures[1] = null;   // the sky cube is a render target again next frame
    }

    /// <summary>The quad: parallel to the screen, at the depth of the centre, and large enough for a ball of
    /// <paramref name="reach"/>. With the camera in or near that ball it covers the view and never comes closer than twice
    /// the near plane. False when the ball is out of sight behind the camera.</summary>
    private bool Place(Vector3 toCentre, Vector3 eye, in Matrix view, in Matrix projection, float reach)
    {
        var right = new Vector3(view.M11, view.M21, view.M31);
        var up = new Vector3(view.M12, view.M22, view.M32);
        var forward = -new Vector3(view.M13, view.M23, view.M33);
        float depth = Vector3.Dot(toCentre, forward), distance = toCentre.Length();
        if (depth < -reach) return false;
        bool perspective = projection.M44 == 0f;
        Vector3 middle;
        float halfX, halfY;
        if (!perspective)
        {
            middle = eye + toCentre;
            halfX = halfY = reach;
        }
        else if (depth > reach * 1.25f)
        {
            // The outline of a ball in perspective: a cone of half-angle asin(reach / distance) around its centre.
            middle = eye + toCentre;
            halfX = halfY = reach * distance / MathF.Sqrt(distance * distance - reach * reach) * (distance / depth) * 1.02f;
        }
        else
        {
            float near = projection.M43 / projection.M33;
            depth = MathF.Max(depth, near * 2f);
            // Off-centre projections (headset eyes) reach further to one side.
            halfX = depth * (1f + MathF.Abs(projection.M31)) / projection.M11 * 1.02f;
            halfY = depth * (1f + MathF.Abs(projection.M32)) / projection.M22 * 1.02f;
            middle = eye + forward * depth;
        }
        _corners[0].Position = middle - right * halfX + up * halfY;
        _corners[1].Position = middle + right * halfX + up * halfY;
        _corners[2].Position = middle - right * halfX - up * halfY;
        _corners[3].Position = middle + right * halfX - up * halfY;
        return true;
    }

    public void Dispose()
    {
        _noise.Dispose();
        _cullNone.Dispose();
    }
}
