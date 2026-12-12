# RS-F11 dispatch order

Start: **2026-12-12T10:55:30-05:00**, from `date -Is`.
End: **2026-12-12T14:54:52-05:00**, from `date -Is`. Elapsed: **3:59:22**. Four-hour deadline: 2026-12-12T14:55:30-05:00.

Base, from `git log --oneline -1 base/rs-f11`:
`e9d97479 Merge RS-F07: dispatch parity (process write/strict, rotation barrier, migration own-pair rule)`.

Codex lane: all changes remain in the working tree. No commits, pushes or stash.
The report was created before implementation; initially only the supplied task
brief was untracked.

## Brief items

| Item | Status | Actual run evidence |
| --- | --- | --- |
| Replay without rewriting queued output | done | Final dispatch strict passes: 17 scenarios / 19 controls. Purchase ACK flags byte 8 remains 3; retained resume is 27 exact packets. Rewritten-ACK, stale-template, wrong-mission and missing-status-dump controls are caught. |
| One message router, wire order and batching equivalence | done | Batch, single-packet and advancing-tick/publication tapes each emit the same six causal packets and equal production C#. Second-pass and lost-correction-cookie compiled controls are caught. Original ten real TCP/tick scenarios also pass. |
| Expired reconnect seat cleanup | done | C# = Rust: eight departure packets, LinkDead reason 9, matching seats/leaders/owner/cookies; subsequent sweep emits nothing. Expired-seat-kept compiled control is caught. Independent H57 strict check also passes. |
| Ledger and glossary | done | Classifier reports 20 paths outside the watched set. Seven classified RS-F11 ledger rows: `PENDING`, LF, 11 fields, empty implemented SHA. Glossary: 1,971 paths checked; six parity rows validate. |
| Required verification | not done | All brief checks except full process strict completed successfully. Strict stopped within the time cap after `PROCESS_PRODUCTION_WORLD_PASS`; Fast also remains red. |
| Repository gates fully green | not done | Fast: seven assertion failures, seven missing coverage cases and one timing offender. No thresholds, quarantine rules or C# tests changed. |

## Implementation and sources

`server/process.rs` unpacks one frame and routes each message once. Host handlers
and live commands now interleave in wire order. The logical connection identity
is resolved for each message, including after a retained-seat bind. Packet-local
scripted echo state survives between messages. Native:
`FedSrv/FedSrv.CPP:4830-4864`; C#: `Server.Dispatch.cs:26-55,420-537`.

A resume creates an owned replay list for its selected mission, projects its live inventory/cluster and
complete known-ship status dump, then appends it once. No replay helper receives
`process.out`. H61 supplies the full status dump, including the canonical
own-side detection/boarding fields; a replay-only model supports fixtures with
periodic output disabled. Native: `FedSrv/fsmission.cpp:3943-3974,4122-4250,4303-4323`,
`FedSrv/fsship.cpp:237-335`; C#: `Server.ReconnectGrace.cs:327-353`,
`Server.Lobby.cs:5269-5278`, `Server.ShipStatusGate.cs:136-185,407-472`.
Reconnect grace itself is C# port policy.

Successful purchases preserve the original ACK/launch flags and publish the final
`LOADOUT_CHANGE(96)` after launch and before the following message. The owner and
known same-side audience use H63's existing teammate-export receipt. H49 reports
successful purchase separately from its launch flag; its purchase rules are
unchanged. Native: `FedSrv/FedSrv.CPP:6153-6256`, `FedSrv/fsship.cpp:694-735`;
C#: `Server.ShipCommands.cs:3038,3150-3191`, `Ship.cs:412-429`,
`Server.Combat.cs:523-611`. Pose correction also commits its cookie to H51 before
the next message: native `FedSrv/fsship.h:313-321`, `FedSrv/fsship.cpp:1173-1223`;
C#: `Server.Dispatch.cs:500-520,2579-2739`, `Server.cs:412-425`.

Expiry delivers H57's `advance` packets and tests the ship's `alive` state rather
than map membership. It clears H53/H54 membership, tokens, readiness and output
state without sending duplicate departure announcements. Disconnect uses existing
native reasons `QSR_QUIT=8` / `QSR_LINKDEAD=9`; parked/retired output subjects also
lose their discovery receipts. Native: `Inc/Messages.h:797-798`,
`FedSrv/FedSrv.CPP:4549-4566`, `FedSrv/fsmission.cpp:848-1099,4303-4323`;
C#: `Server.ReconnectGrace.cs:370-392`, `Server.Lifecycle.cs:2331-2341,2470,2567-2640`.

