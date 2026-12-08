# RS-H42 — Missiles and expendables

Started **2026-12-08T05:30:36Z**, finished **2026-12-08T06:50:32Z** (UTC, actual
`date -u`; within the five-hour cap). Codex lane, base `56fe8c81`; no commits, pushes or stash. Changes
remain in the working tree. **The full Fast gate is red**, as detailed below.

## Brief items

| Item | Status | Evidence | Start UTC | End UTC |
|---|---|---|---|---|
| 1. Expendables | done | H42 kernel, H41 damage/credit and combined H37/H38 contacts. New tests: 11 passed ×3; workspace: 361 passed ×3. [Rust receipt](RS_H42_assets/rust-qualified.json). | 2026-12-08T05:30:36Z | 2026-12-08T06:48:02Z |
| 2. Differential | done | 32 public suites and all 123 private classes; exact ordered events and state bits; pristine Core controls. [Write](RS_H42_assets/proof-write.json), [strict](RS_H42_assets/proof.json). | 2026-12-08T05:30:36Z | 2026-12-08T06:44:05Z |
| 3. Live-sourced run | done | All 1,200 ticks; 61,769 rows, 2,323 draws; shared H35–H42 world and damage pools. [Live](RS_H42_assets/live.json). | 2026-12-08T06:43:20Z | 2026-12-08T06:43:21Z |
| 4. Negative controls | done | Both real compiled source mutants caught at named tick/event/field. [Strict](RS_H42_assets/proof.json). | 2026-12-08T06:43:57Z | 2026-12-08T06:44:05Z |
| 5. Performance note | done | Ten equal-state pairs; 400+400 median Rust 40.435 µs/tick vs C# 82.088; zero warmed allocations. [Performance](RS_H42_assets/performance.json). | 2026-12-08T06:44:52Z | 2026-12-08T06:44:55Z |
| 6. C# goldens | done | Both P928 Live cases (2/2) and kinematics cases (4/4), three runs each; [managed receipt](RS_H42_assets/managed.json). | 2026-12-08T05:44:16Z | 2026-12-08T05:44:51Z |
| 7. Ledger and glossary | done | Eight PENDING/RS-H42 rows, eleven fields; 37 LF parity rows; glossary: 1,683 links OK. [Classifier](RS_H42_assets/classifier.json), [documentation](RS_H42_assets/documentation.json), [hygiene](RS_H42_assets/hygiene.json). | 2026-12-08T05:30:36Z | 2026-12-08T06:49:49Z |
| Full repository qualification | not done | All required commands ran; Fast has two existing HUD golden failures; `cargo deny` unavailable. Other gates pass; details below. | 2026-12-08T05:31:17Z | 2026-12-08T06:49:49Z |


The owned [kernel](../../src/Allegiance.Server.Rust/src/sim/expendable.rs) ports
missile launch/lock/lead steering, chaff spoofing, mine dwell/strength/wear, probe
scan/attack/activation/expiry and teleport notifications. H19 types resolve once;
H35 supplies the basis, H36 the stage boundary, H37/H38 ordered contacts, and
H41 the shared projectile, health/shield/track/kill-credit and chained-blast owners.
`Expendables` separates recycled slots from registration order, snapshots updates,
and rechecks membership after synchronous callbacks. No qualifying body or hit
is capped by an internal capacity. Growth is allowed at a new population peak.

The missile seeker consumes **zero draws**. Probe birth consumes two; each
nonzero-dispersion probe round consumes two; chaff consumes one per missile still
targeting its deployer, including zero-strength cases. Clocks preserve the C#
forward guard, delayed missile burnout, strict mine expiry and inclusive
probe/chaff expiry. C# defensive intercept bounds, zero-endurance handling,
deterministic mine sparks and legacy impact policies remain explicit port rules.

[The parity CSV](../parity/rs-h42-expendables.csv) has **37 LF-only rules**, each
with native `file:line`, native versus C#-port classification and test-only
reachability. No production gameplay credit is claimed. Native anchors include
`Igc/missileigc.cpp:171-531`, `Igc/mineigc.h:75-181`,
`Igc/chaffigc.cpp:50-86`, `Igc/probeigc.cpp:333-532`, and
`WinTrek/trekigc.cpp:3019-3067`.

Only the H42 home, owned tool/test/example files, one `pub mod expendable;`
line and owned Cargo target blocks were added. No dependency/lockfile,
production C#/client, fixed H35–H41 interface, parallel-lane, service, store,
port or runtime setting changed. `#![forbid(unsafe_code)]` remains. Unsafe
allocator forwarding is confined to the isolated allocation test. The host
retains live seat/target eligibility, mounted magazine/cargo accounting,
capture eligibility and warp scheduling through synchronous owner seams.
No production backend, AI launch policy, docking/rescue or rig/VPS work is enabled.

