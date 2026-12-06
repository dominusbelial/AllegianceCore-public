# RS-H24 — fixed-time owner and arena

Implemented the empty-mission Rust owner, arenas and independent C# proof.
Base: `a1100f479`; frozen C# oracle: `85ec8623c1cb4c50a5293a970bb340ddee1530ec`.
Actual production-source hashes are pinned in the fixture manifest. Codex lane;
changes remain in the working tree. No commits, pushes or stashes.

Started **2026-12-06T14:30:23Z**; final receipt **2026-12-06T15:34:10Z**.
All clocks are UTC, taken from `date`; workstreams were interleaved. Starts mark
recorded workstream checkpoints; ends mark final validation/review completion.

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Arena, ordered membership, cookies and wire IDs | done | 2026-12-06T14:30:23Z | 2026-12-06T15:27:13Z | `world.rs`, `world/arena.rs`, `world/ids.rs`; C# full-space exhaustion/reuse fixtures |
| 2. Tick owner, boot, rotation and shutdown | done | 2026-12-06T14:32:42Z | 2026-12-06T15:27:13Z | `tick.rs`; synchronous termination, snapshot sweep, phase/epoch barriers and in-work shutdown |
| 3. Independent C# oracle | done | 2026-12-06T14:37:17Z | 2026-12-06T15:25:11Z | Existing `rs-igc-oracle`, extended by `H24.cs`; production host methods, no production seam |
| 4. Equality and negative controls | done | 2026-12-06T14:42:45Z | 2026-12-06T15:27:13Z | Nine byte-equal scripts; eight new tests pass 3× alone; named order/reuse controls |
| 5. Performance and allocations | done | 2026-12-06T14:56:13Z | 2026-12-06T15:27:59Z | Seven Release samples for 1/16 missions; zero Rust allocation requests in 100,000 measured steps |
| 6. Ledger, glossary and parity | done | 2026-12-06T14:48:52Z | 2026-12-06T15:34:10Z | Nine `PENDING`/RS-H24 ledger rows; glossary; 12 validated test-only parity rows |
| Verification | done | 2026-12-06T14:49:36Z | 2026-12-06T15:34:10Z | Rust/oracle/build gates pass; Fast remains red on four ledgered failures and 11 timing overruns |

## Arena and identity

`Arena<T>` keeps entities inline in contiguous slots with `(slot, generation)`
handles. Destruction invalidates a handle immediately; publication leases delay
physical reuse until a safe owner barrier. A saturated generation permanently
retires its slot. Registration ordinals and ordered membership are separate from
physical slots. Append, duplicate registration, first-identity deletion and
first-ID lookup follow C# `Mission.Registry.cs` and native `Igc/igc.h:5130-5197`.

`WorldHandle` includes kind, mission cookie and world incarnation. Empty-world
rotation keeps the cookie and list position while rejecting predecessor handles.
A fresh assembly still consumes the server cookie counter before retaining the
old game's cookie, matching `Server.Lobby.cs:762-770` and native
`FedSrv/fsmission.cpp:3490-3527`. Unsigned counter wrap is preserved.

C# starts object/ship/station/buoy counters at 71000/8096/9187/0, before boot
population consumes IDs. Short width is native `Igc/igc.h:477-480`; counter starts
and collision hardening are C# policy. Object liveness uses sector models; ship
liveness also includes connected/pending player reservations across missions.
Counts preserve duplicate holders. Allocation alone does not reserve an ID.
**After visiting all 65,536 occupied IDs, both C# allocators return the last
visited value.** The Rust port preserves that result, unchecked int/short wrap,
and reuse after a holder leaves. The oracle measures this by filling the real
C# containers and calling unchanged allocators, then removing a holder.

## Owner, phases and lifetime

The serial owner consumes H23 populated authored/generated boots and advances a
double clock by exactly `period * time_scale`. C# expression and accumulation
order are retained. Side callbacks/rules precede model/resolution phases;
started/active sector callbacks fire on the first and every tenth eligible pass.
Starting and inactive passes do not shift that phase. Backwards/equal clocks and
the evenly divided `1 + floor(delta / 0.25)` chunks follow
`Igc/missionigc.cpp:3127-3185`; sector callback authority is
`Igc/clusterIGC.cpp:347-357`. No movement, collision or economy content is ported.

