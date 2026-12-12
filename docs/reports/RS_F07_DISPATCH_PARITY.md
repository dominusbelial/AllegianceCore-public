# RS-F07 dispatch parity

Codex lane; no commits, pushes or stash. Base: **`8366e267 RS-H69J: ordinary configured Games (resolved config → real NotStarted start)`** (`git log --oneline -1 base/rs-f07`). Initial run: **2026-12-12T03:17:56Z–06:59:16Z**. Items 1–7 were accepted by the supplied continuation review. Approved continuation: **2026-12-12T13:02:53Z–2026-12-12T14:47:56Z**, real UTC `date` values, within the three-hour cap.

Approved harness continuation: **not done**. A/B repairs and the full D process gates are complete; C reproducibility remains unfinished because the initial post-write third default drifted before the barrier. Broader repository gates also retain the failures below. All changes remain in the working tree; the preexisting user edit to `RS-F07_BRIEF.md` is preserved.

## Brief items

| Item | Status | Actual run evidence |
|---|---|---|
| 1 Own join status and raw order | done | Visibility complete-session replay equal; missing-status and wrong-raw-order compiled mutations rejected; raw TCP test passes without normalization. |
| 2 Ready and chat dispatch | done | Join-team/social-chat complete-session replays equal; missing-45 and missing-23 compiled mutations rejected; absent-text voice regression passes. |
| 3 Dock/launch ingress | done | Docking complete-session replay equal; missing-48 and missing-184 compiled mutations rejected; same-packet launch/cancel and ghost refusal regressions pass. |
| 4 Player donation | done | Economy complete-session replay equal; missing-67 compiled mutation rejected; atomic denial, unknown-target echo, self-transfer/hull investment and destroyed-station regressions pass. |
| 5 Skill rows | done | Metrics/rotation complete-session replays equal; missing-row compiled mutation rejected; read-only live snapshot regression passes. |
| 6 Successor map-seed draw | done | Both sites corrected; rotation complete-session replay equal; divergent-seed test passes and both scaled-draw compiled mutations rejected. H52B strict + controls pass. |
| 7 Update refusal retained | done | The write and closing default inventories retain update-staging, owner RS-H67/RS-H69, `process.ready`: C# true / Rust false. No update gate, dependency or trust change. |
| 8 Rebaseline, ledger, glossary | not done | Write: 11 equal / 1 finding. Initial defaults: 11/1, 11/1, 10/2 (last exit 1); quiet defaults: 11/1 each, all exit 0. Pre-barrier variance remains unresolved. Full process write/strict pass; ledger and glossary pass. |

Items 1–6 refer to the accepted `.scratch/rs-f07/dispatch-write-closed.log` proof (10 complete scenarios, 12 compiled controls), plus the current complete integration families and raw TCP tests. The continuation changes only the approved A–D harness surfaces, docs and ledger.

## Approved harness repair

**A — migration:** `normal_game.replay_contract` calls the integration oracle's existing `canonical_own_status_pose` on BOTH backends. Only an adjacent single-message own status/pose pair qualifies. Existing bytes, multiplicities, CRC checks, packet boundaries and UDP lane rules remain exact. `test_periodic_compare.py`: **12 tests pass 3×**, including non-own, non-adjacent and retired-own reorders, extra packets and corrupt CRC rejection. The normal-game gate now runs those scripted controls itself. Rust retains native raw **90→78** order; its real TCP test passes without normalization.

