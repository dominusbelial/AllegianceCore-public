# RS-H41 — Weapons, projectiles and damage

Started **2026-12-08T02:46:08Z**; ended **2026-12-08T04:32:10Z** (UTC, actual `date -u` clocks).
Codex lane, base `e133d04e`. All seven brief items are implemented and exercised.
**The repository Fast gate is red**; its exact failures and missing coverage are
reported below. Changes remain unstaged in the working tree. No commits, pushes
or stash; no production backend enabled.

## Brief items

| Item | Status | Evidence | Start UTC | End UTC |
|---|---|---|---|---|
| 1. Fire and damage | done | H40-backed fire cycle, reusable rounds, H37/H38 hits, shield/hull/blast/environment, tracking and ordered credit; new tests 3× and workspace 3×. [Rust receipt](RS_H41_assets/rust-qualified.json). | 2026-12-08T02:46:19Z | 2026-12-08T04:21:39Z |
| 2. Differential | done | 22 suites, exact ordered events and raw state bits, pristine Core controls; all 82 private weapon classes fire and hit. [Write](RS_H41_assets/proof-write.json) and [strict](RS_H41_assets/proof.json). | 2026-12-08T02:46:19Z | 2026-12-08T04:16:27Z |
| 3. Live-sourced run | done | All 1,200 ticks; 64,517 rows, 1,071 shots, 2,142 dispersion draws, 270 impacts; H35–H41 chain. [Strict receipt](RS_H41_assets/proof.json). | 2026-12-08T04:15:52Z | 2026-12-08T04:15:53Z |
| 4. Negative controls | done | Compiled extra RNG draw and hull-before-shield mutants caught at named tick/event/field. [Strict receipt](RS_H41_assets/proof.json). | 2026-12-08T04:16:20Z | 2026-12-08T04:16:27Z |
| 5. Performance note | done | Five fresh paired processes/cell, full final-state hash equality; zero warmed Rust allocations. [Performance receipt](RS_H41_assets/performance.json). | 2026-12-08T04:14:32Z | 2026-12-08T04:16:35Z |
| 6. C# goldens | done | Both P928 Live cases and four kinematics cases passed 3× alone, no skips. [Commands](RS_H41_assets/managed.json), [per-case TRX receipts](RS_H41_assets/test-details.json). | 2026-12-08T03:02:11Z | 2026-12-08T03:03:54Z |
| 7. Ledger and glossary | done | Nine additive PENDING/RS-H41 rows, 11 fields each; 31 LF parity rows; glossary links, scope and public hygiene checks. [Classifier](RS_H41_assets/classifier.json), [hygiene](RS_H41_assets/hygiene.json). | 2026-12-08T04:32:09Z | 2026-12-08T04:32:10Z |
| Full repository qualification | not done | Solution/tools, Rust and all existing oracles pass. One full Fast invocation failed; cargo-deny unavailable. | 2026-12-08T02:47:15Z | 2026-12-08T04:32:10Z |

## Implementation and ownership

The new [fire module](../../src/Allegiance.Server.Rust/src/sim/fire.rs) comprises:

- `weapon.rs`: strict cooldown/readiness and resource catch-up, fixed/turret
  order, local muzzle/gunner aim, intercept/lifespan, seeded dispersion and
  original shot callback/resource/reload order. It operates on H40's actual
  `EquipmentShip`, mounted parts, `WeaponState` and resource pools.
- `projectile.rs`: reusable stable-order arena, birth/flight/expiry, H37/H38
  detection, inclusive-queue dispatch seam, live membership/pose checks,
  direct damage → victim event → projectile termination → splash/spark →
  target retirement, and one-snapshot FIFO chained blasts.
- `damage.rs`, `tracking.rs`, `recipients.rs`: shared shield fraction, matrix and
  experience order, repair and clipped/doubled credit, eight raw damage slots,
  .NET equal-key sort behavior, top-dealer/assist/partial-share rules, side and
  experience credit, synchronous revival, station/asteroid recipients, crowding
  and universe-boundary damage.

