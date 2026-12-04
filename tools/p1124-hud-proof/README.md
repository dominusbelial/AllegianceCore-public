# P1124 HUD proof

Use the P1109/P1110 loopback host, verified artwork packs, Playwright and Chromium.
No production screenshot or benchmark hooks are installed. `prepare.py` copies the
browser frame into scratch and writes a targets file that adds `GameProof.cs` and
`MenuProof.cs` only to that publish. The C1 switch excludes the added builders,
fields and collapsed map, leaving scene, session and frame-probe code identical.

```bash
python3 tools/p1124-hud-proof/prepare.py .scratch/p1124/browser-proof
dotnet publish src/Allegiance.ClientCore.Browser -c Release \
  -p:CustomAfterMicrosoftCommonTargets="$PWD/.scratch/p1124/browser-proof/proof.targets" \
  -o .scratch/p1124/proof-publish
```

Stage the ordinary starter/join/sector/battle packs, run the current scene builder
with a `tools/galaxy-atlas` derived directory, and finalize once with
`tools/p1053-browser-publish.py` and `tools/p1061-browser-provenance.py` as described
in `tools/p1110-browser-atlas/README.md`. Start a fresh host for that finalized
generation: the lobby deliberately snapshots its closed file registry at startup.

Reserve two side-0 seats through the existing bot driver's `despawn_bot` command
(the host already reserves one). This keeps both human clients on the same side
within the normal team-balance rule. Keep at least three ordinary combat bots for
the battle. Start the desktop witness and browser against this one host:

```bash
dotnet build tools/p1124-hud-proof
xvfb-run -a -s '-screen 0 3840x2160x24' env SDL_VIDEODRIVER=x11 LIBGL_ALWAYS_SOFTWARE=1 ALLEGIANCE_FRAME_CAP=30 \
  dotnet tools/p1124-hud-proof/bin/Debug/net10.0/p1124-hud-proof.dll \
  "$HOST_DIRECTORY" "$DESKTOP_OUTPUT" &
REVIEW_STYLE=Classic node tools/p1124-hud-proof/sample.cjs \
  "$NPM" "$HOST_DIRECTORY" "$OUTPUT_JSON" "$DESKTOP_OUTPUT"
```

`NPM` is a scratch npm project containing `playwright@1.65.1` and
`@sparticuz/chromium@153.0.0`; the latter needs Linux NSS/NSPR libraries on this
lane. Keep dependencies, credentials and raw JSON under ignored scratch.

Xvfb is required for resizable desktop captures on this lane: SDL offscreen
retains a smaller physical drawable when resized, clipping 1920 images.
The desktop tool runs the actual DesktopGL `Game1` with an ordinary authenticated
TCP session, uses the existing autopilot and real incoming orders, and captures
its real backbuffer. The browser follows the same ordinary join/warp/dock path.
Each paired receipt verifies the sector and exact canvas/backbuffer size. Captures
cover Classic/Modern at 1920x1080 and 800x480, ordinary flight, clock pane,
inventory pane, an actual queued-order tip, and the docked screen. `ReviewHudInfo`
reports shared builder inputs after capture; these calls/readbacks are outside
the timed window. A native hangar intentionally hides the flight HUD; the browser
has no docked command-view scene, documented as a proof limitation in the report.

Use `run.sh GENERATION NPM_PROJECT OUTPUT HTTPS_PORT both-timing` to measure
Classic and Modern on one connection; `captures` runs only the capture matrix.
For a single style timing run without captures, use mode `timing` and
`REVIEW_STYLE=Modern`. The off/on windows stay in the same live browser session.
The original P1109 frame probe counts actual managed ticks and GL calls without
readback or a GPU fence. These software-rendered timings are comparative CPU
submission measurements, not hardware GPU benchmarks.

Stop the desktop via its output directory's `stop` file and wait for its owned
process. Then stop the host via its `stop` file and wait for it. The host owns its
proxy and bot driver. Keep only reviewed PNG pairs and sanitized summary receipts
under the report assets; no artwork bundles, bearer tokens or raw host state.

After a completed capture run, `python3 tools/p1124-hud-proof/collect.py OUTPUT
REPORT_ASSETS` creates the twenty full-size desktop | browser pairs using the
P1063 image tool and writes the sanitized C1 receipts and image hashes.

## C2 targeting proof

