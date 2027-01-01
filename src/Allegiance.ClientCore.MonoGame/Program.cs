using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Diagnostics;
using Allegiance.ClientCore.MonoGame.LiveProof;

// P749 — crash safety first: capture console output and install the unhandled-
// exception handler BEFORE anything that can throw, so a crash always leaves a
// report even when launched from Finder / a .desktop shortcut with no console.
CrashLog.Install();
// LA1 — first, while the arguments still say how the program was started.
var startRules = Allegiance.ClientCore.MonoGame.StartWindow.StartRules.Take(ref args, Environment.GetEnvironmentVariables().Keys.Cast<string>());
// P944: isolate the untrusted OS argument BEFORE any parser or updater runs.
var joinLaunch = Allegiance.ClientCore.Session.JoinLinkLaunch.Take(ref args);
bool startTraining = Game1.LaunchOptions.TakeTrainingSwitch(ref args);
// VR milestone 1: --vr or ALLEGIANCE_VR=1 shows the flat frame in an OpenXR headset.
var vrOptions = Allegiance.ClientCore.Vr.VrOptions.Take(ref args, Environment.GetEnvironmentVariable);

if (startRules.SafeSettings) vrOptions = vrOptions with { Enabled = false };   // LA1 — also where the variable is always set

// P889 — bounded per-machine sizing calibration. Parsed (and stripped) before
// the benchmark parser so `--calibrate small` never looks like a benchmark.
Allegiance.SinglePlayer.Benchmark.SizingCalibrationCommand? calibration;
try { calibration = Allegiance.SinglePlayer.Benchmark.SizingCalibrationCommand.Parse(args); }
catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 2; }
if (calibration is not null) args = Allegiance.SinglePlayer.Benchmark.SizingCalibrationCommand.Strip(args);

Allegiance.SinglePlayer.Benchmark.BenchmarkCommand? benchmark;
try { benchmark = Allegiance.SinglePlayer.Benchmark.BenchmarkCommand.Parse(args); }
catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 2; }
if (benchmark is { Headless: true })
    return await Allegiance.SinglePlayer.Benchmark.BenchmarkCommand.RunHeadlessAsync(benchmark);

if (benchmark is not null)
{
    var remaining = new List<string>();
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] is "--benchmark" or "--benchmark-seconds" or "--benchmark-output" or "--benchmark-record") { i++; continue; }
        if (args[i] is "--benchmark-headless" or "--benchmark-exit") continue;
        remaining.Add(args[i]);
    }
    args = remaining.ToArray();
}

// P727: exercise the full local host before loading SDL/GL.
if (args.Length > 0 && args[0] is "--skirmish-smoke" or "--skirmish-owner-proof")
    return await Allegiance.SinglePlayer.SkirmishSmoke.RunAsync(args);

// P644: handled before MonoGame initializes SDL, GL, audio, or networking.
if (args.Contains("--check-assets") || args.Contains("--asset-census"))
    return PlayerBundleCheck.Run(args);

// P810 — auto-update: apply any staged pending update BEFORE SDL/GL/audio
// load, then (opt-in via the lobby's /api/update/info advertisement or the
// ALLEGIANCE_UPDATE_FEED env var) check the signed release feed and stage a
// newer build for the next start. Never blocks or crashes the boot path.
// P976 — a join-link launch skips the network check but NOT the apply: that call
// is also the crash recovery for an interrupted apply, and it must run before
// anything of the application loads.
if (joinLaunch.IsLinkLaunch)
    Allegiance.Update.UpdateApplier.ApplyPendingIfAny(AppContext.BaseDirectory, Console.Out);
else if (Allegiance.SinglePlayer.ServeCommand.Wanted(args))
{
    // HO1 — a server without a window. It too puts a waiting update in place, and asks nothing over the network.
    Allegiance.Update.UpdateApplier.ApplyPendingIfAny(AppContext.BaseDirectory, Console.Out);
    return await Allegiance.SinglePlayer.ServeCommand.RunAsync(args);
}
else
    // Waited for, not awaited: after an await the rest of Main runs on a pool thread, and macOS ends a program that opens its window there.
    ClientUpdateBootstrap.RunAsync(args).GetAwaiter().GetResult();

PlayerConfig? savedPlayer = null;
bool lobbyFromSavedPlayer = false;   // P947 — the no-args --lobby seed is a saved value
if (args.Length == 0)
{
    var player = savedPlayer = PlayerConfig.Load();
    lobbyFromSavedPlayer = true;
    // Keep P731's choice visible even after a multiplayer server was remembered.
    // InitIntro offers that server through Direct Connect; explicit host/port
    // arguments still take the direct-connect shortcut below.
    args = new[] { "--lobby", player.Lobby };
}

// Entry point.
//
//   No positional args  → INTRO: choose Single Player or Multiplayer.
//                         The remembered lobby URL remains available.
//   [host] [port] [name]→ DIRECT connect (unchanged dev/testing shortcut):
//                         skip the lobby and connect straight to the given
//                         host:port, exactly as before.
//
//   --lobby <url> (or --lobby=<url>) overrides the lobby directory URL in either
//   mode (the client polls its /api/servers endpoint). Default is the lobby's
//   real default listen address, http://127.0.0.1:5000 — confirmed by launching
//   `dotnet run --project src/Allegiance.Lobby` (with no appsettings/launch
//   settings it binds Kestrel's default port 5000). Pass --lobby to point at a
//   lobby on another address/port; do not guess.
//
// Note: ConnectionSession.Connect (fixed 2026-09-15) honours whatever host is
// given here — direct-connect works against any reachable server, not just
// loopback.

