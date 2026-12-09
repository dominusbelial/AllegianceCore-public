# RS-H52A match oracle

`python3 tools/rs-match-oracle/check.py --write --live --negative-controls --bench`
then the same command without `--write`. The checker owns the shared .NET test
lock. Do not wrap it (or `live.py`) in `flock`.

The C# executable boots the unchanged production Core and Server against the
artwork named by `ALLEGIANCE_ARTWORK_PATH`. Reflection supplies fixture state and
calls the real `Mission.Recompute*`, `EvaluateCountdown`, server goal/inactive
handlers, `DeclareGameOver`, side-only result and start-countdown entrypoints.
It does not implement their logic. `facts.json` freezes measured ordered world
facts and raw scoring constants, re-asserted on every run. A second fresh C#
process uses the same pristine production assemblies and must reproduce every
byte. No production C# seam or substitution is used.

The independent Rust driver calls `rules::matchplay`. Every step compares all
three goal predicates plus countdown/alliance selection, stage, winner/reason
observed at result delivery, finalized f32 score/time/rank ratio/command flags,
side state, last-base presentation, restart decision, exact recipient order,
whole raw-hex frames (including CRC, padding and roster chunks), the target
.NET runtime’s saturating clock and score-counter conversions, and all draw
counts. Predicate probes restore the conquest/territory ranking fields before
the actual handler so observation cannot change the changed-only victory gate.

Fixture edits are inputs, not server events. Their setup traffic is excluded.
Captured frames cover owned IDs 14/35/37/62/63/128/155; H48 payday/starting-tech
traffic and H51's non-victory chats belong to those slices. Start tech,
visibility and initial-payday work is an ordered synchronous hand-off in Rust.
Rotation is outside this lane: result fixtures remove the old mission from the
server's list before declaring, using its existing defensive no-rotation path.
The old mission and peer identities stay intact at every observed send.

`live.py` first builds and runs both existing H51 drivers over the public H36
1,200-tick recording clock, real combat/assist/ejection/NPC death/rescue events,
and a terminal opposing last-base destruction. Their **whole** state/event/draw
traces must match before feeding their post-event facts into the match tape.
Every recorded tick evaluates all match predicates; station recomputation runs
on every tick and ends in a conquest GAME_OVER. H51 side-out facts are asserted
against the live station registry on both arms. An additional H51 double-loss
trace supplies the fresh all-inactive observation. The sequential loss fixture
also proves that a previously declared result cannot be replaced. This is an
event-driven boundary composition, not a claim of an enabled all-simulation
server: H51 itself consumes the H36 clock and scripted events rather than ticking
all surrounding simulation bodies. No production backend or main wiring changes.

Negative controls compile actual mutated owned source in disposable crates:
reverse the first-qualified-side tie selection and omit the Over stage change.
They must report the first differing case, tick, side and field. The predicate
benchmark warms 10,000 batches before timing 200,000 batches of four production
predicates in each Release arm; boot, JIT and serialization are outside the
clock. `matchplay_alloc` separately measures the module's heap calls, including
a 101-player, three-chunk result. H67's directory-feed test consumes the real
ordered output, calls `end_match` then `on_game_over`, and proves a duplicate
declaration never causes a second check.

Goldens and their manifest live in `goldens/`, never only in `.scratch/`. The
manifest pins only this lane's sources/tests/facts and goldens, including the
negative-control and live construction scripts; no shared Cargo/module/ledger
file is pinned. Strict mode never regenerates a golden. `--write` is an explicit
review action. Build products, inputs, first-divergence traces, timings and
runtime receipts are under `.scratch/rs-h52a/`. The lane makes no commits.

Station exclusions carry stable instance identity (the owner’s packed slot/generation), separate from the recyclable wire ID. The C# reuse fixture removes a station, registers a new object with the same ID, and excludes the retired reference; the successor must still count toward conquest.
