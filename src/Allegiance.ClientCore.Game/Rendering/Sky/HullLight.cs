using System.Numerics;
using Allegiance.Core.Rendering;
using Sim = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// SK2 — the light of a sector's sky on ships, stations and asteroids, made from <see cref="SectorLook"/> and <see cref="SkyLight"/>
/// and nothing else. It is a <see cref="SectorLighting"/> of three parts beside native's key light, which stays as it is:
/// <list type="bullet">
/// <item>the ambient light in a little of the sky's colour, as bright as before;</item>
/// <item>a soft light from the side of the sky that is brightest;</item>
/// <item>native's second light about as bright as it was, but in the sky's colour instead of the constant blue
/// (Igc/clusterIGC.h:321-324).</item>
/// </list>
/// Three directional lights and an ambient are what both ways of drawing a model can do (the HD shader and BasicEffect), so every model
/// gets the same light, near or far, with or without HD maps.
/// </summary>
public static class HullLight
{
    /// <summary>Seconds until a sky that was not ready yet shows on the hulls.</summary>
    public const float FadeSeconds = 0.4f;

    /// <summary>The weakest channel of each light, as a share of its strongest. Paint in side colours must keep its colour, and
    /// native's own second light has a red of zero. Set at full brightness: the display curve makes the share of a dimmer light a little smaller (0.03 at the usual strengths).</summary>
    public const float AmbientPurity = 0.82f, BackPurity = 0.80f, CloudPurity = 0.50f;

    /// <summary>The second light against native's. Its blue was a contrast to a red sky; without it a little more brightness makes up for some
    /// of that.</summary>
    public const float BackGain = 1.15f;

    /// <summary>Brightness of the light from the cloud, as displayed on white: a hardly visible sky and the brightest ones.</summary>
    public const float CloudLeast = 0.22f, CloudMost = 0.48f;

    /// <summary>How bright a reflected cloud is on bare metal, as a share of its light.</summary>
    public const float Reflection = 0.75f;

    /// <param name="strength">0 = native's light, 1 = the sky's.</param>
    public static SectorLighting For(SectorLighting native, SkyLight sky, float strength = 1f)
    {
        if (strength <= 0f) return native;
        var toward = Brightest(sky);
        var bright = sky.Toward(toward);
        float most = SkyMath.Luminance(bright), least = SkyMath.Luminance(sky.Toward(-toward));
        var second = -Vec(native.KeyDirection);
        // What the back of a hull sees: the sky there, but mostly the average, because dark parts of a sky have no colour of their own.
        var behind = sky.Toward(-second) + sky.Mean * 2f;

        var cloud = Shown(Tinted(bright, CloudPurity)
            * Linear(CloudLeast + (CloudMost - CloudLeast) * Math.Clamp(MathF.Sqrt(most / BrightSky), 0f, 1f))
            * Math.Clamp((most - least) / Math.Max(most, 1e-6f), 0f, 1f));
        var ambientTint = Tinted(sky.Mean, AmbientPurity);
        var floor = ShipRenderer.ShipAmbientFloor;
        var ambient = Shown(ambientTint * SkyMath.Luminance(Linear(Vec(native.Ambient))));
        var raised = Shown(ambientTint * SkyMath.Luminance(Linear(new Vector3(floor.X, floor.Y, floor.Z))));
        var back = Shown(Tinted(behind, BackPurity) * BackGain * SkyMath.Luminance(Linear(Vec(native.AltColor))));

        return native with
        {
            Ambient = Mix(native.Ambient, ambient, strength),
            AltColor = Mix(native.AltColor, back, strength),
            Sky = new SkyFill(To(toward), To(cloud * strength), Mix(new Sim(floor.X, floor.Y, floor.Z), raised, strength), Reflection * strength),
        };
    }

    /// <summary>The light a surface with this normal receives from everything but the key light, as displayed: what both ways of
    /// drawing add up. For tests and measurements.</summary>
    public static Vector3 Fill(SectorLighting light, Vector3 normal, bool raised)
    {
        var ambient = Vec(light.Ambient);
        if (raised) ambient = Vector3.Max(ambient, light.Sky is { } s ? Vec(s.RaisedAmbient) : new(ShipRenderer.ShipAmbientFloor.X, ShipRenderer.ShipAmbientFloor.Y, ShipRenderer.ShipAmbientFloor.Z));
        var sum = ambient + Vec(light.AltColor) * Math.Max(0f, -Vector3.Dot(normal, Vec(light.AltDirection)));
        if (light.Sky is { } sky) sum += Vec(sky.Colour) * Math.Max(0f, Vector3.Dot(normal, Vec(sky.Toward)));
        return sum;
    }

    /// <summary>The ambient light of ships and HD models: never below the readable floor (P530, P800).</summary>
    public static Microsoft.Xna.Framework.Vector3 ShipAmbient(SectorLighting? light)
        => light is not { } l ? ShipRenderer.ShipAmbientFloor
            : Microsoft.Xna.Framework.Vector3.Max(new(l.Ambient.X, l.Ambient.Y, l.Ambient.Z),
                l.Sky is { } sky ? new(sky.RaisedAmbient.X, sky.RaisedAmbient.Y, sky.RaisedAmbient.Z) : ShipRenderer.ShipAmbientFloor);

    /// <summary>Light received from the brightest side of the brightest skies.</summary>
    private const float BrightSky = 0.008f;

    /// <summary>Where the sky is brightest on the whole: the slope of its average light.</summary>
    internal static Vector3 Brightest(SkyLight sky)
    {
        var c = sky.Coefficients;
        var slope = new Vector3(SkyMath.Luminance(c[3]), SkyMath.Luminance(c[1]), SkyMath.Luminance(c[2]));
        return slope.LengthSquared() > 1e-16f ? SkyMath.Normalize(slope) : Vector3.UnitZ;
    }

    /// <summary>Linear light of luminance 1 in this colour, made paler until its weakest displayed channel is <paramref name="least"/> of the
    /// strongest.</summary>
    private static Vector3 Tinted(Vector3 linear, float least)
    {
        float most = Math.Max(linear.X, Math.Max(linear.Y, linear.Z));
        if (most < 1e-7f) return Vector3.One;
        var shown = Shown(linear / most);
        float weakest = Math.Min(shown.X, Math.Min(shown.Y, shown.Z));
        if (weakest < least) shown = Vector3.One - (Vector3.One - shown) * ((1f - least) / (1f - weakest));
        var light = Linear(shown);
        return light / SkyMath.Luminance(light);
    }

    internal static float Linear(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
    internal static Vector3 Linear(Vector3 v) => new(Linear(v.X), Linear(v.Y), Linear(v.Z));
    private static float Shown(float v) => v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1f / 2.4f) - 0.055f;
    private static Vector3 Shown(Vector3 v) => new(Shown(Math.Max(v.X, 0f)), Shown(Math.Max(v.Y, 0f)), Shown(Math.Max(v.Z, 0f)));
    private static Vector3 Vec(Sim v) => new(v.X, v.Y, v.Z);
    private static Sim To(Vector3 v) => new(v.X, v.Y, v.Z);
    private static Sim Mix(Sim a, Vector3 b, float t) => To(Vector3.Lerp(Vec(a), b, Math.Min(t, 1f)));
}
