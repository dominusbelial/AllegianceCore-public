using System.Numerics;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// The average light of a sky per direction, stars and clouds without the sun (shared rule 4), for SK2.
/// Nine linear-light coefficients per channel in the usual order (1, y, z, x, xy, yz, 3z²-1, xz, x²-y²).
/// </summary>
public sealed class SkyLight
{
    private readonly Vector3[] _c;
    internal SkyLight(Vector3[] coefficients) => _c = coefficients;
    public IReadOnlyList<Vector3> Coefficients => _c;

    /// <summary>Average linear light over the whole sky.</summary>
    public Vector3 Mean => _c[0] * 0.282095f;

    /// <summary>Average linear light, cosine weighted, that a surface with this normal receives: a white surface
    /// would show this colour.</summary>
    public Vector3 Toward(Vector3 n)
    {
        var sum = Vector3.Zero;
        for (int i = 0; i < 9; i++) sum += _c[i] * (Basis(i, n) * (i == 0 ? 1f : i < 4 ? 2f / 3f : 0.25f));
        return Vector3.Max(sum, Vector3.Zero);
    }

    internal static float Basis(int i, Vector3 d) => i switch
    {
        0 => 0.282095f,
        1 => 0.488603f * d.Y,
        2 => 0.488603f * d.Z,
        3 => 0.488603f * d.X,
        4 => 1.092548f * d.X * d.Y,
        5 => 1.092548f * d.Y * d.Z,
        6 => 0.315392f * (3f * d.Z * d.Z - 1f),
        7 => 1.092548f * d.X * d.Z,
        _ => 0.546274f * (d.X * d.X - d.Y * d.Y),
    };
}
