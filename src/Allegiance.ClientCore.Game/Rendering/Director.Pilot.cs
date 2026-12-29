using System;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>AP1B — while the AI pilot flies, the director films the player's own ship and what it is busy with. Without this in the
/// snapshot the director works as it always did.</summary>
/// <param name="Backward">The own ship's backward axis.</param>
/// <param name="Subject">Where the ship, enemy or base of the moment is, if it is in sight in this sector.</param>
/// <param name="Moment">Names the moment; when it changes, the camera soon looks from another place.</param>
/// <param name="Top">The own ship's up axis: the camera keeps to that side of it. Zero = level with the sector.</param>
public readonly record struct PilotShot(Vector3 Backward, Vector3? Subject, string Moment, Vector3 Top = default)
{
    /// <summary>What the ship has just left, for as long as it is news.</summary>
    public PilotLaunch? Launch { get; init; }
    /// <summary>The subject is what the ship fires at: no shot without it.</summary>
    public bool Fight { get; init; }
    /// <summary>Where the enemy is that is after the ship. It gets every other shot, or all when the ship fights nobody itself.</summary>
    public Vector3? Chaser { get; init; }
}

/// <param name="Number">Another number is another launch.</param>
/// <param name="Left">The centre of the station or carrier.</param>
/// <param name="Size">Its radius.</param>
/// <param name="Planet">Towards the sector's planet, if it has one.</param>
public readonly record struct PilotLaunch(int Number, Vector3 Left, float Size, Vector3? Planet, ILaunchViewWalls? Walls);

public sealed partial class Director
{
    private const double SoonestShot = 2.0, SoonestFight = 0.5;
    private const float SubjectReach = 4000f, Leap = 1500f;

    /// <summary>Seconds the camera takes to follow a roll, so that a quick one does not swing the picture.</summary>
    private const float RollTau = 1f;

    private Vector3 _lastOwn;
    private float _roll;
    /// <summary>The F11 camera. A subject that moves this far in one picture is another one.</summary>
    private readonly TargetHoldCamera _hold = new();
    private const float OtherSubject = 250f;
    private Vector3? _lastSubject;
    private bool _shotSide, _onChaser;
    private double _sinceSwap = 10;   // seconds since the subject changed under a side view
    private bool _heldLast;   // the last shot of both was the F11 view

