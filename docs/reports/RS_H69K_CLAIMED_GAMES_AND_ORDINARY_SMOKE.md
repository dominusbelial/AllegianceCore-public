# RS-H69K — Claimed games and ordinary smoke

Codex lane; no commits or pushes. Started 2026-12-12T21:51:35Z; finished 2026-12-13T00:44:16Z (`date -u`), within the four-hour cap.
Base: `77671f3a Merge RS-F11: dispatch each packet once in wire order; no rewriting of queued output; expiry cleanup` (`git log --oneline -1 base/rs-h69k`). Four-hour deadline: 2026-12-13T01:51:35Z.

## Brief items

| Item | Status | Evidence / UTC start–end |
| --- | --- | --- |
| 1 Claimed-game creation | done | 2026-12-12T21:51:35Z–23:03:48Z; strict `PROCESS_CLAIMED_PASS snapshots=5 transports=TCP+WS real-cookies=1,2 controls=3`; full provisioning prints `valid-world-creation=ordinary-cookie`. |
| 2 Two-minute ordinary smoke, three runs | done | 2026-12-12T22:05:23Z–22:19:11Z; `PROCESS_ORDINARY_SMOKE_PASS runs=3 seconds=121 transports=TCP+WS paired=C# configured=true bots=not-configured`; [raw diagnostic counts](RS_H69K_assets/ordinary-smoke.json). |
| L Ledger and glossary | done | 2026-12-12T22:08:31Z–2026-12-13T00:44:03Z; classifier audit + 6 summaries, 11 fields, LF, PENDING / RS-H69K; old ledger bytes preserved; glossary/parity pass. Audit rechecked after full process strict. |

## Implementation and scope

A decoded claim resolves only a catalog map under artwork, builds H69J's
ordinary cold/admission world, and stages the live host/output against a private
tick owner before commit. Ready acknowledgements carry the actual H24 cookie.
Directory snapshots/dirty notifications use a worker queue; the sim thread does
not wait for HTTP. Empty player-created worlds retire after **more than** ten
simulation seconds; pending selection and connected players hold them. The
process cookie and ship allocator survive retirement: the paired proof creates
cookies **1 then 2**, admits clients to each, and retires both worlds.

The brief protects the config inventory. The network proof therefore uses the
existing H69C **process-fixture lobby activation**, then constructs the claimed
world through H69J's ordinary adapters (no frozen claimed world). Ordinary
`--config` Lobby activation remains refused. The supported envelope is one live
file-map mission, countdown claims, reconnect grace disabled; unsupported goal
modes, general finale continuation and multi-world hosting retain gates.
No protected inventory was edited. The ordinary smoke itself uses real
`main --config` with no fixture, launch hook or Started override.

| Wiring | C# / native authority | Classification |
| --- | --- | --- |
| Decode/validate native parameters and adopt GameConfig | `PlayerGameProvisioning.cs:64-176`; `MissionParamsMsg.cs:463-570`; `Igc/igc.h:1339-1506` | Native design; C# finite/base64 policy |
| Catalog-only map, core match, ordinary world assembly | `Server.Provisioning.cs:73-130`; `Server.StaticMaps.cs:67-83`; `Server.Lifecycle.cs:1580-1728`; native `FedSrv.CPP:234-245` | Native design plus C# path-hardening bug fix |
| Commit admission/cookie before ready and publication | `Server.Provisioning.cs:44-51,134-152`; `LobbyHeartbeat.cs:348-446`; native `lobby/client.cpp:390-465` | Native identity; HTTP/worker era policy |
| No-show retirement / allocator continuity | `Server.Periodic.cs:80-124`; `Server.Lifecycle.cs:1590,1710-1728`; native `FedSrv.CPP:7871-7910` | C# sim-time/PlayerCreated policy replaces native FILETIME/default-core flags |
| Ordinary ready/start, launch, flight/fire | `Server.Lobby.cs:2110-2171`; `Server.Docking.cs:2425-2495`; native `FedSrv.CPP:4237-4254,7031-7135` | Existing native owners, protocol-only driver |

Two unavoidable additive accessors expose existing H53/H34 config projections:
`session/join/engine.rs::claimed_config_mut` and
`session/logon/admission.rs::claimed_config_mut`. Existing APIs could not install
an admitted mission while preserving guards, identity replay state, accepted
connections and allocator counters. No rule body or doc block moved. Exact
base-digest searches found no external oracle pin for either file; **no external
repin** was needed. Cold inputs remain borrowed until drain through retained
owned boxes; no unsafe code, dependency, shipped-client or production-C# change.

## Verification

