using System.Net.Http;
using System.Net.Http.Json;
using System.Linq;
using System.Text;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Diagnostics;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.MonoGame.Chat;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.QuickChat;
using Allegiance.ClientCore.MonoGame.Capture;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Audio;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;
using XnaModel = Microsoft.Xna.Framework.Graphics.Model;
using NumericsVec2 = System.Numerics.Vector2;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// The session slice of <see cref="Game1"/> (P384 stage-5 split from <c>Game1.cs</c>).
/// Partial class — shares the <c>Game1</c> type, so private field/method access
/// across the split files is unaffected.
/// </summary>
public sealed partial class Game1
{


    /// <summary>Everything needed to boot <see cref="Game1"/> — which mode it
    /// starts in (lobby vs direct connect) and the config each mode needs.
    /// Built by <c>Program.cs</c> from the CLI args.</summary>
    public sealed partial class LaunchOptions
    {
        public Allegiance.SinglePlayer.Benchmark.BenchmarkCommand? Benchmark;

        /// <summary>P889 — the bounded per-machine sizing calibration
        /// (<c>--calibrate [size]</c>); null for an ordinary launch.</summary>
        public Allegiance.SinglePlayer.Benchmark.SizingCalibrationCommand? Calibration;
        public bool StartTraining;
        // WinTrek/trekapp.cpp:518-521; trainingscreen.cpp:105-108.
        public static bool TakeTrainingSwitch(ref string[] arguments)
        {
            bool requested = arguments.Contains("-training") || arguments.Contains("--training");
            arguments = arguments.Where(a => a is not ("-training" or "--training")).ToArray();
            return requested;
        }
        public string PlayerName = "monogame";
        public string? BenchmarkCollectorUrl;

        /// <summary>Non-null selects DIRECT connect (skip the lobby), connecting
        /// straight to <see cref="DirectPort"/> on loopback — the unchanged
        /// <c>[host] [port] [name]</c> dev/testing shortcut.</summary>
        public string? DirectHost;

        public ushort DirectPort;

        /// <summary>Base URL of the lobby directory whose <c>/api/servers</c>
        /// the server-browser state polls. Default documented in
        /// <see cref="ServerListing.LobbyUrlDefault"/>.</summary>
        public string LobbyUrl = ServerListing.LobbyUrlDefault;

        public Allegiance.ClientCore.Session.JoinLinkLaunch? JoinLinkLaunch;

        /// <summary>
        /// P731 — when true (no game-starting positional args, no capture, no
        /// inspect), boot into the intro screen ("choose single player or
        /// multiplayer at start", native's introscreen.cpp) instead of the
        /// lobby. Command-line args (<c>[host] [port] [name]</c>, capture,
        /// inspect) still bypass the intro entirely.
        /// </summary>
        public bool Intro = false;

        /// <summary>P306 — when non-null, this launch is a HEADLESS video
        /// capture: connect to the given host:port, render the whole fleet
        /// from an automatic overview camera into an offscreen
        /// <see cref="RenderTarget2D"/>, save a real PNG frame sequence
        /// (P207 offscreen-render recipe), log real render FPS, and exit
        /// after <see cref="CaptureSpec.DurationSeconds"/>. Skips the
        /// side-select / ready-check screens automatically.</summary>
        public CaptureSpec? Capture;

        /// <summary>P385 — client-only <c>--debugMode</c> launch flag (no wire
        /// exposure; paired by hand with the server's
        /// <c>liveSettings.debugMode</c> while testing). It drops the capture-
        /// overview camera to native's real default vertical FOV (100° → 50°,
        /// s_fDefaultFOV = 50°), so live framing can be compared against native
        /// without a permanent change. The in-flight chase/cockpit/missile cameras
        /// are <b>not</b> affected: P449b made those default to 50° in BOTH modes
        /// (see <see cref="FlightFovDegrees"/>), so --debugMode's only FOV effect
        /// left is the capture overview.</summary>
        public bool DebugMode;

        /// <summary>Initial window / back-buffer size in pixels (<c>--window WxH</c>).
        /// Null keeps the 1280×720 default. Client-only launch setting for clean,
        /// fixed-size recordings (e.g. 2560×1440 for YouTube); never sent on the wire.</summary>
        public int? WindowWidth;
        public int? WindowHeight;
        /// <summary><c>--borderless</c>: no title bar/frame, window at the screen's top-left, so a
        /// recording can use the full monitor height (e.g. 3840×2160 on a 2160-px-tall screen).</summary>
        public bool Borderless;

        /// <summary>P448b — render REMOTE ships through the P448a dead-reckoner
        /// (replay the real flight model forward from each update to "now") instead
        /// of their raw last-known pose. Default <b>ON</b>; the client-only
        /// <c>--noDeadReckon</c> launch flag (paired by hand with the server's
        /// liveSettings philosophy while testing, mirroring P385's --debugMode) turns
        /// it OFF and returns remote ships to their raw poses, for a cheap A/B
        /// comparison without touching the wire. Never sent on the wire. The local
        /// player's own ship is always rendered on its raw pose regardless (that is
        /// P447, out of scope).</summary>
        public bool RemoteShipDeadReckoning = true;

        /// <summary>P813b — EXPERIMENTAL (default OFF): render REMOTE ships through
        /// the cubic-Hermite interpolator on one render clock (RemoteShipHermiteInterpolator),
        /// drawing each ship slightly behind real time at an adaptive delay sized to
        /// its measured update cadence, instead of the P448b forward extrapolation.
        /// Client-only <c>--remoteHermite</c> launch flag; when OFF (default) the
        /// P448b dead-reckoner renders exactly as today. Never sent on the wire.
        /// The local player's own ship is never affected (own prediction is P447).</summary>
        public bool RemoteShipHermite = false;

        /// <summary>P508 — render the own ship from its local simulation pose (the
        /// client flies its own ship; default <b>ON</b>) vs the raw last
        /// <c>ServerShipUpdate</c> pose. The client-only <c>--noPrediction</c> launch
        /// flag (mirroring P385's --debugMode / P448b's --noDeadReckon) turns the
        /// <em>view</em> OFF to the raw server pose for a cheap A/B; the local
        /// simulation still runs and always drives the native SHIP_UPDATE (it is the
        /// authority), so this is purely a visualization toggle. Never sent on the wire.</summary>
        public bool OwnShipPrediction = true;

        /// <summary>P449a — the ambient space-dust density (native's user <c>Debris</c>
        /// preference, <c>m_userDistancePerParticle</c>, default 1.0), mirroring the
        /// server's <c>liveSettings</c> philosophy as a client-only launch setting
        /// (<c>--debris &lt;float&gt;</c>; never sent on the wire). 0 disables the
        /// field entirely (native treats <c>distancePerParticle == 0</c> as off,
        /// debrisgeo.cpp:98-106). Lower densities spawn grains less frequently.</summary>
        public float? DebrisDensity;   // --debris launch override; null = saved Debris preference

        /// <summary>P449b — the in-flight (chase/cockpit/missile) camera vertical FOV
        /// in degrees. Defaults to native's real default <c>s_fDefaultFOV = 50°</c>
        /// (<c>WinTrek.h:26</c>) in BOTH normal and debug mode — Domingo's decision:
        /// match native. The client-only <c>--flightFov &lt;deg&gt;</c> launch setting
        /// (mirroring the server's <c>liveSettings</c> philosophy by hand, like P385's
        /// --debugMode / P449a's --debris; never sent on the wire) overrides it. The
        /// separate capture-overview FOV stays governed by <c>--debugMode</c>.</summary>
        public float FlightFovDegrees = 50f;

        /// <summary>P979 — the client-only visual-enhancement launch override
        /// (<c>--visuals key=on,viewRange=12000</c>), applied ON TOP of the
        /// player profile's <c>visuals</c> group. Null = no override. Every flag
        /// defaults OFF (native's look); the resolved set is logged at startup
        /// and the options menu's Visuals page edits the profile group live.
        /// Never sent on the wire.</summary>
        public string? VisualsOverride = null;

        /// <summary>P546 — the VFX renderer: <b>Enhanced</b> (default ON) uses the
        /// CC0 flipbook explosions + animated premultiplied sector-lit smoke
        /// (<see cref="Rendering.EnhancedExplosionRenderer"/> /
        /// <see cref="Rendering.EnhancedSmokeField"/>); <b>Native</b> (OFF) keeps the
        /// exact P545/P263 native-art path (<see cref="Rendering.ExplosionRenderer"/> +
        /// native additive smoke) for parity checks. Client-only launch setting
        /// (<c>--fx native|enhanced</c>; never sent on the wire).</summary>
        public bool EnhancedVfx = true;

        /// <summary>P573 — the requested effects TIER (<c>--fx native|enhanced|volumetric|displaced</c>).
        /// Null = platform default (DesktopGL→Volumetric, Android→Enhanced). The
        /// effective tier is resolved by
        /// <see cref="State.EffectsQualityResolver.Resolve"/> (shader availability +
        /// GPU probe can drop Volumetric to Enhanced). Never sent on the wire.</summary>
        public State.EffectsQuality? EffectsRequested = null;
        public State.EffectsDetail? EffectsDetail = null;
        public bool? BloomOverride = null;

        /// <summary>P573 — which volumetric renderer the Volumetric tier uses:
        /// <see cref="State.VolumetricTechnique.RaymarchA"/> (raymarched volume,
        /// default) or <see cref="State.VolumetricTechnique.DisplacedSphereB"/>
        /// (<c>--fx displaced</c>). Ignored outside the Volumetric tier.</summary>
        public State.VolumetricTechnique VolumetricTech = State.VolumetricTechnique.RaymarchA;

        /// <summary>P547 — soft particles: the proper depth-fade for the Enhanced
        /// smoke (each puff fades where it meets the opaque scene's linear depth
        /// instead of slicing hard edges against hulls/rocks/stations). Default
        /// <b>ON</b> in Enhanced; meaningless in Native (which never constructs
        /// the enhanced smoke). Falls back to the near-fade-only path if the
        /// depth shader/target is unavailable. Client-only launch setting
        /// (<c>--soft off|on</c>; never sent on the wire).</summary>
        public bool SoftParticles = true;

        /// <summary>P547 — thresholded bloom (bright-pass + separable Gaussian,
        /// composited additively over the scene; HUD/UI drawn after so they
        /// don't bloom). Default <b>OFF</b>: bloom is a look toggle, and the
        /// un-thresholded spike version re-raised dense-combat clipping to
        /// ~90%; the thresholded shader here keeps dense combat ≤ ~20%. Only
        /// meaningful in Enhanced. Client-only launch setting (<c>--bloom
        /// on|off</c>; never sent on the wire).</summary>
        public bool Bloom = false;

        /// <summary>P566 — render ships from their ORIGINAL native <c>.mdl</c> meshes +
        /// native textures (default <b>ON</b>), versus the P287 Meshy AI content models.
        /// Client-only launch setting (<c>--ships native|meshy</c>; never sent on the
        /// wire). In <c>native</c> the Meshy path stays intact behind the fallback chain:
        /// a hull whose native art fails to decode falls back to Meshy, then to the
        /// placeholder. The docked/hangar loadout preview honours the same setting.</summary>
        public bool ShipsNative = true;

        /// <summary>P567 — render each asteroid from its OWN ORIGINAL native
        /// <c>.mdl</c> rock mesh + native texture (default <b>ON</b>), versus the
        /// P286 shared imported/procedural variants. Client-only launch setting
        /// (<c>--asteroids native|imported</c>; never sent on the wire). In
        /// <c>native</c> the imported path stays intact behind the fallback chain: a
        /// rock whose native model fails to decode falls back to the imported variant,
        /// then to the procedural rock.</summary>
        public bool AsteroidsNative = true;