string lobbyUrl = ServerListing.LobbyUrlDefault;
// P871b — an explicit --lobby must beat the remembered player.json value (the
// intro used to overwrite it), so the launch option records which one won.
bool lobbyUrlExplicit = false;
var positional = new List<string>();
bool wantCapture = false;
bool wantDebugMode = false;
// P448b — client-only kill switch for the remote-ship dead-reckoner. Default OFF
// (i.e. dead-reckoning stays ON, per LaunchOptions.RemoteShipDeadReckoning=true);
// --noDeadReckon flips it so remote ships render on their raw last-known pose.
bool noDeadReckon = false;
// P447b — client-only kill switch for OWN-ship prediction. Default OFF (i.e.
// prediction stays ON, per LaunchOptions.OwnShipPrediction=true); --noPrediction
// flips it so the local hull/camera render on the raw last ServerShipUpdate pose.
bool noPrediction = false;
// P813b — EXPERIMENTAL client-only enable flag for the cubic-Hermite remote-ship
// smoother. Default OFF (dead-reckoner stays the render path); --remoteHermite
// turns it on so remote ships render on a rendered-late, interpolated pose.
bool wantRemoteHermite = false;
// P449a — client-only ambient-dust density (native's user `Debris` preference,
// default 1.0; 0 = off). Mirrors the P378 liveSettings philosophy as a launch
// setting; never sent on the wire.
float? debrisDensity = null;
// P449b — client-only in-flight camera FOV in degrees (native default 50). Mirrors
// the P378 liveSettings philosophy as a launch setting; never sent on the wire.
float flightFovDegrees = 50f;
// P979 — client-only visual-enhancement overrides (`--visuals key=on,...`), applied
// on top of the player profile's `visuals` group. Every flag defaults OFF (native
// look); never sent on the wire.
string? visualsSpec = null;
// P546 — VFX renderer: default ENHANCED; --fx native forces the P545/P263
// native-art path for parity checks (see LaunchOptions.EnhancedVfx).
bool enhancedVfx = true;
// P573 — requested effects tier + volumetric technique (--fx volumetric|displaced).
// Null = platform default (DesktopGL→Volumetric, Android→Enhanced).
Allegiance.ClientCore.State.EffectsQuality? fxEffectsRequested = null;
Allegiance.ClientCore.State.VolumetricTechnique fxVolumetricTech = Allegiance.ClientCore.State.VolumetricTechnique.RaymarchA;
// P547 — soft particles (default ON in Enhanced; --soft off disables) and
// bloom (default OFF; --bloom on enables). See LaunchOptions.
bool softParticles = true;
bool bloomEnabled = false;
bool? bloomOverride = null;
Allegiance.ClientCore.State.EffectsDetail? effectsDetail = null;
// P566 — ship renderer: --ships native (default) | meshy. See LaunchOptions.ShipsNative.
bool shipsNative = true;
// P567 — asteroid renderer: --asteroids native (default) | imported. See LaunchOptions.AsteroidsNative.
bool asteroidsNative = true;
// P576 — sky tier: --sky black | native | hd | procedural (without it: the saved setting, new players procedural) + the aleph
// Compatibility override for visuals.aleph.glimpse (default off).
string skyTier = "black";
bool skyTierGiven = false;   // SK1 — wins over the saved graphics setting
bool? alephGlimpse = null;
// P577 — HD sky global intensity (--sky-intensity F, default 1.0) and the
// low-res asset set (--sky-lowres, for Android).
float skyIntensity = 1.0f;
bool skyLowRes = false;
// P589 — the black-sky space-object toggles (ON by default; --moons off,
// --distant-objects off, --galaxies off disable each).
bool moonsOn = true;
bool distantObjectsOn = true;
bool galaxiesOn = true;
// P592 — the black-sky GIANT object toggle (ON by default; --giant-objects off).
bool giantObjectsOn = true;
// P565 — the offline hull inspector (--inspect) + optional preselect (--inspect-civ / --inspect-hull).
bool inspectRequested = false;
string? inspectCiv = null, inspectHull = null;
string? inspectCatalogue = null;
int inspectShots = 0;
bool inspectDemo = false;
bool inspectRepaired = false;
int inspectAngles = 0;
float inspectDist = 0;
bool inspectStations = false;
string? inspectStation = null;
float? inspectLightTime = null;
float inspectPitch = 22f;
float inspectYaw = 0f;
string? inspectVfx = null;
bool inspectNativeOnly = false, inspectHd = false;
// P498 — when set, wrap the artwork asset source in a recorder and write a JSON
// manifest of which Artwork files the client actually opens on exit. Input for
// Android packaging (P499). Optional.
string? assetManifestPath = null;
// Initial window size for fixed-size recordings: --window 2560x1440 (or
// --window=2560x1440). Null keeps the 1280x720 default; client-only.
int? windowWidth = null, windowHeight = null;
bool borderless = false;   // --borderless: frameless window at the top-left (full-height recordings)
static bool TryParseWindowSize(string v, out int w, out int h)
{
    w = h = 0;
    var parts = v.Split('x', 'X');
    return parts.Length == 2
        && int.TryParse(parts[0], out w) && int.TryParse(parts[1], out h)
        && w >= 320 && h >= 240 && w <= 16384 && h <= 16384;
}

