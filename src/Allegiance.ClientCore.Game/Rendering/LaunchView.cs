using System;
using Microsoft.Xna.Framework;
using SimOrientation = Allegiance.Core.Sim.Orientation;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>LV1 — the view from outside when your ship leaves a station (<c>visuals.launchView</c>), in the order of its choices.</summary>
public enum LaunchViewLook
{
    /// <summary>The port before LV1: straight into the cockpit.</summary>
    Off,
    /// <summary>Native, exact: <c>OverrideCamera</c> for 3 s (<c>WinTrek/WinTrek.cpp:6480-6535</c>), then its glide of 1 s into the cockpit.</summary>
    Classic,
    /// <summary>A — the camera swings from the ship's bow round to its stern and goes in from behind.</summary>
    Orbit,
    /// <summary>B — the camera waits beside the way out, the ship passes it, and it catches up.</summary>
    FlyBy,
}

/// <summary>LV1 — what the camera must not go through.</summary>
public interface ILaunchViewWalls
{
    /// <summary>How far a ball of <paramref name="radius"/> gets from <paramref name="from"/> towards <paramref name="to"/>: 1 is all the way.</summary>
    float Clear(Vector3 from, Vector3 to, float radius);
}

/// <summary>LV1 — the ship and what it left, at the moment the view begins. Lengths are game units.</summary>
/// <param name="Left">The centre of the station or carrier.</param>
/// <param name="Acceleration">At full throttle from rest, units per second squared.</param>
public readonly record struct LaunchViewStart(Vector3 Position, Matrix Rotation, Vector3 Velocity, float Radius, Vector3 Left,
    float MaxSpeed, float Acceleration);

/// <summary>LV1 — the camera of one launch. It moves nothing but the camera, allocates nothing while it runs, and has no clock of its
/// own. Two parts: the <b>shot</b> (<see cref="ShotSeconds"/>), and the <b>way home</b> into the view the player flies with.</summary>
public sealed class LaunchView
{
    public enum Part { None, Shot, Home }

    /// <summary><c>m_timeOverrideStop = now + 3.0f</c> (<c>WinTrek/WinTrek.cpp:6499</c>).</summary>
    public const float ShotSeconds = 3f;
    /// <summary><c>SetAnimation(InternalCamera(cm) ? 1.0f : 2.0f)</c> (<c>WinTrek/WinTrek.cpp:6594</c>).</summary>
    public const float HomeToCockpitSeconds = 1f, HomeToChaseSeconds = 2f;
    /// <summary>Looks A and B, after the player asked for the controls.</summary>
    public const float SkipSeconds = 0.4f;
    /// <summary>Native's near plane, <c>SetZClip(5.0f, 10000.0f)</c> (<c>WinTrek/WinTrek.cpp:323</c>); A and B come closer.</summary>
    public const float ClassicNear = 5f, CloseNear = 1f;
    private const float ClassicRoom = 7f, CloseRoom = 3f;

    // Look A: degrees from the stern and above the ship's plane, and the distance in ship radii.
    private const float OrbitFrom = 158f, OrbitTo = 4f, OrbitLow = 7f, OrbitHigh = 20f, OrbitNear = 3.9f, OrbitFar = 4.8f;
    /// <summary>Look A: how far of the whole time the swing takes. The camera is astern when the way in begins in earnest.</summary>
    private const float OrbitSwing = 0.93f;
    // Look B: when the ship passes, and how far from its side and below its plane the camera waits, in ship radii and units.
    private const float PassSeconds = 1.35f, PassSide = 2f, PassSideUnits = 10f, PassLow = 0.6f, CatchUpFrom = 1.3f, Lens = 24f, Follow = 4f;

    private LaunchViewStart _start;
    private Vector3 _forward, _up, _right, _post;
    private float _time, _homeTime, _homeSeconds, _side, _tilt, _wide, _reach = 1f;
    private bool _skipped, _toChase;
    private readonly SimOrientation _camera = new();
    private CameraPose _from;
    private Vector3 _fromOffset;

