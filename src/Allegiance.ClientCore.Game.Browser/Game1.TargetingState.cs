using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    private bool _semicolonNothingKeyWasDown, _apostropheCenterKeyWasDown;
    private bool LocalSpectating => false;
    private bool _directorActive => Watching;
    private bool _turretSeeded => false;
    private Orientation _turretOrientation => Orientation.Identity;
    private readonly Dictionary<short, PredictedPose> _poses = new();
    private readonly Dictionary<short, DataHullTypeIGC> _hullById = new();
    private readonly Dictionary<short, SimVec[]> _muzzleOffsetsById = new();
    private string? _targetNoMatchNoun;
    private double _targetNoMatchUntil;
    private const double TargetNoMatchDisplaySeconds = 2.5;
    private uint _hudFrame;
    private (Matrix View, Matrix Projection, Vector3 Eye) _targetCamera;
    private (Matrix view, Matrix projection, Vector3 eye) TargetingCamera(SimVec position, Orientation orientation) => _targetCamera;
    private static short? RenderShipId(ClientWorld world) => world.MyShipId;
    private static short RenderSector(short sector) => sector;
    private float HullLength(short hull) => _hullById.TryGetValue(hull, out var type) ? type.Length : 0;
    private static bool JoystickHoldsAction(string action) => false;
    private static void RefreshTargetTitle() { }
    private Microsoft.Xna.Framework.Audio.SoundEffect? _targetChime;
    private void PlayTargetChanged() { if (_menuAudio is not null) _targetChime?.Play(); }
    private enum AutopilotDisengageReason { TargetNothing }
    private void DisengageAutopilot(AutopilotDisengageReason reason) { _autoPilotEngaged = false; _autoTarget = null; }
    private bool TargetFeedbackSuppressed => Watching;
    private void DrawTargetFeedbackText(string text, Vector2 pos, Color color) =>
        (_hudSettings.Style == HudStyle.Classic ? _classicFlightHud! : _modernFlightHud!).DrawOverlayText(text, pos, color);
    private ShipSideTagRenderer _shipTagRenderer = null!;
    private RadarBracketRenderer _targetRadarRenderer = null!;
    private readonly List<ShipSideTagRenderer.ShipTag> _drawShipTags = new();
}