The [oracle](../../tools/rs-expendable-oracle/README.md) calls original C# model
and ship entrypoints. Scratch Core adds one explosion-entry observation; a second
executable links pristine Core and must match every other event and state bit.
The unchanged `Server.ProbeNotifications.cs` is compiled with ordered peer/send
observation stubs, preserving per-peer CHATMESSAGE bytes, padding, ASCII and CRC.
This is original server routing code with explicit host plumbing, not a booted
production dedicated server. Production C# has no added seam. Manifests pin
owned files only; C# source hashes are observations.

The final raw transcript includes ordered launches, lock/spoof, damage, shots,
termination/destruction, scan and notify events, per-step draw counts, active
poses/orientations, clocks, equipment and all eight damage slots, plus probe
visibility/reveal state. Retired live-world objects are represented by their
ordered retirement events. No tolerance, quantization, NaN normalization or
reassociation is approved. Scripted coverage includes behind-target steering,
lock loss, zero-strength spoofing, mine thresholds, reverse worst-hit application,
probe bursts/exhaustion, chained missile blasts, backdated teleport activation,
asteroid LOS/factory rejection and simultaneous expiry. Ordinary warp impacts
move to the contact point; warp bombs preserve their position and prepare the
effect before termination, then notify afterward. Both call the original C#
`Sector.ResolveAlephMissileContact` in independent differential cases.

The live run extends **every one of 1,200** H36 `v1/combat.json` clocks and
control updates with H35 motion/H36 stages/H40 equipment, H41 weapons and
projectiles, H39 body contacts and H42 expendables in **one controlled synthetic
world and one mission RNG stream**. Damage and shield pools are shared across
owners. The source tape seed is **74004**, tape SHA-256
`90b5b019667b780faab072865e5c4f4149e700a4b4249974feedbfc875a96d13`;
the synthetic world seed is **420042**. Current exact output: **61,769 rows,
2,323 draws, 156 launches, 1,143 shots, 12 spoofs, 168 mine-hit events, 312 scans,
29 packets and 14 body contacts**; [live receipt](RS_H42_assets/live.json).
This is live-sourced controlled-world proof, not authoritative replay of the
original private world. All **56 missile, 8 mine, 53 probe and 6 chaff classes** launched and exercised their
update/lifetime/damage or scan paths in private scratch. Core SHA-256
`f73aa7bbce7414140f6691366f8829ea58829727660a8a86c114b29a83a55de8`;
private transcript SHA-256
`e4eb8431340619b58408f55ca66640879384fc2c2aca41a3d84f948b39234e7b`.
Only counts/hashes are published; decoded records and traces remain ignored.

Public lethal missile, mine and probe cases exercise H41 kill attribution. In the
missile case, prior dealer **902** receives credit instead of firing ship **900**.
The damage track and selected dealer are original Core results; host score/assist
projection remains with the existing H41/server owner. A departed or other-mission
probe launcher falls back to the probe as the damage source; a separate case
checks mission-filtered notification delivery.

Both actual source mutants compile in disposable crates, without changing working
sources or goldens. Strict output:

| Mutant | Tick | Event | Field | Expected | Actual |
|---|---|---|---|---|---|
| extra-seeker-draw | 3 | rng | event | rng | draw |
| skipped-spoof-check | 4 | spoof | event | spoof | rng |

Actual oracle output: `expendable oracle: all ordered events and raw bits equal;
pristine Core control equal`. [Write](RS_H42_assets/proof-write.json) and
[strict](RS_H42_assets/proof.json) receipts include binary/source hashes and clocks.

The [allocation test](../../tests/Allegiance.Server.Rust.Tests/expendable_alloc.rs)
passed 3× alone. It warms 20 iterations, then measures 100 iterations with 400
missile guidance updates, 400 mine contacts, 400 probe updates, 400 chaff slot
insertions/retirements, 200 real H37/H38 contacts and packet encoding. Each run
uses 48,000 distinct chaff identities across warmup and measurement. Allocation
calls and frees remain zero; a real 4,096-byte allocation sensitivity control
must fire. Hot storage reuses its high-water capacities.

The [paired performance receipt](RS_H42_assets/performance.json) measures
original guidance updates plus mine strength wear after 100 warm ticks, followed
by 1,000 measured 0.01 s ticks. Five fresh process pairs/cell alternate arm order;
complete final states match in all ten pairs. Boot, construction, tracing,
formatting, hashing, collision and networking are outside this timing. The
external Linux/glibc meter reports zero Rust calls/bytes, with a one-call /
4,096-byte positive control; C# reports zero managed bytes. These are local
report-only kernel costs, without CPU isolation or a whole-server claim.