Portable [actual commands, clocks and output receipts](RS_H69K_assets/verification.json)
cover the completed gates; full logs remain under `.scratch/rs-h69k/`.

| Gate | Actual result |
| --- | --- |
| Formatting; default/all-feature Clippy, `-D warnings` | all pass on final source, 22:56:37–22:56:55 UTC |
| Five new tests, individually 3x | 15/15 isolated invocations pass; suite also passes 3x |
| Workspace 1, `TMPDIR=/tmp`, locked | 911 passed / 2 failed / 2 ignored, 22:56:59–23:00:12 UTC |
| Workspace 2, same command | 911 / 2 / 2, 23:00:12–23:03:11 UTC |
| Workspace 3, same command | 911 / 2 / 2, 23:03:11–23:06:14 UTC |
| `cargo deny --locked check` | unavailable: `no such command`; no dependency/lock changes |
| Solution build, `NuGetAudit=false` | 0 warnings / 0 errors; writable temporary cache + read-only fallback |
| `tools/build-tools.sh` | all 220 projects built, 0 warnings/errors; two complete passes |
| Clients check/smoke; admin check/live; join write/strict/live | all exit 0; join 86 rows / 5,532 packets and compiled controls |
| Events check/live; resume; directory check/live; metrics | all exit 0; metrics parsers and compiled controls included |
| Config strict | exit 0, 109 fixtures/schema/manifest/SHA receipts match |
| New claim write/strict | both exit 0; five C# snapshots, complete cookie-1/cookie-2 join windows and HTTP publication, three controls caught |
| Ordinary smoke | three paired 121-second intervals pass; diagnostics below |
| Full process write/strict | both exit 0; write 2026-12-12T22:19:22Z–23:40:46Z; strict 2026-12-12T23:40:46Z–2026-12-13T00:43:03Z, from fresh observation directories |
| Glossary / parity | both pass; seven ledger rows validate |

The closing manifest check pins 480 owned files, no forbidden shared files or
fixed-owner accessors. Existing golden bytes are unchanged; the new claimed
golden is a persistent repo file. Public hygiene and `git diff --check` pass.
Full strict prints `PROCESS_ORACLE_PASS` with `claimed-games=5 claimed-controls=3`,
`session-flight=TCP+WS/130s` and `normal-game=TCP+WS+UDP/150s`; every preceding
scenario and compiled control passed.

The two workspace failures are **inherited manifest assertions**, not new
behavior assertions: TCP-read pins `TcpTransport.cs`; tick-owner pins `Sector.cs`
and `Server.Broadcast.cs`. [Exact expected/current/base hashes](RS_H69K_assets/inherited-pins.json)
prove all three production files are unchanged from `base/rs-h69k`. The brief
forbids refreshing those unowned manifests. This is not a green workspace gate.
Earlier full runs reproduced the same two failures. Initial fmt/Clippy issues
were corrected before the closing checks.

The initial solution attempt failed on the read-only global NuGet cache;
escalation was unavailable. The safe writable-cache build passed. Every .NET
test respects the shared tier lease; no oracle checker is wrapped in `flock`.
No production C# seam was added, so the brief's conditional seam/Fast gate does
not apply. No Fast/training/HUD suite outside the requested scope was added.

An additional concurrent join observation found the shared admission adapter
omits one existing-ship `SHIP_STATUS(90)` (ship 8096) before `GAME_STATE` on the
second join: C# 32 packets, Rust 31. Complete raw observations remain at
`.scratch/rs-h69k/concurrent-join-observation.json`. This F07/H61 follow-up is
outside the lane; no tolerance or unowned fix was added. The claim's exact
packet comparisons are sequential TCP then WS joins. The ordinary diagnostic
smoke keeps both clients connected and flying together.

## Ordinary smoke diagnostics

Every row is a real 121-second flight/fire interval after native side selection,
ready/start and undock. The processes run longer than the measured interval.
Counts are diagnostic, not an exact timing comparison. No bots/AI are configured
(zero initial miners; no bot automation), so no configured bot is omitted.

| Run | C# ticks / entities / ships | Rust ticks / entities / ships | TCP messages C# / Rust | WS messages C# / Rust | Own shots per client C# / Rust |
| --- | --- | --- | --- | --- | --- |
| 1 | 2680 / 36 / 2 | 2734 / 34 / 2 | 17624 / 17885 | 17603 / 17849 | 932+932 / 952+952 |
| 2 | 2702 / 36 / 2 | 2729 / 36 / 2 | 17751 / 17868 | 17699 / 17852 | 937+937 / 951+951 |
| 3 | 2673 / 34 / 2 | 2729 / 34 / 2 | 17587 / 17863 | 17571 / 17852 | 930+930 / 951+951 |
