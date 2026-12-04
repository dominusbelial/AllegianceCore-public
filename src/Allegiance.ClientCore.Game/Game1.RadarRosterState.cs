using Allegiance.Core.Sim;
using Allegiance.Core;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Flight;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private FlightRenderSnapshot RadarFrame => _frame;
    private Viewport RadarViewport => GraphicsDevice.Viewport;
    private bool RadarCommandCamera => CommandCameraActive;
    private bool RadarOwnHullVisible => IsExternalFlightCamera(_cameraMode);
    private SimVec RadarAnchor(short id, FlightRenderSnapshot.Ship ship) =>
        _shipArt.TryGetValue(id, out var art) && art.Hull == ship.HullId && art.Side == ship.SideId
        && _poses.TryGetValue(id, out var pose) ? pose.Position : ship.Latest.Position;
    private (bool Composing, IReadOnlyList<short> Ships, ChatTarget Target, short Wing) RadarSubjects(short myWing)
    {
        var state = LiveComposeState;
        var ships = ComposeSubjectIds(state);
        return (state is not (NativeComposeState.NotComposing or NativeComposeState.Shell), ships,
            ComposeSubjectTarget(state, ships.Count),
            state is NativeComposeState.Command or NativeComposeState.MouseCommand ? (short)_commandWing : myWing);
    }
    private void RadarModeChanged() => TrainingRadarLod.Current = (int)_radarMode;
}
