using System;
using System.Collections.Generic;
using System.Globalization;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Visual;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;
using XnaVec = Microsoft.Xna.Framework.Vector3;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// P1164 — the Crystal Lance on the client (<c>visuals.crystalLance</c>, default off, not native). Applies only
/// to projectile types whose core texture is <see cref="ProjectileVisual.LaserStreakTexture"/>; every other gun
/// takes its usual path whether the flag is on or off. Three parts, all keyed on that type:
/// the beam (<see cref="CrystalLanceBeams"/>, <see cref="LaserStreakRenderer"/>), one shot per press, and
/// shots drawn and sounded only when the server fires them. P1189 — the Cure Lance is the same in blue: its
/// projectile names the same texture and another colour.
/// <para>Dev hook, inert when unset: <b>ALLEGIANCE_LASER_PROOF</b> = <c>TRIGGER_SEC:DIST</c> fires a volley of
/// three beams every second at the point DIST units ahead of where the camera first looked. <c>:blue</c> after it makes
/// the second of each three a Cure Lance's.</para>
/// </summary>
public sealed partial class Game1
{
    private LaserStreakRenderer? _laserStreakRenderer;   // created on first use
    private readonly Dictionary<short, short> _lanceShotSound = new();   // projectile type → weapon's single-shot sound

    private int _lanceFireBits;   // group fire or the selected mount, as last pressed

    private double LanceClock => ClientNowMilliseconds / 1000.0;

    private bool CrystalLanceOn => _visuals.IsOn(VisualFlags.CrystalLanceKey);

    private bool IsLance(short projectileTypeId) =>
        CrystalLanceOn && ResolveProjectileVisual(projectileTypeId).Kind == ProjectileVisualKind.LaserStreak;

    /// <summary>One shot per press: sends the weapon buttons just long enough to arm a Lance.</summary>
    private FlightCommand GateLanceTrigger(FlightCommand cmd)
    {
        if (!CrystalLanceOn) return cmd;
        const int fireBits = ShipControlState.WeaponsMask | ShipControlState.SelectedWeaponMask;
        bool fireDown = (cmd.StateM & ShipControlState.WeaponsMask) != 0;
        if (fireDown) _lanceFireBits = cmd.StateM & fireBits;
        bool send = _flightEffects.CrystalLance.GateTrigger(fireDown, LanceClock);
        return send == fireDown ? cmd : cmd with { StateM = cmd.StateM & ~fireBits | (send ? _lanceFireBits : 0) };
    }

    /// <summary>True for a Lance: it gets no own-shot echo. The real first shot waits one burst after arming
    /// and lack of energy pushes later ones back (native <c>Igc/weaponIGC.h:103-115</c>,
    /// <c>Igc/weaponIGC.cpp:252</c>), so an echo would show a second beam at another moment.</summary>
    private bool LanceFiresFromServer(int mount, DataPartTypeIGC.Weapon weapon, int fireStateM, SimVec[]? muzzles)
    {
        if (!IsLance(weapon.ProjectileTypeId)) return false;
        _lanceShotSound[weapon.ProjectileTypeId] = weapon.SingleShotSound;
        bool selected = (fireStateM & ShipControlState.AllWeapons) != 0
            || ((fireStateM & ShipControlState.OneWeapon) != 0
                && mount == (fireStateM & ShipControlState.SelectedWeaponMask) >> ShipControlState.SelectedWeaponShift);
        XnaVec? muzzle = muzzles is not null && (uint)mount < (uint)muzzles.Length ? PoseConverter.ToXna(muzzles[mount]) : null;
        if (selected) _flightEffects.CrystalLance.Armed(mount, muzzle, weapon.DtimeBurst, LanceClock);
        return true;
    }

    private short? LanceShotSound(short projectileTypeId) =>
        _lanceShotSound.TryGetValue(projectileTypeId, out short sound) && IsLance(projectileTypeId) ? sound : null;

