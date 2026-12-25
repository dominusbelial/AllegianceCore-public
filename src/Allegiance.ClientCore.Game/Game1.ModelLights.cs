using System.Collections.Generic;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>NL1 — the desktop side of the lights on ships, probes and stations, and of a probe's smoke. Which lights there are,
/// where and when is <see cref="NativeStationLights"/> for every look; <c>visuals.modelLights.look</c> only picks how they are drawn.</summary>
public sealed partial class Game1
{
    private readonly List<LampView> _drawLamps = [];
    private ModelLampRenderer? _modelLampRenderer;
    private bool _modelLampTried;

    /// <summary>The look that is drawn: classic too where the shader is missing, and on Android, where nobody has measured the others.</summary>
    private ModelLightsLook ActiveModelLightsLook()
    {
        var look = ModelLamp.Of(_visuals);
        if (look == ModelLightsLook.Classic || System.OperatingSystem.IsAndroid()) return ModelLightsLook.Classic;
        if (!_modelLampTried)
        {
            _modelLampTried = true;
            if (_shaders?.Load(ModelLampRenderer.ShaderPath) is { } effect) _modelLampRenderer = new ModelLampRenderer(effect);
        }
        return _modelLampRenderer is null ? ModelLightsLook.Classic : look;
    }

    /// <summary>Queues the lights of one drawn model.</summary>
    private void AddModelLights(IReadOnlyList<MdlLight> lights, Vector3 position, in Matrix rotation, float radius, float scale,
        Vector3 cameraEye, in Matrix view, in Matrix proj, float opacity = 1f)
        => NativeScene.AppendModelLights(ActiveModelLightsLook(), lights, position, rotation, radius, scale, cameraEye, view, proj,
            GraphicsDevice.Viewport.Width, (float)_nowSeconds, opacity, _drawNavStrobes, _drawLamps);

    /// <summary>Queues the lights of every ship whose hull this frame draws. A hull that is not the original model has no light
    /// data and keeps the three invented lights.</summary>
    private void AddShipLights(short me, Vector3 cameraEye, in Matrix view, in Matrix proj, double seconds)
    {
        foreach (var (id, ship) in _navStrobeEmitters)
        {
            var at = PoseConverter.ToXna(ship.Position);
            // The same tests as the hull itself (native: thinggeo.cpp:1595-1650 draws both or neither).
            if (InsideHull(id, me) || !_frame.DrawShips.Contains(id) || OutsideBenchmarkView(at, cameraEye)
                || OutsideRadialView(at, cameraEye, ship.Radius)) continue;
            float opacity = NativeScene.Opacity(_cloakedShips.Contains(id), seconds);
            if (NativeShipLightsFor(id) is { } native)
                AddModelLights(native.Lights, at, PoseConverter.ToXnaRotation(ship.Orientation), ship.Radius, native.Scale, cameraEye, view, proj, opacity);
            else
                NativeScene.AppendShipStrobes(ship.Position, ship.Orientation, ship.Radius, true, (float)_nowSeconds, _drawNavStrobes, opacity);
        }
    }

    /// <summary>The lights of the native model this ship is drawn with, also when a remodel or an HD skin stands in its place;
    /// null when it is drawn with something else.</summary>
    private (IReadOnlyList<MdlLight> Lights, float Scale)? NativeShipLightsFor(short id)
        => ShipsNativeFor(id) && _nativeShipRefById.TryGetValue(id, out var nref) && nref?.ModelStem is { } stem
            && _nativeShipRenderer.MeshFor(stem, nref.Look) is not null ? (_nativeShipRenderer.LightsFor(stem), nref.NativeScale) : null;

    private float ProbeScale(short typeId, ProbeRenderer renderer)
        => _shopCatalog?.ProbeTypes?.TryGetValue(typeId, out var type) == true && renderer.MeshRadius > 0 ? type.Radius / renderer.MeshRadius : 1;

    /// <summary>The probes in the scene's true depth, at the places where the colour pass draws them.</summary>
    private void DrawProbeDepth(Vector3 cameraEye, in Matrix view, in Matrix projection, Microsoft.Xna.Framework.Graphics.Effect depth, float near, float far)
    {
        foreach (var (_, probe) in _frame.Probes)
        {
            var at = PoseConverter.ToXna(probe.Position);
            if (OutsideRadialView(at, cameraEye)) continue;
            var renderer = ProbeRendererFor(probe.ProbetypeId) ?? _probeRenderer;
            renderer.DrawDepth(Matrix.CreateScale(ProbeScale(probe.ProbetypeId, renderer)) * Matrix.CreateTranslation(at - cameraEye), view, projection, depth, near, far);
        }
    }

    /// <summary>One frame of smoke from every damaged probe that is drawn, into the ships' own pool.</summary>
    private void EmitProbeSmoke(Vector3 cameraEye, float dt)
    {
        foreach (var (id, probe) in _frame.Probes)
            if (_shopCatalog?.ProbeTypes?.TryGetValue(probe.ProbetypeId, out var type) == true
                && !OutsideRadialView(PoseConverter.ToXna(probe.Position), cameraEye))
                ProbeDamageSmoke.Emit(_damageDebris, id, probe.Position, type.Radius, probe.Fraction, dt, _trailRandom,
                    Vector3.Distance(PoseConverter.ToXna(probe.Position), cameraEye));
    }

    private void DrawSceneStrobes(short me, Vector3 cameraEye, Matrix view, Matrix proj, double seconds)
    {
        AddShipLights(me, cameraEye, view, proj, seconds);
        _navStrobeRenderer.Draw(_drawNavStrobes, cameraEye, view, proj);
        _modelLampRenderer?.Draw(ActiveModelLightsLook(), _drawLamps, view, proj, _softContext, _upscaling.Effects == EffectsDetail.Low);
    }
}