// P572 — strip the live-proof automation flags (--auto-*, --camera,
// --hide-hud, --autoshots, --autoshot-dir, --auto-dock-after, --dock-sweep,
// --exit-after) into a plan; the remaining args parse exactly as before.
var autoPlan = AutoProofPlan.Parse(args, out var autoRest);
args = autoRest.ToArray();

for (int i = 0; i < args.Length; i++)
{
    string a = args[i];
    if (a == "--lobby")
    {
        if (i + 1 < args.Length) lobbyUrl = args[++i];
        lobbyUrlExplicit = true;
    }
    else if (a.StartsWith("--lobby=", StringComparison.Ordinal))
    {
        lobbyUrl = a.Substring("--lobby=".Length);
        lobbyUrlExplicit = true;
    }
    else if (a == "--debris")
    {
        if (i + 1 < args.Length
            && float.TryParse(args[++i], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var fd))
            debrisDensity = fd;
    }
    else if (a.StartsWith("--debris=", StringComparison.Ordinal))
    {
        if (float.TryParse(a.Substring("--debris=".Length),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var fd2))
            debrisDensity = fd2;
    }
    else if (a == "--borderless")
    {
        borderless = true;
    }
    else if (a == "--window" || a.StartsWith("--window=", StringComparison.Ordinal))
    {
        string? v = a == "--window" ? (i + 1 < args.Length ? args[++i] : null) : a.Substring("--window=".Length);
        if (v is not null && TryParseWindowSize(v, out var ww, out var wh))
        {
            windowWidth = ww;
            windowHeight = wh;
        }
        else
            Console.Error.WriteLine($"[monogame] --window: expected WxH (e.g. 2560x1440), got '{v}' - using the default size");
    }
    else if (a == "--flightFov")
    {
        // P449b — client-only in-flight camera FOV override (degrees; native default
        // 50). Defaults in LaunchOptions.FlightFovDegrees; this flag overrides.
        if (i + 1 < args.Length
            && float.TryParse(args[++i], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var ff))
            flightFovDegrees = ff;
    }
    else if (a.StartsWith("--flightFov=", StringComparison.Ordinal))
    {
        if (float.TryParse(a.Substring("--flightFov=".Length),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var ff2))
            flightFovDegrees = ff2;
    }
    else if (a == "--visuals")
    {
        // P979 — `--visuals key=on,viewRange=12000`. Unknown keys warn at startup;
        // the resolved flags are logged once the profile has been read.
        if (i + 1 < args.Length) visualsSpec = args[++i];
        else Console.Error.WriteLine("[monogame] --visuals: expected key=on,... (e.g. radialVisibility=on)");
    }
    else if (a.StartsWith("--visuals=", StringComparison.Ordinal))
    {
        visualsSpec = a.Substring("--visuals=".Length);
    }
    else if (a == "--asset-manifest")
    {
        if (i + 1 < args.Length) assetManifestPath = args[++i];
    }
    else if (a.StartsWith("--asset-manifest=", StringComparison.Ordinal))
    {
        assetManifestPath = a.Substring("--asset-manifest=".Length);
    }
    else if (a == "--capture")
    {
        wantCapture = true;   // the capture args themselves are the positional list
    }
    else if (a == "--debugMode")
    {
        // P385 — client-only boolean presence flag: flip the capture-overview
        // camera FOV to native's real default (50° instead of 100°) for a live
        // framing comparison against native. Set by hand alongside the server's
        // liveSettings.debugMode; never sent on the wire (see the task brief).
        wantDebugMode = true;
    }
    else if (a == "--noDeadReckon")
    {
        // P448b — client-only boolean presence flag: kill switch for the remote-ship
        // dead-reckoner. Renders every REMOTE ship on its raw last-known pose instead
        // of the P448a-dead-reckoned pose, so the two can be A/B'd live. Default OFF
        // (dead-reckoning stays ON); never sent on the wire (see the task brief).
        noDeadReckon = true;
    }
    else if (a == "--noPrediction")
    {
        // P447b — client-only boolean presence flag: kill switch for OWN-ship
        // prediction. Renders the local hull + camera on the raw last ServerShipUpdate
        // pose (today's behaviour) so the latency benefit can be A/B'd live (prediction
        // ON vs OFF). Default OFF (prediction stays ON); never sent on the wire (see
        // the task brief / P378 liveSettings philosophy).
        noPrediction = true;
    }
    else if (a == "--remoteHermite")
    {
        // P813b — EXPERIMENTAL client-only presence flag: enable the cubic-Hermite
        // remote-ship smoother on one render clock (adaptive per-ship render delay).
        // Default OFF (the P448b dead-reckoner renders exactly as today); never sent
        // on the wire.
        wantRemoteHermite = true;
    }
    else if (a == "--fx" || a.StartsWith("--fx=", StringComparison.Ordinal))
    {
        // P546 — VFX renderer switch: --fx native | enhanced | volumetric | displaced.
        // P573 extends it: 'volumetric' = raymarched Technique A, 'displaced' =
        // Technique B (both are the Volumetric tier); native/enhanced unchanged.
        // Used by captures to force the Native path for parity checks.
        string? v = a == "--fx" ? (i + 1 < args.Length ? args[++i] : null)
                                : a.Substring("--fx=".Length);
        var parsed = Allegiance.ClientCore.State.EffectsQualityResolver.ParseFx(v);
        if (parsed is { } p)
        {
            fxEffectsRequested = p.Quality;
            fxVolumetricTech = p.Tech;
            // Legacy bool stays in sync for the existing native/enhanced paths.
            enhancedVfx = p.Quality != Allegiance.ClientCore.State.EffectsQuality.Native;
        }
        else
        {
            Console.Error.WriteLine($"[monogame] --fx: expected 'native|enhanced|volumetric|displaced', got '{v}' - using the default");
        }
    }
    else if (a == "--effects-quality" || a.StartsWith("--effects-quality=", StringComparison.Ordinal))
    {
        string? v = a == "--effects-quality" ? (i + 1 < args.Length ? args[++i] : null) : a.Substring("--effects-quality=".Length);
        if (Enum.TryParse<Allegiance.ClientCore.State.EffectsDetail>(v, true, out var detail) && Enum.IsDefined(detail)) effectsDetail = detail;
        else Console.Error.WriteLine($"[monogame] --effects-quality: expected Low|Medium|High, got '{v}'");
    }
    else if (a == "--soft" || a.StartsWith("--soft=", StringComparison.Ordinal))
    {
        // P547 — soft-particle switch: --soft off|on (default on in Enhanced).
        string? v = a == "--soft" ? (i + 1 < args.Length ? args[++i] : null)
                                  : a.Substring("--soft=".Length);
        if (string.Equals(v, "off", StringComparison.OrdinalIgnoreCase))
            softParticles = false;
        else if (string.Equals(v, "on", StringComparison.OrdinalIgnoreCase))
            softParticles = true;
        else
            Console.Error.WriteLine($"[monogame] --soft: expected 'off' or 'on', got '{v}' - using the default");
    }
    else if (a == "--bloom" || a.StartsWith("--bloom=", StringComparison.Ordinal))
    {
        // P547 — bloom switch: --bloom on|off (default off). Capture CLI toggle.
        string? v = a == "--bloom" ? (i + 1 < args.Length ? args[++i] : null)
                                   : a.Substring("--bloom=".Length);
        if (string.Equals(v, "on", StringComparison.OrdinalIgnoreCase))
            bloomOverride = bloomEnabled = true;
        else if (string.Equals(v, "off", StringComparison.OrdinalIgnoreCase))
            bloomOverride = bloomEnabled = false;
        else
            Console.Error.WriteLine($"[monogame] --bloom: expected 'on' or 'off', got '{v}' - using the default (off)");
    }
    else if (a == "--ships" || a.StartsWith("--ships=", StringComparison.Ordinal))
    {
        // P566 — ship renderer switch: --ships native (default) | meshy.
        // Meshy keeps the P287 AI content models; native renders the ORIGINAL
        // .mdl meshes + native textures (falling back to Meshy on decode failure).
        string? v = a == "--ships" ? (i + 1 < args.Length ? args[++i] : null)
                                   : a.Substring("--ships=".Length);
        if (string.Equals(v, "native", StringComparison.OrdinalIgnoreCase))
            shipsNative = true;
        else if (string.Equals(v, "meshy", StringComparison.OrdinalIgnoreCase))
            shipsNative = false;
        else
            Console.Error.WriteLine($"[monogame] --ships: expected 'native' or 'meshy', got '{v}' - using the default (native)");
    }
    else if (a == "--asteroids" || a.StartsWith("--asteroids=", StringComparison.Ordinal))
    {
        // P567 — asteroid renderer switch: --asteroids native (default) | imported.
        // Imported keeps the P286 shared variants (which now wind like native, P567);
        // native renders each rock from its OWN original .mdl mesh + texture
        // (falling back to imported on decode failure).
        string? v = a == "--asteroids" ? (i + 1 < args.Length ? args[++i] : null)
                                       : a.Substring("--asteroids=".Length);
        if (string.Equals(v, "native", StringComparison.OrdinalIgnoreCase))
            asteroidsNative = true;
        else if (string.Equals(v, "imported", StringComparison.OrdinalIgnoreCase))
            asteroidsNative = false;
        else
            Console.Error.WriteLine($"[monogame] --asteroids: expected 'native' or 'imported', got '{v}' - using the default (native)");
    }
    else if (a == "--sky" || a.StartsWith("--sky=", StringComparison.Ordinal))
    {
        // P576/P588 — sky tier: --sky black | native | hd | procedural (SK1).
        string? v = a == "--sky" ? (i + 1 < args.Length ? args[++i] : null)
                                 : a.Substring("--sky=".Length);
        skyTierGiven = true;
        if (string.Equals(v, "black", StringComparison.OrdinalIgnoreCase))
            skyTier = "black";
        else if (string.Equals(v, "native", StringComparison.OrdinalIgnoreCase))
            skyTier = "native";
        else if (string.Equals(v, "hd", StringComparison.OrdinalIgnoreCase))
            skyTier = "hd";
        else if (string.Equals(v, "procedural", StringComparison.OrdinalIgnoreCase))
            skyTier = "procedural";
        else
            Console.Error.WriteLine($"[monogame] --sky: expected 'black', 'native', 'hd' or 'procedural', got '{v}' - using black");
    }
    else if (a == "--aleph-glimpse" || a.StartsWith("--aleph-glimpse=", StringComparison.Ordinal))
    {
        // P576-B/P607 — the aleph destination-glimpse / transit flare:
        // Explicit compatibility value wins over profile/--visuals at startup.
        string? v = a == "--aleph-glimpse" ? (i + 1 < args.Length ? args[++i] : null)
                                           : a.Substring("--aleph-glimpse=".Length);
        if (AlephGlimpseFlag.Parse(v) is { } ag)
            alephGlimpse = ag;
        else
            Console.Error.WriteLine("[monogame] --aleph-glimpse: expected 'on' or 'off', got '{0}' - preserving profile/--visuals (default off)", v);
    }
    else if (a == "--sky-intensity" || a.StartsWith("--sky-intensity=", StringComparison.Ordinal))
    {
        // P577 — global HD-sky intensity (readability guard; default 1.0).
        string? v = a == "--sky-intensity" ? (i + 1 < args.Length ? args[++i] : null)
                                           : a.Substring("--sky-intensity=".Length);
        if (v is not null && float.TryParse(v, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var si))
            skyIntensity = Math.Clamp(si, 0f, 2f);
        else
            Console.Error.WriteLine($"[monogame] --sky-intensity: expected a number, got '{v}' - using the default (1.0)");
    }
    else if (a == "--sky-lowres")
    {
        // P577 — use the Android/low-res HD sky asset set.
        skyLowRes = true;
    }
    else if (a == "--moons" || a.StartsWith("--moons=", StringComparison.Ordinal))
    {
        // P589 — black-sky moons toggle (--moons on|off, default on).
        string? v = a == "--moons" ? (i + 1 < args.Length ? args[++i] : null)
                                   : a.Substring("--moons=".Length);
        if (string.Equals(v, "off", StringComparison.OrdinalIgnoreCase)) moonsOn = false;
        else if (string.Equals(v, "on", StringComparison.OrdinalIgnoreCase)) moonsOn = true;
        else Console.Error.WriteLine($"[monogame] --moons: expected 'on' or 'off', got '{v}' - using the default");
    }
    else if (a == "--distant-objects" || a.StartsWith("--distant-objects=", StringComparison.Ordinal))
    {
        // P589 — black-sky distant-galaxy/nebula cut-outs toggle (default on).
        string? v = a == "--distant-objects" ? (i + 1 < args.Length ? args[++i] : null)
                                             : a.Substring("--distant-objects=".Length);
        if (string.Equals(v, "off", StringComparison.OrdinalIgnoreCase)) distantObjectsOn = false;
        else if (string.Equals(v, "on", StringComparison.OrdinalIgnoreCase)) distantObjectsOn = true;
        else Console.Error.WriteLine($"[monogame] --distant-objects: expected 'on' or 'off', got '{v}' - using the default");
    }
    else if (a == "--galaxies" || a.StartsWith("--galaxies=", StringComparison.Ordinal))
    {
        // P589 — black-sky deep-field galaxy + Little-Red-Dot field toggle (default on).
        string? v = a == "--galaxies" ? (i + 1 < args.Length ? args[++i] : null)
                                      : a.Substring("--galaxies=".Length);
        if (string.Equals(v, "off", StringComparison.OrdinalIgnoreCase)) galaxiesOn = false;
        else if (string.Equals(v, "on", StringComparison.OrdinalIgnoreCase)) galaxiesOn = true;
        else Console.Error.WriteLine($"[monogame] --galaxies: expected 'on' or 'off', got '{v}' - using the default");
    }
    else if (a == "--giant-objects" || a.StartsWith("--giant-objects=", StringComparison.Ordinal))
    {
        // P592 — black-sky GIANT sky-object toggle (default on).
        string? v = a == "--giant-objects" ? (i + 1 < args.Length ? args[++i] : null)
                                           : a.Substring("--giant-objects=".Length);
        if (string.Equals(v, "off", StringComparison.OrdinalIgnoreCase)) giantObjectsOn = false;
        else if (string.Equals(v, "on", StringComparison.OrdinalIgnoreCase)) giantObjectsOn = true;
        else Console.Error.WriteLine($"[monogame] --giant-objects: expected 'on' or 'off', got '{v}' - using the default");
    }
    else if (a == "--inspect-shots" || a.StartsWith("--inspect-shots=", StringComparison.Ordinal))
    {
        string? v = a == "--inspect-shots" ? (i + 1 < args.Length ? args[++i] : null)
                                           : a.Substring("--inspect-shots=".Length);
        if (v is not null && int.TryParse(v, out var n)) inspectShots = Math.Max(0, n);
    }
    else if (a == "--inspect-demo")
    {
        // P565 — run the scripted showcase sequence in inspect mode (visual proof).
        inspectRequested = true;
        inspectDemo = true;
    }
    else if (a == "--inspect-repaired")
    {
        // P581 — preview the REPAIRED Meshy model in the inspector (view-only).
        inspectRequested = true;
        inspectRepaired = true;
    }
    else if (a == "--inspect-catalogue" || a.StartsWith("--inspect-catalogue=", StringComparison.Ordinal))
    {
        // P581b — drive the catalogue browser to a specific replacement model id on the
        // current hull (e.g. --inspect-catalogue bios-carrier). Sets the browser index so
        // the meshy side draws that catalogue model (repaired preferred).
        string? v = a == "--inspect-catalogue" ? (i + 1 < args.Length ? args[++i] : null)
                                               : a.Substring("--inspect-catalogue=".Length);
        if (!string.IsNullOrWhiteSpace(v)) inspectCatalogue = v!.Trim();
        inspectRequested = true;
    }
    else if (a == "--inspect-angles" || a.StartsWith("--inspect-angles=", StringComparison.Ordinal))
    {
        string? v = a == "--inspect-angles" ? (i + 1 < args.Length ? args[++i] : null)
                                            : a.Substring("--inspect-angles=".Length);
        if (v is not null && int.TryParse(v, out var n)) inspectAngles = Math.Max(0, n);
    }
    else if (a == "--inspect-dist" || a.StartsWith("--inspect-dist=", StringComparison.Ordinal))
    {
        // P581c — close-up inspector framing: override the orbit distance (e.g. 12).
        string? v = a == "--inspect-dist" ? (i + 1 < args.Length ? args[++i] : null)
                                          : a.Substring("--inspect-dist=".Length);
        if (v is not null && float.TryParse(v, System.Globalization.NumberStyles.Float,
                                             System.Globalization.CultureInfo.InvariantCulture, out var d))
            inspectDist = d;
    }
    else if (a == "--inspect")
    {
        // P565 — the offline hull inspector (no server connect).
        inspectRequested = true;
    }
    else if (a == "--inspect-hd")
    {
        inspectRequested = true; inspectHd = true;
    }
    else if (a == "--inspect-native-only")
    {
        inspectNativeOnly = true;
    }
    else if (a == "--inspect-station" && i + 1 < args.Length)
    {
        inspectRequested = true;
        inspectStations = true;
        inspectStation = args[++i];
    }
    else if (a == "--inspect-pitch" && i + 1 < args.Length)
    {
        if (float.TryParse(args[++i], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var pitch)
            && float.IsFinite(pitch))
            inspectPitch = Math.Clamp(pitch, -89f, 89f);
    }
    else if (a == "--inspect-yaw" && i + 1 < args.Length)
    {
        // P1154 — orbit azimuth for a readable side/three-quarter proof of effects that run
        // along the hull axis (the motion-trail ribbon): 0 = eye on +Z, straight astern.
        if (float.TryParse(args[++i], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var yaw)
            && float.IsFinite(yaw))
            inspectYaw = yaw % 360f;
    }
    else if (a == "--inspect-vfx" && i + 1 < args.Length)
    {
        // P1154 — switch VFX on for an unattended proof run (engine, smoke, explosion,
        // projectiles, missiles, mines, chaos); the inspector's scripted demo is not needed.
        inspectVfx = args[++i];
    }
    else if (a == "--inspect-light-time" && i + 1 < args.Length)
    {
        if (float.TryParse(args[++i], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var lightTime)
            && float.IsFinite(lightTime) && lightTime >= 0f)
            inspectLightTime = lightTime;
    }
    else if (a == "--inspect-stations")
    {
        // P615 — the offline STATION inspector: walk the core's 143 station
        // types under the same orbit/angle-sweep/mark-bad workflow as hulls,
        // native .mdl + texture vs the procedural placeholder.
        inspectRequested = true;
        inspectStations = true;
    }
    else if (a == "--inspect-civ" || a.StartsWith("--inspect-civ=", StringComparison.Ordinal))
    {
        string? v = a == "--inspect-civ" ? (i + 1 < args.Length ? args[++i] : null)
                                         : a.Substring("--inspect-civ=".Length);
        if (v is not null) inspectCiv = v;
    }
    else if (a == "--inspect-hull" || a.StartsWith("--inspect-hull=", StringComparison.Ordinal))
    {
        string? v = a == "--inspect-hull" ? (i + 1 < args.Length ? args[++i] : null)
                                          : a.Substring("--inspect-hull=".Length);
        if (v is not null) inspectHull = v;
    }
    else if (!a.StartsWith('-'))
    {
        positional.Add(a);
    }
    // Unknown '-'-prefixed flags are ignored.
}