    /// <summary>Takes a Lance round for the beam pass; false leaves the round to the normal bolt path.</summary>
    private bool CaptureLanceRound(in BoltInput round, in ProjectileVisual visual, float elapsed)
    {
        if (visual.Kind != ProjectileVisualKind.LaserStreak || !CrystalLanceOn) return false;
        if (VrRepeatPass) return true;   // the first eye captured this frame
        bool own = round.LauncherShip >= 0 && round.LauncherShip == _session.World.MyShipId;
        return _flightEffects.CrystalLance.Capture(
            new LanceRoundKey(round.Spawn, round.ProjectileTypeId, round.ReceivedLocalMs, round.LauncherShip),
            PoseConverter.ToXna(round.Position), PoseConverter.ToXna(round.Velocity), elapsed,
            new XnaVec(visual.R, visual.G, visual.B), own);
    }

    private void DrawCrystalLance(short me, PredictedPose myPose, XnaVec cameraEye, Matrix view, Matrix proj,
        GameTime gameTime, bool hdr)
    {
        var beams = _flightEffects.CrystalLance;
        if (!CrystalLanceOn)
        {
            beams.Reset();
            return;
        }
        if (!VrRepeatPass)
        {
            CaptureLanceProof(cameraEye, view);
            beams.Advance((float)gameTime.ElapsedGameTime.TotalSeconds, LauncherPose);
        }
        if (beams.Beams.Count == 0 && beams.Glints.Count == 0) return;

        var r = _laserStreakRenderer ??= new LaserStreakRenderer(GraphicsDevice);
        r.Begin(view, proj, GraphicsDevice.Viewport.Height);
        foreach (var b in beams.Beams) r.Add(b.Tail - cameraEye, b.Head - cameraEye, b.Color);
        foreach (var g in beams.Glints) r.AddGlint(g.Position - cameraEye, g.WorldSize, g.MinPixels, g.Color);
        r.Draw(view, proj, floatTarget: hdr);

        bool LauncherPose(short id, out XnaVec position, out Matrix rotation)
        {
            // The drawn pose, so the beam stays on the hull the player sees.
            bool known = id == me || _poses.ContainsKey(id);
            var pose = id == me ? myPose : _poses.GetValueOrDefault(id);
            position = known ? PoseConverter.ToXna(pose.Position) : default;
            rotation = known ? PoseConverter.ToXnaRotation(pose.Orientation) : Matrix.Identity;
            return known;
        }
    }

    // ── ALLEGIANCE_LASER_PROOF ──────────────────────────────────────────────
    private static readonly (double Trigger, float Distance, bool Blue)? LanceProof = ParseLanceProof();
    private long _lanceProofStartMs = -1;
    private Matrix? _lanceProofCamera;   // the camera's world matrix at the trigger

    private static (double, float, bool)? ParseLanceProof()
    {
        var parts = (Environment.GetEnvironmentVariable("ALLEGIANCE_LASER_PROOF") ?? "").Split(':');
        return parts.Length is 2 or 3
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double trigger)
            && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float distance)
            ? (trigger, distance, parts.Length == 3 && parts[2] == "blue") : null;
    }

    private void CaptureLanceProof(XnaVec cameraEye, Matrix view)
    {
        if (LanceProof is not { } proof) return;
        const float speed = 625f;
        if (_lanceProofStartMs < 0) _lanceProofStartMs = _frameTimeMs;
        double since = (_frameTimeMs - _lanceProofStartMs) / 1000.0 - proof.Trigger;
        if (since < 0) return;
        var camera = _lanceProofCamera ??= Matrix.Invert(view) * Matrix.CreateTranslation(cameraEye);
        var target = camera.Translation + camera.Forward * proof.Distance;
        float span = proof.Distance * 0.55f;
        Span<XnaVec> offsets =
        [
            camera.Right * -span + camera.Up * span * 0.25f,
            camera.Right * span + camera.Up * span * 0.12f,
            camera.Up * -span * 0.7f + camera.Forward * span,
        ];
        // One volley a second; an older one may still be on its way.
        for (int volley = Math.Max(0, (int)since - 3); volley <= (int)since; volley++)
            for (int i = 0; i < offsets.Length; i++)
            {
                float elapsed = (float)(since - volley), traveled = speed * elapsed, reach = offsets[i].Length();
                if (traveled >= reach) continue;
                var dir = -offsets[i] / reach;
                _flightEffects.CrystalLance.Capture(new LanceRoundKey(default, (short)i, volley, -1),
                    target + offsets[i] + dir * traveled, dir * speed, elapsed,
                    proof.Blue && i == 1 ? new XnaVec(0.08f, 0.4f, 1f) : new XnaVec(1f, 0.04f, 0f), own: false);
            }
    }
}
