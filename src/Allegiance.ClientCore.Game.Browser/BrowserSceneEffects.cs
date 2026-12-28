using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>Browser scene state, bounded/reused across frames. Draw eligibility is
/// supplied by the battle scene; this class never discovers hidden ships.</summary>
public sealed class BrowserSceneEffects
{
    public VisualOptions Visuals { get; set; } = new();
    public Dictionary<short, WarpBombVisual.Countdown> BombCountdowns { get; } = new();
    public WarpTransitFlash Flash { get; } = new();
    public WarpTransitParticles Particles { get; } = new();
    public WarpPulseController Pulses { get; } = new();
    public List<NavStrobeView> Strobes { get; } = new(128);
    public List<WarpSparkView> Sparks { get; } = new(512);
    public List<DataWarpIGC> Warps { get; } = new(16);
    public List<GlimpseTarget> Glimpses { get; } = new(16);
    /// <summary>P1069 — the desktop P358/P363 pools: exhaust particles and the
    /// per-ship ribbon history, plus this frame's gathered emitter inputs.</summary>
    public ShipEngineTrailParticles Engines { get; } = new();
    public ShipMotionTrailRibbons Motion { get; } = new();
    public List<EngineTrailShip> EngineTrailShips { get; } = new(64);
    public List<EngineGlowView> Glows { get; } = new(64);
    /// <summary>NG4 — side-coloured halos; empty unless <c>visuals.engine.factionTint</c> is on.</summary>
    public List<EngineHaloView> GlowHalos { get; } = new();
    /// <summary>NG4C — lit nozzle openings; empty unless <c>visuals.engine.nozzleGlow</c> is on.</summary>
    public List<EngineDiscView> GlowDiscs { get; } = new();
    private readonly EngineGlowRamp _glowRamp = new();
    /// <summary>P1069 — the browser-only reduced-effect decision (P1066
    /// FullEffectLoad). Exhaust goes off first; glow and ribbons stay.</summary>
    public bool FullEffectLoad { get; set; } = true;
    private readonly Dictionary<short, float> _thrustPower = new(64);
    private readonly List<AlephTransitSignal> _signals = new(16);
    private readonly Dictionary<short, short> _lastSector = new(64);
    private readonly Dictionary<short, (SimVec Position, long Frame)> _lastPosition = new(64);
    private readonly TeleportEmitter[] _emitters = new TeleportEmitter[64];
    private readonly ITrailRandom _random = new RandomTrailSource(1066);
    private int _emitterCount, _warpCount = -1, _clusterCount = -1;
    private long _generation = -1, _viewGeneration = -1;
    private short? _sector, _own;
    private double _accumulator;
    private double _now;
    private long _frame;
    private (SimVec Position, SimVec Velocity, SimVec Forward, SimVec Right, float Radius)? _burst;
    public Func<short, float> PulseStrength { get; }

    private WarpRenderer? _warpRenderer;
    private readonly Action<short> _triggerSwell;
    public BrowserSceneEffects()
    {
        PulseStrength = id => Visuals.IsOn(VisualFlags.AlephGlimpseKey) ? Pulses.Strength(id, _now) : 0f;
        _triggerSwell = id => _warpRenderer?.TriggerTransit(id);
    }

    public void Reset()
    {
        _generation = _viewGeneration = -1; _sector = _own = null; _warpCount = _clusterCount = -1;
        BombCountdowns.Clear();
        Flash.Reset(); Particles.Reset(); Pulses.Reset(); _lastSector.Clear(); _lastPosition.Clear();
        Warps.Clear(); Glimpses.Clear(); Strobes.Clear(); Sparks.Clear(); _signals.Clear();
        Engines.Reset(); Motion.Reset(); EngineTrailShips.Clear(); Glows.Clear(); GlowHalos.Clear(); GlowDiscs.Clear(); _thrustPower.Clear(); _glowRamp.Clear();
        _burst = null; _accumulator = 0; _emitterCount = 0; _frame = 0;
    }