string host = "127.0.0.1";
ushort port = 2326;
string playerName = savedPlayer?.Pilot ?? "monogame";

// P306 — headless capture launch: `--capture host port name durationSec outdir [maxfps] [camera]`.
// Sets DirectHost/Port/PlayerName so the existing direct-connect path runs, and
// attaches the Capture spec so Game1 renders the fleet overview + PNG sequence.
// Optional trailing `camera` word "chase" selects the local ship's REAL chase
// camera (P338 live-proof) instead of the default fleet-overview camera.
Game1.CaptureSpec? capture = null;
if (wantCapture)
{
    if (positional.Count < 5 ||
        !ushort.TryParse(positional.ElementAtOrDefault(1), out port) ||
        !double.TryParse(positional.ElementAtOrDefault(3), out var dur))
    {
        Console.Error.WriteLine("usage: Client.MonoGame --capture <host> <port> <name> <durationSec> <outdir> [maxfps] [chase]");
        return 1;
    }
    host = positional[0];
    playerName = positional.ElementAtOrDefault(2) ?? "capture";
    string outdir = positional[4];
    double maxfps = 30;
    if (positional.Count >= 6 && double.TryParse(positional[5], out var mf)) maxfps = mf;
    bool chase = positional.Count >= 7 && positional[6].Equals("chase", StringComparison.OrdinalIgnoreCase);
    capture = new Game1.CaptureSpec
    {
        Host = host,
        Port = port,
        PlayerName = playerName,
        DurationSeconds = dur,
        OutDir = outdir,
        MaxFps = maxfps,
        Chase = chase,
    };
}
else
{
    if (positional.Count >= 1) host = positional[0];
    if (positional.Count >= 2 && ushort.TryParse(positional[1], out var p)) port = p;
    if (positional.Count >= 3) playerName = positional[2];
}

