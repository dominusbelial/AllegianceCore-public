using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
using NumericsVec2 = System.Numerics.Vector2;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private void ApplyCommandConsoleMode() => ApplyConsoleMode("ViewCommand", updatePointer: false);
    private bool ProjectCommandNorth(out Vector2 north)
    {
        north = default;
        return _camSmoothInit && ProjectToScreen(new Vector3(0, 3 * CommandGridRenderer.Radius / 4, 0),
            _camDisplay.RelativeView(), _camDisplay.Projection(GraphicsDevice.Viewport.AspectRatio, 10, 80000), _camDisplay.Eye, out north);
    }
    private static Matrix CommandChaseProjection(Matrix projection, float aspect) => projection;
    private CockpitCamera CommandCockpitCamera => _cockpitCamera;
    private ChaseCamera CommandChaseCamera => _chaseCamera;
    private KeyboardState CommandSelectionKeys => Keyboard.GetState();
    private bool CommandInputActive => _state == ClientState.Flying;
    private bool CommandDockedActive => _dockedActive;
    private bool CommandStarmapExpanded => _minimapExpanded;
    private bool CommandWindowActive => IsActive;
    private bool CommandHudSuppressed => _hudHidden || _directorActive;
    private bool CommandPaneAllowed => !TrainingActive || _trainingCommandPane;
    private bool CommandBarIsJet => _hudSkins?.Active.Renderer.Id == HudSkinIds.Jet;
    private void PlayCommandBarOver() => UiSounds?.PlayMouseOver();
    private void PlayCommandBarClick() => UiSounds?.PlayMapClick();   // mouseclickSound
    // Jet has the same menu in its own two colours.
    private (Color Back, Color Ink, Color Marked, Color Light, Color Shadow, Color Dark) WingMenuColours =>
        CommandBarIsJet && _jetPalettes?.Active.Renderer is Rendering.Jet.JetHudRenderer { Painter: var jet }
            ? (jet.Plate, jet.Primary, Color.Lerp(jet.Plate, jet.Primary, .3f), jet.Dim, jet.Dim, jet.Dim)
            : NativeWingMenuColours;
    private float CommandOwnRadius => _myRenderRadius;
    private MouseState ReadCommandMouse() => ReadProofMouse();
    private void StopOtherCommandCameras() { _directorActive = false; _freeCamActive = _orbitCamActive = false; }
    private void CloseCommandStarmap() => _minimapExpanded = false;
    private void SetCommandPointerVisibility() => IsMouseVisible = CommandCameraActive || !_mouseFlightEnabled;
    private int CommandRecipientColumn => _commandRecipientColumn;
    private int CommandWing => _commandWing;
    private short CommandVerb => _commandVerb;
    private void PlayCommandAccepted() => _sound?.PlayCommandAccepted();
    private void PlayOrderIssued() => _sound?.PlayAutopilotEngage();
    private bool CommandOrdersPaused => _skirmish?.Paused == true;
}
