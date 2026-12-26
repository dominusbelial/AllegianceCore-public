using System;
using System.Collections.Generic;
using Allegiance.Core;
using Allegiance.Core.Rendering;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>P1066 shared native scene primitives. Explicit inputs keep desktop
/// orchestration and browser lifecycle independent. Reuse caller-owned buffers;
/// future engine (B2) and combat (B3) passes follow this prepare/draw boundary.</summary>
public static class NativeScene
{
    /// <summary>Native cluster rig: WinTrek/WinTrek.cpp:3634-3640;
    /// Igc/clusterIGC.h:306-334. Unknown clusters keep the desktop fallback.</summary>
    public static SectorLighting Light(DataClusterIGC? cluster) => cluster is { } c
        ? SectorLighting.FromCluster(c.LightDirection, c.LightColor)
        : SectorLighting.FromCluster(null, 0xFFFFFFFF);

    /// <summary>Existing port shimmer, not a native viewport effect.
    /// Native cloak state: WinTrek/consoledata.cpp:480-489,565-575.</summary>
    public static float Opacity(bool cloaked, double seconds) => cloaked ? Flight.CloakVisual.Opacity(seconds) : 1f;

    public static void DrawSky(ISkyRenderer sky, Matrix view, Matrix projection, Vector3 eye, SpaceVisualFrame frame)
        => sky.Draw(view, projection, eye, frame);

    public static void GatherDust(VisualOptions visuals, SubtleDust subtleDust, DebrisGeo debrisGeo,
        SpaceVisualFrame spaceFrame, Vector3 cameraEye, Matrix view, Matrix proj, double gameSeconds,
        List<AmbientDustView> output, BoundingFrustum? frustum = null, bool advance = true)
    {
        // advance: false re-projects the field for another view of the same frame
        // (the VR client's second eye) without stepping it a second time.
        if (visuals.IsOn(VisualFlags.SubtleDustKey))
        {
            if (advance) subtleDust.Step(cameraEye, debrisGeo.Density, spaceFrame.Cut);
            output.Clear();
            for (int i = 0; i < subtleDust.Grains.Count; i++)
            {
                var grain = subtleDust.Grains[i];
                float half = grain.HalfExtent / proj.M22;
                if (frustum?.Contains(new BoundingSphere(grain.Position - cameraEye, half * 1.414214f)) == ContainmentType.Disjoint) continue;
                float brightness = grain.Brightness * SubtleDust.DistanceFade(Vector3.Distance(grain.Position, cameraEye));
                output.Add(new AmbientDustView(
                    new SimVec(grain.Position.X, grain.Position.Y, grain.Position.Z),
                    half, new Vector3(brightness)));
            }
        }
        else
        {
            subtleDust.Reset();
            var axes = CameraAxes.From(view);                  // debrisgeo.cpp:62-65
            if (advance) debrisGeo.Step(
                new SimVec(cameraEye.X, cameraEye.Y, cameraEye.Z),
                new SimVec(axes.Forward.X, axes.Forward.Y, axes.Forward.Z),
                new SimVec(axes.Right.X, axes.Right.Y, axes.Right.Z),
                new SimVec(axes.Up.X, axes.Up.Y, axes.Up.Z),
                proj.M22,                                      // focus = cot(vFOV/2)
                (float)gameSeconds);
            float debrisFocus = proj.M22;
            output.Clear();
            for (int i = 0; i < debrisGeo.Points.Count; i++)
            {
                var pt = debrisGeo.Points[i];
                float age = (float)gameSeconds - pt.StartTime;
                float bright = DebrisGeo.Brightness(age);
                if (bright <= 0f) continue;
                float rx = pt.Position.X - cameraEye.X, ry = pt.Position.Y - cameraEye.Y, rz = pt.Position.Z - cameraEye.Z;
                float dsq = rx * rx + ry * ry + rz * rz;
                // Native Render skips grains within 20 m of the camera (debrisgeo.cpp:177).
                if (dsq <= DebrisGeo.NearCameraSkipSquared) continue;
                // P503: native DrawDecal scale = 0.1/focus is a CONSTANT world
                // half-extent for every grain (context.cpp:2317, debrisgeo.cpp:166);
                // the perspective divide then makes a grain subtend 0.1/distance of
                // the screen height — smaller the farther away. The P449a formula
                // (0.1/focus)·distance·Calibration gave every grain a constant
                // ~1.3% of screen height regardless of depth → the "bubbles".
                float half = AmbientDustRenderer.DecalHalfExtent(debrisFocus);
                if (frustum?.Contains(new BoundingSphere(new Vector3(pt.Position.X, pt.Position.Y, pt.Position.Z) - cameraEye,
                        half * 1.414214f)) == ContainmentType.Disjoint) continue;
                output.Add(new AmbientDustView(
                    pt.Position,
                    half,
                    new Vector3(bright * pt.Colour.X, bright * pt.Colour.Y, bright * pt.Colour.Z)));
            }
        }
    }