// A host+port pair selects the direct-connect (skip-the-lobby) shortcut.
bool haveDirect = positional.Count >= 2;

// P947 — the no-args head seeds `--lobby` from player.json itself; that is a
// saved value, not a command-line pin. Leaving it flagged explicit would let
// it beat a saved connect profile and mislabel the startup `[lobby]` log.
if (lobbyFromSavedPlayer) lobbyUrlExplicit = false;

// P498 — optional asset-manifest recording: wrap the desktop artwork source in
// a recorder and have Game1 read through it, then dump the opened-file list on
// exit. Defaults to null (no recording), preserving today's behaviour.
ManifestAssetSource? manifestGuard = AssetSources.ArtworkManifest;
IAssetSource playerAssets = AssetSources.Game;
RecordingAssetSource? recorder = assetManifestPath is not null
    ? new RecordingAssetSource(playerAssets)
    : null;

var opts = new Game1.LaunchOptions
{
    JoinLinkLaunch = joinLaunch,
    StartTraining = startTraining,
    Benchmark = benchmark,
    Calibration = calibration,
    BenchmarkCollectorUrl = savedPlayer?.Benchmark?.CollectorUrl ?? PlayerConfig.ReadBenchmarkCollectorUrl(),
    PlayerName = playerName,
    LobbyUrl = lobbyUrl,
    LobbyUrlExplicit = lobbyUrlExplicit,
    Capture = capture,
    DebugMode = wantDebugMode,
    // P448b — RemoteShipDeadReckoning defaults ON in LaunchOptions; only the
    // explicit --noDeadReckon flag turns it off (see the flag parse above).
    RemoteShipDeadReckoning = benchmark?.Mode != "replay" && !noDeadReckon,
    // P813b — EXPERIMENTAL; off by default; --remoteHermite enables it. Disabled
    // during a benchmark replay (like P448b/P447b) so replays stay comparable.
    RemoteShipHermite = benchmark?.Mode != "replay" && wantRemoteHermite,
    // P447b — OwnShipPrediction defaults ON in LaunchOptions; only the explicit
    // --noPrediction flag turns it off (see the flag parse above).
    OwnShipPrediction = benchmark?.Mode != "replay" && !noPrediction,
    // P449a — ambient-dust density (default 1.0; --debris overrides, 0 = off).
    DebrisDensity = debrisDensity,
    // P449b — in-flight camera FOV (native default 50°; --flightFov overrides).
    FlightFovDegrees = flightFovDegrees,
    // P979 — the client-only `--visuals key=on,...` override, applied on top of
    // the profile's `visuals` group at startup (see LaunchOptions.VisualsOverride).
    VisualsOverride = visualsSpec,
    // P546 — VFX renderer (Enhanced default; --fx native forces native-art path).
    EnhancedVfx = enhancedVfx,
    // P573 — effects tier + volumetric technique (--fx volumetric|displaced).
    EffectsRequested = fxEffectsRequested,
    VolumetricTech = fxVolumetricTech,
    // P547 — soft particles (default on in Enhanced; --soft off) + bloom
    // (default off; --bloom on).
    SoftParticles = softParticles,
    Bloom = bloomEnabled,
    BloomOverride = bloomOverride,
    EffectsDetail = effectsDetail,
    // P566 — ships renderer (default native; --ships native|meshy).
    ShipsNative = shipsNative,
    // P567 — asteroid renderer (default native; --asteroids native|imported).
    AsteroidsNative = asteroidsNative,
    // P576/P588 — sky tier (--sky black|native|hd|procedural) + aleph glimpse override (default off, P1123).
    SkyTier = skyTier,
    SkyTierGiven = skyTierGiven,
    AlephGlimpse = alephGlimpse,
    // P577 — global HD-sky intensity (default 1.0) + low-res asset set.
    SkyIntensity = skyIntensity,
    SkyLowRes = skyLowRes,
    // P589 — black-sky space-object toggles (moons / distant objects /
    // galaxies; ON by default, --… off disables).
    MoonsOn = moonsOn,
    DistantObjectsOn = distantObjectsOn,
    GalaxiesOn = galaxiesOn,
    // P592 — the black-sky GIANT object (ON by default, --giant-objects off).
    GiantObjectsOn = giantObjectsOn,
    // P565 — the offline hull inspector (+ optional civ/hull preselect).
    Inspect = inspectRequested,
    InspectCiv = inspectCiv,
    InspectHull = inspectHull,
    InspectShots = inspectShots,
    InspectDemo = inspectDemo,
    InspectRepaired = inspectRepaired,
    InspectAngles = inspectAngles,
    InspectDist = inspectDist,
    InspectStations = inspectStations,
    InspectStation = inspectStation,
    InspectLightTime = inspectLightTime,
    InspectPitch = inspectPitch,
    InspectYaw = inspectYaw,
    InspectVfx = inspectVfx,
    InspectNativeOnly = inspectNativeOnly,
    InspectHd = inspectHd,
    InspectCatalogue = inspectCatalogue,
    // P572 — live-proof automation plan (null when no --auto-* flag was given).
    AutoProof = autoPlan.AnyActive ? autoPlan : null,
    WindowWidth = windowWidth,
    WindowHeight = windowHeight,
    Borderless = borderless,
    // P498 — when --asset-manifest is given, the game reads artwork through the
    // recorder so the opened-file manifest is captured.
    AssetSource = (IAssetSource?)recorder ?? playerAssets,
};
// RP1 — only for somebody who plays: a benchmark, a capture or the hull inspector must not download anything.
if (benchmark is null && calibration is null && capture is null && !inspectRequested)
{
    opts.RemodelPackSource = ClientUpdateBootstrap.RemodelPackSource(args);
    opts.RemodelPackKey = ClientUpdateBootstrap.ResolvePublicKey(AppContext.BaseDirectory);
}

