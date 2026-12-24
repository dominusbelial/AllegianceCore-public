#!/usr/bin/env bash
# P1191: build the crystal pack, the folder a player installs, from a core and a folder of models.
#
#   tools/build-crystal-pack.sh <core.igc> <models folder> [out folder]     (default .scratch/crystal-pack/crystal)
#
# Takes every .mdl and .cvh file directly in the models folder, writes pack.json (name, size and SHA-256 of each file)
# and reads the result back with the game's own loader. The core comes from tools/build-crystal-core.sh.
# To install: copy the out folder to packs/crystal beside player.json and restart the game.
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
if (( $# < 2 || $# > 3 )); then sed -n '2,11p' "$0" >&2; exit 2; fi
DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
# Relative folders are relative to where the script was called from.
abs() { case "$1" in /*) echo "$1";; *) echo "$START/$1";; esac; }
if [[ -n ${3:-} ]]; then out="$(abs "$3")"; else out="$PWD/.scratch/crystal-pack/crystal"; mkdir -p "$(dirname "$out")"; fi

"$DOTNET" build tools/core2txt/core2txt.csproj -v:quiet -nologo
"$DOTNET" tools/core2txt/bin/Debug/net10.0/core2txt.dll Pack "$(abs "$1")" "$(abs "$2")" "$ALLEGIANCE_ARTWORK_PATH" "$out"
