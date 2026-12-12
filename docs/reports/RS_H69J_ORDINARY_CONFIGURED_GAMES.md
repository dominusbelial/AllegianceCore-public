# RS-H69J ordinary configured games

Started **2026-12-11T20:27:43Z** (`date -u`); five-hour deadline **2026-12-12T01:27:43Z**.
Base (`git log --oneline -1 base/rs-h69j`): `6cd011bc RS-H69I (partial): Started side changes, carrier bay, travel/AI/command/pickup slices`.
Finished **2026-12-12T00:44:39Z**.
Codex lane: no commits, pushes or stash; changes remain in the working tree.

## Brief items

UTC clocks come from `date -u`; item times are on 11 December except the
final common-gate/ledger end clocks on 12 December. Full timestamps are in the receipts.

| Item | Status | Start / end | Evidence |
| --- | --- | --- | --- |
| 1 Consumers | done | 20:27:43 / 23:11:42 | 207 real consumers (208 supported including Program; 143 refused; 3 inert); strict: 12 boot/admission variants plus 6 policy tapes / 148 snapshots; 6 compiled controls caught. |
| 2 Start | done | 20:42:59 / 23:11:17 | Final-source strict: real binary TCP/WS, 724 packets exact against C# and saved references; NotStarted; both compiled admission controls caught. |
| 3 Config compatibility | done | 21:00:46 / 22:37:07 | `config_compat`: 9/0; `process_configured`: 4/0. Real quickPlayBalance, Journal exit 1 and exact home/civ refusal paths pass; config write + strict: 109 fixtures/schema/manifest/SHA receipts match. |
| L Ledger and glossary | done | 21:10:22 / 00:43:50 | 1 classifier audit + 7 summaries, all RS-H69J/PENDING; 731 CSV records / 11 fields / LF; base prefix intact. Glossary 1952 links OK; 15 parity rows valid. |
| V Required common gates | done | 21:13:34 / 2026-12-12T00:43:06Z | All required Rust/build/config/named legacy gates and full process write + strict pass; 6 new compiled controls caught. |

## Evidence

Portable [verification receipts](RS_H69J_assets/verification.json) include actual
run intervals and output markers; full local logs live under `.scratch/rs-h69j/`. `configured-strict-alone.log` reports
`PROCESS_CONFIGURED_PASS scenarios=12 transports=TCP+WS packets=724 boot=decoded-inputs stage=NotStarted controls=2`
and `PROCESS_CONFIGURED_POLICY_PASS scenarios=6 snapshots=148 controls=4`.
The complete process write and strict passes are green; the strict new proofs cover real boot/admission,
not general match completion, claimed worlds or full-server certification.

## Scope and remaining refusals

One bounded file-map mission starts in native `NotStarted`. H19/H23 build every
catalog/param/visibility input; no world JSON or outbound feed enters ordinary
startup. H55 receives pregame/budget config, H36 owns the countdown clock and
TiDi observations, and H52B retains the configured automatic-next-match policy.
Actual finale-to-rotation triggering remains RS-H69L.

The [15-row provenance matrix](../parity/rs-h69j-configured.csv) cites native
and C# `file:line` for each wiring decision, separating native design, modern
C# era policies and the existing station-orientation bug fix. The proof
checks complete admission packets, decoded boot state, policy packets and raw
TiDi double bits; only the two previously documented join-clock fields are
normalized.

The exhaustive [retained refusal inventory](RS_H69J_assets/refused-settings.csv)
lists all 148 remaining rows and reasons (200 rows removed from 348), including
optional defaults that are dormant while their owning subsystem is disabled. Additional active-value gates
are explicit in `server/configured/gate.rs`: one mission, native economy/research
pacing, immutable/shared output, serial builders/socket drain, file maps and
fixed home/civ rotation. H51's bounded peer/ship/hull/station registry is checked
before bind. The public profile explicitly bounds each team to two players;
an unconstrained 100-player-per-team default is outside H51 capacity and fails by named path.
No dependencies were added; wire owners and client sources are unchanged.

## Fixed-owner accessors

