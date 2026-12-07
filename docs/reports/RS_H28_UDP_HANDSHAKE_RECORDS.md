# RS-H28 — UDP handshake and records

Codex lane; base `0fc94701` (HEAD remains `0fc947017`), frozen C# oracle
`85ec8623`. Started **2026-12-07T00:12:53Z**; completed **2026-12-07T01:22:25Z**.
Created before implementation and kept current. All clocks are UTC from `date`.
Starts include the initial brief/source review; workstreams overlap. Ends are
acceptance checkpoints after the cited runs. The five-hour cap was respected.
No commits, pushes, stashes or staged changes. All changes remain in the working tree.

All seven implementation items are complete. Rust, solution/tools and all oracle
checks pass. The full Fast gate is **red**; its exact disposition appears below.
`cargo-deny` is unavailable; no dependency, feature or lockfile changed.

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Handshake | done | 2026-12-07T00:12:53Z | 2026-12-07T01:08:55Z | Host/client challenge-confirm, scoped admission, OS/proof entropy, silent refusals and greeting reservation; 91-script differential and 34 C# UDP tests ×3. |
| 2. Records | done | 2026-12-07T00:12:53Z | 2026-12-07T01:08:55Z | MTU 1200 / payload 1144; packing, split, reordered/duplicate/gapped assembly, expiry, receive/size/key/count caps; 9 frame tests + 1 allocation test ×3. |
| 3. Scripted differential | done | 2026-12-07T00:12:53Z | 2026-12-07T01:08:01Z | 91 scripts / 614 steps; independent C# production bodies; byte-exact dumps and pinned source/input/golden manifest; three strict regeneration passes. |
| 4. Unchanged C# UDP peer | done | 2026-12-07T00:12:53Z | 2026-12-07T01:08:01Z | Real loopback sockets; all four handshake kinds, actual-endpoint BCL cookie, nonce and packed record fields both directions; literal delivered bytes. |
| 5. Negative controls | done | 2026-12-07T00:12:53Z | 2026-12-07T01:08:01Z | Compiled source mutants: step 0 / endpoint / cookie byte 0; step 4 / peer 1 / assembly data SHA-256. |
| 6. Performance | done | 2026-12-07T00:12:53Z | 2026-12-07T01:04:26Z | Five fresh Release samples per workload; input/output hashes and delivery counts match; 0 warmed Rust requests/bytes; 4096-byte sensitivity control. |
| 7. Ledger and glossary | done | 2026-12-07T00:41:32Z | 2026-12-07T01:22:25Z | Glossary; 15 validated test-only parity rows; 9 classified additions plus classifier audit row, all PENDING / owner RS-H28; hygiene passes. |

## Independent execution and run output

The [oracle README](../../tools/rs-udp-oracle/README.md) documents reproducible
commands, instrumentation, canonical fields, ownership and measurement scope.
The [validation receipt](RS_H28_UDP_VALIDATION.json) retains real command clocks,
exit codes and actual output. Public scripts/goldens and the source manifest
are under `tests/Allegiance.Server.Rust.Tests/fixtures/udp/`.

Final strict output (the full checker passed three fresh times):

```text
unchanged C# UDP loopback: challenge/confirm, BCL cookie, packed records both directions byte-equal
negative control wrong-cookie-byte: step 0, peer [::ffff:127.0.0.1]:41000, field datagrams[0].cookie[0]
negative control wrong-fragment-offset: step 4, peer 1, field step.state.peers[0].assemblies[0].data.sha256
H28 independent UDP oracle clean: 91 scripts / 614 steps
```

The mutation checker builds changed Rust source in disposable scratch workspaces.
It never changes the real module or lockfile. The offset mutant copies fragment
one one byte early; the first altered live buffer is identified before delivery.
Diagnostic buffers use length/SHA-256 and literal bytes up to 32 bytes; live
reservation, bitmap, remaining count, flags and clocks are dumped at every step.
Client transition rows independently observe C#'s resend-clock reset, including
repeated challenges. Handshake silence remains silence; no refusal reason is invented.

