using System;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>What the camera does while the player holds it.</summary>
public enum HandShot
{
    /// <summary>Beside the ship, wherever it flies.</summary>
    Ride,
    /// <summary>In its place, turning after the ship as it flies past.</summary>
    Stay,
    /// <summary>Behind the ship, with what it is busy with in the picture too.</summary>
    Both,
    /// <summary>Slowly round the ship.</summary>
    Circle,
}

/// <summary>F2H — the player's hand on the camera while the AI pilot flies: the mouse and the flight keys move it round the own ship, which
/// stays in the middle, and the lens brings it closer without moving. The shot then stays until the player lets go. The ship knows nothing
/// of it.</summary>
public sealed partial class Director
{
    private const float HandPerPixel = 0.0035f, HandSteepest = 1.45f, HandFarthest = 4000f, HandLost = 6000f, HandNotch = 1.15f;
    private const float RoundPace = 1.3f, HigherPace = 0.9f, NearerPace = 1.1f, CirclePace = 0.12f, TiltPace = 0.9f, WidestLens = 0.7f, LongestLens = 8f;
    /// <summary>So many pixels before the hand takes over: a nudged table is no wish.</summary>
    internal const int HandNudge = 12;

    private bool _handTakesOver;
    private int _handNudged;
    private float _handYaw, _handPitch, _handDistance, _handTurn, _handTilt, _handZoom = 1f;
    private float _baseYaw, _basePitch, _lens = 1f, _lensNow = 1f;
    private float _pushTilt, _paceTilt, _handRoll;   // the picture itself, to the right
    private Vector3 _push, _pace, _stand;   // around, higher, nearer

    /// <summary>The player holds the camera.</summary>
    public bool Held { get; private set; }
    public HandShot Shot { get; private set; }
    /// <summary>How many times nearer the lens shows things.</summary>
    public float Lens => _lens;

    /// <summary>Mouse motion in pixels: the picture goes with the hand.</summary>
    public void Turn(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return;
        if (!Held && (_handNudged += Math.Abs(dx) + Math.Abs(dy)) < HandNudge) return;
        TakeHold();
        _handTurn -= dx * HandPerPixel;
        _handTilt += dy * HandPerPixel;
    }

    /// <summary>Every frame: the keys, each from -1 to 1. The camera gathers way and comes to rest softly.</summary>
    public void Fly(float around, float higher, float nearer, float tilt = 0f)
    {
        (_push, _pushTilt) = (new(around, higher, nearer), tilt);
        if (_push != Vector3.Zero || tilt != 0f) TakeHold();
    }

    /// <summary>Wheel notches; up is nearer.</summary>
    public void Zoom(float notches)
    {
        if (notches == 0f) return;
        TakeHold();
        _handZoom *= MathF.Pow(HandNotch, -notches);
    }

    /// <summary>Wheel notches for the lens; the camera stays where it is.</summary>
    public void TurnLens(float notches)
    {
        if (notches == 0f) return;
        TakeHold();
        _lens = Math.Clamp(_lens * MathF.Pow(HandNotch, notches), WidestLens, LongestLens);
    }

    /// <summary>The next of the four shots, from where the camera is.</summary>
    public void NextShot()
    {
        if (!Held) { TakeHold(); return; }
        Shot = (HandShot)(((int)Shot + 1) % 4);
        _handTakesOver = true;
    }

    /// <summary>Back to the director, which goes on with a new shot.</summary>
    public void LetGo()
    {
        if (Held) (_timeInShot, _up) = (_dwell, HandUp);
        (Held, Shot, _handTakesOver, _handNudged, _handTurn, _handTilt, _handZoom, _lens) = (false, HandShot.Ride, false, 0, 0f, 0f, 1f, 1f);
        (_push, _pace, _pushTilt, _paceTilt, _handRoll) = (default, default, 0f, 0f, 0f);
    }

    /// <summary>The picture's "up" with the player's tilt in it, which stays until the camera is let go.</summary>
    private Vector3 HandUp => _handRoll == 0f ? _up
        : Vector3.Transform(_up, Matrix.CreateFromAxisAngle(SafeNormalize(_lookAt - _eye, -Vector3.UnitZ), _handRoll));

    private void TakeHold()
    {
        if (!Held) (Held, _handTakesOver, _handNudged) = (true, true, 0);
    }

    private static (float Yaw, float Pitch) Angles(Vector3 v) => (MathF.Atan2(v.X, v.Z), MathF.Asin(Math.Clamp(v.Y / MathF.Max(v.Length(), 1e-3f), -1f, 1f)));

