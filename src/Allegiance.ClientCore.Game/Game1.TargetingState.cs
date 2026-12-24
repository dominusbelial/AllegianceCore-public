using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private (Matrix view, Matrix projection, Vector3 eye) TargetingCamera(SimVec simPos, Orientation simOrient)
    {
        var xnaPos = PoseConverter.ToXna(simPos - _ownDrawnBehind);   // OS4 — the camera hangs on the drawn ship
        var rot = PoseConverter.ToXnaRotation(simOrient);
        float aspect = HudViewport.AspectRatio;

        Matrix view, projection;
        Vector3 eye;
        if (_cameraMode == CameraMode.Cockpit)
            (view, projection) = _cockpitCamera.Matrices(xnaPos, rot, aspect, out eye);
        else if (_directorActive)
            // Director b-roll: targeting returns to the normal chase framing
            // (the director is cinematic only and cancels on any flight input).
            (view, projection) = _chaseCamera.Matrices(xnaPos, rot, aspect, 0f, out eye, _myRenderRadius);
        else
            // P580 — every other mode (incl. the native external modes) projects
            // candidates through the SAME camera the Draw pass is using this
            // frame, so targeting is accurate in the current view.
            (view, projection, eye) = ComputeFlightCamera(xnaPos, rot, simOrient, aspect, 0f);
        return (view, projection, eye);
    }
    private void RefreshTargetTitle() { if (_graphics is not null) RefreshWindowTitle(); }
    private void PlayTargetChanged() => _sound?.PlayNewTarget();
    private bool TargetFeedbackSuppressed => _hideHud || _directorActive || _hudHidden;
    private void DrawTargetFeedbackText(string text, Vector2 pos, Color color) => ActiveHud.DrawOverlayText(text, pos, color);
}
