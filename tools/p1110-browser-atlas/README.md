# P1110 atlas proof

Use the environment, nine recorded flight inputs, compiled content, local proof
host and Chromium packages described in
[the P1109 recipe](../p1109-browser-review/README.md). Keep NuGet HTTP/packages,
XDG directories, publish generations, credentials and full samples under
`.scratch/`. No remote game host is needed.

Build the atlas and compare it with the actual DesktopGL decoder, runtime
packing, uploaded pixels and UVs:

```bash
DOTNET=${DOTNET:-dotnet}
"$DOTNET" build tools/galaxy-atlas
SDL_VIDEODRIVER=offscreen "$DOTNET" tools/galaxy-atlas/bin/Debug/net10.0/galaxy-atlas.dll \
  "$ALLEGIANCE_ARTWORK_PATH" .scratch/p1110/atlas --verify-desktop
```

Ordinary `scripts/publish-browser-flight.sh` invokes the tool automatically and
passes its derived directory to the scene builder. The preview script does not
build scene packs and needs no atlas. Never place atlas output in the artwork
root or in tracked source directories.

For loader timings and fixed-camera sky captures, create a scratch targets file
and pass it only to a proof publish. To measure the pre-change renderer, save
its source from the base revision into scratch and pass `--legacy-galaxy`.
Both variants keep the same Release settings, diagnostic call stacks and scene
sources apart from the derived galaxy asset.

```bash
python3 tools/p1110-browser-atlas/prepare.py .scratch/p1110/proof
"$DOTNET" publish src/Allegiance.ClientCore.Browser -c Release \
  -p:CustomAfterMicrosoftCommonTargets="$PWD/.scratch/p1110/proof/proof.targets" \
  -o .scratch/p1110/proof/publish
```

Stage the same verified starter/join/sector/battle packs and notices into that
publish, and finalize with `tools/p1053-browser-publish.py` and
`tools/p1061-browser-provenance.py`, as in P1109. For an already finalized source
generation, resolve notice filenames through its `app-manifest.json` mapping
and copy their bytes under the original logical notice names in the new
publish. This lets finalization build the new generation's notice mapping. Use the original PNG scene
pack for the baseline and the new atlas pack for the after generation.

Start your own `tools/p1051-browser-host` using P1109's `fly` wrapper. Replace
its Node command with the following, using a new host directory and output file
per run. Stop the owned host through its `stop` file and wait for its PID.

```bash
REVIEW_ART_TRACE=1 REVIEW_STYLE=Classic \
  node tools/p1110-browser-atlas/sample.cjs "$NPM" "$HOST_DIRECTORY" "$OUTPUT_JSON"
python3 tools/p1110-browser-atlas/summarize.py "$GENERATION" "$OUTPUT_JSON" "$SUMMARY_JSON"
```

Repeat for Modern. Each browser context is fresh. The script registers a local
virtual passkey, follows the P1109 launch/warp/battle route, records continuously
from before join until the final settled sample, and saves a 1280×670 sky-only
render of the real resident sky at a fixed camera. The style and sector are
recorded. Capture readbacks occur after the timing window closes. The optional
`REVIEW_FALLBACKS=1` on an after generation also checks valid, missing and
invalid atlas paths through the actual browser renderer, after measurement.
It checks three sector selections per case and zero PNG opens.

The P1109 frame probe now counts `readPixels`, retains monotonic frame times,
and records scratch loader timing marks in their actual frame. Call-stack
sampling recognizes the real atlas dimensions as well as the original texture
ordinals. Summary windows contain two seconds before promotion, the entire
promotion tick and two seconds after it. They report maxima and >50 ms counts,
request counts and encoded bodies for precisely the `scene-paintings` members.
All calls in that frame are counted, including unrelated scene work. Timed
loader marks identify the remaining distant-object cost separately.

## P1110b distant paintings

The same publisher also writes six source-hashed `p589obj/<slug>-<sha>.rgba`
textures into its derived directory. `--verify-desktop` compares every byte
with the actual `DistantObjectRenderer` PNG/readback/premultiply path and writes
`desktop-distant-proof.json`. Do not publish if any channel differs.

