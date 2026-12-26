using Allegiance.Core.Sim;
using Allegiance.Core;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private RadarIconTextures? _browserRadarIcons;
    private readonly FlightRenderSnapshot _radarFrame = new();
    private FlightRenderSnapshot RadarFrame => _radarFrame;
    private Viewport RadarViewport => GraphicsDevice.Viewport;
    private bool RadarCommandCamera => CommandCameraActive;
    private bool RadarOwnHullVisible => IsExternalFlightCamera(_cameraMode);
    private CameraMode HudCamera => _cameraMode;   // the browser has no view that holds the target
    private short? _investAsteroidAabm => null; // no investment hover in browser
    private static void RadarModeChanged() { }
    private (bool, IReadOnlyList<short>, ChatTarget, short) RadarSubjects(short wing)
    {
        var state = LiveComposeState;
        var ships = ComposeSubjectIds(state);
        return (state is not (NativeComposeState.NotComposing or NativeComposeState.Shell), ships, ComposeSubjectTarget(state, ships.Count), state is NativeComposeState.Command or NativeComposeState.MouseCommand ? (short)_commandWing : wing);
    }
    private SimVec RadarAnchor(short id, FlightRenderSnapshot.Ship ship)
        => _poses.TryGetValue(id, out var pose) ? pose.Position : ship.Latest.Position;
    private void CaptureRadarFrame()
    {
        var world = _session.World;
        var id = world.MyShipId;
        short? sector = id is { } me && world.Ships.TryGetValue(me, out var own) ? RenderSector(own.SectorId) : null;
        _radarFrame.CaptureHeader(FlightRenderSnapshot.View.Read(world, id, sector));
        _radarFrame.CaptureSector(false);
        if (id is { } reference && sector is { } cluster) CaptureRadarShips(_radarFrame, reference, cluster);
    }
}