        /// <summary>P576 — the sky tier (<c>--sky black|native|hd</c>).
        /// <b>Black</b> (default, P588) renders a pure black sky with the
        /// pre-P576 point starfield + the native planet poster (no nebula
        /// dome). <b>Native</b> (P576-A) adds the per-sector environment dome
        /// (seeded stars + dome + planet poster). <b>HD</b> (P577) swaps in
        /// real telescope data (NASA star map + Hubble nebula domes + native
        /// planets). <b>Procedural</b> (SK1) computes a sky per sector from the map data and uses no art.
        /// Client-only launch setting; never sent on the wire.</summary>
        /// <remarks>SK3F — without <c>--sky</c> the saved graphics setting counts, and that is the computed sky unless the player
        /// chose another (<see cref="Rendering.UpscalingSettings.Sky"/>). "black" is what an unknown name means.</remarks>
        public string SkyTier = "black";

        /// <summary>SK1 — <c>--sky</c> was on the command line, so it wins over the saved graphics setting even when it
        /// asks for the default.</summary>
        public bool SkyTierGiven;

        /// <summary>SK1 — every sky tier, in the order of the graphics setting.</summary>
        public static readonly string[] SkyTiers = ["black", "native", "hd", "procedural"];

        /// <summary>SK1 — the tier after this one, round and round.</summary>
        /// <remarks>SK5 — <c>hd</c> is skipped without the sky pack: its pictures are not in the installers.</remarks>
        public static string NextSkyTier(string tier, bool skyPack)
        {
            string next = SkyTiers[(Array.IndexOf(SkyTiers, EffectiveSkyTier(tier)) + 1) % SkyTiers.Length];
            return AvailableSkyTier(next, skyPack) != next ? NextSkyTier(next, skyPack) : next;
        }

        /// <summary>SK5 — the tier to use: without the sky pack a saved or asked <c>hd</c> becomes the new sky.</summary>
        public static string AvailableSkyTier(string? requested, bool skyPack)
            => EffectiveSkyTier(requested) is var tier && tier == "hd" && !skyPack ? "procedural" : tier;

        /// <summary>P588 — resolve a requested sky-tier string to the canonical
        /// tier name: <c>black</c> (default) | <c>native</c> | <c>hd</c> | <c>procedural</c>.
        /// Unknown/empty values fall back to the default (black). Pure and
        /// unit-tested (the default must resolve to black).</summary>
        public static string EffectiveSkyTier(string? requested)
            => string.Equals(requested, "hd", StringComparison.OrdinalIgnoreCase) ? "hd"
             : string.Equals(requested, "native", StringComparison.OrdinalIgnoreCase) ? "native"
             : string.Equals(requested, "procedural", StringComparison.OrdinalIgnoreCase) ? "procedural"
             : "black";

        /// <summary>P588 — whether a canonical sky tier draws an environment
        /// (nebula) dome. <c>procedural</c> has none, and neither has <c>black</c> — it draws point stars +
        /// the native planet poster and no dome (Domingo disliked the dome's
        /// "stitched fabric" seams). Pure and unit-tested.</summary>
        public static bool SkyTierDrawsDome(string tier)
            => !string.Equals(tier, "black", StringComparison.OrdinalIgnoreCase)
             && !string.Equals(tier, "procedural", StringComparison.OrdinalIgnoreCase);

        /// <summary>Compatibility launch override for visuals.aleph.glimpse.
        /// Null preserves profile/--visuals; explicit on/off wins at startup only.</summary>
        public bool? AlephGlimpse;

        /// <summary>P577 — global HD-sky intensity (<c>--sky-intensity F</c>,
        /// default 1.0, clamped to [0,2]): multiplies the whole HD sky
        /// backdrop, the readable-brightness lever of the P577 readability
        /// guard. Client-only; never sent on the wire.</summary>
        public float SkyIntensity = 1.0f;

        /// <summary>P577 — use the Android/low-res HD sky asset set
        /// (<c>--sky-lowres</c>): nebulae 1024x512, planets 512, star faces
        /// 1024. Off (desktop set) by default; the Android head sets it.
        /// Client-only; never sent on the wire.</summary>
        public bool SkyLowRes = false;

        /// <summary>P589 — draw the black-sky <b>moons</b> (native moon art,
        /// 0-2 per sector near the planet). Default <b>ON</b> in the black sky;
        /// <c>--moons off</c> disables. Client-only; never sent on the wire.</summary>
        public bool MoonsOn = true;

        /// <summary>P589 — draw the black-sky <b>distant galaxies / small
        /// nebulae</b> cut-outs (2-4 per sector, planet-like size). Default
        /// <b>ON</b>; <c>--distant-objects off</c> disables. Client-only.</summary>
        public bool DistantObjectsOn = true;

        /// <summary>P589 — draw the black-sky <b>deep-field galaxy field +
        /// Little Red Dots</b> (hundreds of small galaxies + a few dozen
        /// procedural red dots, one batched draw). Default <b>ON</b>;
        /// <c>--galaxies off</c> disables. Client-only.</summary>
        public bool GalaxiesOn = true;

        /// <summary>P592 — draw the black-sky <b>GIANT sky object</b> (one
        /// face-on galaxy on a curved sky patch, e.g. the Milky Way over Terra /
        /// Andromeda over Alderan). Default <b>ON</b>; <c>--giant-objects off</c>
        /// disables. Client-only.</summary>
        public bool GiantObjectsOn = true;

        /// <summary>Effective soft-particle enable: only in Enhanced — Native
        /// never constructs the enhanced smoke, so soft particles are absent
        /// there even if the (default-on) toggle is set. Pure + unit-testable.</summary>
        public static bool EffectiveSoftParticles(bool enhancedVfx, bool softParticles)
            => enhancedVfx && softParticles;

        /// <summary>P498 — the asset source (Artwork tree) the client reads real
        /// <c>.mdl</c>/<c>.cvh</c>/<c>.igc</c> files from. Null defaults to
        /// <see cref="Assets.AssetSources.Artwork"/> (the DesktopGL on-disk
        /// source over <c>ALLEGIANCE_ARTWORK_PATH</c>). A platform head — or the
        /// P498 asset-manifest recorder — supplies its own here.</summary>
        public Assets.IAssetSource? AssetSource;

        /// <summary>P1116 — this head is the Android/Quest PANEL: one process, offline,
        /// no LAN hosting, an in-process skirmish (<see cref="SkirmishProfile.Panel"/>)
        /// and the skirmish setup screen as its landing view. False everywhere else.</summary>
        public bool OfflinePanel;

        /// <summary>P1116 — the filesystem artwork root the EMBEDDED SERVER reads
        /// (<see cref="Allegiance.Server.ServerConfig.ArtPath"/>). The Android head
        /// extracts the server's files out of the APK into app-private storage and
        /// passes that directory here; null keeps the desktop resolver
        /// (<see cref="Allegiance.Core.ExternalPaths.Resolve"/>).</summary>
        public string? ServerArtworkPath;

        /// <summary>P500 — the durability seam for the in-app connect screen.
        /// Only the Android head supplies one; when null the connect-screen
        /// editing features (saved servers, add/edit/delete, player-name edit)
        /// are not offered and the existing server-browser behaves exactly as
        /// before (the desktop head is unchanged).</summary>
        public IConnectStore? ConnectStore;
        /// <summary>P871b — the lobby URL came from <c>--lobby</c> on the command
        /// line, so the remembered player.json value must not override it.</summary>
        public bool LobbyUrlExplicit;

        /// <summary>P500 — the soft-keyboard text-entry seam for the connect
        /// screen. Null defaults to MonoGame's platform <see cref="KeyboardInput"/>.</summary>
        public ITextPrompt? TextPrompt;

        /// <summary>P572 — a parsed live-proof automation plan (the
        /// <c>--auto-*</c> / <c>--camera</c> / <c>--hide-hud</c> /
        /// <c>--autoshots</c> / <c>--auto-dock-after</c> / <c>--exit-after</c>
        /// flags). Non-null only when at least one automation flag was passed;
        /// a normal windowed session with no flags leaves this null and behaves
        /// exactly as before (everything is off by default, client-only).</summary>
        public LiveProof.AutoProofPlan? AutoProof;

        /// <summary>P565 — the offline hull inspector (<c>--inspect</c>): boot straight
        /// into an empty sector scene and walk the core's hulls one at a time under a
        /// mouse orbit/fly-by camera, with look toggles, a VFX sandbox, F11 screenshots
        /// and a mark-bad ledger. Client-only; never connects to a server, nothing on the
        /// wire. <see cref="InspectCiv"/> / <see cref="InspectHull"/> optionally preselect
        /// the first hull.</summary>
        public bool Inspect;
        public string? InspectCiv;
        public string? InspectHull;

        /// <summary>P565 — when &gt; 0 in inspect mode, take that many real-backbuffer screenshots
        /// of successive hulls (auto-advancing every ~0.7 s) then exit. Unattended visual-proof
        /// hook (the inspect counterpart to P572's --autoshots).</summary>
        public int InspectShots;

        /// <summary>P565 — when set in inspect mode, run the scripted visual-proof showcase
        /// sequence (close-up, cloak, damage+engine+explosion, projectiles+missiles, chaos,
        /// side-by-side, fly-by approach/close/recede), screenshotting each step then exiting.</summary>
        public bool InspectDemo;

        /// <summary>P581 — inspect-only preview of the REPAIRED Meshy model for the selected
        /// hull (<c>--inspect-repaired</c>). When set, the inspector draws
        /// <c>Models/repaired/&lt;asset&gt;</c> instead of the raw Meshy model for the meshy
        /// side (side-by-side still shows native). View-only: never written to ship-art.json,
        /// so the in-game hull keeps its normal choice (Adv Scout stays native, P581).</summary>
        public bool InspectRepaired;

        /// <summary>P581 — when &gt; 0 in inspect mode, capture that many real-backbuffer
        /// screenshots of the SAME hull from evenly spaced orbit angles (each frame tilted
        /// to show the wing/strut region) then exit. Paired with <see cref="InspectRepaired"/>
        /// to sweep the raw vs repaired vs native comparison; <c>--inspect-hull</c> preselects
        /// the hull.</summary>
        public int InspectAngles;

        /// <summary>P581c — when &gt; 0 in inspect mode, override the orbit camera
        /// distance (close-up proof framing, e.g. 12) before any angle sweep.</summary>
        public float InspectDist;

        /// <summary>P615 — when set in inspect mode, walk the core's STATION types
        /// (the static core has 143) instead of ship hulls, under the same orbit /
        /// angle-sweep / screenshot / mark-bad workflow. Renders each station from
        /// its native .mdl + texture (NativeStationRenderer) or the procedural
        /// placeholder when its art is missing, side by side, at native default
        /// orientation (forward +Z, up +Y, yaw 0). <c>--inspect-stations</c>.</summary>
        public bool InspectStations;
        /// <summary>Optional exact station id or model stem to inspect alone.</summary>
        public string? InspectStation;
        /// <summary>Hold native station light time for reproducible blink proof;
        /// null keeps the live animated clock.</summary>
        public float? InspectLightTime;
        /// <summary>Orbit sweep elevation in degrees, useful for vertical station bays.</summary>
        public float InspectPitch = 22f;
        /// <summary>P1154 — orbit azimuth in degrees (0 = eye on +Z, straight astern). A
        /// side/three-quarter yaw is the readable view of the motion-trail ribbon, which runs
        /// along the hull's aft axis. <c>--inspect-yaw</c>.</summary>
        public float InspectYaw;
        /// <summary>P1154 — VFX to switch on for an unattended proof run, comma-separated
        /// (<c>engine,smoke,explosion,projectiles,missiles,mines,chaos</c>). <c>--inspect-vfx</c>.</summary>
        public string? InspectVfx;
        /// <summary>Capture the native model alone, centred in the orbit camera.</summary>
        public bool InspectNativeOnly;
        /// <summary>Open native vs HD material comparison on the same hull.</summary>
        public bool InspectHd;