    private static Vector3 Toward(float yaw, float pitch) => new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));

    private void MoveByHand(float dt, Vector3 own, Vector3 moved, Vector3? subject, float ownRadius, bool cut)
    {
        float usual = MathF.Max(ownRadius * 4.5f, 40f);
        // A camera that stays behind cannot follow through an aleph; one that lost the ship is of no use.
        if (Shot == HandShot.Stay && (cut || !_handTakesOver && (_stand - own).Length() > HandLost))
        {
            (Shot, _handDistance, cut) = (HandShot.Ride, usual, true);
            (_baseYaw, _basePitch) = (0f, 0f);
        }
        if (_handTakesOver)
        {
            // From where the camera is, so nothing jumps.
            var from = _havePose && !cut ? _eye + moved - own : new Vector3(0f, 0.3f, 1f) * usual;
            (_handDistance, (_handYaw, _handPitch)) = (MathF.Max(from.Length(), 1f), Angles(from));
            (_baseYaw, _basePitch) = (0f, 0f);
            if (Shot == HandShot.Both)
            {
                (_baseYaw, _basePitch) = (_handYaw - 0.35f, _handPitch - 0.2f);
                (_handYaw, _handPitch, _handDistance) = (0.35f, 0.2f, MathF.Min(_handDistance, usual * 2f));
            }
            _stand = own + from;
            _handTakesOver = false;
        }

        _pace = Vector3.Lerp(_pace, _push, 1f - MathF.Exp(-dt / 0.3f));
        var step = _pace * dt;
        _paceTilt = MathHelper.Lerp(_paceTilt, _pushTilt, 1f - MathF.Exp(-dt / 0.3f));
        _handRoll = MathHelper.WrapAngle(_handRoll + _paceTilt * TiltPace * dt);
        float turn = _handTurn + step.X * RoundPace + (Shot == HandShot.Circle ? CirclePace * dt : 0f), tilt = _handTilt + step.Y * HigherPace;
        float zoom = _handZoom * MathF.Exp(-step.Z * NearerPace);
        (_handTurn, _handTilt, _handZoom) = (0f, 0f, 1f);

        if (Shot == HandShot.Stay)
        {
            var from = _stand - own;
            (_handDistance, (_handYaw, _handPitch)) = (from.Length(), Angles(from));
        }
        if (Shot == HandShot.Both && subject is { } there)
        {
            var (yaw, pitch) = Angles(own - there);
            float slow = cut ? 1f : 1f - MathF.Exp(-dt / 0.5f);
            _baseYaw += MathHelper.WrapAngle(yaw - _baseYaw) * slow;
            _basePitch += (pitch - _basePitch) * slow;
        }
        bool still = Shot == HandShot.Stay && turn == 0f && tilt == 0f && zoom == 1f;
        Vector3 eye;
        if (still) eye = _stand;
        else
        {
            _handYaw += turn;
            _handPitch = Math.Clamp(_handPitch + tilt, -HandSteepest - _basePitch, HandSteepest - _basePitch);
            _handDistance = Math.Clamp(_handDistance * zoom, MathF.Max(ownRadius * 1.6f, 6f), HandFarthest);
            _stand = eye = own + Toward(_baseYaw + _handYaw, Math.Clamp(_basePitch + _handPitch, -HandSteepest, HandSteepest)) * _handDistance;
        }

        var look = own;
        if (Shot == HandShot.Both && subject is { } also)
            look = eye + SafeNormalize(SafeNormalize(own - eye, Vector3.UnitZ) + SafeNormalize(also - eye, Vector3.UnitZ), own - eye) * _handDistance;
        if (cut || !_havePose) { (_eye, _lookAt, _up, _havePose, _lensNow) = (eye, look, Vector3.Up, true, _lens); return; }
        // The hand is followed at once, the ship comes to the middle a little later.
        float near = 1f - MathF.Exp(-dt / 0.08f), calm = 1f - MathF.Exp(-dt / 0.35f);
        _eye = Vector3.Lerp(Shot == HandShot.Stay ? _eye : _eye + moved, eye, near);
        _lookAt = Vector3.Lerp(_lookAt + moved, look, calm);
        _up = SafeNormalize(Vector3.Lerp(_up, Vector3.Up, calm), Vector3.Up);
        _lensNow = MathHelper.Lerp(_lensNow, _lens, 1f - MathF.Exp(-dt / 0.15f));
    }
}
