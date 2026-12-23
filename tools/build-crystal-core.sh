#!/usr/bin/env bash
# P1157: build PCrys001.igc from your own PCore001.igc and expansions/crystal/.
#
#   tools/build-crystal-core.sh [outDir]                    just the core (default .scratch/crystal)
#   tools/build-crystal-core.sh --overlay [dir] [--art D]   an artwork folder to play it with
#                                                           (default .scratch/crystal-art)
#
# The overlay links to the stock artwork and adds the core. A model of ours without a file in D
# gets a copy of a stock model, announced as PLACEHOLDER ART. Then:
#   ALLEGIANCE_ARTWORK_PATH=<overlay>  +  --staticcore PCrys001.igc
# The result contains original game data: never commit it.
set -euo pipefail
START="$PWD"
cd "$(dirname "$0")/.."
if [[ -f local.env ]]; then
  set -a
  # shellcheck disable=SC1091
  source ./local.env
  set +a
fi
: "${ALLEGIANCE_ARTWORK_PATH:?set it to your Allegiance artwork folder (see local.env.example)}"
DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
# Relative folders are relative to where the script was called from.
abs() { case "$1" in /*) echo "$1";; *) echo "$START/$1";; esac; }

mode=()
if [[ ${1:-} == --overlay ]]; then
  mode=(--overlay); shift
  out="$PWD/.scratch/crystal-art"
else
  out="$PWD/.scratch/crystal"
fi
if [[ -n ${1:-} && ${1:-} != --* ]]; then out="$(abs "$1")"; shift; fi
if [[ ${1:-} == --art && ${#mode[@]} == 1 && -n ${2:-} ]]; then mode+=(--art "$(abs "$2")"); shift 2; fi
if (( $# )); then sed -n '2,14p' "$0" >&2; exit 2; fi

"$DOTNET" build tools/core2txt/core2txt.csproj -v:quiet -nologo
"$DOTNET" tools/core2txt/bin/Debug/net10.0/core2txt.dll Expand expansions/crystal \
  "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc" "$out" "${mode[@]}"