    public LaunchViewLook Look { get; private set; }
    public Part Now { get; private set; }
    public bool Running => Now != Part.None;
    /// <summary>The camera of this picture, in world coordinates.</summary>
    public CameraPose Pose { get; private set; }
    public float Near => Look == LaunchViewLook.Classic ? ClassicNear : CloseNear;
    /// <summary>The own hull is drawn: always in the shot; on the way home until the camera is about to enter it. Native draws it to the
    /// very end (<c>WinTrek/WinTrek.cpp:7296-7301</c>).</summary>
    public bool HullShown => HullOpacity > 0f;
    /// <summary>1, but for looks A and B in the moment before the camera enters the hull: it fades instead of vanishing.</summary>
    public float HullOpacity { get; private set; }
    /// <summary>1, but looks A and B put the own trail out while they go into the cockpit through it.</summary>
    public float TrailLight { get; private set; } = 1f;
    /// <summary>Seconds since the view began.</summary>
    public float Seconds => _time;

    public static LaunchViewLook Of(VisualOptions? options) => (LaunchViewLook)(options?.Choice(VisualFlags.LaunchViewKey)
        ?? VisualFlags.Find(VisualFlags.LaunchViewKey)?.DefaultChoiceIndex ?? 0);

    /// <summary>Begin a shot. The first <see cref="Step"/> places the camera.</summary>
    /// <param name="toChase">The player flies with the chase camera, so the view ends there and not in the cockpit.</param>
    public void Begin(LaunchViewLook look, in LaunchViewStart start, bool toChase, ILaunchViewWalls? walls)
    {
        End();
        if (look == LaunchViewLook.Off) return;
        (Look, Now, HullOpacity, _start) = (look, Part.Shot, 1f, start);
        (_time, _homeTime, _homeSeconds, _reach, _skipped, _toChase) = (0f, 0f, 1f, 1f, false, toChase);
        _forward = Unit(Vector3.TransformNormal(Vector3.Forward, start.Rotation), Vector3.Forward);
        _up = Unit(Vector3.TransformNormal(Vector3.Up, start.Rotation), Vector3.Up);
        _right = Vector3.Cross(_forward, _up);
        // WinTrek.cpp:6494-6496: always upright, never the ship's.
        _camera.Set(new SimVec(1f, 0f, 0f), new SimVec(0f, 0f, 1f));
        if (look != LaunchViewLook.Classic) ChooseSide(walls);
    }

    /// <summary>The shot is over now: its time is up, or the player took over.</summary>
    /// <param name="skipped">The player asked for it: the way home is shorter.</param>
    public void GoHome(bool skipped)
    {
        if (Now != Part.Shot) return;
        (Now, _homeTime, _skipped, _from) = (Part.Home, 0f, skipped && Look != LaunchViewLook.Classic, Pose);
        _homeSeconds = _skipped ? SkipSeconds : _toChase ? HomeToChaseSeconds : HomeToCockpitSeconds;
    }

    /// <summary>Nothing of it is left: the next picture is the player's own view.</summary>
    public void End() => (Now, HullOpacity, TrailLight) = (Part.None, 0f, 1f);

    /// <summary>One picture further. <paramref name="home"/> is the view the player flies with, for this ship pose.</summary>
    public void Step(float dt, Vector3 ship, in Matrix rotation, in CameraPose home, ILaunchViewWalls? walls)
    {
        if (Now == Part.None) return;
        _time += dt;
        if (Now == Part.Home && (_homeTime += dt) >= _homeSeconds) { End(); Pose = home; return; }
        Pose = Look == LaunchViewLook.Classic ? Classic(ship, home) : Port(ship, rotation, home);
        KeepClear(ship, home, dt, walls);
        if (Now == Part.Shot) _fromOffset = Pose.Eye - ship;
        TrailLight = Look == LaunchViewLook.Classic || _toChase ? 1f
            : 1f - Smooth(0.5f, 0.93f, Vector3.Dot(Unit(Pose.Eye - ship, Vector3.Zero), Unit(Vector3.TransformNormal(Vector3.Backward, rotation), _forward)));
        // Classic keeps native's hull to the end; its camera is only this near when a wall pushed it in.
        if (Look != LaunchViewLook.Classic || _reach < 1f && Now == Part.Shot)
            HullOpacity = Smooth(1.15f, 1.75f, (Pose.Eye - ship).Length() / MathF.Max(_start.Radius, 0.1f));
    }