    public void BeginFrame(ClientWorld world, ShipEntity own, float dt, double now, WarpRenderer? warpRenderer = null, short? viewSector = null)
    {
        if (_generation != world.MissionGeneration || _own != own.ShipId)
        {
            Reset(); _generation = world.MissionGeneration; _own = own.ShipId;
        }
        _warpRenderer = warpRenderer;
        short sector = viewSector ?? own.SectorId;
        _now = now; _frame++;
        if (_viewGeneration != world.SectorGeneration || _sector != sector)
        {
            _viewGeneration = world.SectorGeneration; _sector = sector; _warpCount = -1;
            // Same per-view reset as desktop GatherRenderPoses: an old sighting
            // in another view is not evidence that this ship just arrived here.
            Particles.Reset(); Pulses.Reset(); _lastPosition.Clear(); _lastSector.Clear();
            // P1069 — desktop FlightEffectPools.BeginView clears the same way.
            Engines.Reset(); Motion.Reset(); EngineTrailShips.Clear(); Glows.Clear(); GlowHalos.Clear(); GlowDiscs.Clear(); _thrustPower.Clear(); _glowRamp.Clear();
            _accumulator = 0; _burst = null; warpRenderer?.ResetTransits();
        }
        if (_warpCount != world.Warps.Count || _clusterCount != world.Clusters.Count)
        {
            Warps.Clear();
            foreach (var warp in world.Warps.Values)
                if (warp.ClusterId == sector) Warps.Add(warp);
            _warpCount = world.Warps.Count; _clusterCount = world.Clusters.Count;
        }
        Strobes.Clear(); _emitterCount = 0;
        EngineTrailShips.Clear(); Glows.Clear(); GlowHalos.Clear(); GlowDiscs.Clear();
        _glowRamp.BeginFrame(dt, now);
        // P1069 — reduced effect load turns exhaust off FIRST (the pool is
        // cleared and nothing new is emitted); nozzle glow and ribbons stay.
        // desktop FlightEffectPools.Advance ages every pool each frame.
        if (!FullEffectLoad) Engines.Reset(); else Engines.Update(dt);
        Motion.Advance(dt);
        Particles.Update(dt);
        if (_burst is { } burst)
        {
            NativeScene.EmitTransitBurst(Particles, burst.Position, burst.Velocity,
                burst.Forward, burst.Right, burst.Radius, _random);
            _burst = null;
        }
        world.DrainAlephTransits(_signals);
        // Drain even when disabled; enabling later must not replay old transits.
        for (int i = _signals.Count - 1; i >= 0; i--)
            if (!world.Warps.TryGetValue(_signals[i].WarpId, out var warp) || warp.ClusterId != sector)
                _signals.RemoveAt(i);
        AlephVisuals.DispatchTransits(Visuals, _signals, Pulses,
            _triggerSwell, null, now);
        WarpBombVisual.Capture(world, BombCountdowns);
    }

    /// <summary>Called only after the hull passes sector/scanner and camera culling.
    /// Native teleport intent: effect/thinggeo.cpp:503-528,619-696.</summary>
    public void GatherShip(ClientWorld world, ShipEntity ship, SimVec position, SimVec velocity,
        Orientation orientation, DataHullTypeIGC? hull, float dt, long localMs, WarpRenderer? warpRenderer = null,
        bool standIn = true, float opacity = 1f)
    {
        float radius = (hull?.Length ?? 2) * .5f;
        // NL1 — a hull drawn with its native model has that model's lights; the caller adds them where it draws the hull.
        NativeScene.AppendShipStrobes(position, orientation, radius, standIn, (float)_now, Strobes, opacity);
        if (ship.StatusSectorKnown)
        {
            if (_lastSector.TryGetValue(ship.ShipId, out short previous) && previous != ship.SectorId)
                for (int i = 0; i < Warps.Count; i++)
                {
                    var warp = Warps[i];
                    if (world.Warps.TryGetValue(warp.DestinationId, out var partner) && partner.ClusterId == previous)
                    { AlephVisuals.TriggerTransit(Visuals, warp.WarpId, Pulses, _triggerSwell, _now); }
                }
            _lastSector[ship.ShipId] = ship.SectorId;
        }
        // A culled ship has no previous render frame here. Re-entering the
        // camera uses wire velocity, never a many-frame displacement / one dt.
        SimVec frameVelocity = dt > 1e-5f && _lastPosition.TryGetValue(ship.ShipId, out var last) && last.Frame == _frame - 1
            ? (position - last.Position) / dt : velocity;
        _lastPosition[ship.ShipId] = (position, _frame);
        float distance = float.MaxValue;
        SimVec nearest = default;
        for (int i = 0; i < Warps.Count; i++)
        {
            var warp = Warps[i];
            var p = new SimVec(warp.Position[0], warp.Position[1], warp.Position[2]);
            float dsq = (p - position).LengthSquared();
            if (dsq < distance) { distance = dsq; nearest = p; }
        }
        float eta = distance == float.MaxValue ? -1 : RipcordLeadup.AlephEta(position, velocity, nearest);
        float ripcord = -1;
        long? start = ship.ShipId == _own ? world.RipcordActiveSinceLocalMs
            : world.TryGetRemoteRipcord(ship.ShipId, out long began) ? began : null;
        if (hull is { } h && start.HasValue)
        {
            float ga = world.GlobalAttributesFor(ship.SideId).Get(GlobalAttributeSet.RipcordTime);
            ripcord = RipcordLeadup.TimeUntilTeleport(start, localMs, ga > 0 ? h.RipcordSpeed / ga : h.RipcordSpeed, world.TimeScale);
        }
        float until = RipcordLeadup.SelectTeleportTime(ripcord, eta);
        if (until >= 0 && _emitterCount < _emitters.Length)
            _emitters[_emitterCount++] = new(ship.ShipId, position, frameVelocity,
                orientation.GetForward(), orientation.GetRight(), radius, until);
    }