**B — bounded transcript:** `TranscriptClient.cs` records through final PING **69001 inclusive**, then ignores later callbacks under the recorder lock on both backends. Only the rotation integration fixture sets `freezeAfterRotation=false`, permitting its final barrier. The shared adjacent-pair function follows `JOINED_MISSION(95)` IDs from each announcement onward; retired and unannounced ships remain exact. **19 contract tests pass** through three focused cargo runs. All **30/30** current positive raw client windows (C#, observed Rust, clean Rust) end at the final PING. A changed pre-barrier status byte is still caught at packet 28 / FMID 90 / byte 8 (`pre-barrier-control.log`).

Classification: **harness bugs** around a C# transport scheduling artifact. C# own pose/status: `Server.Broadcast.cs:881,903–912`; ordered/stream lanes: `TcpTransport.cs:1801–1806,2277–2279`. Own replacement identity: `JoinedMission.cs:30–42`, native `Inc/Messages.h:660–665`. Native status block precedes the pose: `FedSrv/FedSrv.CPP:3691–3719,4187`. No game rule or production C# seam changed.

## Rebaseline evidence

Evidence root: `.scratch/rs-f07-continuation/`; `checks.jsonl` records exact commands, starts, ends and exits. Continuation-entry default at existing HEAD `762446ef`: **12/12 families, 1 equal, 11 findings, 1 inventory-drift error**, exit 1 (`integration-before.log`). The oracle's own **single `--write`** leaves only the intentional update-staging finding.

| Run | UTC start–end | Actual summary | Exit |
|---|---|---|---|
| integration-write | 13:06:25–13:11:11 | 12/12 families; equal 11; findings 1; errors 0 | 0 |
| integration-default-1 | 13:11:12–13:14:36 | 12/12 families; equal 11; findings 1; errors 0 | 0 |
| integration-default-2 | 13:14:36–13:17:27 | 12/12 families; equal 11; findings 1; errors 0 | 0 |
| integration-default-3 | 13:17:27–13:22:32 | 12/12 families; equal 10; findings 2; errors 1 | 1 |
| integration-quiet-1 | 14:38:01–14:41:42 | 12/12 families; equal 11; findings 1; errors 0 | 0 |
| integration-quiet-2 | 14:41:42–14:44:06 | 12/12 families; equal 11; findings 1; errors 0 | 0 |
| integration-quiet-3 | 14:44:06–14:46:41 | 12/12 families; equal 11; findings 1; errors 0 | 0 |

The initial third default exposes a real pre-barrier divergence in **visibility-broadcast**: observed Rust sends 11 extra periodic frames beginning with **LAST_BASE_NOTICE(995)** at packet 43 before final PING (55 packets versus C# and clean Rust's 44). It remains in `integration-default-3-findings.json`; it was never normalized or written into the expected inventory. Its observer-effect diagnostic confirms the clean process differs from the observed process in this window. Quiet follow-up runs occur only after the other builds/tests finish; no cause beyond that observation is asserted. This is a retained reproducibility limitation even if the closing quiet triplet passes.

Every completed integration run executes the compiled extra-mission-draw control: **31→32**, outgoing bytes identical. `findings.json` retains the expected update-staging refusal, **RS-H67/RS-H69**; its connection/console/feed/RNG/staged differences follow that before-bind refusal.

The integration golden changes only **matchplay-rotation, 269→270 packets**. Applying the approved current-own pair rule to the old reference yields exactly the new 269-packet prefix; the sole appended packet is final PING 69001. The other **11 reference families are byte-identical** (`reference-window.log`).

## Verification

| Check | Actual continuation result |
|---|---|
| Rust fmt; default/all-feature Clippy, warnings denied | Pass / Pass / Pass. |
| Workspace tests, TMPDIR=/tmp, isolated target, 3× | Pass 904/0/2, Pass 904/0/2, Pass 904/0/2 (passed/failed/ignored). |
| Earlier shared-target workspace sweeps | Runs 1 and 3: 904 passed / 0 failed / 2 ignored, exit 0. Run 2: 904 assertions passed; rustdoc failed E0460/E0463 dependency-artifact mismatch, exit 101. Isolated reruns above avoid sharing build artifacts with oracle builds. |
| Focused process_dispatch + integration_contracts, 3× | Pass / Pass / Pass; 11 Rust tests per run, including raw TCP order and the 19 scripted contract cases. |
| cargo deny --locked check | Pass; existing unmatched getrandom skip warning only. |
| dotnet build AllegianceCore.slnx | Pass; 0 warnings, 0 errors. |
| tools/build-tools.sh | Pass; all 219 projects built, 0 warnings/errors. Final sweep reuses the first run's existing workspace NuGet cache with NuGetAudit=false. Earlier sweeps hit read-only cache/package paths; all 218 other projects and the cached shader-tool retry built with 0 warnings/errors. Config retry passes 109 fixtures. |
| Fast tier | FAIL: 17,761 executions; 17,751 passed / 3 failed / 7 not executed; 14 timing overruns (calibrated 16.173s limit); all 9 infrastructure checks pass. Failures: P1091 1920/default Classic+Modern software-GL hashes (docs/TEST_FLAKES.md:11647) and ShopBuyOrder_LauncherGrantedAtMount0_LocksAndFires_Live empty ExpandedPartData (docs/TEST_FLAKES.md:494). Summary: TestResults/tiers-20261212T132232.911212Z/summary.json. |
| Integration write / defaults | Exact inventory/counts/exits above; before-barrier divergence preserved. |
| Process full write / strict | process-write 13:06:40–13:59:01 UTC, exit 0; process-strict 13:59:02–14:38:01 UTC, exit 0. Both full runs include all standard compiled controls and the new scripted migration controls, 130-second TCP+WS flight and 150-second TCP+WS+UDP match/rotation. |
| Coverage strict | **FAIL: coverage manifest drift: settings** (`coverage.log`); protected source/manifest untouched. |
| Config oracle | Pass: 109 fixtures/schema/receipts. |
| Join strict + live | Pass / Pass; 86 rows, 5,532 packets, 12 scripts, both compiled controls. |
| Events strict + live | Pass / Pass; 121 tapes + controls; live 34 frames / 2 clients. |
| Admin strict + live | Pass / Pass; 4 scenarios and both controls. |
| Metrics strict + parsers + controls | Pass; 23 tapes, byte-exact stdout/stderr/capture/JSONL/CSV. |
| Ledger / glossary / parity / whitespace / hygiene | 11 fields, LF, PENDING and RS-F07 on new rows; glossary 1,962 paths and parity scorecard pass; no new secret/email/home-path/media hits. Final diff whitespace check recorded separately. |

## Pins and ledger

New integration repins, only through its own `--write`: `TranscriptClient.cs`, `contract.py`, `test_contract.py`, `README.md`, and the owned integration `families.json` fixture. No shared file pin added. Process private repins, via full own --write only: README.md, normal_game.py, test_periodic_compare.py. The only changed process golden/fixture is normal-game.json (WS adjacent own pair order; TCP and UDP unchanged); canonicalizing the old reference yields exactly the new reference, with every other field unchanged. No shared pin added.

The accepted first-pass fixed-owner exception remains the additive read-only SC1 snapshot in `service/metrics/receipts.rs`: private H66 counters are copied without finalizing/resetting or parsing a writer. Its own metrics `--write` refreshed exactly that pin; all 82 metrics goldens stayed byte-identical. No fixed-owner source or pin is changed by this continuation.

`classify_changes.py --from base/rs-f07 --to WORKTREE --audit-clean` supplies the continuation audit row, reviewed with owner field 7 set to **RS-F07**. One curated harness row plus that audit row are appended; existing rows are preserved. Python csv validation confirms 11 fields, LF, and PENDING / RS-F07 on every new row. The F07 glossary bullet describes the barrier and shared migration contract.

## Accepted implementation provenance

The supplied base already routed 23 and 45 for ordinary configured Games. The missing path was fixture admission: its H55 owner was absent. Changes compose existing owners in the process/live adapters. No dependencies, C# production/client changes, wire or transport changes. The only fixed-owner edits are the expressly opened rotation draw and one read-only SC1 snapshot accessor.

| Change | C# reference | Classification |
|---|---|---|
| Preserve repeated own status; publish it before own pose; retain NPC suppression | `Server.Lobby.cs:5403–5418`; `Server.Broadcast.cs:881,903–912` | Rust adapter bug; native design is status before pose (`FedSrv.CPP:3691–3719,4187`). |
| Enable fixture H55 ready/chat and budget refill; retain fixture stage owner after rotation | `Server.Dispatch.cs:609,1925`; `Server.Broadcast.cs:222–230` | Rust composition bug; existing native/social laws unchanged. |
| Preserve absent chat blob for voice-only 23; stamp sender through H55; observe successful relay once | `ChatMessage.cs:103–106`; `Server.Dispatch.cs:659–683` | Rust adapter bug; SC1 observation is a C# telemetry extension. |
| Route 48/184; H43 undock consumes real RNG/cookie, ghost launch refuses; existing relocation/refund/availability owners; exclude retired destination stations | `Server.Dispatch.cs:916–958,2500–2506`; `Server.Docking.cs:2425–2640` | Rust ingress bug; native docking/ripcord design. |
| Route 67 through H48 with active recipient facts and H55 charge before committing canonical wallets; fund published hull bucket through existing investment law using live station membership | `Server.Economy.cs:312–434,548–632`; `Side.cs:244–245,285–294` | Rust adapter bug; C# soft trap/duplicate-audience policies retained. |
| Request SC1 before Drain, snapshot real mission counters, observe direct scouting/launch/dock, finalize once and increment successor match ID | `Server.Skills.cs:11–15`; `Server.Broadcast.cs:102–103`; `SkillTelemetry.cs:86–116`; `Sector.cs:5223–5224,5643`; `Station.cs:141`; `ServerHost.cs:1459` | C# telemetry extension; additive read-only accessor avoids a second counter owner. |
| Call H58 notices before pending admission with real station names/geometry and live peers | `Server.LastBase.cs:20–53`; `Server.Broadcast.cs:211,429`; `Sector.cs:6091` | Rust missing host call; C# showcase policy remains gated. |
| Fixed-map successor uses raw `Next()` at both sites | `Server.Lifecycle.cs:1534,1659–1662` | Rust typed-draw bug; existing .NET PRNG is an era compatibility constraint. |
| Gunfire batch uses combat birth tick before the output suffix increments TickIndex | `Server.GunfireBatch.cs:120–125`; `Server.Broadcast.cs:183,259–261` | Rust process call-site bug exposed after closing the earlier missing status; batch format is a C# extension. |
| Inline publication/send turns; defer fixture launch until after docked broadcast; fixture clock hold bounded to five seconds | `Server.BroadcastSnapshot.cs:42–54`; `TcpTransport.cs:1967–2050,2277–2279`; integration `Program.cs:83–90`, `SessionProcess.cs` AfterTick | Rust process composition bugs; transport laws remain in their fixed owners. |
| Initial sync fixture listing/registration, lazy first Started payday, zero fixture treasury, timeout payday suppression, result then stage-Over publication | `Mission.cs:1171–1190`; `Server.Lobby.cs:602–614,650–659,2259–2279`; integration Boot/Started fixture setup | Rust fixture assembly/phase bugs; ordinary enrollment/start ownership preserved. |

Native citations and narrow test-only reachability are tracked in `docs/parity/rs-f07-dispatch.csv`. This does not certify a complete ordinary server, backend, hull production completion, active finales or update staging.

## Exact remaining list

- Integration reproducibility is not done: the initial third post-write default drifted before the barrier. The closing quiet triplet passes, but does not erase that unresolved observation variance. Owner: RS-H69B observation / RS-H61/RS-H62/RS-H63/RS-H69E generated family owner; a broader timing repair is outside the approved A–D changes.
- Coverage strict: inherited settings-manifest drift; RS-H69B/integration owner. The brief explicitly forbids modifying tools/rs-oracle/coverage; no file there was changed.
- Fast tier remains red; exact assertion/timing failures and existing flake links are recorded in Verification. No C# production/client tests or renderer goldens were edited.
- Intentional update-staging activation refusal, owner RS-H67/RS-H69; unchanged and not a full-server parity claim.
