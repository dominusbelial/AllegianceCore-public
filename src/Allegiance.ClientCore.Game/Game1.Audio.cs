using System.Net.Http;
using System.Net.Http.Json;
using System.Linq;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.QuickChat;
using Allegiance.ClientCore.MonoGame.Capture;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;
using XnaModel = Microsoft.Xna.Framework.Graphics.Model;
using NumericsVec2 = System.Numerics.Vector2;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// The audio slice of <see cref="Game1"/> (P384 stage-7 split from <c>Game1.cs</c>).
/// Partial class — shares the <c>Game1</c> type, so private field/method access
/// across the split files is unaffected.
/// </summary>
public sealed partial class Game1
{
    /// <summary>P757 — native <c>noTurretsSound</c> (Igc/sounds.h; sounddef.mdl:
    /// <c>vo_sal_noturrets</c>), the BOARD_NACK turret-race cue.</summary>
    private const string NoTurretsWave = "vo_sal_noturrets";



    /// <summary>
    /// P232 — drive the weapon-fire one-shot and the per-projectile in-flight
    /// ambient sounds from the local ship's live world state each frame. Under
    /// the Gate lock it prunes expired projectiles, gathers every projectile
    /// within audible range of the local ship (with its listener distance via
    /// <see cref="ProjectileEntity.PositionAt"/>), and hands that to the pure
    /// <see cref="ProjectileSoundPlanner"/>, whose Start/Update/Stop commands
    /// are replayed against <see cref="SoundManager"/>: a newly-spawned bolt
    /// that left OUR muzzle (spawn within
    /// <see cref="Audio.ProjectileAmbientSoundCurve.FireOriginRadius"/> of the
    /// listener — the port's own local-vs-other discrimination, since the P88
    /// wire carries no shooter id) also plays the weapon-fire one-shot,
    /// mirroring native's fFiringShot → single-shot path (trekigc.cpp:1005-1012);
    /// every in-range bolt gets a distance-scaled ambient loop that swells as it
    /// passes the cockpit and stops on expiry/recession (native's per-object
    /// AmbientSoundSite, trekigc.cpp:694-728). The console lines are the live
    /// audio-state surface (the same [monogame] audio convention as P213/P216),
    /// used for the P232 live proof.
    /// </summary>
    /// <summary>While docked the space scene is not heard (native: the hangar/loadout
    /// screen replaces the combat view, WinTrek.cpp:6706-6718), but the per-object
    /// ambient loops (projectiles, missiles, probes, alephs, stations, asteroids) are
    /// only stopped by these flight-frame updates — docking left them looping
    /// forever. Muted, each update feeds its planner an empty set and replays only
    /// the planner's Stop commands (no explosion/launch/deploy one-shots), so every
    /// loop stops and the planners start them again on launch.</summary>
    private bool _worldAmbientMuted;

    /// <summary>P1155 — the last logged probe-ambient voice count, so the
    /// ear-proxy line prints only when the count changes (bounded logging).</summary>
    private int _probeAmbientVoicesLogged = -1;

    internal static IEnumerable<T> AmbientCommandsFor<T>(bool muted, List<T> commands, Func<T, bool> isStop)
        => muted ? commands.Where(isStop) : commands;

    private IEnumerable<T> AmbientCommands<T>(List<T> commands, Func<T, bool> isStop)
        => AmbientCommandsFor(_worldAmbientMuted, commands, isStop);

    private void SilenceWorldAmbientLoops()
    {
        _worldAmbientMuted = true;
        try
        {
            UpdateProjectileSounds();
            UpdateMissileSounds();
            UpdateProbeSounds();
            UpdateWarpSounds();
            UpdateStationSounds();
            UpdateAsteroidSounds();
            UpdateConstructionSounds();
            UpdateMissileWarning();
        }
        finally { _worldAmbientMuted = false; }
    }