Mission updates use a snapshot. A rules callback can rotate a world while the
predecessor finishes its current sweep. The synchronous termination notification
runs while its old membership still resolves (`missionigc.cpp:3082`,
`Server.Lobby.cs:688-690`). Retirement happens after encode, with publication
leases delaying storage reuse. Disposal clears ownership, rejects stale handles
and is idempotent (`missionigc.cpp:3073-3125`). A shutdown inside model update or
at the work-completion callback leaves the C# outer pass bookkeeping intact.

The host stage order follows `Server.Broadcast.cs`, including incrementing the
tick count before the broadcast suffix. The control callback lane freezes each
256-entry selected batch, preserves FIFO carry-over, gives reentrant drains
independent scratch, and isolates handler errors/panics. This ports the single
control-lane behavior of `ServerHost.cs:2477-2622`; H26 owns the full peer
scheduler, byte charging, fairness and predecode.

**Half-tick interpretation:** the audited C# sources have no half-step simulation
flag or second half-step update. `Tick()` splits into `TickWork()` and
`TickCadence(cost)` (`Server.Lifecycle.cs:1781-1823`). The transcript records work
and cadence marks. Rust returns the requested cadence sleep outside the owner
lock; overruns never skip or accumulate simulation steps. Pause drains control
work without advancing simulation.

Rotation here is explicitly **empty-world rotation**. The API refuses a rotation
while a connected player remains registered. Connected-player migration, reseat
bursts, loadouts and wallets remain H26+ command/transport work. No runnable
backend, listener, journal integration or deployment switch is enabled.

## Independent proof

The existing IGC oracle was extended because H21/H23 already provide independent
public synthetic core/map inputs and boot context. `H24.cs` invokes production
`AssembleGameMission`, `AllocateShipId`, `TickWork`, `TickCadence`,
`RotateMissionAfterGameOver`, `Shutdown`, `Mission.NextObjectId` and
`ServerHost.Drain`, using existing public/reflection surfaces. No C# production
source or new seam was added. No socket is hosted. A separate control host tests
drain reentry without fabricating network admission.

Existing `ITickPhaseObserver` and site methods expose actual side, model,
resolution, cluster and termination callbacks. Profiler buckets expose stage
completion order. Shutdown's reported order is the source-defined live list then
retired FIFO; the actual production shutdown is invoked and every retained world
is verified disposed afterward. This order projection is distinct from a new
instrumentation seam inside `Dispose`.

The `rs-tick-owner/1` canonical dump uses the existing ordinal-key, two-space,
LF-terminated writer and raw IEEE clock bits. Each step records cookies and
incarnations, ordered memberships, counters/allocated IDs, stage/callback traces,
work/cadence marks and retirement order. A manifest hashes production sources,
synthetic inputs, scripts and independent goldens. All nine scripts exercise both
map sources and cover join/leave/reuse, duplicate registrations, full-width uint
peer IDs, int/short/uint wrap, full-space exhaustion, callback carry-over/reentry,
phase failure, pause, rotation during rules, shutdown during model update, work
completion and pending retirement. Eight Rust tests also cover epoch pinning,
generation saturation, stale incarnation handles and panic containment.

The two named negative controls locate:

- `owner.Steps[4].Worlds[0].Ships[0]`: swapped membership order.
- `owner.Steps[11].Allocations[0].Id`: wrong reused ID.

Reproduction and benchmark commands are in
[the oracle README](../../tools/rs-igc-oracle/README.md).
`check_h24.py` takes the shared .NET test lock itself. The final run used
`--no-build` without `--write` and passed strict regeneration drift plus full
C#/Rust byte equality. Release lifecycle bytes also match.

## Performance observations

Seven fresh-process Release samples, 1,000 warmups, then 100,000 measured steps.
Rust uses the pinned Cargo release profile and whole-owner black-box barriers;
C# uses Release with tiered compilation disabled. Boot, JSON, reflection and
profiling are outside the measured regions. The unchanged Linux/glibc preload
meter brackets only Rust measured steps; C# reports thread-local managed bytes.