Use `prepare.py OUTPUT --slice C2` and the same custom targets for both the browser
publish and the desktop witness build. The overlay adds `TargetProof.cs` only to
these scratch builds. A normal solution build/publish contains no review exports.
Stage the ordinary packs, including the native target-selection chime in the join
closure, and finalize the generation as above. Then run:

```bash
tools/p1124-hud-proof/run.sh GENERATION NPM_PROJECT OUTPUT HTTPS_PORT c2-captures
python3 tools/p1124-hud-proof/collect.py OUTPUT REPORT_ASSETS
tools/p1124-hud-proof/run.sh GENERATION NPM_PROJECT TIMING_OUTPUT HTTPS_PORT c2-timing
```

`c2` combines both modes. C2 reserves two ordinary side-0 pilot seats and runs ten
bots per side. Both pilots buy the same compatible mounted kit in PCore001's human-faction
terminal stealth fighter (hull 17, native lead capability) through real
loadout requests, launch and navigate real warps. The read-only camera overlay
frames the same selected live object in both heads for ship/off-screen/crowd and
station cases. Velocity and lock use the actual pilot camera; lock steering uses
the existing autopilot steering calculation and real missile-lock snapshots.
After a real enemy reaches the battle sector, the driver pushes its ordinary
`idle` routine onto the bots. This stops fresh gunfire during the paired handoff;
all real flight/server snapshots continue. No pose, sector, visibility, damage,
lock fraction or HUD value is fabricated.
The harness retries a capture when a selected enemy dies or warps; exhausted
retries are recorded as missing evidence rather than silently omitted.

The matrix is seven situations × two styles × two sizes: ship, off-screen ship,
crowded ship view, chase velocity, cockpit velocity, friendly station and real
lock with granted lead. Native velocity/lead surfaces are cockpit-only: the chase
case proves their absence and the additional cockpit case proves the marker.
Receipts retain target identity, sector, exact viewport, timestamps and the real
shared-builder values. The pilots have distinct positions, so live distances,
lock state and target-relative values can differ even at the same moment.

For timing, run with other software-rendered proofs idle. One connection targets
a real friendly station throughout Classic/Modern off/no-preview/on windows.
The timing mode leaves the desktop witness stopped to avoid a second software
renderer competing with the browser. The existing frame probe measures managed
CPU submission and GL calls; the C2
overlay separately measures the preview pass with retained histogram storage.
All readbacks and receipt serialization occur outside timed frames. Whole-frame
allocation totals include the pre-existing scene/network path; preview-pass
allocations and the headless warm-builder assertion isolate the added work.

## P1126 radar roster proof

Use `prepare.py OUTPUT --slice Radar`, then publish the browser with that targets
file as above. Build the desktop witness with the same targets file and an
isolated `--artifacts-path`; the optional sixth `WITNESS_RUNTIME` argument may point at its output directory
so other normal builds cannot replace the witness's scratch overlay. Stage the
ordinary packs and finalize the generation. The existing host's P1075 station
fixture builds a station through the native construction path in the battle
sector; ordinary bots are switched to their existing idle routine afterwards.
No ship pose, health, ore, contact or HUD value is injected.
For this local host, finalize with `--client-version 2.0.0`; its ordinary minimum
version check deliberately refuses a publish with missing release metadata.

Run `run.sh GENERATION NPM_PROJECT OUTPUT HTTPS_PORT radar-captures` for sixteen
pairs: all four radar modes × Classic/Modern × 1920×1080/800×480. The proof pins render scale and ambient effect quality through the existing P1083
benchmark seam while keeping the real pacing sampler. The cameras use
one supplied world-space eye/center and projection. The driver asserts exact eye,
view and projection equality in each pair. The pilots retain their own real
positions, so range labels and own-relative bearings may differ; raw receipts
record both positions. `collect.py` keeps compact camera/count/hash receipts and
PNG pairs; full contacts stay in scratch.

`radar-timing` runs eight 15-second windows on one browser connection: the old
browser roster and the shared roster, both styles and both sizes, in All mode.
The scratch legacy method is extracted from HEAD rather than kept in production.
Only the roster/drawing passes change; scene, camera, network and frame probe are
the same. The shared snapshot + roster pass is also timed directly, with retained
histogram storage and allocation counters. Both variants receive a 20-second
prewarm, whose counters are retained separately, then the usual two-second warmup
before each measured window. `radar` combines captures and timing,
stopping the desktop before timing. Keep other builds and proofs idle for those
windows. All review methods and the legacy code exist only in this scratch build.