    /// <summary>Authored station lights: effect/thinggeo.cpp:1482-1510,1618-1630.</summary>
    public static void AppendStationLights(NativeStationRenderer renderer, string model, Vector3 position, Matrix rotation, float radius, float scale, Vector3 eye, Matrix view, Matrix projection, float width,
        float seconds, List<NavStrobeView> output)
    {
        AppendModelLights(ModelLightsLook.Classic, renderer.LightsFor(model), position, rotation, radius, scale, eye, view, projection, width, seconds, 1f, output, null);
    }

    /// <summary>NL1 — a probe's mesh is drawn without the turn a ship's or station's gets (<see cref="ProbeRenderer"/>); this
    /// takes it out of its lights as well.</summary>
    public static readonly Matrix ProbeRotation = Matrix.Invert(NativeStationResolver.NoseFlip);

    /// <summary>NL1 — the lights of any drawn model: ship, station or probe (thinggeo.cpp:1501-1511). In a new look they go to
    /// <paramref name="lamps"/>, relative to the camera, instead of <paramref name="output"/>.</summary>
    /// <param name="opacity">The opacity the hull itself is drawn with.</param>
    public static void AppendModelLights(ModelLightsLook look, IReadOnlyList<MdlLight> lights, Vector3 position, in Matrix rotation,
        float radius, float scale, Vector3 eye, in Matrix view, in Matrix projection, float width, float seconds, float opacity,
        List<NavStrobeView> output, List<LampView>? lamps)
    {
        if (lights.Count == 0) return;
        float pixels = NativeStationLights.PixelRadius(position - eye, radius, view, projection, width);
        if (pixels <= NativeStationLights.CutoffPixels) return;
        var local = NativeStationResolver.NoseFlip * Matrix.CreateScale(scale) * rotation;
        bool classic = look == ModelLightsLook.Classic || lamps is null;
        local.Translation = classic ? position : position - eye;
        if (classic) NativeStationLights.AppendLocal(lights, local, scale, seconds, opacity, output);
        else ModelLamp.Append(look, lights, local, scale, seconds, opacity, pixels, lamps!);
    }

    /// <summary>Native two-shell build art and rotations: effect/efgeo.cpp:99-227.</summary>
    public static void DrawBuilding(BuildingEffectRenderer renderer, ConstructionPhase phase,
        Vector3 eye, Matrix view, Matrix projection, float seconds)
        => renderer.Draw(phase, eye, view, projection, seconds);

    public static void DrawGlimpses(AlephGlimpseRenderer renderer, IReadOnlyList<GlimpseTarget> targets,
        Vector3 eye, Matrix view, Matrix projection, DataClusterIGC cluster,
        Func<short, float> strength, Func<short, int, int, float, bool> occluded)
        => renderer.Draw(targets, eye, view, projection, cluster, strength, occluded);