    /// <summary>The launch shot: so long, and so far to the side of the way out and above it, in degrees.</summary>
    internal const double LaunchSeconds = 6;
    private const float LaunchDrift = 14f;
    private int _launch = -1;
    private float _launchSide, _launchHigh, _launchReach = 1f;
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
        var busy = pilot.Subject is { } at && (at - own).Length() is > 1f and < SubjectReach ? pilot.Subject : null;
        var chaser = pilot.Chaser is { } by && (by - own).Length() is > 1f and < SubjectReach ? pilot.Chaser : null;
        bool fights = pilot.Fight && busy is not null, both = fights && chaser is not null;
        if (!both) _onChaser = chaser is not null;
        var subject = _onChaser ? chaser : busy;
        bool lost = _kind is ShotKind.FlyBy or ShotKind.Hold && subject is null;
        bool swapped = subject is { } now && _lastSubject is { } then && (now - then).LengthSquared() > OtherSubject * OtherSubject;
        _lastSubject = subject;
        if (Held)
        {
            MoveByHand((float)dt, own, moved, subject, ownRadius, cut);
            return (Matrix.CreateLookAt(Vector3.Zero, _lookAt - _eye, HandUp), PilotLens(aspect), _eye, cut);
        }
        _lensNow = 1f;
        if (pilot.Launch is { } launch && launch.Number != _launch)
        {
            // Straight from the hangar to the best place ahead of the ship.
            _launch = launch.Number;
            FollowRoll(0f, SafeNormalize(pilot.Backward, -Vector3.UnitZ), pilot.Top, true);
            PlaceLaunch(own, launch, ownRadius, aspect);
            (_pilotMoment, _timeInShot, _dwell, _subjectIndex, _kind, _launchReach) = (pilot.Moment, 0, LaunchSeconds, -1, ShotKind.Launch, 1f);
            ShotChanges++;
            (_eye, _lookAt) = LaunchFrame(own, launch, ownRadius, 0f, (float)dt);
            (_up, _havePose) = (ExternalCameras.WorldUp(SafeNormalize(_eye - _lookAt, Vector3.UnitZ)), true);
            return (Matrix.CreateLookAt(Vector3.Zero, _lookAt - _eye, _up), PilotLens(aspect), _eye, true);
        }
        if (_kind == ShotKind.Launch && !cut && _timeInShot < _dwell && pilot.Launch is { } left)
        {
            (_eye, _lookAt) = LaunchFrame(own, left, ownRadius, (float)(_timeInShot / _dwell), (float)dt);
            _up = ExternalCameras.WorldUp(SafeNormalize(_eye - _lookAt, Vector3.UnitZ));
            return (Matrix.CreateLookAt(Vector3.Zero, _lookAt - _eye, _up), PilotLens(aspect), _eye, false);
        }
        bool swing = _kind == ShotKind.Hold && swapped;
        if (_kind == ShotKind.FlyBy && swapped) _sinceSwap = 0;
        if (swing && !cut && _timeInShot < SoonestShot) (_kind, _sinceSwap) = (ShotKind.FlyBy, 0);   // too soon for another cut: this one glides over
        bool fight = fights || chaser is not null, away = fight && _kind is not (ShotKind.Hold or ShotKind.FlyBy) && _timeInShot >= SoonestFight;
        bool changed = cut || lost || away || swing && _kind == ShotKind.Hold || _kind == ShotKind.Launch || _timeInShot >= _dwell || other && _timeInShot >= SoonestShot;
        if (changed)
        {
            _pilotMoment = pilot.Moment;
            _timeInShot = 0;
            _dwell = _minDwell + _rng.NextDouble() * (_maxDwell - _minDwell);
            _subjectIndex = -1;
            _shotSide = !_shotSide;
            _sinceSwap = 10;
            bool begins = other || cut || swing || away;
            if (both) _onChaser = !begins && !_onChaser;
            _lastSubject = subject = _onChaser ? chaser : busy;
            _kind = PilotKind(_kind, subject is not null, begins, fight, sameView: both && _onChaser);
            ShotChanges++;
            _hold.Release();
        }
        if (_kind == ShotKind.Hold && subject is { } target)
        {
            // As steady as F11: straight there, and nothing on top of its own softness.
            var top = pilot.Top == Vector3.Zero ? ExternalCameras.WorldUp(SafeNormalize(own - target, pilot.Backward)) : pilot.Top;
            var held = _hold.Hold(own, top, target, ownRadius, (float)dt);
            (_eye, _lookAt, _up, _havePose) = (held.Eye, held.LookAt, held.Up, true);
            return (held.View(), PilotLens(aspect), _eye, changed);
        }