if (capture is not null)
{
    opts.DirectHost = capture.Host;
    opts.DirectPort = capture.Port;
    Console.WriteLine($"[monogame] CAPTURE mode: {capture.Host}:{capture.Port} as '{capture.PlayerName}', {capture.DurationSeconds:0.##}s -> {capture.OutDir}");
}
else if (haveDirect)
{
    opts.DirectHost = host;
    opts.DirectPort = port;
    Console.WriteLine($"[monogame] direct connect: {host}:{port} as '{playerName}' (lobby skipped)");
}
else
{
    // P731 — no game-starting arguments: open the intro screen (native's
    // introscreen.cpp) where the player chooses single or multiplayer. This is
    // what the P644/P726 desktop shortcut runs. Command-line args ([host]
    // [port] [name], capture, inspect) still bypass the intro entirely.
    opts.Intro = true;
    Console.WriteLine("[monogame] intro mode: no positional args (choose Single Player or Multiplayer at start)");
}

// LA1 — the start window and the saved window are for somebody who plays; a measurement, a proof or --vr brings its own window.
bool vrHere = !OperatingSystem.IsMacOS();   // GlContextBinding has no macOS form
bool vrNow = vrOptions.Enabled;
opts.VrAsked = vrOptions.Enabled;
opts.VrSoftware = vrHere ? () => Allegiance.ClientCore.Vr.OpenXrProbe.Look(vrOptions) : null;
if (startRules.HarmlessEnvironment && benchmark is null && calibration is null && capture is null && !inspectRequested && !autoPlan.AnyActive && (!vrOptions.Enabled || startRules.ShowsBefore(vrAsked: true, false)))
{
    var saved = IntroPreferences.Load();
    opts.SafeSettings = startRules.SafeSettings;
    opts.StartWindow = opts.Intro && startRules.ShowsBefore(vrOptions.Enabled, saved.SkipStartWindow);
    vrNow = startRules.VrAtOnce(vrOptions.Enabled, saved.VrHeadset, opts.StartWindow, vrHere);
    if (windowWidth is null && !borderless && !startRules.SafeSettings)
    {
        opts.Window = saved.Window;
        // The new default is for the player's plain start, with or without the start window; a join link and the like keep theirs.
        opts.DefaultWindow = opts.StartWindow || opts.Intro && startRules.Plain;
    }
    if (opts.StartWindow || opts.DefaultWindow || opts.Window is not null) Allegiance.ClientCore.MonoGame.StartWindow.Monitors.UseRealPixels();
}

