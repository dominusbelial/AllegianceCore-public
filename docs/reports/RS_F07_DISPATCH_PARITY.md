# RS-F07 dispatch parity

Codex lane. Started **2026-12-12T03:17:56Z** (`date -u`). Base: `8366e267 RS-H69J: ordinary configured Games (resolved config → real NotStarted start)` (`git log --oneline -1 base/rs-f07`). No commits, pushes or stash. Ended **2026-12-12T06:59:16Z** (`date -u`), within the five-hour cap.

Items 1–7 are implemented/confirmed with green targeted proofs. **Full acceptance is not achieved**: the unchanged harness/coverage gates and ledgered Fast failures remain below.

## Brief items

| Item | Status | Actual run evidence |
|---|---|---|
| 1 Own join status and raw order | done | Visibility complete-session replay equal; missing-status and wrong-raw-order compiled mutations rejected; raw TCP test passes without normalization. |
| 2 Ready and chat dispatch | done | Join-team/social-chat complete-session replays equal; missing-45 and missing-23 compiled mutations rejected; absent-text voice regression passes. |
| 3 Dock/launch ingress | done | Docking complete-session replay equal; missing-48 and missing-184 compiled mutations rejected; same-packet launch/cancel and ghost refusal regressions pass. |
| 4 Player donation | done | Economy complete-session replay equal; missing-67 compiled mutation rejected; atomic denial, unknown-target echo, self-transfer/hull investment and destroyed-station regressions pass. |
| 5 Skill rows | done | Metrics/rotation complete-session replays equal; missing-row compiled mutation rejected; read-only live snapshot regression passes. |
| 6 Successor map-seed draw | done | Both sites corrected; rotation complete-session replay equal; divergent-seed test passes and both scaled-draw compiled mutations rejected. H52B strict + controls pass. |
| 7 Update refusal retained | done | Original write/default replay confirms refused-before-bind (`process.ready`: C# true, Rust false), owner RS-H67/RS-H69. Its other channel differences follow that refusal; no new update finding or dependency. |
| 8 Rebaseline, ledger, glossary | not done | Closing equal counts (write/default 1/default 2): 3/2/2, out of 12 (base 1/12); inventory remains unstable. Legacy process strict fails on the migrated own pair. Seven ledger rows, glossary and parity checks pass. |

## Changes and provenance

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

## Replay contract and boundaries

The new `tools/rs-process-oracle/dispatch.py` reuses the authored H69B clients and production C# oracle. It compares all packets through final PING 69001 inclusive on both sides, follows JOINED_MISSION ship identities across rotation for the existing adjacent own-status/pose rule, and checks raw join order separately. Its rotation scenario disables the existing freeze-after-rotation switch on both backends so the final barrier can complete. No existing comparison was loosened.

**`dispatch-write-closed.log`: exit 0, 10 complete scenarios, exact raw order, 12 compiled controls.** The done rows refer to this proof; original acceptance remains item 8. The ninth regression destroys stations through the existing damage owner: before the membership fix, hull investment incorrectly changed wallet 10→9; afterward it stays 10. Its compiled mutant reproduces the failure. Existing part-ack and publication mutation anchors are preserved; no legacy controls changed.

The original replay also exposed the gunfire batch's post-update Tick (5 versus C# 4). The process now passes the combat birth tick; the fire scenario compares it exactly and rejects a late-tick mutant.

The full legacy process gate completed with **exit 1** at `process.ws.migration[24].bytes[0]`: C# migration receives adjacent own pose/status **78→90**, Rust sends required native **90→78**. Its two C# references agree. Applying only the integration oracle's existing adjacent-own-pair rule in a read-only diagnosis makes **all normalized fields equal**, including the other transports (`process-migration-order.json`, saved migration transcripts). The original comparison and goldens remain unchanged. Approval was requested for this additional excluded harness repair; it remains pending. Sending the wrong Rust order would contradict item 1's raw-order requirement.

## Pins

`tools/rs-metrics-oracle/manifest.json`: exactly the existing `service/metrics/receipts.rs` pin refreshed by its own `--write`. H65 requires `MissionSkills`; H66's counter/damage storage is private, so the additive accessor copies facts without finalizing/resetting them or parsing an output writer. Its 82 golden files are byte-identical; strict 23 tapes, parsers and both compiled controls pass (`metrics-write.log`, `metrics-strict.log`). No shared-file pin added. Neither successor seed file has another oracle pin requiring refresh.

`python3 tools/rs-process-oracle/dispatch.py --write` passed all 10 scenarios/12 controls and refreshed its private receipt through the existing `owned()` inventory function: 463 paths, 17 changed entries including four new files (ingress, objectives, process_dispatch and dispatch.py). No shared-source pin added. **All 607 preexisting process fixture/golden files remain byte-identical**, as do the integration C# reference and source manifest. The separate legacy strict gate is blocked as described above. Exact private pin changes: `.scratch/rs-f07/process-private-repins.json`.

## Remaining acceptance findings

Closing original `--write`: **12/12 families, 3 equal, 9 findings, 0 errors**, exit 0. Base default was 1 equal / 11 findings / 0 errors, exit 0. The generated inventory below retains each owner verbatim. The extra-packet entries begin immediately after C#'s final PING 69001 while the Rust client keeps recording. The observation repair belongs to RS-F05/H69B; domain ownership below is the oracle's attribution.

| Family | Generated owner | Remaining first divergence |
|---|---|---|
| admin-console | RS-H65/RS-H69 | Extra 995 at packet 44, immediately after the C# final barrier. |
| docking-transit | RS-H69F | Extra 176 at packet 49, immediately after the C# final barrier. |
| economy-production | RS-H48/RS-H49/RS-H69H | Extra 176 at packet 146, immediately after the C# final barrier. |
| fire-combat | RS-H41/RS-H63/RS-H69F | Extra 176 at packet 65, immediately after the C# final barrier. |
| join-team | RS-H53/RS-H54 | Extra 176 at packet 52, immediately after the C# final barrier. |
| matchplay-rotation | RS-H52/RS-H52B/RS-H69E | Replacement own ship: C# 78/Rust 90 pair; contract follows original ship only. Both freeze and time out waiting for final 35. |
| metrics-output | RS-H66/RS-H69 | Extra 995 at packet 44, immediately after the C# final barrier. |
| update-staging | RS-H67/RS-H69 | Updates refused before bind; process.ready false (intentional gate). |
| visibility-broadcast | RS-H61/RS-H62/RS-H63/RS-H69E | Extra 995 at packet 44, immediately after the C# final barrier. |

The brief excludes the needed repairs: stop `TranscriptClient.cs` recording at that same barrier, permit the rotation fixture's final barrier, follow announced replacement own ships in `contract.py`, and apply the already accepted adjacent-own-pair rule to legacy `normal_game.py`. The separate coverage gate needs an own-oracle refresh of 153 inherited status facts; declarations/ownership are unchanged. Scope exceptions were requested and remain unapproved. Protected harness files and coverage source/manifest are untouched.

Default 1: **2 equal / 10 findings / 1 error**, exit 1 (inventory drift).

Default 2: **2 equal / 10 findings / 1 error**, exit 1 (inventory drift).

Fresh inventory deltas: integration-default-closed-1: added ['flight-motion', 'social-chat'], omitted ['metrics-output'], changed entries none; integration-default-closed-2: added ['social-chat'], omitted none, changed entries none. Completed defaults retain the C# reference exactly; saved results/findings and logs use `integration-default-closed-{1,2}`.

## Verification

Evidence is retained under `.scratch/rs-f07/`; command start/end/exit records are in `checks.jsonl`. Artwork: `/srv/corpus/Artwork`; native corpus read-only. Temporary tool/cache installs stay outside tracked source.

| Check | Actual result |
|---|---|
| Rust fmt; default/all-feature Clippy with warnings denied | Pass; final post-change rerun also exit 0. |
| Workspace tests, `TMPDIR=/tmp` | **904 passed, 0 failed, 2 ignored**, 122 result blocks in each of three post-fix runs (`rust-tests-{1,2,3}.log`, `rust-closed-run.log`). Earlier sweeps also pass. |
| New process_dispatch tests alone 3× | **9 passed, 0 failed** each (`dispatch-focus-final-{1,2,3}.log`), including real TCP raw order and absent-text voice. |
| cargo-deny 0.19.0 (CI version) | Exit 0: advisories/bans/licenses/sources all OK (`deny-final.log`). Existing unmatched `getrandom =0.2.17` skip warning. Temporary CI-version install resolves the earlier missing-tool exit 101. |
| Solution build | `dotnet build AllegianceCore.slnx -p:NuGetAudit=false`: 0 warnings, 0 errors (`solution.log`). |
| `tools/build-tools.sh` | All 219 projects built, 0 warnings/errors (`tools.log`). |
| Fast tier, twice | **FAIL both**; infrastructure PASS. First: 17,761 executions, 3 assertion failures (P1091 Classic/Modern and teammate side -2 versus 0), 8 timing overruns. Quiet: 17,761 executions, 5 assertions (same P1091 pair; wingman throttle 16 versus 32; NPC auto-launch missing return dock; miner cycle never began), 8 timing overruns; teammate passes. Existing families: `docs/TEST_FLAKES.md:1803,4216,9277,9441,12060,12094,12337`. All three core cases pass 3/3 alone (`isolate-fast-run.log`); their specific sweep cause remains unisolated. Logs `fast.log`, `fast-quiet.log`; latest summary `TestResults/tiers-20261212T063431.445415Z/summary.json`. No C# code, assertions or golden images changed. |
| Config oracle | Pass, 109 fixtures/schema/receipts. |
| Rotation oracle | Pass, 47 rows/228 packets/8 scripts, both compiled controls (`rotation-strict.log`). |
| Join strict + live | Pass: 86 rows/5,532 packets/12 scripts, both compiled controls; live pass. Scratch-only missing goldens initialized by own `--write`. |
| Events strict + live | Pass: 121 tapes + controls; live 34 frames/2 clients. |
| Admin strict + live | Pass: 4 scenarios + 2 compiled controls; live pass. |
| Coverage strict | **FAIL inherited settings drift**: 153 status fields only; ownership and inventory unchanged (`coverage-drift.json`). Both unchanged compiled Roslyn controls pass; protected manifest untouched. |
| Integration write/default/default | Closing equal counts (write/default 1/default 2): 3/2/2, out of 12; write exit 0, completed defaults exit 1 (inventory drift). Extra-mission-draw compiled control catches 31→32 with outgoing bytes identical. |
| Process strict | **FAIL** solely at the migrated WebSocket own-pair order above. All preceding legacy proofs passed, including 130-second TCP/WS flight; 150-second three-transport match reached results/rotation. New dispatch write passed 10 scenarios/12 compiled controls. |
| Change ledger | Classifier `--from base/rs-f07 --to WORKTREE --audit-clean`: no watched paths changed, 28 outside-set files. Six classified adapter/proof rows plus generated audit row appended; Python CSV verifies all seven have 11 fields, `PENDING`, owner `RS-F07` in field 7, unchanged original prefix and LF (`ledger-validation.log`). |
| Glossary links; parity scorecard; diff whitespace | Pass (1,962 glossary paths), rerun after documentation additions. WORKTREE hygiene scan: no new secret/email/home-path/media hits (`hygiene.json`); user-supplied brief left untracked. |
