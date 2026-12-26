using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// The outside view that holds the target: native's <c>cmExternalStation</c> (<c>WinTrek/WinTrek.cpp:7209-7227</c>), where the camera stands
/// behind the ship on the line to the target, for any target that can be seen. As in native's <c>TrackCamera</c> (:6848-6878) "up" is carried
/// from one picture to the next, so the view never flips. Three things differ, to make it a view to fight in: the camera also stands a little
/// above the ship, so that the ship does not cover the target; the view rolls slowly to the ship's own "up", so that the controls keep their
/// meaning on the screen; and it follows the target softly.
/// </summary>
public sealed class TargetHoldCamera
{
    /// <summary>Above the ship, as a share of native's length; native has 0.</summary>
    public const float Above = 0.55f;
    public const float FollowSeconds = 0.08f, RollSeconds = 0.6f;
    private Vector3 _axis, _up;
    private bool _held;

    /// <summary>The next picture starts anew, from the ship's own "up".</summary>
    public void Release() => _held = false;

    /// <param name="seconds">Since the last picture; 0 asks for the present view again without moving it.</param>
    public ExternalView Hold(Vector3 ship, Vector3 shipUp, Vector3 target, float shipRadius, float seconds)
    {
        var to = target - ship;
        float distance = to.Length();
        // Inside its own hull there is no direction to the target: keep the last one.
        bool near = distance < MathF.Max(1f, shipRadius * 0.5f);
        if (!_held)
        {
            _axis = near ? -Vector3.UnitZ : to / distance;
            _up = Across(shipUp, _axis);
            _held = true;
        }
        else if (seconds > 0f)
        {
            if (!near) _axis = Turn(_axis, to / distance, 1f - MathF.Exp(-seconds / FollowSeconds), _up);
            _up = Across(_up, _axis);
            // The nearer the ship's "up" lies to the line of sight, the less it says about the picture.
            var level = shipUp - _axis * Vector3.Dot(shipUp, _axis);
            float says = level.Length();
            if (says > 0.05f) _up = Across(Turn(_up, level / says, (1f - MathF.Exp(-seconds / RollSeconds)) * MathF.Min(1f, says), _axis), _axis);
        }
        float length = ExternalCameras.StationOffset(shipRadius);
        var side = Vector3.Cross(_axis, _up);
        // A target close by needs a higher look over the ship.
        float over = 1.15f * shipRadius * (1f + length * 2f / MathF.Max(distance, 1f));
        float above = Math.Clamp(over, length * Above, length);
        var eye = ship - _axis * (length * 2f) + side * (length * 0.25f) + _up * above;
        // Near targets are looked at, not passed by: the camera stands beside the line. Never so near that the view swings round.
        return new ExternalView(eye, ship + _axis * MathF.Max(distance, length * 2f), _up);
    }

    private static Vector3 Across(Vector3 v, Vector3 axis)
    {
        var flat = v - axis * Vector3.Dot(v, axis);
        if (flat.LengthSquared() < 1e-6f)
        {
            var other = MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
            flat = other - axis * Vector3.Dot(other, axis);
        }
        return Vector3.Normalize(flat);
    }

    /// <summary>A part of the way from one direction to another, along the shortest arc; about <paramref name="round"/> when they are opposite.</summary>
    private static Vector3 Turn(Vector3 from, Vector3 to, float part, Vector3 round)
    {
        float cos = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
        if (cos > 0.999999f) return to;
        var axis = Vector3.Cross(from, to);
        axis = axis.LengthSquared() < 1e-8f ? round : Vector3.Normalize(axis);
        return Vector3.Normalize(Vector3.Transform(from, Matrix.CreateFromAxisAngle(axis, MathF.Acos(cos) * part)));
    }
}
