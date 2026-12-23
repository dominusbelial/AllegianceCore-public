using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Vr;

/// <summary>MA-031 — how strong the VR vignette is. Saved with the player's preferences.</summary>
public enum VrVignetteLevel { Off, Low, Medium, High }

/// <summary>MA-031 — the shape of the VR vignette: darkness by angle from where the head
/// faces. Both eyes draw the same rings, placed by direction and not by pixel, so a point
/// far away is equally dark in both, whatever each eye's own field of view is.</summary>
public static class VrVignette
{
    /// <summary>One strength: clear out to <paramref name="ClearDegrees"/> from the
    /// centre, then darker out to <paramref name="DarkDegrees"/>, where
    /// <paramref name="Darkness"/> of the light is gone. Starting values, for a headset
    /// to judge.</summary>
    public readonly record struct Look(float ClearDegrees, float DarkDegrees, float Darkness);

    public static Look For(VrVignetteLevel level) => level switch
    {
        VrVignetteLevel.Low => new(32f, 52f, 0.6f),
        VrVignetteLevel.Medium => new(26f, 48f, 0.8f),
        VrVignetteLevel.High => new(20f, 42f, 0.95f),
        _ => default,
    };

    public static VrVignetteLevel Step(VrVignetteLevel level, int direction) =>
        (VrVignetteLevel)(((int)level + direction + 4) % 4);

    /// <summary>How dark the full vignette is this far from the centre, 0 to 1.</summary>
    public static float DarknessAt(in Look look, float degrees)
    {
        float t = MathHelper.Clamp((degrees - look.ClearDegrees) / (look.DarkDegrees - look.ClearDegrees), 0f, 1f);
        return look.Darkness * t * t * (3f - 2f * t);
    }

    /// <summary>The centre: midway between the two eyes' directions, which a headset
    /// with angled displays turns apart.</summary>
    public static Quaternion Centre(in VrStereoFrame frame) => Quaternion.Slerp(
        Quaternion.Normalize(frame.Left.Orientation), Quaternion.Normalize(frame.Right.Orientation), 0.5f);

    private const int FadeRings = 16, Segments = 72;
    // Past the fade: far enough round for any headset's corners.
    private static readonly float[] OuterDegrees = [75f, 100f, 125f];
    private const float Radius = 10f;

    public static int VertexCount => (FadeRings + 1 + OuterDegrees.Length) * Segments;
    public static int TriangleCount => (FadeRings + OuterDegrees.Length) * Segments * 2;

    /// <summary>The rings, around -Z. The last segment shares the first one's points, so
    /// there is no seam.</summary>
    public static (VertexPositionColor[] Vertices, short[] Indices) Mesh(in Look look)
    {
        var vertices = new VertexPositionColor[VertexCount];
        var indices = new short[TriangleCount * 3];
        int rings = FadeRings + 1 + OuterDegrees.Length, at = 0;
        for (int ring = 0; ring < rings; ring++)
        {
            float degrees = ring <= FadeRings
                ? MathHelper.Lerp(look.ClearDegrees, look.DarkDegrees, ring / (float)FadeRings)
                : OuterDegrees[ring - FadeRings - 1];
            var (sin, cos) = MathF.SinCos(MathHelper.ToRadians(degrees));
            var colour = new Color(0, 0, 0, (int)MathF.Round(255f * DarknessAt(look, degrees)));
            for (int i = 0; i < Segments; i++)
            {
                var (y, x) = MathF.SinCos(MathHelper.TwoPi * i / Segments);
                vertices[ring * Segments + i] = new(new Vector3(x * sin, y * sin, -cos) * Radius, colour);
                if (ring == rings - 1) continue;
                short a = (short)(ring * Segments + i), b = (short)(ring * Segments + (i + 1) % Segments);
                short c = (short)(a + Segments), d = (short)(b + Segments);
                indices[at++] = a; indices[at++] = b; indices[at++] = c;
                indices[at++] = c; indices[at++] = b; indices[at++] = d;
            }
        }
        return (vertices, indices);
    }
}

/// <summary>MA-031 — how much of the vignette shows: it follows how fast the ship turns
/// and accelerates. It only reads the ship. Fast to come, slower to go.</summary>
public sealed class VrVignetteMotion
{
    /// <summary>Degrees per second where it starts and where it is full. Hulls turn at 30
    /// to 60 at most (the core's own max turn rates: stealth fighter 30, scout 50,
    /// fighter and interceptor 60).</summary>
    public const float TurnStart = 15f, TurnFull = 45f;

    /// <summary>Metres per second squared where it starts and where it is full. A scout or
    /// a fighter at full thrust from rest has 25 to 36 (thrust over mass), more with an
    /// afterburner.</summary>
    public const float AccelerationStart = 12f, AccelerationFull = 30f;

    private const float RiseSeconds = 0.12f, FallSeconds = 0.4f;
    // Faster than any ship flies: a jump (an aleph, a reset from the server), not motion.
    private const float TurnJump = 720f, AccelerationJump = 600f;

    private int _ship = int.MinValue;
    private Matrix _attitude;
    private Vector3 _velocity;

    /// <summary>0 (none) to 1 (all of the chosen strength).</summary>
    public float Amount { get; private set; }

    /// <summary>What a turn rate and an acceleration ask for, before easing.</summary>
    public static float Wanted(float degreesPerSecond, float acceleration) => MathHelper.Clamp(MathF.Max(
        (degreesPerSecond - TurnStart) / (TurnFull - TurnStart),
        (acceleration - AccelerationStart) / (AccelerationFull - AccelerationStart)), 0f, 1f);

    /// <summary>One drawn frame of a ship: its attitude (rotation only) and velocity.</summary>
    public void Step(int ship, in Matrix attitude, Vector3 velocity, float seconds)
    {
        if (!(seconds > 0f)) return;
        float turn = 0f, acceleration = 0f;
        if (ship == _ship)
        {
            // The chord between the two attitudes, exact for the small angles of a frame,
            // where the arc cosine of a number near one is only noise.
            float chord = (attitude.Right - _attitude.Right).LengthSquared() + (attitude.Up - _attitude.Up).LengthSquared()
                + (attitude.Backward - _attitude.Backward).LengthSquared();
            turn = MathHelper.ToDegrees(2f * MathF.Asin(MathF.Min(1f, MathF.Sqrt(chord / 8f)))) / seconds;
            acceleration = (velocity - _velocity).Length() / seconds;
            if (turn > TurnJump || acceleration > AccelerationJump) turn = acceleration = 0f;
        }
        _ship = ship;
        _attitude = attitude;
        _velocity = velocity;
        Ease(Wanted(turn, acceleration), seconds);
    }

    /// <summary>A frame without a ship to follow: it fades away.</summary>
    public void Rest(float seconds)
    {
        _ship = int.MinValue;
        if (seconds > 0f) Ease(0f, seconds);
    }

    public void Reset()
    {
        _ship = int.MinValue;
        Amount = 0f;
    }

    private void Ease(float wanted, float seconds)
    {
        if (!float.IsFinite(wanted)) wanted = 0f;
        Amount += (wanted - Amount) * (1f - MathF.Exp(-seconds / (wanted > Amount ? RiseSeconds : FallSeconds)));
        // At rest nothing at all is drawn.
        if (wanted == 0f && Amount < 0.004f) Amount = 0f;
    }
}