These six rules and their reachability are recorded in
`docs/parity/rs-f11-dispatch-order.csv`. The scorecard correctly awards no
production headline credit to these test-only rows.

## Focused proof

`process_order.rs` is a library test module reaching the private production
`Process` router, with the same H51 host projection as `Process::run`.
`DispatchOrder.cs` invokes the unchanged production C# datagram/capture seam;
only fixture setup is synthetic. The Rust tape additionally boots an unbound
secondary world; every selected-mission C# observation must remain unchanged.
No production C# or runtime test API was added.

| C# = Rust tape | Exact causal packets | Evidence |
| --- | ---: | --- |
| purchase-batch | 6 | ACK flags byte 8 = 3; ACK/launch/96/ready ordering |
| purchase-single | 6 | Entire observation equals batch |
| purchase-ticks | 6 | Advancing simulation ticks and publication freezes; entire observation equals batch |
| purchase-visible-teammate | 7 | H63 audience receipt admits the known teammate |
| correction-cookie | 1 | Raw SHIP_RESET and final cookie agree |
| retained-resume | 27 | Live loadout/cluster plus full current status dump |
| expired-seat | 8 | Seat removal, native departure reason, quiet second sweep |

All packets, recipients, seats, leaders, owner, parked count and cookies are
compared. The only wire normalization is the existing SET_CLUSTER and SHIP_STATUS
clock fields with verified/rebuilt CRC; resumed physical connection 51 maps to
logical 41 in recipient metadata. No output family is removed or reordered.
The focused tapes disable periodic mission updates; the original ten real
TCP/tick scenarios continue to exercise periodic output.

| Compiled control | Detected difference |
| --- | --- |
| queued-ack-rewritten | `purchase-batch packets[0].hex.bytes[8]` |
| resume-template-replayed | `retained-resume packets[20].hex.bytes[13]` |
| second-live-dispatch | `purchase-batch packets[2].hex.bytes[0]` |
| resume-status-dump-lost | `retained-resume packets[24].hex.bytes[0]` |
| resume-wrong-mission | `retained-resume packets[24].hex.bytes[0]` |
| correction-cookie-lost | `correction-cookie cookies[0][1]` |
| expired-seat-kept | `expired-seat cookies[0][0]` |

The new `goldens/dispatch-order.json` is generated from C# only after positive
comparisons and compiled controls pass. Every original process golden remains
byte-identical. Only this oracle's private source receipt is refreshed; no shared
source or another oracle's manifest was changed.

## Actual verification

Logs are under `.scratch/rs-f11/logs/`. Rust runs use the installed toolchain,
`CARGO_HOME=/tmp/rs-h69-cargo` and `TMPDIR=/tmp`. Artwork is
`ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork`. Managed test executions acquire
`/tmp/allegiance-test-tiers.lock`; no entire oracle script is wrapped in `flock`.
The legacy resume/join runners use a temporary subprocess wrapper that locks
managed executions only, leaving builds outside the lock.

