using System.Numerics;
using Allegiance.ClientCore.Training;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>MA-008 — the proof pilot for First Flight (<c>ALLEGIANCE_TRAIN_PROOF=1</c>). Like the other
/// lesson pilots it only presses keys, and always the player's current bindings, so a run with rebound
/// keys proves that what the prompts name is what works.</summary>
public sealed partial class Game1
{
    /// <summary>Fly the last step by hand instead of pressing the autopilot key.</summary>
    private bool _proofFirstFlightManual = false;
    private bool _proofFirstFlightHold = false;
    private bool _proofFirstFlightFast;

    private void DriveFirstFlight(FirstFlight lesson, List<Keys> keys)
    {
        _proofMouse = null;
        if (_proofFirstFlightHold) return; // the observer is reading or photographing the instruction
        // A press lasts a few frames and is then released, like a finger.
        bool press = Environment.TickCount64 % 700 < 300;
        if (_dockedActive || !TryOwnTrainingPose(out var position, out _, out _, out _))
        {
            if (press) ProofPressAction("ShopLaunch", keys);
            return;
        }
        float top = _embeddedHost?.PlayerShip.EffectiveMaxSpeed() ?? 90f;
        float speed = _ownSim.Velocity.Length();
        if (lesson.Step != FirstFlightStep.Throttle) _proofFirstFlightFast = false;
        switch (lesson.Step)
        {
            case FirstFlightStep.Throttle:
                if (speed >= top * .9f) _proofFirstFlightFast = true;
                if (press) ProofPressAction(_proofFirstFlightFast ? "ThrottleZero" : "ThrottleFull", keys);
                break;
            case FirstFlightStep.Turn when FirstFlightTarget(lesson) is { } mark:
                SteerWithBindings(mark, keys, .03f);
                break;
            case FirstFlightStep.Shoot when FirstFlightTarget(lesson) is { } mark:
            {
                SteerWithBindings(mark, keys, .015f);
                float distance = (mark - position).Length(), aim = OwnAimDegreesTo(mark);
                if (press) ProofPressAction(distance > 330f && aim < 8f ? "ThrottleFull" : "ThrottleZero", keys);
                if (distance < 380f && aim < 4f) ProofPressAction("FireWeapon", keys);
                break;
            }
            case FirstFlightStep.Dock when _proofFirstFlightManual:
                DriveManualLanding(keys);
                break;
            case FirstFlightStep.Dock:
                if (press && !_autoPilotEngaged) ProofPressAction("ToggleAutopilot", keys);
                break;
        }
    }

    private Vector3? FirstFlightTarget(FirstFlight lesson)
        => lesson.Target is { } t && _session.World.Ships.TryGetValue((short)t.Id, out var ship) && ship.Latest is { } pose
            ? ToSys(pose.Position) : null;

    private void SteerWithBindings(Vector3 target, List<Keys> keys, float deadband)
    {
        var arrows = new List<Keys>();
        SteerTowards(target, arrows, deadband);
        foreach (var key in arrows)
            ProofPressAction(key switch
            {
                Keys.Left => "YawLeft", Keys.Right => "YawRight", Keys.Up => "PitchUp", _ => "PitchDown",
            }, keys);
    }
}
