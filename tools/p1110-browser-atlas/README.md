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
