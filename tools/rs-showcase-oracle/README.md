# RS-H58 showcase/skirmish policy oracle

Run `python3 tools/rs-showcase-oracle/check.py --write --live --negative-controls`,
then repeat without `--write`. The checker owns the .NET test lock; do not wrap
it in `flock`. Artwork is read through the existing `ALLEGIANCE_ARTWORK_PATH`.
No production assembly, foreign rule, foreign oracle or client is changed.

`Program.cs` boots the unchanged production server, installs public synthetic
stations/plans and injects its clock/epoch. Calls reach the real finale,
periodic countdown, last-base, briefing, pause and LAN-end handlers. All emitted
frames are captured in send order with their recipient and whole raw hex,
including framing CRC. The ordinary game-over path is called; its production
send hook stops at publication so H52B can consume the result independently.
No policy or packet encoder is implemented in the C# driver. Income is measured
by ticking a separate production `Mission.Update` world, using the existing
`StrategyPayday` observation hook, synthetic station income and disabled treasure
regeneration. Every row remeasures the public income layout; it is not an
all-simulation claim. Both random streams remain draw-free in these policy
fixtures; the map-type tests separately count exact native type-selection draws.

Rust calls `rules::showcase` and `rules::matchplay`. It independently computes
briefing metadata, completion order, epoch, acceleration and loop flag. The
retained embedded C# host compresses that Rust-computed view through the
production `ResearchBriefing` codec. This is the existing H16 opaque-Brotli /
H53 embedded-host codec boundary: compression itself is shared, not an
independent Rust compressor. Expected timeline frames never become Rust inputs.
The codec sees only Rust's calculated view; metadata equality and packet order
are checked separately. No dependency or unsafe production code is added.

`AuxOracle.cs` directly calls the production config resolver, `SkirmishOptions`
preset assembler, research-map preparer, asteroid-type selector and debug arena
preparation/spawner. The independent Rust arm calls the corresponding H58
functions against the same public inputs/core. Positions, hit points and ore
are compared as raw bits, with ordered records and counted selection draws.

`live.py` feeds every accelerated policy observation (including paused ones)
into the existing H52A C#/Rust drivers' ranking/publication path. It requires
whole traces equal and verifies stage/winner against the freshly recorded H58
run at every step. The observed end time, winner and reason then drive the
existing H52B C#/Rust world-assembly/migration/restart path, comparing its full
receipt, next world digest, ordered roster and rotation-plane packet messages.
The full compared rotation output is retained in the live golden. This is
boundary composition: flight physics, combat, NPC/commander decisions and
socket delivery are not simulated here. No production `main` is enabled.

Negative controls compile actual mutated H58 source in disposable crates:
`finale-epoch-one-tick-late` shifts the arming origin by one recorded 0.5 s tick;
`deadline-ignores-pause` advances the clock on paused wall ticks. Each must
report the first scenario, step and field that differs.

Goldens, boot facts, the live rotation initial state and the owned-source
manifest live under `goldens/`. Strict mode does not regenerate them and never
uses scratch copies as its baseline. `--write` explicitly refreshes them.
No shared Cargo/module/ledger/glossary file or foreign source is pinned.
Artifacts and clocked run receipts stay in `.scratch/rs-h58/`. All new public
files remain uncommitted as requested by the lane brief.
