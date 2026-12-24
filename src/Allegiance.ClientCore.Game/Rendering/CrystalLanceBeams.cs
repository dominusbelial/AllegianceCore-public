using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Identifies one fired round for as long as it lives. The receipt time is part of it because
/// a ship that stands still fires every round from the same point.</summary>
public readonly record struct LanceRoundKey(SimVec Spawn, short ProjectileTypeId, long ReceivedLocalMs, short Launcher);

/// <summary>
/// P1164 — the Crystal Lance beam (not native; <c>visuals.crystalLance</c>). A round is drawn as one line from
/// the ship that fired it to the round itself. The line's source follows the firing ship; the head keeps the
/// flight the server simulates. When the round ends the head stops, the tail runs into that point and a flash
/// marks it. Letting go of the trigger frees our own beam from the ship: it flies on as a short dart.
/// <para>Also holds the one-shot-per-press gate (<see cref="GateTrigger"/>). Only a press that reaches a Lance
/// starts it, so holding fire keeps its native meaning for every other gun.</para>
/// </summary>
public sealed class CrystalLanceBeams
{
    /// <summary>One line to draw, in world space. <paramref name="Own"/>: fired by our own ship.</summary>
    public readonly record struct Beam(Vector3 Tail, Vector3 Head, Vector3 Color, bool Own = false);

    /// <summary>One four-spike flash to draw, in world space.</summary>
    public readonly record struct Glint(Vector3 Position, float WorldSize, float MinPixels, Vector3 Color);

    /// <summary>Where a firing ship is drawn this frame; false when it is not known.</summary>
    public delegate bool LauncherPose(short shipId, out Vector3 position, out Matrix rotation);

    /// <summary>How fast the tail runs into the head once a round ends or is let go, units/second.</summary>
    public const float DrainSpeed = 2600f;
    public const float FlashSeconds = 0.28f;
    /// <summary>Length of the dart left after the trigger is let go, world units.</summary>
    public const float DartLength = 90f;
    /// <summary>The part of a Lance's burst time that a press is sent for: 0.2 s of the lab core's 0.5 s.</summary>
    public const float TriggerShare = 0.4f;
    /// <summary>The same, at most, when slow frames kept two updates from carrying the press: 0.35 s. The release must
    /// reach the server before the full burst time, or a second volley follows.</summary>
    public const float LongestTriggerShare = 0.7f;
    /// <summary>How often ship updates repeat around a press, and for how long after it, seconds.</summary>
    public const double UpdateEvery = 0.05, UpdateTail = 0.2;
    /// <summary>Rounds of ours this close together in flight, world units, left from different guns.</summary>
    private const float SameVolley = 60f;

    private sealed class Streak
    {
        public Vector3 Head, Dir, Color, Source;
        public Vector3 MuzzleOffset;    // from the launcher, in the launcher's own frame
        public short Launcher;
        public bool Own, Released, HasSource, Ended;
        public float Traveled, Drain;
        public int SeenFrame, Mount = -1;
    }

    private readonly Dictionary<LanceRoundKey, Streak> _streaks = new();
    private readonly List<LanceRoundKey> _done = new();
    private readonly List<(Vector3 Position, Vector3 Color, float Age)> _flashes = new();
    private readonly List<Beam> _beams = new();
    private readonly List<Glint> _glints = new();
    private int _frame;
    private bool _keyDown;
    private double? _armedAt;       // when this press reached a Lance
    private double? _spentAt;       // when it stopped being sent to the server
    private float _burst;           // that Lance's burst time
    private int _pressUpdates;      // extra updates that carried this press
    private double _updateSent = double.NegativeInfinity;
    private readonly Dictionary<int, Vector3> _muzzles = new();   // our Lances' mounts, in the ship's own frame

    /// <summary>What the last <see cref="Advance"/> left to draw.</summary>
    public IReadOnlyList<Beam> Beams => _beams;
    public IReadOnlyList<Glint> Glints => _glints;

    /// <summary>P1189 — the Cure Lance: the same beam, its warm highlights mirrored to cold ones.</summary>
    public static bool IsBlue(Vector3 color) => color.Z > color.X;

    /// <summary>Drop every beam and flash (sector change, flag off). The press latch stays: a key held
    /// through a warp is still the same press.</summary>
    public void Reset()
    {
        _streaks.Clear();
        _flashes.Clear();
        _beams.Clear();
        _glints.Clear();
    }

    /// <summary>One shot per press: whether to send fire now. A press that reaches a Lance is sent for a fixed
    /// time, however long the key stays down and also when a quick click is already over; otherwise ship updates
    /// (every 0.15 s) could miss the click. Letting go also frees the beams of ours that are out; a shot that leaves
    /// later stays on the ship.</summary>
    public bool GateTrigger(bool fireDown, double now)
    {
        if (fireDown && !_keyDown)
        {
            _armedAt = _spentAt = null;     // a new press
            _muzzles.Clear();
            _pressUpdates = 0;
        }
        if (!fireDown && _keyDown)
            foreach (var s in _streaks.Values)
                if (s.Own) s.Released = true;
        _keyDown = fireDown;
        if (_armedAt is not { } armed) return fireDown;
        if (now - armed >= (_pressUpdates < 2 ? LongestTriggerShare : TriggerShare) * _burst) _spentAt ??= now;
        return _spentAt is null;
    }

