#!/usr/bin/env bash
# Own one loopback host, two clients and their shutdown. Build/publish first.
# commands-b-models captures only the four docked P1131B pairs and measures scene fixes.
set -euo pipefail
if (( $# < 4 || $# > 6 )); then echo 'Usage: run.sh GENERATION NPM_PROJECT OUTPUT HTTPS_PORT [all|captures|timing|both-timing|c2|c2-captures|c2-timing|radar|radar-captures|radar-timing|c3|c3-captures|c3-timing|c4|c4-captures|c4-timing|commands|commands-captures|commands-timing|commands-b|commands-b-captures|commands-b-timing|commands-b-models] [WITNESS_RUNTIME]' >&2; exit 2; fi
root=$(realpath "$1")
npm=$(realpath "$2")
output=$(realpath -m "$3")
port=$4
mode=${5:-all}
host_args=(); if [[ $mode == c4* ]]; then host_args=(--lives 0); fi
pointer_args=(); if [[ $mode == commands-b* ]]; then pointer_args=(ALLEGIANCE_TRAIN_PROOF=1 ALLEGIANCE_INSTANT_CAMERA=1); fi
desktop_args=(); bots=5; if [[ $mode == radar* || $mode == c3* || $mode == c4* || $mode == commands* ]]; then bots=10; fi; if [[ $mode == c2* ]]; then desktop_args=(--c2); bots=10; fi
mkdir -p "$output/host" "$output/desktop"
# Freeze the witness binaries so later normal builds cannot replace its overlay.
cp -a "${6:-tools/p1124-hud-proof/bin/Debug/net10.0}" "$output/desktop-runtime"
[[ ! -f "$output/host/state.json" ]] || { echo 'Choose a fresh output directory.' >&2; exit 2; }
dotnet=${DOTNET:-$(command -v dotnet)}
"$dotnet" tools/p1051-browser-host/bin/Debug/net10.0/p1051-browser-host.dll \
  "${ALLEGIANCE_ARTWORK_PATH:?Set the artwork root}" "$root" "$output/host" \
  --bots "$bots" "${host_args[@]}" --seconds 1500 --https-port "$port" --lobby-port "$((port+1))" > "$output/host.log" 2>&1 &
host_pid=$!
desktop_pid=''
cleanup() {
  touch "$output/desktop/stop" "$output/host/stop"
  if [[ -n "$desktop_pid" ]]; then wait "$desktop_pid" || true; fi
  wait "$host_pid" || true
}
trap cleanup EXIT INT TERM
for ((attempt=0;attempt<90;attempt++)); do
  [[ -f "$output/host/battle-ready" ]] && break
  kill -0 "$host_pid" || exit 1
  sleep 1
done
test -f "$output/host/battle-ready"
python3 - "$output/host" <<'PY'
import json,sys
from pathlib import Path
host=Path(sys.argv[1])
rows=json.loads(json.loads((host/'inventory.json').read_text())['content'][0]['text'])
# The host reserves the first side-0 bot; reserve one more for the second human.
name=[r['name'] for r in rows if r['side']==0][1]
with (host/'mcp_cmds.jsonl').open('a') as f:
    f.write(json.dumps({'tool':'despawn_bot','args':{'name':name},'result_file':str(host/'reserve-hud.json')})+'\n')
PY
for ((attempt=0;attempt<90;attempt++)); do
  [[ -f "$output/host/reserve-hud.json" ]] && break
  sleep 1
done
test -f "$output/host/reserve-hud.json"
if [[ $mode != c2-timing && $mode != radar-timing && $mode != c3-timing ]]; then
xvfb-run -a -s '-screen 0 3840x2160x24' env "${pointer_args[@]}" SDL_VIDEODRIVER=x11 MONOGAME_GL_PROFILE=OpenGL LIBGL_ALWAYS_SOFTWARE=1 ALLEGIANCE_FRAME_CAP=30 \
  "$dotnet" "$output/desktop-runtime/p1124-hud-proof.dll" \
  "$output/host" "$output/desktop" "${desktop_args[@]}" > "$output/desktop.log" 2>&1 &
desktop_pid=$!
fi
node tools/p1124-hud-proof/sample.cjs "$npm" "$output/host" "$output/review.json" "$output/desktop" "$mode" \
  > "$output/browser.log" 2>&1