## Final code and proof scope


`net/udp_frame.rs` implements stateless host admission, the client handshake
transition, explicit clocks and injectable entropy, received packet framing,
control framing and peer lifecycle refusal. `udp_frame/records.rs` implements
bounded varints, caller-owned MTU packing and reusable assembly storage.
`cookie.rs` adapts the existing safe FIPS 180-4 compression to fixed stack
buffers for the C# HMAC cookie. No crate, feature or lockfile change.

The host allocates a peer only after confirming a current/previous-bucket,
endpoint-bound cookie. Handshake refusals are silent where C# is silent.
Existing endpoints bypass the introduction gate. A confirm-ready result lets
H29 reset the client's resend clock, including repeated valid challenges.
The greeting is owned and reserved at ordered sequence zero before the token
is published. The host publishes only after that greeting arrives. Full-width
keys/sequences, all exact refusal strings and disconnect categories match C#.

This is an IO-owner library and proof, with no production listener startup,
worker service, simulation handler or runnable backend. H29 owns ACK/retry
clocks, pacing, traversal/NAT and transport integration. The framing layer
exposes ready/ACK/retained events, preserves failed-send ACK state and does not
run IO on the sim tick. Borrowed deliveries must be retained through H26's
normal ownership boundary if they outlive the callback.

Logical reassembly admission exactly matches C#: host 64 KiB/frame and
512 KiB/256 assemblies; client 16 MiB/frame and 32 MiB/256 assemblies; 256 keys
and a 4096 inclusive ordered gap. Initial reservation is the arrived fragment's
end, followed by doubled growth clamped to declared size. Duplicates do not
refresh progress. Completed ordered frames behind a gap also expire, matching
C#'s scan. Best-effort expiry is strict >500 ms from creation; reliable expiry
is strict >5000 ms from last new fragment.

Rust reuses released vectors after callback borrows end. Idle payload capacity
is bounded by the receive byte cap and 256 cached objects. Live-capacity
accounting is O(1); a separate reuse budget prevents unbounded large-to-small
retention. Logical C# charges exclude allocator capacity. Conservative actual
retained payload capacity is bounded by five times the byte cap plus Vec
rounding/metadata, and a churn test checks that bound. This cache cost is
explicit; it is not an RSS or strict 512 KiB physical-heap claim. Joins, new
shapes/concurrent peaks and diagnostic dumps can allocate.

The six original C# UDP partials were checked byte for byte against `85ec8623`.
Only ignored, renamed proof copies receive clock/entropy/socket/drop taps.
Their original handshake/record/reassembly bodies provide independent expected
values. The source manifest also pins the copied profiling dependency and
transport contracts. The real loopback invokes the referenced, unchanged Core
`UdpTransport`, with its existing nonce route/pacing test surfaces only.

Native `_Utility/Messages.cpp:558-563` supplies guaranteed/nonsequential intent
and the 500 ms lifetime; `:666-674` discards the send HRESULT. ADU2 cookies,
framing, receive limits and the reliable timeout are C# port infrastructure.
The 15 parity rows are test-only and earn no production gameplay credit.

Shared-ledger hygiene checks preserve the baseline byte prefix and validate
only appended RS-H28 rows. Three pre-existing shifted CSV rows (baseline
positions 222, 224 and 228) remain unchanged under the additive-only instruction.

## Performance observations

Five fresh processes per cell, 1000 warm operations and 20,000 measured operations
per process. `pack8` writes eight eligible 20-byte records; `unpack8` decodes and
delivers eight 20-byte stream records; `reassembly4` receives a 2500-byte frame
at fragment indices 2, 2, 0, 1, including a duplicate. Inputs/nodes are prepared
outside timing. C# executes its original record methods and normal callback
queue/drain locks; Rust uses borrowed synchronous delivery. IO, packet admission,
token/ACK parsing, scheduling, JSON, reflection and hashes are excluded.

