using Allegiance.ClientCore.MonoGame.Assets;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.Core.Content;
using Allegiance.Core.Rendering;
using Allegiance.Core.Visual;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;
using XnaModel = Microsoft.Xna.Framework.Graphics.Model;
using NumericsVec2 = System.Numerics.Vector2;
using SimVec = Allegiance.Core.Collision.Vector3;

using Allegiance.ClientCore.MonoGame.Rendering.Jet;
namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// The rendering slice of <see cref="Game1"/> (P384 stage-4 split from <c>Game1.cs</c>).
/// Partial class — shares the <c>Game1</c> type, so private field/method access
/// across the split files is unaffected.
/// </summary>
public sealed partial class Game1
{
    /// <summary>P586 — one treasure queued for the native draw pass: its world
    /// position (camera-relative later), the treasure's unique ObjectId (the
    /// deterministic-spin seed) and its resolved native visual.</summary>
    private readonly record struct TreasureDrawItem(Vector3 Position, short Id, Rendering.TreasureVisual Visual);

    /// <summary>
    /// P979 — resolve this frame's radial-visibility state once, before the
    /// geometry gather. The flag applies to the flight cameras native's
    /// <c>SetZClip(5, 10000)</c> governs (cockpit, chase, every external mode,
    /// missile/turret/drone views); the command map, free-cam and spectator orbit
    /// cameras are port extensions with their own 80 km range and keep it. The
    /// benchmark and capture cameras own their framing, so the rule is off there
    /// too (the benchmark A/B stays comparable with the pre-P979 client).
    /// </summary>
    private void ResolveRadialView()
    {
        bool flightCamera = _cameraMode is not (CameraMode.Command or CameraMode.FreeCam or CameraMode.OrbitCam);
        _radialViewActive = _visuals.RadialVisibility
            && flightCamera
            && _benchmark is null && !_benchmarkApplied
            && _captureSpec is null;
        _radialViewRange = _visuals.ViewRange;
        _flightDepthFar = _radialViewActive
            ? Rendering.RadialVisibility.RadialFarPlane(_radialViewRange)
            : Rendering.LinearDepth.DefaultFar;
    }

    /// <summary>
    /// P979 — the per-object gate. With <c>visuals.radialVisibility</c> ON an
    /// object more than the view range from the camera eye (its nearest surface,
    /// counting <paramref name="radius"/>) is skipped; inside the range it draws
    /// wherever it sits on screen, so turning can neither reveal nor hide it.
    /// OFF returns false, leaving the GPU's native planar far clip to decide
    /// exactly as before.
    /// </summary>
    private bool OutsideRadialView(Vector3 position, Vector3 eye, float radius = 0f)
        => _radialViewActive
           && !Rendering.RadialVisibility.RadialDrawn(Vector3.Distance(position, eye), radius, _radialViewRange);

    /// <summary>P586 — log an unresolvable treasure (a part/development id the
    /// client's catalogue cannot resolve, or one whose native model is missing)
    /// exactly once per ObjectId, then fall back to the gold-gem placeholder —
    /// the task's "log once per unresolved case" (never a spammy per-frame log).</summary>
    private void LogUnresolvedTreasureOnce(FlightRenderSnapshot.Treasure te)
    {
        if (_treasureUnresolvedLogged.Add(te.TreasureId))
            Console.WriteLine($"[loot] treasure obj={te.TreasureId} code={te.Code} payload={te.PayloadId}: no resolvable native visual — falling back to the gold gem");
    }

    // P297 — the per-ship emission inputs that drive one frame of the continuous
    // damage-debris smoke stream (native AddDamageParticles): a damaged visible
    // ship's real position/velocity/orientation + its native vent count (from
    // its real hull fraction via Flight.DamageDebrisTracker).
    private readonly record struct DamageEmitter(
        Allegiance.Core.Collision.Vector3 Position,
        Allegiance.Core.Collision.Vector3 Velocity,
        Allegiance.Core.Sim.Orientation Orientation,
        int VentCount,
        float Radius);   // P338 — the damaged ship's real rendered radius (0.5×HullType.Length)

    /// <summary>Record or clear a ship's damage-debris emitter for this frame:
    /// vents (and thus streams) only while the ship's real hull fraction is at
    /// or below native's 0.9 threshold; a healthy ship contributes nothing.
    /// Called under the Gate lock in the pose-gather pass. P448b — the emitter is
    /// fed the ship's RENDER pose (dead-reckoned for remote ships) so debris never
    /// detaches from the drawn hull; <paramref name="velocity"/> stays the last-known
    /// wire velocity (fine for particle direction). <paramref name="hullFraction"/>
    /// stays the wire value — venting is driven by damage, not by the render pose.
    /// Returns the vent count.</summary>
    private int GatherDamageEmitter(short id, float hullFraction,
        Allegiance.Core.Collision.Vector3 position,
        Allegiance.Core.Collision.Vector3 velocity, Allegiance.Core.Sim.Orientation orientation, float radius)
    {
        int vents = Flight.DamageDebrisTracker.DamageFrameCount(hullFraction);
        if (vents > 0)
            _damageEmitters[id] = new DamageEmitter(position, velocity, orientation, vents, radius);
        else
            _damageEmitters.Remove(id);
        return vents;
    }

    /// <summary>DW1 — the wear step follows the smoke vents: same hull value, same gather.</summary>
    private void ObserveShipWear(short id, short hullId, int vents)
    {
        if (_visuals.IsOn(VisualFlags.ShipDamageWearKey)) _shipWear.Observe(id, vents, _nowSeconds, hullId);
    }

    private Rendering.HullWearLook ShipWear(short id, float opacity)
        => _visuals.IsOn(VisualFlags.ShipDamageWearKey) ? _shipWear.Look(id, _nowSeconds).Through(opacity) : default;

    private Rendering.HullWearLook StationWear(short id)
        => _visuals.IsOn(VisualFlags.StationDamageWearKey) ? _stationWear.Look(id, _nowSeconds) : default;

    /// <summary>P358 — the per-ship emission inputs that drive one frame of the
    /// ship engine-thrust trail (native AddThrustParticles, "rocket" case): a
    /// thrusting visible ship's real position/velocity/orientation + its real
    /// rendered radius (0.5 × HullType.Length).</summary>
    private readonly record struct EngineTrailEmitter(
        Allegiance.Core.Collision.Vector3 Position,
        Allegiance.Core.Collision.Vector3 Velocity,
        Allegiance.Core.Sim.Orientation Orientation,
        float Radius);

    /// <summary>P358 — update a ship's afterburner power ramp (native
    /// CafterburnerIGC::Update) from its real afterburner-button bit and, when
    /// <paramref name="visible"/> and the ramped power is still &gt; 0, record an
    /// engine-trail emitter for this frame. Runs under the Gate lock in the
    /// pose-gather pass for every visible ship (own ship only outside the cockpit,
    /// matching the P297 damage-debris local-ship camera gate). P448b — the emitter
    /// is fed the ship's RENDER pose (dead-reckoned for remote ships) so the trail
    /// never detaches from the drawn hull; <paramref name="thrusting"/> is the wire
    /// afterburner-bit and <paramref name="velocity"/> the last-known wire velocity.</summary>
    private void UpdateEngineTrail(short id, bool hasAfterburner, bool thrusting,
        Allegiance.Core.Collision.Vector3 position,
        Allegiance.Core.Collision.Vector3 velocity, Allegiance.Core.Sim.Orientation orientation,
        float radius, float dtSec, bool visible)
    {
        float power = NativeScene.ThrustPower(hasAfterburner, thrusting, _shipThrustPower.GetValueOrDefault(id), dtSec);
        _shipThrustPower[id] = power;
        if (visible && power > 0f)
            _engineTrailEmitters[id] = new EngineTrailEmitter(position, velocity, orientation, radius);
        else
            _engineTrailEmitters.Remove(id);
    }

    /// <summary>P365 — per-ship inputs that drive one frame of the engine-nozzle
    /// glow decal: the thrusting visible ship's real position/orientation, its
    /// real rendered radius (0.5 × HullType.Length), its displayed glow level
    /// (native's UpdateGlow input) and its side colour (read only by
    /// <c>visuals.engine.factionTint</c>).</summary>
    private readonly record struct EngineNozzleGlowEmitter(
        Allegiance.Core.Collision.Vector3 Position,
        Allegiance.Core.Sim.Orientation Orientation,
        float Radius,
        EngineGlowLevel Level,
        Vector3 SideColor);

    /// <summary>P365 — gather one visible ship's nozzle-glow emitter for this frame
    /// (native RenderGlow's per-ship scope: every thrusting ship the client
    /// renders, not just the local hull). Runs under the Gate lock in the
    /// pose-gather pass; the glow is recorded only when the value is above 0
    /// (native's <c>m_scaleGlow &gt; 0</c> render gate) and the hull is known.
    /// The local ship is gated to non-cockpit camera modes (its hull isn't drawn
    /// there), matching P358/P297. P448b — the emitter is fed the ship's RENDER
    /// pose (dead-reckoned for remote ships) so the glow never detaches; the glow
    /// VALUE stays wire-driven (<paramref name="stateM"/>/<paramref name="throttle"/>), through
    /// <see cref="EngineGlowRamp"/>, so a fade-out is recorded until it reaches 0.</summary>
    private void UpdateNozzleGlow(short id, short hullId, bool hasAfterburner, int stateM, float throttle,
        Allegiance.Core.Collision.Vector3 position, Allegiance.Core.Sim.Orientation orientation,
        float radius, bool visible, (float R, float G, float B) side)
    {
        if (!visible || radius <= 0f)
        {
            _nozzleGlowEmitters.Remove(id);
            _engineGlowRamp.Remove(id);
            return;
        }
        var level = _engineGlowRamp.Step(id, hullId, hasAfterburner, stateM, throttle, _visuals);
        if (level.Value > 0f)
            _nozzleGlowEmitters[id] = new EngineNozzleGlowEmitter(position, orientation, radius, level, new Vector3(side.R, side.G, side.B));
        else
            _nozzleGlowEmitters.Remove(id);
    }

    /// <summary>P363 — feed one visible ship's side-coloured motion-trail ribbon
    /// for this frame: its anchor (native <c>m_vecPosition</c> + the model's authored
    /// <c>"trail"</c> hardpoint, thinggeo.cpp:921-954), its ribbon right vector
    /// (<c>orientation.GetRight() · radius · 0.25</c> — the native half-width per side,
    /// thinggeo.cpp:1149-1183) and its real side colour (resolved from the roster via
    /// <paramref name="sideId"/>; falls back to the neutral gray if no roster is known
    /// yet). Runs under the Gate lock in the pose-gather pass for every visible ship —
    /// own ship only outside the cockpit (the hull isn't drawn there), matching the
    /// P358/P297 local-ship camera gate. P448b — the anchor is the ship's RENDER position
    /// (dead-reckoned for remote ships) and the right vector its RENDER orientation, so the
    /// ribbon never detaches from the drawn hull. P1154 — the native frames resolve the
    /// anchor, and <c>trail.perEngine</c> switches to one ribbon per distinct
    /// <c>"thrust"</c> frame.</summary>
    private void UpdateMotionTrail(short id, Allegiance.Core.Collision.Vector3 position,
        Allegiance.Core.Sim.Orientation orientation, float radius, short sideId, bool visible)
    {
        if (!visible) return;
        if (!_session.World.TryGetSideColor(sideId, out float r, out float g, out float b))
        {
            // No roster colour yet — neutral gray (native's absent-side gray).
            r = 0.5f; g = 0.5f; b = 0.5f;
        }
        if (LaunchViewRunning && id == _session.World.MyShipId) { float light = _launchView!.TrailLight; r *= light; g *= light; b *= light; }   // LV1
        var (frames, scale) = NativeShipFramesFor(id);
        NativeScene.AppendMotionTrail(_motionTrail, id, position, orientation, radius, frames, scale,
            _visuals.IsOn(VisualFlags.TrailPerEngineKey), r, g, b);
    }

    /// <summary>
    /// P449b — resolve whether the OWN ship has an afterburner mounted and is
    /// currently boosting, for the camera jiggle. Native gates the afterburner
    /// term on <c>GetMountedPart(ET_Afterburner, 0) != NULL</c> and reads its
    /// <c>GetPower()</c>; the port's analogue of \"mounted\" is the own ship's
    /// granted loadout (<c>BUY_LOADOUT_ACK</c>) containing an Afterburner part,
    /// and \"boosting\" is the <c>AfterburnerButton</c> StateM bit on the own
    /// ship's latest update (the pose source the camera uses). Returns false
    /// when the own ship isn't known yet (nothing to jiggle off).
    /// </summary>
    private bool TryOwnAfterburnerForJiggle(out bool mounted, out bool active)
    {
        mounted = false;
        active = false;
        var world = _session.World;
        lock (_session.Gate)
        {
            if (RenderShipId(world) is not { } me) return false;
            if (!world.Ships.TryGetValue(me, out var mine)) return false;
            if (mine.Latest is not { } up) return false;
            active = (ShipEffectRules.EngineState(up.StateM, OwnBoosterPower(up)) & Allegiance.Core.Sim.ShipControlState.AfterburnerButton) != 0;
            mounted = OwnShipLoadoutHasAfterburner(mine);
            return true;
        }
    }

    /// <summary>
    /// P449b — whether the own ship's granted loadout contains an Afterburner
    /// part, per the shop catalogue (mirrors the predictor's afterburner scan,
    /// <see cref="Game1.Prediction"/>'s <c>TryResolveOwnPredictionHull</c>).
    /// Absent catalogue / empty loadout / hull-only → false (native's
    /// <c>GetMountedPart(ET_Afterburner,0) == NULL</c>).
    /// </summary>
    private bool OwnShipLoadoutHasAfterburner(Allegiance.ClientCore.State.ShipEntity mine)
    {
        var cat = _shopCatalog;
        if ((ShipRoleBits(mine.HullId) & DataHullTypeIGC.HabmLifepod) != 0) return false;
        if (cat is null || mine.Loadout is not { Count: > 0 } lo) return false;
        foreach (var p in lo)
        {
            foreach (var pt in cat.Parts)
            {
                if (pt.PartId != p.PartId) continue;
                if (pt.Type is Allegiance.Core.DataPartTypeIGC.Afterburner) return true;
                break;
            }
        }
        return false;
    }

    protected override void Draw(GameTime gameTime)
    {
        if (DrawFlightContent()) { base.Draw(gameTime); return; }
        if (_state != ClientState.Flying || _dockedActive) ResetEjectBlasts();
        if (!VrRepeatPass) _effectLights?.Clear();   // UL1 — the flight view gathers its own; the hangar has none
        unchecked { _hudFrame++; }   // P786B — frame stamp for the side-scanner cache
        BeginVrFrame(gameTime);   // VR — waits for the headset's frame (Game1.Vr.cs)
        ShowHudInk();   // CH1
        ForgetNativePanes();
        (_belowBar, _pageTop) = (false, 0);
        if (_benchReplay is { } replay)
            gameTime = new(TimeSpan.FromSeconds(replay.Frame / 60d), TimeSpan.FromSeconds(1d / 60));
        else if (Rewatching) gameTime = new(TimeSpan.FromSeconds(_rewatchMicroseconds / 1e6), _rewatchFrameTime);
        _gpuTimer?.Poll(_receiveGpu!);
        _frameTelemetry?.BeginDraw();
        _scaledThisFrame = false;
        // P306 — headless capture: once Flying, after a short settle grace (so
        // the client has received teammate exports/positions for every bot and
        // the overview camera framing is stable), redirect the WHOLE frame into
        // the offscreen target and save a real PNG sequence (the save happens
        // at the end of this method). capThis is deliberately a local so the
        // save block at the bottom can test it.
        bool captureArmed = _captureSpec is not null && _state == ClientState.Flying;
        if (captureArmed && !_capFlyMarked)
        {
            _capFlyMarked = true;
            _capFlyWallMs = ClientNowMilliseconds;
        }
        bool capThis = captureArmed && ClientNowMilliseconds - _capFlyWallMs >= CapSettleGraceMs;
        if (capThis)
        {
            if (!_capStarted)
            {
                _capStarted = true;
                _capActive = true;
                _capClock.Restart();
                _capLastWrite = -1e9;
                Console.WriteLine($"[capture] begin capture: dir={_capDir} duration={_captureSpec!.DurationSeconds:0.##}s maxFps={_captureSpec.MaxFps}");
            }
            // Auto-dismiss the mission-briefing popup so it doesn't obscure the fleet.
            if (IsBriefingVisible(out _)) DismissBriefing();
            GraphicsDevice.SetRenderTarget(_capTarget!);
        }
        GraphicsDevice.Clear(Color.Black);

        // P579 — real-window frame-time stats (avg ms + 1%-low) when
        // ALLEGIANCE_VOL_PERF is set; inert otherwise.
        MaybeLogFrameStats(gameTime.ElapsedGameTime.TotalMilliseconds);

        // P565 — the offline hull inspector renders its own self-contained frame
        // (camera, hull, VFX, HUD, screenshot) and never touches the flight scene.
        if (_state == ClientState.Inspecting)
        {
            DrawInspector(gameTime);
            return;
        }

        // P757 — the splash screen: title + loading, until the timeout/keypress
        // advances to the intro (native splashscreen.cpp). Flushes any queued
        // autoshot like the main path's Draw end (the early return would
        // otherwise defer it past the splash's one visible frame).
        if (_state == ClientState.Splash)
        {
            DrawSplash();
            FlushScheduledAutoshot();
            return;
        }

        if (DrawReconnect())   // MA-018
        {
            FlushFrameCaptures();
            base.Draw(gameTime);
            return;
        }

        _drawRadarContacts.Clear();
        _drawShipTags.Clear();
        _lockBracket = null;   // P230 — recomputed only when a lock target projects into view this frame
        _leadIndicator = null; // P266 — recomputed only when a lead point projects into view this frame
        _targetSelectionBracket = null; // P345 — recomputed only when a T-selected target projects into view this frame
        _velocityMarker = null; // HUD-8 — recomputed each frame from the own velocity direction
        _flightReference = null; // P1036 — recomputed each frame; stale poses never survive a skipped frame
        _chaseAim = null;       // HUD-8 — recomputed only in chase/missile without a target
        _orderArrows = null;    // HUD-8 — recomputed from accepted/current order targets
        _lastBaseHud = [];
        _targetBearingScreenDir = null; // P359 — recomputed whenever a T-selected target is resolvable this frame

        bool renderScene = (_state is ClientState.Flying or ClientState.ReadyCheck) && CaptureRenderSnapshot(gameTime);
        UpdateFactionArt();   // FA1
        PrepareNextPlanet();
        StepPageSky();   // BR1
        StepNewSky();
        TellNewLook();
        try { DrawPreparedFrame(gameTime, renderScene, capThis); }
        catch (Exception ex) when (VrFrameBroken())
        {
            LeaveVrFrame(ex, capThis ? _capTarget : null);
            DrawPreparedFrame(gameTime, renderScene, capThis);
        }
        if (_stationNotices.Count > 0)
        {
            // Persist local diagnostics only to the view that produced them.
            // HUD projection already included these in the captured chat window.
            lock (_session.Gate)
                if (ReadRenderView(_session.World) == _frame.Identity)
                    foreach (string message in _stationNotices) _session.World.PostSystemLine(message);
            _stationNotices.Clear();
        }
    }

