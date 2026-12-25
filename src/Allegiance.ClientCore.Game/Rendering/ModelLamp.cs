using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Allegiance.Core;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>NL1 — how the lights of ships, probes and stations are drawn (<c>visuals.modelLights.look</c>), in the order of its choices.</summary>
public enum ModelLightsLook
{
    /// <summary>Native's decal, <see cref="NavStrobeRenderer"/>.</summary>
    Classic,
    /// <summary>A — a small hot lamp in a soft halo, and a little light on the hull around it.</summary>
    Real,
    /// <summary>B — a larger halo, a short level glint in the flash, and more light on the hull.</summary>
    Cinema,
}

/// <summary>One lamp of a frame.</summary>
/// <param name="Position">Relative to the camera.</param>
/// <param name="Unit">Half extent of native's decal at its largest, in world units.</param>
/// <param name="Alpha">The light's own alpha times what a cloak leaves and the fade at the cutoff.</param>
/// <param name="Light">0..1 over a period, with the afterglow.</param>
/// <param name="Flash">0..1, only while native's decal is lit.</param>
/// <param name="Pool">This lamp's share of the light on the hull, 0..1.</param>
public readonly record struct LampView(Vector3 Position, float Unit, Vector3 Rgb, float Alpha, float Light, float Flash, float Pool);

/// <summary>NL1 — what looks A and B make of native's lights. Place, colour, period and phase are the model's, and the peak is at
/// native's moment: a look only shapes the light around them.</summary>
public static class ModelLamp
{
    public static ModelLightsLook Of(VisualOptions? options) => (ModelLightsLook)(options?.Choice(VisualFlags.ModelLightsLookKey)
        ?? VisualFlags.Find(VisualFlags.ModelLightsLookKey)?.DefaultChoiceIndex ?? 0);

    /// <summary>Above native's cutoff the lamps come up over this many pixels of the hull's radius, so that a hull that hovers
    /// around the cutoff does not make its lamps jump.</summary>
    public const float FullPixels = 44f;

    /// <summary>The afterglow right after the flash, the time constant of its fall and the time after the peak when it is gone.</summary>
    public static (float Start, float Fall, float End) Afterglow(ModelLightsLook look)
        => look == ModelLightsLook.Cinema ? (0.60f, 0.20f, 0.75f) : (0.50f, 0.11f, 0.45f);

    /// <summary>The radius of the light on the hull, in <see cref="LampView.Unit"/>s.</summary>
    public static float PoolRadius(ModelLightsLook look) => look == ModelLightsLook.Cinema ? 4.2f : 3.2f;

    /// <summary>What a hull of this radius in pixels shows of the afterglow. Far away there is none: a lamp must not be lit longer
    /// than native's there, or an enemy would be easier to find.</summary>
    public static float AfterglowAt(float pixelRadius) => EffectLooks.Smooth(50f, 130f, pixelRadius);

    /// <summary>Light and flash of a lamp at a time of the model clock.</summary>
    /// <param name="glow">The share of the afterglow that is drawn, <see cref="AfterglowAt"/>.</param>
    public static (float Light, float Flash) At(ModelLightsLook look, float time, in NavStrobeTiming timing, float glow = 1f)
    {
        if (time < timing.Phase || timing.Period <= 0f) return default;
        float flash = Ease(NavStrobeMath.Pulse(time, timing));
        float since = (time - timing.Phase) % timing.Period - (timing.RampUp + timing.Hold);
        if (since <= 0f) return (flash, flash);
        var (start, fall, end) = Afterglow(look);
        end = MathF.Min(end, timing.Period - timing.RampUp - timing.Hold);
        if (since >= end) return (flash, flash);
        float left = 1f - since / end;
        float ember = glow * start * MathF.Exp(-since / fall) * left * (2f - left);
        return (MathF.Max(flash, ember), flash);
    }

    private static float Ease(float v) => v * v * (3f - 2f * v);

    public static void Append(ModelLightsLook look, IReadOnlyList<MdlLight> lights, in Matrix local, float scale, float time,
        float opacity, float pixelRadius, List<LampView> output)
    {
        opacity *= EffectLooks.Smooth(NativeStationLights.CutoffPixels, FullPixels, pixelRadius);
        if (opacity <= 0f || lights.Count == 0) return;
        var shares = Shares(lights);
        float glow = AfterglowAt(pixelRadius);
        for (int i = 0; i < lights.Count; i++)
        {
            var light = lights[i];
            var (lit, flash) = At(look, time, NativeStationLights.TimingOf(light), glow);
            if (lit <= 0.002f || light.Color[3] <= 0f) continue;
            output.Add(new LampView(Vector3.Transform(new Vector3(light.Position[0], light.Position[1], light.Position[2]), local),
                0.5f * scale, new Vector3(light.Color[0], light.Color[1], light.Color[2]), light.Color[3] * opacity, lit, flash, shares[i]));
        }
    }

    /// <summary>Lamps in a row light the same piece of hull. Each gets a share, so the hull under forty lamps is not forty times
    /// as bright as under one. Worked out once for a model.</summary>
    internal static float[] Shares(IReadOnlyList<MdlLight> lights) => Known.GetValue(lights, static list =>
    {
        const float Near = 0.5f * 2.5f;   // model units; the bright part of a pool
        var shares = new float[list.Count];
        for (int i = 0; i < shares.Length; i++)
        {
            float sum = 0f;
            for (int j = 0; j < shares.Length; j++)
            {
                float x = list[i].Position[0] - list[j].Position[0], y = list[i].Position[1] - list[j].Position[1], z = list[i].Position[2] - list[j].Position[2];
                sum += MathF.Max(0f, 1f - (x * x + y * y + z * z) / (Near * Near));
            }
            shares[i] = 1f / MathF.Max(1f, sum);
        }
        return shares;
    });

    private static readonly ConditionalWeakTable<IReadOnlyList<MdlLight>, float[]> Known = new();
}