    /// <summary>The three lights the port invented for a hull that is not drawn with its native model (NL1).
    /// Identical P367 anchors and pulse arithmetic, without a per-ship list.
    /// LightsGeo::Render: effect/efapp.cpp:171-222. Pulse changes size, never RGB.</summary>
    public static void AppendShipStrobes(SimVec position, Orientation orientation, float radius,
        bool visible, float seconds, List<NavStrobeView> output, float opacity = 1f)
    {
        if (!visible || radius <= 0f) return;
        var right = orientation.GetRight();
        var backward = orientation.GetBackward();
        var timing = NavStrobeTiming.Native;
        AppendStrobe(new(position + (-right * (radius * NavStrobeLayout.WingSpanFraction)),
            timing with { Phase = 0f }, .95f, .10f, .050f), radius, seconds, output, opacity);
        AppendStrobe(new(position + (right * (radius * NavStrobeLayout.WingSpanFraction)),
            timing with { Phase = timing.Period * .5f }, .035f, .92f, .080f), radius, seconds, output, opacity);
        AppendStrobe(new(position + (backward * (radius * NavStrobeLayout.AftFraction)),
            timing with { Phase = timing.Period * .25f }, 1f, 1f, 1f), radius, seconds, output, opacity);
    }

    public static void AppendStrobe(NavStrobeAnchor anchor, float radius, float seconds, List<NavStrobeView> output, float opacity = 1f)
    {
        float pulse = NavStrobeMath.Pulse(seconds, anchor.Timing);
        if (pulse <= 0f) return;
        float half = pulse * radius * NavStrobeLayout.SizeFactor;
        output.Add(new(anchor.Position, half, new Vector3(anchor.R, anchor.G, anchor.B), opacity));
    }

    public static void EmitTransitBurst(WarpTransitParticles particles, SimVec position, SimVec velocity,
        SimVec forward, SimVec right, float radius, ITrailRandom random)
        => particles.EmitBurst(position, velocity, forward, right,
            radius > 0f ? radius : WarpTransitParticles.ShipRadiusDefault,
            WarpTransitParticles.EmissionClockSeconds, random);

    /// <summary>P781 fixed 60 Hz emission, at most four ticks after a hitch.
    /// Native intent: effect/thinggeo.cpp:619-696; cadence is the existing port policy.</summary>
    public static void EmitTeleportLeadup(WarpTransitParticles particles, ReadOnlySpan<TeleportEmitter> emitters,
        float frameSeconds, ref double accumulator, ITrailRandom random)
    {
        const float clock = WarpTransitParticles.EmissionClockSeconds;
        accumulator += frameSeconds;
        int ticks = 0;
        while (accumulator >= clock && ticks < 4)
        {
            accumulator -= clock;
            ticks++;
        }
        if (accumulator >= clock) accumulator %= clock;
        for (int tick = 0; tick < ticks; tick++)
            for (int i = 0; i < emitters.Length; i++)
            {
                ref readonly var e = ref emitters[i];
                particles.EmitTeleport(e.Position, e.FrameVelocity, e.Forward, e.Right,
                    e.Radius, e.TimeUntilTeleport, clock, random);
            }
    }

    // ── B2 engine effects (P358 exhaust, P365 nozzle glow, P363 ribbons) ──────

    /// <summary>Native afterburner power ramp rates (CafterburnerIGC::Update,
    /// Igc/afterburnerIGC.cpp:133-146; the port's documented ramp constants).</summary>
    public const float ThrustPowerOnRate = 6f, ThrustPowerOffRate = 3f;

    /// <summary>The ribbon's half-width per side as a fraction of hull radius:
    /// native <c>SetOrientation</c> stores <c>GetRight()·m_radius·0.25</c>
    /// (effect/thinggeo.cpp:1149-1183; trail width used at efgeo.cpp:492-661). One
    /// source of truth: <see cref="ShipMotionTrailRibbons.TrailWidthFraction"/>.</summary>
    public const float TrailWidthFraction = ShipMotionTrailRibbons.TrailWidthFraction;

    /// <summary>P358 — one frame of a ship's afterburner power ramp. Native
    /// <c>AddThrustParticles</c> emits only while <c>m_fThrustPower &gt; 0</c>
    /// (effect/thinggeo.cpp:760); a ship with no mounted afterburner is pinned
    /// to zero (native WinTrek.cpp:8005-8006).</summary>
    public static float ThrustPower(bool hasAfterburner, bool thrusting, float previous, float dtSec)
        => ShipEffectRules.ThrustPower(hasAfterburner, thrusting, previous, dtSec, ThrustPowerOnRate, ThrustPowerOffRate);