| Command / check | Actual result | Evidence file |
| --- | --- | --- |
| `cargo fmt --all --check` | exit 0, 13:24:00–13:24:03 -05:00 | `fmt-final.log`, `final-rust-gates.log` |
| `cargo clippy --all-targets -- -D warnings` | exit 0, 13:24:03–13:24:18 | `clippy-default-final.log` |
| `cargo clippy --all-features --all-targets -- -D warnings` | exit 0, 13:24:18–13:24:32 | `clippy-all-features-final.log` |
| New library regression alone, three times | 1 passed / 0 failed each, exit 0 each at 13:24:32 | `new-test-alone-{1,2,3}.log` |
| `cargo test --workspace --locked --no-fail-fast`, three times | exit 0 each; each run: 122 targets, 905 passed, 0 failed, 2 existing ignored. 13:24:32–13:28:13 / 13:28:13–13:31:22 / 13:31:22–13:34:07 | `cargo-workspace-final-{1,2,3}.log`, `final-rust-gates.log` |
| `dispatch.py --write` | exit 0, 12:24:10–12:27:27; `DISPATCH_PARITY_PASS scenarios=17 raw-order=exact controls=18` | `dispatch-write.log`, `dispatch-gates.log` |
| Initial `dispatch.py` strict (before mission guard) | exit 0, 12:27:27–12:34:13; 17 scenarios / 18 controls | `dispatch-strict.log` |
| Final `dispatch.py` strict | exit 0, 14:05:35–14:31:19; 17 scenarios, exact raw order, all 19 compiled controls caught, final private-source receipt matches | `dispatch-strict-final.log`, `dispatch-gates-final.log` |
| Full process `check.py --write` | exit 0, 13:24:00–14:05:04; all 19 child proofs; flight 130 s; rotation 150 s / C# self ×2; critical and migration bytes exact | `process-write.log`, `process-gates.log` |
| Full process `check.py` strict | **not done**; stopped within the four-hour cap; last complete child: `PROCESS_PRODUCTION_WORLD_PASS`. No mismatch was reported by the completed children. | `process-strict.log`, `process-gates.log`, `process-strict-capped.json` |
| Integration `check.py` default, three times | Final adapter: exit 0 each; 12/12 families, 11 equal, 1 existing finding, 0 errors; inventory SHA-256 identical in all three. | `integration-{1,2,3}.log`, `integration-gates.log` |
| Resume `check.py` strict | exit 0, 12:01:31–12:03:48; 65 rows / 69 packets / 12 scripts, both controls caught | `resume-strict.log` |
| Join `check.py` strict | exit 0, 12:08:47–12:10:23; 86 rows / 5,532 packets / 12 scripts, both controls caught | `join-strict.log` |
| Join `live.py` | exit 0, 12:10:23–12:10:25; 376 ordered join-sync frames, 20 IDs, byte-equal | `join-live.log` |
| Events `check.py` strict | exit 0, 12:10:25–12:13:07; 121 tapes, C# = Rust = golden | `events-strict.log` |
| Events `live.py` | exit 0, 12:13:07–12:13:29; 34 frames, two unchanged clients / two sides, all four flight/fire inputs audited | `events-live.log` |
| `dotnet build AllegianceCore.slnx` | exit 0; 0 warnings / 0 errors; 00:01:12.56 | `dotnet-build.log` |
| `tools/build-tools.sh` | exit 0; all 219 projects built, using temporary NuGet fallback described below | `build-tools-final.log` |
| `tools/run-tests.sh --tier fast` | **RED**: 17,755 executions, seven assertion failures, seven missing coverage cases, one timing offender; 803.0 s | `fast-tier.log`; `TestResults/tiers-20261212T164013.933101Z/summary.json` |
| Glossary / parity / diff hygiene | exit 0; 1,971 linked paths; six rows valid; `git diff --check` clean | `glossary-check.log`, `parity-check.log`, `worktree-hygiene.log` |

Final integration runs: 13:24:00–13:33:31, 13:33:31–13:45:12 and
13:45:12–13:47:38 -05:00 (including shared-lock waits). Earlier three defaults
also exited 0; their receipts are archived under `pre-mission-guard/`.
Finding inventory SHA-256 in all three final runs is
`7a7bb8954fd000788884b57cc0d8ed6f97836bca7c71505b7b53985993947828`.
The existing finding is `update-staging`, owner RS-H67/RS-H69,
`process.ready=false` / `process-not-ready`. This is not whole-server equality;
the complete results files also contain timing observations and are not claimed
bit-identical.

## Fast gate limitations

Fast remains red. Its assertion signatures are already described in
`docs/TEST_FLAKES.md`; no isolated reruns are claimed in this lane:

