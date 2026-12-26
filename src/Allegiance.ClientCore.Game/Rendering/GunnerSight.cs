using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Where a gunner's turret points, for the pilot who looks through it. The server passes a gunner's aim on only a few times a
/// second and only while it fires, so the aim is followed softly; once the turret has been silent it turns back to the ship's nose.</summary>
public sealed class GunnerSight
{
    internal const float FollowRate = 9f, RestRate = 1.5f;   // per second
    internal const double RestAfterSeconds = 4;
    private Quaternion _aim = Quaternion.Identity;
    private double _silent;

    public short Gunner { get; private set; } = -1;

    public Matrix Follow(short gunner, Matrix? aim, bool firing, Matrix ship, float dt)
    {
        var nose = Quaternion.CreateFromRotationMatrix(ship);
        Quaternion? wanted = aim is { } a ? Quaternion.CreateFromRotationMatrix(a) : null;
        bool fresh = Gunner != gunner;
        _silent = firing ? 0 : fresh ? RestAfterSeconds : _silent + dt;
        bool rest = wanted is null || _silent >= RestAfterSeconds;
        var goal = rest ? nose : wanted!.Value;
        if (fresh) (Gunner, _aim) = (gunner, goal);
        else _aim = Quaternion.Normalize(Quaternion.Slerp(_aim, goal, 1f - MathF.Exp(-dt * (rest ? RestRate : FollowRate))));
        return Matrix.CreateFromQuaternion(_aim);
    }

    public void Clear() => (Gunner, _silent) = (-1, 0);

    /// <summary>One press: the first gunner, then the next one, after the last back to the pilot (null). Ordered by mount.</summary>
    public static short? Next(IEnumerable<(short Ship, short Mount)> crew, short current)
    {
        var seats = crew.OrderBy(c => c.Mount).ThenBy(c => c.Ship).Select(c => c.Ship).ToList();
        int at = seats.IndexOf(current);
        return at + 1 < seats.Count ? seats[at + 1] : null;
    }
}