    /// <summary>P365 — native <c>UpdateGlow</c> input: full while the afterburner
    /// is engaged, otherwise the ordinary throttle glow (effect/thinggeo.cpp:440-455).
    /// <see cref="EngineGlowRamp"/> applies the optional thrust-key and fade rules.</summary>
    public static float NozzleGlow(bool hasAfterburner, int stateM, float throttle)
        => ShipEffectRules.NozzleGlow(hasAfterburner, (stateM & ShipControlState.AfterburnerButton) != 0, throttle);

    /// <summary>P365/NG4B — one glow decal at <paramref name="anchor"/>: native's colour ramp and size for a
    /// thrust value (effect/thinggeo.cpp:440-460). The half-extent is native's <c>m_scaleGlow * m_scale</c>
    /// (thinggeo.cpp:1435; the decal's corners lie that far along each axis, engine/context.cpp:211-224).
    /// <paramref name="modelScale"/> is the scale the model is drawn at: native has one <c>m_scale</c> for
    /// mesh, frames and glow (thinggeo.cpp:1073,1187,1485).</summary>
    public static EngineGlowView GlowView(SimVec anchor, float value, float modelScale)
    {
        var (r, g, b, scale) = EngineNozzleGlow.Compute(value);
        return new EngineGlowView(anchor, scale * modelScale, new Vector3(r, g, b));
    }

    /// <summary>NG4 — every engine glow of one ship. Native <c>RenderGlow</c> draws one decal at each frame
    /// whose name contains <c>"thrust"</c>, all with the ship's one colour and size, and nothing while that
    /// size is 0 or when the model has no such frame (<c>effect/thinggeo.cpp:1419-1443</c>).
    /// <paramref name="nativeScale"/> is the drawn hull's model scale and sets the glow size
    /// (<see cref="GlowView"/>). <paramref name="frames"/> null = the hull draws a stand-in with no native
    /// frames: one glow at the radius-based aft centre, sized by
    /// <see cref="EngineNozzleGlowRenderer.StandInScale"/>. <paramref name="sideColor"/> is set only by
    /// <c>visuals.engine.factionTint</c> (<see cref="EngineFactionGlow"/>).</summary>
    public static void AppendShipGlows(List<EngineGlowView> glows, List<EngineHaloView> halos, SimVec position,
        Orientation orientation, float radius, float value, IReadOnlyList<MdlFrame>? frames, float nativeScale,
        Vector3? sideColor = null)
    {
        if (!(value > 0f)) return;
        if (frames is null)
        {
            Append(GlowView(position + orientation.GetBackward() * (radius * EngineNozzleGlowRenderer.AftCenterFraction),
                value, radius * EngineNozzleGlowRenderer.StandInScale));
            return;
        }
        var glow = GlowView(position, value, nativeScale);
        for (int i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            if (NativeFrameAnchors.IsThrust(frame))
                Append(glow with { Position = position + NativeFrameAnchors.WorldOffset(
                    new SimVec(frame.Position[0], frame.Position[1], frame.Position[2]), nativeScale, orientation) });
        }

        void Append(in EngineGlowView nozzle)
        {
            if (sideColor is not { } side) { glows.Add(nozzle); return; }
            halos.Add(EngineFactionGlow.Halo(nozzle, value, side));
            glows.Add(EngineFactionGlow.Core(nozzle, value));
        }
    }