    // ---- classic ----
    private CameraPose Classic(Vector3 ship, in CameraPose home)
    {
        if (Now == Part.Shot) return Track(ship);
        // CameraControl::Apply (WinTrek.cpp:333-364): from where the camera stood in the world, to a goal that moves.
        float i = 0.5f - 0.5f * MathF.Cos(MathF.PI * (_homeTime / _homeSeconds));
        return new(_from.Eye * (1f - i) + home.Eye * i, Quaternion.Slerp(_from.Orient, home.Orient, i), MathHelper.Lerp(_from.FovDeg, home.FovDeg, i));
    }

    /// <summary><c>TrackCamera(myPosition, m_positionOverrideTarget, radius * 3)</c> (<c>WinTrek/WinTrek.cpp:7199-7206</c>, <c>:6848-6883</c>):
    /// the camera is beyond the ship and looks past it at the middle of what it left. Its own "up" of the last picture steers the next.</summary>
    private CameraPose Track(Vector3 ship)
    {
        float length = _start.Radius * 3f;
        var axis = Unit(_start.Left - ship, -_forward);
        var up = X(_camera.GetUp());
        if (MathF.Abs(Vector3.Dot(up, axis)) > 0.95f) up = X(_camera.GetRight());
        var side = Vector3.Cross(axis, up);              // not a unit vector, as in native
        var eye = ship - axis * (length * 2f) + side * (length * 0.25f);
        _camera.TurnTo(new SimVec(axis.X, axis.Y, axis.Z));
        return new(eye, Quaternion.CreateFromRotationMatrix(PoseConverter.ToXnaRotation(_camera)), ExternalCameras.DefaultFovDegrees);
    }

