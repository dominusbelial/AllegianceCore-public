using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FS2 — the final shot of a ship: behind the ship that fires, then behind its missile, then beside the ship that is hit until its
/// explosion has ended. Unlike a base both fly and turn, so the direction the camera looks from follows slowly.</summary>
/// <param name="fire">How large the fireball of its explosion becomes; that does not hang on the size of the ship.</param>
public sealed class FinalKillCamera(float fire = 35f) : FinalShotCamera
{
    private const float FollowSeconds = 0.45f;
    /// <summary>The victim fills about a fifth of the picture's height; its fireball is larger, so the camera goes back for it.</summary>
    private const float VictimAt = 5.5f, FireballAt = 6f, BackSeconds = 0.5f;

    private Vector3 _way, _from;
    private Part? _shown;
    private float _turned;

    public override ExternalView Step(double time, float seconds, in Scene scene)
    {
        if (time >= BaseFrom || Now != Part.Base && scene.Ship is null && scene.Missile is null) Now = Part.Base;
        else if (Now == Part.Ship && (scene.Missile is not null || scene.Ship is null)) Now = Part.Missile;
        else if (Now == Part.Missile && scene.Missile is null) Now = Part.Base;
        bool cut = _shown != Now;
        _shown = Now;

        float radius = MathF.Max(scene.BaseRadius, 5f);
        if (Now == Part.Base)
        {
            if (cut)
            {
                // From the side of the one who fired: their shots fly into the picture.
                var way = _from == Vector3.Zero ? Vector3.Backward : _from - scene.Base;
                _way = Unit(way, Vector3.Backward);
            }
            _turned += seconds * 0.12f;
            var (right, up) = Across(_way);
            var side = Vector3.Normalize(_way + right * (0.7f + MathF.Sin(_turned)) + up * 0.45f);
            float back = MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((float)time / BackSeconds, 0f, 1f));
            float near = radius * VictimAt + 8f, distance = MathHelper.Lerp(near, MathF.Max(near, fire * FireballAt), back);
            return new(scene.Base + side * distance, scene.Base, Vector3.Up);
        }

        bool missile = Now == Part.Missile;
        var at = (missile ? scene.Missile : scene.Ship)!.Value;
        _from = at;
        float size = missile ? 8f : MathF.Max(scene.ShipRadius, 8f);
        var wanted = Unit(scene.Base - at, Vector3.Forward);
        _way = cut ? wanted : Unit(Vector3.Lerp(_way, wanted, 1f - MathF.Exp(-seconds / FollowSeconds)), wanted);
        var (across, above) = Across(-_way);
        var eye = at - _way * (size * 5.5f) + above * (size * 1.8f) + across * (size * 1.6f);
        return new(eye, at + _way * (size * 8f), above);
    }

    private static Vector3 Unit(Vector3 way, Vector3 otherwise) => way.LengthSquared() > 1e-4f ? Vector3.Normalize(way) : otherwise;
}