    /// <summary>Tell the gate that this press reaches a Lance. The server's weapon, like native's, arms on the press,
    /// fires one burst time later whether or not the trigger is still down, and only then looks at the trigger
    /// (<c>Igc/weaponIGC.h:103-115</c>, <c>Igc/weaponIGC.cpp:149</c>, <c>:326-327</c>). One shot therefore means
    /// letting go in between: late enough for several ship updates (<see cref="WantsUpdate"/>) to carry the press,
    /// early enough for several more to carry the release.</summary>
    /// <param name="muzzle">The gun's place on the hull, or null when the hull's mounts are not known.</param>
    /// <param name="now">Wall-clock seconds: game time runs in bursts after a slow frame, which would squeeze
    /// the press into one server tick.</param>
    public void Armed(int mount, Vector3? muzzle, float burstSeconds, double now)
    {
        if (!_keyDown) return;
        if (_armedAt is null) (_armedAt, _burst) = (now, burstSeconds);
        if (muzzle is { } at) _muzzles[mount] = at;
    }

    /// <summary>Whether to send a ship update now, on top of the usual ones. The server keeps one update per tick and
    /// drops the rest whole, buttons included, so a press or its release carried by a single update can get lost.</summary>
    public bool WantsUpdate(double now)
    {
        if (_armedAt is null || now >= _spentAt + UpdateTail || now - _updateSent < UpdateEvery) return false;
        _updateSent = now;
        if (_spentAt is null) _pressUpdates++;
        return true;
    }

    /// <summary>Report one live round for this frame. Call for every Lance round before <see cref="Advance"/>;
    /// a round that is not reported has ended.</summary>
    /// <returns>False when the round has no direction to draw along.</returns>
    public bool Capture(in LanceRoundKey key, Vector3 head, Vector3 velocity, float elapsed, Vector3 color, bool own)
    {
        float speed = velocity.Length();
        if (speed < 1f) return false;
        if (!_streaks.TryGetValue(key, out var s))
            _streaks[key] = s = new Streak { Launcher = key.Launcher, Own = own };
        s.Head = head;
        s.Dir = velocity / speed;
        s.Color = color;
        s.Traveled = speed * elapsed;
        s.SeenFrame = _frame;
        return true;
    }

    /// <summary>Step to the end of this frame and rebuild <see cref="Beams"/> and <see cref="Glints"/>.</summary>
    public void Advance(float dt, LauncherPose launcherPose)
    {
        _beams.Clear();
        _glints.Clear();
        _done.Clear();
        foreach (var (key, s) in _streaks)
        {
            MoveSource(s, dt, launcherPose);
            var beam = s.Head - s.Source;
            float length = beam.Length();
            var dir = length > 1e-3f ? beam / length : s.Dir;
            if (s.SeenFrame != _frame)
            {
                if (!s.Ended)
                {
                    s.Ended = true;
                    _flashes.Add((s.Head, s.Color, 0f));
                }
                s.Drain += dt * DrainSpeed;
                length -= s.Drain;
                if (length <= 0f)
                {
                    _done.Add(key);
                    continue;
                }
            }
            _beams.Add(new Beam(s.Head - dir * length, s.Head, s.Color, s.Own));
            if (!s.Ended && !s.Released)
                _glints.Add(new Glint(s.Source, 7f, 14f, s.Color + (IsBlue(s.Color) ? new Vector3(0.12f, 0.3f, 0f) : new Vector3(0f, 0.3f, 0.12f))));
        }
        foreach (var key in _done) _streaks.Remove(key);

        for (int i = _flashes.Count - 1; i >= 0; i--)
        {
            var (position, color, age) = _flashes[i];
            age += dt;
            if (age >= FlashSeconds)
            {
                _flashes.RemoveAt(i);
                continue;
            }
            _flashes[i] = (position, color, age);
            _glints.Add(new Glint(position, 34f, 54f, (color + (IsBlue(color) ? new Vector3(0.15f, 0.35f, 0f) : new Vector3(0f, 0.35f, 0.15f))) * (1f - age / FlashSeconds)));
        }
        _frame++;
    }

    private void MoveSource(Streak s, float dt, LauncherPose launcherPose)
    {
        bool first = !s.HasSource;
        s.HasSource = true;
        if (first) s.Source = s.Head - s.Dir * s.Traveled;
        if (s.Released)
        {
            float left = Vector3.Distance(s.Head, s.Source);
            if (left > DartLength) s.Source += s.Dir * MathF.Min(DrainSpeed * dt, left - DartLength);
            return;
        }
        if (s.Launcher < 0 || s.Ended || !launcherPose(s.Launcher, out var at, out var rotation)) return;
        if (first)
        {
            var toLocal = Matrix.Transpose(rotation);
            s.MuzzleOffset = Vector3.Transform(s.Source - at, toLocal);
            if (s.Own) SnapToMuzzle(s, Vector3.TransformNormal(s.Dir, toLocal));
        }
        s.Source = at + Vector3.Transform(s.MuzzleOffset, rotation);
    }

    /// <summary>Our own ship has flown on by the time the server's round arrives, so the point the round left
    /// from now lies behind the gun. Hold the beam at the gun itself: the nearest free one, measured across the
    /// line of fire because the delay shifts the point mostly along it.</summary>
    private void SnapToMuzzle(Streak s, Vector3 localDir)
    {
        float best = float.MaxValue;
        foreach (var (mount, muzzle) in _muzzles)
        {
            bool taken = false;
            foreach (var other in _streaks.Values)
                taken |= other != s && other.Own && other.Mount == mount && other.SeenFrame == s.SeenFrame
                    && MathF.Abs(other.Traveled - s.Traveled) < SameVolley;
            var off = s.MuzzleOffset - muzzle;
            float across = (off - localDir * Vector3.Dot(off, localDir)).LengthSquared();
            if (!taken && across < best) (best, s.Mount) = (across, mount);
        }
        if (s.Mount >= 0) s.MuzzleOffset = _muzzles[s.Mount];
    }
}