        /// <summary>P565 — when set in inspect mode, drive the catalogue browser to this
        /// replacement-model id on the current hull (<c>--inspect-catalogue &lt;id&gt;</c>):
        /// the meshy side draws that catalogue model (repaired preferred). Sets the browser
        /// index so the run is reproducible for real-window proof. View-only unless K keeps it.</summary>
        public string? InspectCatalogue;
    }

    /// <summary>P306 capture-launch parameters (see
    /// <see cref="LaunchOptions.Capture"/>). <c>MaxFps</c> bounds the PNG
    /// write rate so disk IO does not perturb the real render-FPS
    /// measurement; when the renderer drops below it every frame is still
    /// captured (an honest slideshow), and each written frame's wall
    /// timestamp is recorded in <c>frames.tsv</c> so the encoder can
    /// reproduce the real cadence.</summary>
    public sealed class CaptureSpec
    {
        public string Host = "127.0.0.1";
        public ushort Port;
        public string PlayerName = "capture";
        public double DurationSeconds = 60;
        public string OutDir = ".";
        public double MaxFps = 30;
        public int MaxFrames = 20000;

        /// <summary>P338 — when true, the capture uses the local ship's REAL
        /// chase camera (radius-adaptive framing) instead of the fleet overview,
        /// so the live-proof frames exercise the production camera path.</summary>
        public bool Chase;
    }

    /// <summary>The top-level states of the client. Lobby is the default
    /// entry (server browser); Connecting is transient while the wire handshake
    /// runs; SideSelect (P281) is the post-connect side-choice screen between
    /// logging on and being seated; ReadyCheck (P282) is the pre-flight ready
    /// screen between seating and the mission actually starting; Flying is the
    /// joined-in-flight mode (existing behaviour).</summary>
    private enum ClientState { Lobby, Connecting, ConnectFailed, SideSelect, ReadyCheck, Flying, Disconnected, Inspecting, Intro, Splash }

    private ClientState _state;

    /// <summary>One lobby update tick: consume any completed async fetch, then
    /// (re)arm the next fetch on the cadence, and handle navigation/join keys.
    /// Runs on the main thread only.</summary>
    private void UpdateLobby(KeyboardState ks)
    {
        // Pick up a completed background fetch (result staged on the worker
        // thread; consumed here on the main thread so the list/selection is
        // mutated on the single rendering thread).
        if (_lobbyResultPending)
        {
            _lobbyResultPending = false;
            _termsStatus.Refresh();
            _lobbyError = _lobbyResultError;
            if (_lobbyResultData is { } data)
            {
                // P894 / LOB-0020, LOB-0026 — drop the listings this build is too
                // old to join (the advertised minClientVersion, the browse half of
                // native's LOGON version gate) and say so, pointing at the updater.
                var (visible, hiddenOld) = ServerListing.FilterForClient(data, InstalledClientVersion);
                _servers.Clear();
                _servers.AddRange(ServerListing.ExpandMissions(visible));
                // P894 / LOB-0009 — the directory's master core list (native's
                // SERVERS_LIST core array). Absent when an older lobby answers.
                _lobbyCores = _lobbyCoresStaged ?? new List<LobbyCoreEntry>();
                _lobbyCoresStaged = null;
                if (hiddenOld > 0)
                    _lobbyError = $"{hiddenOld} server(s) require a newer client (this build is {InstalledClientVersion}) - update from the lobby's update feed";
                RebuildDisplay();   // P500 — merge saved servers + fetched listings
            }
            _lobbyResultData = null;
            _lobbyResultError = null;
        }

        // P761b — a completed find-player query (staged on the worker thread;
        // native's lobby reply, gamescreen.cpp:1348-1352): select the listing the
        // queried pilot is on and close the popup, or report that nobody has it.
        if (_findPlayerResultPending)
        {
            _findPlayerResultPending = false;
            _findPlayerBusy = false;
            // P761c — consume the WORKER's staged name on the main thread; the
            // query field itself is main-thread-only now (no two-writer race).
            _findPlayerQuery = _findPlayerQueryStaged;
            _findPlayerQueryStaged = null;
            string asked = _findPlayerQuery ?? "";
            if (_findPlayerError is { } findError)
            {
                Console.WriteLine($"[monogame] find player: lobby query failed ({findError})");
                _findPlayerError = null;
            }
            int hit = ServerDirectorySearch.IndexOfListing(_displayServers, _findPlayerMatchId);
            int hitRow = hit >= 0 ? _visibleRows.IndexOf(hit) : -1;
            if (hitRow >= 0)
            {
                _selectedIndex = hitRow;
                Console.WriteLine($"[monogame] find player: '{asked}' -> {_displayServers[hit].FormatRow()}");
                _findPlayerActive = false;
                _findBuffer.Clear();
            }
            else
            {
                Console.WriteLine($"[monogame] find player: no directory game carries '{asked}'");
            }
            _findPlayerMatchId = null;
            // A hit closes the popup and forgets the name; a miss KEEPS it so the
            // popup line can say what was asked about.
            if (hitRow >= 0) _findPlayerQuery = null;
        }

        // Periodic fetch (fire-and-forget; _lobbyFetchInFlight prevents overlap).
        // P500 — only when a lobby URL is configured (221 runs no lobby, so the
        // Android head leaves it blank and polls nothing).
        if (!_lobbyFetchInFlight && _lobbyUrl.Length > 0 && _nowSeconds - _lastLobbyFetch >= LobbyRefreshSeconds)
        {
            _lastLobbyFetch = _nowSeconds;
            _lobbyFetchInFlight = true;
            _ = FetchServersAsync();
        }

        // P806 — the FILTER DIALOG (native FilterDialogPopup, gamescreen.cpp:351-529)
        // owns the keyboard while open: UP/DOWN pick a combo row, LEFT/RIGHT (or
        // SPACE) cycle its Yes/No/DontCare value, ENTER copies every combo into the
        // screen's filter state and re-filters (OnButtonOK), ESC discards the draft
        // (OnButtonCancel). Modal, like every native popup.
        if (_filterDialog.Active)
        {
            HandleLobbyFilterDialog(ks);
            return;
        }

        // Backspace edits text; command keys use the rebindable action map.
        if (HandleLobbyPassword(ks, ks.IsKeyDown(XnaKeys.Back))) return;

        // P806 — open the dialog (the native Filter button; the keyboard stand-in).
        bool filtersKey = ActionDown(ks, "LobbyGameFilters");
        if (filtersKey && !_filtersKeyWasDown && !_filterActive && !_findPlayerActive)
        {
            _detailsActive = false;      // one popup at a time (native opens one dialog)
            _filterDialog.Open(_gameFilters);
            Console.WriteLine("[monogame] game filters OPEN");
        }
        _filtersKeyWasDown = filtersKey;

        // Navigation: arrows (also free pre-flight — no flight keys collide).
        // _selectedIndex is an index INTO the filtered _visibleRows, so with no
        // filter active it behaves exactly as before (every row visible).
        bool up = ActionDown(ks, "LobbyUp");        if (up && !_upWasDown && _visibleRows.Count > 0)
            _selectedIndex = (_selectedIndex - 1 + _visibleRows.Count) % _visibleRows.Count;
        if (up && !_upWasDown) _detailsScroll = 0;   // GD1 — a new game starts the panel at its top
        _upWasDown = up;

        bool down = ActionDown(ks, "LobbyDown");
        if (down && !_downWasDown && _visibleRows.Count > 0)
            _selectedIndex = (_selectedIndex + 1) % _visibleRows.Count;
        if (down && !_downWasDown) _detailsScroll = 0;   // GD1
        _downWasDown = down;

        // P970 — the browser's password field follows the selection (a game that
        // advertises a password takes focus, a remembered one prefills), and F8
        // is its opt-in "remember for this server" checkbox.
        SyncLobbyPasswordFocus();
        UpdateRememberToggle(ks);

        // P761 — the sort-header bar (native OnButtonBarGames,
        // gamescreen.cpp:858-898): Left/Right move the header cursor, Space
        // "clicks" it — the column becomes the LAST stack criterion (an earlier
        // entry for it is removed) and its direction toggles when it was
        // already the top entry. Suppressed while a text popup owns the keys.
        if (!_filterActive && !_findPlayerActive)
        {
            bool left = ActionDown(ks, "LobbyHeaderLeft");
            if (left && !_headerLeftWasDown) _lobbySort.MoveCursor(-1);
            _headerLeftWasDown = left;
            bool right = ActionDown(ks, "LobbyHeaderRight");
            if (right && !_headerRightWasDown) _lobbySort.MoveCursor(1);
            _headerRightWasDown = right;
            bool click = ActionDown(ks, "LobbyHeaderClick");
            if (click && !_headerClickWasDown)
            {
                _lobbySort.Click(_lobbySort.CursorColumn);
                RebuildVisibleRows();   // UpdateGameList — the list re-sorts live
                Console.WriteLine($"[monogame] lobby sort: {_lobbySort.Label()}");
            }
            _headerClickWasDown = click;
        }

        // P761 — ResetFilters (gamescreen.cpp:900-927): every filter DontCare,
        // the name substring cleared, the sort back to players reversed.
        bool resetKey = ActionDown(ks, "LobbyResetFilters");
        if (resetKey && !_lobbyResetWasDown)
        {
            _gameFilters.Reset();
            _lobbySort.ResetFilters();
            _filterActive = false;
            _filterBuffer.Clear();
            RebuildVisibleRows();
            Console.WriteLine("[monogame] lobby: filters reset, sort -> players reversed");
        }
        _lobbyResetWasDown = resetKey;

        // P761 — the find-player popup (native OnButtonFindPlayer /
        // FindDialogPopup, gamescreen.cpp:1348-1352, 531-628): P opens it, the
        // buffer takes typed text, Enter searches the directory's player lists
        // and selects the game the pilot sits in, Esc closes it (Escape chain).
        bool findWasActive = _findPlayerActive;   // frame-start state (see the join gate below)
        bool pKey = ActionDown(ks, "LobbyFindPlayer");
        if (pKey && !_findPWasDown)
        {
            _findPlayerActive = !_findPlayerActive;
            if (!_findPlayerActive) _findBuffer.Clear();
            else { _detailsActive = false; _findPlayerQuery = null; }
            Console.WriteLine($"[monogame] find player {( _findPlayerActive ? "OPEN" : "closed" )}");
        }
        _findPWasDown = pKey;

        if (_findPlayerActive)
        {
            bool fback = ks.IsKeyDown(XnaKeys.Back);
            if (fback && !_findBackWasDown && _findBuffer.Length > 0)
                _findBuffer.Length -= 1;
            _findBackWasDown = fback;

            // Enter (LobbyJoin shares the physical key): ASK THE LOBBY about this
            // one pilot (native OnButtonFindPlayer → FM_C_FIND_PLAYER,
            // gamescreen.cpp:1348-1352). The directory answers with the server the
            // pilot is on — it does NOT publish rosters on the open listing — and
            // the reply is consumed at the top of this method.
            bool fenter = ActionDown(ks, "LobbyJoin");
            if (fenter && !_findEnterWasDown && !_findPlayerBusy)
            {
                if (ServerDirectorySearch.FindPlayerRequestPath(_findBuffer.ToString()) is { } path)
                {
                    _findPlayerBusy = true;
                    _ = QueryFindPlayerAsync(_findBuffer.ToString(), path);
                }
                else
                {
                    Console.WriteLine("[monogame] find player: type a pilot name first");
                }
            }
            _findEnterWasDown = fenter;
        }

        // P761 — the details popup (native OnButtonDetails, gamescreen.cpp:
        // 1308-1326): I toggles the panel for the selected game.
        bool iKey = ActionDown(ks, "LobbyDetails");
        if (iKey && !_detailsIWasDown && !_findPlayerActive && _visibleRows.Count > 0)
        {
            _detailsActive = !_detailsActive;
            if (_detailsActive) { _detailsScroll = 0; Console.WriteLine("[monogame] details popup OPEN"); }
        }
        _detailsIWasDown = iKey;

        // GD1 — the details popup pages with PageUp/PageDown when its lines do
        // not fit above the footer (ConnectScreenLayout.DetailsPanel). Both can be
        // changed under KEYS, in the LOBBY group.
        if (_detailsActive)
        {
            bool pgUp = ActionDown(ks, "LobbyDetailsUp");
            if (pgUp && !_detailsPgUpWasDown) _detailsScroll = Math.Max(0, _detailsScroll - _detailsPage);
            _detailsPgUpWasDown = pgUp;
            bool pgDn = ActionDown(ks, "LobbyDetailsDown");
            if (pgDn && !_detailsPgDnWasDown) _detailsScroll += _detailsPage;   // the layout keeps it at the last page
            _detailsPgDnWasDown = pgDn;
        }

        // Manual retry: R forces an immediate refetch (helps an unreachable lobby).
        bool rRetry = ActionDown(ks, "LobbyRefresh");
        if (rRetry && !_rWasDown)
        {
            _lastLobbyFetch = double.NegativeInfinity;
            _lobbyError = null;
        }
        _rWasDown = rRetry;

        // P274 — F toggles the text filter (mnemonic: Find, native's
        // FindDialogPopup). Opening preserves any existing buffer; closing
        // clears it. The opening F keystroke never leaks into the buffer:
        // MonoGame pumps Window.TextInput events BEFORE this frame's Update
        // poll, so when the 'f' event fires _filterActive is still false and
        // OnTextInput's gate drops it.
        bool fKey = ActionDown(ks, "LobbyFilter");
        if (fKey && !_fWasDown)
        {
            _filterActive = !_filterActive;
            if (!_filterActive)
                _filterBuffer.Clear();
            RebuildVisibleRows();
            Console.WriteLine($"[monogame] lobby filter {( _filterActive ? $"ON '{_filterBuffer}'" : "OFF" )}");
        }
        _fWasDown = fKey;

        // While filtering, Backspace deletes the previous character and live-
        // narrows the list (mirrors the in-flight chat backspace handling).
        // TEXT ENTRY — an allow-listed raw key (it only edits the filter line).
        if (_filterActive)
        {
            bool back = ks.IsKeyDown(XnaKeys.Back);
            if (back && !_backWasDown && _filterBuffer.Length > 0)
            {
                _filterBuffer.Length -= 1;
                RebuildVisibleRows();
            }
            _backWasDown = back;
        }

        // Enter joins the highlighted server (shared by the CONNECT button and
        // the gamepad A button via TryJoinSelected). On join failure we revert
        // to the lobby with a message rather than exiting.
        bool enter = ActionDown(ks, "LobbyJoin");
        // P761 — while the find-player popup is up (at frame start OR still up
        // after this frame's search), Enter runs the search — never a join in
        // the same keystroke.
        if (enter && !_enterWasDown && !findWasActive && !_findPlayerActive)
            TryJoinSelected();
        _enterWasDown = enter;

        // P500 — the connect screen's touch taps and gamepad actions (rows /
        // bottom buttons). Offered only when a connect store is present
        // (Android); the desktop head is unchanged.
        if (_connectStore is not null)
        {
            HandleConnectGamepad();
            HandleConnectTouch();
        }
    }