Use `WeaponScratch::update` **in place of** H40's placeholder weapon leg at H36's
weapons stage; invoking both consumes resources twice. The complete original
cycle lives here because H40 deliberately discards shot points and its interface
is frozen. Owners resolve current muzzle/side/armor/shield metadata and refresh
live dealer status through callbacks. The shield fraction is the same H40-owned
pool passed by mutable reference. Blasts re-read launcher experience for each
recipient, so a preceding kill changes subsequent hits; mines likewise re-read
current position after synchronous callbacks. Capacity growth is never an
internal gameplay cap; the original 500-target/500-mine blast policy is explicit.

Only the owned fire files, own Cargo test/example blocks and one `pub mod fire;`
line were added to Rust registries. **No dependency/lockfile changes**, protected
H35–H40 or other-lane edits, production C#/client changes, production C# seam,
service, store, port or runtime setting. `#![forbid(unsafe_code)]` remains.
The isolated allocation test alone uses unsafe allocator forwarding.
H42 owns missile/probe/mine bodies; H43 owns docking/rescue/ejection; host network,
loot/economy and a production server remain outside this slice.

[The parity matrix](../parity/rs-h41-fire.csv) has **31** rules with native
`file:line`, explicit native versus C#-port policy and test-only reachability.
Anchors include `Igc/weaponIGC.cpp:142-348`, `Igc/projectileIGC.cpp:120-230`,
`Igc/shipIGC.cpp:1211-1334`, `Igc/shieldIGC.cpp:140-195`,
`Igc/common.cpp:2570-2665`, `Igc/clusterIGC.cpp:368-458`, and
`FedSrv/FedSrv.CPP:11637-11915`. C# policies include born-at-now shots, the
unconditional positive same-side projectile gate, scalar expression grouping,
.NET sort ties and server partial-share eligibility. These earn no headline
production gameplay parity credit.

## Differential proof

The C# driver calls original `Weapon.Update`, `Model.Update`, `ReceiveDamage`,
`ResolveExplosion` and Sector's real collision resolver. Ignored scratch Core
adds observation-only receive-return, blast-entry and impact callbacks. A second
executable links **pristine production Core** and must match all public callbacks
and complete state after filtering only those additional observations.
No production file is edited. Server assist/share loops and the credit gate are
extracted verbatim from `Server.Combat.cs` and compiled with peer/score observation
stubs. This validates original loops with explicit host plumbing; it is not a
booted dedicated-server proof. Victim score classification is a stub; persistence,
network/loot and host ejection mechanics are deferred to their owners.

Both `check.py --write --negative-controls --core …` and strict `check.py
--negative-controls --core …` ran successfully with unchanged final binaries.
Actual output: `fire oracle: exact raw bits and ordered events; pristine Core
controls equal`. The owned-only manifest pins no shared registry, ledger,
glossary, Cargo file or other lane's source. C# digests are observations.

The **22** suites cover moving shooter/target, point-blank, maximum range,
shield-only/hull-only/matrix leakage, overkill, blast across multiple bodies,
simultaneous kills and experience changes within one blast, repairs/overrepair,
assists and allied/NPC/departed dealers, 21-dealer equal-key ordering, retirement,
callback revival/removal, environment/crowding, turret/muzzle/side modifiers,
burnout, reload, lifepod suppression and station/asteroid rules.
State includes equipment resources/mounting, cooldowns/flags, cargo, orientation,
clock generations, every bucket total and all eight slots, projectile geometry
and lifetime; RNG draws include their raw f64 bits and per-tick count. No tolerance,
quantization, reassociation or NaN normalization is used.

Private corpus: SHA-256 `f73aa7bbce7414140f6691366f8829ea58829727660a8a86c114b29a83a55de8`;
**82 weapon records / 82 classes actually firing and hitting**, 274
shots and 274 impacts. Transcript SHA-256
`d1b65e1fb1b9a190be2951d95faf13cc1208b70d203e98ba75cb240c0cb2b8cb`. Only counts/hashes are public;
decoded records and private traces remain ignored scratch.

