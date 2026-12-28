# TF4: two combat tests that sometimes see no damage

2026-12-24. Only two test files changed. The game is untouched.

## What a player gets

Nothing yet. Two test crashes in a full run were noise, and one of them showed a real fault
only when a map rock happened to sit where the test flies. After this change those two tests
give the same result at every boot, so a red run means more.

## What was wrong (in the tests)

Both tests fly or shoot at a target that does not move and then demand real damage within a
fixed tick budget. The mission adds rocks at every boot: the map file's own rocks plus the
port's file-map top-up, `MissionMapGenerator.PopulateFileMapAsteroids`
(`src/Allegiance.Core/MapGen/MissionMapGenerator.cs:1275`, native
`Allegiance/src/Igc/missionigc.cpp:3978-4007,4048-4051`). That top-up draws its places from
the ambient RNG, because a file map without a configured seed passes `Seed = null`
(`src/Allegiance.Core/MapGen/MapGenParams.cs:31-37`; the seed is chosen in
`src/Allegiance.Server/Server.Lifecycle.cs:1688`). So every boot lays the rocks somewhere
else, and now and then one lands on the ship or its path.

One boot in eight, measured here, put a rock next to the Wingman's spawn point:

    PROBE-UNPINNED boot=1 ticks=20000 fraction=1 minDist=2265      (the ledger's failure)
    PROBE-UNPINNED boot=0 ticks=333   fraction=0.99964446 minDist=751

`minDist=2265` is the Wingman 135 units from where it started, 2265 from the enemy: it never
got clear of the rock, so it never reached fire range and the enemy stayed at fraction 1 for
the whole 20,000-tick budget (`tests/Allegiance.Core.Tests/NpcWingmanAttackLiveTests.cs:245`).
With the map's rocks removed, four boots in a row gave exactly 333 ticks.

The wire test makes the same demand over 600 ticks with a 180-unit corridor between shooter
and target (`tests/Allegiance.Core.Tests/LiveCombatWireTests.cs:131,348`); a rock in that
corridor eats the rounds and gives the ledger's "neither hull-drop nor kill observed".

**Not a game fault.** Native fills the empty sectors of a file map the same way
(`Allegiance/src/Igc/missionigc.cpp:3978-4007`), so the game is left as it is.

## The fix

Both tests now call TF1's existing helper `EmptySpace.ClearRocks`
(`tests/Allegiance.Core.Tests/EmptySpace.cs:12`) right after `Boot`, before anyone joins:
`tests/Allegiance.Core.Tests/NpcWingmanAttackLiveTests.cs:193` and
`tests/Allegiance.Core.Tests/LiveCombatWireTests.cs:320`. Rocks a test places itself come
later and stay. No limit, tick budget, sleep or check was loosened.

A rock placed on purpose at the middle of the Wingman's approach line does **not** reproduce
the failure (the NPC steers around it, 365 ticks) - the blocking rock has to sit on the spawn,
which is why the geometric search over 40 seeds found nothing on the straight line and the
failure still appeared in a plain boot.

## Proof

All runs: `ALLEGIANCE_PLAYER_SETTINGS` pointed at a scratch player.json, at most four test
processes at a time, no busy loops. Host load average 47-61 during the runs. Logs are in
`~/allegiance-evidence/TF4/` (`w20_*.log` before, `a_w20_*.log`, `a_x20_*.log`, `a_tog_*.log`
after, `probe_output.txt` for the probe).

| Run | Before | After |
|---|---|---|
| `NpcWingmanAttackLiveTests.Wingman_engages…` alone, 20× | 20 pass; ticks 333 ×17, 336, 402, 487 (seed-dependent) | **20 pass; 333 ticks in all 20** |
| `LiveCombatWireTests.Moving_target_streams…` alone, 20× | not re-run; ledger 3/3 alone | **20 pass** |
| Both tests together in one process, 5× | - | **5 of 5 pass, both tests, 333 ticks each** |
| Probing boots of the Wingman scenario, 12 boots | 1 of 8 boots failed with the ledger's exact message (fraction=1 after 20000 ticks) | 4 of 4 boots with rocks removed: 333 ticks |

The tick counts before the fix (333/336/402/487) are the boot seed showing through: the same
test, the same binary, different map rocks. After the fix the count is always 333, so the
result no longer depends on which test ran before it.

## What I ruled out, and how

- **Load/CPU contention.** Eight copies of the Wingman test, four at a time: 8 of 8 passed,
  and every copy that booted the same map gave the same tick count. The failure is decided at
  boot, not by a busy machine.
- **A shared static changed by another test.** The sim keeps no mutable statics on this path;
  the only shared thing is `Random.Shared`, which the map seed and rock placement draw from -
  that is the seed dependence above, and it is gone after the fix.
- **Real time mixed with simulated time.** The sim step is `_period * _timeScale`
  (`src/Allegiance.Server/Server.Timescale.cs:312`), nothing wall-clock; identical tick counts
  under load confirm it.
- **The friendly-fire / damage path.** The gate that matters is `Sector.cs:2488-2492`; the
  shooter and the enemy are always on different sides here, and the chosen weapon has
  dispersion 0 (`Weapon.cs:313-320`), so no RNG draw decides a hit.
- **Transport receipt order** (the older "no shooter ship" family): both tests already wait for
  both ship assignments before issuing controls.

## What I did not check

- I did not catch a failing boot of the wire test itself. Its fix rests on the same mechanism
  (rocks at boot) and the identical symptom, not on a reproduced failure. A search of
  `~/allegiance-evidence` for a captured failing run of either test found none: every
  recorded instance in that corpus (P1010, P1025, P1150, P1155 fast tiers) passed, in
  0.58-0.63 s and 0.93-1.00 s. The sweeps that saw the failures ran on another machine.
- The other tests of both classes (`Wingman_with_no_enemy_in_sector_stands_by`, and the two
  other `LiveCombatWireTests`) are unchanged; they use the same boot and could be seeded the
  same way (one line each: possible rock interference, not looked at).
- No full or fast suite, no bot matches, no tools build, no AOT publish (per the brief); only
  `tests/Allegiance.Core.Tests` was built (0 warnings, 0 errors).
- `docs/TEST_FLAKES.md` is untouched; the text for it is below.

## Text for `docs/TEST_FLAKES.md`

Add this row to the current table and this note to the sweep paragraph:

| Test | Failure | Alone | Cause |
|---|---|---|---|
| `NpcWingmanAttackLiveTests.Wingman_engages_nearest_enemy_closes_distance_and_deals_damage` and `LiveCombatWireTests.Moving_target_streams_its_falling_hull_over_the_wire` | no damage at all (fraction=1 after 20,000 ticks / neither hull-drop nor kill) | pass 3/3 | **Fixed:** the map lays rocks from the ambient RNG at each boot (file-map top-up, `MissionMapGenerator.cs:1275`); 1 boot in 8 put one on the Wingman's spawn, so it never reached fire range. Both tests now call `EmptySpace.ClearRocks` after `Boot`. 20/20 alone after, 5/5 together, and the Wingman's tick count is 333 at every boot (was 333/336/402/487). |