        var backward = SafeNormalize(pilot.Backward, -Vector3.UnitZ);
        FollowRoll((float)dt, backward, pilot.Top, cut);
        var (eye, look, up) = PilotFrame(own, backward, subject, MathF.Max(ownRadius * 4.5f, 40f));
        // The glide from behind to the side would lose sight of the enemy on the way.
        if (cut || changed && _kind == ShotKind.FlyBy) (_eye, _lookAt, _up, _havePose) = (eye, look, up, true);
        else
        {
            // The side view keeps up with both ships; only after a change of target it takes a moment to get there.
            float tau = _transitionTau;
            if (_kind == ShotKind.FlyBy) tau = MathF.Max(0.05f, _transitionTau * (1f - (float)(_sinceSwap += dt) / 1.5f));
            float k = 1f - MathF.Exp(-(float)dt / Math.Max(tau, 1e-3f));
            _eye = Vector3.Lerp(_eye + moved, eye, k);
            _lookAt = Vector3.Lerp(_lookAt + moved, look, k);
            _up = SafeNormalize(Vector3.Lerp(_up, up, k), Vector3.Up);
        }
        return (Matrix.CreateLookAt(Vector3.Zero, _lookAt - _eye, _up),
            PilotLens(aspect), _eye, changed);
    }

    /// <summary>The camera flies ahead of the ship and looks back at it, so that what it left is behind it.</summary>
    private (Vector3 Eye, Vector3 Look) LaunchFrame(Vector3 own, in PilotLaunch launch, float ownRadius, float t, float dt)
    {
        var (eye, look) = LaunchPlace(own, launch, ownRadius, t);
        // Pulled in at once where a wall is in the way, let out slowly.
        float free = launch.Walls?.Clear(own, eye, 3f) ?? 1f;
        _launchReach = MathF.Min(free, _launchReach + dt * 0.6f);
        return (Vector3.Lerp(own, eye, MathF.Max(_launchReach, 0.3f)), look);
    }

    private (Vector3 Eye, Vector3 Look) LaunchPlace(Vector3 own, in PilotLaunch launch, float ownRadius, float t)
    {
        float distance = MathF.Max(ownRadius * MathHelper.Lerp(4.5f, 6f, t), 40f);
        var away = SafeNormalize(own - launch.Left, Vector3.UnitZ);
        var up = ExternalCameras.WorldUp(away);
        var right = SafeNormalize(Vector3.Cross(up, away), Vector3.UnitX);
        float side = MathHelper.ToRadians(_launchSide + MathF.Sign(_launchSide) * LaunchDrift * (0.5f - t)), high = MathHelper.ToRadians(_launchHigh);
        var offset = (away * MathF.Cos(side) + right * MathF.Sin(side)) * MathF.Cos(high) + up * MathF.Sin(high);
        return (own + offset * distance, own - away * (0.25f * distance));
    }

    /// <summary>Of the places ahead of the ship: free of walls, on the ship's upper side, and with the planet in the picture beside what
    /// the ship left, when one of them has it.</summary>
    private void PlaceLaunch(Vector3 own, in PilotLaunch launch, float ownRadius, float aspect)
    {
        var away = SafeNormalize(own - launch.Left, Vector3.UnitZ);
        var ship = launch.Left + away * MathF.Max((own - launch.Left).Length(), launch.Size * 1.8f);   // halfway through the shot
        var up = ExternalCameras.WorldUp(away);
        var right = SafeNormalize(Vector3.Cross(up, away), Vector3.UnitX);
        float level = MathF.Cos(_roll), tall = MathF.Tan(MathHelper.ToRadians(ExternalCameras.DefaultFovDegrees) / 2f);
        float best = float.NegativeInfinity; (float Side, float High) choice = (28f, 14f);
        foreach (float side in LaunchSides)
            foreach (float high in LaunchHeights)
            {
                (_launchSide, _launchHigh) = (side, high);
                var (eye, look) = LaunchPlace(ship, launch, ownRadius, 0.5f);
                float score = high * level > 0f ? 0.5f : 0f;
                score -= MathF.Abs(MathF.Abs(side) - 28f) * 0.01f;
                score += 3f * (launch.Walls?.Clear(own, LaunchPlace(own, launch, ownRadius, 0f).Eye, 4.5f) ?? 1f);
                if (launch.Planet is { } planet)
                {
                    var view = Matrix.CreateLookAt(Vector3.Zero, look - eye, ExternalCameras.WorldUp(SafeNormalize(eye - look, away)));
                    var seen = Vector3.TransformNormal(planet, view);
                    var station = launch.Left - eye;
                    float hidden = MathF.Asin(Math.Clamp(launch.Size * 0.8f / MathF.Max(station.Length(), 1f), 0f, 1f));
                    bool shown = seen.Z < -0.05f && MathF.Abs(seen.X / -seen.Z) < 0.85f * tall * aspect && MathF.Abs(seen.Y / -seen.Z) < 0.8f * tall
                        && MathF.Acos(Math.Clamp(Vector3.Dot(planet, SafeNormalize(station, -away)), -1f, 1f)) > hidden;
                    if (shown) score += 1f;
                }
                if (score > best + 1e-4f) (best, choice) = (score, (side, high));
            }
        (_launchSide, _launchHigh) = choice;
    }

    private static readonly float[] LaunchSides = [28f, -28f, 16f, -16f, 42f, -42f], LaunchHeights = [14f, -14f, 26f, -26f];

    /// <summary>Which way the ship's top points, as an angle round its own axis from the level of the sector.</summary>
    private void FollowRoll(float dt, Vector3 backward, Vector3 top, bool cut)
    {
        var up = ExternalCameras.WorldUp(backward);
        var right = SafeNormalize(Vector3.Cross(up, backward), Vector3.UnitX);
        float roll = top == Vector3.Zero ? 0f : MathF.Atan2(Vector3.Dot(top, right), Vector3.Dot(top, up));
        _roll = cut ? roll : MathHelper.WrapAngle(_roll + MathHelper.WrapAngle(roll - _roll) * (1f - MathF.Exp(-dt / RollTau)));
    }

    private Matrix PilotLens(float aspect) =>
        Matrix.CreatePerspectiveFieldOfView(2f * MathF.Atan(MathF.Tan(MathHelper.ToRadians(ExternalCameras.DefaultFovDegrees) / 2f) / _lensNow), aspect, ExternalCameras.NearPlane, ExternalCameras.FarPlane);

    /// <summary>With something to see, a new moment begins with the F11 view of it; then every other shot shows both, from the side
    /// and as F11 by turns.</summary>
    private ShotKind PilotKind(ShotKind last, bool subject, bool begins, bool fight, bool sameView)
    {
        if (last == ShotKind.Launch && !fight) return ShotKind.Pass;   // the ship goes on past the camera
        if (subject && (begins || fight || last is not (ShotKind.FlyBy or ShotKind.Hold)))
        {
            _heldLast = begins || _heldLast == sameView;
            return _heldLast ? ShotKind.Hold : ShotKind.FlyBy;
        }
        return last switch { ShotKind.Chase => ShotKind.Orbit, ShotKind.Orbit => ShotKind.Pass, _ => ShotKind.Chase };
    }

    private (Vector3 Eye, Vector3 Look, Vector3 Up) PilotFrame(Vector3 own, Vector3 backward, Vector3? subject, float distance)
    {
        var up = ExternalCameras.WorldUp(backward);
        var right = SafeNormalize(Vector3.Cross(up, backward), Vector3.UnitX);
        var top = up * MathF.Cos(_roll) + right * MathF.Sin(_roll);   // the picture stays level, the camera goes to the ship's upper side
        right = SafeNormalize(Vector3.Cross(top, backward), right);
        float t = (float)Math.Clamp(_timeInShot / Math.Max(_dwell, 0.1), 0, 1);
        switch (_kind)
        {
            case ShotKind.FlyBy when subject is { } there:   // F11 from the side: the ship to one side of the picture, what it is busy with to the other
            {
                var to = SafeNormalize(there - own, -backward);
                var above = SafeNormalize(top - to * Vector3.Dot(top, to), ExternalCameras.WorldUp(-to));
                var side = Vector3.Cross(to, above) * (_shotSide ? 1f : -1f);
                var eye = own + (side * 0.85f - to * 0.6f + above * 0.3f) * distance;
                var middle = SafeNormalize(SafeNormalize(own - eye, to) + SafeNormalize(there - eye, to), to);
                // As F11 it tilts with the ship, so that the two stay side by side: there is more room across the picture than up.
                return (eye, eye + middle * distance, SafeNormalize(above - middle * Vector3.Dot(above, middle), ExternalCameras.WorldUp(-middle)));
            }
            case ShotKind.Orbit:
            {
                float turn = 0.6f + t * 1.6f;
                return (own + (backward * MathF.Cos(turn) + right * MathF.Sin(turn)) * distance + top * (0.45f * distance), own, up);
            }
            case ShotKind.Pass:   // the ship flies through the picture, from the front to behind
                return (own + right * (0.8f * distance) + top * (0.4f * distance) - backward * (distance * MathHelper.Lerp(1.6f, -1.2f, t)), own, up);
            default:
                return (own + backward * distance + top * (0.4f * distance), own - backward * (0.2f * distance), up);
        }
    }
}
