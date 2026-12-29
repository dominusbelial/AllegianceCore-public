using System;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>AP1B — while the AI pilot flies, the director films the player's own ship and what it is busy with. Without this in the
/// snapshot the director works as it always did.</summary>
/// <param name="Backward">The own ship's backward axis.</param>
/// <param name="Subject">Where the ship, enemy or base of the moment is, if it is in sight in this sector.</param>
/// <param name="Moment">Names the moment; when it changes, the camera soon looks from another place.</param>
public readonly record struct PilotShot(Vector3 Backward, Vector3? Subject, string Moment);

public sealed partial class Director
{
    private const double SoonestShot = 2.0;
    private const float SubjectReach = 4000f, Leap = 1500f;

    private Vector3 _lastOwn;
    private string _pilotMoment = "";
    private bool _pilotRun;

    /// <summary>Every shot has the own ship in it. The rig rides along with the ship, so that it neither trails behind a fast one nor
    /// sweeps across the sector; after an aleph or a launch it begins anew.</summary>
    private (Matrix View, Matrix Proj, Vector3 Eye, bool ShotChanged) UpdatePilot(double dt, DirectorSnapshot snap, PilotShot pilot, float ownRadius, float aspect)
    {
        var own = snap.OwnPosition;
        var moved = own - _lastOwn;
        bool cut = !_pilotRun || !_havePose || snap.SectorChanged || moved.LengthSquared() > Leap * Leap;
        (_lastOwn, _pilotRun) = (own, true);
        _timeInShot += dt;
        bool other = pilot.Moment != _pilotMoment;
        var subject = pilot.Subject is { } at && (at - own).Length() is > 1f and < SubjectReach ? pilot.Subject : null;
        bool lost = _kind == ShotKind.FlyBy && subject is null;
        if (Held)
        {
            MoveByHand((float)dt, own, moved, subject, ownRadius, cut);
            return (Matrix.CreateLookAt(Vector3.Zero, _lookAt - _eye, _up), PilotLens(aspect), _eye, cut);
        }
        _lensNow = 1f;
        bool changed = cut || lost || _timeInShot >= _dwell || other && _timeInShot >= SoonestShot;
        if (changed)
        {
            _pilotMoment = pilot.Moment;
            _timeInShot = 0;
            _dwell = _minDwell + _rng.NextDouble() * (_maxDwell - _minDwell);
            _subjectIndex = -1;
            _kind = PilotKind(_kind, subject is not null, other || cut);
            ShotChanges++;
        }

        var (eye, look, up) = PilotFrame(own, SafeNormalize(pilot.Backward, -Vector3.UnitZ), subject, MathF.Max(ownRadius * 4.5f, 40f));
        if (cut) (_eye, _lookAt, _up, _havePose) = (eye, look, up, true);
        else
        {
            float k = 1f - MathF.Exp(-(float)dt / Math.Max(_transitionTau, 1e-3f));
            _eye = Vector3.Lerp(_eye + moved, eye, k);
            _lookAt = Vector3.Lerp(_lookAt + moved, look, k);
            _up = SafeNormalize(Vector3.Lerp(_up, up, k), Vector3.Up);
        }
        return (Matrix.CreateLookAt(Vector3.Zero, _lookAt - _eye, _up),
            PilotLens(aspect), _eye, changed);
    }

    private Matrix PilotLens(float aspect) =>
        Matrix.CreatePerspectiveFieldOfView(2f * MathF.Atan(MathF.Tan(MathHelper.ToRadians(ExternalCameras.DefaultFovDegrees) / 2f) / _lensNow), aspect, ExternalCameras.NearPlane, ExternalCameras.FarPlane);

    /// <summary>With something to see, every other shot shows both, and a new moment begins with it.</summary>
    private static ShotKind PilotKind(ShotKind last, bool subject, bool begins) => subject && (begins || last != ShotKind.FlyBy) ? ShotKind.FlyBy
        : last switch { ShotKind.Chase => ShotKind.Orbit, ShotKind.Orbit => ShotKind.Pass, _ => ShotKind.Chase };

    private (Vector3 Eye, Vector3 Look, Vector3 Up) PilotFrame(Vector3 own, Vector3 backward, Vector3? subject, float distance)
    {
        var up = ExternalCameras.WorldUp(backward);
        var right = SafeNormalize(Vector3.Cross(up, backward), Vector3.UnitX);
        float t = (float)Math.Clamp(_timeInShot / Math.Max(_dwell, 0.1), 0, 1);
        switch (_kind)
        {
            case ShotKind.FlyBy when subject is { } there:   // over the own ship's shoulder
            {
                var to = SafeNormalize(there - own, -backward);
                var over = ExternalCameras.WorldUp(-to);
                var side = SafeNormalize(Vector3.Cross(to, over), right);
                return (own - to * distance + over * (0.35f * distance) + side * (0.3f * distance), own + to * (0.4f * distance), over);
            }
            case ShotKind.Orbit:
            {
                float turn = 0.6f + t * 1.6f;
                return (own + (backward * MathF.Cos(turn) + right * MathF.Sin(turn)) * distance + up * (0.3f * distance), own, up);
            }
            case ShotKind.Pass:   // the ship flies through the picture, from the front to behind
                return (own + right * (0.8f * distance) + up * (0.2f * distance) - backward * (distance * MathHelper.Lerp(1.6f, -1.2f, t)), own, up);
            default:
                return (own + backward * distance + up * (0.3f * distance), own - backward * (0.2f * distance), up);
        }
    }
}