    // ---- A and B ----
    /// <summary>Both looks are one move from the first picture into the cockpit. A direction from the ship and a distance are blended, never
    /// two places, so that the camera goes round the hull and enters it from astern.</summary>
    private CameraPose Port(Vector3 ship, in Matrix rotation, in CameraPose home)
    {
        var forward = Unit(Vector3.TransformNormal(Vector3.Forward, rotation), _forward);
        var homeOffset = home.Eye - ship;
        // A hull as long as the station is still in its door when the camera goes in, so then it comes from above.
        var homeDirection = _toChase ? Unit(homeOffset, -forward) : Unit(_up * (1.4f * _wide * _tilt) - forward, -forward);
        float homeDistance = _toChase ? homeOffset.Length() : 0f;

        Vector3 offset; float round, inward, fov = ExternalCameras.DefaultFovDegrees;
        if (_skipped)
        {
            offset = _fromOffset;
            float t = _homeTime / _homeSeconds;
            (round, inward, fov) = (Smooth(0f, 0.75f, t), Smooth(0.25f, 1f, t), _from.FovDeg);
        }
        else
        {
            float whole = ShotSeconds + (_toChase ? HomeToChaseSeconds : HomeToCockpitSeconds);
            if (Look == LaunchViewLook.Orbit)
            {
                float swing = MathHelper.Clamp(_time / ((ShotSeconds + HomeToCockpitSeconds) * OrbitSwing), 0f, 1f);
                offset = OrbitOffset(swing);
                // From the frame of the launch to that of the ship, in case it has turned.
                round = Smooth(ShotSeconds - 0.6f, whole - 0.1f, _time);
                inward = Smooth(ShotSeconds - 0.15f, whole, _time);
            }
            else
            {
                offset = _post - ship;
                float least = 1.35f * _start.Radius + CloseRoom;
                if (offset.Length() < least) offset = Unit(offset, _right * _side) * least;
                round = Smooth(CatchUpFrom, whole - 0.55f, _time);
                // First it catches up to a distance behind the ship, then it goes in.
                float reach = MathHelper.Lerp(offset.Length(), Follow * _start.Radius + CloseRoom, Smooth(CatchUpFrom, 2.4f, _time));
                offset = Unit(offset, _right * _side) * reach;
                inward = Smooth(2.5f, whole, _time);
                fov = MathHelper.Lerp(MathHelper.Lerp(Lens, 50f, Smooth(0.1f, PassSeconds, _time)), ExternalCameras.DefaultFovDegrees,
                    Smooth(PassSeconds + 0.2f, 3f, _time));
            }
        }
        var direction = Turn(Unit(offset, homeDirection), homeDirection, round, _up);
        float distance = MathHelper.Lerp(offset.Length(), homeDistance, inward);
        var eye = ship + direction * distance + (_toChase ? Vector3.Zero : homeOffset * inward);

        // It looks at the ship, a little towards what it left; near the end, where the player will look.
        var homeLook = Vector3.Transform(Vector3.Forward, home.Orient);
        var homeUp = Vector3.Transform(Vector3.Up, home.Orient);
        // From above (a huge hull) it keeps the ship in the picture until it goes in.
        float turn = MathF.Max(_wide > 0f && !_toChase ? 0f : round, Smooth(0.35f, 0.9f, inward));
        // Beside the ship's middle "at the ship" swings right round, so by then it looks ahead only.
        if (!_toChase) turn = MathF.Max(turn, 1f - Smooth(0.35f, 2.2f, (eye - ship).Length() / _start.Radius));
        var aim = ship + Unit(_start.Left - ship, -_forward) * (Look == LaunchViewLook.Orbit ? 0.75f * _start.Radius * (1f - Smooth(1.2f, 2.6f, _time)) : 0f);
        var look = Unit(Vector3.Lerp(Unit(aim - eye, homeLook), homeLook, turn * turn), homeLook);
        var up = Unit(Vector3.Lerp(_up, homeUp, turn), homeUp);
        return new(eye, Facing(look, up), MathHelper.Lerp(fov, home.FovDeg, inward));
    }

    private Vector3 OrbitOffset(float swing)
    {
        // Slow to start, quickest abeam, slow again astern.
        float s = Smooth(0f, 1f, MathF.Pow(swing, 1.15f));
        float angle = MathHelper.ToRadians(MathHelper.Lerp(OrbitFrom, OrbitTo + 80f * _wide, s));
        float height = MathHelper.ToRadians(MathHelper.Lerp(OrbitLow, OrbitHigh, MathF.Sin(MathF.PI * MathF.Min(1f, swing * 1.1f)))
            + 32f * _wide * s) * _tilt;
        var level = -_forward * MathF.Cos(angle) + _right * (_side * MathF.Sin(angle));
        var direction = level * MathF.Cos(height) + _up * MathF.Sin(height);
        return direction * (MathHelper.Lerp(OrbitFar, OrbitNear, MathF.Sin(MathF.PI * swing)) * _start.Radius + CloseRoom);
    }