The live suite reuses every clock/control update of H36's
`tools/rs-oracle/runner/v1/combat.json` tape (source seed **74004**, 1,200 ticks,
2,685 control frames; tape SHA-256
`90b5b019667b780faab072865e5c4f4149e700a4b4249974feedbfc875a96d13`).
Its synthetic weapon-bearing world has its own seed **410041**. Rust runs actual
H35 motion, H36 stages, H40 equipment legs, H39 legacy contacts through synchronous
H41 damage, and H37/H38 projectile hits. C# uses corresponding original model
entrypoints. It produces **64,517 rows / 1,071 shots / 2,142 dispersion
draws / 270 projectile impacts / 14 body contacts / 28 body damage requests**,
with matching event order and state at every tick. Trace SHA-256
`8003ba3b18d63065f07333ed1b8451f652fa708d3d36070929c14ca8a4169933`. This is a **live-sourced controlled synthetic world**, not
an authoritative replay of the private original world or a production-server run.

Both negative controls compile actual altered Rust source in disposable crates;
no working source or expected golden is changed:

| Mutant | First difference | Expected | Actual |
|---|---|---|---|
| Extra dispersion draw | tick 0, event `shot`, field `kind` | `shot` | `draw` |
| Hull before shield | tick 1, event `damaged`, field `leakage` | `00000000` | `41900000` |

Compiled source/binary hashes and real start/end clocks are in the strict receipt.

## Allocation and performance note

`fire_alloc` passed **3× alone**. Each run performs **20 warm + 100 measured iterations × 400 real
H37/H38 projectile hits**, arena slot reuse, shield/hull damage, actual H40 weapon
state/dispersion, and 400-dealer tracking; **zero warmed allocation calls/frees**.
Its actual allocation sensitivity control must fire. Reusable storage may grow
when the population establishes a new peak.

The report-only benchmark uses real fire cycle → projectile arena → H37/H38
collision → shield/hull/track → retirement, two rounds per shooter, after 100 warm
steps. Five fresh process pairs/cell alternate arm order. C# is pristine Core with
a cached typed original resolver delegate and no-op site, without trace hooks.
Movement, blast, formatting, boot and network projection are excluded. Resources
and target fractions reset between steps. This is a local **200-shooter +
200-target / 400-projectile** workload, not a full 200v200 server/rig/VPS result.

| Load | Rust range (median) / step | C# range (median) / step | Median C#/Rust | Rust warmed allocation | C# allocation / step |
|---|---|---|---|---|---|
| 1 shooters + 1 targets / 2 rounds | 0.530–0.622 µs (0.551) | 2.175–2.235 µs (2.222) | 4.04× | 0 calls / 0 bytes | 2,136.0 bytes |
| 200 shooters + 200 targets / 400 rounds | 120.726–130.115 µs (124.073) | 1789.068–1856.136 µs (1842.830) | 14.85× | 0 calls / 0 bytes | 463,883.2 bytes |

Every paired final state hash matches, including cooldown/flags and all damage
slots; the large-cell hash is
`0e7014ee468e6be2f6d61526e03b499a4665d4fefb53bc97f91b0aab39084902`.
External Linux/glibc allocation meter reports zero calls/bytes for every Rust
sample; positive control reports **one call / 4,096 bytes**. Toolchains and final
binary hashes are recorded in [performance.json](RS_H41_assets/performance.json).
These measurements are report only; no performance gate or client change.

## Verification output

| Gate | Actual result | Receipt |
|---|---|---|
| `cargo fmt --check` | passed | [rust-qualified.json](RS_H41_assets/rust-qualified.json) |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | passed, no warnings | same |
| New Rust tests 3× alone | each run: `7 passed; 0 failed` + allocation test `1 passed; 0 failed` | same |
| `cargo test --workspace --locked` 3×, `TMPDIR=/tmp` | each run **335 passed / 0 failed / 2 pre-existing ignores** | same |
| `cargo deny --locked check` | unavailable: `error: no such command: deny`; allowed by brief | same |
| `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` | **0 warnings / 0 errors** | [managed.json](RS_H41_assets/managed.json) |
| `tools/build-tools.sh` | **all 187 tool projects built**, zero warnings/errors | [tools-final.json](RS_H41_assets/tools-final.json) |
| Both Live `P928AllocationTests` cases 3× alone | **2/2 × 3**, zero skips | [test-details.json](RS_H41_assets/test-details.json) |
| `ShipKinematicsGoldenTests` 3× alone | **4/4 × 3**, zero skips | same |
| All existing oracle commands | **45/45 passed** in final sweep; write once then strict where supported, all requested lives included | [oracles-final.json](RS_H41_assets/oracles-final.json) |
| New oracle write / strict + private + mutants | passed | [write](RS_H41_assets/proof-write.json), [strict](RS_H41_assets/proof.json) |
| One full Fast invocation | **failed**, details below | [fast-final.json](RS_H41_assets/fast-final.json) |
| Glossary / registered parity matrices / H41 parity / scope / public hygiene | passed | [hygiene.json](RS_H41_assets/hygiene.json) |