    private void UpdateProjectileSounds()
    {
        var world = _session.World;
        // P871 — the local-fire detection also drives force feedback, so it runs
        // even when the audio device is inert (native's PlayFFEffect is
        // independent of the sound mixer).
        var snd = _sound;

        long now = ClientNowMilliseconds;
        List<(ProjectileEntity Entity, float Distance)> inRange = new();
        // P893 — per-projectile world pose, captured under the Gate and replayed
        // with the planner's commands so each ambient loop carries the native 3D
        // emitter (er_beam's ThreeDSound(200), sounddef.mdl:14).
        var poses = new Dictionary<ProjectileEntity, (SimVec Pos, SimVec Vel)>();
        short? myShipId = null;
        short? gunnerShipId = null;

        lock (_session.Gate)
        {
            world.PruneExpiredProjectiles(now);
            // P803 — a boarded gunner/observer hears from its CARRIER (native
            // GetSourceShip): its own record keeps the docked pose, so the turret's
            // shots never counted as local fire and the gunner heard no gun sound.
            ShipEntity? listener = null;
            if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own))
            {
                listener = own.ParentId >= 0 && world.Ships.TryGetValue(own.ParentId, out var carrier) ? carrier : own;
                // P871 — native weapon fire credits the model it passes to
                // PlayFFEffect: the gunner's own ship when one mans the turret,
                // else the firing ship (weaponIGC.cpp:174).
                myShipId = me;
                gunnerShipId = own.ParentId >= 0 ? me : null;
            }
            if (listener?.Latest is { } meUp)
            {
                var anchor = meUp.Position;
                // P893 — while 3D is on, admit loops out to the native −60 dB
                // audibility range (Sound3DModel.AudibleRange), not the hand-tuned
                // curve radius — the voice budget then ranks by native gain, like
                // native's virtual-buffer priority (ds3dengine.cpp:372-443).
                float range = Audio.ProjectileAmbientSoundCurve.AudibleRadius;
                if (snd?.Sound3DEnabled == true)
                    range = MathF.Max(range, Audio.Native3DMix.AudibleRange(Audio.Native3DRole.ProjectileAmbient));
                short hearsAs = listener.ShipId;
                if (snd is not null) snd.OwnShipId = hearsAs;
                foreach (var pj in world.Projectiles)
                {
                    // SD1 — a recording has the own rounds too; a live flight never does (see PlayRecordedOwnShot).
                    if (Rewatching && pj.LauncherId == hearsAs && pj.LauncherType == Allegiance.Core.IgcObjectType.Ship)
                    {
                        if (pj.ReceivedLocalMs > _rewatchShotMs && now - pj.ReceivedLocalMs < FreshShotMs && !_worldAmbientMuted)
                        {
                            PlayRecordedOwnShot(pj);
                            _rewatchShotMs = pj.ReceivedLocalMs;
                        }
                        continue;
                    }
                    var pos = pj.PositionAt(now);
                    float dist = (pos - anchor).Length();
                    if (dist > range) continue;
                    inRange.Add((pj, dist));
                    poses[pj] = (pos, pj.Velocity);
                }
                // P893 — bound the started loops to the 64 nearest bolts (the
                // port's stand-in for native's cheap software virtual buffers:
                // OpenAL sources are a 256-shared pool, so a 200-bolt storm must
                // not materialise every one of them as a live instance).
                if (inRange.Count > 64)
                {
                    inRange.Sort((a, b) => a.Distance.CompareTo(b.Distance));
                    inRange.RemoveRange(64, inRange.Count - 64);
                }
            }
        }

        if (_worldAmbientMuted) inRange.Clear();
        foreach (var cmd in AmbientCommands(_projectileSoundPlanner.Plan(inRange), c => c.Action == Audio.ProjectileSoundAction.Stop))
        {
            switch (cmd.Action)
            {
                case Audio.ProjectileSoundAction.Start:
                    if (cmd.IsLocalFire)
                    {
                        if (snd is { NewMix: true }) { }   // SD1 — below, by who fired it
                        else if (LanceShotSound(cmd.Projectile.ProjectileTypeId) is { } lanceSound)
                            snd?.PlayWeaponFire(lanceSound);   // P1164 — the Lance's own wave
                        else
                            snd?.PlayWeaponFire();
                        // P871 / SIM-0179 — effectFire for our own shot
                        // (weaponIGC.cpp:174 through the PlayFFEffect model gate).
                        if (myShipId is { } me2)
                            ForceFeedbackWeaponFire(me2, gunnerShipId, myShipId);
                        Console.WriteLine("[monogame] audio: weapon fire");
                    }
                    if (snd is { NewMix: true } && now - cmd.Projectile.ReceivedLocalMs < FreshShotMs && poses.TryGetValue(cmd.Projectile, out var muzzle))
                    {
                        // SD1 — every gun has its own weapon's wave: the own one in the cockpit, the others where they are.
                        short shot = ShotSoundId(cmd.Projectile.ProjectileTypeId);
                        if (cmd.Projectile.LauncherId == snd.OwnShipId && cmd.Projectile.LauncherType == Allegiance.Core.IgcObjectType.Ship)
                            snd.PlayWeaponFire(shot);
                        else snd.PlayOtherGun(shot, cmd.Projectile.LauncherId, muzzle.Pos);
                    }
                    snd?.StartProjectileAmbient(cmd.Projectile, cmd.Volume,
                        poses.TryGetValue(cmd.Projectile, out var pose) ? pose.Pos : null);
                    Console.WriteLine("[monogame] audio: projectile ambient start");
                    break;
                case Audio.ProjectileSoundAction.Update:
                    snd?.UpdateProjectileAmbient(cmd.Projectile, cmd.Volume,
                        poses.TryGetValue(cmd.Projectile, out var pose2) ? pose2.Pos : null);
                    break;
                case Audio.ProjectileSoundAction.Stop:
                    snd?.StopProjectileAmbient(cmd.Projectile);
                    Console.WriteLine("[monogame] audio: projectile ambient stop");
                    break;
            }
        }
    }

    private readonly HashSet<short> _missilesAtMe = new();   // SD1 — these the pilot hears before all others

    /// <summary>
    /// P236 — drive the three missile sound cues from the local ship's live world
    /// state each frame, mirroring the P232 projectile-sound wiring (same
    /// pure-planner pattern). Under the Gate lock it gathers every missile in the
    /// LOCAL ship's sector (the draw loop's own visibility filter — a missile in a
    /// neighbouring sector is separated by a warp and inaudible), pairs each with
    /// its listener distance and local-launch attribution, and hands that to the
    /// pure <see cref="Audio.MissileSoundPlanner"/>. Its commands are replayed
    /// against <see cref="Audio.SoundManager"/>: a newly-spawned missile that left
    /// OUR muzzle (spawn within
    /// <see cref="Audio.MissileAmbientSoundCurve.LaunchOriginRadius"/> — the port's
    /// local-vs-other discrimination, since native positions the launch sound at
    /// the firing ship) plays the launch one-shot; every in-sector missile gets a
    /// distance-scaled in-flight ambient loop; a missile that vanishes (impact /
    /// expiry / prune) plays the tiered explosion one-shot at its last-known
    /// detonation site. Console lines are the live audio-state surface (the same
    /// [monogame] audio convention as P213/P216/P232), used for the P236 live proof.
    /// </summary>
    private void UpdateMissileSounds()
    {
        var world = _session.World;
        if (_sound is not { } snd) return;

        var inSector = new List<Audio.MissileSoundSample>();
        _missilesAtMe.Clear();
        lock (_session.Gate)
        {
            if (world.MyShipId is { } me
                && world.Ships.TryGetValue(me, out var own)
                && own.Latest is { } meUp)
            {
                var anchor = meUp.Position;
                short mySector = own.SectorId;
                foreach (var (_, ms) in world.Missiles)
                {
                    if (ms.ClusterId != mySector) continue;
                    if (ms.TargetId == me && ms.TargetType == Allegiance.Core.IgcObjectType.Ship) _missilesAtMe.Add(ms.MissileId);
                    float dist = (ms.Position - anchor).Length();
                    inSector.Add(new Audio.MissileSoundSample(
                        ms.MissileId, ms.Position, dist,
                        Audio.MissileAmbientSoundCurve.IsLocalLaunch(dist)));
                }
            }
        }

        if (_worldAmbientMuted) inSector.Clear();
        foreach (var cmd in AmbientCommands(_missileSoundPlanner.Plan(inSector,
            // P893 — while 3D is on, admit missiles out to the native −60 dB range.
            snd.Sound3DEnabled ? Audio.Native3DMix.AudibleRange(Audio.Native3DRole.MissileFlight) : null),
            c => c.Action == Audio.MissileSoundAction.AmbientStop))
        {
            switch (cmd.Action)
            {
                case Audio.MissileSoundAction.Launch:
                    snd.PlayMissileLaunch();
                    Console.WriteLine("[monogame] audio: missile launch");
                    break;
                case Audio.MissileSoundAction.AmbientStart:
                    snd.StartMissileAmbient(cmd.MissileId, cmd.Volume,
                        cmd.Position);
                    Console.WriteLine("[monogame] audio: missile ambient start");
                    break;
                case Audio.MissileSoundAction.AmbientUpdate:
                    snd.UpdateMissileAmbient(cmd.MissileId, cmd.Volume,
                        cmd.Position, atMe: _missilesAtMe.Contains(cmd.MissileId));
                    break;
                case Audio.MissileSoundAction.AmbientStop:
                    snd.StopMissileAmbient(cmd.MissileId);
                    Console.WriteLine("[monogame] audio: missile ambient stop");
                    break;
                case Audio.MissileSoundAction.Explosion:
                    snd.PlayMissileExplosion(cmd.Tier, cmd.Volume, cmd.Position);
                    Console.WriteLine($"[monogame] audio: missile explosion (tier {cmd.Tier})");
                    break;
            }
        }
    }

    /// <summary>
    /// P264 — drive the incoming-missile warning loop from the server-streamed
    /// "an enemy missile is tracking YOU" state: each frame the pure
    /// <see cref="Audio.MissileWarningController"/> edge-detects arm / per-frame
    /// pitch / disarm from <c>ClientWorld.MissileTrack</c> (populated by the
    /// owner-only <c>MISSILE_TRACK_WARNING(208)</c>, the port of native's
    /// client-side check at <c>WinTrek/trekigc.cpp:5025-5071</c>), and the command
    /// is replayed against <see cref="Audio.SoundManager"/>: an arm starts the
    /// <c>missilelockonme</c> loop at the best-lock pitch, each armed frame
    /// refreshes the pitch ramp, a disarm stops it. Console lines are the live
    /// audio-state surface (the same [monogame] audio convention as P236).
    /// </summary>
    private void UpdateMissileWarning()
    {
        var world = _session.World;
        if (_sound is not { } snd) return;

        var track = world.MissileTrack;   // plain-data snapshot; no Gate needed
        // Without an own ship in flight nothing else would stop the lock tone (2026-12-24: it went on after the match, until the next launch).
        if (_worldAmbientMuted || !world.MissileToneOn) snd.StopMissileTone();
        var cmd = _missileWarningController.Plan(track.IsTracked && !_worldAmbientMuted, track.BestLock);
        if (cmd.Action == Audio.MissileWarningAction.None) return;

        snd.UpdateMissileWarning(cmd);
        switch (cmd.Action)
        {
            case Audio.MissileWarningAction.Arm:
                Console.WriteLine($"[monogame] audio: incoming missile warning ARMED (bestLock {cmd.BestLock:F3})");
                break;
            case Audio.MissileWarningAction.Disarm:
                Console.WriteLine("[monogame] audio: incoming missile warning CLEARED");
                break;
        }
    }

    /// <summary>
    /// P260 — drive the two probe sound cues from the live in-sector probe set
    /// each frame, mirroring the P236 missile wiring (same pure-planner pattern).
    /// Under the Gate lock it gathers every probe in the LOCAL ship's sector,
    /// pairs each with its listener distance and its own-side / own-deploy
    /// attribution, and hands that to the pure <see cref="Audio.ProbeSoundPlanner"/>.
    /// Its commands are replayed against <see cref="Audio.SoundManager"/>: a
    /// freshly-deployed probe that the LOCAL ship dropped (launcherShipId ==
    /// MyShipId) plays the deploy one-shot; every own-side in-sector probe gets a
    /// distance-scaled scanning ambient loop; a probe that vanishes (destroyed /
    /// expired / the player left its sector) stops its ambient. Console lines are
    /// the live audio-state surface (the same [monogame] audio convention as
    /// P232/P236), used for the P260 live proof.
    /// P1155 — only the nearest <see cref="Audio.ProbeSoundPlanner.MaxAmbientVoices"/>
    /// own-side ambients sound (native's engine admits at most
    /// m_nNumBuffersDesired voices by dynamic priority, soundengine/ds3dengine.cpp:404-424);
    /// every other probe's loop is stopped, and the bounded
    /// "[monogame] audio: probe ambient voices N/4" line reports the live count
    /// whenever it changes (the ear-proxy for the P1155 proof).
    /// </summary>
    private void UpdateProbeSounds()
    {
        var world = _session.World;
        if (_sound is not { } snd) return;

        var inSector = new List<Audio.ProbeSoundSample>();
        lock (_session.Gate)
        {
            if (world.MyShipId is { } me
                && world.Ships.TryGetValue(me, out var own)
                && own.Latest is { } meUp)
            {
                var anchor = meUp.Position;
                short mySector = own.SectorId;
                short mySide = world.MySideId ?? -1;
                foreach (var (_, pe) in world.Probes)
                {
                    if (pe.ClusterId != mySector) continue;
                    float dist = (pe.Position - anchor).Length();
                    inSector.Add(new Audio.ProbeSoundSample(
                        pe.ProbeId, pe.Position, dist,
                        IsOwnSide: pe.SideId == mySide,
                        IsOwnDeploy: pe.LauncherShipId == me));
                }
            }
        }

        if (_worldAmbientMuted) inSector.Clear();
        foreach (var cmd in AmbientCommands(_probeSoundPlanner.Plan(inSector,
            // P893 — while 3D is on, admit probes out to the native −60 dB range.
            snd.Sound3DEnabled ? Audio.Native3DMix.AudibleRange(Audio.Native3DRole.ProbeAmbient) : null),
            c => c.Action == Audio.ProbeSoundAction.AmbientStop))
        {
            switch (cmd.Action)
            {
                case Audio.ProbeSoundAction.Deploy:
                    snd.PlayProbeDeploy();
                    Console.WriteLine("[monogame] audio: probe deploy");
                    break;
                case Audio.ProbeSoundAction.AmbientStart:
                    snd.StartProbeAmbient(cmd.ProbeId, cmd.Volume, cmd.Position);
                    Console.WriteLine("[monogame] audio: probe ambient start");
                    break;
                case Audio.ProbeSoundAction.AmbientUpdate:
                    snd.UpdateProbeAmbient(cmd.ProbeId, cmd.Volume, cmd.Position);
                    break;
                case Audio.ProbeSoundAction.AmbientStop:
                    snd.StopProbeAmbient(cmd.ProbeId);
                    Console.WriteLine("[monogame] audio: probe ambient stop");
                    break;
            }
        }
        // P1155 ear-proxy: bounded one-line report whenever the number of probe
        // ambients actually sounding changes (at most ProbeSoundPlanner.MaxAmbientVoices).
        int ambients = _probeSoundPlanner.ActiveAmbients.Count;
        if (ambients != _probeAmbientVoicesLogged)
        {
            _probeAmbientVoicesLogged = ambients;
            Console.WriteLine($"[monogame] audio: probe ambient voices {ambients}/{Audio.ProbeSoundPlanner.MaxAmbientVoices}");
        }
    }

    /// <summary>
    /// P237 — drive the warp ambient loop (native's <c>alephSound</c>) from the
    /// local ship's live world state each frame, mirroring the P232/P236
    /// pure-planner wiring. Under the Gate lock it gathers every warp in the
    /// LOCAL ship's sector that is within audible range (the same sector filter
    /// the draw loop uses — a warp in a neighbouring sector is a transit away and
    /// inaudible), pairs each with its listener distance, and hands that to the
    /// pure <see cref="Audio.WarpSoundPlanner"/>. Its commands are replayed
    /// against <see cref="Audio.SoundManager"/>: a warp that just came into range
    /// starts its looped <c>alephloop</c>; a warp still in range refreshes its
    /// volume to the current distance (the "increases as you get close" swell);
    /// a warp that left range (or the player left the sector) stops it. This is
    /// this port's distance-scaled approximation of native's per-warp
    /// <c>AmbientSoundSite</c> (<c>WinTrek/trekigc.cpp:1436-1437</c>), which
    /// starts <c>alephSound</c> (a <c>ThreeDSound(200, LoopingSound(...))</c> loop,
    /// sounddef.mdl:385) at each warp and lets the positional engine attenuate it.
    /// Console lines are the live audio-state surface (the same [monogame] audio
    /// convention as P213/P216/P232/P236), used for the P237 live proof.
    /// </summary>
    private void UpdateWarpSounds()
    {
        var world = _session.World;
        if (_sound is not { } snd) return;

        var inRange = new List<(short WarpId, float Distance)>();
        // P893 — per-warp world position for the native 3D emitter
        // (alephSound's ThreeDSound(200), sounddef.mdl:385).
        var warpPos = new Dictionary<short, SimVec>();
        lock (_session.Gate)
        {
            if (world.MyShipId is { } me
                && world.Ships.TryGetValue(me, out var own)
                && own.Latest is { } meUp)
            {
                var anchor = meUp.Position;
                short mySector = own.SectorId;
                // P893 — while 3D is on, admit loops out to the native −60 dB
                // audibility range, not the hand-tuned curve radius.
                float range = Audio.WarpAmbientSoundCurve.AudibleRadius;
                if (snd.Sound3DEnabled)
                    range = MathF.Max(range, Audio.Native3DMix.AudibleRange(Audio.Native3DRole.WarpAmbient));
                foreach (var (warpId, wp) in world.Warps)
                {
                    if (wp.ClusterId != mySector) continue;
                    var wpos = Vec(wp.Position);
                    float dist = (wpos - anchor).Length();
                    if (dist > range) continue;
                    inRange.Add((warpId, dist));
                    warpPos[warpId] = wpos;
                }
            }
        }

        if (_worldAmbientMuted) inRange.Clear();
        foreach (var cmd in AmbientCommands(_warpSoundPlanner.Plan(inRange), c => c.Action == Audio.WarpSoundAction.Stop))
        {
            switch (cmd.Action)
            {
                case Audio.WarpSoundAction.Start:
                    snd.StartWarpAmbient(cmd.WarpId, cmd.Volume, warpPos.GetValueOrDefault(cmd.WarpId));
                    Console.WriteLine($"[monogame] audio: warp ambient start (warp {cmd.WarpId}, vol {cmd.Volume:F3})");
                    break;
                case Audio.WarpSoundAction.Update:
                    snd.UpdateWarpAmbient(cmd.WarpId, cmd.Volume, warpPos.GetValueOrDefault(cmd.WarpId));
                    break;
                case Audio.WarpSoundAction.Stop:
                    snd.StopWarpAmbient(cmd.WarpId);
                    Console.WriteLine($"[monogame] audio: warp ambient stop (warp {cmd.WarpId})");
                    break;
            }
        }
    }

    /// <summary>P267 — drive the station exterior ambient loops (a looped
    /// <c>shipout</c> per station) from the live in-sector stations within
    /// audible range, mirroring the warp ambient wiring (P237) exactly: under
    /// the Gate lock it gathers every station in the local ship's sector with
    /// its listener distance, hands that to the pure
    /// <see cref="Audio.StationSoundPlanner"/>, and replays its
    /// Start/Update/Stop commands against <see cref="Audio.SoundManager"/>.
    /// Native attaches a per-object <c>AmbientSoundSite</c> to every station
    /// (<c>trekigc.cpp:1465-1468</c>), so this is a distance-based positional
    /// ambient — the real default is <c>shipout</c> (see
    /// <see cref="Audio.StationAmbientSoundCurve"/>). The console lines are the
    /// live audio-state surface.</summary>
    private void UpdateStationSounds()
    {
        var world = _session.World;
        if (_sound is not { } snd) return;

        var inRange = new List<(short StationId, float Distance)>();
        // P893 — per-station world position for the native 3D emitter
        // (ILStationExternalSound's ThreeDSound(200), sounddef.mdl:1156).
        var stationPos = new Dictionary<short, SimVec>();
        lock (_session.Gate)
        {
            if (world.MyShipId is { } me
                && world.Ships.TryGetValue(me, out var own)
                && own.Latest is { } meUp)
            {
                var anchor = meUp.Position;
                short mySector = own.SectorId;
                // P893 — while 3D is on, admit loops out to the native −60 dB
                // audibility range, not the hand-tuned curve radius.
                float range = Audio.StationAmbientSoundCurve.AudibleRadius;
                if (snd.Sound3DEnabled)
                    range = MathF.Max(range, Audio.Native3DMix.AudibleRange(Audio.Native3DRole.StationAmbient));
                foreach (var (stationId, st) in world.Stations)
                {
                    if (st.ClusterId != mySector) continue;
                    var spos = Vec(st.Position);
                    float dist = (spos - anchor).Length();
                    if (dist > range) continue;
                    inRange.Add((stationId, dist));
                    stationPos[stationId] = spos;
                }
            }
        }

        if (_worldAmbientMuted) inRange.Clear();
        foreach (var cmd in AmbientCommands(_stationSoundPlanner.Plan(inRange), c => c.Action == Audio.StationSoundAction.Stop))
        {
            switch (cmd.Action)
            {
                case Audio.StationSoundAction.Start:
                    snd.StartStationAmbient(cmd.StationId, cmd.Volume, stationPos.GetValueOrDefault(cmd.StationId));
                    Console.WriteLine($"[monogame] audio: station ambient start (station {cmd.StationId}, vol {cmd.Volume:F3})");
                    break;
                case Audio.StationSoundAction.Update:
                    snd.UpdateStationAmbient(cmd.StationId, cmd.Volume, stationPos.GetValueOrDefault(cmd.StationId));
                    break;
                case Audio.StationSoundAction.Stop:
                    snd.StopStationAmbient(cmd.StationId);
                    Console.WriteLine($"[monogame] audio: station ambient stop (station {cmd.StationId})");
                    break;
            }
        }
    }

    /// <summary>P787b — drain the per-asteroid ambient layer (SIM-0345): native
    /// attaches an <c>AmbientSoundSite</c> to every asteroid
    /// (trekigc.cpp:1432-1434) whose sound is the shared <c>asteroidSound</c>
    /// template — a pitch-0.35 <c>shipout</c> loop with a 200-unit positioned
    /// radius (sounddef.mdl; the <c>asteroid</c> DEFSOUND, sounds.h:140). The
    /// port replays the bundled <c>shipout</c> wave at pitch −0.35, one loop per
    /// rock in the listener's sector within
    /// <see cref="Audio.AsteroidAmbientSoundCurve.AudibleRadius"/>, volume by
    /// listener distance (native's authored radius — kept, unlike the station
    /// curve's near-field widening, because a 200-unit rumble is exactly the
    /// mining-distance cue native intended).</summary>
    private readonly List<(short AsteroidId, float Distance)> _asteroidSoundScratch = new();

    private void UpdateAsteroidSounds()
    {
        var world = _session.World;
        if (_sound is not { } snd) return;

        var inRange = _asteroidSoundScratch;
        inRange.Clear();
        // P893 — per-rock world position for the native 3D emitter.
        var asteroidPos = new Dictionary<short, SimVec>();
        lock (_session.Gate)
        {
            // A boarded gunner hears from the carrier (native source ship, as the
            // P803 audio listener).
            if (world.MyShipId is { } me
                && world.Ships.TryGetValue(me, out var own)
                && (own.ParentId >= 0 && world.Ships.TryGetValue(own.ParentId, out var carrier) ? carrier : own) is var source
                && source.Latest is { } meUp)
            {
                var anchor = meUp.Position;
                short mySector = source.SectorId;
                // P893 — while 3D is on, admit rock loops out to the native
                // −60 dB audibility range (asteroidSound's ThreeDSound(200),
                // sounddef.mdl:382); the voice budget then ranks by native gain.
                float range = Audio.AsteroidAmbientSoundCurve.AudibleRadius;
                if (snd.Sound3DEnabled)
                    range = MathF.Max(range, Audio.Native3DMix.AudibleRange(Audio.Native3DRole.AsteroidAmbient));
                foreach (var (asteroidId, rock) in world.Asteroids)
                {
                    if (rock.ClusterId != mySector) continue;
                    var pos = rock.Position;
                    var rpos = new SimVec(pos[0], pos[1], pos[2]);
                    float dist = (rpos - anchor).Length();
                    if (dist > range) continue;
                    inRange.Add((asteroidId, dist));
                    asteroidPos[asteroidId] = rpos;
                }
                // P893 — bound the started rock loops to the 64 nearest (see the
                // projectile gather note: OpenAL's 256-source pool must survive
                // a 200-rock field).
                if (inRange.Count > 64)
                {
                    inRange.Sort((a, b) => a.Distance.CompareTo(b.Distance));
                    inRange.RemoveRange(64, inRange.Count - 64);
                }
            }
        }

        if (_worldAmbientMuted) inRange.Clear();
        foreach (var cmd in AmbientCommands(_asteroidSoundPlanner.Plan(inRange), c => c.Action == Audio.StationSoundAction.Stop))
        {
            switch (cmd.Action)
            {
                case Audio.StationSoundAction.Start:
                    snd.StartAsteroidAmbient(cmd.StationId, cmd.Volume, asteroidPos.GetValueOrDefault(cmd.StationId));
                    Console.WriteLine($"[monogame] audio: asteroid ambient start (rock {cmd.StationId}, vol {cmd.Volume:F3})");
                    break;
                case Audio.StationSoundAction.Update:
                    snd.UpdateAsteroidAmbient(cmd.StationId, cmd.Volume, asteroidPos.GetValueOrDefault(cmd.StationId));
                    break;
                case Audio.StationSoundAction.Stop:
                    snd.StopAsteroidAmbient(cmd.StationId);
                    Console.WriteLine($"[monogame] audio: asteroid ambient stop (rock {cmd.StationId})");
                    break;
            }
        }
    }

    private readonly Audio.ConstructionSoundPlanner _constructionSoundPlanner = new();
    private readonly List<BuildingEffectEntity> _constructionScratch = new();
    private readonly List<Audio.ConstructionSource> _constructionSources = new();

    /// <summary>CS1 — the hum of the stations under construction in the sector the pilot hears, from the start of the building effect
    /// to its end or interruption, at the place of the effect: with the builder while it flies in, then at the rock.</summary>
    private void UpdateConstructionSounds()
    {
        if (_sound is not { } snd) return;
        _constructionScratch.Clear();
        _constructionSources.Clear();
        if (!_worldAmbientMuted)
            lock (_session.Gate)
            {
                var world = _session.World;
                // A boarded gunner hears from the carrier, as with the asteroids.
                if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own)
                    && (own.ParentId >= 0 && world.Ships.TryGetValue(own.ParentId, out var carrier) ? carrier : own) is var source
                    && source.Latest is { } pose)
                {
                    world.GatherBuildingEffects(source.SectorId, _constructionScratch);
                    float range = snd.Sound3DEnabled ? Audio.Native3DMix.AudibleRange(Audio.Native3DRole.Construction) : Audio.ConstructionSoundPlanner.AudibleRadius;
                    long now = ClientNowMilliseconds;
                    foreach (var effect in _constructionScratch)
                    {
                        var phase = effect.Phase(now);
                        float distance = (phase.Position - pose.Position).Length();
                        if (!phase.Expired && distance <= range) _constructionSources.Add(new(effect.AsteroidId, phase.Position, distance));
                    }
                }
            }
        if (_constructionSources.Count == 0 && _constructionSoundPlanner.Playing == 0) return;
        foreach (var cmd in _constructionSoundPlanner.Plan(_constructionSources))
            switch (cmd.Action)
            {
                case Audio.StationSoundAction.Start:
                    snd.StartConstruction(cmd.Id, cmd.Volume, cmd.At);
                    Console.WriteLine($"[monogame] audio: construction hum start (rock {cmd.Id}, vol {cmd.Volume:F3})");
                    break;
                case Audio.StationSoundAction.Update: snd.UpdateConstruction(cmd.Id, cmd.Volume, cmd.At); break;
                case Audio.StationSoundAction.Stop:
                    snd.StopConstruction(cmd.Id);
                    Console.WriteLine($"[monogame] audio: construction hum stop (rock {cmd.Id})");
                    break;
            }
    }

    /// <summary>P267 — drain the world's one-shot sound events (station
    /// destroyed/captured, development completion) into the audio manager,
    /// replaying each exactly once with a console line for the live proof.
    /// Driven by the real <c>STATION_DESTROYED(59)</c>/<c>STATION_CAPTURE(58)</c>/
    /// <c>DEV_COMPLETED(8)</c> wire events (see ClientWorld's Apply handlers).</summary>
    private void UpdateSoundEvents()
    {
        var world = _session.World;
        // P764 — a test-only UI-sink override must also be able to drain events
        // (the headless noTurrets pin), so the guard admits either source.
        // P764b — the guard no longer implies _sound is present: with only the
        // sink override set (a headless test) and a non-sink event queued, the
        // per-case `snd?.` calls are silent no-ops instead of throwing on the
        // null-forgiving local.
        if (_sound is null && _uiSoundOverride is null) return;
        var snd = _sound;
        var uiSounds = UiSounds;

        List<ClientSoundEvent> events;
        lock (_session.Gate)
            events = world.TakeSoundEvents();

        bool droneBeep = false;   // CS1
        foreach (var ev in events)
        {
            switch (ev.Kind)
            {
                case ClientSoundEventKind.LastEnemyBase:
                    if (!LocalSpectating && !SpectatorCameraActive) snd?.PlayVoice("vo_player_foundenemybase");
                    break;
                case ClientSoundEventKind.ChatVoiceOver:
                    if (ev.Voice is { } voice) snd?.PlayVoice(voice);
                    break;
                case ClientSoundEventKind.StationDestroyed:
                case ClientSoundEventKind.StationEnemyDestroyed:
                case ClientSoundEventKind.StationCaptured:
                case ClientSoundEventKind.StationEnemyCaptured:
                    snd?.PlayStationEvent(ev, _shopCatalog?.StationTypes);
                    Console.WriteLine($"[monogame] audio: {ev.Kind} (station {ev.Id}, type {ev.StationTypeId})");
                    break;
                case ClientSoundEventKind.DevCompleted:
                    snd?.PlayDevComplete();
                    Console.WriteLine($"[monogame] audio: development complete chime (dev {ev.Id})");
                    break;
                case ClientSoundEventKind.RipcordAborted:
                    // P414 — the local player's own ripcord countdown was
                    // cancelled; play the single "ripcord aborted" VO cue.
                    snd?.PlayRipcordAborted();
                    Console.WriteLine($"[monogame] audio: ripcord aborted (ship {ev.Id})");
                    break;
                case ClientSoundEventKind.SectorHighlighted:
                    snd?.PlayCommandMessage();
                    break;
                case ClientSoundEventKind.PlayerWaiting:
                    snd?.PlayVoice(Rendering.LobbyStatusLayout.PlayerWaitingWave);
                    break;
                case ClientSoundEventKind.TeleportArrived:
                    // P638 — our teleport dock request was accepted; native
                    // plays the personalJumpSound (appmsg.cpp:1901), mapped to
                    // the jumpin one-shot (native jumpSound, SoundManager.PlayJump).
                    snd?.PlayJump();
                    Console.WriteLine($"[monogame] audio: teleport arrived (station {ev.Id})");
                    break;
                case ClientSoundEventKind.BoardRefusedTurretsFull:
                    // P757 — the board request lost the turret race: native's
                    // noTurretsSound (teleportpane.cpp:285; sounds.h: vo_sal_noturrets).
                    // P764 — routed through the UI sink so the headless test can
                    // pin the call (the raw-stem voice is not on the sink otherwise).
                    uiSounds?.PlayVoice(NoTurretsWave);
                    Console.WriteLine($"[monogame] audio: board refused - no turrets open (ship {ev.Id})");
                    break;
                // ── P710 — wealth announcements (clintlib/appmsg.cpp) ──────
                case ClientSoundEventKind.PaydayReceived:
                    snd?.PlayPayday();
                    Console.WriteLine("[monogame] audio: payday");
                    break;
                case ClientSoundEventKind.PickupPowerup:
                    snd?.PlayPickupPowerup();
                    Console.WriteLine("[monogame] audio: powerup pickup");
                    break;
                case ClientSoundEventKind.PickupDevelopment:
                    snd?.PlayPickupDevelopment();
                    Console.WriteLine("[monogame] audio: development pickup");
                    break;
                case ClientSoundEventKind.PickupCash:
                    snd?.PlayPickupCash();
                    Console.WriteLine("[monogame] audio: cash pickup");
                    break;
                case ClientSoundEventKind.PickupPart:
                    // P735 — SIM-0268: part pickup (native pickUpPartSound,
                    // shipIGC.h:1307; wave hoover, sounddef.mdl:278).
                    snd?.PlayPickupPart();
                    Console.WriteLine("[monogame] audio: part pickup");
                    break;
                // ── P710 — incoming-message notification cues
                // (trekigc.cpp:4536-4560) ───────────────────────────────────
                case ClientSoundEventKind.ChatCommand:
                    snd?.PlayChatCommand();
                    break;
                case ClientSoundEventKind.ChatCommander:
                    snd?.PlayChatCommander();
                    break;
                case ClientSoundEventKind.ChatPersonal:
                    snd?.PlayChatPersonal();
                    break;
                case ClientSoundEventKind.ChatRegular:
                    snd?.PlayChatRegular();
                    break;
                case ClientSoundEventKind.ChatOffline:
                    snd?.PlayChatRegular(offline: true);
                    break;
                // ── P711 — ship low-status / combat feedback one-shots ──────
                case ClientSoundEventKind.HullLow:
                    snd?.PlayHullLow();
                    Console.WriteLine("[monogame] audio: hull low");
                    break;
                case ClientSoundEventKind.AmmoLow:
                    snd?.PlayAmmoLow();
                    Console.WriteLine("[monogame] audio: ammo low");
                    break;
                case ClientSoundEventKind.FuelLow:
                    snd?.PlayFuelLow();
                    Console.WriteLine("[monogame] audio: fuel low");
                    break;
                case ClientSoundEventKind.EnergyLow:
                    snd?.PlayEnergyLow();
                    Console.WriteLine("[monogame] audio: energy low");
                    break;
                case ClientSoundEventKind.NoAmmo:
                    snd?.PlayNoAmmo();
                    Console.WriteLine("[monogame] audio: no ammo attempt");
                    break;
                case ClientSoundEventKind.NoFuel:
                    snd?.PlayNoFuel();
                    Console.WriteLine("[monogame] audio: no fuel attempt");
                    break;
                case ClientSoundEventKind.RipcordDenied:
                    snd?.PlayNoRipcord();
                    Console.WriteLine("[monogame] audio: ripcord denied (ship {ev.Id})");
                    break;
                case ClientSoundEventKind.CommanderElected:
                    snd?.PlayMadeCommander();
                    Console.WriteLine("[monogame] audio: you became team leader");
                    break;
                case ClientSoundEventKind.InvestorReceived:
                    snd?.PlayMadeInvestor();
                    Console.WriteLine("[monogame] audio: first investor");
                    break;
                case ClientSoundEventKind.EnemyFlagStolen:
                    snd?.PlayStolenEnemyFlag();
                    Console.WriteLine("[monogame] audio: enemy flag stolen");
                    break;
                case ClientSoundEventKind.ArtifactFound:
                    snd?.PlayArtifactFound();
                    Console.WriteLine("[monogame] audio: artifact found");
                    break;
                case ClientSoundEventKind.OurFlagStolen:
                    snd?.PlayStolenFlag();
                    Console.WriteLine("[monogame] audio: our flag stolen");
                    break;
                case ClientSoundEventKind.SectorJump:
                    // P716 — the own ship crossed a warp; native's jumpSound
                    // (trekigc.cpp:3998,4415) is the same wavein as the teleport
                    // cue, so it rides SoundManager.PlayJump.
                    snd?.PlayJump();
                    Console.WriteLine($"[monogame] audio: sector jump (ship {ev.Id})");
                    break;
                case ClientSoundEventKind.MineDeployed:
                    // P717 — the own ship deployed a mine (native deployMineSound,
                    // clintlib.cpp:3253; wave dropmine, sounddef.mdl:368).
                    snd?.PlayMineDeploy();
                    break;
                case ClientSoundEventKind.DeployChaff:
                    // P755 — the own ship deployed chaff (native deployChaffSound,
                    // clintlib.cpp:3249; wave dropobject, sounddef.mdl:367).
                    snd?.PlayChaffDeploy();
                    Console.WriteLine($"[monogame] audio: chaff deploy (ship {ev.Id})");
                    break;
                case ClientSoundEventKind.ShieldsOffline:
                    // P717 — the own shield was knocked offline (native
                    // salShieldsOfflineSound, shieldIGC.cpp:186; vo_sal_shieldsoffline).
                    snd?.PlayShieldsOffline();
                    break;
                case ClientSoundEventKind.ShieldActivate:
                    // P741 — the own shield powered back up past 5% (native
                    // m_typeData->activateSound, shieldIGC.cpp:94; shieldup).
                    snd?.PlayShieldActivate();
                    Console.WriteLine("[monogame] audio: shield power up");
                    break;
                case ClientSoundEventKind.ShieldDeactivate:
                    // P741 — the own shield went down to overload damage (native
                    // m_typeData->deactivateSound, shieldIGC.cpp:185; noshld),
                    // alongside the shields-offline VO.
                    snd?.PlayShieldDeactivate();
                    Console.WriteLine("[monogame] audio: shield power down");
                    break;
                case ClientSoundEventKind.CloakEngaged:
                    // P735 — the own ship's cloak engaged (native
                    // salCloakEngageSound, shipIGC.cpp:1608; vo_sal_cloakengage,
                    // sounddef.mdl:807).
                    snd?.PlayCloakEngage();
                    Console.WriteLine($"[monogame] audio: cloak engage (ship {ev.Id})");
                    break;
                case ClientSoundEventKind.CloakDisengaged:   // CS1 — salCloakDisengageSound, Igc/shipIGC.cpp:1595-1615
                    snd?.PlayVoice("vo_sal_cloakdisengage");
                    Console.WriteLine($"[monogame] audio: cloak disengage (ship {ev.Id})");
                    break;
                case ClientSoundEventKind.MinerLost:   // CS1 — clintlib/appmsg.cpp:2857-2897
                case ClientSoundEventKind.CarrierLost:
                case ClientSoundEventKind.ConstructorLost:
                case ClientSoundEventKind.DroneLost:
                    if (ev.Kind == ClientSoundEventKind.DroneLost && droneBeep) break;   // several at once are one beep
                    droneBeep |= ev.Kind == ClientSoundEventKind.DroneLost;
                    snd?.PlayDroneLost(ev, _shopCatalog?.StationTypes);
                    Console.WriteLine($"[monogame] audio: {ev.Kind} (ship {ev.Id})");
                    break;
                // ── P719 — station/economy + loadout one-shots ─────────────
                case ClientSoundEventKind.Docked:
                    snd?.PlayDocked();
                    Console.WriteLine("[monogame] audio: docked");
                    break;
                case ClientSoundEventKind.WelcomeHome:
                    snd?.PlayWelcomeHome();
                    Console.WriteLine("[monogame] audio: welcome home");
                    break;
                case ClientSoundEventKind.Boarded:
                    snd?.PlayBoarded();
                    Console.WriteLine($"[monogame] audio: player boarded your ship (ship {ev.Id})");
                    break;
                // ── P736 — presence / side-change salutations ───────────────
                case ClientSoundEventKind.SalQuit:
                    // Native salQuitSound uses the MIA wave and the
                    // serialized MutexSal/gain/timeout template (sounddef.mdl:827).
                    if (ev.Voice is { } quitVoice) snd?.PlayVoice(quitVoice);
                    else snd?.PlaySalQuit();
                    Console.WriteLine($"[monogame] audio: teammate quit (ship {ev.Id})");
                    break;
                case ClientSoundEventKind.SalChangeSides:
                    snd?.PlaySalChangeSides();
                    Console.WriteLine($"[monogame] audio: teammate switching sides (ship {ev.Id})");
                    break;
                case ClientSoundEventKind.SalMia:
                    snd?.PlaySalMia();
                    Console.WriteLine($"[monogame] audio: teammate MIA (ship {ev.Id})");
                    break;
                case ClientSoundEventKind.SalEnemyLeaves:
                    snd?.PlaySalEnemyLeaves();
                    Console.WriteLine($"[monogame] audio: enemy leaves (ship {ev.Id})");
                    break;
                case ClientSoundEventKind.SalRecruitsArrived:
                    snd?.PlaySalRecruitsArrived();
                    Console.WriteLine($"[monogame] audio: recruit joined your team (ship {ev.Id})");
                    break;
                case ClientSoundEventKind.SalEnemyJoiners:
                    snd?.PlaySalEnemyJoiners();
                    Console.WriteLine($"[monogame] audio: enemy joined (ship {ev.Id})");
                    break;
                // ── P737 — own-ship reload / loadout feedback ───────────────
                case ClientSoundEventKind.SalReloadingAmmo:
                    snd?.PlaySalReloadingAmmo();
                    Console.WriteLine("[monogame] audio: reloading ammo");
                    break;
                case ClientSoundEventKind.SalReloadingFuel:
                    snd?.PlaySalReloadingFuel();
                    Console.WriteLine("[monogame] audio: reloading fuel");
                    break;
                case ClientSoundEventKind.SalReloadingMissiles:
                    snd?.PlaySalReloadingMissiles();
                    Console.WriteLine("[monogame] audio: reloading missiles");
                    break;
                case ClientSoundEventKind.SalReloadingChaff:
                    snd?.PlaySalReloadingChaff();
                    Console.WriteLine("[monogame] audio: reloading chaff");
                    break;
                case ClientSoundEventKind.SalReloadingDispenser:
                    snd?.PlaySalReloadingDispenser();
                    Console.WriteLine("[monogame] audio: reloading dispenser");
                    break;
                case ClientSoundEventKind.StartReload:
                    snd?.PlayStartReload();
                    Console.WriteLine("[monogame] audio: reload started");
                    break;
                // ── P787a — own-ship launcher depleted (reload failure) ────
                case ClientSoundEventKind.SalMissilesDepleted:
                    snd?.PlaySalMissilesDepleted();
                    Console.WriteLine("[monogame] audio: missiles depleted");
                    break;
                case ClientSoundEventKind.SalChaffDepleted:
                    snd?.PlaySalChaffDepleted();
                    Console.WriteLine("[monogame] audio: chaff depleted");
                    break;
                case ClientSoundEventKind.SalDispenserEmpty:
                    snd?.PlaySalDispenserEmpty();
                    Console.WriteLine("[monogame] audio: dispenser empty");
                    break;
                // ── P816 — pickup cannot fit (SIM-0267) ────────────────────
                case ClientSoundEventKind.CargoFull:
                    // Native salCargoFullSound (shipIGC.h:1302; wave
                    // vo_sal_cargofull, sounddef.mdl:810). The part-SWAP leg
                    // is the P719 in-flight refusal (WinTrek.cpp:9114) wired
                    // in Game1.FlightParts; this is the pickup leg.
                    snd?.PlayCargoFull();
                    Console.WriteLine("[monogame] audio: cargo full (part offer declined)");
                    break;
            }
        }
    }

    /// <summary>
    /// P711 — the per-frame driver for the ship status alarm EDGE detection
    /// (SIM-0361..0366, trekigc.cpp:1264-1275) and the two loop gates — the
    /// ripcord-active loop (SIM-0368, :1287) and the mining loop (SIM-0370,
    /// :1293). <see cref="ClientWorld.UpdateOwnStatusAlarms"/> runs the pure
    /// <see cref="ShipStatusAlarms.Classify"/> edge detector under the gate and
    /// records the one-shot events (drained by <see cref="UpdateSoundEvents"/>);
    /// the two loop gates are read here from <c>ClientWorld.RipcordActive</c> /
    /// <c>MiningAsteroidId</c> and replayed against SoundManager. Called once
    /// per frame with the audio pass. Must run under the gate lock when reading
    /// world state (same discipline as the other per-frame sound drivers).
    /// </summary>
    private void UpdateShipStatusAlarms()
    {
        var world = _session.World;
        if (_sound is not { } snd) return;

        bool ripcordActive;
        bool mining;
        lock (_session.Gate)
        {
            world.UpdateOwnStatusAlarms();
            ripcordActive = world.RipcordActive;
            mining = world.MiningAsteroidId != -1;
        }

        snd.UpdateRipcordLoop(ripcordActive);
        snd.UpdateMiningLoop(mining);
    }

    /// <summary>
    /// P463 — drain the world's projectile hit SOUND events (one per real
    /// <c>PROJECTILE_HULL_HIT(213)</c> broadcast; <see cref="HitSoundEntity"/>)
    /// into the audio manager, playing at most one cue per target per frame (the
    /// native <c>m_bPlayedHitSoundThisFrame</c> guard, applied by
    /// <see cref="Audio.HitSoundSelector.Select"/>), classified my/other ×
    /// shield/hull. "My" cues (target == local ship) are cockpit-range one-shots
    /// at full volume; "other" cues are positional and attenuate by listener
    /// distance (<see cref="Audio.HitSoundCurve"/>), the same treatment the other
    /// world sounds get. Filtered to the local ship's own sector like the other
    /// positional layers. Console lines are the live audio-state surface (the
    /// same [monogame] audio convention as P232/P236), used for the P463 live
    /// proof.
    /// </summary>
    private void UpdateHitSounds()
    {
        var world = _session.World;

        List<HitSoundEntity> events;
        short? myShipId;
        short? mySector;
        SimVec? anchor;
        short? ownSourceShipId = null;
        Allegiance.Core.Sim.Orientation? ownOrientation = null;
        lock (_session.Gate)
        {
            events = world.TakeHitSoundEvents();
            myShipId = world.MyShipId;
            mySector = null;
            anchor = null;
            if (myShipId is { } me && world.Ships.TryGetValue(me, out var own) && own.Latest is { } up)
            {
                mySector = own.SectorId;
                anchor = up.Position;
                // P871 — native's credited-damage feedback keys on
                // GetShip()->GetSourceShip() (WinTrek/trekigc.cpp:4295).
                ownSourceShipId = own.ParentId >= 0 ? own.ParentId : me;
                if (_poses.TryGetValue(me, out var pose)) ownOrientation = pose.Orientation;
            }
        }
        if (events.Count == 0) return;
        CaptureHudHitConfirmation(events, myShipId, mySector);
        // P871 / SIM-0179 — positive credited damage to the local source ship
        // rumbles with the native impact direction (WinTrek/trekigc.cpp:4296-4302).
        if (ownSourceShipId is { } source && ownOrientation is { } orientation)
            foreach (var hit in events)
                if (hit.TargetId == source && hit.SourceId >= 0)
                {
                    int direction = Audio.ForceFeedbackRules.ImpactDirectionFromNormal(orientation, hit.Normal);
                    ForceFeedbackCreditedDamage(hit.SourceId, hit.TargetId, source, 1f, direction);
                    Console.WriteLine($"[monogame] audio: force feedback bounce (credited damage from {hit.SourceId}, direction {direction})");
                }
        if (_sound is not { } snd) return;

        // Only hits in the local ship's own sector are audible (the same cluster
        // gate as the spark/explosion renderers). Without a local anchor there is
        // no listener, so positional "other" cues are skipped and "my" is moot.
        var inSector = mySector is { } sec
            ? events.Where(e => e.ClusterId == sec)
            : Enumerable.Empty<HitSoundEntity>();

        foreach (var (targetId, kind, pos) in Audio.HitSoundSelector.Select(inSector, myShipId))
        {
            float volume;
            if (kind is Audio.HitSoundKind.MyShield or Audio.HitSoundKind.MyHull)
            {
                volume = Audio.HitSoundCurve.MyVolume;          // cockpit-range, full
            }
            else
            {
                if (anchor is not { } a) continue;              // no listener → can't place it
                float dist = (pos - a).Length();
                volume = Audio.HitSoundCurve.OtherVolume(dist);
                if (volume <= 0f) continue;                     // out of audible range
            }
            snd.PlayHitSound(kind, volume, pos, onTarget: _autoTarget is { Kind: TargetKind.Ship } target && target.Id == targetId);
            Console.WriteLine($"[monogame] audio: hit sound {kind} (target {targetId}, vol {volume:F3})");
        }
    }

    /// <summary>OS2 — one noise and one shake for each bounce of the own ship.</summary>
    private readonly Allegiance.ClientCore.Flight.BounceFeedback _bounceFeedback = new();

    /// <summary>
    /// P463c — drain the world's COLLISION events (one per real
    /// <c>COLLISION_EVENT(216)</c> broadcast; <see cref="CollisionEntity"/>) into
    /// the audio pass: play the positional collision one-shot once <b>per
    /// party</b> (native <c>Igc/shipIGC.cpp:1193</c> and the sibling branch for
    /// the other party each call <c>PlaySoundEffect(collisionSound)</c>; a
    /// ship-ship collision therefore produces two sources at the shared impact
    /// point, selected by <see cref="Audio.CollisionFeedback.SelectSoundSources"/>),
    /// and — when the local ship IS one of the two parties — feed that party's
    /// jiggle intensity into P449b's <see cref="Rendering.FlightJiggle"/> via
    /// <see cref="Rendering.FlightJiggle.SetJiggle"/> (the "own ship only" rule:
    /// <see cref="Audio.CollisionFeedback.JiggleForOwnShip"/> returns 0 for a
    /// witnessed collision, so an observer's camera never shakes). Filtered to
    /// the local ship's own sector like the other positional layers. Console
    /// lines are the live audio-state surface (the same [monogame] convention as
    /// P463), used for the P463c live proof.
    /// </summary>
    private void UpdateCollisionSounds()
    {
        var world = _session.World;
        var snd = _sound;

        List<CollisionEntity> events;
        short? myShipId;
        short? mySector;
        SimVec? anchor;
        lock (_session.Gate)
        {
            events = world.TakeCollisionEvents();
            myShipId = world.MyShipId;
            mySector = null;
            anchor = null;
            if (myShipId is { } me && world.Ships.TryGetValue(me, out var own) && own.Latest is { } up)
            {
                mySector = own.SectorId;
                anchor = up.Position;
            }
        }
        // OS2 — the own ship's bounce off a station or rock is shown at the contact the client worked out; the
        // server's message for the same bounce is then left out. Only the server knows of ship against ship.
        if (myShipId is { } mineId)
            events.RemoveAll(c => c.Party1Id == mineId && c.Party2Id < 0 && !_bounceFeedback.FromServer(c.Position, _nowSeconds));
        while (_ownContacts is { } contacts && contacts.TryTakeBounce(out var bounce))
            if (myShipId is { } bounced && mySector is { } here && _bounceFeedback.Predicted(bounce.Position, _nowSeconds))
                // OS4 — heard where the ship is drawn: at the wall, not at the end of the push.
                events.Add(new CollisionEntity(bounced, -1, here, bounce.Jiggle, 0f, bounce.Position - _ownDrawnBehind));
        if (events.Count == 0) return;
        NoteScrapes(events);   // HH1

        foreach (var c in events)
        {
            // Own-ship-only jiggle feed (P449b). JiggleForOwnShip is 0 when the
            // local ship is not a party, so a witnessed collision never shakes.
            float jiggle = Audio.CollisionFeedback.JiggleForOwnShip(
                c.Party1Id, c.Party2Id, c.Jiggle1, c.Jiggle2, myShipId);
            if (jiggle > 0f)
            {
                _flightJiggle.SetJiggle(jiggle);
                // P871 / SIM-0179 — effectBounce for an own-ship collision
                // (Igc/shipIGC.cpp:835,1005,1190-1194).
                ForceFeedbackCollision(c.Party1Id == myShipId ? c.Party1Id : c.Party2Id, myShipId);
                Console.WriteLine($"[monogame] audio: collision jiggle {jiggle:F3} (own ship {myShipId})");
            }
        }

        // Positional collision sound, once per party in the local sector.
        // No local anchor -> no listener -> nothing to place.
        if (snd is not null && anchor is { } a)
        {
            foreach (var src in Audio.CollisionFeedback.SelectSoundSources(events, mySector))
            {
                float dist = (src.Position - a).Length();
                float volume = Audio.CollisionSoundCurve.Volume(dist);
                if (volume <= 0f) continue;
                snd.PlayCollisionSound(volume, src.Position);
                Console.WriteLine($"[monogame] audio: collision sound (party {src.PartyId}, vol {volume:F3})");
            }
        }
    }

    /// <summary>
    /// P574 — drain the world's WORLD-EXPLOSION SOUND events (one per real
    /// <c>EXPLOSION_EVENT(207)</c> broadcast; <see cref="ExplosionSoundEntity"/>)
    /// into the audio manager, giving every world explosion the native tiered
    /// positional sound native plays for every <c>AddExplosion</c> in the
    /// player's current cluster (<c>trekigc.cpp:86-101</c>): the tier
    /// (large/medium/small) comes from the blast <c>scale</c> via
    /// <see cref="Audio.ExplosionSoundTierMapper.ForScale"/> (so a mine pop,
    /// scale 1.5, is the small <c>ef120</c> cue and a ship death, scale =
    /// 2·radius, usually the medium <c>ef24</c>), attenuated by listener
    /// distance via <see cref="Audio.ExplosionSoundCurve"/> and filtered to the
    /// local ship's own sector (native's cluster gate). <b>Missile</b>
    /// detonations are skipped — they are already voiced by
    /// <c>MissileSoundPlanner</c> (which detects a missile vanishing from
    /// <c>world.Missiles</c>), so voicing the same ExplosionEvent here would
    /// double-play it. Console lines are the live audio-state surface (the same
    /// [monogame] convention as P236/P463).
    /// </summary>
    private void UpdateExplosionSounds()
    {
        var world = _session.World;
        if (_sound is not { } snd) return;
        snd.BlastCharacter = _visuals.Choice(VisualFlags.ExplosionSoundKey);

        List<ExplosionSoundEntity> events;
        short? mySector;
        SimVec? anchor;
        lock (_session.Gate)
        {
            events = world.TakeExplosionSoundEvents();
            mySector = null;
            anchor = null;
            if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own) && own.Latest is { } up)
            {
                mySector = own.SectorId;
                anchor = up.Position;
            }
            FindBombedAlephs(world, mySector);
        }
        if (anchor is { } ear) PlayAlephCharges(snd, ear);
        if (events.Count == 0) return;
        events.RemoveAll(blast => PlayedBigBlast(snd, blast, mySector, anchor));

        foreach (var (eType, tier, volume, position) in Audio.ExplosionSoundRouter.Resolve(events, mySector, anchor))
        {
            snd.PlayWorldExplosion(tier, volume, position, Audio.BlastSounds.Of(eType));
            Console.WriteLine($"[monogame] audio: world explosion (type {eType}, tier {tier}, vol {volume:F3})");
        }
    }
}
