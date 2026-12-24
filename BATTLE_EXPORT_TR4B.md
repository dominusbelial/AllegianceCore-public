# TR4B — a recorded match exported for Blender, part 2: shots, missiles, explosions and the music's events

**Done:** `tools/battle-export` now writes six files from a recording: `battle.json`, `ships.ndjson.gz` (part 1),
`shots.ndjson.gz`, `missiles.ndjson.gz`, `explosions.ndjson.gz` and `events.json`. Every field and unit:
`docs/BATTLE_EXPORT.md`. Writer: `src/Allegiance.ClientCore/Replay/BattleExport.cs`. Tests:
`tests/Allegiance.ClientCore.Tests/TR4ABattleExportTests.cs`, `TR4BBattleExportTests.cs`.

## What changed

- `src/Allegiance.ClientCore/State/ClientWorld.cs:1309` — one optional hook, `ClientWorld.Applied`: every message
  the world has just applied, in arrival order, with the recording's clock on it. Null in the game and in the bots, so
  the receive path pays one null test. It fires at `:3024`.
- `src/Allegiance.ClientCore/Replay/BattleExport.cs` — the part-1 fixes and the four new outputs. The exporter reads
  messages through that hook, so an explosion's claimed ship (`ExplosionEntity.ShipId`,
  `State/ClientWorld.ShockRing.cs:44-57`), a missile's end and a death's `bDeathCredit` are the client's own rules,
  not a second implementation. Rounds are taken from `PROJECTILE_INSTANCE(12)` (also inside `GUNFIRE_BATCH`), one line
  each: a round that lives 10 ms and ends inside one 1/30 s step is still one line. `GzipLines` is the gzip writer
  part 1 had inline, now shared by the four streams (same fixed head, an empty block when a file has no lines).
- `tools/battle-export/Program.cs` — prints the new counts, each file's size, peak memory and the ten loudest seconds.
- `docs/BATTLE_EXPORT.md` — every new field with its unit, the axes correction, and what a recording does not contain.
- `GLOSSARY.md` — the export entry now covers both parts.

### The two part-1 mistakes

- **Handedness.** The frame the export writes is +X right, +Y up, +Z backward, and `right × up = backward` is exactly
  X × Y = Z: **right-handed**. `axes.handedness` said `left-handed`; the word, its comment and the docs are corrected.
  The numbers never changed — the quaternion was always a proper rotation (its columns are right, up, backward, so its
  determinant is +1). New test:
  `The_exported_quaternion_turns_x_y_z_into_a_right_handed_frame` rotates X, Y and Z with an exported sample and
  asserts X × Y = Z, unit length and orthogonality.
  One sentence for the game's own convention: it computes `right = forward × up`
  (`src/Allegiance.Core/Sim/Orientation.cs:135-139`), so the sim's (forward, up, right) ship frame is left-handed,
  while the export's (right, up, backward) triple names the same three directions as a right-handed basis.
- **Rounding.** `WriteOrientation` wrote a rock's, station's, aleph's quaternion at R2, up to about half a degree out
  and not unit length; it and the spin axis are R4 now, as a ship's pose already was (the axis also used to go through
  the R2 vector writer, which broke unit length).

### Version

`version` stays **1**, and the doc says why: the four new files are new names, `battle.json` and `ships.ndjson.gz`
keep every key a version-1 reader uses, and the only in-place changes are one word of text (`left-handed` →
`right-handed`, a mislabel) and a quaternion's precision (R2 → R4). No reader of version 1 breaks.

## Run on the real file

Recording `~/trailer-in/battle.alrec`: 656.7 s, made 2026-12-24, never committed. Exports under
`.scratch/battle-export/` (git-ignored) and were deleted afterwards; logs and the counts:
`~/allegiance-evidence/TR4B/`.

Ten seconds, `--from 500 --to 510` (the busiest window of part 1):

| | |
| --- | --- |
| time | 1.9 s |
| rate, frames | 30 Hz, 301 |
| ships, lives, samples | 185, 190, 54,784 |
| shots | 1,317 (all sector 1051): 1,240 ran out, 77 hit; 0 already flying at `--from` |
| missiles | 2 (both hit) |
| explosions | 16: mine 11, small ship 3, missile 2 |
| events | 692: shot bursts 685, missile hit 2, missile launch 1, ship destroyed 4 |
| sizes | battle.json 216,134 B; ships.ndjson.gz 1,539,201 B; shots 51,718 B; missiles 2,204 B; explosions 487 B; events.json 182,045 B — 2.0 MB |
| memory at its highest | 91.8 MB |

Whole match — no options:

| | |
| --- | --- |
| time | 11.2 s |
| rate, frames | 30 Hz, 19,701 |
| ships, lives, samples | 347, 1,221, 2,398,689 |
| shots | 62,455: 42,842 ran out, 19,613 hit; sectors 1051 35,447, 1052 27,002, 1061 6 |
| missiles | 211: 209 hit, 1 expired, 1 flying |
| explosions | 1,082: mine 708, missile 210, small ship 164 |
| events | 48,366: shot bursts 47,720, ship destroyed 419, missile hit 210, missile launch 210, sector change 6, dock 1 |
| sizes | battle.json 215,961 B; ships.ndjson.gz 62,878,161 B; shots 2,480,919 B; missiles 313,228 B; explosions 20,036 B; events.json 12,701,970 B — 78.6 MB |
| memory at its highest | 338.9 MB |

The ten loudest seconds (sum of the strengths of the events that begin in them, first second of the match):

1. 505 s — 53.67 (417 events) 2. 379 s — 48.46 3. 228 s — 48.21 4. 211 s — 48.09 5. 378 s — 44.76
6. 212 s — 43.78 7. 216 s — 42.09 8. 390 s — 41.83 9. 208 s — 39.01 10. 229 s — 38.88

For the ten-second run: 505 s — 53.67, 504 s — 30.94, 503 s — 1.60, 507 s — 1.30, then 500 s / 502 s / 506 s /
509 s at 1.0 or less. The shots of that window all fall inside 500.8 s – 505.8 s: that is when the recording's player
was in Organia (1051), and the fire there is the loudest thing in the match.

### Ship deaths against lives that ended "destroyed"

- Ship deaths the client knows: **419** `KILL_SHIP(105)` with `bDeathCredit` (a death, not an eject) on **291**
  different ships (94 died twice or more, relaunching between).
- Lives in `ships.ndjson.gz` that ended **"destroyed"**: **47**. 44 of them have a death of that ship inside the life's
  own time; 3 have none (a ship removed with no damage sends `207` then `SHIP_DELETE` with SDR_TERMINATE and no
  `KILL_SHIP`, and the client claims that blast for the ship — `State/ClientWorld.ShockRing.cs:76-85`).
- Why the two numbers differ:
  - `KILL_SHIP` is a **whole-mission** broadcast; the ships file holds a life only while the recording's player can
    draw that ship. Of the 419 deaths, **233** have a sample of that ship within 1.5 s in the ships file and **186**
    have none at all — those deaths are in the music's events but have no pose in the ships.
  - A death is followed by the pilot's eject, which changes the ship's hull to a Lifepod: the recorder ends that life as
    **"hull change"** (265 lives), not "destroyed" — 147 of the 419 deaths have such a life ending within 1.5 s. A ship
    that stops being posed before the frame that would see it dead ends as "left view" (707 lives) for the same reason.
  - So "destroyed" counts deaths that a sample of the ships file landed on while the ship was still drawable and not
    yet a pod; the events count every death the client heard about. The blast file takes the middle ground: 164 blasts
    claimed for a ship, which is one per removal the player saw (a death or an eject).
- The 419 events' ids are ship ids only, so nothing personal is in them.

## Verification

- Builds, one project at a time, with `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`:
  `src/Allegiance.ClientCore`, `tools/battle-export`, `tests/Allegiance.ClientCore.Tests` — 0 warnings, 0 errors each.
- New and touched tests: 8 tests (`TR4A*` 4, `TR4B*` 4) **3 × alone**, 8/8 passed each time (160/156/153 ms).
  `ALLEGIANCE_PLAYER_SETTINGS` pointed at a temporary `player.json` in a fresh directory.
- The real file: the two runs above; every archive opens with a real gzip reader (the tests' `Text()` does that), and the
  same recording exported twice gives the same bytes for all six files (the determinism test does that on a recording
  made in the test).
- `python3 tools/check-glossary-links.py` — OK, 2394 paths.

## Not checked / left open

- No fast suite, no `tools/build-tools.sh`, no AOT publish, no bot match: the brief's limits. Claude runs the gate.
- I did not re-run the whole export twice on the real file to prove byte equality there; determinism is the test's job.
- The hit pairing (`ended: "hit"`) is a heuristic by shooter, flight time and a 250-unit radius; I did not measure how
  often it picks the wrong round. 19,613 of 62,455 rounds end as hits, 42,842 run out.
- A round's `startMs` is the recording's delivery instant, not its server tick: in playback the world's clock is the
  match time, so `ClientWorld.EffectAge` (a live connection's tick estimate) points at another epoch. The muzzle is
  still the server's creation pose; the difference is at most a tick of travel.
- 186 of the 419 deaths have no ships-file pose (out of the player's view) and are in `events.json` with a sector but a
  zero position only when the client knew a status sector — here all 419 had one.
- Found on the way, not fixed (out of scope): the part-1 `ships.ndjson.gz` `gaps`/`endMs` are frame-granular while the
  events are message-granular; a ship that dies inside one step can end a life "destroyed" a frame later (≤33 ms).
- PCore001's projectile types carry no `ModelName` and a black colour, so the client draws its amber tracer for all of
  them (native shows the type's texture untinted); the export writes the colour the client draws and the type's
  `texture`, which is what part 3 needs.