    /// <summary>P1069 — gather one roster ship's three engine effects for this
    /// frame, exactly as the desktop pose pass does: the afterburner power ramp
    /// (every frame, so a camera-culled ship still decays), the nozzle glow and
    /// the ribbon anchor. Native: AddThrustParticles thinggeo.cpp:758-917;
    /// RenderGlow thinggeo.cpp:1419-1443; TrailGeo efgeo.cpp:492-661.
    /// <paramref name="frames"/>/<paramref name="nativeScale"/> are the hull's authored hardpoints: a glow
    /// at every <c>"thrust"</c> frame (NG4), the ribbon head at the <c>"trail"</c> frame, and one ribbon per
    /// thrust frame with <c>trail.perEngine</c> (P1154). Null frames = a stand-in, or a mesh not resident
    /// yet: glow and ribbon use the radius-based anchors. <paramref name="drawGlow"/> is false for the ship
    /// whose cockpit the camera is in: its hull is not drawn, and some nozzles sit ahead of the
    /// ship's centre, so their glows would show in the view. <paramref name="nozzles"/> are the same model's
    /// measured openings, needed only with <c>engine.nozzleGlow</c>.</summary>
    public void GatherEngines(ClientWorld world, ShipEntity ship, SimVec position, SimVec velocity, Orientation orientation,
        DataHullTypeIGC? hull, float dtSec, IReadOnlyList<MdlFrame>? frames = null, float nativeScale = 1f,
        bool drawGlow = true, IReadOnlyList<EngineNozzle>? nozzles = null)
    {
        float radius = (hull?.Length ?? 2) * .5f;
        int stateM = ship.Latest?.StateM ?? 0;
        float throttle = ship.Latest?.Controls.Throttle ?? 0f;
        // Browser has no granted loadout for remote ships (and no shop session for
        // the own ship): the desktop's remote path is the documented
        // StateM-afterburner-bit approximation; lifepods still never boost.
        bool lifepod = hull?.HasCapability(DataHullTypeIGC.HabmLifepod) == true;
        bool mounted = ShipEffectRules.HasAfterburner(false, false, lifepod);
        float power = NativeScene.ThrustPower(mounted,
            (stateM & ShipControlState.AfterburnerButton) != 0, _thrustPower.GetValueOrDefault(ship.ShipId), dtSec);
        _thrustPower[ship.ShipId] = power;
        if (FullEffectLoad && power > 0f)
            EngineTrailShips.Add(new EngineTrailShip(ship.ShipId, position, velocity, orientation, radius, power));
        if (!world.TryGetSideColor(ship.SideId, out float r, out float g, out float b))
        {
            // No roster colour yet — native's absent-side gray (desktop fallback).
            r = 0.5f; g = 0.5f; b = 0.5f;
        }
        if (drawGlow && radius > 0f)
        {
            var level = _glowRamp.Step(ship.ShipId, ship.HullId, mounted, stateM, throttle, Visuals);
            Vector3? tint = Visuals.IsOn(VisualFlags.EngineFactionTintKey) ? new Vector3(r, g, b) : null;
            if (Visuals.IsOn(VisualFlags.EngineNozzleGlowKey) && !level.Booster)
                NativeScene.AppendCalmGlows(GlowDiscs, GlowHalos, position, orientation, radius, level.Value, nozzles, nativeScale, tint);
            else
                NativeScene.AppendShipGlows(Glows, GlowHalos, position, orientation, radius, level.Value, frames, nativeScale, tint);
        }
        else _glowRamp.Remove(ship.ShipId);
        NativeScene.AppendMotionTrail(Motion, ship.ShipId, position, orientation, radius,
            frames, nativeScale, Visuals.IsOn(VisualFlags.TrailPerEngineKey), r, g, b);
    }