For the P1110b before generation, save `DistantObjectRenderer.cs` from the base
revision under scratch and use `prepare.py OUTPUT --legacy-distant SAVED_SOURCE
--distant-capture`. The after generation uses `prepare.py OUTPUT
--distant-capture`. Keep the galaxy atlas in both generations; only the six
paintings change from PNGs to derived textures. Stage the before scene pack
using the base scene builder. Both use the same ordinary pack builders and
Release settings. The fixed camera faces the first distant painting selected
by `SpaceObjectMath.PlaceDistant` in the resident sector, with the same 65-degree
FOV and 1280×670 target, so the painting is actually in view.

`REVIEW_FALLBACKS=1` on a P1110b after publish checks the browser's valid,
missing, invalid and PNG-only cases after the timing/capture window. Each case
selects three sectors, checks single-attempt loading, and reads back a fixed
low-alpha GPU pixel. These synthetic fallback fixtures need no real artwork.
Use the same `sample.cjs`, `summarize.py` and `compare.py` commands as above.

The final P1110b renderer uploads one painting per call from the browser's
per-frame promoter, keeping the library hidden until completion. The scratch
instrumenter times each actual `LoadNextPainting` upload as `distant-upload`
and times first enumeration as `distant`. The summary lists all six promotion
frames, their aggregate GL calls, each upload duration, the worst promotion tick
and its following interval. The window spans two seconds before the first
upload through two seconds after the last. `distantLoaderTotalMs` includes first
enumeration plus all uploads without counting the nested first upload twice.
Fallback checks also verify one upload at each of six steps, no visible objects
before step six, and no reload on a later sector change.

## P1110c glimpse preparation

Use `prepare.py OUTPUT --glimpse-trace --glimpse-capture` for split planet
(decode, premultiply, upload), moon (readback, generation, upload), destination
sky draw, full preparation and restore timings. These are scratch copies; the
shipped assemblies have no timers. `--source-root SAVED_ROOT` selects a baseline
snapshot with the same paths for the four shared renderers (`PlanetPoster`,
`MoonRenderer`, `BlackSkyRenderer`, `AlephGlimpseRenderer`) and browser
`Game1.Scene.cs`, `Game1.Sectors.cs`, `Assets/SectorTexturePool.cs`. Save those
seven pre-change sources before editing; the unchanged galaxy/distant renderer
and all packs stay identical across generations.

Run the sample with `REVIEW_GLIMPSE=1`, and also set
`REVIEW_EXPECT_CACHED_MOONS=1` for the changed generation. After timing stops,
the changed generation uses the ordinary starmap to prefetch Ceto and records
actual flight-frame latency and the pump's queue-to-resident frame count for
`nebplnt45bmp`. No manual pump calls enter this residency measurement.
The GPU proof then selects Ceto → Ixion → Ceto, changes and restores the light,
and visits twenty synthetic cluster IDs: it requires zero restores' readbacks,
a new disc for changed light, and eight cached sets. The fixed capture uses
real Ixion/Ceto cluster/warp data, faces Ixion's planet, and puts the real
funnel/glimpse 15 degrees away at 1,200 units, with a fixed funnel clock.
Both native planets are resident before capture; proof-only warm-up may drive
pump steps after measurement. Readbacks/capture do not enter flight timings.

```bash
REVIEW_ART_TRACE=1 REVIEW_GLIMPSE=1 REVIEW_EXPECT_CACHED_MOONS=1 REVIEW_STYLE=Modern \
  node tools/p1110-browser-atlas/sample.cjs "$NPM" "$HOST_DIRECTORY" "$OUTPUT_JSON"
python3 tools/p1110-browser-atlas/glimpse-summary.py "$GENERATION" "$OUTPUT_JSON" "$SUMMARY_JSON"
python3 tools/p1110c-desktop-source-tests.py
```

The summary preserves P1110b's exact promotion window, lists every preparation
frame and its GL calls/split timings, and separates the full-route slow ticks
from that window. Use `compare.py` for the four fixed-sector PNGs. Keep all
raw samples, generated pixels, publication outputs and credentials in scratch;
only the four comparison captures belong in the report assets.