    private void DrawPreparedFrame(GameTime gameTime, bool renderScene, bool capThis)
    {
        DrawMenuPicture();   // GM2
        LayOutSkirmishBar();   // CH1
        _aiLinesDrawn = false;
        if (_state != ClientState.Flying) BeginPagesBelowBar();
        if (_state == ClientState.Lobby)
        {
            DrawLobby();
        }
        else if (_state == ClientState.Intro)
        {
            // The native Escape popup is reachable from intro (WinTrek.cpp:9304-9320).
            // Present one menu at a time; closing it reveals the retained intro view.
            if (!_mainMenuVisible) DrawIntro();
        }
        else if (_state == ClientState.Connecting)
        {
            DrawConnecting();
        }
        else if (_state == ClientState.ConnectFailed)
        {
            DrawConnectFailed();
        }
        else if (_state == ClientState.SideSelect)
        {
            DrawSideSelect();
        }
        else if (_state == ClientState.ReadyCheck)
        {
            // The server may send everybody to the ready list before the replay begins.
            if (!ResultWaitsForFinalShot || !HoldEndPicture()) DrawReadyCheck();
        }
        else if (_state == ClientState.Disconnected)
        {
            DrawConnectionLost();   // P320 — clear on-screen session-loss indication
        }
        else // Flying
        {
            // HUD-21b — the preview is null until this frame actually renders an
            // eligible target. Without this, a frame that fails TrySceneReference
            // or the sector-generation gate composited the LAST target's RT again
            // (a stale model in the pane).
            _hudTargetModelPreview = null;
            if (renderScene && TrySceneReference(out short me, out var myPose))
            {
                PrepareCockpitDisplay();   // MA028 — it changes the render target, so before the scene
                var myPos = PoseConverter.ToXna(myPose.Position);
                var (view, proj, cameraEye) = _frameCamera;
                _sectorLighting = NativeScene.Light(_frame.Sky);
                _sound?.SetListenerCamera(cameraEye, view);
                var vfxNear = EyeInOwnShip ? ParticleNearFade.Flight
                                                                : ParticleNearFade.Chase;
                var vfxFar = ParticleFarFade.Flight;
                var vfxOccluder = EyeInOwnShip
                    ? default
                    : ChaseOccluder.Create(myPos, _myRenderRadius > 0f ? _myRenderRadius : 1f, cameraEye, view, proj);

                GraphicsDevice.BlendState = BlendState.Opaque;
                GraphicsDevice.DepthStencilState = DepthStencilState.Default;
                GraphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;

                // VR — the 3-D scene below runs once flat, or once per eye into the eye's
                // image (Game1.Vr.cs). The loop body keeps its indentation so upstream
                // changes to the scene still merge cleanly.
                var vrCentre = (view, proj, cameraEye);
                RenderTarget2D? endPicture = capThis ? null : EndPictureTarget(), flat = capThis ? _capTarget : endPicture;   // FS1
                for (int vrPass = 0; vrPass < VrScenePassCount; vrPass++)
                {
                BeginVrScenePass(vrPass, vrCentre, ref view, ref proj, ref cameraEye);
                // P547 — bloom redirect: when bloom is on the WHOLE 3D scene
                // (opaque geometry + particles) renders into the scene target,
                // so the HUD/SpriteBatch UI (drawn after the composite below)
                // never blooms. Soft particles are active only in Enhanced with
                // the depth shader + target ready.
                var outputViewport = GraphicsDevice.Viewport;
                if (!VrRepeatPass) PrepareSun();   // SU1 — before the targets are sized: it may ask for a finer one
                if (!VrRepeatPass) PrepareHullLight();   // SK2
                bool fsr = !VrEyePass && PrepareUpscaling(outputViewport.Width, outputViewport.Height);
                // P984 — the HDR scene path is active only when the flag is on AND
                // the float target + output transform really exist (VfxPostProcessor
                // falls back to the native 8-bit path otherwise).
                // SK1 — the procedural sky takes the same path for its finer steps, without the HDR look.
                bool hdr = !VrEyePass && FloatScene;
                // P989 — resolve the grade (curve/exposure/saturation + the bloom
                // threshold/contribution) BEFORE the passes below read it.
                SyncHdrGrade();
                bool bloom = !VrEyePass && _bloomEnabled && _post is { BloomReady: true };
                bool sceneTarget = fsr || bloom || hdr;
                var sceneRt = fsr ? _fsr!.Scene : _post?.SceneRT;
                // P1057: MSAA follows the actual 3-D size/format (including FSR's
                // low-resolution HDR scene). Off returns null without touching
                // any of the legacy render targets or bindings.
                System.Diagnostics.Debug.Assert(_sceneAntialiasing is not null);   // VR — the line below skips it in an eye pass
                var antialiasScene = VrEyePass ? null : _sceneAntialiasing!.Prepare(
                    sceneTarget ? sceneRt!.Width : outputViewport.Width,
                    sceneTarget ? sceneRt!.Height : outputViewport.Height,
                    sceneTarget ? sceneRt!.Format : SurfaceFormat.Color, _upscaling.Antialiasing);
                if (antialiasScene is not null) { sceneRt = antialiasScene; sceneTarget = true; }
                bool soft = !VrEyePass && _softEnabled && _post is { SoftReady: true };
                // The ordered pass list is data (HdrOutput.Plan) so the required
                // order — bloom, then FSR, then the one output transform, then the
                // HUD — is pinned by tests instead of comments.
                var passPlan = HdrOutput.Plan(hdr, bloom, fsr);
                bool outputTransform = HdrOutput.IndexOf(passPlan, ScenePass.OutputTransform) >= 0;

                // P559 — gather the opaque scene geometry ONCE (ships, asteroids,
                // stations — the same per-object world transforms, spins advanced
                // exactly once) so the linear-depth pass and the color pass below
                // share identical geometry. Depth-gather lists are reset here so
                // each frame re-collects exactly its own geometry.
                // Gather real visible-sector events before opaque hulls are lit.
                // Low does no world scan, allocations or additional GPU work.
                if (!VrRepeatPass && _effectLights.Detail != EffectsDetail.Low)
                {
                    _effectLights.Clear();
                    _effectLights.Film = _visuals.Choice(Rendering.VisualFlags.ExplosionLightKey) == 1;
                    long lightNow = ClientNowMilliseconds;
                    short flashSector = _frame.Identity.Sector!.Value;
                    foreach (var blast in _sceneExplosions) _effectLights.Explosion(blast, flashSector, lightNow, cameraEye);
                    if (_baseEnd is { } breaking) foreach (var blast in breaking.Blasts) _effectLights.Explosion(blast, flashSector, lightNow, cameraEye);
                    foreach (var hit in _lightImpacts) _effectLights.Impact(hit, flashSector, lightNow, cameraEye);
                }
                PrepareSceneGeometry(me, cameraEye);
                // P862b — one flare-occlusion frame stamp per rendered frame (the
                // probe answers from the previous frame's depth and queues this
                // frame's samples for the next readback).
                if (!VrRepeatPass) _flareOcclusion.BeginFrame();
                // HUD-21 — render the selected target's 3-D model preview into
                // its own render target HERE, before the colour target is bound,
                // so the RT excursion is lossless (nothing has been drawn to the
                // colour target yet; the frame cleared it at :317). The preview
                // renderer RESTORES this exact colour target itself, so the
                // caller keeps exactly one rebind (HUD-21b — HUD-21 rebound here
                // a second time). Feed the RT to the HUD this frame when a model
                // rendered, else null.
                RenderTarget2D? colourTarget = sceneTarget ? sceneRt : VrSceneDestination(flat);
                if (!VrRepeatPass) _hudTargetModelPreview = RenderTargetModelPreview(cameraEye, view, colourTarget)
                    ? _targetModelPreviewRenderer.Target : null;
                // AL1 — both may leave another render target bound. Before the sun test: their pictures of the sky show an uncovered sun.
                if (!VrRepeatPass && (UpdateAlephSky() | DrawAlephGlimpsesInScene(view, proj, cameraEye, prepareOnly: true)))
                    GraphicsDevice.SetRenderTarget(colourTarget);
                _hdMaterials.Rim = _sunRim;   // SU1 — the scene only: no edge in the target pane or the hangar
                if (!VrRepeatPass && TestSun()) GraphicsDevice.SetRenderTarget(colourTarget);   // nothing is drawn there yet
                GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Black, 1f, 0);
                GraphicsDevice.BlendState = BlendState.Opaque;
                GraphicsDevice.DepthStencilState = DepthStencilState.Default;
                if (!VrRepeatPass) _gpuTimer?.Start(_frameTelemetry!.FrameId, post: false);

                // P559 — run the linear-depth pass BEFORE the opaque color pass.
                // P547 placed it mid-frame (after the treasure draw), switching
                // the active render target away from the color target and back;
                // with MonoGame's backbuffer RenderTargetUsage.DiscardContents the
                // opaque scene drawn before the switch (ships/asteroids/stations)
                // was wiped — only particles/lights/HUD (drawn after) survived,
                // i.e. the reported invisibility. Rendering depth first means the
                // color target is set exactly once and never switched away from,
                // preserving the opaque scene in every path (backbuffer, the
                // SceneRT bloom target, and the capture target). The color target
                // is restored after, so the smoke/fire below samples the depth
                // target. Falls back to near-fade-only (never render nothing)
                // when soft particles are inactive/unavailable.
                if (soft)
                {
                    // VX1 — the raymarched volumes are occluded by this target alone, so
                    // on their tier it must hold real view depth.
                    bool trueDepth = ShownEffects == EffectsQuality.Volumetric;
                    _softContext = _post!.Context(Rendering.LinearDepth.DefaultNear, _flightDepthFar) with { TrueDepth = trueDepth };
                    // P862b — the flare occlusion probe tests LAST frame's linear
                    // depth HERE, before this frame's pass re-renders that target:
                    // the same exact test P585 did, one frame late. FO1 — the
                    // default arm only submits and polls GPU queries, and may leave
                    // another render target bound (the depth pass binds its own next).
                    _flareOcclusion.SampleDeferred();
                    _flareOcclusion.Report(_nowSeconds, _post.DepthRT!.Width, _post.DepthRT!.Height);
                    // P582 — the depth render target must NOT still be bound as a
                    // texture here: a feedback loop (renderer that sampled it last
                    // frame forgetting to unbind) breaks this pass and hides the
                    // opaque world (asteroids/stations vanish).
                    Rendering.DepthTextureBinding.AssertDepthNotBoundAsTexture(GraphicsDevice, _post.DepthRT, "color depth pass");
                    GraphicsDevice.SetRenderTarget(_post!.DepthRT);
                    GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer,
                        Rendering.VfxPostProcessor.DepthClearFar, 1f, 0);
                    DrawSceneDepth(view, proj, cameraEye, Rendering.LinearDepth.DefaultNear, _flightDepthFar, trueDepth);
                    GraphicsDevice.SetRenderTarget(sceneTarget ? sceneRt : VrSceneDestination(flat));
                    GraphicsDevice.BlendState = BlendState.Opaque;
                    GraphicsDevice.DepthStencilState = DepthStencilState.Default;
                }
                else
                {
                    _softContext = null;
                }

                if (sceneTarget)
                {
                    GraphicsDevice.SetRenderTarget(sceneRt);
                    GraphicsDevice.Clear(Color.Black);
                }
                _sceneAntialiasing.LogBoundSamples();

                DrawSkyP576(view, proj, cameraEye);
                DrawBentSkies(cameraEye, view, proj);   // AL1

                // P449a — ambient space dust (native DebrisGeo). Step the field
                // with the ACTIVE camera's eye + orientation basis + focal length
                // (proj.M22 = cot(vFOV/2)) so it follows whatever pose the camera
                // uses — including the P447b predicted render pose — in every flight
                // camera mode. Grains are placed ahead of the eye in a forward cone
                // and never move; the field is drawn as additive soft dots behind the
                // ships, over the starfield (native renders it among the geos). A
                // >100 m camera jump (warp/teleport/sector change) clears it (the
                // native rule), so the field never smears across a transit.
                NativeScene.GatherDust(_visuals, _subtleDust, _debrisGeo, _spaceVisualFrame,
                    cameraEye, view, proj, _gameSeconds, _drawDustViews, advance: !VrRepeatPass);
                TintDust();
                _debrisRenderer.Draw(_drawDustViews, cameraEye, view, proj);

                // P628 — per-frame LOD bookkeeping reset (counts + far sprite list).
                _lodFullCount = 0;
                _lodFarCount = 0;
                _lodDrawCalls = 0;
                _drawFarSprites.Clear();

                foreach (var (id, pose) in _poses)
                {
                    // In cockpit mode the local hull is not drawn — you are inside
                    // it; every OTHER known ship still renders normally.
                    if (InsideHull(id, me)) { _ejectBlasts.ObserveAxes(id, pose.Orientation); continue; }   // BB2

                    if (!_frame.DrawShips.Contains(id)) continue;
                    var xnaPos = PoseConverter.ToXna(pose.Position);
                    if (OutsideBenchmarkView(xnaPos, cameraEye)) continue;
                    // P979 — radial visibility: by true camera distance, not the
                    // planar far clip (OFF = no-op, native's clip applies).
                    if (OutsideRadialView(xnaPos, cameraEye,
                            _shipRadiusById.TryGetValue(id, out var gateRadius) ? gateRadius : 0f)) continue;
                    // Snapshot only hulls admitted to this actual draw pass;
                    // never infer a blast for stale, hidden or out-of-sector ships.
                    if (_frame.Ships.TryGetValue(id, out var drawn))
                        _ejectBlasts.ObserveShip(id, pose.Position, drawn.Latest.Velocity,
                            _hullById.TryGetValue(drawn.HullId, out var drawnHull) ? drawnHull : null, pose.Orientation);
                    var eyeRel = xnaPos - cameraEye;                     // P612b camera-relative
                    var worldMat = PoseConverter.ToXnaWorldRelative(xnaPos, pose.Orientation, cameraEye);
                    // P270 — alpha-blend cloaked ships (subtle shimmer over
                    // elapsed wall-clock); fully solid otherwise. The server
                    // already withheld undetectable enemies, so anything here is
                    // legitimately visible to this client's side.
                    float shipOpacity = NativeScene.Opacity(_cloakedShips.Contains(id), gameTime.TotalGameTime.TotalSeconds) * (id == me ? OwnHullOpacity : 1f);

                    // P628 — level-of-detail selection. The projected on-screen
                    // pixel radius (native GetImageRadius, context.cpp:1858-1871)
                    // drives both the far-tier crossfade and native LODGeo level.
                    float viewH = GraphicsDevice.Viewport.Height;
                    float worldRadius = _shipRadiusById.TryGetValue(id, out var wr) && wr > 0f ? wr : 1f;
                    float px = Rendering.ShipLod.ProjectedPixelRadius(eyeRel, worldRadius, view, proj, viewH);
                    // P759 — apply the LOD slider bias before tier/LODGeo selection
                    // (native SetLOD(screenRadius * lodBias), thinggeo.cpp:1624).
                    _shipLodProfile.LodBias = _lodControl.Bias;
                    px = Rendering.ShipLod.ApplyLodBias(px, _shipLodProfile);
                    // visuals ships.fullDetail: no far sprite, no simpler native mesh.
                    bool fullDetail = _visuals.ShipFullDetail;
                    // A ship with its own mesh is drawn with it at every distance, in its simplest form far away, as native does
                    // (thinggeo.cpp:1618-1624). The soft dot is left to ships without one.
                    bool ownMesh = ShipsNativeFor(id) && _nativeShipRefById.TryGetValue(id, out var meshRef) && meshRef is not null
                        && _nativeShipRenderer.MeshFor(meshRef.ModelStem!, meshRef.Look) is not null;
                    float farAmt = fullDetail || ownMesh ? 0f : Rendering.ShipLod.FarAmount(px, _shipLodProfile);
                    bool wasFar = _shipLodFar.TryGetValue(id, out var wf) && wf;
                    bool isFar = !fullDetail && !ownMesh && Rendering.ShipLod.NextFarState(px, wasFar, _shipLodProfile);
                    _shipLodFar[id] = isFar;
                    if (isFar) _lodFarCount++; else _lodFullCount++;

                    // P628 — draw the FULL model component whenever the far tier
                    // hasn't fully taken over (crossfade: model fades out as the
                    // sprite fades in → no popping). Within the full tier the
                    // native LODGeo level is chosen by projected pixel radius.
                    if (farAmt < 1f)
                    {
                        float modelOp = shipOpacity * Rendering.ShipLod.ModelAlpha(farAmt, _shipLodProfile);
                        var shipModel = _shipModelById.TryGetValue(id, out var m) ? m : null;
                        // P566 — NATIVE ship path (default): draw the original .mdl
                        // mesh + native texture at native scale/orientation under
                        // pure native sector lighting. When the hull's native art
                        // failed to decode (ref null / geometry null) it falls
                        // through to the Meshy content path below.
                        if (ShipsNativeFor(id)
                            && _nativeShipRefById.TryGetValue(id, out var nref) && nref is not null
                            && _nativeShipRenderer.MeshFor(nref.ModelStem!, nref.Look) is { } ngeo0)
                        {
                            var ntex0 = nref.TextureStem is not null ? _nativeShipRenderer.TextureFor(nref.TextureStem, nref.Look) : null;
                            // P628 native LOD: select the LODGeo level by projected
                            // pixel radius (geometry.cpp LODGeoImpl::Render), only
                            // when fully in the near tier (during the crossfade the
                            // base mesh is kept so the fade-out is seamless).
                            var drawGeo = ngeo0;
                            if (!fullDetail && farAmt <= 0f && _nativeShipRenderer.LodLevelCount(nref.ModelStem!, nref.Look) > 0)
                            {
                                int lev = Rendering.ShipLod.NativeLodLevelFor(px, _nativeShipRenderer.LodPixelRadii(nref.ModelStem!, nref.Look));
                                if (lev > 0)
                                    drawGeo = _nativeShipRenderer.LodLevel(nref.ModelStem!, lev - 1, nref.Look) ?? ngeo0;
                            }
                            _nativeShipRenderer.Draw(drawGeo, ntex0, worldMat, view, proj, modelOp, nref.NativeScale, _hullLighting, nref.ModelStem, nref.TextureStem,
                                wear: ShipWear(id, modelOp), wanted: nref.Look);
                            _lodDrawCalls++;
                        }
                        else
                        {
                            // P333 — PURE VISUAL scale: normalize this ship's model to
                            // its real hull size (1.0 when unknown). Affects rendering
                            // only; the server's collision radius is untouched.
                            float scale = _shipScaleById.TryGetValue(id, out var s) && s > 0f ? s : 1f;
                            // P337 — the real texture bound to this ship's model (paired
                            // by the same resolved asset); fallback texture when the ship
                            // fell back to the fallback model (resolved asset null).
                            var shipTex = _shipTextureById.TryGetValue(id, out var t) && t is not null
                                ? t : _fallbackTexture;
                            // P607 — never pass null to ShipRenderer.Draw: when a
                            // ship has no native art (failed resolution) and no
                            // Meshy pack fallback (both shipModel and _fallbackModel
                            // null — the P607 live crash), draw the guaranteed
                            // procedural stand-in so the ship stays visible and
                            // targetable, and log it once by ship id.
                            var drawModel = shipModel ?? _fallbackModel;
                            if (drawModel is null)
                            {
                                drawModel = _shipStandInModel;
                                if (_standInLoggedShips.Add(id))
                                    Console.WriteLine($"[client] P607 unresolvable ship #{id} (no native art, no Meshy pack) — rendering procedural stand-in");
                            }
                            _shipRenderer.Draw(drawModel, worldMat, view, proj, modelOp, scale, shipTex, _hullLighting);
                            _lodDrawCalls++;
                        }
                    }

                    // P628 — draw the FAR sprite component (lit, side-tinted point)
                    // batched one call per hull type; no trails/ribbons at this tier.
                    if (farAmt > 0f)
                    {
                        var (sr2, sg2, sb2) = _shipSideRgbById.TryGetValue(id, out var sc) ? sc : (1f, 1f, 1f);
                        float alpha = Rendering.ShipLod.SpriteAlpha(farAmt, px, _shipLodProfile);
                        // Size the billboard so it projects to a small readable point.
                        float targetPx = 5f;
                        float dist = eyeRel.Length();
                        float scalePx = (0.5f * viewH) * proj.M22;
                        float half = dist > 1e-4f && scalePx > 0f ? targetPx * dist / scalePx : worldRadius;
                        half = MathF.Min(half, worldRadius * 3f);

                        var col = new Color(sr2, sg2, sb2, alpha);
                        _drawFarSprites.Add(new Rendering.FarSprite(Rendering.ShipLodSpriteRenderer.SoftLook, eyeRel, half, col, 0f));
                    }
                }

                // P628 — draw the batched far-tier sprites (one call per hull type)
                // AFTER the opaque scene so nearer geometry still occludes them via
                // the depth test.
                if (_shipLodSpriteRenderer is { } spr)
                    _lodDrawCalls += spr.Draw(_drawFarSprites, view, proj);

                // P218 — asteroids. ClientWorld.Asteroids is NOT sector-filtered
                // (fine for the targeting code, which frustum-projects every
                // object anyway; wrong for a draw loop, which would otherwise try
                // to render rocks from all 13 sectors of the "Combat Demo" map at
                // once — 134 total, per vizfight's own [boot] log). So filter to
                // the local player's OWN sector: ast.ClusterId == the own ship's
                // SectorId (the same cluster concept set from SET_CLUSTER/
                // SHIP_STATUS — ClientWorld.cs:164,180). World access rides the
                // same Gate lock as every other read; the actual draws happen
                // after the lock is released. World access + the per-rock
                // depth-world gather (with the spin advance) now happen once in
                // PrepareSceneGeometry at the top of the frame, so the depth pass
                // and this color pass share the exact same world matrices.
                // Asteroids are static (exported once at join, never re-sent), so
                // their pose/radius are real wire data, and each rock is scaled by
                // its true Radius so bigger asteroids actually look bigger.
                foreach (var (spin, rPos, rOri, rRadius, variant, type, modelStem, textureName, detail) in _drawRooks)
                {
                    var rXnaPos = PoseConverter.ToXna(rPos);
                    if (OutsideBenchmarkView(rXnaPos, cameraEye, rRadius)) continue;
                    if (OutsideRadialView(rXnaPos, cameraEye, rRadius)) continue;   // P979
                    var rRot = PoseConverter.ToXnaRotation(rOri);
                    // P252 — apply the accumulated spin (already advanced for this
                    // frame in PrepareSceneGeometry) about the rock's own
                    // (body-local) axis as a post-multiply of the base
                    // orientation, exactly native's o.PostRotate(axis, angle*dt)
                    // composed over time.
                    var spinAxis = new Vector3(spin.Axis.X, spin.Axis.Y, spin.Axis.Z);
                    var spinRot = Matrix.CreateFromAxisAngle(spinAxis, spin.Angle);
                    var rWorld = rRot * spinRot * Matrix.CreateScale(rRadius) * Matrix.CreateTranslation(rXnaPos - cameraEye);
                    var rWorldNoScale = rRot * spinRot * Matrix.CreateTranslation(rXnaPos - cameraEye);
                    // P567 — render each asteroid from its OWN native .mdl mesh +
                    // native texture (the P566 native pipeline), folding the radius
                    // into the native uniform scale radius/meshRadius. Falls back to
                    // the imported variant (then procedural) when native can't decode,
                    // or when --asteroids imported forces the shared-variant path.
                    var nativeGeo = _asteroidsNative ? _nativeAsteroidRenderer.GeometryFor(modelStem) : null;
                    if (nativeGeo is not null)
                    {
                        float nativeScale = nativeGeo.ScaleForRadius(rRadius);
                        string? texStem = _nativeAsteroidRenderer.TextureStemFor(modelStem, textureName);
                        var nativeTex = texStem is null ? null : _nativeAsteroidRenderer.TextureFor(texStem);
                        _nativeAsteroidRenderer.Draw(nativeGeo, nativeTex, rWorldNoScale, view, proj, nativeScale, _hullLighting, modelStem, texStem, detail);
                    }
                    else
                    {
                        // P286 — draw the asteroid's chosen imported mesh variant
                        // with the diffuse generated for its resource type, so a
                        // sector shows real shape + colour variety. Textures are
                        // built lazily and cached (a handful of types, not per rock).
                        _asteroidRenderers[variant].Draw(rWorld, view, proj, EnsureAsteroidTexture(type), _hullLighting);
                    }
                }

                // P227 — warps. Same sector-filter discipline as the P218
                // asteroids above: ClientWorld.Warps is populated from every
                // OT_warp on join (ExportWarp) regardless of sector, so a draw
                // loop must filter to the local player's OWN sector
                // (warp.ClusterId == mySector) or it would render every warp on
                // the map at once. Unlike an asteroid, a warp carries no Up
                // vector — only Forward + a Rotation roll (igc.h:2506 layout) —
                // and the gate is rotationally symmetric about its forward, so
                // the Orientation is built from the single-arg Set(forward)
                // (the eject-branch precedent, Orientation.cs:124) with no
                // Scale = the warp's real Radius, then P237's
                // VISUAL-ONLY multiplier (9.5) applied to the rim so the funnel
                // reads at Domingo's accepted ~10x-the-size-of-a-ship figure
                // (see WarpRenderer.VisualScaleMultiplier for the calibration
                // against the ~190-unit rendered ship model). The real gameplay
                // Radius is untouched everywhere else.
                _drawWarps.Clear();
                foreach (var wp in _frame.Warps)
                {
                    var wo = new Orientation();
                    wo.Set(Vec(wp.Forward));
                    _drawWarps.Add((wp.WarpId, Vec(wp.Position), wo, wp.Radius, wp.TextureName));
                }
                double dt = VrRepeatPass ? 0 : gameTime.ElapsedGameTime.TotalSeconds;
                _flightEffects.Advance((float)dt);
                // AL1 — the new looks hide what is behind them, so they follow the last solid hull (below).
                bool alephsLast = PrepareAlephLook();
                if (!alephsLast) DrawAlephs(cameraEye, view, proj, dt);

                // P289 — stations. Same sector-filter discipline as the P218
                // asteroids / P227 warps above: ClientWorld.Stations is keyed
                // by StationId and populated from every OT_station on join,
                // regardless of sector, so a draw loop must filter to the local
                // player's OWN sector (st.ClusterId == mySector) or it would
                // render every station on the map at once. A station carries
                // Forward + Up (unlike a warp), so the full Orientation is
                // built the same way as the P218 asteroid loop. Scale = the
                // real DataStationTypeIGC.Radius for the station's type (via
                // the shop catalogue's station-type table, loaded once at boot
                // from the same PCore001.igc the server boots); friendly vs
                // enemy/neutral tint mirrors this client's side-colour
                // convention (friendly = HUD teal accent, hostile = warm). The
                // world access + depth-world gather happen once in
                // PrepareSceneGeometry at the top of the frame.
                // P367 — clear the per-frame nav-strobe draw list up front; ship
                // strobes are appended in the ship-effects pass below (drawn once).
                _drawNavStrobes.Clear(); _drawLamps.Clear();
                foreach (var (sPos, sOri, sSide, sRadius, sModel, sTex, sTypeId, sId) in _drawStations)
                {
                    var sXnaPos = PoseConverter.ToXna(sPos);
                    if (OutsideBenchmarkView(sXnaPos, cameraEye, sRadius)) continue;
                    if (OutsideRadialView(sXnaPos, cameraEye, sRadius)) continue;   // P979
                    var sRot = PoseConverter.ToXnaRotation(sOri);
                    // P564 — draw each station from its ORIGINAL native .mdl station
                    // model + native texture at native scale/orientation (native
                    // RY(π) flip + uniform scale radius/meshRadius folded in by the
                    // renderer), lit by the sector light, with NO side tint (native
                    // does not tint station meshes). When the type's art is missing /
                    // undecodable (null stem / geometry) fall back to the procedural
                    // placeholder hub+ring, side-tinted as before (logged once).
                    if (!string.IsNullOrEmpty(sModel) && _nativeStationRenderer.MeshFor(sModel) is { } ngeo)
                    {
                        var ntexStem = _nativeStationRenderer.TextureStemFor(sModel, sTex);
                        var ntex = ntexStem is null ? null : _nativeStationRenderer.TextureFor(ntexStem);
                        float nscale = Rendering.NativeStationResolver.ScaleForRadius(sRadius, ngeo.MeshRadius);
                        var sWorldNS = sRot * Matrix.CreateTranslation(sXnaPos - cameraEye);
                        _nativeStationRenderer.Draw(ngeo, ntex, sWorldNS, view, proj, nscale, _hullLighting, sModel, ntexStem,
                            StationWear(sId));
                        AddModelLights(_nativeStationRenderer.LightsFor(sModel), sXnaPos, sRot, sRadius, nscale, cameraEye, view, proj);
                    }
                    else
                    {
                        RecordMissingStationModel(sTypeId, sModel);
                        var sWorld = sRot * Matrix.CreateScale(sRadius) * Matrix.CreateTranslation(sXnaPos - cameraEye);
                        var sTint = (_frame.Identity.Side ?? -1) == sSide
                            ? Rendering.StationRenderer.FriendlyColor
                            : Rendering.StationRenderer.EnemyColor;
                        _stationRenderer.Draw(sWorld, view, proj, sTint, _hullLighting);
                    }

                }

                DrawSceneBuildings(cameraEye, view, proj);
                if (alephsLast)   // AL1
                {
                    DrawAlephs(cameraEye, view, proj, dt);
                    if (!VrEyePass) DrawAlephGlimpsesInScene(view, proj, cameraEye, prepareOnly: false);
                }

                // P231 + P465b — projectiles. Unlike asteroids/warps a projectile
                // carries no ClusterId/sector on the wire, so the "sector filter"
                // analog here is a distance-based visibility test against the
                // local ship (the closest the wire supports to "is this in my
                // sector" — a same-side teammate's projectile in another sector
                // would otherwise render). Each is positioned by its real
                // creation Position advanced along its Velocity by the elapsed
                // seconds since receipt (PositionAt — simple extrapolation, the
                // brief's explicit scope, so fast shots don't snap between
                // broadcasts), oriented along its actual velocity (falling back
                // to its Forward heading for a near-static bolt), and sized:
                // length ∝ speed (faster shots read as longer streaks) with the
                // type's real Width (ProjectileStyle.For) for the cross-section
                // and the type's real tint. The per-type style is looked up in
                // the loaded static core (cached once in _projectileTypes):
                // real width/colour where the core carries them, else the amber
                // tracer fallback (PCore001 carries no colour and ~no width, so
                // its bolts stay amber at the default 0.35 — see ProjectileStyle
                // remarks). Pruning + gather both ride the same Gate lock as
                // every other world read.
                _drawBolts.Clear();
                _drawShotMoments.Clear();   // FX4
                if (_frame.Ships.TryGetValue(me, out var source))
                {
                    long projNow = _frameTimeMs;
                    var anchorPos = source.Latest.Position;
                    foreach (var pj in _frameProjectiles)
                    {
                        var pos = pj.Position;
                        SimVec dir;
                        if (pj.Velocity.LengthSquared() > 1e-6f) dir = pj.Velocity.Normalize();
                        else if (pj.Forward.LengthSquared() > 1e-6f) dir = pj.Forward.Normalize();
                        else dir = new SimVec(0f, 0f, -1f);
                        float len = Math.Clamp(pj.Velocity.Length() * BoltLengthPerUnitSeconds, MinBoltLength, MaxBoltLength);
                        // P465b — per-type style ... replaced by P544's native
                        // visual: resolve the per-type render path (model /
                        // directional / billboard / box) once (cached) and its
                        // accumulated screen spin = rotation rad/s × elapsed.
                        var visual = ResolveProjectileVisual(pj.ProjectileTypeId);
                        float elapsed = Math.Max(0f, (projNow - pj.ReceivedLocalMs) / 1000f);
                        float spin = visual.Rotation * elapsed;

                        // P239 — skip any bolt whose solid geometry is inside
                        // (or within ProjectileNearCamClearance of) the ACTIVE
                        // camera eye. Without this, a bolt spawned at ship
                        // center (no muzzle offset) momentarily engulfs the
                        // 14-unit-forward cockpit eye and floods the screen
                        // (see ProjectileCameraCull). Applies to both camera
                        // modes via the active eye; chase-cam's eye is far
                        // behind the ship so it rarely triggers there.
                        if (ProjectileCameraCull.ShouldCull(
                                cameraEye.X, cameraEye.Y, cameraEye.Z,
                                pos.X, pos.Y, pos.Z,
                                dir.X, dir.Y, dir.Z,
                                len, ProjectileCullWidth(visual), ProjectileNearCamClearance))
                            continue;

                        if (CaptureLanceRound(pj, visual, elapsed)) continue;   // P1164 — drawn as a beam below

                        _drawBolts.Add((pos, dir, len, spin, visual));
                        AddShotMoment(pj.ProjectileTypeId, pj.ReceivedLocalMs, projNow, pj.Lifespan, pj.Spawn, pj.LauncherShip);
                    }

                    // P462 — the local own-shot echo's rounds render through
                    // the SAME projectile bolt path as the server echoes
                    // (identical culling, sizing, orientation, tint), so a
                    // shot pulled this frame shows a tracer immediately —
                    // no round trip. Its server echo is de-duped (OwnShotEcho.
                    // ShouldDropServerEcho), so it appears exactly once.
                    AddLocalBolts(projNow, anchorPos, cameraEye);
                }
                var shotLook = ActiveShotLook();   // FX4 — null draws every shot the classic way
                if (shotLook is not null)
                {
                    shotLook.Simple = _upscaling.Effects == EffectsDetail.Low;
                    shotLook.Begin(view, proj, GraphicsDevice.Viewport.Height);
                }
                for (int bolt = 0; bolt < _drawBolts.Count; bolt++)
                {
                    if (shotLook is not null && QueueShotLook(shotLook, bolt, cameraEye, me)) continue;
                    var (bPos, bDir, bLen, bSpin, bVis) = _drawBolts[bolt];
                    var bXna = PoseConverter.ToXna(bPos);
                    var bXnaDir = new Vector3(bDir.X, bDir.Y, bDir.Z);

                    // P544 — dispatch each round to its native render path. A
                    // missing texture/model degrades to the box below (never an
                    // invisible round); the renderers restore render state after.
                    switch (bVis.Kind)
                    {
                        case ProjectileVisualKind.Billboard:
                        {
                            var tex = _projectileSpriteRenderer.TextureFor(bVis.TextureName);
                            if (tex is not null)
                            {
                                float half = bVis.Radius * Rendering.ProjectileSpriteRenderer.HalfExtentScale;
                                _projectileSpriteRenderer.DrawBillboard(
                                    bXna - cameraEye, tex, half, bSpin,
                                    new Vector3(bVis.R, bVis.G, bVis.B), view, proj);
                                continue;
                            }
                            break; // missing texture -> box
                        }
                        case ProjectileVisualKind.Directional:
                        {
                            var tex = _projectileSpriteRenderer.TextureFor(bVis.TextureName);
                            if (tex is not null)
                            {
                                // The native radius to each end, native's width (CS1, NativeDecalSize).
                                float halfLength = bVis.Radius > 0f ? bVis.Radius : bLen * 0.5f;
                                _projectileSpriteRenderer.DrawDirectional(
                                    bXna - cameraEye, bXnaDir, tex, halfLength, Rendering.NativeDecalSize.BeamHalfWidth(bVis),
                                    new Vector3(bVis.R, bVis.G, bVis.B), view, proj);
                                continue;
                            }
                            break; // missing texture -> box
                        }
                        case ProjectileVisualKind.Model:
                        {
                            var geo = _projectileModelRenderer.MeshFor(bVis.ModelName);
                            if (geo is not null)
                            {
                                var tex = _projectileModelRenderer.TextureFor(bVis.ModelName);
                                _projectileModelRenderer.Draw(geo, tex, bXna - cameraEye, bXnaDir, bSpin, view, proj, _projectileModelRenderer.ScaleOf(bVis), modelName: bVis.ModelName, lighting: _hullLighting);
                                continue;
                            }
                            break; // missing mesh -> box
                        }
                        default:
                            break; // box kind -> box
                    }

                    // Fallback box (missing asset / unresolvable type): keep today's
                    // P465b amber tracer so the round never renders invisible.
                    var bOrient = new Orientation();
                    bOrient.Set(bDir);
                    var bRot = PoseConverter.ToXnaRotation(bOrient);
                    var boxTint = new Vector3(ProjectileVisual.Amber.R,
                                              ProjectileVisual.Amber.G,
                                              ProjectileVisual.Amber.B);
                    var bWorld = Matrix.CreateScale(bVis.EffectiveWidth, bVis.EffectiveWidth, bLen) * bRot
                                 * Matrix.CreateTranslation(bXna - cameraEye);
                    _projectileRenderer.Draw(bWorld, boxTint, view, proj);
                }
                shotLook?.Draw(ShotLookShape.Of(_visuals), ShotLookShape.CannonOf(_visuals));

                // P462 — gather the local own-shot echo's live rounds into the
                // projectile bolt draw list through the IDENTICAL path as the
                // server-echo bolts above: distance-visibility against the local
                // ship, near-camera cull, and velocity-sized/oriented streaks. A
                // shot's tracer therefore appears on the trigger frame (no round
                // trip) and behaves exactly like a server bolt would have.
                void AddLocalBolts(long nowLocalMs, SimVec anchorPos, Vector3 cameraEye)
                {
                    foreach (var lr in _ownShotEcho.GetActiveRounds(nowLocalMs))
                    {
                        var pos = lr.Position + lr.Velocity * ((nowLocalMs - lr.EmittedLocalMs) / 1000.0f);
                        var toMe = pos - anchorPos;
                        if (toMe.LengthSquared() > ProjectileVisibilityRadiusSqr) continue;

                        SimVec dir;
                        if (lr.Velocity.LengthSquared() > 1e-6f)
                            dir = lr.Velocity.Normalize();
                        else if (lr.Forward.LengthSquared() > 1e-6f)
                            dir = lr.Forward.Normalize();
                        else
                            dir = new SimVec(0f, 0f, -1f);

                        float len = Math.Clamp(lr.Velocity.Length() * BoltLengthPerUnitSeconds, MinBoltLength, MaxBoltLength);

                        // P465b/P544 — the local own-shot echo styles its tracer by
                        // the SAME per-type native visual lookup as a server bolt,
                        // so pulling the trigger shows the real visual of the round
                        // that weapon actually fires (LocalRound.ProjectileTypeId),
                        // with the same elapsed spin.
                        var visual = ResolveProjectileVisual(lr.ProjectileTypeId);
                        float spin = visual.Rotation * Math.Max(0f, (nowLocalMs - lr.EmittedLocalMs) / 1000f);

                        if (ProjectileCameraCull.ShouldCull(
                                cameraEye.X, cameraEye.Y, cameraEye.Z,
                                pos.X, pos.Y, pos.Z,
                                dir.X, dir.Y, dir.Z,
                                len, ProjectileCullWidth(visual), ProjectileNearCamClearance))
                            continue;

                        _drawBolts.Add((pos, dir, len, spin, visual));
                        AddShotMoment(lr.ProjectileTypeId, lr.EmittedLocalMs, nowLocalMs, lr.Lifespan, lr.Position, me);
                    }
                }

                // P234 — missiles. Like asteroids/warps, ClientWorld.Missiles is
                // populated from every FIRE_MISSILE(70) / per-tick
                // MISSILE_UPDATE(205) regardless of sector, so the draw loop
                // filters to the local player's OWN sector: missile.ClusterId ==
                // mySector (the same cluster concept set from SET_CLUSTER/
                // SHIP_STATUS). Each instance starts from the server-authoritative
                // Position of the per-tick 205 stream and is drawn moved on from it
                // by MissileMotionSmoother (a short, capped lead from its recent
                // velocity; it does not simulate homing), oriented nose-along its
                // Forward via the single-arg Set (the warp precedent: the wire
                // carries no Up, so the roll is chosen deterministically). The
                // real .mdl mesh is shared by every missile; only the world
                // transform differs per instance. Pruning rides the same Gate lock.
                //
                // P235 — while gathering, the same in-sector live missiles are
                // also handed to the exhaust-trail pool as TrailMissile samples,
                // with the smoother's velocity and the drawn model's exhaust (DS1).
                // Each missile is drawn moved on from its last server position
                // (MissileMotionSmoother); a VR frame's second eye reuses the
                // first eye's positions.
                _drawMissiles.Clear();
                _drawTrailMissiles.Clear();
                if (!VrRepeatPass)
                    _missileMotion.BeginFrame(_missileSeconds());
                foreach (var ms in _frame.Missiles)
                {
                    var mo = new Orientation();
                    // P234 orientation: this .mdl's nose is at model +Z
                    // (unlike this port's nose-at--Z ship models), and
                    // ToXnaRotation maps model +Z -> -forward, so negate
                    // the heading to point the nose along real Forward.
                    mo.Set(-ms.Forward);
                    var shown = VrRepeatPass ? _missileMotion.Shown(ms.MissileId, ms.Position)
                        : _missileMotion.Observe(ms.MissileId, ms.Position);
                    // P288 — per-type imported content model, else null (native demo).
                    _drawMissiles.Add((ms.TypeId, shown, mo, PickMissileModel(ms.TypeId), ms.AgeSeconds));
                    if (!VrRepeatPass && _shopCatalog?.MissileTypes is { } kinds && kinds.TryGetValue(ms.TypeId, out var kind)
                        && (kind.HasWarpBombCapability || kind.Power >= Rendering.HeavyWeaponsGlow.HeavyPower)
                        && Rendering.HeavyWeaponsGlow.Of(_visuals) != Rendering.HeavyWeaponsLook.Classic)
                        _heavyGlow.Fly(ms.MissileId, PoseConverter.ToXna(shown), _nowSeconds, heavy: !kind.HasWarpBombCapability);
                    if (MissileModelSource.ResolveEngine(ms.TypeId, _shopCatalog?.MissileTypes) is { } motor)
                        _drawTrailMissiles.Add(new TrailMissile(ms.MissileId, shown, ms.Forward, mo, _missileMotion.Velocity(ms.MissileId, ms.Forward * MissileModelSource.Thrust(ms.TypeId, ms.AgeSeconds, _shopCatalog?.MissileTypes)),
                            _nativeMissileRenderer.ExhaustFor(motor.Model), ms.AgeSeconds, motor.ReadyTime,
                            Vector3.Distance(PoseConverter.ToXna(shown), cameraEye), MissileScale(ms.TypeId)));
                }
                if (!VrRepeatPass) _missileMotion.EndFrame();
                foreach (var (mType, mPos, mOri, mModel, _) in _drawMissiles)
                {
                    var mXna = PoseConverter.ToXna(mPos);
                    if (OutsideRadialView(mXna, cameraEye)) continue;   // P979
                    var mRot = PoseConverter.ToXnaRotation(mOri);
                    var mWorld = Matrix.CreateScale(MissileScale(mType)) * mRot * Matrix.CreateTranslation(mXna - cameraEye);
                    if (mModel is not null)
                    {
                        // P288 — one of the three imported content models
                        // (mis05/mis400/artifact), drawn like a ship model
                        // (cull-none FBX winding, mesh.ParentBone baked pose).
                        // P337 — bind its real Meshy baseColor (by singleton
                        // model instance, like the P336 scale lookup).
                        var mTex = _missileTextureByModel.TryGetValue(mModel, out var mmt) ? mmt : null;
                        DrawMissileContentModel(mModel, mWorld, view, proj, mTex, _hullLighting);
                    }
                    else
                    {
                        // P593b — the per-type NATIVE path: resolve this type's
                        // real .mdl modelName + native texture and draw it textured
                        // (closing the lit-solid white-shard defect). Falls back to
                        // the legacy shared demo renderer only when the model truly
                        // can't be parsed (never an invisible missile).
                        var mName = Rendering.MissileModelSource.ResolveModelName(mType, _shopCatalog?.MissileTypes);
                        var mTexOverride = Rendering.MissileModelSource.ResolveTextureName(mType, _shopCatalog?.MissileTypes);
                        var mGeo = _nativeMissileRenderer.MeshFor(mName);
                        if (mGeo is not null)
                        {
                            var mTex = _nativeMissileRenderer.TextureFor(mName, mTexOverride);
                            _nativeMissileRenderer.Draw(mWorld, view, proj, mName, mTex, _hullLighting);
                        }
                        else
                        {
                            _missileRenderer.Draw(mWorld, view, proj, _hullLighting);
                        }
                    }
                }

                // P290 — probes. Like missiles, ClientWorld.Probes is keyed by
                // ProbeId from the deploy EXPORT(26)/OT_probe regardless of
                // sector, so the draw loop filters to the local player's OWN
                // sector: pe.ClusterId == mySector (the same cluster concept
                // as warps/asteroids/stations). A probe is static — its
                // EXPORT position is final for its whole life (probeigc.cpp:
                // 115,142) — so each is drawn at that real position with the
                // shared real native probe .mdl mesh (ProbeModelSource, parsed
                // at runtime; no per-instance rotation, the mesh's authored
                // upright is correct). Per-instance friendly/enemy tint follows
                // the probe's owning SideId vs our own (the station
                // side-colour convention), so a player's own deployed probe
                // reads in HUD teal.
                _drawProbes.Clear();
                foreach (var (peId, pe) in _frame.Probes)
                {
                    _drawProbes.Add((PoseConverter.ToXna(pe.Position), pe.SideId, pe.ProbetypeId));
                    if (Rendering.HeavyWeaponsGlow.Of(_visuals) != Rendering.HeavyWeaponsLook.Classic && _shopCatalog?.Core is { } bombs
                        && bombs.ProbeTypes.TryGetValue(pe.ProbetypeId, out var bombType) && BombWarning.IsBomb(bombs, bombType))
                        _heavyGlow.Bomb(peId, PoseConverter.ToXna(pe.Position), _nowSeconds);
                }
                foreach (var (pbPos, pbSide, pbType) in _drawProbes)
                {
                    if (OutsideRadialView(pbPos, cameraEye)) continue;   // P979
                    var pbWorld = Matrix.CreateTranslation(pbPos - cameraEye);
                    var pbTint = (_frame.Identity.Side ?? -1) == pbSide
                        ? Rendering.StationRenderer.FriendlyColor
                        : Rendering.StationRenderer.EnemyColor;
                    var renderer = ProbeRendererFor(pbType) ?? _probeRenderer;
                    float scale = ProbeScale(pbType, renderer);
                    renderer.Draw(Matrix.CreateScale(scale) * pbWorld, view, proj, pbTint, _hullLighting);
                    AddModelLights(renderer.Lights, pbPos, NativeScene.ProbeRotation, renderer.MeshRadius * scale, scale, cameraEye, view, proj);   // NL1
                }

                if (_embeddedHost is not null)
                {
                    if (_frame.Identity.Sector is { } visibleSector)
                        DrawTrainingBuoys(visibleSector, cameraEye, view, proj);
                }

                // P291 — mines. Like probes/missiles, ClientWorld.Mines is keyed
                // by MineId from the deploy EXPORT(26)/OT_mine regardless of
                // sector, so the draw loop filters to the local player's OWN
                // sector: me.ClusterId == mySector. A mine is static — its
                // EXPORT position is final for its life — so each is drawn at
                // that real position as a native MineFieldGeo decal cloud
                // (MineModelSource / MineFieldGeometry / MineRenderer), sized by
                // the type's real MineRadius resolved from the static core.
                _drawMines.Clear();
                foreach (var me2 in _frame.Mines)
                {
                    _drawMines.Add((
                        PoseConverter.ToXna(me2.Position),
                        Rendering.MineModelSource.ResolveRadius(me2.MinetypeId, _shopCatalog?.MineTypes),
                        me2.MineId,
                        me2.Strength));   // P574 — decal cloud thins as the field wears
                }
                foreach (var (mnPos, mnRadius, mnSeed, mnStrength) in _drawMines)
                {
                    if (OutsideRadialView(mnPos, cameraEye, mnRadius)) continue;   // P979
                    _mineRenderer.DrawCloud(mnPos - cameraEye, mnRadius, mnStrength, mnSeed, cameraEye, view, proj);
                }

                // P292 — chaff. ClientWorld.Chaff is transient (CREATE_CHAFF(109)
                // carries no id and no destroy message), so — like projectiles —
                // the draw loop prunes by local receipt time + the type's real
                // lifespan and uses the distance-from-own-ship visibility filter
                // (the "sector filter" analog for a wire that carries no chaff
                // cluster). Each chaff coasts at its real V0 (ChaffEntity.
                // PositionAt) and grows from a 1.0 floor to its type radius over
                // its lifespan (ChaffAnimation); the renderer draws it as a
                // single camera-facing decal of the type's real texture.
                if (ChaffGlints.Of(_visuals) == ChaffLook.Classic)
                    foreach (var chaff in _drawChaff)
                        _chaffRenderer.Draw(chaff.Pos - cameraEye, chaff.Radius, chaff.Stem, chaff.Roll, view, proj);
                else if (_drawChaff.Count > 0)   // CS1
                {
                    _chaffGlints ??= new ChaffGlintRenderer(GraphicsDevice);
                    foreach (var chaff in _drawChaff) _chaffGlints.Add(chaff, cameraEye, view, proj);
                    _chaffGlints.Draw(view, proj);
                }

                // P293 — treasures. ClientWorld.Treasures is keyed by TreasureId
                // from the TREASURE(28) spawn broadcast (removed by
                // DESTROY_TREASURE(30)), so — like probes/mines — the draw loop
                // filters to the local player's OWN sector: te.ClusterId ==
                // mySector. Position follows the exported drift curve. P586 — each
                // is now drawn with its RESOLVED NATIVE visual (part/development
                // model, acs14 for cash/power-up, the artifact model, or the
                // biosflag decal for a flag; TreasureVisualResolver), tumbling
                // deterministically per ObjectId; a treasure whose native model
                // is unavailable falls back to the shared gold gem (below).
                _drawTreasureItems.Clear();
                foreach (var te in _frame.Treasures)
                {
                    var vis = Rendering.TreasureVisualResolver.Resolve(te.Code, te.PayloadId, _shopCatalog);
                    if (vis.Kind == Rendering.TreasureVisualKind.Gem)
                        LogUnresolvedTreasureOnce(te);
                    _drawTreasureItems.Add(new TreasureDrawItem(PoseConverter.ToXna(te.Position), te.TreasureId, vis));
                    _treasureAge.TryGetValue(te.TreasureId, out double age);
                    _treasureAge[te.TreasureId] = age + Math.Max(0.0, dt);
                }
                if (_treasureAge.Count > _drawTreasureItems.Count)
                {
                    var live = new System.Collections.Generic.HashSet<short>();
                    foreach (var it in _drawTreasureItems) live.Add(it.Id);
                    foreach (var id in _treasureAge.Keys.ToList())
                        if (!live.Contains(id)) _treasureAge.Remove(id);
                }
                foreach (var it in _drawTreasureItems)
                {
                    if (OutsideRadialView(it.Position, cameraEye)) continue;   // P979
                    double age = _treasureAge.TryGetValue(it.Id, out double a) ? a : 0.0;
                    if (it.Visual.IsDecal)
                    {
                        if (_nativeTreasureRenderer.DrawDecal(it.Visual, it.Id, it.Position - cameraEye, view, proj, _hullLighting))
                            continue;
                    }
                    else
                    {
                        var tworld = Matrix.CreateScale(_nativeTreasureRenderer.ScaleOf(it.Visual)) * Matrix.CreateTranslation(it.Position - cameraEye);
                        if (_nativeTreasureRenderer.DrawModel(it.Visual, it.Id, tworld, view, proj, age, _hullLighting))
                            continue;
                    }
                    // Fallback: the pre-P586 gold gem placeholder.
                    var gw = Matrix.CreateScale(Rendering.TreasureRenderer.DefaultRadius)
                             * Matrix.CreateTranslation(it.Position - cameraEye);
                    _treasureRenderer.Draw(gw, view, proj, dt);
                }
                // P559 — the linear-depth pass moved to the TOP of the 3D scene
                // (right after the geometry gather), so the color target is never
                // switched away from mid-frame; the smoke/fire passes below sample
                // the already-populated depth target via _softContext.

                // P235 — the exhaust trail. Emit/spawn + age from the gathered samples,
                // then draw every live particle as a camera-facing soft quad on
                // top of the missiles (additive, so the bright flame shows at the
                // tail). Both the pool step and the gather ride the same Gate lock
                // discipline (the gather above); the pool itself is mutated only
                // on this render thread.
                if (!VrRepeatPass) _trailParticles.Update((float)dt, _drawTrailMissiles, _trailRandom);
                _trailParticles.CopyTo(_drawTrailViews);
                // P546 — pass the sector light + near-fade so the ENHANCED smoke
                // path tints/clears it (native path ignores both).
                ReduceBenchmarkEffects(_drawTrailViews);
                ReduceBenchmarkEffects(_drawDebrisViews);
                ReduceBenchmarkEffects(_drawEngineTrailViews);
                _trailRenderer.Draw(_drawTrailViews, cameraEye, view, proj, _sectorLighting, vfxNear, vfxFar, vfxOccluder, _softContext);
                _heavyGlow.Gather(_drawHeavyGlow, cameraEye, _nowSeconds);
                _trailRenderer.DrawGlow(_drawHeavyGlow, view, proj);

                // P296 — the warp-transit teleport spark spray (native
                // AddTeleportParticles, thinggeo.cpp:619-696). If a transit
                // fired last frame's DrawHud (WarpTransitFlash.JustTransited),
                // consume the buffered state and emit one burst from the ship's
                // real velocity-derived spray axes; then age every live spark
                // and draw them additively on top of the scene — both the flash
                // (HUD) and the particle spray thus fire together per transit.
                DrawSceneTeleport(cameraEye, view, proj, (float)dt);

                // P297 — the continuous damage-debris smoke stream (native
                // AddDamageParticles, thinggeo.cpp:699-755). Emit the puffs of every
                // damage vent (NativeSmoke, DS1) from every currently-damaged visible ship (the
                // real hull fraction → vent count gathered under the Gate
                // above), age every live puff, then draw them additively on top
                // of the scene — the stream runs continuously while a ship is
                // damaged and stops once it is repaired above native's 0.9
                // threshold (DamageDebrisTracker.DamageFrameCount).
                if (!VrRepeatPass) foreach (var kv in _damageEmitters)
                {
                    var em = kv.Value;
                    // P338 — vent offsets scale with the ship's REAL rendered
                    // radius (0.5 × HullType.Length) instead of the fixed 50-unit
                    // stand-in; fall back when the hull was unknown.
                    float emRadius = em.Radius > 0f ? em.Radius : Rendering.DamageDebrisParticles.ShipRadiusDefault;
                    float emDistance = Vector3.Distance(PoseConverter.ToXna(em.Position), cameraEye);
                    _damageDebris.Emit(em.Position, em.Velocity, em.Orientation,
                        emRadius,
                        kv.Key, em.VentCount, (float)dt, _trailRandom,
                        ShipEffectRules.DamageSmokeScale(kv.Key == me, !EyeInOwnShip,
                            2f * em.Radius, emDistance), distance: emDistance);
                }
                // SS1 — the station half of the same stream (native
                // CstationIGC::ReceiveDamage -> GetThingSite()->AddDamage while the
                // hull is above 0, stationIGC.cpp:184-196, then the identical
                // AddDamageParticles run, thinggeo.cpp:699-755). One puff per open
                // vent from every visible damaged station, through the SAME pool and
                // renderer as the ships above — so station smoke exists on every
                // effects tier exactly where ship smoke does. Vent offsets sit just
                // outside the rendered radius and the puff size/ejection scale with
                // it (StationDamageSmoke.SizeScale) so the smoke reads on a hull
                // 5-12x a fighter's; native scales neither (thinggeo.cpp:739 keeps
                // the 1.5-2.5 puff, m_sizeSmoke is thrust-only, thinggeo.cpp:770).
                if (!VrRepeatPass) foreach (var kv in _stationDamageEmitters)
                {
                    var em = kv.Value;
                    float emRadius = em.Radius > 0f ? em.Radius : Rendering.StationRenderer.DefaultFallbackRadius;
                    _damageDebris.Emit(em.Position, em.Velocity, em.Orientation, emRadius, kv.Key,
                        em.VentCount, (float)dt, _trailRandom,
                        Rendering.StationDamageSmoke.SizeScale(emRadius),
                        Rendering.StationDamageSmoke.VentSurfaceFraction,
                        Rendering.StationDamageSmoke.VentDirection,
                        Vector3.Distance(PoseConverter.ToXna(em.Position), cameraEye));
                }
                if (!VrRepeatPass) EmitProbeSmoke(cameraEye, (float)dt);   // NL1
                _damageDebris.CopyTo(_drawDebrisViews);
                _damageDebrisRenderer.Draw(_drawDebrisViews, cameraEye, view, proj, _sectorLighting, vfxNear, vfxFar, vfxOccluder, _softContext);

                // P358 — the ship engine-thrust trail (native AddThrustParticles,
                // "rocket" fire+smoke case, thinggeo.cpp:758-917). Emit one
                // fire+smoke pair from the aft of every currently-thrusting
                // visible ship (the emitters + per-ship ramped thrust power
                // gathered under the Gate above), age every live particle, then
                // draw them additively on top of the scene — the trail streams
                // behind a boosting ship and thins/stops as its power decays
                // after the afterburner button is released (the m_fThrustPower>0
                // gate), for the local hull AND every visible remote ship.
                if (!DrawBoosterLook(cameraEye, view, proj, (float)dt, me))   // BP1 — none of it runs with the standard look
                {
                if (!VrRepeatPass) foreach (var kv in _engineTrailEmitters)
                {
                    // Native draws thrust trails at every distance (no LOD gate in
                    // thinggeo.cpp AddThrustParticles), so far-tier sprite ships keep
                    // them too: they are how distant ships read in a battle.
                    var et = kv.Value;
                    _engineTrail.Emit(new Rendering.EngineTrailShip(
                        kv.Key, et.Position, et.Velocity, et.Orientation, et.Radius,
                        _shipThrustPower.GetValueOrDefault(kv.Key)), (float)dt, _trailRandom);
                }
                _drawEngineTrailViews.Clear();
                _drawEngineTrailViews.AddRange(_engineTrail.Enumerate());
                _engineTrailRenderer.Draw(_drawEngineTrailViews, cameraEye, view, proj, _sectorLighting, vfxNear, vfxFar, vfxOccluder, _softContext);
                }

                // P365/NG4 — the engine glows (native ThingGeoImpl::RenderGlow,
                // thinggeo.cpp:1419-1443): one decal at every "thrust" frame of each
                // thrusting visible ship and each activated missile, sized and tinted by
                // the native HSB thrust ramp (EngineNozzleGlow). Distinct from the P358
                // exhaust plume drawn just above.
                _drawNozzleGlows.Clear();
                _drawNozzleHalos.Clear();
                _drawEngineBulbs.Clear();
                bool tintGlows = _visuals.IsOn(VisualFlags.EngineFactionTintKey);
                bool halfSpheres = _visuals.IsOn(VisualFlags.EngineHalfSphereKey);
                foreach (var kv in _nozzleGlowEmitters)
                {
                    var ng = kv.Value;
                    var (frames, nativeScale) = NativeShipFramesFor(kv.Key);
                    Vector3? tint = tintGlows ? ng.SideColor : null;
                    if (halfSpheres && frames is not null && EngineSocketsFor(kv.Key) is { } sockets)
                        Rendering.EngineBulb.Append(_drawEngineBulbs, _drawNozzleGlows, _drawNozzleHalos, ng.Position, ng.Orientation,
                            ng.Level.Value, ng.Level.Booster, sockets, nativeScale, tint);
                    else
                        NativeScene.AppendShipGlows(_drawNozzleGlows, _drawNozzleHalos, ng.Position, ng.Orientation,
                            ng.Radius, ng.Level.Value, frames, nativeScale, tint);
                }
                foreach (var (mType, mPos, mOri, _, mAge) in _drawMissiles)
                {
                    if (OutsideRadialView(PoseConverter.ToXna(mPos), cameraEye)) continue;
                    if (MissileModelSource.ResolveEngine(mType, _shopCatalog?.MissileTypes) is { } engine)
                        NativeScene.AppendMissileGlows(_drawNozzleGlows, mPos, mOri,
                            _nativeMissileRenderer.NozzlesFor(engine.Model), mAge, engine.ReadyTime, MissileScale(mType));
                }
                _nozzleGlowRenderer.Draw(_drawNozzleGlows, _drawNozzleHalos, cameraEye, view, proj, _drawEngineBulbs);

                // P367, NL1 — the blinking lights of ships, probes and stations
                // (native LightsGeo, efapp.cpp:99-235), drawn once for all.
                DrawSceneStrobes(me, cameraEye, view, proj, gameTime.TotalGameTime.TotalSeconds);

                // P363 — the ship side-coloured motion trail (native TrailGeo
                // ribbon, efgeo.cpp:492-661). Advance the pool clock (the native
                // `Time` feeding Evaluate), snapshot the per-ship ribbons and
                // draw them additively on top of the scene: a real continuous
                // strip of the ship's real side colour (at half intensity)
                // stretches behind every moving visible ship and fades/retracts
                // when it stops. The anchor/right/colour were gathered under the
                // Gate above.
                _drawMotionTrailStrips.Clear();
                // Ribbons are drawn at every distance, far-tier sprite ships included
                // (P628 dropped them; they are what makes a distant fleet readable).
                _drawMotionTrailStrips.AddRange(_motionTrail.Enumerate());
                _motionTrailRenderer.SoftEnd = _visuals.IsOn(VisualFlags.TrailSoftEndKey);   // TS1
                _motionTrailRenderer.Draw(_drawMotionTrailStrips, cameraEye, view, proj);

                // MB1 — the native mining lightning bolt (WinTrek.cpp:8008-8013 →
                // trekigc.cpp:2269-2306 → efgeo.cpp:858-980). One additive
                // lightningbmp strip per visible miner, from its nose 100 units
                // ahead, re-randomised every frame. Tier-independent.
                DrawMiningBolts(me, cameraEye, view, proj);

                // P263 — explosions. Under the Gate, prune finished blasts and
                // snapshot the local ship's own-sector explosions; the renderer
                // plays them additively on top of the scene with native
                // size/duration/fade (the real sprite strips, not procedural).
                short ownSectorId = _frame.Identity.Sector!.Value;
                long nowLocalMs = _frameTimeMs;
                _drawExplosions.Clear();
                foreach (var ex in _sceneExplosions)
                    if (!OutsideRadialView(PoseConverter.ToXna(ex.Position), cameraEye))
                        _drawExplosions.Add(ex);
                AddBaseEnd(_drawExplosions, nowLocalMs, cameraEye);
                InjectVolumetricProof(_drawExplosions, ownSectorId, cameraEye, view, nowLocalMs);
                PassMarks.Done("before");
                // FX1 — runs without a live fireball too: the ejecta outlast it.
                var ejecta = GatherExplosionEjecta(ownSectorId, cameraEye, view, nowLocalMs);
                // BB3 — the native shock ring for the volumes below (the two older tiers draw their own).
                bool raymarched = _volumetricTech == VolumetricTechnique.RaymarchA;
                // HX1 — Low detail has the same fire, without the ejecta around it.
                bool newFire = ejecta is not null || raymarched && _upscaling.Effects == EffectsDetail.Low
                    && VisualFlags.ExplosionFireActive(_visuals, ShownEffects);
                var rings = ShownEffects == EffectsQuality.Volumetric ? _shockRings : null;
                if (rings is not null) rings.HeavyStations = _visuals.Choice(Rendering.VisualFlags.StationRingLookKey) == 1;
                rings?.Gather(_drawExplosions, ownSectorId, nowLocalMs, cameraEye, view);
                PassMarks.Done("gather");
                // The near-quality volumes and the smoke hide what is behind them without writing depth, so part of
                // the ring goes first. Displaced spheres do write depth: there it follows them.
                if (newFire && raymarched) rings?.DrawFar(view, proj);
                PassMarks.Done("ring far");
                if (ejecta is not null)
                    _ejectaRenderer!.DrawBehind(ejecta, view, proj, _sectorLighting, vfxNear, vfxFar, vfxOccluder, _softContext);
                PassMarks.Done("smoke behind");
                if (_drawExplosions.Count > 0)
                {
                    // P573 — the Volumetric tier replaces the fireball/smoke ball
                    // with raymarched (A) or displaced-sphere (B) volumes; the
                    // native shock ring around them is drawn here (BB3).
                    if (ShownEffects == EffectsQuality.Volumetric
                        && _volumetricTech == VolumetricTechnique.RaymarchA && RaymarchedVolumes(newFire) is { } vol)
                        vol.Draw(_drawExplosions, ownSectorId, cameraEye, view, proj,
                            (float)_gameSeconds, _softContext ?? Rendering.SoftParticleContext.Off, nowLocalMs);
                    else if (ShownEffects == EffectsQuality.Volumetric
                        && _volumetricTech == VolumetricTechnique.DisplacedSphereB && _displacedRenderer is { } disp)
                        disp.Draw(_drawExplosions, ownSectorId, cameraEye, view, proj,
                            (float)_gameSeconds, _softContext ?? Rendering.SoftParticleContext.Off, nowLocalMs);
                    else if (!_classicEffects && _enhancedExplosionRenderer is { } enhExp)
                        enhExp.Draw(_drawExplosions, ownSectorId, nowLocalMs, cameraEye, view, proj,
                            _sectorLighting, vfxNear, vfxFar, vfxOccluder, _softContext);
                    else
                        _explosionRenderer.Draw(_drawExplosions, ownSectorId, nowLocalMs, cameraEye, view, proj);
                }
                PassMarks.Done("fire");
                if (!newFire) rings?.Draw(view, proj);
                else if (!raymarched) rings?.DrawFar(view, proj);
                if (ejecta is not null)
                    _ejectaRenderer!.DrawInFront(ejecta, view, proj, _sectorLighting, vfxNear, vfxFar, vfxOccluder, _softContext);
                if (newFire) rings?.DrawNear(view, proj);
                PassMarks.Done("ring near");

                DrawCrystalLance(me, myPose, cameraEye, view, proj, gameTime, hdr);   // P1164

                // P364 — the projectile-impact spark (native AddHullHit debris
                // bits, thinggeo.cpp:1324-1345). Under the Gate, drain the hits
                // the world buffered this frame (TakeNewHullHits) keeping only
                // those in the local ship's own sector (the same cluster gate as
                // explosions); then emit the native two-bit pair per hit at the
                // real impact point/normal, age every live bit, and draw them
                // additively on top of the scene. Runs on the render thread after
                // the explosions so a killing blast + the spark that caused it
                // both show; each drained hit is emitted exactly once.
                foreach (var hit in _pendingHullHits)
                {
                    // P463 — a shield-absorbed strike spawns NO hull spark
                    // (native AddHullHit is hull-or-worse only, projectileIGC.cpp:193);
                    // it is the P463b shield-flare signal instead. Only the absorbed
                    // flag being clear warrants the debris bits here.
                    if (hit.AbsorbedByShield) { ReadyHullHitLook(hit); continue; }
                    if (AddHullHitLook(hit, me, cameraEye, view, proj)) continue;   // HH1
                    float hitRadius = hit.Radius > 0f
                        ? hit.Radius
                        : Rendering.HullHitSparkParticles.ShipRadiusDefault;
                    EmitHullHit(hit, hitRadius);
                }
                FollowHullHits(me);
                _drawHullHitViews.Clear();
                _drawHullHitViews.AddRange(_hullHitParticles.Enumerate());
                _drawHullHitFlashes.Clear();
                _drawHullHitFlashes.AddRange(_hullHitParticles.EnumerateFlashes());
                _hullHitSparkRenderer.Draw(_drawHullHitViews, _drawHullHitFlashes, cameraEye, view, proj, _classicEffects ? null : _sectorLighting);
                DrawHullHitLook(me, cameraEye, view, proj);   // HH1
                AddRockBlasts(_sceneExplosions, nowLocalMs);   // IB1
                DrawRockHits(cameraEye, view, proj);

                // P463b / NG2 — shield flares (native ThingGeo::AddFlare,
                // thinggeo.cpp:1243-1311). One per SHIELD_FLARE(222), on ships whose
                // hull is drawn this frame; native keeps them in the ship's own
                // geometry, so they follow it and are hidden with it. A second VR eye
                // redraws the same frame and must not add them again.
                if (!VrRepeatPass)
                    foreach (var hit in _pendingShieldFlares)
                    {
                        if (DrawnHull(hit.ShipId, me) is not { } struck || struck.HullId != hit.HullId) continue;
                        float length = HullLength(struck.HullId);
                        float shieldRadius = length > 0f ? 0.5f * length : Rendering.ShieldFlareParticles.ShipRadiusDefault;
                        var (ellipse, meshRadius) = ResolveShieldEllipse(struck.HullId, shieldRadius);
                        _shieldFlareParticles.Emit(hit.ShipId, struck.Center, struck.Orientation,
                            struck.Center + hit.Offset, ellipse, shieldRadius, meshRadius, struck.HullId);
                    }
                FollowShieldFlares(me);
                _drawShieldFlares.Clear();
                _shieldFlareParticles.CopyTo(_drawShieldFlares);
                if (!DrawShieldHitLook(me, cameraEye, view, proj))   // FX3
                    _shieldFlareRenderer.Draw(_drawShieldFlares, cameraEye, view, proj);

                DrawSunVeil(view, proj);   // SU1 — last in the scene, before the output passes; the HUD comes after them

                // P547 — bloom composite: bright-pass → blur → additive over the
                // FINAL target (backbuffer or the capture target), then the
                // radar + HUD + SpriteBatch overlays below draw on top of it so
                // they never bloom. When bloom is off nothing here runs.
                // P984 — on the HDR path the composite lands in a FLOAT target
                // (the HdrCompositeRT, or FSR's bloomed target) and the single
                // output transform below is what reaches the final target; the
                // HUD still draws after that, so it is never graded.
                if (!VrRepeatPass) _gpuTimer?.Stop();
                if (!VrRepeatPass) _gpuTimer?.Start(_frameTelemetry!.FrameId, post: true);
                if (!VrRepeatPass) _frameTelemetry?.BeginPost();
                RenderTarget2D? finalTarget = VrSceneDestination(flat);
                if (!VrEyePass) _sceneAntialiasing.Resolve(finalTarget, fsr || bloom || hdr);
                Texture2D? upscaleSource = sceneRt;
                if (bloom && _post is { BloomReady: true })
                {
                    RenderTarget2D? compositeTarget = fsr ? _fsr!.Bloomed
                        : (hdr ? _post.HdrCompositeRT : finalTarget);
                    GraphicsDevice.SetRenderTarget(compositeTarget);
                    _post.Bloom!.Render(sceneRt!);
                    if (fsr) upscaleSource = _fsr!.Bloomed;
                    else if (hdr) upscaleSource = _post.HdrCompositeRT;
                }
                if (fsr)
                {
                    _fsr!.Render(upscaleSource!, hdr ? null : finalTarget, _upscaling.Sharpness, hdr);
                    if (hdr) upscaleSource = _fsr!.HdrUpscaled;
                }
                if (outputTransform) _post!.Final!.Render(upscaleSource!, finalTarget, _grade);
                if (!VrRepeatPass) _frameTelemetry?.EndPost();
                if (!VrRepeatPass) _gpuTimer?.Stop();
                }
                EndVrScenePasses(vrCentre, ref view, ref proj, ref cameraEye);
                AfterScene(endPicture);   // FS1

                // P250 — local current-sector tactical radar. Drawn here (inside
                // the camera block, so view/proj/cameraEye are live) over the 3D
                // scene; the P211 HUD gauges render on top of it afterwards. It
                // only ever appears when the player has a ship + camera, which is
                // exactly when a local tactical picture is wanted.
                // P580 — suppressed while the director is recording (clean b-roll).
                DrawCommandGrid(view, proj, cameraEye);
                // P945 — the docked hangar screen is a full native screen: native
                // sets the radar LOD to none in vmHangar (WinTrek.cpp:6719) and
                // raises ofInHangar (:6836), so the flight HUD yields to it.
                if (!_directorActive && !_nativeHangarScreen)
                    DrawRadar(view, proj, cameraEye, gameTime.TotalGameTime.TotalSeconds);
                AimDirectorHud(view, proj, cameraEye);   // DH1
                GatherVrHudMarkers(view, proj, cameraEye, gameTime.TotalGameTime.TotalSeconds);   // VR (Game1.VrHud.cs)

                // P576-B — the aleph destination-glimpse composites AFTER the
                // opaque scene (the warp funnels) so it shows inside each funnel
                // centre rather than being hidden behind the funnel geometry.
                // Drawn here, inside the camera block, so view/proj/cameraEye are
                // live; default OFF (--aleph-glimpse on).
                if (_alephGlimpse && AlephLookShape.Of(_visuals) == AlephLook.Classic && !_vrEyesDrawn && _frame.Sky is { } gdc)
                {
                    DrawAlephGlimpses(view, proj, cameraEye, gdc);
                }
                // MA027 — over the finished scene, under every contact mark and the HUD.
                DrawCockpitInterior(me, myPose, view, proj, cameraEye);
            }
            else
            {
                HoldEndPicture();   // FS1
                _cockpitInterior?.Reset();
                _cockpitDisplay?.Forget();
            }

