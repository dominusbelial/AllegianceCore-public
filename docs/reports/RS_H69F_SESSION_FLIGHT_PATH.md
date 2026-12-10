# RS-H69F session flight path

Base: `e637b9a5 ledger: commit SHA for RS-H69D` (`git log --oneline -1 base/rs-h69f`). Session started 2026-12-10T17:31:42Z; deadline 22:31:42Z. Ended 2026-12-10T21:26:22Z. No commits, pushes or stash; all changes remain in the working tree. Clock checkpoints use UTC `date`; windows include assessment and verification.

## Brief items

| Item | Status | Start / end (UTC) | Actual evidence |
|---|---|---|---|
| 1 One entity registry | done | 17:31:42 / 21:24:56 | `.scratch/rs-h69f/final3/process-strict.log`: **16 scenarios / 1,080 snapshots / 23 compiled controls**, including wire 900 reused across ship/projectile/treasure/mine with attached clients, stale team commands and output ownership. |
| 2 Flight ingress/egress | done | 17:33:26 / 21:24:56 | Same final corpus/control output: H56 packet-local controls/native pose gates; live 47-byte poses/inventory; H20 muzzles and H41 gunner/target inputs; real Output hit bytes/recipients match C#. |
| 3 H51 host death path | done | 17:50:02 / 21:24:56 | Same final corpus/control output: gun/blast/bounds/crowding/oxygen lethal callbacks, pod ejection, respawn, finite-lives side-out, full score fields, kill bonus and retired-launcher credit match C#. |
| 4 H54 teams/owners | not done | 19:00:18 / 21:24:56 | `live-session-teams` / `live-session-stale-team` in the final strict log: preflight membership, authorized/unauthorized owner edits, late H53 seats, H57 ownership and stale-identity projection run against C#. **Started defections remain refused**: exact reset/refund composition needs the parallel H43 family; no full live-side-reset proof is claimed. |
| 5 Fixture flight proof | done | 19:19:56 / 21:24:56 | `.scratch/rs-h69f/final3/process-strict.log`: **130 seconds per arm**, real TCP + WS, movement, both observed firing spans above 120 seconds, victim ejection and respawn. Side-by-side diagnostic counts below. |
| 6 Ledger and glossary | done | 19:00:18 / 21:26:22 | `.scratch/rs-h69f/final3/changes-draft.csv`, `hygiene.json`, `parity.log`, `glossary.log`: classifier audit refreshed; eight own PENDING/RS-H69F rows have 11 fields; seven LF parity rows; 1,882 glossary paths validate. Original shared rows remain byte-for-byte. New files total under 0.71 MB; no shared manifest pins or staged files. |

## Verification

Full process **write passed at 20:56:01 and strict at 21:24:56** (`.scratch/rs-h69f/final3/process-write.log`, `process-strict.log`): 62 previous scenarios / 6,021 snapshots / 20 compiled controls; 16 new scenarios / 1,080 snapshots / 23 controls; three transport controls; services; 10 briefings; two provisioning cases; research over three transports with browser/Classic/Modern consumers; both 130-second flight arms. Strict ran after all observation/mutant scratch was moved aside at 20:56:01. References remain at repository-owned paths; new files are untracked working-tree additions as requested.

| Final strict flight diagnostic | Rust | Production C# |
|---|---:|---:|
| Ticks | 2,607 | 2,570 |
| Dynamic entities / ships | 4 / 2 | 5 / 2 |
| TCP / WS messages | 17,275 / 17,346 | 17,255 / 17,318 |
| TCP / WS own shots | 1,023 / 980 | 1,009 / 966 |
| TCP / WS observed firing span (s) | 127.749 / 122.394 | 127.789 / 122.336 |
| Victim kills / ejects / respawns | 6 / 1 / 5 | 6 / 1 / 5 |

Counts are diagnostic. C#'s extra entity is an H47 dropped part; publication belongs to H69G. The difference is recorded directly.

Final formatting, Clippy and the **19 focused tests ×3** passed by 20:56:11. All **workspace tests ×3** passed at 20:59:07, 21:01:52 and 21:04:33 with `--locked` and `TMPDIR=/tmp`. Logs: `.scratch/rs-h69f/final3/{fmt,clippy,focused-1,focused-2,focused-3,workspace-1,workspace-2,workspace-3}.log`.

All 14 required legacy gates passed, 18:02:27–19:14:10 (`.scratch/rs-h69f/legacy-gates.log`): clients check/smoke; admin check/live; join write then strict/live; events check/live; resume; directory check/live; metrics; config. Only actual .NET executions acquired the shared tier lock; checker scripts and compilation were not wrapped in flock.

The final solution build passed at 20:23:17 with zero warnings/errors using `-p:NuGetAudit=false`; all 217 tool projects finished at 20:34:58 (`.scratch/rs-h69f/final3/solution.log`, `build-tools.log`). Shader tools used a task-local NuGet restore directory and the existing read-only package cache. `cargo deny` is unavailable. One Fast tier ran and remains **red**: five ledgered failures (HUD allocation, Classic/Modern software-GL hashes, position-request timing and probe receipt timing), plus the known background `not connected` abort in ClientCore and two calibrated slow cases. No C# production/client/HUD/training changes were made; no failure threshold or golden was relaxed.

## Composition and limits

H24's outer tables project world-incarnation/opaque identities. The canonical object counter is transferred between owners; H47 provisional IDs are replaced before publication. H53 retains the separate native server ship sequence and refreshes live reservations before admission. Session, team and output bindings prevent stale peers from following recycled wire IDs.

H51 owns decisions, scores, side counters, messages and RNG continuation. Actual ejection uses H43's reciprocal-multiply transform, matching C# (`Core/Collision/Vector3.cs:37-40`) where H51's frozen tuple projection differs by a few bits. Neither kernel changed. Retired launchers remain references outside model registration. Experience persists across callbacks and is queried during each chained hit; scores and float bits are compared.

Eight unavoidable accessors expose H24 views, H53 admission/seat/ownership data, H34 counter/reservations, H51 RNGs and H54 seat/leader storage. H54's seat record is public to populate storage. Algorithm bodies and doc-comment attachment are preserved. Shared files are not manifest pins. No dependencies or C# seams were added.

Ordinary Games remain refused. The explicit fixture launches ships once through existing owners; damage and outgoing frames are real. H51 capacities are checked at startup and on callbacks. H69G rules families, periodic-output parity, ordinary activation and match completion remain gated. Native/C# citations are in `docs/parity/rs-h69f-session-flight.csv`. Public synthetic inputs and gzip references occupy owned fixture/oracle paths; scratch stores observations.

## Exact remaining work

Complete H54 Started side changes after H69G's H43 side-reset/refund, command and dock-snapshot adapters are available. Add production-C# scenario snapshots and a compiled control for that full path before removing the startup refusal. Preflight membership/ownership alone does not complete item 4; implementing the parallel lane's families here would violate the brief's ownership boundary.

The Fast tier still needs a clean run after the ledgered environment/timing failures are resolved. Its red result is preserved; it does not certify all Fast cases.
