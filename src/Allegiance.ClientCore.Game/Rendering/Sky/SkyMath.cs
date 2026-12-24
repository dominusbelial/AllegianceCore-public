using System.Numerics;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// SK1: vector helpers with a fixed order of operations. <see cref="Vector3"/>'s own Dot, Cross, Lerp and Normalize use
/// whatever the processor offers, fused multiply-add for example, and so round differently from one machine to the next.
/// The sky must not: everybody sees the same one. (Adding, scaling and comparing vectors is safe.)
/// </summary>
internal static class SkyMath
{
    public static float Luminance(Vector3 linear) => 0.2126f * linear.X + 0.7152f * linear.Y + 0.0722f * linear.Z;
    public static float Dot(Vector3 a, Vector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    public static float Dot(Vector2 a, Vector2 b) => a.X * b.X + a.Y * b.Y;
    public static Vector3 Cross(Vector3 a, Vector3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);

    public static Vector3 Normalize(Vector3 v)
    {
        float length = MathF.Sqrt(Dot(v, v));
        return new(v.X / length, v.Y / length, v.Z / length);
    }
}