// P749 — record the launch mode so a crash report says what the client was
// doing. Finer-grained modes (training/skirmish/connect) are set by Game1 as
// the player moves between screens.
CrashLog.SetMode(opts.DirectHost is { Length: > 0 } ? $"connect:{opts.DirectHost}:{opts.DirectPort}"
    : opts.Intro ? "intro" : opts.Capture is not null ? "capture" : "direct");

// Install before SDL creates a window so a cold Finder URL event is captured too.
var pendingMacLinks = new System.Collections.Concurrent.ConcurrentQueue<string>();
using var macJoinLinks = MacJoinLinkEvents.Install(pendingMacLinks.Enqueue);
using var game = new Game1(opts);
if (vrHere || vrOptions.Enabled) game.VrSinkAgain = () => new Allegiance.ClientCore.Vr.OpenXrPresenter(vrOptions);   // MA-031 — the player's retry; LA1 — and Play
if (vrNow)
{
    Console.WriteLine("[vr] VR requested; OpenXR starts on the first frame and falls back to flat if it cannot");
    game.AttachVrFrameSink(new Allegiance.ClientCore.Vr.OpenXrPresenter(vrOptions));
}
game.Activated += (_, _) => { while (pendingMacLinks.TryDequeue(out var url)) game.ReceiveJoinLink(url); };
game.Exiting += (_, _) => macJoinLinks?.Dispose();
// SDL may deliver the Apple Event after Activated; drain it every frame as well.
game.UrlOpenEvents = pendingMacLinks;
if (recorder is not null)
{
    // P498 — on exit, serialize the manifest of Artwork files the client
    // actually opened during this session.
    game.Exiting += (_, _) =>
    {
        string json = recorder.ToManifestJson(AssetSources.ResolveRoot());
        System.IO.File.WriteAllText(assetManifestPath!, json);
        Console.WriteLine($"[manifest] recorded {recorder.OpenedCount} opened Artwork files " +
                          $"({recorder.TotalBytes:N0} bytes) -> {assetManifestPath}");
    };
}
try
{
    game.Run();
}
catch (Exception ex)
{
    // P749 — an exception that escaped the MonoGame loop (rare; the AppDomain
    // handler above is the backstop) must still leave a crash report before
    // the process terminates.
    CrashLog.WriteCrash(ex, "MonoGame game loop");
    throw;
}
if (game.BenchmarkFailed) return 1;
if (manifestGuard is { Violations.Count: > 0 })
{
    Console.Error.WriteLine("Unlisted artwork opened: " + string.Join(", ", manifestGuard.Violations));
    return 2;
}
return 0;
