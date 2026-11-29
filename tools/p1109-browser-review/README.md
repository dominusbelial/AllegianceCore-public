# Reproducing the P1109 measurements

Run from the repository root in Bash on Linux. Use .NET SDK 10.0.404, original artwork in `ALLEGIANCE_ARTWORK_PATH`, readable compiled desktop XNB content, Python 3, Node and an unused pair of loopback ports for each proof host. Set `NPM` to a local npm project containing `playwright@1.65.1` and `@sparticuz/chromium@153.0.0`. If needed, install those packages in a scratch npm project. The Chromium distribution requires its Linux shared libraries. Point `LD_LIBRARY_PATH` at the unpacked libraries when using the serverless distribution. A readable NuGet fallback cache is optional. All result JSON, proof credentials and temporary files belong in the ignored scratch tree.

## Publish and fly

The preparation script extracts the nine committed P1051 inputs and writes benchmark project files under scratch. It is safe to repeat with the same revision. Use fresh publication and sample directories for a new run.

```bash
export W="$PWD/.scratch/p1109" R="$PWD/tools/p1109-browser-review"
export DOTNET="$(command -v dotnet)"
export TMPDIR="$W/tmp" DOTNET_CLI_HOME="$W/cli" NUGET_HTTP_CACHE_PATH="$W/http"
export XDG_RUNTIME_DIR="$W/run" XDG_DATA_HOME="$W/data" XDG_CACHE_HOME="$W/cache"
export XDG_CONFIG_HOME="$W/config" FONTCONFIG_PATH="$W/fontconfig"
mkdir -p "$TMPDIR" "$DOTNET_CLI_HOME" "$XDG_RUNTIME_DIR" "$XDG_DATA_HOME" "$NUGET_HTTP_CACHE_PATH"
chmod 700 "$XDG_RUNTIME_DIR"
python3 "$R/prepare.py"
dotnet tool restore
dotnet build src/Allegiance.ClientCore.MonoGame -c Debug
dotnet build tools/allegiance-mcp -c Debug
dotnet build tools/p1051-browser-host -c Debug
scripts/publish-browser-preview.sh "$W/preview"
T="$W/traces"
BROWSER_CLIENT_VERSION=2.0.0 scripts/publish-browser-flight.sh "$W/flight" \
  "$T"/opens/{Classic,Modern}.json "$T"/flight-opens4/{Classic,Modern}.json \
  "$T"/flight-opens3/{Classic,Modern}.json "$T/flight-opens-enemy/Modern.json" \
  "$T/flight-miners0/Classic.json" "$T/flight-miners1/Modern.json"
```

The lane reused existing compiled content checked against the manifests. Setting the proof's client version during publication is equivalent to supplying the same generated client-version JSON before starting the host. The debug host invokes the debug driver. Set `PORT` to an unused port whose successor is also free. `fly` waits for its own bot-ready file, runs the browser, then stops and waits for that host. Each run needs a fresh run label. The sample generates local credentials and reads only that host's state, checks its loopback origin, and blocks off-origin page requests.

```bash
fly() (
  set -eu
  root=$1 run=$2 port=$3
  dir="$W/host-$run"
  mkdir "$dir"
  dotnet tools/p1051-browser-host/bin/Debug/net10.0/p1051-browser-host.dll \
    "$ALLEGIANCE_ARTWORK_PATH" "$root" "$dir" --bots 5 --seconds 900 \
    --https-port "$port" --lobby-port "$((port+1))" >"$dir/host.log" 2>&1 &
  pid=$!
  trap 'touch "$dir/stop"; wait "$pid" || true' EXIT
  for ((i=0;i<180;i++)); do
    [[ -f "$dir/battle-ready" ]] && break
    kill -0 "$pid" || exit 1
    sleep 1
  done
  test -f "$dir/battle-ready"
  node "$R/sample.cjs" "$NPM" "$dir" "$W/$run.json"
)
fly "$W/flight" steady "$PORT"
REVIEW_STYLE=Classic fly "$W/flight" classic "$PORT"
python3 "$R/summarize.py" "$W/flight" "$W/steady.json"
node "$R/compression.cjs" "$W/flight" "$W/steady.json"
```

## Diagnostics and variant comparisons

The normal client has no review callbacks. Include `Diagnostics.cs` only in a scratch publish and rerun the same host. Separate frame timing, GC and stack samples. `REVIEW_MICRO` injects core/map bytes as harness inputs; the page does not fetch them from another host. `REVIEW_ART_TRACE` reenters managed code only for specified texture-call ordinals to identify the loader. The trace changes elapsed time. `REVIEW_GC_LOG` injects Mono GC logging into the generated bootstrap using Playwright route fulfillment. Set `REVIEW_MENU_ONLY=1` for a short boot check. A full-trim boot failure returns nonzero.