Managed runs and direct builds wait on `/tmp/allegiance-test-tiers.lock`.
Oracle scripts own their locks and were **never wrapped in flock**. The solution
uses the explicitly allowed `-p:NuGetAudit=false`. Initial sweeps encountered
incomplete owned files and a read-only Cargo cache; final sweeps use writable
`CARGO_HOME=/tmp/rs-h41-cargo`. The full tools retry initially encountered the
read-only NuGet shader-package cache; a writable scratch NuGet cache with existing
packages as fallback fixed it, then the entire 187-project tools sweep passed.
Those failed attempts are not counted as qualification. No stale C# source pin
was refreshed. The unchanged UDP schedule checker regenerates a nondeterministic loopback
timing receipt. Its observed hash is preserved in
[existing-oracle-generated.json](RS_H41_assets/existing-oracle-generated.json);
the base timing receipt was restored afterward. Protected source and canonical
fixtures are unchanged.

Existing oracle receipts (clock spans include lock waits):

| Checker | Result | Start UTC | End UTC |
|---|---|---|---|
| `rs-igc-oracle-check` | strict/live: 1/1 passed | 2026-12-08T03:05:13Z | 2026-12-08T03:08:03Z |
| `rs-igc-oracle-check_h24` | write + strict: 2/2 passed | 2026-12-08T03:08:03Z | 2026-12-08T03:13:59Z |
| `rs-cvh-oracle-check` | strict/live: 1/1 passed | 2026-12-08T03:13:59Z | 2026-12-08T03:29:19Z |
| `rs-oracle-bundles-check` | write + strict: 2/2 passed | 2026-12-08T03:29:19Z | 2026-12-08T03:42:53Z |
| `rs-oracle-schema-check` | write + strict: 2/2 passed | 2026-12-08T03:42:53Z | 2026-12-08T03:42:56Z |
| `rs-tcp-oracle-check` | write + strict: 2/2 passed | 2026-12-08T03:42:56Z | 2026-12-08T03:44:22Z |
| `rs-ingress-oracle-check` | write + strict: 2/2 passed | 2026-12-08T03:44:22Z | 2026-12-08T04:02:35Z |
| `rs-output-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:02:35Z | 2026-12-08T04:06:44Z |
| `rs-udp-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:06:44Z | 2026-12-08T04:10:56Z |
| `rs-udp-oracle-schedule-check` | write + strict: 2/2 passed | 2026-12-08T04:10:56Z | 2026-12-08T04:15:07Z |
| `rs-ws-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:15:07Z | 2026-12-08T04:20:10Z |
| `rs-motion-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:20:10Z | 2026-12-08T04:20:21Z |
| `rs-directory-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:20:21Z | 2026-12-08T04:21:33Z |
| `rs-directory-oracle-live` | strict/live: 1/1 passed | 2026-12-08T04:21:33Z | 2026-12-08T04:21:58Z |
| `rs-stage-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:21:58Z | 2026-12-08T04:22:26Z |
| `rs-broadphase-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:22:26Z | 2026-12-08T04:22:47Z |
| `rs-identity-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:22:47Z | 2026-12-08T04:27:43Z |
| `rs-identity-oracle-live` | strict/live: 1/1 passed | 2026-12-08T04:27:43Z | 2026-12-08T04:27:58Z |
| `rs-logon-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:27:58Z | 2026-12-08T04:28:57Z |
| `rs-logon-oracle-live` | strict/live: 1/1 passed | 2026-12-08T04:28:57Z | 2026-12-08T04:29:01Z |
| `rs-crypto-vectors-check` | strict/live: 1/1 passed | 2026-12-08T04:29:01Z | 2026-12-08T04:29:04Z |
| `rs-narrowphase-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:29:04Z | 2026-12-08T04:29:25Z |
| `rs-join-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:29:25Z | 2026-12-08T04:30:23Z |
| `rs-join-oracle-live` | strict/live: 1/1 passed | 2026-12-08T04:30:23Z | 2026-12-08T04:30:25Z |
| `rs-contacts-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:30:25Z | 2026-12-08T04:30:47Z |
| `rs-equipment-oracle-check` | write + strict: 2/2 passed | 2026-12-08T04:30:47Z | 2026-12-08T04:30:56Z |