| Missiles + mines | Rust µs/tick range (median) | C# µs/tick range (median) | Median ratio | Rust calls / C# bytes |
|---|---|---|---|---|
| 1 + 1 | 0.108–0.217 (0.116) | 0.544–0.561 (0.552) | 4.76× | 0 / 0 |
| 400 + 400 | 39.998–41.098 (40.435) | 81.630–83.433 (82.088) | 2.03× | 0 / 0 |

The performance and strict differential receipts name identical final Rust and
pristine C# binary hashes. Actual qualification:

| Gate | Actual run output | Receipt |
|---|---|---|
| Rust fmt / strict Clippy | passed, zero warnings | [Rust](RS_H42_assets/rust-qualified.json) |
| New tests 3× alone | `11 passed; 0 failed` each | same |
| Workspace 3× with `TMPDIR=/tmp` | `361 passed; 0 failed; 2 ignored` each | same |
| `cargo deny --locked check` | unavailable: `error: no such command: deny` | same |
| Solution build, `-p:NuGetAudit=false` | `0 Warning(s) / 0 Error(s)` | [managed](RS_H42_assets/managed.json) |
| Both P928 Live cases, 3× alone | `2 passed` each; no skips | [TRX details](RS_H42_assets/test-details.json) |
| Kinematics goldens, 3× alone | `4 passed` each; no skips | same |
| Full tools sweep | all 190 projects built; zero warnings/errors, including all three new projects | [tools](RS_H42_assets/tools.json) |
| Final owned tool rebuild | all three H42 projects rebuilt after the final adapter changes; zero warnings/errors | [owned tools](RS_H42_assets/owned-tools-final.json) |
| Existing oracles | **52/52 commands passed**, 05:46:07–06:40:07 UTC; required write/strict/live variants included; no stale C# source pin | [oracles](RS_H42_assets/oracles.json) |
| One complete Fast sweep | **17,740 passed / 2 failed / 7 skipped**, 637.658 s | [Fast](RS_H42_assets/fast.json), [details](RS_H42_assets/test-details.json) |
| Glossary / registered parity / H42 parity / whitespace | passed | [documentation](RS_H42_assets/documentation.json) |

The two Fast failures are the already-ledgered P1091 software-GL signatures at
1920/default: Classic actual `C100F69A43C7A4E8…` versus expected
`DEAF3D5912741439…`; Modern actual `1093B39B5B9BA161…` versus expected
`28FB84F3BD41A188…`. Exact names/messages are in the TRX receipt and the same
signatures are recorded in [TEST_FLAKES.md](../TEST_FLAKES.md). No HUD code,
golden, assertion, timing budget, tier or quarantine was changed.

Fast infrastructure checks passed. Its calibrated limit was **11.536 s**;
five passing executions exceeded it: SC2NaniteSupport (civ 25) **16.460 s**,
P814Gunner **14.932 s**, P796VariedLoadout (civ 35) **12.767 s**,
P999CivStrategy (civ 5) **14.597 s**, and P750NativeAsteroidTypes **13.367 s**.
This does not turn the full Fast invocation green.

Managed runs wait on the shared test lock. Oracle scripts own their locks and
were never wrapped in flock. The existing UDP schedule checker regenerated a
timing-dependent loopback receipt; its observed hash was retained and the base
bytes restored ([receipt](RS_H42_assets/existing-oracle-generated.json)).
Canonical protected fixtures and source remain unchanged.

The unchanged classifier ran `--from 56fe8c81 --to WORKTREE --audit-clean`.
Eight additive rows have commit **PENDING** and seventh-field owner **RS-H42**,
including the normalized classifier audit row. Python csv validates eleven
fields across the ledger and comma quoting ([classifier receipt](RS_H42_assets/classifier.json)).
The final [hygiene audit](RS_H42_assets/hygiene.json) passes: unchanged HEAD and
empty index, only the four permitted additive shared-file edits and owned new
files, exact owned manifest hashes, valid report links, no new media, and no
secret/email/absolute-home/private-IP hits in new public text or decompressed
fixtures. `publish-guard.sh 56fe8c81 HEAD` reports `no new commits`; a separate
working-tree scan covers the uncommitted changes. Public synthetic fixtures and
receipts total **under 1.3 MB**, below the 2 MB limit. The supplied brief remains
untracked input. No commit, push or stash was made.
