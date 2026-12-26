using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>Port addition (Domingo 2026-12-26): the pilot looks through the turret of a gunner on board and keeps flying. Native has the
/// key (<c>TK_ViewTurret</c>) without the view: "not actually handled by the viewing code" (<c>WinTrek/WinTrek.cpp:9856-9863</c>). Each
/// press goes on to the next gunner and after the last back to the view from before. The server already sends each gunner's aim to
/// everyone who sees the ship. For a gunner the same key keeps its P295 meaning.</summary>
public sealed partial class Game1
{
    private readonly GunnerSight _gunnerSight = new();
    private short _gunnerViewId = -1;
    private CameraMode _gunnerViewHome = CameraMode.Cockpit;

    private void UpdateGunnerView(KeyboardState ks, bool composing)
    {
        if (_cameraMode == CameraMode.GunnerView && !CrewOf(out _).Any(c => c.Ship == _gunnerViewId)) LeaveGunnerView();
        if (IsTurretGunner())
        {
            ToggleCameraKey(ks, composing, "ViewTurret", CameraMode.ExternalTurret, ref _viewTurretWasDown);
            return;
        }
        bool down = ActionDown(ks, "ViewTurret"), pressed = down && !_viewTurretWasDown;
        _viewTurretWasDown = down;
        if (!pressed || composing || SpectatorCameraActive || _state != ClientState.Flying) return;
        var crew = CrewOf(out bool docked);
        if (docked) return;
        bool on = _cameraMode == CameraMode.GunnerView;
        if (GunnerSight.Next(crew, on ? _gunnerViewId : (short)-1) is not { } next)
        {
            if (on) LeaveGunnerView();
            else lock (_session.Gate) _session.World.PostSystemLine("Nobody mans a turret of your ship.");
            return;
        }
        if (!on) _gunnerViewHome = _cameraMode == CameraMode.Chase ? CameraMode.Chase : CameraMode.Cockpit;
        _directorActive = false;
        _headLookYaw = 0;
        _gunnerViewId = next;
        _cameraMode = CameraMode.GunnerView;
        Console.WriteLine($"[monogame] camera: {_cameraMode} ship {next}");
    }

    private void LeaveGunnerView()
    {
        _gunnerSight.Clear();
        _gunnerViewId = -1;
        _cameraMode = _gunnerViewHome;
        Console.WriteLine($"[monogame] camera: {_cameraMode}");
    }

    private List<(short Ship, short Mount)> CrewOf(out bool docked)
    {
        docked = true;
        var crew = new List<(short, short)>();
        lock (_session.Gate)
        {
            var world = _session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)) return crew;
            docked = own.StationId >= 0;
            if (docked || own.IsDead) return crew;
            foreach (var ship in world.Ships.Values)
                if (ship.ParentId == me && ship.BoardTurretId is >= 0 and not ShipEntity.BoardTurretObserver) crew.Add((ship.ShipId, ship.BoardTurretId));
        }
        return crew;
    }

    private bool TryGunnerView(Vector3 myPos, Matrix myRot, float aspect, float dt, out (Matrix, Matrix, Vector3) view)
    {
        view = default;
        Matrix? aim = null;
        bool firing;
        Vector3 turret = Vector3.Zero;
        lock (_session.Gate)
        {
            var world = _session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(_gunnerViewId, out var gunner) || gunner.ParentId != me
                || !world.Ships.TryGetValue(me, out var own)) return false;
            if (gunner.TurretFacing is { } facing) aim = PoseConverter.ToXnaRotation(facing);
            firing = gunner.TurretFiring;
            if (_hullById is { } hulls && hulls.TryGetValue(own.HullId, out var hull) && MuzzleOffsetsFor(hull) is { } mounts
                && (uint)gunner.BoardTurretId < (uint)mounts.Length) turret = PoseConverter.ToXna(mounts[gunner.BoardTurretId]);
        }
        var look = _gunnerSight.Follow(_gunnerViewId, aim, firing, myRot, dt);
        // The eye sits a little above the barrel, so the shots leave from below the middle of the picture.
        var (v, p) = _cockpitCamera.Matrices(myPos + Vector3.Transform(turret, myRot) + look.Up * 4f, look, aspect, out var eye);
        view = (v, p, eye);
        return true;
    }
}