            // 2D HUD overlay on top of the 3D scene (P211). P945 — replaced by
            // the hidden HUD model while the native hangar screen is up (the
            // chat log below still uses the model, exactly like the spectating
            // path).
            var hudModel = _nativeHangarScreen
                ? HudModelAdapter.Create(null, _cameraMode, hidden: true)
                : DrawHud();
            ActiveHud.DrawCommand(hudModel);

            // P501 — semi-transparent touch sticks + buttons, above the HUD but
            // beneath the starmap/chat overlays. Skipped internally when no touch
            // or a gamepad is connected.
            DrawTouchOverlay();

            // P249+P360 — whole-mission starmap / persistent mini-map, over the
            // HUD but beneath the chat overlay so typed text stays readable.
            // ALWAYS drawn in normal flight (no toggle key needed): a compact
            // corner mini-map by default, the full centered pane when Tab
            // expands it. DrawStarmap() internally picks the view from
            // _minimapExpanded.
        // P580 — the director is a clean recording view: suppress the starmap /
        // mini-map pane (and the radar above) while it is active. DrawStarmap()
        // internally picks the view from _minimapExpanded.
        if (!_directorActive && !_nativeHangarScreen)
        {
            if (!_dockedActive) DrawAiLines();   // CH1 — a part of the view: the large map, the quick chat and the pages lie over them
            _drawFrameMap?.Invoke();
        }

