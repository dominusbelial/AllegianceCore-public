# TR4A — a recorded match exported for Blender, part 1: ships and places

**Done:** `tools/battle-export` turns a recording into `battle.json` (places) and `ships.ndjson.gz` (ships, one line
per life, a pose at a fixed rate). Format, units and axes: `docs/BATTLE_EXPORT.md`. Writer:
`src/Allegiance.ClientCore/Replay/BattleExport.cs`. Tests: `tests/Allegiance.ClientCore.Tests/TR4ABattleExportTests.cs`.

    battle-export <file.alrec> <out folder> [--from s] [--to s] [--sector id] [--rate 30]

## What changed

- `src/Allegiance.ClientCore/Replay/BattleExport.cs` (new) — plays the file with `MatchReplay.AdvanceTo` into an
  offline `ConnectionSession` (as the rewatch does) and samples every ship at the fixed rate.
- `tools/battle-export/` (new) — the headless command; nothing else.
- `tests/Allegiance.ClientCore.Tests/TR4ABattleExportTests.cs` (new, 3 tests) — same file twice gives the same bytes;
  a ship flying straight has its nose along its velocity after the documented axes; no player's name in the output.
- `docs/BATTLE_EXPORT.md` (new) — every field, its unit, the axes with `file:line`.
- `GLOSSARY.md` — one entry for the export.

**The pose** is `ClientWorld.TryGetRenderPose` (`ClientWorld.cs:1337-1350`): the per-ship dead-reckoner replays the
flight model forward from the last server pose (`Flight/ShipDeadReckoner.cs:237-290`, capped at native's 1.5 s,
`shipIGC.cpp:3113-3115`). That is the pose the client draws — the desktop pose gather ends in the same call
(`Game1.FlightInput.cs:2798-2816`, `:3021`), and the Browser flight view calls it directly
(`Game.Browser/Game1.Flight.cs:745`). The own ship is dead-reckoned the same way, exactly as the rewatch plays it
(`Game1.Rewatch.cs:194`). Hull statistics come from the recording's own core (`Game1.Prediction.cs:380-395`).

**Gaps stay gaps.** A ship is sampled only while it is drawable in its sector (`ShipEntity.CanDrawInSector`,
`ShipEntity.cs:110-113`) and its pose is younger than 1.5 s of match time; the missing time is written into that life's
`gaps`. Nothing is filled in.

**Axes.** The sim attitude's rows are right, up, backward (`Allegiance.Core/Sim/Orientation.cs:39-42`) and, with
forward as the nose, the ship frame is left-handed (`Orientation.cs:16-27`, `right = forward × up` at `:135-139`). The
drawn matrix uses those rows (`Game/Rendering/PoseConverter.cs:25-35`) and the model is flipped 180° about Y so its
nose lies on −Z (`Game/Rendering/NativeShipResolver.cs:35-41`). The export writes the ordinary right-handed quaternion
`[w,x,y,z]` built from that basis: local +X = right, +Y = up, **−Z = nose**. Blender imports it unrotated.

## Run on the real file

Recording: 656.7 s, made 2026-12-24, never committed. Export folder `~/wt-TR4A/.scratch/battle-export/` (git-ignored).

Ten busy seconds — `--from 500 --to 510` (the busiest window below):

| | |
| --- | --- |
| time | 3.0 s |
| rate, frames | 30 Hz, 301 |
| ships, lives | 185, 190 |
| samples | 54,784 |
| sizes | `battle.json` 210,682 B; `ships.ndjson.gz` 1,539,201 B |
| longest gap | 0.00 s |

Whole match — no options:

| | |
| --- | --- |
| time | 15.1 s (a second run took 19.8 s) |
| rate, frames | 30 Hz, 19,701 |
| ships, lives | 347, 1,221 |
| samples | 2,398,689 |
| sizes | `battle.json` 210,513 B; `ships.ndjson.gz` 62,878,161 B |
| longest gap | 1.50 s |
| map data | 13 sectors, 2 sides (Gigacorp, Iron Coalition) |

The longest gap is exactly the 1.5 s freshness window: a ship whose updates stop is a gap from there, not a guess.
`gzip -t` accepts the archive; the gzip head is written by hand so two runs of the same recording give the same bytes.

Ten most used models (lives): utl22 328, wc_icint 272, fig05 240, fig13 162, acs01 76, fig12 67, wc_icsf 50, utl11 9,
wc_icfig 5, acs63 3.

The three busiest moments — most ships within 3,000 units of one ship, at whole seconds (sector, second, count):

1. sector 1051 "Organia", 505 s — 155 ships close to one ship (184 in the sector)
2. sector 1051, 500 s — 155
3. sector 1051, 512 s — 154

Those are camera shots: the middle of the 200-a-side fight, in Organia, around eight minutes in.

## Verification

- `dotnet build` of `Allegiance.ClientCore`, `tools/battle-export` and the client test project: 0 warnings, 0 errors
  (built one project at a time, `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`).
- The three new tests: 3 × alone, all pass each time (3/3, 181/116/153 ms). `ALLEGIANCE_PLAYER_SETTINGS` pointed at a
  temporary `player.json`.
- The real file: the runs above, plus `--sector 1051` (a check that the filter keeps one sector and every sample in it)
  and an independent `gzip -t`.

## Not checked / left open

- No fast suite, no `tools/build-tools.sh`, no AOT publish, no bot match (the brief's limits).
- I did not re-run the whole export twice on the real file to prove byte equality there; byte determinism is the test's
  job, on a recording made in the test.
- The recording's own header carries the map as "Unknown map" (the recorder's placeholder, `MatchRecorder.cs:279`), so
  `battle.json` repeats it; the sector names are real.
- `scale` is the hull's `Length` (the length the client scales the mesh to), not the per-mesh multiplier
  `mesh.ScaleForLength(Length)`: that needs the model file, which is part 3's import.
- Part 2 has room: a reader of `version: 1` ignores unknown keys (sector-level `shots`/`missiles`/`explosions`, extra
  trailing numbers in a sample array). Nothing about the format has to change for it.