| Workload | Rust median ns/datagram | C# median ns/datagram | Rust requested B/datagram | C# managed B/datagram |
| --- | ---: | ---: | ---: | ---: |
| pack8 | 50.27 | 130.76 | 0 | 0 |
| unpack8 | 816.46 | 960.29 | 0 | 2176 |
| reassembly4 | 110.10 | 140.72 | 0 | 688 |

Every measured Rust region records **0 allocation requests / 0 requested bytes**.
The independent sensitivity control records **1 request / 4096 bytes**. Prepared
input and packed-output hashes, delivered byte counts and final reservations
match C# in every sample. The [raw performance receipt](RS_H28_UDP_PERFORMANCE.json)
pins sources, binaries, toolchains, affinity and flags. Rust uses pinned portable
Release thin LTO and the system allocator; C# uses Release with tiered compilation
disabled. These are report-only microbenchmarks on a shared host, with no speed
threshold, whole-server speedup, RSS or production-latency claim.

## Verification

| Command or gate | Actual result |
| --- | --- |
| `cargo fmt --check` | pass on final code |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | pass on final code |
| New UDP targets, 3× alone | 9 protocol tests + 1 isolated allocation test, 10/10 each |
| `cargo test --workspace --locked`, 3× with `TMPDIR=/tmp` | 167 passed / 0 failed / 2 existing ignored doctests each final run |
| `cargo deny --locked check` | attempted; `error: no such command: deny`; no dependency/feature/lockfile change |
| `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` | 0 warnings / 0 errors |
| `tools/build-tools.sh` | all 174 tool projects built |
| H06 bundle | public and mounted-private checks pass |
| H18–H23 IGC/catalog/maps/topology/population | 14 checks pass; public and mounted-private byte/hash equality |
| H20 CVH | 4 checks pass; 627 private input/decode digests; 447 hull / 143 station geometry entries match |
| H24 lifecycle | 9 scripts regenerated; every canonical C#/Rust byte matches |
| Schema | 4 corpus files match shipped C# oracle; wire lane untouched |
| H25 TCP | strict loopback/oracle and unchanged Bot proof pass |
| H26 ingress | strict ordered ingress oracle and mutations pass |
| H27 output/mux | strict output/mux oracle and mutations pass |
| H28 UDP | 91 scripts / 614 steps, unchanged peer and both source mutants; 3 strict passes |
| C# P895/P895b UDP classes, 3× alone | 34 passed / 0 failed / 0 skipped each |
| Single Fast tier | red; assertion/timing results below |
| Glossary / parity / whitespace / content checks | pass; 15 parity rows are test-only |

.NET builds used `NuGetAudit=false` and task-local writable caches with the
existing read-only package cache as fallback. The solution used the explicit
property; the standalone tools inherited the same MSBuild property. No package
changed. All .NET test runs and oracle measurements held the shared tier lock.
No oracle `check.py` was wrapped in flock. The existing schema checker used its
`--dotnet` option with a task-local wrapper that locks each .NET invocation.
Final Rust gates were repeated after exposing the handshake transition result;
both the earlier and final complete workspace sweeps passed. Sources are frozen
in the final manifests and performance receipt. No training or HUD code changed.

## Fast disposition

The single requested Fast run completed **17,696 executions: 17,683 passed, 6 failed, 7 skipped**, in **676.7 s**. Coverage and all nine infrastructure checks pass. Fast remains **red**.

Ten executions exceeded the unchanged calibrated **11.538 s** limit: nine assertion-passing cases and the failed miner-cycle case. No assertion, test filter, calibration or duration limit was changed.