The additive accessors are `TeamSession::live_owner_side_mut`
(`session/team/mod.rs`) and `SocialSession::refresh_live_seats`
(`session/social.rs`), under the Rust server source tree. Existing APIs cannot
refresh the post-admission owner/seat view without re-adopting the session. The two additive H54/H55 accessors expose existing mission-owner storage and
refresh the existing seat projection without re-adoption. They preserve ready,
budget and countdown history. No rule body/doc block moved. Exact-path/base-digest
searches find no external pin for either fixed-owner file, so no accessor
repin was needed. Production C# is read-only; proof drivers use existing
reflection/RNG seams, with all arithmetic left in production C#/Rust kernels.

## Verification

| Gate | Actual output / UTC interval |
| --- | --- |
| `cargo fmt --all --check` | exit 0, 22:27:53–22:27:54 |
| Default / all-feature Clippy, `-D warnings` | both exit 0, 22:27:54–22:28:08 |
| Four new + two changed tests, each 3× alone | all 18 invocations: 1 passed / 0 failed |
| Workspace 1, `TMPDIR=/tmp`, locked | 895 passed / 0 failed / 2 ignored, 22:28:13–22:31:09 |
| Workspace 2, same command | 895 / 0 / 2, 22:31:09–22:34:02 |
| Workspace 3, same command | 895 / 0 / 2, 22:34:02–22:37:07 |
| `cargo deny --locked check` | unavailable (`cargo deny --version` fails); no dependency/lock changes |
| Solution build, `-p:NuGetAudit=false` | 0 warnings / 0 errors, 21:13:34–21:16:03 |
| Config oracle write + strict | both exit 0: 109 fixtures/schema/manifest/SHA receipts match, 21:52:56–21:53:48 |
| Clients check + smoke | both exit 0, 21:53:48–21:54:09 |
| `tools/build-tools.sh` retry | all 219 projects built; 0 warnings/errors, 21:56:52–22:20:35 |
| Admin check/live; join write/strict/live | all exit 0; H53: 86 rows / 5532 packets / 12 scripts, 2 controls caught; live: 376 frames byte-equal |
| Events check/live; resume check; directory check/live; metrics check | all exit 0; metrics 23 tapes byte-exact; last gate 23:18:55 |
| Full process write/strict | both exit 0: write 2026-12-11T22:43:33Z–2026-12-12T00:06:18Z; strict 2026-12-12T00:06:18Z–2026-12-12T00:43:06Z |

An early all-feature Clippy run found a redundant local, removed before the
final gates. An early workspace run found an old proof changing only raw
`gunfireBatch`; its C# setup changed the effective value too. The proof input now
sets both; its isolated test and all three full sweeps pass without golden or
assertion changes. Final review corrected `civRotation` refusals naming
`HomeSwap`; both exact-path cases and all final Rust gates pass. The first full process write stopped at an inherited
provisioning prerequisite (`rs-clients.dll` absent); that project built with
0 warnings/errors, and the complete write/strict sequence restarted.

The initial tool sweep built 218/219 projects; the shader-tool restore hit the
read-only global NuGet cache. The target and full sweep pass using an isolated `/tmp` cache with the
existing cache as a read-only fallback; no package reference was added.

Production C# was not changed, so the brief's conditional C# seam/fast-tier gate
does not apply. Every .NET test exchange waits on the shared tier lock;
build-only work runs outside the test lease. No `check.py` is wrapped in `flock`. No extra suites or out-of-scope work.

An earlier full-write attempt reached its final legacy normal-game fixture,
then its two C# references differed only in UDP migration-lane presence; Rust matched the
second reference. [Observation](RS_H69J_assets/normal-game-observation.json)
and `docs/TEST_FLAKES.md` retain exact counts; cause is not inferred. Assertions
and normalization remain unchanged. The isolated full 150-second repeat passes
with byte-identical goldens; the subsequent complete write and strict passes also succeed unchanged.

Strict recreated the two new proof observation directories after moving aside
the write captures. References live under `tools/rs-process-oracle/goldens/`;
new files remain uncommitted as requested. The owned-source manifest contains
no forbidden shared pins, old goldens are byte-identical, and evidence is below
0.2 MB (limit 2 MB).