    /// <summary>Fly the whole move ahead along the way the ship will take: starboard or port, above or below, and, for hulls so long that
    /// the station is still astern, wider round. The first that no wall touches is taken, else the best.</summary>
    private void ChooseSide(ILaunchViewWalls? walls)
    {
        float best = -1f; (float Side, float Tilt, float Wide) choice = (1f, 1f, 0f);
        for (int i = 0; i < 12 && best < 1f; i++)
        {
            (_side, _tilt, _wide) = (i % 2 == 0 ? 1f : -1f, i % 4 < 2 ? 1f : -1f, i / 4 * 0.5f);
            PlacePost();
            float clear = 1f, whole = ShotSeconds + (_toChase ? HomeToChaseSeconds : HomeToCockpitSeconds);
            for (_time = 0f; walls is not null && _time < whole; _time += 0.2f)
            {
                var ship = _start.Position + _forward * Travelled(_time);
                var home = new CameraPose(_toChase ? ship - _forward * (4f * _start.Radius) : ship, Facing(_forward, _up), ExternalCameras.DefaultFovDegrees);
                clear = MathF.Min(clear, walls.Clear(ship, Port(ship, _start.Rotation, home).Eye, CloseRoom * 1.5f));
            }
            if (clear > best + 1e-3f) (best, choice) = (clear, (_side, _tilt, _wide));
        }
        (_side, _tilt, _wide) = choice;
        _time = 0f;
        PlacePost();
    }

    private void PlacePost()
    {
        float r = _start.Radius;
        _post = _start.Position + _forward * MathF.Max(Travelled(PassSeconds), 2.4f * r) + _right * (_side * (PassSide * r + PassSideUnits))
            - _up * (_tilt * PassLow * r);
    }

    /// <summary>Where full throttle takes the ship: its speed nears the top speed as native's drag lets it (<c>Igc/shipIGC.cpp:2926-2936</c>).</summary>
    private float Travelled(float t)
    {
        float top = MathF.Max(_start.MaxSpeed, 1f), rate = MathF.Max(_start.Acceleration, 0.1f) / top;
        float first = MathF.Max(0f, Vector3.Dot(_start.Velocity, _forward));
        return top * t - (top - first) * (1f - MathF.Exp(-rate * t)) / rate;
    }

    // ---- both ----
    /// <summary>The camera hangs on a line from the ship: it is pulled in at once where a wall cuts the line, and let out slowly.</summary>
    private void KeepClear(Vector3 ship, in CameraPose home, float dt, ILaunchViewWalls? walls)
    {
        if (walls is null) return;
        float room = Look == LaunchViewLook.Classic ? ClassicRoom : CloseRoom, free = walls.Clear(ship, Pose.Eye, room);
        _reach = MathF.Min(free, _reach + dt * 0.6f);
        if (_reach < 1f) Pose = Pose with { Eye = Vector3.Lerp(ship, Pose.Eye, _reach) };
    }

    private static Vector3 X(SimVec v) => new(v.X, v.Y, v.Z);
    private static Vector3 Unit(Vector3 v, Vector3 otherwise)
    {
        float length = v.Length();
        return length > 1e-4f ? v / length : otherwise;
    }
    private static float Smooth(float a, float b, float x)
    {
        float t = MathHelper.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * t * (t * (t * 6f - 15f) + 10f);
    }

    /// <summary>Turn one direction towards another. Opposite ones turn about <paramref name="axis"/>.</summary>
    private static Vector3 Turn(Vector3 from, Vector3 to, float share, Vector3 axis)
    {
        float cos = MathHelper.Clamp(Vector3.Dot(from, to), -1f, 1f);
        if (cos > 0.9999f) return to;
        var normal = Vector3.Cross(from, to);
        normal = normal.LengthSquared() > 1e-5f ? Vector3.Normalize(normal) : axis;
        return Unit(Vector3.Transform(from, Quaternion.CreateFromAxisAngle(normal, MathF.Acos(cos) * share)), to);
    }

    private static Quaternion Facing(Vector3 look, Vector3 up)
    {
        var right = Vector3.Cross(look, up);
        right = right.LengthSquared() > 1e-6f ? Vector3.Normalize(right) : Vector3.Normalize(Vector3.Cross(look, MathF.Abs(look.Y) < 0.9f ? Vector3.Up : Vector3.Right));
        var top = Vector3.Cross(right, look);
        return Quaternion.CreateFromRotationMatrix(new Matrix(right.X, right.Y, right.Z, 0f, top.X, top.Y, top.Z, 0f, -look.X, -look.Y, -look.Z, 0f, 0f, 0f, 0f, 1f));
    }
}
