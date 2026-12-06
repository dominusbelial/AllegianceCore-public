#!/bin/bash
# RS-H05b — the four V1 rows: record -> drive (two fresh replay processes) -> one negative
# control each, from the fixed configs in this directory. Usage:
#
#   tools/rs-oracle/runner/v1/smoke.sh [--ticks N] [--workdir DIR]
#
# Artwork must be reachable through ALLEGIANCE_ARTWORK_PATH (or the repo-root local.env).
# Tapes are generated here and are never committed.
set -eu
REPO=$(cd "$(dirname "$0")/../../../.." && pwd)
cd "$REPO"
RUN=${RUN:-tools/rs-oracle/runner/bin/Debug/net10.0/rs-oracle-runner.dll}
TICKS=${TICKS:-}
WORK=${WORK:-.scratch/rs-h05b-smoke}

while [ $# -gt 0 ]; do
  case "$1" in
    --ticks) TICKS=$2; shift 2 ;;
    --workdir) WORK=$2; shift 2 ;;
    *) echo "unknown argument: $1" >&2; exit 2 ;;
  esac
done

: "${ALLEGIANCE_ARTWORK_PATH:?set ALLEGIANCE_ARTWORK_PATH to the artwork root}"
mkdir -p "$WORK"

# row:seed:script:ticks
ROWS="tie:74001:tie:1000
warp:74002:warp:1000
budget:74003:budget:1000
rotation:74004:rotation:2000"

now_ms() { date +%s%3N; }

run_record() {
  local row=$1 seed=$2 script=$3 ticks=$4
  local start end
  start=$(now_ms)
  dotnet "$RUN" record --config "tools/rs-oracle/runner/v1/$row.json" --seed "$seed" \
      --script "$script" --tape "$WORK/$row.alj" --ticks "$ticks"
  end=$(now_ms)
  echo "record $row wall=$((end - start))ms"
}

run_drive() {
  local row=$1 seed=$2 label=$3; shift 3
  local start end
  start=$(now_ms)
  dotnet "$RUN" drive --config "tools/rs-oracle/runner/v1/$row.json" --seed "$seed" \
      --tape "$WORK/$row.alj" --workdir "$WORK/$label-$row" --checkpoint-every 50 "$@"
  end=$(now_ms)
  echo "drive $row ($label) wall=$((end - start))ms"
}

for spec in $ROWS; do
  IFS=: read -r row seed script ticks <<< "$spec"
  run_record "$row" "$seed" "$script" "${TICKS:-$ticks}"
done

echo
for spec in $ROWS; do
  IFS=: read -r row seed script ticks <<< "$spec"
  run_drive "$row" "$seed" drive
done

echo
# One negative control per row, at a tick AFTER the row's situation occurred (see V1.md).
run_drive tie 74001 negative --perturb-offer 100:1:30
run_drive warp 74002 negative --perturb-offer 120:1:30
run_drive budget 74003 negative --perturb-offer 400:1:30
run_drive rotation 74004 negative --perturb-offer 500:1:30