| Failure | Observed signature |
| --- | --- |
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct`, 1920/default Classic and Modern | Actual `C100F69A43C7A4E8` / `1093B39B5B9BA161`; expected `DEAF3D5912741439` / `28FB84F3BD41A188` (two failures; existing software-GL characterization) |
| `P1017BuyFlowLiveTests.Money_change_while_docked_flips_need_and_buy_Live` | Expected Muted, actual Worse |
| `BS1BenchmarkSharingTests.Timeout_retains_payload_and_retries_without_waiting_forever` | 5.494 s versus the existing 1.5–5 s range |
| `NaniteThreatBonusLiveTests.Threat_target_earns_2x_repair_credit_over_wire` | Bomber credit 0.000 not near 1.000 |
| `WarpTransitServerTests.ShipInsideWarp_GetsTransited_AndPeerSeesSectorChange` | Peer collection contains old-sector status only |
| `P864dTeamLobbyClientListLiveTests.A_lobby_player_requests_a_side_and_the_join_side_relay_moves_it_out_of_the_pool` | Relay collection missing moved ship |

`P999CivStrategyTests.Every_profile_is_reachable_in_catalog_and_actual_side_buy_gates(civ: 5)`
passed in 25.952 s, above this run's calibrated 16.541 s limit. This timing family
is also ledgered. The seven missing `BotFixRegressionTests` coverage cases are a
separate unresolved runner error, not claimed as ledgered:

- `P1104c_Collection_cost_includes_130_owner_fits_and_five_routes`
- `P700_GlobalRecallCannotDefendSectorWithoutFriendlyStation`
- `Gate_b_recent_ejects_can_substitute_for_live_pods_then_all_true_drops_once`
- `P831_Rearm_still_waits_inside_the_grace`
- `P832d_Side_intel_contains_only_wire_observed_artifacts_and_forgets_a_pickup`
- `P926_Intel_generation_detects_restart_without_resetting_for_late_joiners_or_repeated_samples`
- `P953_Recon_completes_enemy_sighting_and_raid_then_scouts_the_existing_rendezvous`

No C# tests, goldens, thresholds or quarantine rules were changed to alter these
results. The lane's full repository gate is therefore not green.

## Run repairs and scope audit

The first full process write passed all positive session comparisons, then stopped
at obsolete session compiled-control anchors. The second reached and passed the
12 positive automation comparisons, then stopped at another obsolete anchor.
`session_world.py` and `automation_world.py` reanchor the same dropped-ingress,
unsafe wire-rebind, NPC launch and NPC order mutations at the per-message entry
point. No production change was needed. All 16 world-control anchors referring
to changed source files match exactly once. Isolated session replay passed:
16 scenarios, 1,080 snapshots, all original controls caught. Isolated automation replay also passed:
12 scenarios, 1,380 snapshots, all 12 original controls caught. Comparisons and original references were not weakened
(`session-controls-reanchored.log`, `automation-controls-reanchored.log`,
`process-write-attempt{1,2}.log`).

The first dispatch write attempt had a pre-barrier periodic tick/chat race while
other builds were active. A second attempt reached all original comparisons but
exposed an import collision between the integration and process modules named
`check.py`. The new helper now loads the process clock contract by exact path.
The final quiet write/strict pair above passed with the original raw-order
comparisons (`dispatch-write-attempt{1,2}.log`).

The initial join strict run found no legacy scratch golden cache. The unchanged
join `--write` bootstrapped its ignored `.scratch/rs-h53-workspace/goldens` from
C#-equal results; strict and live then passed. No tracked H53 source/reference
was changed (`join-cache-bootstrap.log`).

The first standalone-tools run could not restore the existing shader dependency
into the read-only NuGet cache. Automatic approval rejected the requested
escalation before execution. A safe restore to a writable task cache passed
with 0 warnings/errors; the full 219-project retry used that directory as a
fallback (`shader-tool-retry.log`, `shader-fallback-check.log`). No dependency
or project declaration changed.

`classify_changes.py --from base/rs-f11 --to WORKTREE --audit-clean` reports
`no watched path changed (20 file(s) outside the watched set)`. The manual rule
classifications and audited outside-set row are owned by RS-F11, classified,
`PENDING`, LF, 11 fields and empty implemented SHA. No H57 accessor or shared
engine change was necessary.

Direct working-tree additions/new-file hygiene passed: no secret pattern,
personal email, absolute home path, private IP, excluded media path or new media.
The supplied preexisting brief is excluded from this audit and left untouched.
The commit-range publish guard cannot check uncommitted changes and was not
claimed as a working-tree check. Protected `rules/loss.rs`, `server/live/death.rs`,
Cargo files, production C# and native source remain unchanged. `#![forbid(unsafe_code)]`
remains; no dependency, runtime service/store/port/environment variable, HUD or
training change was introduced. HEAD still equals `base/rs-f11`.


Final review found that resume projection also needed the selected-mission guard
already used by normal publication. The third process write was deliberately
interrupted during rotation after its 130-second flight proof passed. The guard
was added at 13:21–13:24 -05:00; an unbound secondary Rust world now leaves all
seven selected-mission C# observations unchanged. Formatting, both Clippy modes,
the new test alone three times, all three Rust workspace repetitions, and three
integration defaults were rerun on this final adapter. All seven Rust mutation
controls pass, including `resume-wrong-mission` at packet 24
(`order-mission-guard.log`, `order-final-controls.log`).

Managed proofs queued behind the shared test lock during validation. Automatic
approval rejected read-only lock-owner inspection with `approval request failed`;
no unrelated process was stopped and the lock was not bypassed. Work resumed as
the queue advanced. The optional quiet Fast repeat was omitted to prioritize
required final-adapter checks within the four-hour cap; the required Fast run
above is complete and remains red.

The final full process strict run did not complete within the four-hour cap.
Its completed child proofs reported no mismatch; its full write run passed on
this same adapter. Final dispatch strict independently passed all 17 scenarios
and 19 compiled controls. Incomplete strict replay is not recorded as a pass.
