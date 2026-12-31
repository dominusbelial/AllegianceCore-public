using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Bounded, render-only flashes. Positions use the same camera-relative
/// coordinates as hull geometry. No simulation state or gameplay visibility changes.
/// <para>UL1 — the frame's lights are gathered once; each ship, base and rock then takes the four that light it most
/// (<see cref="Select"/>). Before, the whole scene shared the four nearest to the camera, so in a battle nearly no hull was lit.</para></summary>
public sealed class EffectLights
{
    /// <summary>Lights in one draw, as the shader has them.</summary>
    public const int Capacity = 4;
    /// <summary>Lights kept in a frame.</summary>
    public const int MaxLights = 64;

    private struct Light { public Vector3 Position, Color; public float Range, Score; }

    private static readonly ExplosionPreset[] Presets = Enumerable.Range(1, 7).Select(ExplosionPresets.For).ToArray();
    private readonly Light[] _lights = new Light[MaxLights];
    private readonly float[] _best = new float[Capacity];
    private (Vector3 Center, float Radius)? _selected;

    /// <summary>What the last <see cref="Select"/> chose, strongest first; unused places are black with no range.</summary>
    public readonly Vector4[] Positions = new Vector4[Capacity]; // xyz, range
    public readonly Vector4[] Colors = new Vector4[Capacity]; // RGB, unused
    /// <summary>Lights in this frame.</summary>
    public int Count { get; private set; }
    public int SelectedCount { get; private set; }

    /// <summary>UL1 — <c>explosions.light</c>: the light burns as long as the fire and reaches as far as its size deserves.</summary>
    public bool Film { get; set; }

    private EffectsDetail _detail = EffectsDetail.Medium;
    public EffectsDetail Detail
    {
        get => _detail;
        set { _detail = Enum.IsDefined(value) ? value : EffectsDetail.Medium; Clear(); }
    }

    public void Clear() { Count = 0; SelectNone(); }

    public void Explosion(ExplosionEntity e, short sector, long now, Vector3 eye)
    {
        if (Detail == EffectsDetail.Low || e.ClusterId != sector) return;
        float age = (now - e.ReceivedLocalMs) / 1000f;
        if (age < 0 || !ExplosionPresets.IsKnown(e.Type)) return;
        var preset = Presets[e.Type - 1];
        if (age >= (Film ? preset.TotalDurationSeconds : .65f)) return;
        var position = new Vector3(e.Position.X + e.Velocity.X * age,
            e.Position.Y + e.Velocity.Y * age, e.Position.Z + e.Velocity.Z * age) - eye;
        if (Film) { Add(position, FilmRange(preset), FilmColor(e, preset, age)); return; }
        float fade = 1 - age / .65f;
        Add(position, Math.Max(20, preset.RadiusExplosion * 5), new Vector3(1f, .32f, .075f) * (3 * fade * fade));
    }

    /// <summary>A fighter's blast lights what is within 700 units, a large ship's 3,300, a large base's a whole fleet.</summary>
    internal static float FilmRange(ExplosionPreset preset)
        => Math.Clamp(Math.Max(preset.RadiusExplosion * 20, preset.RadiusShockWave * 3), 150, 6000);

    /// <summary>A white flash of a tenth of a second, then the fire: orange, unsteady, redder and weaker until it is out.</summary>
    internal static Vector3 FilmColor(ExplosionEntity e, ExplosionPreset preset, float age)
    {
        float t = age / preset.TotalDurationSeconds, left = 1 - t;
        float seed = e.Position.X * .37f + e.Position.Y * .73f + e.Position.Z * .19f;
        float unsteady = 1 - .15f * (1 + MathF.Sin(age * 23 + seed) * MathF.Sin(age * 37 + 2 * seed));
        var fire = e.Type == Allegiance.Core.Sim.ExplosionType.Mine
            ? new Vector3(.75f, .45f, 1f)   // native's violet mines
            : Vector3.Lerp(new(1f, .5f, .16f), new(1f, .2f, .035f), t);
        return Vector3.One * (1.5f * MathF.Exp(-age / .09f)) + fire * (3 * left * left * unsteady);
    }

    public void Impact(HullHitEntity hit, short sector, long now, Vector3 eye)
    {
        if (Detail == EffectsDetail.Low || hit.ClusterId != sector) return;
        float age = (now - hit.ReceivedLocalMs) / 1000f;
        if (age < 0 || age >= .16f) return;
        var position = new Vector3(hit.Position.X, hit.Position.Y, hit.Position.Z) - eye
            + new Vector3(hit.Normal.X, hit.Normal.Y, hit.Normal.Z) * Math.Clamp(hit.Radius * .05f, .5f, 4);
        // The warm hull flash and cool shield flash retain the two native hit cues.
        Add(position, Math.Clamp(hit.Radius * 2, 8, 160),
            (hit.AbsorbedByShield ? new Vector3(.15f, .45f, 1f) : new Vector3(1f, .55f, .2f)) * (1.5f * (1 - age / .16f)));
    }

    /// <summary>Puts the lights that matter most to a thing of this size and place into <see cref="Positions"/> and
    /// <see cref="Colors"/>. Returns how many reach it.</summary>
    /// <param name="center">Camera-relative.</param>
    public int Select(Vector3 center, float radius)
    {
        if (_selected is { } last && last.Center == center && last.Radius == radius) return SelectedCount;   // the next part of the same hull
        SelectNone();
        _selected = (center, radius);
        for (int i = 0; i < Count; i++)
        {
            ref readonly var light = ref _lights[i];
            float near = light.Range + radius, away = Vector3.DistanceSquared(light.Position, center);
            if (away >= near * near) continue;
            float gap = Math.Max(0, MathF.Sqrt(away) - radius) / light.Range, fade = 1 - gap * gap;
            float score = (light.Color.X + light.Color.Y + light.Color.Z) * fade * fade;
            int at = SelectedCount < Capacity ? SelectedCount++ : Capacity;
            for (; at > 0 && score > _best[at - 1]; at--)
                if (at < Capacity) (_best[at], Positions[at], Colors[at]) = (_best[at - 1], Positions[at - 1], Colors[at - 1]);
            if (at < Capacity) (_best[at], Positions[at], Colors[at]) = (score, new(light.Position, light.Range), new(light.Color, 0));
        }
        return SelectedCount;
    }

    /// <summary>For what is not part of the battle: the target pane, the hangar.</summary>
    public void SelectNone()
    {
        _selected = null;
        SelectedCount = 0;
        Array.Clear(Positions); Array.Clear(Colors); Array.Clear(_best);
    }

    private void Add(Vector3 position, float range, Vector3 color)
    {
        if (!float.IsFinite(position.LengthSquared()) || !float.IsFinite(range)) return;
        float score = color.LengthSquared() * range * range / Math.Max(range * range, position.LengthSquared());
        int index = Count;
        if (Count == MaxLights)
        {
            index = 0;
            for (int i = 1; i < Count; i++) if (_lights[i].Score < _lights[index].Score) index = i;
            if (score <= _lights[index].Score) return;
        }
        else Count++;
        _lights[index] = new() { Position = position, Range = range, Color = color, Score = score };
        _selected = null;
    }
}