| Initial failure | Actual observation | Fresh isolation |
| --- | --- | --- |
| `P590PodRescueTests.Proactive_assignment_diverts_nearest_idle_diverter_and_rescues` | proactively-assigned diverter did not rescue the pod | 3/3 pass |
| `P761bCommandRelayTests.QueuedStationGoto_KeepsOwnTarget_AndRelaysTheStationToTheTeammate` | Assert.Equal() Failure: Strings differ                ↓ (pos 4) Expected: "goto Garrison" Actual:   "goto" | 3/3 pass |
| `MinerDecisionCycleLiveTests.Idle_npc_repeats_mine_sell_cycle_indefinitely_after_first_sell` | cycle 1: miner should have begun mining (sells so far 0) | 3/3 pass |
| `Hud12bReviewFixTests.Chat_line_truncation_matches_the_native_clip_and_is_cached_per_source_and_width` | cached chat truncation allocated 7208 B over 10,000 frames | 3/3 pass |
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct (1920/default Modern)` | 1093B39B5B9BA161 vs 28FB84F3BD41A188 | Existing persistent software-GL characterization; not rerun |
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct (1920/default Classic)` | C100F69A43C7A4E8 vs DEAF3D5912741439 | Existing persistent software-GL characterization; not rerun |

The chat-allocation, miner-cycle, pod-rescue and command-relay failures match previously documented families in [TEST_FLAKES.md](../TEST_FLAKES.md); each passes all three fresh isolated processes with artwork under the shared lock. The two image hashes match their prior persistent characterization. These isolated passes do not make the full Fast gate green. Causes were not re-investigated in this transport-only task.

| Timing offender | Actual seconds |
| --- | ---: |
| `Allegiance.ClientCore.Tests.SC2NaniteSupportTests.Support_selection_obeys_research_dock_budget_and_mounts(civ: 25)` | 12.298 |
| `Allegiance.ClientCore.Tests.P942ResearchCommanderTests.Generated_commander_funds_buyable_research_before_optional_production(civ: 5)` | 11.981 |
| `Allegiance.ClientCore.Tests.P796VariedLoadoutTests.Varied_equips_every_legal_hull_and_part_of_the_role_over_many_purchases(civ: 35)` | 14.676 |
| `Allegiance.ClientCore.Tests.SC2NaniteSupportTests.Support_selection_obeys_research_dock_budget_and_mounts(civ: 3)` | 11.645 |
| `Allegiance.ClientCore.Tests.P814GunnerTests.P814b_TurretCarrier_pref_keeps_or_beats_the_Best_hulls_turret_seats` | 19.720 |
| `Allegiance.ClientCore.Tests.P832bProsperityTests.No_goal_decision_trace_matches_dispatch_base` | 12.024 |
| `Allegiance.Core.Tests.P999CivStrategyTests.Every_profile_is_reachable_in_catalog_and_actual_side_buy_gates(civ: 5)` | 15.153 |
| `Allegiance.Core.Tests.P1000CivProfileTests.Every_loaded_civ_has_immutable_specs_and_legal_routes(civ: 3)` | 16.082 |
| `Allegiance.Core.Tests.P750NativeAsteroidTypesTests.Research_showcase_rocks_carry_native_models_and_no_rock_names` | 12.051 |
| `Allegiance.Core.Tests.MinerDecisionCycleLiveTests.Idle_npc_repeats_mine_sell_cycle_indefinitely_after_first_sell` | 46.979 |

## Ledger and repository hygiene

The exact required classifier was run after the final worktree changes:

```sh
python3 tools/rs-oracle/classify_changes.py --from 0fc94701 --to WORKTREE --audit-clean
```

Actual audit output: `no watched path changed (214 file(s) outside the watched set)` (impact `none`, commit `PENDING`).
That audit row is assigned to **RS-H28**, alongside nine manually classified
transport/proof/documentation rows. All ten use **PENDING**, with Claude review
pending. Shared glossary and ledger changes are additive. The original three
shifted ledger rows are preserved as documented above; all new rows have the
correct 11 fields. The parity CSV uses LF line endings.

Worktree content checks found no secrets, personal emails, absolute home paths,
private addresses or new media. All newly added proof sources, fixtures and
reports together are below **2 MB**. Raw logs, caches and temporary mutants stay
in ignored task scratch; private decoded data/media was not added. No C#
production source or seam, client, wire, WebSocket, journal/replay, checkpoint,
state or tape source changed. Cargo.toml gains only the two owned test blocks.
No service, production port, operator setting, dependency or backend entrypoint
was added. The supplied untracked brief remains untouched. HEAD and the index
are unchanged; no commit, push or stash occurred.