        // Classic's chat/cargo/parts phase stays above the starmap. Modern
        // already composes these groups in its main HUD pass.
        if (!_directorActive) ActiveHud.DrawConsole(hudModel);
        DrawDirectorHud();   // DH1
        DrawFlightCaptions(hudModel);   // MA-016 (Game1.VoiceCaptions.cs)

        // P759 — the runtime LOD slider overlay (native TK_ToggleLODSlider /
        // m_pwrapImageLOD). A compact horizontal bar, drawn only while toggled
        // on and in flight.
        if (!_directorActive && _lodControl.Visible)
            DrawLodSlider();

            // P217 — the quick-chat voice-macro menu, on top of the chat log
            // (itself above the HUD). Only drawn while a menu level is open.
            BeginPagesBelowBar();
            if (_qcMenuOpen && _qcMenuNode is { } qn && _qcMenuPath.Count > 0 && !DrawNativeQuickChat(qn))   // CH1
                ActiveScreen.DrawPanel(Rendering.Screens.PanelScreenFrames.QuickChatFrame(
                    qn, _qcMenuPath, GraphicsDevice.Viewport, _hudSmall));
        }
        EndPagesBelowBar();

        // The hangar is the backdrop; console panes and popups belong above
        // it (native backdrop/console image layers, WinTrek.cpp:3224-3229).
        DrawHangarControls();
        DrawHangarCaptions();   // MA-016
        DrawAiLines();   // over the hangar
        BeginPagesBelowBar();

        // P752c — the game-over result panel replaces the in-flight UI, so every
        // in-flight pane (scoreboard / pilot info / briefing / team pane) must be
        // hidden while it is up — their translucent panels otherwise show
        // through the game-over panel's edges. The game-over draw below uses the
        // exact same condition.
        bool gameOverUp = GameOverUp;

        // P265 — B scoreboard overlay: the real in-mission roster (name / side /
        // kills / deaths) from ClientWorld.ScoreRoster. Drawn as a compact panel
        // in the flying state (it is mission data); independent flag from the
        // starmap/help flags, so closing it restores the prior view.
        if (_state == ClientState.Flying && _scoreboardVisible && !gameOverUp)
        {
            var rows = _scoreRows;
            string? self = _scoreSelf;
            // P1042c — the leaderboard goes through the boundary: the frame carries the
            // renderer's own panel/column/row geometry, so the Jet chrome frames exactly the
            // bands the roster paints (draw == hit).
            var vp = GraphicsDevice.Viewport;
            var geo = Rendering.ScoreboardLayout.Layout(rows, s => _hudSmall.MeasureString(s).X,
                vp.Width, vp.Height);
            var rowBands = new RectangleF[rows.Count];
            float bandY = geo.HeaderY + geo.RowHeight;
            for (int i = 0; i < rowBands.Length; i++)
            {
                rowBands[i] = new RectangleF(geo.Panel.X + 8f, bandY, geo.Panel.Width - 16f, geo.RowHeight);
                bandY += geo.RowHeight;
            }
            ActiveScreen.DrawScoreboard(new ScoreboardFrame(vp, rows, self,
                new RectangleF(geo.Panel.X, geo.Panel.Y, geo.Panel.Width, geo.Panel.Height),
                new RectangleF(geo.Panel.X + 8f, geo.HeaderY, geo.Panel.Width - 16f, geo.RowHeight),
                rowBands, null, new ScreenInks(Color.White, Color.White, Color.Gray, Color.Orange)));
        }

        // P275 — P Pilot Info overlay: the local player's OWN live stats (rank,
        // kills, deaths, ejections — P774b: the roster fields with a native
        // in-mission source) extracted from the same derived roster as the
        // scoreboard (P774: PLAYERINFO + KILL_SHIP, no 209), with their rank
        // NAME resolved from the RANK_INFO(13) table. Independent flag from the
        // scoreboard, so both can be open at once; drawn only while flying.
        if (_state == ClientState.Flying && _pilotInfoVisible && !gameOverUp)
        {
            var info = _framePilot;
            // P761 — the profile-description section rides the same panel (the
            // applied text / live draft + apply hint).
            _pilotInfoRenderer.Draw(GraphicsDevice.Viewport, info, _pilotProfile);
        }

        // P271 — mission-briefing popup (pre-launch): the dismissible briefing
        // panel showing the real SET_BRIEFING_TEXT(9) body + the live "Mission
        // starts in Ns" countdown. Drawn above the HUD/starmap/chat/scoreboard so
        // the briefing is legible during the pre-launch "black screen" moment;
        // below the help keymap and game-over result. Title and body are both the
        // real starting-cluster name the server sends (P121 sends only that one
        // location string with FGenerateCivBriefing=true, so there is no separate
        // mission-title field to draw). Dismissed by Enter/Esc or auto-closed
        // when the countdown expires (IsBriefingVisible).
        // P761b — the briefing yields to the two screens that replace the whole
        // view in native: the character sheet (CharInfoScreen) and the team pane
        // (teampane). The port draws those as overlays, so an armed briefing
        // would show through them (and cover the sheet). Hidden, not dismissed:
        // the briefing state and its countdown are untouched and it reappears
        // when the pane closes, exactly as native's pre-launch briefing survives
        // a trip through a full-screen pane.
        bool paneReplacesBriefing = _pilotInfoVisible || _teamPaneVisible;
        if (_state == ClientState.Flying && !gameOverUp && !paneReplacesBriefing
            && _frameBriefingVisible)
        {
            // P759b — when the join-sync carried MISSION_BRIEFING_INFO(996), build
            // the native briefing from the artwork's missionbrief.mdl civ strings
            // (teamscreen.cpp:732-826); when the mdl/artwork is unavailable, fall
            // back to the pre-P759 rendering (the raw starting-cluster name).
            int? brRemaining = _briefRemaining;
            if (_frameBriefing is { } briefing)
            {
                try
                {
                    // Native picks the tip once when the popup is built (GetMissionTip):
                    // build once per briefing, not every frame.
                    if (!ReferenceEquals(_builtBriefingFor, briefing))
                    {
                        _builtBriefing = Rendering.MissionBriefingGenerator.Build(briefing);
                        _builtBriefingFor = briefing;
                    }
                    var (title, objective, body) = _builtBriefing;
                    if (!DrawNativeBriefing(title, objective, body, brRemaining))   // CH1
                        ActiveScreen.DrawPanel(Rendering.Screens.PanelScreenFrames.BriefingFrame(
                            title, body, brRemaining, objective, GraphicsDevice.Viewport, _hudSmall, _hudBig));
                }
                catch (Exception ex) when (ex is ExternalResourceUnavailableException or IOException
                    or InvalidDataException or KeyNotFoundException)
                {
                    string briefText = _frameBriefText;
                    ActiveScreen.DrawPanel(Rendering.Screens.PanelScreenFrames.BriefingFrame(
                        briefText, briefText, brRemaining, "", GraphicsDevice.Viewport, _hudSmall, _hudBig));
                }
            }
            else if (!DrawNativeBriefing(_frameBriefText, "", _frameBriefText, brRemaining))   // CH1
            {
                string briefText = _frameBriefText;
                ActiveScreen.DrawPanel(Rendering.Screens.PanelScreenFrames.BriefingFrame(
                    briefText, briefText, brRemaining, "", GraphicsDevice.Viewport, _hudSmall, _hudBig));
            }
        }

        // P257 — H keybinding-reference overlay, drawn TOP-MOST over every
        // other overlay (HUD, starmap, chat) so it is fully legible as the
        // reference panel the player consults briefly; it covers in both the
        // lobby and flying states. Because it is an independent flag, closing
        // it reveals the previous overlays exactly as they were.

        // P625 — the Controls (rebind) popup is drawn after the docked / hangar /
        // menu panes below, so F6 stays legible while docked (P941: the layout
        // preset must be selectable from the hangar too). See the draw call after
        // DrawHangarQuitConfirmation().

        // P577 — the in-game Credits/Licences screen, drawn top-most (F12).
        if (_creditsVisible && !DrawNativeCredits())   // CH1
        {
            using var page = PageScale();   // LA1
            _creditsOverlayRenderer.Draw(PageViewport);
        }

        // P268/P273 — the docked/hangar screen, drawn top-most as the docked
        // replacement view (a fullscreen dark panel covers the stationary ship's
        // cockpit scene). Only present while the local ship is actually docked.
        // Its P273 sub-view is the teleport pane (board a teammate's turret /
        // teleport to a station); otherwise the P268 hangar loadout shows.
        if (_state == ClientState.Flying && _investActive && _investDefs is not null)
        {
            // P487 — the investment pane sub-view (native PurchasesPaneImpl),
            // drawn in the same docked-panel style as the teleport/hangar views.
            // P495 — reuses the model RefreshInvestState built this frame (so the
            // radar build-spot highlight and the list agree), with a fallback
            // build in case DrawRadar's camera block didn't run.
            var invModel = _investModel!;
            if (!DrawNativeInvestments(invModel))   // CH1
            {
                var invRows = Rendering.InvestmentLayout.Build(invModel).ToList();
                invRows.Insert(2, Rendering.ShopLayout.Row.Of(Rendering.ShopLayout.Kind.Hint,
                        _fundingStatus));
                _dockedScreenRenderer.Draw(GraphicsDevice.Viewport, invRows, Rendering.InvestmentLayout.Detail(invModel), money: _frameMoney,
                    backdropAlpha: Rendering.DockedScreenRenderer.InvestBackdropAlpha,
                    footerHeight: _dockedActive ? 84f : 0f, splitDetailPanels: true,
                    creditBox: _hudNativeTextures?.CreditBox, nativeMoneyPanel: true);
            }
        }
        else if (_state == ClientState.Flying && _dockedActive && !CommandCameraActive && _teleportActive && _teleportModel is { } telPane)
        {
            if (!DrawNativeTeleport(telPane))   // CH1
                _dockedScreenRenderer.Draw(GraphicsDevice.Viewport, Rendering.TeleportLayout.Build(telPane), money: _frameMoney, footerHeight: 84f);
        }
        else if (Rendering.LoadoutV2Presentation.UseV2(_visuals, DockedLoadoutView) && _shopModel is { } v2Shop)
        {
            DrawLoadoutV2(gameTime, v2Shop);
        }
        else if (DockedLoadoutView && _shopModel is { } dockShop)
        {
            // P519 — render the effective hull's real in-game model orbiting
            // behind the panes at native cmExternalOrbit rates; the translucent
            // panes overlay it so the UI stays readable over the moving preview.
            DrawDockedHullPreview(gameTime, dockShop);
            var shopRows = Rendering.ShopLayout.Build(dockShop);
            // P276 — right-side part-info / connector-compat panel for the
            // currently-highlighted shop row (real stats + fits/no-fit).
            var detailRows = Rendering.PartInfoLayout.Build(dockShop);
            // P1042 — the legacy docked shop is chrome too: the same frame the V2 path
            // uses, with its own rows and the resolved rectangles the docked renderer
            // measures. Classic/Modern forward the untouched drawing.
            ActiveScreen.DrawLoadout(new LoadoutScreenFrame(GraphicsDevice.Viewport,
                shopRows, detailRows, _frameMoney, 0.62f, 84f, false, null, false,
                null, null, _hudSettings.Style, null, null, LoadoutScreenInks));
        }

        // P803 — the loadout screen's board-state text (native BoardTextImage /
        // InTurretPaneImage, dialog.mdl:2104-2112 + :5431-5433, ofInLoadout):
        // a boarded player's loadout view names whose ship they are aboard —
        // "Observer of X" (state 1) / "Turret of X" + the in-turret badge
        // (state 2), in the viewer's side colour like native mySideColor.
        // P945 — both artefacts belong to the LOADOUT screen (ofInLoadout); the
        // hangar screen shows only the native hangarinturretbmp badge, drawn by
        // HangarScreenRenderer at its authored point (hangar.mdl:74-80, :102).
        if (DockedLoadoutView && _frameBoard is { } board)
        {
            var side = _boardColor;
            float k = GraphicsDevice.Viewport.Height / 1080f;
            _dockedScreenRenderer.DrawBoardText(
                new Vector2(GraphicsDevice.Viewport.Width / 2f - 362f * k,
                            GraphicsDevice.Viewport.Height / 2f - 20f * k),
                board.State, board.Carrier, side);
        }

        DrawConsolePanes();
        // P639 — Ctrl+T Team Pane: the full-roster screen (every side's pilots
        // with rank name, ship status, kills/deaths, plus money / active-ballot
        // footer). Built from the same ScoreRoster + RankTable as the scoreboard
        // plus the live ship entity table flattened to name→ShipBrief. Shown
        // while flying, independent of the scoreboard/pilot-info flags.
        if (_state == ClientState.Flying && _teamPaneVisible && !gameOverUp && !DrawNativeTeam())   // CH1
        {
            var lines = _teamLines;
            // P1042c — the full-roster team pane goes through the boundary (its Fit rule is
            // applied by the frame builder, so the drawn strings stay identical).
            ActiveScreen.DrawPanel(Rendering.Screens.PanelScreenFrames.TeamPaneFrame(
                lines, GraphicsDevice.Viewport, _hudSmall, _hudBig,
                _consolePanes.Team == TeamConsoleSize.Mini));
        }

        if (_helpVisible)
        {
            using var page = PageScale();   // LA1
            _helpOverlayRenderer.Draw(PageViewport, _helpManual);
        }
        if ((_dockedActive || _investActive) && !LocalSpectating && !SpectatorCameraActive && !_hideHud && !_hudHidden && !_directorActive)
        {
            _hudRenderer.DrawDockedObjectives(_frameObjectives, GraphicsDevice.Viewport);
        }
        DrawFirstFlightPrompt();
        EndPagesBelowBar();
        DrawWingMenu();   // CB2 — belongs to the command bar at the foot
        BeginPagesBelowBar();
        DrawMainMenu();
        DrawHangarQuitConfirmation();

        // P625/P941 — the Controls (rebind) popup, top-most over the docked /
        // hangar / menu panes so the layout preset is reachable from the hangar
        // as well as in flight (it hides the help overlay on open).
        DrawKeyBindingOverlay();
        EndPagesBelowBar();
        DrawRecordingSign();
        BeginPagesBelowBar();

        // P262 — game-over result screen, drawn above EVERYTHING (even the help
        // keymap) so it is unmissable: the "why did everything stop" answer.
        // Shows only once the real GAME_OVER(62) wire message has arrived
        // (world.GameOverResult), resolving its real winner/reason via
        // GameOverPanelInfo. The local player's own side (MySideId) decides the
        // victorious/defeated/draw title; all text is real wire data.
        if (gameOverUp && _frame.Result is { } go)
        {
            CaptureSessionPerformance();
            var info = Rendering.GameOverPanelInfo.From(go, _frame.Identity.Side);
            var tables = _frame.BuildTables(_gameOverSideSort, _gameOverPlayerSort, OwnResultName());
            _gameOverScreenRenderer.OfferNewMatch = NewMatchOffered();
            if (!DrawNativeGameOver(info, tables, go.EjectPods))   // CH1
            {
                // P1042c — the game-over screen goes through the boundary; the two result
                // tables stay content and Jet frames the panel + the header bands the renderer
                // itself reports (the same rects its pointer sorts on).
                using var page = PageScale();
                var govp = PageViewport;
                ActiveScreen.DrawGameOver(new GameOverScreenFrame(govp, info, tables,
                    _frame.Countdown,
                    _perfPanelShown ? _perfPanel : null,
                    new RectangleF((govp.Width - MathF.Min(govp.Width * 0.94f, 1240f)) / 2f,
                        (govp.Height - MathF.Min(govp.Height * 0.94f, 760f)) / 2f,
                        MathF.Min(govp.Width * 0.94f, 1240f), MathF.Min(govp.Height * 0.94f, 760f)),
                    new ScreenInks(Color.White, Color.White, Color.Gray, Color.Orange)));
            }
        }

        EndPagesBelowBar();
        DrawRewatchBar();   // MA-039 — over the result too, so it can always be closed

        // P306 — end of frame: if this render was a capture frame, restore the
        // backbuffer target and, at ≤ maxFps, persist the frame + timing. The
        // render-FPS counters accrue every capture render (independent of the
        // PNG write) so disk IO never perturbs the FPS measurement.
        if (capThis && _capActive)
        {
            GraphicsDevice.SetRenderTarget(null);
            _capRenderFrames++;
            double wall = _capClock.Elapsed.TotalSeconds;
            double writeInterval = 1.0 / Math.Max(1.0, _captureSpec!.MaxFps);
            if (wall - _capLastWrite >= writeInterval && _capFrame < _captureSpec.MaxFrames
                && _capSaver is { } saver && _capPixels is { } px && _capTarget is { } tgt)
            {
                _capLastWrite = wall;
                string fn = Path.Combine(_capDir, $"frame_{_capFrame:D6}.png");
                // Async: GetData (GPU readback) on the render thread, PNG encode on the worker.
                if (saver.EnqueueFromTarget(tgt, px, fn))
                {
                    _capWriteTimes.Add(wall);
                    _capFrame++;
                    if (_capFrame % 25 == 0 || _capFrame == 1)
                        Console.WriteLine($"[capture] wrote {fn} (t={wall:0.000}s writes={_capFrame})");
                }
            }
            if (wall >= _captureSpec.DurationSeconds || _capFrame >= _captureSpec.MaxFrames)
                FinishCapture();
        }

        // A stereo frame has its HUD image bound here; its captures wait for the
        // window's own picture, the mirror of the left eye (EndDraw).
        KeepReconnectPicture();   // MA-018
        DrawQuickPlayNotice();
        DrawInfectionNotice();   // P1170
        DrawBombRunPopup();   // BM1
        if (!_vrEyesDrawn) FlushFrameCaptures();

        DrawSkirmishStatus();
        DrawSpectatorSectorMap();
        CaptureSkirmishProof();
        DrawBenchmark();
        base.Draw(gameTime);
    }

    /// <summary>The captures asked for during the frame, read from the finished
    /// back buffer.</summary>
    private void FlushFrameCaptures()
    {
        // P417 — end of frame: if a screenshot was requested this frame (F11
        // key, latched in UpdateFlying), capture the now-completed backbuffer to
        // a timestamped PNG (native TK_ScrnShot). Done here — after every draw
        // pass but before Present — so the saved frame is the real rendered one.
        // Purely client-side render-target capture; no wire/server dependency.
        if (_screenshotRequested)
        {
            _screenshotRequested = false;
            try
            {
                string path = Capture.ScreenShot.CaptureBackbuffer(GraphicsDevice);
                Console.WriteLine($"[monogame] screenshot saved: {path}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[monogame] screenshot FAILED: {ex.Message}");
            }
        }

        // P572 — a live-proof autoshot is queued: write the named, valid PNG
        // (SaveAsPng, not the P566 bad-CRC encoder) from this completed frame.
        FlushScheduledAutoshot();
    }

    /// <summary>
    /// P585/P862b — lens-flare occlusion test: is the aleph funnel centre at screen
    /// position <paramref name="sx"/>,<paramref name="sy"/> (top-left origin) hidden
    /// behind opaque geometry? Sampled from the P547 linear-depth target and compared
    /// against the aleph's own view depth (<paramref name="viewDepth"/>), both in
    /// normalized [0,1] units (<see cref="Rendering.LinearDepth"/>). The readback
    /// itself is <see cref="Rendering.FlareOcclusionProbe"/>'s: by default a GPU query
    /// submitted at the START of the next frame, against the depth that frame's pass
    /// has not yet overwritten, and polled until it is ready (FO1); P862b and P585 read
    /// the pixel back synchronously. When the depth pass
    /// did not run (soft particles off) there is no trustworthy depth, so the flare
    /// is treated as unoccluded.
    /// </summary>
    private bool TransitFlareOccluded(short warpId, int sx, int sy, float viewDepth)
    {
        var depth = _post?.DepthRT;
        if (depth is null || _softContext is null)
            return false;                                  // no fresh depth
        float alephNorm = Rendering.LinearDepth.Normalize(viewDepth,
            Rendering.LinearDepth.DefaultNear, _flightDepthFar);
        return _flareOcclusion.Query(warpId, sx, sy, alephNorm,
            depth.Width, depth.Height, GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
    }

    /// <summary>FO1 — build the flare occlusion probe. Runs after the post-processor
    /// exists, because the async arm borrows its SoftParticle effect and depth target.</summary>
    private void InitializeFlareOcclusion()
    {
        var mode = Rendering.FlareOcclusionProbe.ParseMode(
            System.Environment.GetEnvironmentVariable("ALLEGIANCE_FLARE_OCCLUSION"));
        string? unavailable = null;
        if (mode == Rendering.FlareOcclusionMode.Async && _post is not null)
        {
            _flareQueries = Rendering.FlareDepthQueries.TryCreate(GraphicsDevice,
                _shaders?.Load("Content/Shaders/SoftParticle.ogl.mgfxo"), () => _post?.DepthRT, out unavailable);
            // Never fall back to a synchronous read: no test means the flare draws.
            if (_flareQueries is null) mode = Rendering.FlareOcclusionMode.Off;
        }
        _flareOcclusion = new Rendering.FlareOcclusionProbe(mode, ReadSceneDepthForFlare, _flareQueries);
        Console.WriteLine("[client] transit flare occlusion: " + mode switch
        {
            Rendering.FlareOcclusionMode.Async => "async — GPU occlusion queries, never waits (FO1)",
            Rendering.FlareOcclusionMode.Deferred => "deferred — synchronous read of last frame's linear depth (P862b A/B arm)",
            Rendering.FlareOcclusionMode.Blocking => "BLOCKING in-frame readback (P585 A/B arm)",
            _ => $"OFF — flares never occluded ({unavailable ?? "ALLEGIANCE_FLARE_OCCLUSION=off"})",
        });
    }

    /// <summary>P862b — the flare occlusion probe's synchronous readback (deferred and
    /// blocking arms): a rectangle of the
    /// P547 linear-depth target (<c>null</c> when there is no depth target).</summary>
    private Color[]? ReadSceneDepthForFlare(Rectangle rect)
    {
        var depth = _post?.DepthRT;
        if (depth is null || rect.Width <= 0 || rect.Height <= 0) return null;
        var pixels = new Color[rect.Width * rect.Height];
        depth.GetData(0, rect, pixels, 0, pixels.Length);
        return pixels;
    }

    /// <summary>P862b — the sky-tier renderer the frame draws with; the aleph glimpse
    /// renders its destination skies through the SAME instance so the art it shows is
    /// the art the sector already has resident (no second 2048² planet decode).</summary>
    private Rendering.ISkyRenderer ActiveSkyTier()
        => ProceduralSkyOn ? _proceduralSky! :
           string.Equals(_skyTier, "hd", StringComparison.OrdinalIgnoreCase) ? _hdSky
         : string.Equals(_skyTier, "black", StringComparison.OrdinalIgnoreCase) ? _blackSky
         : _nativeSky;

    /// <summary>
    /// P547 — the linear-depth pass body: re-render the opaque scene geometry
    /// (ships, asteroids, stations — the exact models/matrices the color pass
    /// used this frame, gathered in the ship/asteroid/station loops) into the
    /// depth target with LinearDepth.fx, so the soft-particle smoke can fade at
    /// hull/rock/station intersections. No-op if the depth effect is missing.
    /// </summary>
    private void DrawSceneDepth(Matrix view, Matrix projection, Vector3 cameraEye, float near, float far, bool trueDepth)
    {
        var depthEffect = _post?.LinearDepthEffect;
        if (depthEffect is null) return;
        foreach (var (model, world, scale) in _drawShipDepth)
            _shipRenderer.DrawDepth(model, world, view, projection, scale, depthEffect, near, far, trueDepth);
        foreach (var (geo, world, scale, modelStem) in _drawNativeShipDepth)   // P566
            _nativeShipRenderer.DrawDepth(geo, world, view, projection, scale, depthEffect, near, far, trueDepth, modelStem);
        foreach (var rock in _drawRookDepth) DrawRockDepth(rock, view, projection, depthEffect, near, far, trueDepth);
        foreach (var station in _drawStationDepth) DrawStationDepth(station, view, projection, depthEffect, near, far, trueDepth);
        if (trueDepth) DrawProbeDepth(cameraEye, view, projection, depthEffect, near, far);   // NL1
    }

    private void DrawRockDepth(in (Matrix World, int Variant, Matrix NativeWorld, float NativeScale, string ModelStem, Rendering.RockDetail Detail) rock,
        Matrix view, Matrix projection, Effect depthEffect, float near, float far, bool trueDepth)
    {
        var (world, variant, nativeWorld, nativeScale, modelStem, detail) = rock;
        // P567 — the depth pass draws a rock from its native .mdl mesh with the
        // same raw-winding culling as the color pass (CullCounterClockwiseFace),
        // falling back to the imported variant (then procedural) as the color
        // pass does, so the soft-particle depth silhouette always matches.
        var nativeGeo = _asteroidsNative ? _nativeAsteroidRenderer.GeometryFor(modelStem) : null;
        if (nativeGeo is not null)
            _nativeAsteroidRenderer.DrawDepth(nativeGeo, nativeWorld, view, projection, nativeScale, depthEffect, near, far, trueDepth, modelStem, detail);
        else
            _asteroidRenderers[variant].DrawDepth(world, view, projection, depthEffect, near, far, trueDepth);
    }

    private void DrawStationDepth(in (Matrix World, Matrix NativeWorld, float NativeScale, string? ModelStem) station,
        Matrix view, Matrix projection, Effect depthEffect, float near, float far, bool trueDepth)
    {
        var (world, nativeWorld, nativeScale, modelStem) = station;
        // P564 — the depth pass draws a station from its native .mdl mesh with the
        // same raw-winding culling as the colour pass, falling back to the
        // procedural placeholder as the colour pass does, so the soft-particle
        // depth silhouette always matches what the player sees.
        if (!string.IsNullOrEmpty(modelStem) && _nativeStationRenderer.MeshFor(modelStem) is { } ng)
            _nativeStationRenderer.DrawDepth(ng, nativeWorld, view, projection, nativeScale, depthEffect, near, far, trueDepth, modelStem);
        else
            _stationRenderer.DrawDepth(world, view, projection, depthEffect, near, far, trueDepth);
    }

    /// <summary>P628 — is this ship currently in the FAR tier (hysteresis-gated)?
    /// Used to skip the model depth silhouette for distant sprite ships
    /// (trails and ribbons are drawn at every distance).</summary>
    private bool IsFarLod(short id)
        => _shipLodFar.TryGetValue(id, out var f) && f;

    /// <summary>
    /// P559 — gather the opaque scene geometry (ships, asteroids, stations) into
    /// the draw lists ONCE per frame, before the linear-depth pass. Running this
    /// before the color pass lets the depth pass render into its own target
    /// first and the color pass then draw into the (never-switched-away-from)
    /// color target, so ships/asteroids/stations survive the frame (P547's
    /// mid-frame target switch wiped them). The per-rock spins are stepped here
    /// exactly once per frame from the <b>game clock</b> (P1005,
    /// <see cref="Rendering.AsteroidSpinClock"/>), so the linear-depth pass, the
    /// color pass and the HUD target preview all read byte-identical world
    /// matrices — a second pass in the same frame gets a 0 step, never a second
    /// advance of the same rocks.
    /// </summary>
    private void PrepareSceneGeometry(short me, Vector3 cameraEye)
    {
        // P1005 — a new world is a new set of native models (reset nukes every
        // cluster, Igc/missionigc.cpp:3804-3828), so each rock starts from its wire
        // base orientation again instead of inheriting the retired match's phase
        // (rotation reuses the same static map, hence the same AsteroidIds — P884).
        if (_asteroidSpinGeneration != _frame.Identity.Generation)
        {
            _asteroidSpinGeneration = _frame.Identity.Generation;
            _asteroidSpins.Clear();
            _rockDetails.Clear();
            _asteroidSpinClock.Reset();
            // SS1 — a new mission reuses station ids; forget their damage records
            // so a stale side cannot read as a capture on the match's first frame.
            _stationDamageVents.Reset();
            _stationDamageEmitters.Clear();
            _shipWear.Reset();
            _stationWear.Reset();
        }

        // P1005 — the rocks' sim-second step for this frame: the delta of the game
        // clock (TiDi-scaled, native's mission clock — see AsteroidSpinClock), so a
        // render pass can never advance a rock twice and a slowed world slows the
        // rocks with it. A recorded-wire replay stamps the world from its own frame
        // counter (Game1.Draw), so the rocks ride the replay clock instead of wall
        // time there.
        // HS1 — live, the angle is the server's instead: seconds since the rock's export on the
        // server's clock (ClientWorld.AsteroidSpinSeconds), or it is not hit where it is drawn.
        bool replaying = _benchReplay is not null;
        float spinDtSec = _asteroidSpinClock.Advance(_benchReplay is { } replay ? replay.Frame / 60.0 : _gameSeconds);

        // Reset this frame's depth-gather lists (they were previously cleared
        // in the color pass header) so each frame re-collects exactly its own
        // geometry.
        _drawShipDepth.Clear();
        _drawRookDepth.Clear();
        _drawStationDepth.Clear();
        _drawNativeShipDepth.Clear();   // P566
        ClearSunCovers();   // SU1

        // Ships — mirror the color pass's skip-cockpit-own-hull rule; the color
        // loop re-derives the identical deterministic pose/world transform when
        // it draws. Null models (unknown hull) contribute no depth geometry, so
        // the depth silhouettes match exactly what the color pass can draw.
        foreach (var (id, pose) in _poses)
        {
            if (InsideHull(id, me)) continue;
            if (!_frame.DrawShips.Contains(id)) continue;
            // P628 — far-tier ships draw as sprites, not models: no depth
            // silhouette (their tiny point must not occlude soft smoke oddly).
            if (IsFarLod(id)) continue;
            var xnaPos = PoseConverter.ToXna(pose.Position);
            // P979 — the depth silhouette must match what the colour pass draws:
            // a ship the radial rule hides contributes no depth.
            if (OutsideRadialView(xnaPos, cameraEye,
                    _shipRadiusById.TryGetValue(id, out var depthRadius) ? depthRadius : 0f)) continue;
            var worldMat = PoseConverter.ToXnaWorldRelative(xnaPos, pose.Orientation, cameraEye);
            // P566 — native depth geometry (original .mdl at native scale); else the
            // Meshy content-model depth geometry, mirroring the color pass exactly.
            if (ShipsNativeFor(id)
                && _nativeShipRefById.TryGetValue(id, out var nref) && nref is not null
                && _nativeShipRenderer.MeshFor(nref.ModelStem!, nref.Look) is { } ngeo)
            {
                _drawNativeShipDepth.Add((ngeo, worldMat, nref.NativeScale, nref.ModelStem));
                if (CoversSun(id, xnaPos - cameraEye, depthRadius)) _sunShips.Add(_drawNativeShipDepth.Count - 1);
            }
            else
            {
                var shipModel = _shipModelById.TryGetValue(id, out var m) ? m : null;
                if (shipModel is null) continue;
                float scale = _shipScaleById.TryGetValue(id, out var s) && s > 0f ? s : 1f;
                _drawShipDepth.Add((shipModel, worldMat, scale));
                if (CoversSun(id, xnaPos - cameraEye, depthRadius)) _sunContentShips.Add(_drawShipDepth.Count - 1);
            }
        }

        // Asteroids — same sector-filter + one-time spin seeding as the color
        // pass, then advance each spin once and record the depth world matrix.
        _drawRooks.Clear();
        foreach (var (id, ast) in _frame.Asteroids)
        {
            var o = new Orientation();
            o.Set(Vec(ast.Forward), Vec(ast.Up));
            if (!_asteroidSpins.TryGetValue(id, out var spin))
            {
                spin = AsteroidSpin.FromWire(ast.Rotation);
                _asteroidSpins[id] = spin;
            }
            if (replaying) spin.Advance(spinDtSec);
            else spin.SetElapsed(_frame.AsteroidSpinSeconds.GetValueOrDefault(id));
            int variant = AsteroidRenderer.MeshVariantFor(ast.AsteroidId);
            var type = RockTextureFactory.Classify(ast.AabmCapabilities);
            // P567 — carry the rock's OWN native model/texture names (its
            // AsteroidDef, igc.h:1709-1720) so the native path renders each
            // rock from its own mesh, falling back to the imported variants.
            _drawRooks.Add((spin, Vec(ast.Position), o, ast.Radius, variant, type, ast.ModelName, ast.TextureName,
                RockDetailNow(id, ast.ModelName, ast.Radius, PoseConverter.ToXna(Vec(ast.Position)) - cameraEye)));
        }
        foreach (var (spin, rPos, rOri, rRadius, variant, _, modelStem, _, detail) in _drawRooks)
        {
            var rXnaPos = PoseConverter.ToXna(rPos);
            if (OutsideRadialView(rXnaPos, cameraEye, rRadius)) continue;   // P979 — depth matches colour
            var rRot = PoseConverter.ToXnaRotation(rOri);
            var spinAxis = new Vector3(spin.Axis.X, spin.Axis.Y, spin.Axis.Z);
            var spinRot = Matrix.CreateFromAxisAngle(spinAxis, spin.Angle);
            var rWorld = rRot * spinRot * Matrix.CreateScale(rRadius) * Matrix.CreateTranslation(rXnaPos - cameraEye);
            // P567 — the native path folds the radius into the native uniform scale
            // (radius/meshRadius), so its world carries NO CreateScale(rRadius) — the
            // mesh is scaled in local space by the native renderer before placement.
            var rWorldNoScale = rRot * spinRot * Matrix.CreateTranslation(rXnaPos - cameraEye);
            float meshRadius = _nativeAsteroidRenderer.MeshRadius(modelStem);
            float nativeScale = Rendering.NativeAsteroidResolver.ScaleForRadius(rRadius, meshRadius);
            _drawRookDepth.Add((rWorld, variant, rWorldNoScale, nativeScale, modelStem, detail));
            if (CoversSun(rXnaPos - cameraEye, rRadius)) _sunRocks.Add(_drawRookDepth.Count - 1);
        }

        // Stations — same sector-filter as the color pass; record the depth world.
        // P570 — gathered through Rendering.StationSceneGather, which deduplicates
        // by StationId so each station is drawn exactly once in the colour pass.
        _drawStations.Clear();
        _drawStations.AddRange(Rendering.StationSceneGather.ColourPass(_frame.Stations, _frame.Identity.Sector!.Value,
            ResolveStationRadius, ResolveStationModel));

        // SS1 — station damage smoke: native CstationIGC::ReceiveDamage calls
        // GetThingSite()->AddDamage(position2 - position1, m_hullFraction) while the
        // hull is above zero (stationIGC.cpp:184-196) — the same ThingSite stream
        // ships use (shipIGC.cpp:1308-1311, AddDamageParticles thinggeo.cpp:699-755).
        // Rebuilt every frame from the SAME drawn station set as the colour pass, so:
        // a destroyed station (gone from the snapshot, or hull 0) and a station the
        // camera does not draw contribute no emitter; a captured station keeps its
        // vents closed until a real hit (native CaptureStation sets the hull through
        // SetFraction, fsship.cpp:582 + stationIGC.h:295-299, which never opens
        // vents — see StationDamageVents); and a repaired hull closes vents through
        // the shared level table (DamageDebrisTracker, RemoveDamage
        // thinggeo.cpp:1384-1395). Velocity is zero — a station never moves.
        _stationDamageSources.Clear();
        foreach (var (sPos, sOri, sSide, sRadius, _, _, _, sId) in _drawStations)
        {
            var sXnaPos = PoseConverter.ToXna(sPos);
            if (OutsideBenchmarkView(sXnaPos, cameraEye, sRadius)) continue;   // not drawn
            if (OutsideRadialView(sXnaPos, cameraEye, sRadius)) continue;      // not drawn (P979)
            float hull = _frame.StationLive.TryGetValue(sId, out var live) ? live.HullFraction : 1f;
            _stationDamageSources.Add(new Rendering.StationDamageSource(sId, sSide, sPos, sOri, sRadius, hull));
        }
        Rendering.StationDamageEmitterGather.Fill(_stationDamageEmitters, _stationDamageVents, _stationDamageSources);
        // DW1 — the same vent counts drive the stations' wear; a station without an emitter has none open.
        _stationWear.BeginFrame();
        if (_visuals.IsOn(VisualFlags.StationDamageWearKey))
            foreach (var station in _stationDamageSources)
                _stationWear.Observe(station.StationId,
                    _stationDamageEmitters.TryGetValue(station.StationId, out var venting) ? venting.VentCount : 0,
                    _nowSeconds);

        foreach (var (sPos, sOri, _, sRadius, sModel, _, _, _) in _drawStations)
        {
            var sXnaPos = PoseConverter.ToXna(sPos);
            if (OutsideRadialView(sXnaPos, cameraEye, sRadius)) continue;   // P979 — depth matches colour
            var sRot = PoseConverter.ToXnaRotation(sOri);
            var sWorld = sRot * Matrix.CreateScale(sRadius) * Matrix.CreateTranslation(sXnaPos - cameraEye);
            // P564 — native station: carry the unscaled native world + scale + stem so
            // the depth pass draws the same real .mdl the colour pass does (the
            // renderer folds the native RY(π) flip + scale). Fallback keeps sWorld.
            Matrix nativeWorld = sWorld;
            float nativeScale = 1f;
            string? stem = null;
            if (!string.IsNullOrEmpty(sModel) && _nativeStationRenderer.MeshFor(sModel) is { } ng)
            {
                nativeWorld = sRot * Matrix.CreateTranslation(sXnaPos - cameraEye);
                nativeScale = Rendering.NativeStationResolver.ScaleForRadius(sRadius, ng.MeshRadius);
                stem = sModel;
            }
            _drawStationDepth.Add((sWorld, nativeWorld, nativeScale, stem));
            if (CoversSun(sXnaPos - cameraEye, sRadius)) _sunStations.Add(_drawStationDepth.Count - 1);
        }
    }

    /// <summary>
    /// P562 — detect a ship's transit (sector change) for ANY known ship and
    /// record the optional star swell on the ARRIVAL aleph. A warp's
    /// <c>DestinationId</c> is its PARTNER warp (see
    /// <see cref="Allegiance.Core.Model.WarpDestinationResolver"/>), so the
    /// arrival aleph is the warp in the NEW sector whose partner sits in the
    /// OLD sector the ship just left. The first sight of a ship only
    /// establishes its baseline sector (no swell — matching
    /// <see cref="Flight.WarpTransitFlash"/>'s once-per-transit edge). Must
    /// be called under <see cref="Session.ConnectionSession.Gate"/>.
    /// </summary>
    private void CaptureTransitSwells(ClientWorld world)
    {
        foreach (var (shipId, ent) in world.Ships)
        {
            if (!TryTransit(_lastShipSector, shipId, ent, out short prev)) continue;
            short cur = ent.SectorId;

            // A real transit: swell the arrival aleph (in the new sector) whose
            // partner warp is in the old sector the ship left.
            foreach (var (wId, w) in world.Warps)
            {
                if (w.ClusterId != cur) continue;
                if (world.Warps.TryGetValue(w.DestinationId, out var partner)
                    && partner.ClusterId == prev)
                {
                    _arrivalWarps.Add(wId);
                }
            }
        }
    }

    /// <summary>P562/P775 review — the per-ship sector-change edge behind
    /// <see cref="CaptureTransitSwells"/>: true (with the previous sector) only
    /// when a ship whose sector is KNOWN moved from one known sector to another.
    /// A ship known only from PLAYERINFO (P775: every enemy and drone, every
    /// sector) still holds the C# default <c>SectorId = 0</c> — a real cluster
    /// id — so it records no baseline until real sector telemetry lands
    /// (<see cref="ShipEntity.StatusSectorKnown"/>); otherwise its first status
    /// would read as a "transit" out of cluster 0. Allocation-free.</summary>
    internal static bool TryTransit(Dictionary<short, short> lastShipSector, short shipId, ShipEntity ent, out short prev)
    {
        prev = -1;
        if (!ent.StatusSectorKnown) return false;   // never-posed: no baseline yet
        short cur = ent.SectorId;
        if (!lastShipSector.TryGetValue(shipId, out prev))
        {
            lastShipSector[shipId] = cur;   // first sight: baseline, no swell
            return false;
        }
        if (cur == prev) return false;
        lastShipSector[shipId] = cur;
        return true;
    }

    /// <summary>
    /// P585 — drain ClientWorld's aleph-transit signals (a ship crossing an
    /// aleph in the viewer's sector) into the optional transit swell and, when the
    /// glimpse is enabled, the transit-pulse controller, then prune expired
    /// pulses. Runs once per frame under the world gate (the caller already
    /// holds it).
    /// </summary>
    private void ApplyFrameTransits()
    {
        if (!_haveHudTransits) return;
        if (_nextHudBurst is { } burst) _pendingTeleportBurst = burst;
        foreach (short wId in _arrivalWarps)
        {
            AlephVisuals.TriggerTransit(_visuals, wId, _warpPulses, _warpRenderer.TriggerTransit, _nowSeconds);
            // The arrival half of the optional glimpse flare coalesces with
            // the own SET_CLUSTER signal at the same warp in this frame.
            if (_alephGlimpse)
            {
                Console.WriteLine($"[transit-pulse] warp #{wId} ARRIVAL pulse (sector change) @t={_nowSeconds:0.00}");
            }
        }
        AlephVisuals.DispatchTransits(
            _visuals,
            _frameTransitSignals,
            _warpPulses,
            _warpRenderer.TriggerTransit,
            // P599 — log WHOSE transit pulsed (OWN / TEAM / ENEMY vs the
            // viewer's side): the objective evidence that the flare fires
            // for visible ENEMY ships, not only teammates. Only logged when
            // the glimpse pulse actually fires (flag on).
            sig => Console.WriteLine($"[transit-pulse] warp #{sig.WarpId} {_transitActors[sig.ShipId]} transit signal (ship {sig.ShipId}) @t={_nowSeconds:0.00}"),
            _nowSeconds);
    }

    /// <summary>
    /// P599 — classify the actor behind an aleph-transit signal relative to the
    /// viewer: OWN (the local ship), ENEMY (a different side), TEAM (same side),
    /// UNKNOWN (never seen — cannot happen for a real signal, but never crashes).
    /// Used to label the <c>[transit-pulse]</c> log so the live proof shows the
    /// flare firing for ENEMY ships, not only teammates.
    /// </summary>
    private static string TransitActorLabel(ClientWorld world, short shipId)
    {
        if (world.MyShipId == shipId) return "OWN";
        if (world.Ships.TryGetValue(shipId, out var e))
        {
            if (world.MySideId is { } my && e.SideId != my) return "ENEMY";
            return "TEAM";
        }
        return "UNKNOWN";
    }

    /// <summary>
    /// P759 — draw the runtime LOD slider overlay (native TK_ToggleLODSlider /
    /// m_pwrapImageLOD). A compact horizontal bar whose thumb position is the
    /// pure <see cref="Rendering.LodControl.Value"/> (0..100); the label is the
    /// applied bias <see cref="Rendering.LodControl.Bias"/> as a percentage.
    /// </summary>
    private void DrawLodSlider()
    {
        var vp = GraphicsDevice.Viewport;
        int barW = 220;
        int barH = 14;
        int x = 24;
        // P759b — h−84 put the bar across the bottom-left console/chat line
        // (e.g. "Ceto secured") and h−70 across the nav-target distance readout;
        // h−120 sits in the clear band between the WEAPONS/BOOST status line and
        // the nav readout so the slider never covers a chat/HUD line.
        int y = HudInk.NativePlaces ? (int)ClassicFootTop(vp) - 24 : vp.Height - 120;   // CH1
        var track = new Rectangle(x, y, barW, barH);
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            _spriteBatch.Draw(_whitePixel, track, HudInk.Of(new Color(8, 18, 26)));
            int thumb = (int)MathF.Round(barW * _lodControl.Value / (float)Rendering.LodControl.MaxValue);
            _spriteBatch.Draw(_whitePixel, new Rectangle(x + Math.Clamp(thumb - 2, 0, barW - 4), y + 2, 4, barH - 4), HudInk.Of(new Color(0.40f, 0.88f, 0.84f)));
            _spriteBatch.DrawString(_hudSmall, $"LOD {(int)MathF.Round(_lodControl.Bias * 100f)}%",
                new Vector2(x + barW + 8, y - 2), HudInk.Of(new Color(0.88f, 0.96f, 0.95f)));
        }
        finally
        {
            _spriteBatch.End();
        }
    }

    /// <summary>
    /// Build a <see cref="HudFrame"/> from the local ship's most recent real
    /// <c>ServerShipUpdate</c> and hand it to the <see cref="HudRenderer"/>. The
    /// frame is lifted from <see cref="ClientWorld.Ships"/>'s <c>Latest</c> —
    /// the same per-tick wire payload already driving rendering — so every HUD
    /// value is real (no placeholders), with zero extra wire work.
    /// </summary>
    private FlightHudInputs CaptureFlightHud()
    {
        var world = _session.World;
        // P1038 — the incoming-missile snapshot (plain data; the audio warning loop
        // owns its edge tracking, this is only what the HUD may present).
        var missileTrack = world.MissileTrack;
        HudFrame? frame = null;
        HudInventoryPane? inventoryPane = null;
        bool hudDocked = _dockedActive, hudDead = false;
        // P799 — native IsGhost for the local player via ClientWorld.OwnIsGhost:
        // mission deaths > iLives (shipIGC.h:2465-2469); see the helper's cite
        // block for the two wire paths the readings come from. The unlimited
        // sentinel can never be exceeded, so unlimited missions never ghost
        // (fLimitedLives, fsmission.cpp:4086).
        bool hudGhost = world.OwnIsGhost;
        lock (_session.Gate)
        {
            // P366 — resolve the leader-only bot dock/launch command for THIS
            // frame (null for a non-leader or when the selected target is not a
            // same-side bot). Cleared every frame here so a stale selection /
            // lost-leadership edge never leaves a phantom prompt.
            _leaderBotCommand = ResolveLeaderBotCommand(world);
            if (RenderShipId(world) is { } me
                && world.Ships.TryGetValue(me, out var entity)
                && entity.Latest is { } up)
            {
                var life = CaptureHudLife(world, entity, hudDocked);
                hudDocked = life.Docked; hudDead = life.Dead; hudGhost = life.Ghost;
                // P228 — feed the local ship's hull AND shield fractions into the
                // damage-flash tracker and read whether the HUD should be flashing
                // NOW. P463 added the shield fraction: a shield-absorbed hit (hull
                // unchanged) must flash too (native arms on any flAmount>0,
                // trekigc.cpp:4281). Only this frame path touches the tracker, and
                // only with the LOCAL ship's fractions, so the "damage to another
                // ship never flashes" guarantee holds by construction (native's
                // pShip==GetShip() gate, trekigc.cpp:4281). Monotonic clock =
                // _nowSeconds (float cast is ample precision for 0.25s flash halves).
                // HUD-10 — arm from the real per-hit VICTIM_DAMAGED(217) event
                // when one has arrived (native DamageShipEvent, trekigc.cpp:4270-4283),
                // then let Update's sampled hull/shield decrease catch damage
                // sources that have no per-hit wire event (collisions/mines).
                long hitVersion = world.VictimDamageVersion;
                if (hitVersion != _lastFlashHitVersion)
                {
                    _lastFlashHitVersion = hitVersion;
                    _flashTracker.Arm((float)_nowSeconds);
                }
                bool flashing = _flashTracker.Update((float)_nowSeconds, up.HullFraction, up.ShieldFraction);

                // P245 — feed the local ship's sector into the warp-transit flash
                // tracker; it arms exactly once when the sector actually changes
                // (the server's one-shot SET_CLUSTER per transit). Read the current
                // pulse opacity (0 outside the brief window) into the HUD frame so
                // the renderer blacks out the whole frame at the transit moment.
                // Log the single arm so the live proof can pin the exact frame.
                float warpFlash = _warpFlash.Update((float)_nowSeconds, entity.SectorId);
                if (_warpFlash.JustTransited)
                {
                    Console.WriteLine($"[monogame] warp transit flash ARMED — sector -> {entity.SectorId}");
                    // P296 — buffer the transit-instant ship state so the 3D
                    // teleport-spark burst (drawn on the next frame's scene
                    // pass) reproduces native AddTeleportParticles' velocity-
                    // derived spray axes from the ship's REAL velocity at the
                    // transit moment. Same once-per-transit edge as the flash.
                    _nextHudBurst = (
                        up.Position,
                        up.Velocity,
                        up.Orientation.GetForward(),
                        up.Orientation.GetRight());
                }

                // P562 — detect a sector change for ANY known ship (own and
                // remote) and record the arrival aleph's optional transit swell.
                CaptureTransitSwells(world);
                // P585 — drain the opt-in transit-pulse signals (own arrivals via
                // SET_CLUSTER, re-sighting arrivals)
                // into the pulse controller + star swell.
                world.DrainAlephTransits(_frameTransitSignals);
                foreach (var sig in _frameTransitSignals)
                    _transitActors[sig.ShipId] = TransitActorLabel(world, sig.ShipId);
                _haveHudTransits = true;

                // P362 — the weapon/systems status list: gather the own ship's
                // mounted weapon/missile systems (identity + ammo semantics from
                // the Loadout a BUY_LOADOUT_ACK granted, resolved to names/types
                // via the shop catalogue) and derive each system's
                // READY/RELOAD/DEPLETED status from the live ammo fraction via
                // the P361 auto-reload behaviour (WeaponReloadTracker). Reset
                // the tracker when the local ship changes (respawn). Empty
                // until the own ship actually HAS a loadout (a stock auto-connect
                // flight never buys one) — the HUD panel then draws nothing.
                if (_weaponFrameShipId != me) { _weaponReloadTracker.Reset(); _weaponFrameShipId = me; }
                var weaponRows = BuildWeaponStatusRows(entity, up.AmmoFraction);

                // P786 — replay the own launcher arming clocks every frame (the
                // native client's magazine/dispenser sim runs every frame; the
                // F4 pane reads the resulting armed fraction when shown).
                UpdateLauncherArming(entity);

                // HUD-7 — the native flight equipment/inventory pane (F4). Built
                // only while the pane is actually shown (native rebuilds on
                // loadout/cluster change, inventoryimage.cpp:356-393 — never
                // every frame); the model's InventoryVisible flag gates the draw.
                if (HudInventoryPaneBuilder.ShouldBuild(_consolePanes.Inventory, entity.StationId >= 0, entity.IsDead))
                    inventoryPane = BuildInventoryPane(entity, up);

                frame = CaptureHudFrame(world, entity, up, weaponRows, flashing, warpFlash);
                // DF1 — the red light at the screen's edges after a hit (visuals.damageFlash.look).
                frame = frame.Value with { DamageGlow = DamageGlow.ForFrame(DamageGlow.Look(_visuals), _flashTracker.Glow((float)_nowSeconds)) };
            }
        }
        return new(frame,
            hudDocked,
            hudDead,
            hudGhost,
            missileTrack,
            RipcordStatusLabel(),
            CommandeeLabel(),
            IsTurretGunner(),
            ComputeTargetPane(),
            BuildChatModel(),
            BuildCommandHudLines(),
            CaptureHudInfo(inventoryPane));
    }

    private readonly record struct FlightHudInputs(
        HudFrame? Telemetry, bool Docked,
        bool Dead, bool Ghost, MissileTrackState? MissileTrack,
        string? Ripcord, string? Commandee, bool Turret,
        HudTargetPane? Target, HudChat Chat, IReadOnlyList<string> Commands,
        FlightHudInfoInputs Info);

    private HudModel DrawHud()
    {
        if (LocalSpectating) return HudModelAdapter.Create(null, _cameraMode, hidden: true);
        var hud = _frameHud;
        foreach (string warning in _stationNotices) _flightChatWindow.AddSystem(warning);
        var chat = ProjectChatModel(hud.Chat);
        ApplyFrameTransits();
        // LV1 — native's ofGloatCam has the panes but no centre HUD and no radar marks (dialog.mdl:5402-5426, WinTrek.cpp:6635-6640).
        bool launch = LaunchShotRunning;
        if (launch) hud = hud with { Telemetry = null, Info = hud.Info with { Parts = null } };
        var model = HudModelAdapter.Create(hud.Telemetry, HudCamera, lockBracket: launch ? null : _lockBracket, lead: _leadIndicator,
            cameraLabel: _captureSpec is not null ? "OVERVIEW" : launch ? "" : null, target: launch ? null : _targetSelectionBracket,
            bearing: launch ? null : _targetBearingScreenDir,
            velocityMarker: _velocityMarker, chaseAim: _chaseAim, orderArrows: _orderArrows,
            flightReference: _flightReference,
            leaderCommand: _leaderBotCommand, ripcord: hud.Ripcord,
            commandee: hud.Commandee, turret: hud.Turret,
            targetPane: hud.Target,
            inventorySlide: hud.Info.InventorySlide,
            centreHudVisible: _hudSettings.ShowCenterHud && !launch,
            targetHudVisible: _hudSettings.ShowTargetHud,
            chatHistoryVisible: _chatHistoryVisible,
            targetPaneSlide: _paneSlides.Progress(SlidingPane.TargetPane, _nowSeconds),
            selectionBracket: _hudSettings.SelectionBracketOn,
            centreReticleInWorld: _vrEyesDrawn,   // VR (Game1.VrHud.cs)
            flightReferenceInWorld: _vrEyesDrawn,
            diagnostics: Environment.GetEnvironmentVariable("ALLEGIANCE_LOD_OVERLAY") == "1"
                ? $"LOD full:{_lodFullCount} far:{_lodFarCount}" : null,
            hidden: _hideHud || _directorActive || _hudHidden,
            docked: hud.Docked, dead: hud.Dead, commandView: CommandCameraActive, ghost: hud.Ghost,
            trainingOverlayId: TrainingOverlay.Current,
            notices: hud.Info.Notices,
            contacts: launch ? [] : _drawRadarContacts,
            radarPulse: (MathF.Sin((float)_nowSeconds * 5f) + 1f) * 0.5f, radarMode: _radarMode,
            chat: chat,
            cargoLine: hud.Info.Cargo, flightPartsLine: hud.Info.Parts,
            commandLines: hud.Commands, inventoryVisible: hud.Info.InventoryVisible,
            inventoryPane: hud.Info.Inventory,
            lastBaseObjectives: _lastBaseHud, hitConfirmation: _nowSeconds < _hudHitUntil,
            console: hud.Info.ConsoleText,
            podReturnInstruction: PodReturnInstruction(),
            roundRadar: _hudSettings.RoundRadar,
            showJoystickIndicator: _hudSettings.ShowJoystickIndicator,
            // P949 — the one-time fresh-profile keys hint (null once dismissed).
            controlHint: _controlHint?.VisibleText,
            // P1038 — the world's MISSILE_TRACK_WARNING snapshot for the Jet caution
            // panel. Presentation only; Classic/Modern never read it.
            missileTrack: hud.MissileTrack,
            // P1040 — the Jet console/lifecycle presentation values: the shared command
            // pane slide + the handler's own wing/recipient/verb columns, and the shared
            // mission clock (remaining in a countdown game, elapsed otherwise).
            commandPaneSlide: _paneSlides.Progress(SlidingPane.CommandPane, _nowSeconds),
            commandWing: _commandWing,
            commandRecipientColumn: _commandRecipientColumn,
            commandVerb: _commandVerb, commandHover: _commandBarHoverState?.Text ?? "",
            missionClockSeconds: hud.Info.Clock,
            missionCountdown: hud.Info.Countdown,
            buffers: _hudSnapshotBuffers);
#if !SMALLGAME
        model.KeepClear = OwnLines;   // AP1, AC1 — as drawn in the last picture
#endif
        _hudRenderer.TargetPaneApart = _vrEyesDrawn && VrHudZoned(model);
        DrawSunShades();   // SU1 — under the marks of both HUD styles
        ActiveHud.Draw(model, new(GraphicsDevice.Viewport, _hudTargetModelPreview, _hudSettings.SelectionBracketOn, _hudSettings.ColorBlindSafe));
        KeepVrHudModel(model);
        DrawTargetNoMatchFeedback();
        if (model.Visible && _hudSkinNotice is not null && _nowSeconds < _hudSkinNoticeUntil)
        {
            // MA-048 — the start message waits for the first frame that can show it.
            if (double.IsPositiveInfinity(_hudSkinNoticeUntil)) _hudSkinNoticeUntil = _nowSeconds + 6;
            _spriteBatch.Begin();
            try { ActiveHud.DrawOverlayText(_hudSkinNotice, new(24, 24), Color.White); }
            finally { _spriteBatch.End(); }
        }
        return model;
    }

    /// <summary>P803 — the loadout screen's board state for DrawBoardText:
    /// native BoardState (console.cpp:797-804) — parented non-turret = 1
    /// (observer), parented turret = 2 (gunner) — plus the carrier's character
    /// name (GetName(Me) with Me = the source ship, console.cpp:783). Null
    /// while not boarded or the carrier is unnamed/unknown.</summary>
    private (int State, string Carrier)? LoadoutBoardState()
    {
        lock (_session.Gate)
        {
            var world = _session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)) return null;
            if (own.ParentId < 0) return null;
            if (!world.Ships.TryGetValue(own.ParentId, out var parent)
                || parent.CharacterName is not { Length: > 0 } name) return null;
            return (own.State == ShipStatusMessage.StateTurret ? 2 : 1, name);
        }
    }

    /// <summary>HUD-12 — a ship's ripcord countdown duration in seconds, the
    /// native <c>GetRipcordSpeed()</c>: the hull's <c>RipcordSpeed</c> divided by
    /// the owning side's <c>c_gaRipcordTime</c> (<c>Igc/shipIGC.cpp:4665</c>).
    /// Native's remote-ripcord handler resets each observing client's copy of the
    /// countdown with exactly this value (<c>clintlib/appmsg.cpp:966-969</c>), so
    /// the radar's per-ship seconds match the native source. Returns 0 when the
    /// hull or catalogue is unknown (the caller then omits the seconds).</summary>
    private readonly FlightMinimapInputs _flightMinimap = new();

    /// <summary>
    /// P249+P360 — gather the whole-mission cluster graph (positions from the
    /// real EXPORT OT_cluster data, edges from the CLUSTERINFO(200) graph)
    /// under the Gate lock and draw the starmap. Called EVERY flight frame so
    /// the persistent corner mini-map (P360) is always on screen without a
    /// toggle key; when Tab has expanded the view it draws the full centred
    /// pane instead. The current sector comes from the local ship's SectorId,
    /// so the highlight tracks where the pilot actually is (and updates live
    /// as they transit sectors). Positions are the AUTHORED ScreenX/ScreenY
    /// layout coordinates native's sectormap uses; the renderer fits them into
    /// the panel via <see cref="StarmapLayout"/>. No world/wire change — this
    /// data already exists and is already correct; this stage only renders it.
    /// </summary>
    private Action? CaptureStarmap(GameTime gameTime)
    {
        var world = _session.World;
        _flightMinimap.Capture(world, _shopCatalog, RenderShipId(world),
            (long)gameTime.TotalGameTime.TotalMilliseconds, SectorMapContextNow(world));
        var marks = SectorMarksFrame();
        var sites = _flightMinimap.Sites;
        var edges = _flightMinimap.Edges;
        var current = _flightMinimap.Current;
        var chatCluster = _flightMinimap.ChatCluster;
        var warningSnapshot = _flightMinimap.Warnings;
        var highlights = _flightMinimap.Highlights;
        var owners = _flightMinimap.Owners;
        var sideColors = _flightMinimap.SideColors;
        var flashOn = _flightMinimap.FlashOn;
        SectorInfoPaneLayout.Data? pane = null;
        if (world.Graph is not null)
        {
            // P272 — the info pane for the selected cluster: gather that
            // cluster's asteroids from the client's own decoded EXPORT
            // data (world.Asteroids is keyed by AsteroidId and carries
            // AabmCapabilities + Ore + ClusterId) and build the pure pane
            // content. Real data — nothing fabricated. Only gathered in the
            // EXPANDED view (the compact mini-map draws no info pane).
            //
            // P752 — the pane follows the POINTER like native's
            // SectorMapPane::MouseMove (sectormap.cpp:1413-1461): a hovered
            // cluster is both the selection and the mouse-over cluster, and
            // the pane draws the hovered cluster's warning text
            // (sectormap.cpp:517-534). The helium figure is the SIDE-KNOWN
            // ore (live ASTEROIDS_UPDATE/ASTEROID_MINED fraction x OreMax,
            // native GetOreSeenBySide), never the static EXPORT value.
            short? paneSector = _starmapHoverSector ?? _selectedSectorId;
            if (_minimapExpanded && paneSector is { } sid)
            {
                string selName = world.Clusters.TryGetValue(sid, out var sdc) ? sdc.Name : "";
                // P752 — the sample build (side-known ore) lives in the pure,
                // unit-tested SamplesForCluster so the draw path and the
                // regression test exercise the same code.
                var samples = SectorInfoPaneLayout.SamplesForCluster(world.Asteroids, world.AsteroidLive, sid);

                // P460 — the own-probe count for the selected sector, with
                // native's capability filter (probe type with no capabilities,
                // or >= c_eabmRescue). Capabilities resolved from the core's
                // probe-type table by each probe's ProbetypeId.
                int probeCount = 0;
                if (world.MySideId is { } mySide && _shopCatalog?.ProbeTypes is { } ptypes)
                {
                    var probeRows = world.Probes.Values
                        .Where(p => p.ClusterId == sid)
                        .Select(p => (
                            p.ClusterId, p.SideId,
                            EabmCapabilities: ptypes.TryGetValue(p.ProbetypeId, out var pt) ? pt.EabmCapabilities : (short)-1));
                    probeCount = SectorMapQueries.CountOwnProbes(probeRows, sid, mySide);
                }
                // P752/P1055 — the hovered cluster's warning text (native draws it at the
                // pane origin while the pointer is over the sector, sectormap.cpp:517-534).
                // The port's keyboard client has no mouse hover, so the SELECTED sector is
                // the native mouse-over equivalent (sectormap.cpp:1413-1461 selects the
                // hovered cluster): fall back to it, which is what keeps the alert visible
                // now that it lives inside the pane instead of under the header.
                short? warnedSector = _starmapHoverSector ?? sid;
                string? warnText = warnedSector is { } wsv
                    && warningSnapshot.TryGetValue(wsv, out var hw)
                    ? StarmapThreatPresentation.WarningText(hw)
                    : null;
                if (string.IsNullOrEmpty(warnText)) warnText = null;
                pane = SectorInfoPaneLayout.Build(selName, samples, probeCount,
                    expanded: _sectorInfoExpanded, warningText: warnText);
            }
        }

        var SideColor = _flightMinimap.ColorFor;

        if (edges is null || sites.Count == 0) return null;
        var myMapSide = world.MySideId;
        return DrawMap;

        void DrawMap()
        {
            var knownEnemySectors = _flightMinimap.KnownEnemySectors;
            var vp = GraphicsDevice.Viewport;
            if (_minimapExpanded)
            {
                // Expanded: the full centred starmap pane (P249) + the info pane.
                float panelW = MathF.Min(vp.Width * 0.80f, 1040f);
                float panelH = MathF.Min(vp.Height * 0.66f, 640f);
                float panelX = (vp.Width - panelW) / 2f;
                float panelY = (vp.Height - panelH) / 2f;
                // P1042c — the starmap and its sector info pane go through the boundary. The
                // MAP (sectors, alephs, warp edges, icons) and the pane's text stay native
                // content; the frame resolves the panel + info-pane boxes the chrome frames.
                Color? ownSide = myMapSide is { } mySide && sideColors.TryGetValue(mySide, out var mc)
                    ? mc : (Color?)null;
                RectangleF infoBox = default, infoExpand = default;
                if (pane is { } p)
                {
                    var geo = Rendering.SectorInfoPaneRenderer.Box(p, panelX, panelY, panelW, panelH,
                        _hudSmall.LineSpacing, s => _hudSmall.MeasureString(s).X);
                    infoBox = geo.Box;
                    var btn = Rendering.SectorInfoPaneRenderer.ExpandButtonRect(
                        geo.Box.X, geo.Box.Y, geo.Box.Width, geo.Box.Height);
                    infoExpand = new RectangleF(btn.X, btn.Y, btn.Width, btn.Height);
                }
                ActiveScreen.DrawStarmap(new StarmapScreenFrame(vp, sites, edges, current, _selectedSectorId,
                    id => warningSnapshot.TryGetValue(id, out var w) ? w : (short)0,
                    flashOn, panelW, panelH, owners, SideColor, knownEnemySectors, highlights, chatCluster,
                    pane ?? default, ownSide, _sectorInfoExpanded,
                    new RectangleF(panelX, panelY, panelW, panelH), infoBox, infoExpand,
                    new ScreenInks(Color.White, Color.White, Color.Gray, Color.Orange), marks));
                // P752 — the renderer records its own drawn box; the expand button is
                // hit-tested against that exact rect (native checks the button before the
                // map, sectormap.cpp:186-201).
                _sectorInfoPaneBox = pane is null ? null : _sectorInfoPaneRenderer.LastBox;
            }
            else
            {
                // Collapsed (the P360 default): the persistent compact corner
                // mini-map — current sector + warp topology at a glance, always on.
                _starmapRenderer.DrawMini(sites, edges, current,
                    id => warningSnapshot.TryGetValue(id, out var w) ? w : (short)0,
                    flashOn, vp, owners, SideColor, knownEnemySectors, highlights, chatCluster, marks: marks);
            }
        }
    }

    /// <summary>Adopt the sim's <c>float[3]</c> wire position as a <see cref="SimVec"/>.</summary>
    private static SimVec Vec(float[] a) => new(a[0], a[1], a[2]);

    /// <summary>
    /// P286 — the shared per-resource-type diffuse for asteroids, built lazily
    /// from <see cref="RockTextureFactory.GeneratePixels"/> (deterministic,
    /// seeded) and cached so the draw loop only pays for the handful of types
    /// a sector actually shows, never one texture per rock.
    /// P421 — now prefers the REAL original-game surface bitmap for the type
    /// (decoded in <see cref="RockTextures.Load"/>) when one exists; the
    /// procedural generator remains the documented fallback for gold (which has
    /// no native rock row) and any missing/undecodable asset.
    /// </summary>
    private Texture2D EnsureAsteroidTexture(RockTextureFactory.AsteroidResourceType type)
    {
        if (_asteroidTextures.TryGetValue(type, out var tex))
            return tex;

        tex = _rockTextures.For(type);               // P421 real original surface
        if (tex is null)
        {
            var px = RockTextureFactory.GeneratePixels(
                RockTextureFactory.DefaultSize, RockTextureFactory.DefaultSeed, type);
            // P529 — mipmapped fallback too (same anti-alias treatment as the
            // real surfaces), so a procedural rock minifies smoothly as well.
            tex = TextureMipmapBuilder.CreateMipmapped(GraphicsDevice, px, RockTextureFactory.DefaultSize, RockTextureFactory.DefaultSize);
        }
        _asteroidTextures[type] = tex;
        return tex;
    }

    /// <summary>
    /// P333 — the real <c>HullType.Length</c> for a hull id, from the cached
    /// shop-catalogue lookup. 0 when unknown (empty catalogue / hull not found)
    /// so the caller's scale degrades to 1 (no scaling) rather than breaking.
    /// </summary>
    private float HullLength(short hullId) =>
        _hullLengthById.TryGetValue(hullId, out var len) ? len : 0f;

    /// <summary>
    /// P288 — resolve the real per-faction/class ship content model for a ship
    /// (its side id + hull id), via the civ+class lookup. The civ key comes from
    /// the ship's real side resolved through the client's real side roster
    /// (<c>SideRoster</c>, which carries each side's CivilizationId); the class
    /// comes from the hull's real <c>ModelName</c>. Returns null when the
    /// civ/hull can't be resolved → caller uses the bios_scout fallback. Called
    /// under the world Gate lock (with the pose-gather pass), so the Draw loop
    /// reads the result lock-free.
    /// </summary>
    private XnaModel? ResolveShipModel(string? civKey, short hullId)
    {
        var asset = ResolveShipAsset(civKey, hullId);
        return asset is not null && _shipModels.TryGetValue(asset, out var m) ? m : null;
    }

    /// <summary>
    /// P337 — the real Meshy baseColor texture for the same asset
    /// <see cref="ResolveShipModel"/> resolved (identical civ+hull derivation,
    /// keyed by the same asset name), or null when unresolvable → the caller
    /// falls back to <c>_fallbackTexture</c>. Kept as a sibling lookup so the
    /// texture always pairs with the model that was resolved for a ship.
    /// </summary>
    private Texture2D? ResolveShipTexture(string? civKey, short hullId)
    {
        var asset = ResolveShipAsset(civKey, hullId);
        return asset is not null && _shipTextures.TryGetValue(asset, out var t) ? t : null;
    }

    /// <summary>The civ+class P287 asset name for a ship's (side, hull), shared
    /// by the model and texture resolvers so they always agree.</summary>
    private string? ResolveShipAsset(string? civKey, short hullId)
    {
        if (_hullResolver is null || _shopCatalog is null) return null;
        if (hullId == 0) return null;                              // no SHIP_STATUS/EXPORT yet
        // P581b — a "catalogue:<id>" override draws that catalogue model (repaired preferred)
        // instead of the hull's own civ+class Meshy asset. The resolved key is returned
        // directly; when it can't load, ShipsNativeFor already chose the native fallback.
        if (_hullById is { } hulls && hulls.TryGetValue(hullId, out var hull)
            && _shipArtOverride.TryGetCatalogue(hull.ModelName?.Trim(), hullId) is { } catId)
        {
            var catKey = _shipCatalogue.ResolveKey(catId, _shipModelKeys);
            if (catKey is not null) return catKey;
        }
        if (civKey is null) return null;
        return _hullResolver.ResolveAsset(civKey, hullId, _shopCatalog);
    }

    /// <summary>The camera sits inside this ship, so its hull is not drawn.</summary>
    private bool InsideHull(short id, short me) =>
        (EyeInOwnShip && (id == me || id == _turretCarrierId))
        || (_cameraMode == CameraMode.DroneCockpit && id == _commandee?.Id);

    /// <summary>NG2 — the pose and hull a ship is drawn with this frame, or null if it is not drawn.</summary>
    private (SimVec Center, Orientation Orientation, short HullId)? DrawnHull(short id, short me) =>
        !InsideHull(id, me) && _frame.DrawShips.Contains(id) && _poses.TryGetValue(id, out var pose)
            && _frame.Ships.TryGetValue(id, out var ship)
            ? (pose.Position, pose.Orientation, ship.HullId) : null;

    private void EmitHullHit(Allegiance.ClientCore.State.HullHitEntity hit, float radius)
    {
        var world = _session.World;
        if (world.Ships.TryGetValue(hit.TargetId, out var ship) && ship.Latest is { } latest)
        {
            world.CurrentMotion(ship, latest, out var centre, out _);
            _hullHitParticles.Emit(hit.Position, hit.Normal, radius, _trailRandom, hit.TargetId,
                Rendering.HullHitSparkParticles.HitOffset(hit.Position, centre, hit.Normal, radius));
        }
        else _hullHitParticles.Emit(hit.Position, hit.Normal, radius, _trailRandom);
    }

    private void FollowHullHits(short me)
    {
        for (int i = _hullHitParticles.FlashCount - 1; i >= 0; i--)
            if (_hullHitParticles.FlashShip(i) is >= 0 and var ship) _hullHitParticles.MoveFlash(i, DrawnHull(ship, me)?.Center);
    }

    /// <summary>
    /// P569 — per-hull cache of the shield-flare cap's native inputs: the
    /// struck ship's shield ellipsoid (native-mesh per-axis extents) and its
    /// mesh-bounding radius (native m_radiusMesh), both at the ship's scale. Keyed
    /// by hull id so a burst of hits on one hull never re-scans the native mesh.
    /// </summary>
    private readonly Dictionary<short, (SimVec Ellipse, float MeshRadius)> _shieldEllipseById = new();

    /// <summary>
    /// P569 — resolve the struck ship's shield ellipsoid + mesh radius for the
    /// shield-flare cap: the native-mesh per-axis half-extents (the client's
    /// proxy for native's hull hit-test <c>GetEllipseEquation()</c>,
    /// <c>shieldIGC.cpp:171</c>) and its farthest-vertex radius
    /// (<c>m_radiusMesh</c>, thinggeo.cpp:1053), scaled with the ship like native
    /// (<see cref="Rendering.ShieldFlareCapMath.WorldShape"/>). Falls back to the
    /// <c>0.5·Length</c> sphere (<c>shipRadius</c> on all axes + as the mesh
    /// radius) when the hull's native mesh is unknown/undecodable — preserving
    /// the formula with a spherical shield (the P545 approximation).
    /// </summary>
    private (SimVec Ellipse, float MeshRadius) ResolveShieldEllipse(short hullId, float shipRadius)
    {
        if (shipRadius <= 0f) shipRadius = Rendering.ShieldFlareParticles.ShipRadiusDefault;
        var fallback = Rendering.ShieldFlareCapMath.WorldShape(SimVec.Zero, 0f, shipRadius);

        if (hullId < 0) return fallback;
        if (_shieldEllipseById.TryGetValue(hullId, out var cached)) return cached;

        var result = fallback;
        if (_hullById is { } hulls && hulls.TryGetValue(hullId, out var hull)
            && !string.IsNullOrEmpty(hull.ModelName)
            && _nativeShipRenderer is { } nsr
            && nsr.ShieldEllipse(hull.ModelName.Trim()) is { } ext)
            result = Rendering.ShieldFlareCapMath.WorldShape(new SimVec(ext.X, ext.Y, ext.Z),
                nsr.MeshRadius(hull.ModelName.Trim()), shipRadius);

        _shieldEllipseById[hullId] = result;
        return result;
    }

    /// <summary>
    /// P607 — startup audit of NATIVE ship art resolution across the whole
    /// loaded core (mirroring P593b's projectile/missile audits): every hull's
    /// <c>ModelName</c> <c>.mdl</c> must resolve through the native ship
    /// renderer (exists + decodes to geometry). P800 extends it beyond "mesh
    /// non-null" with the degeneracy checks that can still leave a hull
    /// invisible (empty mesh, non-finite/non-positive radius → bad scale,
    /// non-positive Length → bad preview framing, unresolvable texture stem —
    /// see <see cref="Rendering.ShipNativeAudit.CollectDefects"/>).
    /// Reports N hulls and the unresolved/defect list — 0 means every hull
    /// renders native; any hull that fails is logged once by name and falls
    /// back to the procedural stand-in at draw time (never a crash, never
    /// invisible).
    /// </summary>
    private void AuditNativeShipResolution()
    {
        if (_hullById is null || _nativeShipRenderer is null) return;
        var unresolved = Rendering.ShipNativeAudit.CollectUnresolved(
            _hullById.Select(kv => (kv.Key, kv.Value.Name, (string?)kv.Value.ModelName)),
            stem => _nativeShipRenderer.MeshFor(stem!) is not null);
        int n = _hullById.Count;
        foreach (var u in unresolved)
            Console.WriteLine($"[client] P607 native ship resolution FAILED: hull {u.HullId} '{u.Name}' (ModelName '{u.Stem}') — will render the procedural stand-in");
        // P800 — degeneracy audit over the SAME parsed meshes (cheap: the meshes
        // are already compiled by the resolution pass above; the texture-stem
        // check is an asset-existence probe, not a decode).
        var defects = Rendering.ShipNativeAudit.CollectDefects(_hullById.Values.Select(h =>
        {
            var stem = h.ModelName?.Trim();
            var geo = stem is { Length: > 0 } s ? _nativeShipRenderer.MeshFor(s) : null;
            return new Rendering.ShipNativeAudit.HullHealth(
                h.HullId, h.Name, h.ModelName,
                MeshResolved: geo is not null,
                TriangleCount: geo?.TriangleCount ?? 0,
                MeshRadius: geo?.MeshRadius ?? 0f,
                MaxVertexRadius: geo?.MaxVertexRadius ?? 0f,
                HullLength: h.Length,
                TextureStemResolved: stem is { Length: > 0 } st
                    && _nativeShipRenderer.TextureStemFor(st, h.TextureName) is not null);
        }));
        foreach (var d in defects)
            Console.WriteLine($"[client] P800 native ship health FAILED: {d}");
        Console.WriteLine(unresolved.Count == 0 && defects.Count == 0
            ? $"[monogame] P607 ship-model audit: {n} hull(s), 0 unresolved native, 0 degenerate (P800 health ok)"
            : unresolved.Count == 0
                ? $"[monogame] P607 ship-model audit: {n} hull(s), 0 unresolved native, {defects.Count} degenerate (P800)"
                : $"[monogame] P607 ship-model audit: {n} hull(s), {unresolved.Count} unresolved native -> procedural stand-in");
    }

    /// <summary>
    /// P565 — the effective native/meshy decision for ONE ship, resolving the committed
    /// per-hull art override (<see cref="_shipArtOverride"/>) over the global <c>--ships</c>
    /// flag. Resolution order (flag &gt; override &gt; native default): a GlobalForce flag wins;
    /// else a per-hull override (by model name or hull id) wins; else the global <c>_shipsNative</c>
    /// default. A Meshy override whose asset is missing falls back to native (logged once) —
    /// never a broken render.
    /// </summary>
    private bool ShipsNativeFor(short id)
    {
        // P601 — when the optional Meshy pack is absent, every hull renders
        // native; explicitly requested Meshy options log once then fall back
        // (never a broken or invisible ship).
        if (!_meshyPackAvailable)
        {
            var model = _hullById is { } known && known.TryGetValue(id, out var entry)
                ? entry.ModelName?.Trim() : null;
            if (!_shipsNative || _shipArtOverride?.Resolve(model, id) == ShipArtOverride.ArtChoice.Meshy)
                LogMeshyUnavailableOnce();
            return true;
        }
        if (_shipArtOverride is null || _hullById is not { } hulls || !hulls.TryGetValue(id, out var hull))
            return _shipsNative;
        var modelName = hull.ModelName?.Trim();
        // P581b — a "catalogue:<id>" override: use the meshy path ONLY when the catalogue
        // model actually loads; if it's missing it falls back to native (logged once),
        // exactly like a missing Meshy asset.
        if (_shipArtOverride.TryGetCatalogue(modelName, id) is { } catId)
        {
            var key = _shipCatalogue.ResolveKey(catId, _shipModelKeys);
            if (key is not null) return false;                       // draw the catalogue model
            if (modelName is not null && _missingMeshyLogged.Add(modelName))
                Console.WriteLine($"[client] ship-art override: catalogue model '{catId}' missing — falling back to native");
            return true;
        }
        var choice = _shipArtOverride.Resolve(modelName, id);
        if (choice == Rendering.ShipArtOverride.ArtChoice.Native) return true;
        if (choice == Rendering.ShipArtOverride.ArtChoice.Meshy)
        {
            if (MeshyAssetLoaded(hull)) return false;
            if (modelName is not null && _missingMeshyLogged.Add(modelName))
                Console.WriteLine($"[client] ship-art override: Meshy asset for '{modelName}' missing — falling back to native");
            return true;
        }
        return _shipsNative;
    }

    /// <summary>P565 — true when a real loaded Meshy model exists for this hull under at
    /// least one civilization's art vocabulary (so a forced-Meshy override renders a real
    /// model, not the placeholder).</summary>
    private bool MeshyAssetLoaded(DataHullTypeIGC hull)
    {
        foreach (var civ in Allegiance.Core.Content.HullModelResolver.CivKeyById.Values.Distinct())
        {
            var asset = _hullResolver.ResolveAsset(civ, hull);
            if (asset is not null && _shipModels.ContainsKey(asset)) return true;
        }
        return false;
    }

    /// <summary>P1154 — a ship's native <c>.mdl</c> hardpoint frames and uniform scale when
    /// it draws its native hull, or <c>(null, 1)</c> for a stand-in (Meshy/placeholder, or a
    /// hull whose model is not resident). The engine glows sit at its <c>"thrust"</c> frames, and the
    /// trail pool anchors at the authored
    /// <c>"trail"</c> frame (or, with <c>trail.perEngine</c>, at each distinct
    /// <c>"thrust"</c> frame) instead of the ship centre — see
    /// <see cref="ShipMotionTrailRibbons.SetShip"/>.</summary>
    private (IReadOnlyList<MdlFrame>? Frames, float Scale) NativeShipFramesFor(short id)
    {
        if (!ShipsNativeFor(id)) return (null, 1f);
        if (!_nativeShipRefById.TryGetValue(id, out var nref) || nref?.ModelStem is not { } stem) return (null, 1f);
        return (_nativeShipRenderer.FramesFor(stem), nref.NativeScale);
    }

    /// <summary>EG1 — the seats of the lit half spheres on the model this ship is drawn with, classic or remodelled.</summary>
    private IReadOnlyList<EngineSocket>? EngineSocketsFor(short id)
        => _nativeShipRefById.TryGetValue(id, out var nref) && nref?.ModelStem is { } stem ? _nativeShipRenderer.SocketsFor(stem, nref.Look) : null;


    /// <summary>Resolve a ship's side id to a manifest civ key via the real
    /// side roster, or null when unknown (no roster, or a civ with no art).</summary>
    private static string? CivKeyForShipSide(Allegiance.ClientCore.State.ClientWorld world, short sideId)
    {
        if (world.SideRoster is not { } roster) return null;
        foreach (var s in roster.Sides)
            if (s.SideId == sideId)
                return HullModelResolver.CivKeyByIdShort(s.CivId);
        return null;
    }

    /// <summary>
    /// P519/P526 — render the selected hull's REAL in-game model spinning behind
    /// the docked HULLS/PARTS panes, using native loadout-screen motion
    /// (WinTrek/load.cpp:877-887): a level spin about the ship's UP (Y) at
    /// 1 rad/s with a fixed π/8 tilt about X, applied after the spin — the port
    /// replaces the in-flight <c>cmExternalOrbit</c> tumble (WinTrek.cpp:7186-7191)
    /// with <see cref="Rendering.DockedHullOrbit"/>'s single spin angle. The model
    /// is resolved through <see cref="ResolveShipModel"/> exactly as in flight (via
    /// <see cref="HullModelResolver"/>, including any per-model orientation fix),
    /// so the preview is the same asset the player flies. A hull with no model
    /// asset uses the in-flight fallback (same as when flying it). The model is
    /// rotated in place by the accumulated spin angle under a fixed camera, the
    /// visual equivalent of native's loadout geo spinning the static ship. Called
    /// once per docked frame, before the translucent panes are overlaid so the UI
    /// stays readable over the moving preview. No space scene — one model + one
    /// light.
    /// </summary>
    private Rendering.LoadoutV2PreviewCamera DrawDockedHullPreview(GameTime gameTime, Rendering.ShopModel shop,
        TouchRect? compare = null, (Viewport Window, TouchRect Ship)? art = null, Action? backdrop = null)
    {
        _lookComparisonHalf = null;
        float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
        _hullPreviewSpin = Rendering.DockedHullOrbit.Advance(_hullPreviewSpin, dt);

        short hullId = _previewCarrierHull ?? shop.EffectiveHullId;
        // P803 — a boarded gunner/observer has no hull of its own (its loadout is
        // emptied on boarding); the hangar shows the CARRIER it rides (native
        // GetSourceShip). Rendering the empty own record crashed the client.
        // Native gives the loadout geo its OWN z-buffered pane with no world
        // scene (load.cpp:860-910, "Give this guy a zbuffer"); the docked world
        // (station) drawn earlier this frame must not show through the preview.
        GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Black, 1f, 0);
        if (art is { } behind) DrawFactionLoadout(behind.Window, behind.Ship);   // FA1
        backdrop?.Invoke();   // CH1
        // The HUD SpriteBatch passes drawn before this leave DepthStencilState
        // None (the exact SpriteBatch state leak P339 fixed for the flight
        // pass, above): with ships CullNone the back faces overdraw the front
        // faces and the mesh reads full of holes. Re-enable opaque depth here.
        GraphicsDevice.BlendState = BlendState.Opaque;
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;

        // P566 — NATIVE loadout preview (default): show the same original .mdl the
        // player flies, framed by native's loadout eye = 2.4 × the model's rendered
        // radius (0.5·Length). Falls back to the Meshy preview below when the native
        // art can't be resolved.
        // P565 — honour the per-hull art override in the hangar preview too (ShipsNativeFor).
        if (ShipsNativeFor(hullId))
        {
            if (compare is { } area && DrawLookComparison(hullId, area) is { } compared) return compared;
            var nref = ResolveNativeShip(hullId);
            if (nref is not null && _nativeShipRenderer.MeshFor(nref.ModelStem!, nref.Look) is { } ngeo)
            {
                var ntex = nref.TextureStem is not null ? _nativeShipRenderer.TextureFor(nref.TextureStem, nref.Look) : null;
                float nr = nref.NativeScale * _nativeShipRenderer.MeshRadius(nref.ModelStem!);   // native rendered radius = 0.5·Length
                if (nr > 0f)
                {
                    var nworld = Rendering.DockedHullOrbit.World(_hullPreviewSpin);
                    var neye = new Vector3(0f, 0f, Rendering.DockedHullPreviewFraming.EyeDistance(nr));
                    var nview = Matrix.CreateLookAt(neye, Vector3.Zero, Vector3.Up);
                    var nproj = Matrix.CreatePerspectiveFieldOfView(
                        Rendering.DockedHullPreviewFraming.FovRadians,
                        GraphicsDevice.Viewport.AspectRatio,
                        Rendering.DockedHullPreviewFraming.NativeZClipNear,
                        Rendering.DockedHullPreviewFraming.NativeZClipFar);
                    _nativeShipRenderer.Draw(ngeo, ntex, nworld, nview, nproj, 1f, nref.NativeScale, null, nref.ModelStem, nref.TextureStem, wanted: nref.Look);
                    return new(hullId, nworld, nview, nproj);
                }
            }
        }

        var model = ResolveShipModel(_previewCiv, hullId) ?? _fallbackModel ?? _shipStandInModel;
        var tex = ResolveShipTexture(_previewCiv, hullId) ?? _fallbackTexture;

        // P525 — frame the hull the way native's loadout geo pane does
        // (load.cpp:860-934): normalise the model to its own radius (not the
        // hull length — 1/length put the camera INSIDE small hulls) and sit the
        // eye at 2.4 x that normalised radius with a 50 degree FOV. See
        // Rendering/DockedHullPreviewFraming.cs for the pure math + citations.
        float radius = Rendering.ShipRenderScale.RenderRadius(model);
        float scale = Rendering.DockedHullPreviewFraming.NormaliseScale(radius);

        var world = Rendering.DockedHullOrbit.World(_hullPreviewSpin);
        var eye = new Vector3(0f, 0f, Rendering.DockedHullPreviewFraming.EyeDistance(1f));
        var view = Matrix.CreateLookAt(eye, Vector3.Zero, Vector3.Up);
        var proj = Matrix.CreatePerspectiveFieldOfView(
            Rendering.DockedHullPreviewFraming.FovRadians,
            GraphicsDevice.Viewport.AspectRatio, 0.1f, 40f);

        _shipRenderer.Draw(model, world, view, proj, 1f, scale, tex);
        // Hardpoints already use game hull units; the Meshy fallback preview
        // normalises its rendered hull to radius one.
        float hullRadius = _shopCatalog?.Hulls.FirstOrDefault(h => h.HullId == hullId).Length * .5f ?? 0;
        return new(hullId, Matrix.CreateScale(hullRadius > 0 ? 1f / hullRadius : 1f) * world, view, proj);
    }

    /// <summary>P544 — the cached per-type native visual (model / directional /
    /// billboard / box) resolved from the loaded static core; an unknown type
    /// or missing core resolves to the box.</summary>
    private ProbeRenderer? ProbeRendererFor(short typeId)
    {
        if (_probeTypes.TryGetValue(typeId, out var cached)) return cached;
        ProbeRenderer? renderer = null;
        if (_shopCatalog?.ProbeTypes?.TryGetValue(typeId, out var type) == true)
        {
            Texture2D? texture = null;
            try
            {
                var mdl = MdlFile.Parse(AssetSources.ReadAllBytes(_assets, type.ModelName + ".mdl"));
                string? stem = ProbeModelSource.ResolveTextureStemFor(mdl, type.TextureName, type.ModelName,
                    name => _assets.Exists(name + ".mdl"));
                if (stem is not null)
                {
                    var decoded = Rendering.NativeStationTexture.Decode(GraphicsDevice, _assets, stem);
                    texture = new Texture2D(GraphicsDevice, decoded.Width, decoded.Height);
                    texture.SetData(MdlTextureDecoder.ToPremultipliedRgba(decoded));
                }
                renderer = new ProbeRenderer(GraphicsDevice, mdl.Meshes, texture, _hdMaterials, _assets, type.ModelName, stem, mdl.LodLevels) { Lights = mdl.Lights, Remodels = _nativeShipRenderer };
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
            {
                texture?.Dispose();
                Console.WriteLine($"[hd] probe type {typeId} unavailable ({e.Message}); using canonical probe");
            }
        }
        _probeTypes[typeId] = renderer;
        return renderer;
    }

    private ProjectileVisual ResolveProjectileVisual(short typeId)
    {
        if (_projectileVisuals.TryGetValue(typeId, out var v)) return v;
        var visual = _projectileTypes is { } types && types.TryGetValue(typeId, out var p)
            ? ProjectileVisual.Resolve(p)
            : ProjectileVisual.Box();
        _projectileVisuals[typeId] = visual;
        return visual;
    }

    /// <summary>P544 — the cross-section size fed to the near-camera cull: the
    /// largest lateral extent of the round's rendered geometry (billboard/model
    /// = its sprite radius; directional/decal = its width) so a huge round near
    /// the eye is culled conservatively.</summary>
    private static float ProjectileCullWidth(ProjectileVisual v) => v.Kind switch
    {
        ProjectileVisualKind.Billboard => Math.Max(v.EffectiveWidth, 2f * v.Radius),
        ProjectileVisualKind.Model => Math.Max(v.EffectiveWidth, 2f * v.Radius),
        ProjectileVisualKind.Directional => v.EffectiveWidth,
        _ => v.EffectiveWidth,
    };

    /// <summary>P288 — the imported content missile model for a fired missile's
    /// real type, else null (the caller then uses the native-.mdl demo
    /// renderer). Uses the static core's missile table the same way the server
    /// maps type→ModelName.</summary>
    private XnaModel? PickMissileModel(short typeId)
    {
        if (_shopCatalog is null) return null;
        var asset = Rendering.MissileModelSource.ResolveImportedAsset(typeId, _shopCatalog.MissileTypes);
        if (asset is null) return null;
        return _missileModels.TryGetValue(asset, out var m) ? m : null;
    }

    /// <summary>The scale native draws this missile type's model with.</summary>
    private float MissileScale(short typeId) => _nativeMissileRenderer.ScaleOf(typeId, _shopCatalog?.MissileTypes);

    /// <summary>Draw an imported content missile model (same FBX/cull-none
    /// conventions as the ship models, with the ship nose-alignment so the
    /// nose points along the world transform's forward). P336 — folds in the
    /// per-model scale (<see cref="_missileScaleByModel"/>) so the content
    /// model renders at its real native-.mdl size, exactly as
    /// <see cref="ShipRenderer.Draw"/>'s <c>worldScale</c> does for ships.
    /// P337 — binds the real Meshy baseColor (<paramref name="texture"/>, may
    /// be null for an untextured fallback). P530 — <paramref name="lighting"/>
    /// is the current sector's native bidirectional lighting; when supplied the
    /// shared <see cref="SectorLightingEffect"/> replaces the stock rig (key +
    /// blue back-light + 0.25 ambient, specular zero, third light off), which
    /// also drops the P337 ambient lift (native has neither headlight nor lift).
    /// When null the legacy P337 stock rig is kept (back-compat / non-scene
    /// callers).</summary>
    private void DrawMissileContentModel(XnaModel model, Matrix world, Matrix view, Matrix projection,
        Texture2D? texture, SectorLighting? lighting = null)
    {
        float scale = _missileScaleByModel.TryGetValue(model, out var s) && s > 0f ? s : 1f;
        var localScale = Matrix.CreateScale(scale);
        var gd = GraphicsDevice;
        // P530 — explicit render state for the content-missile pass (the P529
        // discipline): pin blend/depth/rasterizer/sampler so it never inherits
        // a SpriteBatch HUD leftover. CullNone because the FBX winding is
        // back-facing to MonoGame's default CCW-front (like the ship models).
        gd.BlendState = BlendState.Opaque;
        gd.DepthStencilState = DepthStencilState.Default;
        gd.RasterizerState = RasterizerState.CullNone;
        gd.SamplerStates[0] = SamplerState.LinearClamp;
        foreach (var mesh in model.Meshes)
        {
            foreach (var effect in mesh.Effects)
            {
                if (effect is not BasicEffect basic) continue;
                basic.World = mesh.ParentBone.Transform * Rendering.ShipRenderer.SharedNoseAlignment * localScale * world;
                basic.View = view;
                basic.Projection = projection;
                if (lighting is { } lp)
                {
                    SectorLightingEffect.Apply(basic, lp);   // P530 — native sector lighting
                    // P530 readability floor for the textured-Meshy content
                    // missiles, same as the ship path (see ShipAmbientFloor).
                    basic.AmbientLightColor = Rendering.Sky.HullLight.ShipAmbient(lp);
                }
                else
                {
                    basic.EnableDefaultLighting();                               // P337 legacy
                    basic.AmbientLightColor = Rendering.ShipRenderer.ShipAmbient;
                }
                basic.Texture = texture;                                         // P337
                basic.TextureEnabled = texture is not null;
            }
            mesh.Draw();
        }
    }
}
