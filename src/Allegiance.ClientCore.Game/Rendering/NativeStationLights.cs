using System.Collections.Generic;
using Allegiance.Core;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Native LightsGeo decals of ships, stations and probes, using the same flip, scale and
/// orientation as the mesh (thinggeo.cpp:1482-1510). Serialized SS groups include
/// a station's bay approach rows; no separate procedural runway effect is needed.
/// NL1 — every ship of a type blinks in step, as do all types: a model is loaded once
/// (engine/modeler.cpp:2590-2598), so its lights are one object on the one "time" of the model
/// namespace (efapp.cpp:672,691), and all shipped lights have phase 0 and period 1.25 s.</summary>
public static class NativeStationLights
{
    /// <summary>Native lights require a projected radius above 32 px
    /// (thinggeo.cpp:1618-1630). GetImageRadius measures a horizontal eye-space
    /// offset (context.cpp:1858-1871), so depth, not radial distance, determines
    /// the projected radius even for a station near the edge of the screen.</summary>
    public const float CutoffPixels = 32f;

    public static bool IsVisible(Vector3 eyeRelative, float radius, Matrix view,
        Matrix projection, float viewportWidth)
        => PixelRadius(eyeRelative, radius, view, projection, viewportWidth) > CutoffPixels;

    /// <summary>The projected radius native compares with the cutoff; 0 behind the camera.</summary>
    public static float PixelRadius(Vector3 eyeRelative, float radius, in Matrix view, in Matrix projection, float viewportWidth)
    {
        var eye = Vector3.Transform(eyeRelative, view);
        if (eye.Z >= 0f || radius <= 0f || viewportWidth <= 0f) return 0f;
        return radius * projection.M11 * (viewportWidth * 0.5f) / -eye.Z;
    }

    public static void Append(IReadOnlyList<MdlLight> lights, Matrix world, float scale,
        float time, List<NavStrobeView> output)
        => AppendLocal(lights, NativeStationResolver.NoseFlip * Matrix.CreateScale(scale) * world, scale, time, 1f, output);

    /// <summary>The lights of one model.</summary>
    /// <param name="local">Model space to world, exactly as the mesh is drawn.</param>
    /// <param name="opacity">What is left of the light on a hull that is drawn half transparent (a cloak).</param>
    public static void AppendLocal(IReadOnlyList<MdlLight> lights, in Matrix local, float scale,
        float time, float opacity, List<NavStrobeView> output)
    {
        for (int i = 0; i < lights.Count; i++)
        {
            var light = lights[i];
            // Native does not wrap negative time-phase forward into the first
            // period (efapp.cpp:180-194); a future phase has not flashed yet.
            if (time < light.Phase) continue;
            float pulse = NavStrobeMath.Pulse(time, TimingOf(light));
            if (pulse <= 0f) continue;
            var position = Vector3.Transform(new Vector3(light.Position[0],
                light.Position[1], light.Position[2]), local);
            // DrawDecal's scale is the quad half extent, transformed by the
            // model scale (context.cpp:209-225, 2312-2317), not station radius.
            output.Add(new NavStrobeView(new(position.X, position.Y, position.Z),
                0.5f * scale * pulse,
                new Vector3(light.Color[0], light.Color[1], light.Color[2]), light.Color[3] * opacity));
        }
    }

    internal static NavStrobeTiming TimingOf(MdlLight light)
        => new(light.Period, light.Phase, light.RampUp, light.Hold, light.RampDown);
}