## Fast gate: unresolved repository qualification

Exactly **one** full Fast invocation ran, 2026-12-08T03:13:45Z–2026-12-08T03:29:16Z
(930.589 seconds wall; 765.680 test seconds).
It returned exit **1**: **17,725 passed / 5 failed / 7 not executed**, with
**12 missing cases** after the ClientCore test-host abort. It did not satisfy the
repository Fast gate. All signatures below already appear in
[TEST_FLAKES.md](../TEST_FLAKES.md); no tests, thresholds, timings, baselines,
coverage accounting or production behavior were weakened.

| Failure | Actual observation | Follow-up |
|---|---|---|
| P1091 HUD, 1920 Classic | actual `C100F69A43C7A4E8…`, expected `DEAF3D5912741439…` | Existing software-GL signature; no HUD edit or recapture |
| P1091 HUD, 1920 Modern | actual `1093B39B5B9BA161…`, expected `28FB84F3BD41A188…` | Existing software-GL signature; no HUD edit or recapture |
| Shop launcher Live | default all-zero `ExpandedPartData`, launcher not granted | Full class passed **1/1 × 3** fresh isolated runs |
| P1066 warmed scene allocation | expected 0, actual **3,056 bytes** | Full class passed **11/11 × 3** fresh isolated runs |
| Armed probe Live | victim fraction **1.0000** | Full class passed **3/3 × 3** fresh isolated runs |

The armed-probe case took **38.785 seconds**, above the calibrated **11.787-second**
Fast limit. ClientCore aborted with `InvalidOperationException: not connected`
in `TcpTransport.Send:626 → ConnectionSession.Send:1398 → SendPing:638 →
KeepAliveLoop:597`. The P1124/P1132 ledger entries document this fixture/keepalive
family and the same seven BotFixRegression + five P1077CommanderStall missing
methods. Exact assertions, host stack, TRX/log digests and per-case isolation
results are retained in [test-details.json](RS_H41_assets/test-details.json),
[isolates-final.json](RS_H41_assets/isolates-final.json) and
[core-isolates.json](RS_H41_assets/core-isolates.json). Successful isolations do
not turn the failed full Fast invocation green.

## Ledger, scope and public evidence

The unchanged classifier ran `--from e133d04e --to WORKTREE --audit-clean`.
Eight explicit H41 contract rows plus its audit row were appended; the audit
owner was set to **RS-H41**. Python `csv` validated every repository row has
**11 fields**, every added commit field is **PENDING**, and every added owner
(the seventh field) is **RS-H41**. Comma-containing fields use CSV double quotes.
Existing ledger/glossary content is preserved; H41 parity uses LF only.
Glossary link validation passes (actual output is retained in the hygiene receipt).

Scope check finds only authorized H41 files and additive shared declarations;
staging is empty and HEAD remains the base. The existing publish guard reports
`no new commits` for base..HEAD, so the owned hygiene tool additionally scans all
changed/untracked deliverables themselves for home paths, personal emails, keys,
private addresses and unexpected files. A second
[content scan](RS_H41_assets/public-scan.json) reuses the unchanged publish guard
secret patterns over all changed deliverables, including all **44 decompressed
synthetic fixture payloads**; it reports no findings. No new media, private game records or
secrets. Public synthetic fixtures plus report evidence total **1,162,139
bytes**, below 2 MB. Raw logs/private corpus outputs remain ignored under
`.scratch/rs-h41/`. The user-provided brief is unchanged and excluded from delivery
content scanning. Final `git diff --check` passes. No commit, push or stash was made.