    /// <summary>P806 — one frame of the server list's filter dialog (native
    /// <c>FilterDialogPopup</c>, gamescreen.cpp:351-529). Runs only while the
    /// popup is open; the screen's own keys are suppressed for that frame.
    /// <para>UP/DOWN move the combo row; LEFT/RIGHT step the selected value
    /// (RIGHT/SPACE forward through Yes→No→DontCare, LEFT backward); ENTER is
    /// OnButtonOK (copy every combo into <see cref="_gameFilters"/> and re-filter
    /// via UpdateGameList); ESC is OnButtonCancel (discard the draft).</para></summary>
    private void HandleLobbyFilterDialog(KeyboardState ks)
    {
        bool up = ActionDown(ks, "LobbyUp");
        if (up && !_fdUpWasDown) _filterDialog.MoveRow(-1);
        _fdUpWasDown = up;
        bool down = ActionDown(ks, "LobbyDown");
        if (down && !_fdDownWasDown) _filterDialog.MoveRow(1);
        _fdDownWasDown = down;

        bool left = ActionDown(ks, "LobbyHeaderLeft");
        if (left && !_fdLeftWasDown)
            _filterDialog.CycleBackward(_filterDialog.Row);
        _fdLeftWasDown = left;
        bool right = ActionDown(ks, "LobbyHeaderRight");
        bool space = ActionDown(ks, "LobbyHeaderClick");
        if ((right && !_fdRightWasDown) || (space && !_fdSpaceWasDown))
            _filterDialog.Cycle(_filterDialog.Row);
        _fdRightWasDown = right;
        _fdSpaceWasDown = space;

        bool enter = ActionDown(ks, "LobbyJoin");
        if (enter && !_fdEnterWasDown)
        {
            _filterDialog.Commit(_gameFilters);
            RebuildVisibleRows();   // OnButtonOK → UpdateGameList
            // Keep the shared join latch "down" so the OK keystroke cannot also
            // join the selected server on the next frame.
            _enterWasDown = true;
            Console.WriteLine($"[monogame] game filters applied; {_visibleRows.Count}/{_displayServers.Count} shown");
            return;
        }
        _fdEnterWasDown = enter;

        bool esc = ActionDown(ks, "LobbyClearFilter");
        if (esc && !_fdEscWasDown)
        {
            _filterDialog.Cancel();
            Console.WriteLine("[monogame] game filters cancelled");
            _enterWasDown = ActionDown(ks, "LobbyJoin");
        }
        _fdEscWasDown = esc;
    }

    /// <summary>Rebuild the <see cref="_visibleRows"/> index list from
    /// <see cref="_displayServers"/> (saved servers + fetched lobby listings)
    /// under the current filter text, then re-clamp the selection into it.
    /// Called whenever the combined list or the filter text changes (fetch
    /// result, F toggle, typing via OnTextInput, Backspace, connect edits).
    /// Always leaves <see cref="_selectedIndex"/> in range.</summary>
    private void RebuildVisibleRows()
    {
        string needle = _filterActive ? _filterBuffer.ToString() : string.Empty;
        // P761 — the substring feeds the native-shaped filter model (the only
        // filter the port's server records can evaluate — see LobbyGameFilters).
        _gameFilters.NameSubstring = needle;
        _visibleRows.Clear();
        for (int i = 0; i < _displayServers.Count; i++)
            if (_gameFilters.Apply(_displayServers[i]))
                _visibleRows.Add(i);
        // P761 — apply the sort stack (UpdateGameList, gamescreen.cpp:1185-1238:
        // one stable ordered pass per criterion in stack order, so the LAST
        // criterion is the primary key and earlier ones break its ties).
        var sorted = _lobbySort.Apply(_visibleRows, (idx, column) =>
            LobbyGameSort.ListingKey(_displayServers[idx], column));
        _visibleRows.Clear();
        _visibleRows.AddRange(sorted);
        _selectedIndex = _visibleRows.Count > 0
            ? Math.Clamp(_selectedIndex, 0, _visibleRows.Count - 1)
            : 0;
    }

    /// <summary>Close the lobby filter and forget its text (Esc while filtering,
    /// or the off-half of the F toggle).</summary>
    private void ClearFilter()
    {
        _filterActive = false;
        _filterBuffer.Clear();
        RebuildVisibleRows();
        Console.WriteLine("[monogame] lobby filter cleared");
    }

    /// <summary>P761b — the lobby find-player round trip: ask the directory about
    /// exactly one pilot (<c>GET /api/servers/findplayer?name=</c>) and stage the
    /// answering listing's id for the main thread. Never throws; a failure is
    /// logged and treated as "no answer".</summary>
    private async Task QueryFindPlayerAsync(string name, string path)
    {
        string? matchId = null;
        string? error = null;
        try
        {
            var hits = await _http.GetFromJsonAsync<List<FindPlayerResult>>(path,
                ServerListing.JsonOptions).ConfigureAwait(false);
            matchId = hits is { Count: > 0 } ? hits[0].Id : null;
        }
        catch (Exception ex)
        {
            error = $"{_lobbyUrl}: {ex.Message}";
        }
        // Volatile write AFTER staging the fields (same pairing as the fetch).
        // P761c — stage the name in the worker-only field; the main thread copies
        // it to _findPlayerQuery when it consumes the reply. Never write the
        // main thread's field from here.
        _findPlayerMatchId = matchId;
        _findPlayerQueryStaged = name;
        _findPlayerError = error;
        _findPlayerResultPending = true;
    }

    /// <summary>MA-042 — what installed rules and content mean for the listed games. One for
    /// the process, like the artwork folder it looks at.</summary>
    private static readonly TermsStatus _termsStatus = new();

    /// <summary>A sentence in lines no wider than <paramref name="width"/>.</summary>
    private IReadOnlyList<string> Wrapped(string text, float width) =>
        Rendering.BenchmarkMenuLayout.Wrap(text, width, s => _hudSmall.MeasureString(s).X);

    private IReadOnlyList<string> DetailsLines(ServerListing listing) =>
        ServerDirectorySearch.DetailsLines(listing, listing.Terms is { } needs ? pack => _termsStatus.State(needs, pack) : null);

    /// <summary>HTTP GET the lobby's <c>/api/servers</c> and stage the result for
    /// the main thread (see <see cref="UpdateLobby"/>). Standard
    /// <see cref="HttpClient"/> — no MonoGame networking involved. Never throws;
    /// failures become an on-screen error and the cadence just retries.</summary>
    private async Task FetchServersAsync()
    {
        List<ServerListing>? data = null;
        List<LobbyCoreEntry>? cores = null;
        string? error = null;
        try
        {
            data = await _http.GetFromJsonAsync<List<ServerListing>>(
                "/api/servers", ServerListing.JsonOptions).ConfigureAwait(false)
                ?? throw new System.Text.Json.JsonException("Expected a server list.");
            // P894 / LOB-0009 — the master core list the directory relays with
            // every server-list request in native (SERVERS_LIST's core array).
            // A lobby without the endpoint just yields no summary.
            try
            {
                var list = await _http.GetFromJsonAsync<LobbyCoreList>(
                    "/api/servers/cores", ServerListing.JsonOptions).ConfigureAwait(false);
                cores = list?.Cores is { } c ? new List<LobbyCoreEntry>(c) : null;
            }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException
                                           or NotSupportedException or TaskCanceledException)
            {
                cores = null;   // pre-P894 lobby: no core list advertised
            }
        }
        catch (Exception ex)
        {
            error = LobbyBrowserStatus.FetchFailure(ex);
            Console.WriteLine($"[lobby] {_lobbyUrl}: {ex.Message}");
        }