    /// <summary>NG4 — the engine glow of one drawn missile, once its engine is lit
    /// (<see cref="NativeScene.AppendMissileGlows"/>). <paramref name="orientation"/> is the one its mesh
    /// is drawn with. Drawn with the ship glows.</summary>
    public void GatherMissileGlows(ClientWorld world, MissileEntity missile, Orientation orientation,
        IReadOnlyList<SimVec> nozzles, float readyTime, float scale = 1f)
        => NativeScene.AppendMissileGlows(Glows, missile.Position, orientation, nozzles, world.MissileAgeSeconds(missile), readyTime, scale);

    public void FinishParticles(float dt)
    {
        NativeScene.EmitTeleportLeadup(Particles, _emitters.AsSpan(0, _emitterCount), dt, ref _accumulator, _random);
        Sparks.Clear(); Particles.CopyTo(Sparks);
    }

    public float EndFrame(ShipEntity own, SimVec position, SimVec velocity, Orientation orientation, float radius)
    {
        float flash = Flash.Update((float)_now, own.SectorId);
        if (Flash.JustTransited)
            _burst = (position, velocity, orientation.GetForward(), orientation.GetRight(), radius);
        return flash;
    }

    public void CollectGlimpsePreparationTargets(Matrix projection, int viewportHeight, List<GlimpseTarget> output)
        => AlephGlimpseRenderer.CollectPreparationTargets(Glimpses, projection, viewportHeight,
            PulseStrength, output, enabled: Visuals.IsOn(VisualFlags.AlephGlimpseKey));

    /// <summary>Current/navigation interests survive a disabled glimpse; queued
    /// destination-only posters do not. Also used before the Update-time pump
    /// so turning off cannot decode one more destination row before Draw.</summary>
    public void CollectPlanetInterest(ClientWorld world, short current, short? prefetch,
        Matrix projection, int viewportHeight, List<GlimpseTarget> preparation, List<string> planets)
    {
        CollectGlimpsePreparationTargets(projection, viewportHeight, preparation);
        planets.Clear();
        Add(current);
        if (prefetch is { } next && next != current) Add(next);
        foreach (var target in preparation) Add(target.DestSector);
        void Add(short sector)
        {
            if (!world.Clusters.TryGetValue(sector, out var cluster)) return;
            if (!string.IsNullOrEmpty(cluster.PlanetName)) planets.Add(cluster.PlanetName);
            if (NativeSkyRenderer.EnvironmentStem(cluster.PosterName) is { } nebula) planets.Add(nebula);
        }
    }

    public void GatherGlimpses(ClientWorld world, Vector3 eye)
    {
        Glimpses.Clear();
        if (!Visuals.IsOn(VisualFlags.AlephGlimpseKey)) return;
        for (int i = 0; i < Warps.Count; i++)
        {
            var warp = Warps[i];
            if (WarpDestinationResolver.DestinationSector(world.Warps, warp.WarpId) is not { } destination ||
                !world.Clusters.TryGetValue(destination, out var cluster)) continue;
            float dx = warp.Position[0] - eye.X, dy = warp.Position[1] - eye.Y, dz = warp.Position[2] - eye.Z;
            Glimpses.Add(new(warp, destination, cluster, dx * dx + dy * dy + dz * dz));
        }
    }
}