    /// <summary>NG4C — every engine of one ship in the calmer look of <c>visuals.engine.nozzleGlow</c>
    /// (<see cref="EngineCalmGlow"/>): one disc and one halo per <c>"thrust"</c> frame, nothing at level 0.
    /// <paramref name="nozzles"/> are the drawn model's (<see cref="EngineNozzles.Measure"/>); null = a
    /// stand-in hull, which gets one nozzle where <see cref="AppendShipGlows"/> puts its glow.</summary>
    public static void AppendCalmGlows(List<EngineDiscView> discs, List<EngineHaloView> halos, SimVec position,
        Orientation orientation, float radius, float value, IReadOnlyList<EngineNozzle>? nozzles, float nativeScale,
        Vector3? sideColor = null)
    {
        if (!(value > 0f)) return;
        SimVec right = orientation.GetRight(), up = orientation.GetUp();
        if (nozzles is null)
        {
            Append(position + orientation.GetBackward() * (radius * EngineNozzleGlowRenderer.AftCenterFraction),
                new EngineNozzle(SimVec.Zero, EngineNozzles.DefaultRadius, float.MaxValue), radius * EngineNozzleGlowRenderer.StandInScale);
            return;
        }
        for (int i = 0; i < nozzles.Count; i++)
            Append(position + NativeFrameAnchors.WorldOffset(nozzles[i].Centre, nativeScale, orientation), nozzles[i], nativeScale);

        void Append(SimVec at, in EngineNozzle nozzle, float scale)
        {
            var halo = EngineCalmGlow.Halo(at, nozzle, scale, value, sideColor);
            halos.Add(halo);
            discs.Add(EngineCalmGlow.Disc(at, nozzle, scale, value, right, up, halo.Rgb));
        }
    }

    /// <summary>NG4 — a missile's engine glow. Native lights it on the first update after
    /// <c>m_timeActivate = fired + readyTime</c>, by setting afterburner power 1 on the same
    /// <c>ThingGeo</c>, and nothing ever turns it off (<c>Igc/missileigc.cpp:104,363,416</c>), so it is at
    /// full thrust or absent. <paramref name="nozzles"/> are the drawn mesh's "thrust" points
    /// (<see cref="NativeMissileRenderer.NozzlesFor"/>) and <paramref name="orientation"/> is the one the
    /// mesh is drawn with. Sized as a ship's glow (<see cref="GlowView"/>); the client draws missile meshes
    /// at scale 1.</summary>
    public static void AppendMissileGlows(List<EngineGlowView> glows, SimVec position, Orientation orientation,
        IReadOnlyList<SimVec> nozzles, double ageSeconds, float readyTime, float scale = 1f)
    {
        if (!(ageSeconds > readyTime)) return;
        for (int i = 0; i < nozzles.Count; i++)
            glows.Add(GlowView(position + nozzles[i] * scale * orientation, 1f, scale));
    }

    /// <summary>P363 — feed one ship's ribbon anchor/right/colour to the pool, with no
    /// native model frames (the hull draws a stand-in): the documented port-only centre
    /// anchor, right <c>GetRight()·radius·0.25</c>, real side colour. Kept for callers that
    /// have no decoded <c>.mdl</c>; native-model callers use the frames overload below.</summary>
    public static void AppendMotionTrail(ShipMotionTrailRibbons trail, short shipId, SimVec position,
        Orientation orientation, float radius, float r, float g, float b)
        => trail.SetShip(shipId, position, orientation, radius, frames: null, nativeScale: 1f,
            perEngine: false, r, g, b);

    /// <summary>P1154 — feed one ship's ribbon(s) from its native model frames: the authored
    /// <c>"trail"</c> hardpoint (native's single ribbon, thinggeo.cpp:929-954) or, with
    /// <paramref name="perEngine"/> (<c>trail.perEngine</c>), one ribbon per distinct
    /// <c>"thrust"</c> frame with the capped half-width. <paramref name="frames"/> null = the
    /// hull has no resident native model (stand-in) → the centre anchor; a model with frames
    /// but no <c>"trail"</c> frame draws no ribbon at all, exactly as native.</summary>
    public static void AppendMotionTrail(ShipMotionTrailRibbons trail, short shipId, SimVec position,
        Orientation orientation, float radius, IReadOnlyList<MdlFrame>? frames, float nativeScale,
        bool perEngine, float r, float g, float b)
        => trail.SetShip(shipId, position, orientation, radius, frames, nativeScale, perEngine, r, g, b);
}