| Missions | Rust owner median ns/step | C# TickSim median ns/step | Rust allocation requests / requested bytes (100k steps) | C# managed B/step, median |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 54.86 | 3858.11 | 0 / 0 | 23,536.56 |
| 16 | 180.72 | 18802.82 | 0 / 0 | 49,728.64 |

These are differently scoped empty-host overhead observations: Rust's owner has
phase hooks and ownership bookkeeping; C# additionally executes its existing empty
rule/broadcast host methods. They are not a full-server speedup or qualification
claim. Toolchains, host, raw samples, source/binary hashes and exact allocation
method are in [the performance receipt](RS_H24_TICK_OWNER_PERFORMANCE.json).

## Verification

| Check | Result |
| --- | --- |
| `cargo fmt --check` | pass |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | pass |
| New `tick_owner` tests, 3× alone | 8/8 each run |
| `cargo test --workspace --locked`, 3× on final code | 82 passed / 0 failed / 1 existing ignored doctest each run |
| `cargo deny --locked check` | unavailable: cargo-deny is not installed |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 170 tool projects built; final H24 Debug/Release rebuilds also clean |
| WORKTREE classifier unit tests, 3× | 3/3 each run; no commit/index mutation |
| H06 bundle check, with private corpus | 19 hashed payloads and 908 source vectors clean |
| H18–H23 IGC/catalog/boot checks, with private corpus | pass, including 1,144 public populated boots and 794 topology streams |
| H20 CVH checks, with private corpus | 627 input/decode digests; 447 hull/143 station geometry entries match |
| RS-H08 schema check | corpus clean: 3 messages, 14 decode rows, 11 packet rows |
| H24 strict oracle check | 9 regenerated scripts, all canonical bytes match |
| Glossary, parity and diff whitespace | pass; 12 parity rows are test-only and earn no production credit |

Cargo used `.scratch/cargo-home` and Rust 1.95.0; `forbid(unsafe_code)` remains.
.NET builds used `NuGetAudit=false`, a writable task-local package cache and the
existing cache as read-only fallback. The initial default-cache build could not
write a missing package; the first tool build also hit the read-only audit HTTP
cache. Writable package/HTTP caches plus the allowed audit setting resolved both;
the final builds passed.

The single Fast run is **red**: 17,696 project executions, 17,685 passed,
7 skipped, four already-ledgered assertion failures and 11 passing executions
above the calibrated 12.547 s limit. Infrastructure checks passed. The failures
were the known P1091 1920/default software-GL hashes in Classic/Modern, plus
`NpcWingmanLeadLiveTests.Wingman_fire_gate_leads_a_laterally_moving_enemy` and
`LivePositionRequestTests.Empty_side_request_auto_accepts`. Both Core failures
passed **3/3** fresh method-only isolation runs under the shared lock. All timing
families have prior ledger entries. The exact observations are appended to
[TEST_FLAKES.md](../TEST_FLAKES.md); no checks, filters or limits were relaxed.

[The validation receipt](RS_H24_TICK_OWNER_VALIDATION.json) retains per-run UTC
clocks, outcomes, Fast timing cases and isolation results in compact public form.
Raw logs remain in ignored `.scratch/rs-h24/`.

## Ledger and public hygiene

[The glossary](../../GLOSSARY.md), [parity CSV](../parity/rs-h24-tick-owner.csv)
and [change ledger](../plans/rust-server/ledger/changes.csv) are updated. Nine
rows have owner `RS-H24`, commit **`PENDING`**, and pending Claude review.
The classifier now supports the required uncommitted audit without writing the
Git index or making a temporary commit:

```sh
python3 tools/rs-oracle/classify_changes.py --from a1100f47 --to WORKTREE --audit-clean
```

Protected production C#, clients, wire-lane files and replay/journal/determinism
paths are untouched. Cargo.toml only gains the H24 test block. Fixtures use existing
public synthetic data; no private decoded rows, media, secrets, personal emails,
private IPs or absolute home paths are added. Public evidence is below 2 MB.
The pre-existing untracked brief is unchanged. Git HEAD remains `a1100f479` and
there are no staged changes, commits, pushes or stashes.