```bash
variant() (
  set -eu
  name=$1
  shift
  dotnet publish src/Allegiance.ClientCore.Browser -c Release \
    --artifacts-path "$W/intermediates-$name" -o "$W/$name" "$@"
  root="$W/$name/wwwroot"
  cp -al "$W/flight/packs" "$root/"
  cp "$W"/flight/{*-manifest.json,*-receipt.json,artwork-provenance.json} "$root/"
  python3 tools/p1053-browser-publish.py "$root" --client-version 2.0.0
)
variant diag -p:CustomAfterMicrosoftCommonTargets="$W/diag.targets"
REVIEW_DIAGNOSTICS=1 REVIEW_GC_LOG=1 fly "$W/diag/wwwroot" gc-steady "$PORT"
REVIEW_DIAGNOSTICS=1 REVIEW_MICRO=1 REVIEW_MENU_ONLY=1 fly "$W/diag/wwwroot" micro "$PORT"
REVIEW_ART_TRACE=1 fly "$W/diag/wwwroot" traced "$PORT"
python3 "$R/summarize.py" "$W/flight" "$W/gc-steady.json"
python3 "$R/summarize.py" "$W/flight" "$W/micro.json"
variant full -p:TrimMode=full
variant invariant -p:InvariantGlobalization=true
```

Stock, full trim, invariant, worker and diagnostics used the SDK without `wasm-tools`. The following variants used the same SDK version with `wasm-tools` installed. On a read-only SDK the lane made a scratch copy of the SDK, used a writable package cache and installed the workload into that copy. Set `PATH` and `DOTNET_ROOT` to select the intended SDK. Use a fresh intermediates path per flag, especially after a threaded build. Interleaving native outputs produced two invalid variants in the first experiment.

```bash
dotnet workload install wasm-tools
variant relink
variant aot -p:RunAOTCompilation=true
variant simdclean -p:WasmEnableSIMD=false
variant jitclean -p:BlazorWebAssemblyJiterpreter=false
variant threads -p:WasmEnableThreads=true
for name in invariant relink aot simdclean jitclean; do
  fly "$W/$name/wwwroot" "sample-$name" "$PORT"
done
REVIEW_MENU_ONLY=1 fly "$W/full/wwwroot" sample-full "$PORT"
```

The baseline series sampled the invariant menu only and the relink menu plus a separate relink flight. `summarize.py ROOT RESULT` accepts each result. Obtain the framework totals with `python3 "$R/summarize.py" "$W/VARIANT/wwwroot/_framework"` and sum the disjoint file rows.

The threaded smoke test used four static fixtures. The isolated copy sets COOP same-origin and COEP require-corp. The alias copy also resolves the SDK worker filename through the generated app-manifest. The plain alias fixture permits the separate headerless control. All preserve P1047's MIME handling, CSP and compression.

```bash
for server in tools/p1047-static-server.py "$W/isolated-static.py" "$W/aliased-plain.py" "$W/aliased-isolated.py"; do
  (
    name=$(basename "$server" .py)
    python3 "$server" "$W/threads/wwwroot" --port "$PORT" >"$W/$name-http.log" 2>&1 &
    pid=$!
    trap 'kill "$pid"; wait "$pid" || true' EXIT
    sleep 1
    timeout --kill-after=5s 75s node "$R/static-probe.cjs" "$PORT" --menu-only >"$W/$name-browser.log" 2>&1
  ) || true   # retain each boot failure and continue to the next fixture
done
```

## Native and browser worker calibration

```bash
dotnet build tools/allegiance-mcp -c Release
dotnet build "$W/p1051-browser-host" -c Release
python3 "$R/native-sample.py" \
  "$W/p1051-browser-host/bin/Release/net10.0/p1051-browser-host.dll" \
  "$ALLEGIANCE_ARTWORK_PATH" "$W/flight" "$W/native" "$PORT"
dotnet build "$W/corebench" -c Release
dotnet "$W/corebench/bin/Release/net10.0/corebench.dll" \
  "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc" "$ALLEGIANCE_ARTWORK_PATH/XXV_simple.igc"
dotnet publish "$W/workerproj" -c Release -o "$W/workerpub"
mkdir -p "$W/worker-site/worker"
cp -al "$W/flight/." "$W/worker-site/"
cp -a "$W/workerpub/wwwroot/." "$W/worker-site/worker/"
cp "$R/worker-probe.mjs" "$W/worker-site/worker/probe.js"
(
  set -eu
  python3 tools/p1047-static-server.py "$W/worker-site" --port "$PORT" >"$W/worker-host.log" 2>&1 &
  pid=$!
  trap 'kill "$pid"; wait "$pid" || true' EXIT
  sleep 1
  node "$R/static-probe.cjs" "$PORT"
)
```

The native sampler pins only its owned host and descendants, waits 20 s after ready, samples 30 s and verifies that the process set stayed stable. The desktop corebench emits game diagnostics before the JSON rows. The worker probe measures a second runtime beside the first KNI menu frame. Each microbenchmark row contains seats/side, sectors, packet bytes, then three triples (mean ms, p95 ms, allocated bytes) for mission update, encode/pack and unpack/decode. Read the kernel and browser queue results separately from full-match capacity.