        // Volatile write AFTER filling the data so the main thread's volatile
        // read of _lobbyResultPending pairs correctly.
        _lobbyResultData = data;
        _lobbyCoresStaged = cores;
        _lobbyResultError = error;
        _lobbyResultPending = true;
        _lobbyFetchInFlight = false;
    }

    /// <summary>Draw the server-browser / connect screen: title, the combined
    /// row list (saved servers first, then lobby listings), the highlighted
    /// row, an error/empty banner, the bottom action buttons (when a connect
    /// store is present), and a footer of the controls. Self-contained
    /// SpriteBatch session. Same rendering style for the desktop browser and
    /// the Android connect screen; the connect-screen chrome only appears when
    /// the store is supplied.</summary>
    private void DrawLobby()
    {
        using var page = PageScale();
        var vp = PageViewport;
        float w = vp.Width;
        float h = vp.Height;
        bool connect = _connectStore is not null;
        bool polling = _lobbyUrl.Length > 0;
        // BR1 — the small font is monospace: one advance per glyph, measured
        // from the loaded face; it drives the pure wrap decisions in
        // LobbyBandLayout (the real 14 px DejaVu Sans Mono bakes ≈8.43 px).
        float charWidth = _hudSmall.MeasureString("00000000").X / 8f;
        float lineSpacing = _hudSmall.LineSpacing;

        _spriteBatch.BeginPage(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            var titleCol = HudInk.Of(new Color(HudColor.TealAccent.R, HudColor.TealAccent.G, HudColor.TealAccent.B));
            var dimCol = HudInk.Of(new Color(0.48f, 0.64f, 0.62f));
            var textCol = HudInk.Of(new Color(0.88f, 0.96f, 0.95f));
            var savedCol = HudInk.Of(new Color(0.70f, 0.95f, 0.75f));

            // P761b — a fixed one-line-each band above the list, so nothing
            // overprints: title (20) / polling state (52) / player line (74,
            // connect only) / sort-header bar (98) / filter-or-find line (122) /
            // banner (146). Rows start at ConnectScreenLayout.ListTop (174).
            var title = "SERVER BROWSER";
            var tsz = _hudBig.MeasureString(title);
            _spriteBatch.Text(_hudBig, title, new Vector2((w - tsz.X) / 2f, 16f), titleCol);

            if (LobbyHasBack) _spriteBatch.Text(_hudSmall, "< BACK", new Vector2(LobbyBackButton.X + 10f, LobbyBackButton.Y + 8f), titleCol);

            string sub = polling ? $"Polling {_lobbyUrl}/api/servers" : "Manual connect (no lobby)";
            var ssz = _hudSmall.MeasureString(sub);
            _spriteBatch.Text(_hudSmall, sub, new Vector2((w - ssz.X) / 2f, 52f), dimCol);

            // P894 / LOB-0009 — the master core list native relays in SERVERS_LIST
            // (lobby/client.cpp:377-385): the cores a player may pick before
            // joining, with how many live servers serve each.
            if (polling && !connect && _lobbyCores.Count > 0)
            {
                string coreText = "CORES: " + string.Join(", ", _lobbyCores.Take(4).Select(c => c.File + (c.Servers > 0 ? $" ({c.Servers})" : "")))
                    + (_lobbyCores.Count > 4 ? $" +{_lobbyCores.Count - 4} more" : "");
                coreText = Rendering.TeamPaneRenderer.Fit(coreText, _hudSmall, w - 120f);
                var csz = _hudSmall.MeasureString(coreText);
                _spriteBatch.Text(_hudSmall, coreText, new Vector2((w - csz.X) / 2f, 74f),
                    HudInk.Of(new Color(0.62f, 0.80f, 0.72f)));
            }

            if (connect)
            {
                string nameLine = $"Player: {_playerName}   (tap NAME to change)";
                _spriteBatch.Text(_hudSmall, nameLine, new Vector2(60f, 74f), textCol);
            }

            // Banner (error / empty) — one line, so it cannot collide with the
            // sort header above it or the first row below.
            string? banner = null;
            Color bannerCol = dimCol;
            if (_lobbyError is { } err)
            {
                banner = polling ? err + "  (R retries now)" : err;
                bannerCol = new Color(1f, 0.45f, 0.35f);
            }
            else if (connect && _savedServers.Count == 0 && !polling)
                banner = "No saved servers yet - tap ADD to create one.";
            else if (polling || _displayServers.Count > 0)
                banner = _lobbyFetchInFlight && _displayServers.Count == 0
                    ? "Loading lobby server list..."
                    : LobbyBrowserStatus.ListingMessage(_displayServers, _visibleRows);
            if (banner is not null)
                _spriteBatch.Text(_hudSmall, Rendering.TeamPaneRenderer.Fit(banner, _hudSmall, w - 120f),
                    new Vector2(60f, 146f), bannerCol);

            // P274 — the live filter/edit line. Drawn above the list so the
            // narrowed selection is read against it. '_' is a blinking cursor
            // stand-in (fonts bake ASCII 32..126 only, no box-drawing glyphs).
            if (_filterActive)
            {
                string prompt = "Filter: " + _filterBuffer.ToString() + "_";
                var psz = _hudSmall.MeasureString(prompt);
                _spriteBatch.Text(_hudSmall, prompt, new Vector2(60f, 122f),
                    new Color(0.98f, 1.0f, 0.65f));
                string cnt = $"{_visibleRows.Count}/{_displayServers.Count}";
                _spriteBatch.Text(_hudSmall, cnt, new Vector2(60f + psz.X + 24f, 125f), dimCol);
            }

            // P761 — the sort-header bar (native's clickable game-list header,
            // gamescreen.cpp:858-898): one cursor cell, stack membership and
            // direction shown per column. Only while no popup owns the keys.
            if (polling)
            {
                // BR1 — break between cells/suffix, never inside one; the
                // second line is only drawn while the filter/find line (y=122)
                // is free, so the two can never overprint (with that line
                // active the header drops its least important hints instead).
                var headerLines = LobbyBandLayout.WrapHeader(_lobbySort.HeaderCells(), charWidth, w,
                    allowSecondLine: !(_filterActive || _findPlayerActive));
                for (int i = 0; i < headerLines.Count; i++)
                    _spriteBatch.Text(_hudSmall, headerLines[i], new Vector2(56f, 98f + i * lineSpacing),
                        HudInk.Of(new Color(0.55f, 0.85f, 0.82f)));
            }

            // P761 — the find-player popup line (native's FindDialogPopup edit
            // box): typed player name, Enter searches the directory's games.
            // Shares the filter-line slot (never both active at once).
            if (_findPlayerActive)
            {
                string state = _findPlayerBusy ? "  (searching the lobby...)"
                    : _findPlayerQuery is { } asked
                        ? $"  (no listed game carries '{ScoreboardLayout.AsciiSafe(asked)}')"
                        : "  (ENTER asks the lobby, ESC close)";
                string fp = "Find player: " + _findBuffer.ToString() + "_" + state;
                _spriteBatch.Text(_hudSmall, fp, new Vector2(60f, 122f),
                    new Color(0.98f, 0.85f, 1.0f));
            }

            // BR1 — the bottom band (key hints / password / requirement) is
            // laid out by the pure LobbyBandLayout BEFORE the details panel is
            // sized: the panel must end above the band's (possibly grown) top,
            // and the same layout feeds the band's own draw at the bottom.
            var lobbySelected = _visibleRows.Count == 0 ? null
                : _displayServers[_visibleRows[Math.Clamp(_selectedIndex, 0, _visibleRows.Count - 1)]];
            bool lobbyRequires = lobbySelected?.PasswordRequired == true;
            string lobbyPasswordLine = Rendering.JoinPasswordPrompt.EditLine(lobbyRequires,
                KeyOf("LobbyPassword").Label + " game password", _lanJoinPassword.Length, _editingLanPassword)
                + (_editingLanPassword ? "  (" + KeyOf("LobbyJoin").Label + (lobbyRequires ? " join)" : " done)") : "");
            string lobbyKey = lobbySelected is null ? "" : JoinPasswordKey(_lobbyUrl, lobbySelected, lobbySelected.Address, lobbySelected.Port);
            string lobbyRememberLine = Rendering.JoinPasswordPrompt.RememberLine(_rememberGamePassword,
                lobbyKey.Length > 0 && SavedPasswords.Has(lobbyKey));
            var band = LobbyBandLayout.Layout(w, h, charWidth, lineSpacing, connect, lobbyRequires, _filterActive,
                lobbyPasswordLine, lobbyRememberLine);

            // P761 — the details popup (native OnButtonDetails' popup): the
            // selected game's genuine directory fields. P761b — sized and
            // positioned FIRST so the list can end short of it: the panel sits in
            // its own right-hand column and the rows/highlight stop at its edge,
            // so it can never cover the selected row. Drawn after the rows.
            Rectangle detailsPanel = default;
            float rowRight = 50f + w * ConnectScreenLayout.RowWidthFactor;
            var detailsLayout = ConnectScreenLayout.DetailsPanelLayout.None;
            IReadOnlyList<string> detailsLines = [];
            if (_detailsActive && _visibleRows.Count > 0)
            {
                var sel = _displayServers[_visibleRows[Math.Clamp(_selectedIndex, 0, _visibleRows.Count - 1)]];
                // BR2 — every line wider than the panel wraps between words,
                // indented like its value (the ADDRESS line keeps BR1's
                // own-line-then-"..." rule); the page count below is the
                // wrapped count, so the indicator counts the wrapped lines.
                detailsLines = LobbyBandLayout.WrapDetailsLines(DetailsLines(sel), charWidth,
                    MathF.Min(400f, w * 0.34f) - 28f);
                // GD1 — sized against the bottom band (buttons / password /
                // key hints): the panel ends above the footer at every window
                // size, and when the lines do not fit it pages inside itself
                // instead of running over the footer or off the window. BR1 —
                // grownBandTop: when the band wrapped to two lines it grew
                // upwards, and the panel ends above the grown top too.
                detailsLayout = ConnectScreenLayout.DetailsPanel(w, h, detailsLines.Count,
                    _hudSmall.LineSpacing, connect, sel.PasswordRequired, _detailsScroll,
                    grownBandTop: band.Top);
                (_detailsScroll, _detailsPage) = (detailsLayout.FirstLine, Math.Max(1, detailsLayout.VisibleLines));
                float bw = detailsLayout.Rect.W;
                float bx = detailsLayout.Rect.X;
                detailsPanel = new Rectangle((int)bx, (int)ConnectScreenLayout.ListTop, (int)bw, (int)detailsLayout.Rect.H);
                rowRight = MathF.Min(rowRight, bx - 12f);
            }

            // MA-042 — said before joining, in the words the server would use. Laid out before the
            // list, which ends above it (BR3).
            IReadOnlyList<string> sentence = [];
            float sentenceRight = detailsPanel == default ? w - 30f : detailsPanel.X - 10f;   // never over the details
            float sentenceTop = 0f, listBottom = band.Top;
            if (_termsStatus.Problem(lobbySelected?.Terms) is { } lacking)
            {
                float bottom = LobbyBandLayout.TermsBlockBottom(h, lobbyRequires, band.Top);
                sentence = LobbyBandLayout.FitTermsLines(Wrapped(lacking, sentenceRight - 70f), bottom, lineSpacing);
                sentenceTop = bottom - sentence.Count * lineSpacing;
                listBottom = sentenceTop - LobbyBandLayout.TermsPadding;
            }
            _listWindow = ConnectScreenLayout.Window(_visibleRows.Count, _selectedIndex, _listWindow.First, listBottom, rowRight);

            // Combined rows (saved servers first, then lobby listings).
            string? note = _listWindow.Note;
            for (int i = _listWindow.First; i < _listWindow.First + _listWindow.Rows; i++)
            {
                int di = _visibleRows[i];
                var s = _displayServers[di];
                float y = _listWindow.RowRect(i).Y;
                bool sel = i == _selectedIndex;
                bool isSaved = di < _savedServers.Count;
                _spriteBatch.Draw(_whitePixel, new Rectangle(50, (int)y, (int)(rowRight - 50f), (int)(ConnectScreenLayout.RowH - 6f)),
                    sel ? HudInk.Of(new Color(0.08f, 0.35f, 0.33f, 0.55f)) : new Color(0f, 0f, 0f, 0f));

                string prefix = isSaved ? "[S] " : "";
                string suffix = "";
                if (isSaved && _lastUsedKey is { } lk && _savedServers[di].HostPort == lk)
                    suffix = "  (last used)";
                string line = prefix + RowText(s) + suffix;
                // P761b — fit the row to the band so a long name never runs
                // under (or past) the details panel.
                // BR3 — the last row shown carries the "4-6 of 9" note at its right end.
                float textRight = rowRight;
                if (note is not null && i == _listWindow.First + _listWindow.Rows - 1)
                {
                    float noteX = rowRight - 6f - _hudSmall.MeasureString(note).X;
                    _spriteBatch.Text(_hudSmall, note, new Vector2(noteX, y + 2f), HudInk.Of(new Color(0.55f, 0.85f, 0.82f)));
                    textRight = noteX - 6f;
                }
                line = Rendering.TeamPaneRenderer.Fit(line, _hudSmall, textRight - 56f);
                _spriteBatch.Text(_hudSmall, line, new Vector2(56f, y + 2f),
                    sel ? titleCol : (isSaved ? savedCol : textCol));
            }

            // P761 — the details popup itself, drawn ON TOP of the (shortened)
            // row band: native OnButtonDetails' panel, gamescreen.cpp:1308-1326.
            // Hidden while the modal filter dialog is open: the two overlapped.
            if (detailsPanel != default && !_filterDialog.Active)
            {
                var lines = detailsLines;
                _spriteBatch.Draw(_whitePixel, detailsPanel, HudInk.Of(new Color(0.014f, 0.020f, 0.029f, 0.96f)));
                _spriteBatch.Draw(_whitePixel, new Rectangle(detailsPanel.X, detailsPanel.Y, detailsPanel.Width, 2),
                    HudInk.Of(new Color(0.42f, 0.72f, 0.95f)));
                _spriteBatch.Text(_hudSmall, "GAME DETAILS  (I close)",
                    new Vector2(detailsPanel.X + 14f, detailsPanel.Y + 8f), titleCol);
                for (int li = 0; li < detailsLayout.VisibleLines; li++)
                    _spriteBatch.Text(_hudSmall, lines[detailsLayout.FirstLine + li],
                        new Vector2(detailsPanel.X + 14f, detailsPanel.Y + 32f + li * _hudSmall.LineSpacing), textCol);
                // GD1 — there is more: which lines these are and the key for the
                // next page (the previous one at the end), on the reserved last line.
                if (detailsLayout.MoreAbove || detailsLayout.MoreBelow)
                {
                    string more = $"{detailsLayout.FirstLine + 1}-{detailsLayout.FirstLine + detailsLayout.VisibleLines} of {lines.Count}  "
                        + KeyOf(detailsLayout.MoreBelow ? "LobbyDetailsDown" : "LobbyDetailsUp").Label;
                    _spriteBatch.Text(_hudSmall, more,
                        new Vector2(detailsPanel.X + 14f, detailsPanel.Y + 32f + detailsLayout.VisibleLines * _hudSmall.LineSpacing),
                        HudInk.Of(new Color(0.55f, 0.85f, 0.82f)));
                }
            }

            // P806 — the FILTER DIALOG (native FilterDialogPopup): the eleven
            // Yes/No/DontCare combos, drawn over the browser as a centred panel
            // while open. Modal, so it is the last thing painted.
            if (_filterDialog.Active)
            {
                var lines = _filterDialog.Text().Split('\n');
                float lh = _hudSmall.LineSpacing;
                float bw = MathF.Min(560f, w * 0.62f);
                float bh = 18f + lines.Length * lh + 12f;
                float bx = (w - bw) / 2f;
                float by = MathF.Max(40f, (h - bh) / 2f);
                _spriteBatch.Draw(_whitePixel, new Rectangle((int)bx, (int)by, (int)bw, (int)bh),
                    HudInk.Of(new Color(0.014f, 0.020f, 0.029f, 0.97f)));
                _spriteBatch.Draw(_whitePixel, new Rectangle((int)bx, (int)by, (int)bw, 2),
                    HudInk.Of(new Color(0.42f, 0.72f, 0.95f)));
                for (int li = 0; li < lines.Length; li++)
                    _spriteBatch.Text(_hudSmall, lines[li],
                        new Vector2(bx + 14f, by + 10f + li * lh),
                        li == 1 + _filterDialog.Row ? new Color(0.98f, 1.0f, 0.65f) : textCol);
            }

            // P500 — bottom action buttons (connect store only).
            if (connect)
            {
                foreach (var (kind, rect) in ConnectScreenLayout.ComputeButtons(w, h))
                {
                    bool primary = kind == ConnectScreenLayout.Button.Connect;
                    _spriteBatch.Draw(_whitePixel, new Rectangle((int)rect.X, (int)rect.Y, (int)rect.W, (int)rect.H),
                        primary ? HudInk.Of(new Color(0.10f, 0.40f, 0.38f, 0.85f)) : HudInk.Of(new Color(0.045f, 0.095f, 0.10f, 0.82f)));
                    string label = ConnectScreenLayout.ButtonDefs[(int)kind].Label;
                    var lsz = _hudSmall.MeasureString(label);
                    _spriteBatch.Text(_hudSmall, label,
                        new Vector2(rect.CenterX - lsz.X / 2f, rect.CenterY - lsz.Y / 2f),
                        primary ? titleCol : dimCol);
                }
            }

            // P970 — the counted edit line, the selected game's advertised
            // requirement and the opt-in checkbox share this bottom band.
            // BR1 — the band's geometry comes from LobbyBandLayout (laid out
            // above): lines wrap between hints when wider than the window and
            // the band grows upwards; every line keeps its pre-BR1 anchor when
            // it fits, so 1920x1080 is unchanged.
            if (lobbyRequires)
                _spriteBatch.Text(_hudSmall, Rendering.JoinPasswordPrompt.RequirementLine(true),
                    new Vector2(40, band.RequirementY), new Color(1f, 0.62f, 0.35f));
            if (sentence.Count > 0)
            {
                _spriteBatch.Draw(_whitePixel, new Rectangle(30, (int)(sentenceTop - LobbyBandLayout.TermsPadding), (int)(sentenceRight - 30f),
                    (int)(sentence.Count * lineSpacing + 2f * LobbyBandLayout.TermsPadding)), HudInk.Of(new Color(0.014f, 0.020f, 0.029f, 0.92f)));
                for (int i = 0; i < sentence.Count; i++)
                    _spriteBatch.Text(_hudSmall, sentence[i], new Vector2(40, sentenceTop + i * lineSpacing), new Color(1f, 0.62f, 0.35f));
            }
            // BR1 — password edit + remember: one line while they fit (the
            // remember segment 40 px after the edit segment, as before); the
            // remember segment takes the line above when they do not fit.
            _spriteBatch.Text(_hudSmall, band.PasswordEdit,
                new Vector2(LobbyBandLayout.PasswordLeft, band.PasswordBottomY), dimCol);
            if (band.RememberWrapped)
                _spriteBatch.Text(_hudSmall, band.PasswordRemember,
                    new Vector2(LobbyBandLayout.PasswordLeft, band.RememberLineY), dimCol);
            else
                _spriteBatch.Text(_hudSmall, band.PasswordRemember,
                    new Vector2(LobbyBandLayout.PasswordLeft
                        + _hudSmall.MeasureString(band.PasswordEdit).X + LobbyBandLayout.PasswordSegmentGap,
                        band.PasswordBottomY), dimCol);
            // BR1 — the key hints: wrapped between hints, never inside one;
            // the bottom line keeps its pre-BR1 anchor (P500: on the connect
            // screen above the bottom safe-area inset, the desktop path
            // unchanged), extra lines grow upwards from it.
            for (int i = 0; i < band.FooterLines.Count; i++)
            {
                string footer = band.FooterLines[i];
                var fsz = _hudSmall.MeasureString(footer);
                _spriteBatch.Text(_hudSmall, footer, new Vector2((w - fsz.X) / 2f, band.FooterLineY(i)), dimCol);
            }
        }
        finally
        {
            _spriteBatch.End();
        }
    }

    /// <summary>The interactive connection screen, drawn while the shared
    /// cancellable handshake is pending (Classic and Modern).</summary>
    private void DrawConnecting()
    {
        using var page = PageScale();
        var vp = PageViewport;
        float w = vp.Width;
        float h = vp.Height;

        _spriteBatch.BeginPage(SpriteSortMode.Deferred, BlendState.AlphaBlend,
            SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
        try
        {
            string host = string.IsNullOrEmpty(_connectHost) ? "127.0.0.1" : _connectHost;
            string msg = _connectCancelled ? "Cancelling connection..."
                : $"Connecting to {host}:{_connectPort} as '{_playerName}'...";
            var sz = _hudSmall.MeasureString(msg);
            float scale = Math.Min(1.35f, (w - 40f) / Math.Max(1f, sz.X));
            _spriteBatch.Text(_hudSmall, msg, new Vector2((w - sz.X * scale) / 2f, (h - sz.Y * scale) / 2f),
                HudInk.Of(new Color(0.88f, 0.96f, 0.95f)), 0, Vector2.Zero, scale, SpriteEffects.None, 0);
            string hint = _connectCancelled ? "Waiting for connection cleanup..." : "ESC - cancel";
            var hintSize = _hudSmall.MeasureString(hint);
            _spriteBatch.Text(_hudSmall, hint, new Vector2((w - hintSize.X) / 2f, (h + sz.Y * scale) / 2f + 16f),
                HudInk.Of(new Color(0.72f, 0.80f, 0.80f)));
        }
        finally
        {
            _spriteBatch.End();
        }
    }

    /// <summary>
    /// P759 — the connect-failure screen (native OnLogonGameServerFailed's
    /// retry/abort decision): shows the failure reason and the two keys.
    /// </summary>
    private void DrawConnectFailed()
    {
        using var page = PageScale();
        var vp = PageViewport;
        float w = vp.Width;
        float h = vp.Height;
        _spriteBatch.BeginPage(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            var title = "CONNECT FAILED";
            var tsz = _hudBig.MeasureString(title);
            _spriteBatch.Text(_hudBig, title, new Vector2((w - tsz.X) / 2f, h / 2f - 60f),
                new Color(1f, 0.62f, 0.35f));
            string reason = _connectFailureReason ?? "unknown failure";
            // A long reason takes more lines instead of a smaller print.
            var reasonLines = Wrapped(reason, w - 64f);
            float below = (reasonLines.Count - 1) * _hudSmall.LineSpacing;
            for (int i = 0; i < reasonLines.Count; i++)
            {
                var rsz = _hudSmall.MeasureString(reasonLines[i]);
                float reasonScale = Math.Min(1f, (w - 64f) / Math.Max(1f, rsz.X));
                _spriteBatch.Text(_hudSmall, reasonLines[i], new Vector2((w - rsz.X * reasonScale) / 2f, h / 2f - 18f + i * _hudSmall.LineSpacing),
                    HudInk.Of(new Color(0.88f, 0.96f, 0.95f)), 0, Vector2.Zero, reasonScale, SpriteEffects.None, 0);
            }
            // P894 — a refused old client is told how to fix it, not just why it
            // failed (native sent AUTO_UPDATE_INFO and dropped the connection,
            // lobby/client.cpp:272-288).
            if (reason.Contains("update", StringComparison.OrdinalIgnoreCase))
            {
                const string updateHint = "Restart the client: the lobby's update feed installs the required build.";
                var usz = _hudSmall.MeasureString(updateHint);
                _spriteBatch.Text(_hudSmall, updateHint, new Vector2((w - usz.X) / 2f, h / 2f + 44f + below),
                    new Color(0.94f, 0.82f, 0.42f));
            }
            string hint = $"{KeyOf("LobbyRefresh").Label} retry    {KeyOf("MainMenu").Label} abort";
            var hsz = _hudSmall.MeasureString(hint);
            _spriteBatch.Text(_hudSmall, hint, new Vector2((w - hsz.X) / 2f, h / 2f + 22f + below),
                HudInk.Of(new Color(0.62f, 0.74f, 0.74f)));
        }
        finally
        {
            _spriteBatch.End();
        }
    }

    /// <summary>P320 — the session-loss screen: a clear, full-panel
    /// "CONNECTION LOST" indication over the (now frozen) world, replacing the
    /// old silent frame-identical freeze with an unmistakable state.</summary>
    private void DrawConnectionLost()
    {
        if (DrawNativeMessage("Your connection to the game was lost." + ((_session.LossReason ?? _session.World.JoinError) is { Length: > 0 } why ? "\n\n" + why : ""),
            $"{KeyOf("MainMenu").Label}: quit")) return;   // CH1
        using var page = PageScale();
        // P1042c — the session-loss screen goes through the boundary (its text and box are
        // the frame's; the modal Esc-quit handling is untouched).
        ActiveScreen.DrawPanel(Rendering.Screens.PanelScreenFrames.ConnectionLostFrame(
            PageViewport, _hudSmall, _hudBig, _session.LossReason ?? _session.World.JoinError));
    }

    /// <summary>Establish the real wire connection + logon handshake for the
    /// chosen server (the exact logic that used to run unconditionally in
    /// <see cref="Initialize"/>). On success flips to <see cref="ClientState.Flying"/>;
    /// on failure either reverts to the lobby (when joined from there) or exits
    /// (the unchanged direct-connect path).</summary>
    private uint _connectMissionCookie = uint.MaxValue;

    private Discovery.DiscoveredServer? _connectDiscovery;
    private ServerListing? _connectListingTarget;
    private string? _connectListingLobby;
    private CancellationTokenSource? _connectCancellation;
    private Task<DelPositionReq?>? _connectOperation;
    private Task? _connectCleanup;
    private bool _connectCancelled;

    // Snapshot screen choices on the game thread. DNS/policy detection runs
    // inside the session owner, sharing the entire join's deadline.
    private Func<CancellationToken, Task> CaptureTransportSetup(string host, ushort port, uint cookie, Discovery.DiscoveredServer? found)
    {
        var session = _session;
        if (!HostPlatform.HasSockets)
        {
            string route = _connectListingTarget?.WebSocketUrl
                ?? throw new InvalidOperationException("this game does not take players from a web page");
            return _ =>
            {
                session.InternetJoinTarget = null;
                session.WebSocketEndpoint = Allegiance.Core.Transport.WebSocketEndpoint.FromLoopbackDirectoryListing(route);
                return Task.CompletedTask;
            };
        }
        if (_skirmish is not null || _trainingSession is not null || _embeddedHost is not null)
            return _ =>
            {
                session.InternetJoinTarget = null;
                session.TransportProtocol = "tcp";
                session.UdpPort = null;
                return Task.CompletedTask;
            };
        if (_connectListingTarget is { PlayerHosted: true } playerHost)
        {
            var target = new Allegiance.Core.Transport.InternetJoin(_connectListingLobby ?? _lobbyUrl, playerHost.Id);
            return _ =>
            {
                session.InternetJoinTarget = target;
                session.TransportProtocol = "udp";
                session.UdpPort = (ushort?)playerHost.UdpPort;
                return Task.CompletedTask;
            };
        }
        ServerListing? listing;
        lock (_introLobbyLock)
            listing = _connectListingTarget ?? _servers.FirstOrDefault(s => !s.PlayerHosted && s.Address == host && s.Port == port && s.MissionCookie == cookie);
        var source = found?.Source ?? (listing is null ? Discovery.DiscoverySource.Manual : Discovery.DiscoverySource.Lobby);
        int? udp = found?.UdpPort ?? listing?.UdpPort;
        var preference = _hudSettings.Transport;
        var hostLink = found?.HostLink ?? Allegiance.Core.Transport.NetworkLink.Unknown;
        var environment = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_PROTOCOL");
        return async ct =>
        {
            var link = await Allegiance.Core.Transport.NetworkLinkDetector.DetectAsync(host, port, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var choice = Discovery.ClientTransportPolicy.Resolve(preference, source, udp, link, hostLink, environment);
            session.InternetJoinTarget = null;
            session.UdpPort = udp is > 0 and <= ushort.MaxValue ? (ushort)udp : null;
            session.TransportProtocol = choice.Protocol;
            Console.WriteLine($"[monogame] selected transport={choice.Protocol}: {choice.Reason}");
        };
    }

    private void BeginConnect(string host, ushort port, uint missionCookie = uint.MaxValue, Discovery.DiscoveredServer? discovered = null, bool training = false, ServerListing? listingTarget = null, string? listingLobby = null, JoinOrigin origin = JoinOrigin.Intro)
    {
        if (WaitForFlightContent(() => BeginConnect(host, port, missionCookie, discovered, training, listingTarget, listingLobby, origin))) return;
        if (!training) ReleaseTraining();
        _connectCancellation?.Cancel();
        _connectCancellation?.Dispose();
        _connectCancellation = new();
        _connectCancelled = false;
        _connectCleanup = null;
        _connectAbortWasDown = false;
        _disconnectTransitioned = false;
        // Session disposal is terminal. A later menu join gets a fresh owner.
        if (_session.IsDisposed)
        {
            _session = NewSession();
            WireSession(_session);
        }
        _moderation.Reset();
        // P970 — remember which join screen this attempt came from (a password
        // refusal returns there with the field focused), and which server it is
        // for (the saved-password key: lobby+listing id, else host:port).
        _joinOrigin = origin;
        _joinPasswordKey = JoinPasswordKey(
            listingLobby ?? (_lobbyUrl.Length > 0 ? _lobbyUrl : null), listingTarget, host, port);
        _joinPasswordError = "";
        // The advertisement is the early warning; the authoritative check stays
        // on the server (native FedSrv.CPP:648-661).
        bool passwordRequiredForTarget = listingTarget?.PasswordRequired ?? discovered?.PasswordRequired ?? false;
        // Seed the box only if the player has not typed one, and never flip the
        // opt-in checkbox they may have just ticked on the join screen.
        SeedJoinPassword(_joinPasswordKey, resetRemember: false);
        if (_state == ClientState.Intro && Rendering.JoinPasswordPrompt.FocusOnOpen(passwordRequiredForTarget, _lanJoinPassword.Length))
            _editingLanPassword = true;   // a protected game opens on its password field
        // P894 — the reconnect/resume logon reports the same client build as the
        // first logon so the server's minimum-client-version gate answers both.
        _session.ClientVersion = InstalledClientVersion;
        _state = ClientState.Connecting;
        // P500 — record the ACTIVE target here, not just from LaunchOptions.
        // Every join (lobby, connect screen, resume) remembers where we are, so
        // the P499 resume-reconnect (NotifyResumed) and the connect screen's
        // last-used memory both work regardless of entry path.
        _connectMissionCookie = missionCookie;
        _connectDiscovery = discovered;
        _connectListingTarget = listingTarget;
        _connectListingLobby = listingLobby;
        _connectHost = host;
        _connectPort = port;
        // P789 — remote matches record their performance too (no wire change:
        // everything the recorder sees, the client already measures).
        if (_skirmish is null && _benchmark is null && !_sessionRecording)
            StartSessionRecording(SessionMatchKind.Normal);
        if (_skirmish is null && _connectStore is not null && !string.IsNullOrEmpty(host))
        {
            _lastUsedKey = $"{host}:{port}";
            PersistConnectProfile();
        }
        Console.WriteLine($"[monogame] connecting to {host}:{port} as '{_playerName}' ...");
        try
        {
            ArmReconnect(training);   // MA-018 — every join decides anew; the session may be a reused one
            var setup = CaptureTransportSetup(host, port, missionCookie, discovered);
            var logon = Request(_playerName);
            logon.DwCookie = missionCookie;
            logon.MissionPassword = _skirmish?.Options.HostLan == true ? _skirmish.Options.Password : _lanJoinPassword.ToString();
            Func<CancellationToken, Task<string>>? ticket = null;
            if (_skirmish is null && _identityClient?.Account is not null
                && (listingLobby is null || (Uri.TryCreate(_lobbyUrl, UriKind.Absolute, out var savedLobby)
                    && Uri.Equals(new Uri(listingLobby), savedLobby))))
            {
                var listing = listingTarget ?? _servers.FirstOrDefault(s => s.Address == host && s.Port == port && s.Verified);
                string? serverId = listing is { Verified: true } ? listing.IdentityServerId : null;
                if (serverId is null && listingTarget is null)
                    lock (_introFoundLock) serverId = _introFound.FirstOrDefault(s => s.Address == host && s.Port == port && s.Verified)?.IdentityServerId;
                if (serverId is not null)
                {
                    var identity = _identityClient;
                    ticket = ct => identity.JoinTokenAsync(serverId, ct);
                }
            }
            StartMatchRecording(training, host, logon.MissionPassword,
                _skirmish?.Options.Map ?? listingTarget?.MissionName ?? discovered?.Map);
            _connectOperation = _session.JoinAsync(port, _playerName, logon, host,
                identityTicket: ticket, cancellationToken: _connectCancellation.Token, prepareTransport: setup);
        }
        catch (Exception ex) { ShowConnectFailure(ex); }
    }

    private void ShowConnectFailure(Exception ex)
    {
        Console.WriteLine($"[monogame] FAILED to connect/log on: {ex.Message}");
        _connectFailureReason = $"Could not join {_connectHost}:{_connectPort} - {ex.Message}";
        _state = ClientState.ConnectFailed;
    }

    private void UpdateConnecting(KeyboardState ks)
    {
        if (_connectOperation is null) return;
        bool abort = ActionDown(ks, "MainMenu") || ActionDown(ks, "MenuBack");
        if (abort && !_connectAbortWasDown)
        {
            _connectCancelled = true;
            _connectCancellation?.Cancel();
            _connectCleanup = _session.ShutdownAsync();
        }
        _connectAbortWasDown = abort;
        if (!_connectOperation.IsCompleted || _connectCleanup is { IsCompleted: false }) return;
        var operation = _connectOperation;
        _connectOperation = null;
        try
        {
            _connectCleanup?.GetAwaiter().GetResult();
            var answer = operation.GetAwaiter().GetResult();
            // Escape wins even when completion and input land in the same frame.
            if (_connectCancelled)
            {
                _connectFailureReason = "Connection cancelled.";
                AbortConnect();
                return;
            }
            if (answer is { } refusal && Rendering.JoinPasswordPrompt.IsPasswordRefusal(refusal.Reason))
            {
                HandleJoinPasswordRefusal();
                return;
            }
            SaveRememberedPassword(_joinPasswordKey);
            _state = ClientState.SideSelect;
            if (_benchmark is null) ObserveBenchmarkSharingSession();
            _sideSelectIndex = 0;
            _sideSelectFromGameOver = false;
        }
        catch (OperationCanceledException) when (_connectCancelled)
        {
            _connectFailureReason = "Connection cancelled.";
            AbortConnect();
        }
        catch (Exception ex) { ShowConnectFailure(ex); }
        finally
        {
            _connectCancellation?.Dispose();
            _connectCancellation = null;
        }
    }

    /// <summary>
    /// P970 — a join refused with <c>DPR_BadPassword</c> goes back to the join
    /// screen that started it, with the password field focused and the typed
    /// attempt kept so the player can correct it (native re-opened its password
    /// dialog pre-filled with the last attempt, gamescreen.cpp:1502). The refused
    /// password also clears its saved entry (P970 opt-in rule).
    /// </summary>
    private void HandleJoinPasswordRefusal()
    {
        ForgetSavedPassword(_joinPasswordKey);
        _rememberGamePassword = false;
        string message = Rendering.JoinPasswordPrompt.RefusalMessage();
        _editingLanPassword = true;
        Console.WriteLine($"[monogame] join refused: game password incorrect ({_joinOrigin}); retype allowed");
        switch (_joinOrigin)
        {
            case JoinOrigin.Lobby:
                _state = ClientState.Lobby;
                _lobbyError = message;          // the browser's banner line
                break;
            case JoinOrigin.JoinLink:
                _state = ClientState.Intro;
                _introView = IntroView.JoinLink;
                _joinLinkConfirmation?.RejectPassword(message);
                break;
            default:
                _state = ClientState.Intro;
                _joinPasswordError = message;   // Find Server / Direct Connect line
                _introFindError = message;
                break;
        }
    }

    /// <summary>
    /// P759 — the connect-failure screen's abort half (native
    /// <c>OnLogonGameServerFailed(false, reason)</c> → message box, then back to
    /// the origin): intro when launched from the intro find-server flow, lobby
    /// when joined from the browser, else exit.
    /// </summary>
    private void AbortConnect()
    {
        if (ExitTrainingSession()) return;
        string reason = _connectFailureReason ?? "unknown connect failure";
        _connectFailureReason = null;
        switch (ConnectScreenLayout.AbortDestination(_returnToIntroOnFailure, _returnToLobbyOnFailure))
        {
            case ConnectScreenLayout.ConnectAbortDestination.Intro:
                _returnToIntroOnFailure = false;
                if (_skirmish is not null) { StopSkirmish(); _skirmishError = reason; }
                _state = ClientState.Intro;
                _introFindError = reason;
                break;
            case ConnectScreenLayout.ConnectAbortDestination.Lobby:
                _returnToLobbyOnFailure = false;
                _state = ClientState.Lobby;
                _lobbyError = reason;
                break;
            default:
                Exit();
                break;
        }
    }

    /// <summary>
    /// P759 — drive the connect-failure screen: R retries the same host/port
    /// (native <c>OnLogonGameServerFailed(bRetry=true)</c> re-opens the logon
    /// flow), Esc aborts (<see cref="AbortConnect"/>). Edge-triggered via the
    /// action map so a rebind is honoured.
    /// </summary>
    private void UpdateConnectFailed(KeyboardState ks)
    {
        bool retry = ActionDown(ks, "LobbyRefresh");
        if (retry && !_connectRetryWasDown)
        {
            Console.WriteLine($"[monogame] connect-failure: retrying {_connectHost}:{_connectPort}");
            _connectFailureReason = null;
            BeginConnect(_connectHost!, _connectPort, _connectMissionCookie, _connectDiscovery, listingTarget: _connectListingTarget, listingLobby: _connectListingLobby, origin: _joinOrigin);
            return;
        }
        _connectRetryWasDown = retry;

        bool abort = ActionDown(ks, "MainMenu") || ActionDown(ks, "MenuBack");
        if (abort && !_connectAbortWasDown)
        {
            Console.WriteLine("[monogame] connect-failure: abort");
            AbortConnect();
        }
        _connectAbortWasDown = abort;
    }

    // ── P499 — Android lifecycle seams ──────────────────────────────────────
    /// <summary>True when this launch carries a direct-connect target
    /// (host/port), i.e. the head chose a server rather than the lobby. Used
    /// by the Android head to know a reconnect is meaningful on resume.</summary>
    public bool HasDirectTarget => _connectHost is not null;

    /// <summary>P499 — the app went to the background (or is being destroyed):
    /// close the wire session cleanly NOW so the server sees a proper logoff /
    /// disconnect instead of a silently dead socket. The host/port stay
    /// remembered in <c>_connectHost</c>/<c>_connectPort</c> so
    /// <see cref="NotifyResumed"/> can reconnect (P480 keeps players seated
    /// across rotation; this keeps the SOCKET honest across pause).</summary>
    public void NotifyPaused()
    {
        // P1116 — a LOCAL skirmish owns its server, bots and seat inside this
        // process, so its loopback session must stay up: instead of closing the
        // wire (the multiplayer rule below), pause the sim and the bot driver.
        if (_skirmish is not null && !_skirmish.Options.HostLan)
        {
            if (SkirmishLifecycleModel.OnBackgrounded(localMatch: true, _skirmishLifecyclePaused) == SkirmishLifecycleAction.Pause)
            {
                Console.WriteLine("[monogame] lifecycle PAUSED: pausing the local skirmish (server and loopback session kept)");
                _skirmishLifecyclePaused = true;
                QueueSkirmishPause(paused: true);
            }
            return;
        }
        _connectCancellation?.Cancel();
        if (_session is not null && _session.Connected)
        {
            Console.WriteLine("[monogame] lifecycle PAUSED: closing connection cleanly");
            _session.Shutdown();
        }
    }

    /// <summary>P499 — the app returned to the foreground: offer reconnect to
    /// the direct-connect target that was active on pause. Safe to call
    /// repeatedly; no-ops when there is no direct target or a session is
    /// already live. A failed reconnect reverts to the server browser rather
    /// than hard-exiting (the direct-connect desktop default), which is the
    /// friendlier Android behaviour on a flaky resume.</summary>
    public void NotifyResumed()
    {
        // P1116 — resume the paused local skirmish: same host, same port, same
        // bots; only the frozen sim and decision loops start again.
        if (_skirmish is not null && !_skirmish.Options.HostLan
            && SkirmishLifecycleModel.OnForegrounded(localMatch: true, _skirmishLifecyclePaused) == SkirmishLifecycleAction.Resume)
        {
            Console.WriteLine("[monogame] lifecycle RESUMED: resuming the local skirmish");
            _skirmishLifecyclePaused = false;
            QueueSkirmishPause(paused: false);
            return;
        }
        if (_connectHost is not null && (_session is null || !_session.Connected))
        {
            Console.WriteLine($"[monogame] lifecycle RESUMED: reconnecting to {_connectHost}:{_connectPort}");
            bool prior = _returnToLobbyOnFailure;
            _returnToLobbyOnFailure = true;   // a resume-reconnect failure must not exit the app
            try { BeginConnect(_connectHost, _connectPort, _connectMissionCookie, _connectDiscovery, listingTarget: _connectListingTarget, listingLobby: _connectListingLobby, origin: _joinOrigin); }
            finally { _returnToLobbyOnFailure = prior; }
        }
    }

    /// <summary>P1116 — the activity is going away (OnDestroy): stop a local
    /// skirmish cleanly — host disposed, bot loops joined, loopback port released
    /// — instead of leaving orphan threads behind a frozen process.</summary>
    public void NotifyDestroyed()
    {
        if (_skirmish is not null && !_skirmish.Options.HostLan
            && SkirmishLifecycleModel.OnDestroyed(localMatch: true) == SkirmishLifecycleAction.Stop)
        {
            Console.WriteLine("[monogame] lifecycle DESTROYED: stopping the local skirmish");
            StopSkirmish();
        }
    }

    // ── P214 — chat ──────────────────────────────────────────────────────────
    /// <summary>Sends the composed line to the current <see cref="_chatTarget"/>
    /// (default Team, P456) — one chat per subject for an individual/group
    /// recipient (P818) — and closes the input.</summary>
    /// <summary>MonoGame's real text-input handler (<c>Window.TextInput</c>):
    /// appends printable characters to the active composer — the in-flight chat
    /// line, or (P274) the lobby filter box while <see cref="_filterActive"/>.
    /// Control characters (Enter/Backspace/Escape) are handled by the key-edge
    /// logic in <see cref="UpdateFlying"/> / <see cref="UpdateLobby"/>, so they
    /// are filtered here to avoid double handling.</summary>
    /// <summary>Build the display strings for the in-flight chat log from the
    /// real, already-populated <c>ClientWorld.Events.Chats</c> (arrival-ordered),
    /// resolving each sender's character name from the world roster where known.
    /// P626 — respects the current chat-pane scroll offset so scrolled-
    /// back history renders instead of always the newest page. P757 — the lines
    /// are first passed through the pane's channel filter (native
    /// <c>ChatPassesFilter</c>, chatpane.cpp:299-321): the player-chats-only
    /// flag and any selected channels drop messages before the window is
    /// taken, exactly like native's filtered <c>ChatListPaneImpl</c>.</summary>
    private List<string> BuildChatLines() => BuildChatLinesAndColors().Lines;

    /// <summary>HUD-10 — the same visible chat window plus each line's native
    /// colour. Native <c>ChatInfo::SetChat</c> stores the sender's side colour
    /// scaled by 0.85 (or 0.75 for your own non-echo line) and the pane draws
    /// that colour (trekigc.cpp:4736-4741, chatpane.cpp:93-101). Unknown senders
    /// stay null so the renderer falls back to its neutral text colour.
    /// P784 — each line also carries native's <c>IsFromLeader</c> flag
    /// (trekigc.cpp:4498: the sender's <c>PlayerInfo::IsTeamLeader()</c>),
    /// resolved from the port's per-side leader roster
    /// (<c>TeamLeaderShipIdFor</c>); the pane draws those lines bold
    /// (chatpane.cpp:34,93).</summary>
    private (List<string> Lines, List<Rendering.HudColor?> Colors, List<bool> Leaders) BuildChatLinesAndColors()
    {
        var rows = new ChatWindow();
        lock (_session.Gate) CaptureChatWindow(rows);
        return rows.Project(_chatPane.Offset);
    }

    /// <summary>P806 — is the local player its side's team leader (the gate on
    /// native's Leaders chat button, teamscreen.cpp:3104)?</summary>
    private bool IsTeamLobbyLeader()
    {
        lock (_session.Gate)
        {
            var world = _session.World;
            return world.MyShipId is { } me
                && world.Ships.TryGetValue(me, out var own)
                && world.TeamLeaderShipIdFor(own.SideId) == me;
        }
    }

    /// <summary>Render the in-flight chat overlay (log panel + active composing
    /// line) on top of the HUD.</summary>
    private void DrawChat(Rendering.HudModel model)
    {
        _chatRenderer.Draw(model, GraphicsDevice.Viewport);
    }



    /// <summary>P813c — the experimental reconnect-grace window (seconds) from
    /// <c>ALLEGIANCE_RECONNECT_GRACE_SECONDS</c>, for tests; null (the default) =
    /// the time the server offers in its logon answer (MA-018B).</summary>
    private static double? ReconnectGraceSecondsFromEnvironment()
    {
        var raw = Environment.GetEnvironmentVariable("ALLEGIANCE_RECONNECT_GRACE_SECONDS");
        return double.TryParse(raw, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var seconds) && seconds > 0
            ? seconds
            : null;
    }

    /// <summary>P894 — the client build this process reports at logon (the
    /// installed release the updater wrote, "0.0.0" for a hand-installed tree).
    /// The game server compares it with its advertised minimum client version and
    /// refuses an older build — native's version gate, moved to the logon the port
    /// actually performs (<c>lobby/client.cpp:272-309</c>). Resolved once: the
    /// on-disk manifest only changes across a restart (the update applies on
    /// restart).</summary>
    internal static readonly string InstalledClientVersion =
        Allegiance.Update.UpdateState.ResolveInstalledVersion(AppContext.BaseDirectory);

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name,
        ZoneTicket = null,
        CDKey = "ABCDEFGHIJKL",
        MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer,
        Time = 1234u,
        DwCookie = uint.MaxValue,
        // P871 — report the installed file set (native FileCRC("FileList.txt"),
        // clintlib.cpp:1418); 0 when nothing is installed (checks disabled).
        CrcFileList = ClientFileList.Compute(),
        // P894 — the P894 client-version extension (the advertised minClientVersion
        // gate); absent bytes on the wire until this is set.
        ClientVersion = InstalledClientVersion,
        SteamAuthTicket = new byte[16],
        SteamAuthTicketLength = 0,
        SteamID = 70000000000000000ul,
        DrmHash = "monogame",
    };
}
