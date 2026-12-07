# RS-H29 — UDP scheduling and traversal

Codex lane; base and unchanged HEAD `13225cb45`, frozen C# oracle `85ec8623`.
Started **2026-12-07T02:11:53Z**; completed **2026-12-07T03:28:37Z**.
This report was created before implementation and kept current. Every clock is
UTC from `date`; item starts include the initial source/brief review and overlap.
Final measurement clocks are also retained in the machine-readable receipts.
The five-hour cap is respected. No commits, pushes, stashes or staged changes.

All eight brief items are implemented and exercised. Rust/build/oracle gates
pass. **Fast remains red** on six existing assertion signatures and six duration
overruns; the four non-image failed methods pass 3/3 fresh isolated processes.
`cargo-deny` is unavailable; no dependency, feature or lockfile changed.

## Brief items

| Item | Status | Start UTC | End UTC | Actual run evidence |
| --- | --- | --- | --- | --- |
| 1. Scheduling | done | 2026-12-07T02:11:53Z | 2026-12-07T03:24:09Z | Selective ACKs; RTT/Karn; retry/recovery; guaranteed/unreliable lanes; pacing, expiry, client timers and bounded heap. 8 behavior tests + 1 isolated allocation target pass 3×; 184 workspace tests pass 3×. |
| 2. Traversal | done | 2026-12-07T02:11:53Z | 2026-12-07T03:24:09Z | STUN IPv4/v6, transaction/attribute refusals, observation receipts, mapping changes, discovery timeout, concurrent probes, fractional expiry and give-up/cancellation paths; original NAT-client orchestration runs. |
| 3. Dual transport fallback | done | 2026-12-07T02:11:53Z | 2026-12-07T03:24:09Z | Original factory exception/port/cancellation decisions; real UDP-timeout→TCP exchange; colliding full-width TCP/UDP inner IDs retain distinct H27 outer identities. |
| 4. Differential and packet/ACK trace | done | 2026-12-07T02:11:53Z | 2026-12-07T03:24:09Z | **55 scripts / 1626 per-step dumps** byte-equal to independent live C# copies and saved goldens; three final strict passes. Readable loss/reorder trace published. |
| 5. Real sockets | done | 2026-12-07T02:11:53Z | 2026-12-07T03:24:09Z | Unchanged Core UDP client through an external lossy/reordering/duplicating relay; ACK loss and retransmission both directions; zero outstanding debt. Unchanged factory waits its full ≥3000 ms handshake bound, then real TCP greeting/data in both directions. |
| 6. Negative controls | done | 2026-12-07T02:11:53Z | 2026-12-07T03:24:09Z | Compiled source mutants: wrong backoff at step 4 / host / nextDue; wrong ACK bit at step 6 / client / ACK ID bit 0. |
| 7. Performance note | done | 2026-12-07T02:11:53Z | 2026-12-07T03:24:18Z | Five fresh Release samples per 1/256-peer cell; packet/hash/deadline/debt equality; zero Rust allocation requests/bytes; separate 4096-byte sensitivity control. |
| 8. Ledger and glossary | done | 2026-12-07T02:11:53Z | 2026-12-07T03:28:37Z | Glossary; 21 validated test-only parity rows; 10 classified additions plus classifier audit row, all PENDING / RS-H29; source hashes, ownership, CSV, whitespace and expanded-gzip content checks pass. |

## Independent proof and implementation

The [oracle README](../../tools/rs-udp-oracle/schedule/README.md) documents commands,
external instrumentation, canonical fields, ownership and measurement scope.
The [validation receipt](RS_H29_UDP_VALIDATION.json) retains actual command clocks,
exit codes, output, Fast details and all isolation outcomes. The
[readable packet/ACK trace](../../tests/Allegiance.Server.Rust.Tests/fixtures/udp-schedule/loss-reorder.trace.md)
shows selective ACK loss, delayed/reordered delivery, duplication, retries and
final convergence; the mirrored script reverses sender/receiver roles.

Final strict output, reproduced in three fresh passes:

```text
unchanged C# lossy UDP loopback: loss/reorder/duplication/ACK loss; both directions retransmit and converge to zero flight
unchanged C# TransportFactory fallback: UDP handshake timeout -> real TCP greeting and bidirectional exact bytes
negative control wrong-backoff-step: step 4, peer host, field step.state.host.nextDue
negative control wrong-ack-bit: step 6, peer client, field datagrams[0].ackIds[0].bit0
H29 independent UDP scheduling oracle clean: 55 scripts / 1626 steps
```

The separate child oracle generates renamed copies at each build from the live
UDP partials, STUN, NAT client and factory. All twelve primary C# files were
checked byte for byte against `85ec8623`. Only external clocks, entropy, socket
results, drop observations, worker execution and delay/timeout completion are
tapped; exact anchors fail closed. Original method bodies compute expected
ACKs, backoff, queue ownership, deadlines, telemetry and traversal. Synthetic
HTTP responses exercise the original NAT-client orchestration. Real peers use
the referenced **unchanged production Core types**, with public send/join APIs.
Reflection only observes the UDP client's final outstanding bytes.

The checker compares complete regenerated C# canonical bytes, Rust canonical
bytes and saved goldens, then source/input/control hashes. Goldens use
deterministic gzip to keep evidence small; Rust's in-process tests separately
compare full canonical-output SHA-256 values. Datagram bytes are literal,
including selective ACK varints. Retained large buffers have full SHA-256 plus
size/bitmap/clock/ownership fields; small buffers also retain literal bytes.
The source mutants compile in disposable scratch copies and must identify the
first differing step, peer and field. No real source or lockfile is mutated.

`net/udp_schedule` has one IO owner: reusable frame/Sent/fragment storage,
.NET slot-order enumeration, fixed packet scratch and an explicit-clock
quaternary deadline heap. It implements source behavior, including quirks:
failed originals retain congestion debt; failed retries advance LastSent;
failed pings wait a whole keepalive interval; ACKs precede record processing;
Karn suppresses retry RTT samples; best-effort pending frames expire strictly
past 500 ms. C# has **no retry-attempt cap**: RTO is bounded at 3000 ms, window
at 2–256 MTUs, and idle/close/queue policy supplies the actual lifetime bounds.
A responsive peer may retain reliable work indefinitely. No new retry limit
was invented. Client service retains the 200 ms hello/confirm cadence and
reserves ordered greeting sequence zero before application sends.

The STUN subset matches size/alignment/attribute/transaction/XOR-address checks
and receipt shape, including refusal of amplification. Discovery makes four
500 ms attempts; the fourth original WaitAsync timeout supplies the observed
`The operation has timed out.` message. Probes preserve exact Guid byte order,
32-introduction admission, 25 requests at 100 ms, at least five requests after
receipt, 32 replies, endpoint/secret authorization and exact expiry boundaries.
Stable discovery requires matching mappings and a primary receipt. Direct-path
failures, missing/invalid introductions, closed sockets, family mismatch and
join IO/timeout/socket/cancellation outcomes follow the original C# paths.
Internet joins never silently fall back; established loss belongs to reconnect.
DNS/HTTP/socket execution remains with the IO owner, outside the simulation tick.

An additive `Host.synchronize_scheduled_peer` keeps H28 admission publication,
activity and retirement synchronized after scheduler handoff, without a second
ACK, close or callback. The real loopback and a dedicated test exercise it.
The original H28 oracle still passes **91 scripts / 614 steps**, its unchanged
peer and both mutants. Its old goldens/control receipts did not change; only
two manifest source hashes changed (the additive Host API and parent csproj).
The parent oracle excludes the child project's recursive Compile glob and
explicitly builds that child, so the normal tools sweep covers both programs.

Native references checked on the read-only source: `_Utility/Messages.cpp:558-563`
(guaranteed/nonsequential intent and 500 ms), `:666-674` (ignored send HRESULT),
and `Inc/messagecore.h:45` (DWORD identity). ADU2 scheduling, NAT and fallback
are C# port infrastructure. All 21 parity rows are **test-only**, with zero
production gameplay credit. No worker service, application handler or runnable
production backend is added. H26 owns deliveries retained beyond a callback;
H27 owns opaque outer identity. No client, wire or WebSocket source changed.

## Performance observations

Final measurement: **2026-12-07T03:24:14Z–2026-12-07T03:24:18Z**. Five fresh processes per cell,
1000 warm operations per peer and 100,000 measured operations per process.
Each operation enqueues a copied 20-byte ordered payload, runs original Tick
and PeerNextDue, then receives a selective ACK after an explicit 20 ms sample.
The 256-peer cell round-robins a warmed cohort. Totals, final wire hash, deadline
sum and zero flight match C# in every sample. Source/binary hashes, toolchains,
affinity, raw samples and flags are in the [performance receipt](RS_H29_UDP_PERFORMANCE.json).

| Peers | Rust median ns/datagram | C# median ns/datagram | Rust requested B/datagram | C# managed B/datagram |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 93.52 | 270.66 | 0 | 320 |
| 256 | 95.48 | 248.80 | 0 | 320 |

All **1,000,000 measured Rust operations** record zero allocation requests and
zero requested bytes. The independent sensitivity control records one request
for 4096 bytes. The isolated test also covers retry/supersession and a sliding
256-datagram flight window. That window initially found seed-dependent hash
index growth; the fix reserves headroom only on a new high-water count, allowing
steady deletion churn to rehash in retained storage. Five fresh allocation-test
processes and all final three target/workspace sweeps pass after that fix.
Idle cached payload capacity is capped at MaxBufferedBytes; metadata follows
admitted high-water counts (C# has no separate zero-length-frame slot cap).
New shapes/peaks and diagnostics may allocate; this is not an RSS claim.

Rust uses pinned portable Release thin LTO and the system allocator; C# uses
Release with tiered compilation disabled. C# includes its normal managed
allocation/GC; Rust reuses owner storage. Socket IO, clock syscalls, JSON,
reflection and hashing are excluded. Final samples ran after other task gates
and isolations under the shared lock. These shared-host microbenchmarks have
no speed threshold, whole-server speedup, p99-latency or rig/VPS qualification claim.

## Verification

| Gate | Actual final result |
| --- | --- |
| `cargo fmt --check` | pass |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | pass |
| New Rust targets, 3× alone | 8 behavior tests + 1 allocation test, 9/9 each |
| `cargo test --workspace --locked`, 3× with `TMPDIR=/tmp` | **184 passed / 0 failed / 2 existing ignored doctests** each |
| `cargo deny --locked check` | attempted; `error: no such command: deny`; no dependency/feature/lockfile change |
| `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` | final pass, 0 warnings / 0 errors |
| `tools/build-tools.sh` | all 174 tools built; nested H29 child explicitly compiled |
| H06 bundle | public and mounted-private checks pass |
| H18–H23 IGC/catalog/maps/topology/population | 14 checks pass with mounted private corpus; 1144 public complete boots and 794 topology streams match |
| H20 CVH | 4 checks pass; 627 input/decode digests and 447 hull / 143 station entries match |
| H24 lifecycle | all 9 regenerated scripts byte-equal |
| Schema | four corpus files clean against shipped C# oracle; wire lane untouched |
| H25 TCP | final strict unchanged-peer/oracle/control check passes after rebuilding examples |
| H26 ingress / H27 output-mux | strict oracles, unchanged Bot and source mutants pass |
| H28 UDP | strict oracle / unchanged peer / mutants pass |
| H29 UDP scheduling | 55 scripts / 1626 steps; live peers and mutants; three strict final passes |
| Single Fast tier | red; disposition below |
| Glossary / parity / whitespace | pass; final classifier/hygiene checkpoint below |

.NET builds use `NuGetAudit=false` and task-local writable caches with the
existing package cache as read-only fallback. Oracle executions and .NET tests
hold the shared tier lock; no oracle check.py is wrapped in flock. The schema
checker uses its supported separately locking --dotnet wrapper. The initial
TCP no-build check encountered a missing example after clippy; final examples
were rebuilt after clippy and the complete TCP check passed. The first tools
sweep caught the child-project Compile glob; the corrected complete tools sweep
passed. No behavior assertion, duration limit or verification filter changed.
No C# production seam, training or HUD work was added.

## Fast disposition

The one requested Fast sweep ran **17,696 executions: 17,683 passed, 6 failed,
7 skipped**, in **673.1 s**. All nine infrastructure checks passed. Six executions
exceeded the unchanged **12.348 s** calibrated limit. Fast remains **red**.

| Failure | Actual observation | Fresh isolation |
| --- | --- | --- |
| Browser `P1075PackSchedulingTests.Visible_priority_overrides_offscreen_grace_and_shared_station_texture_downloads_once` | HTTP-handler-start timeout at line 36, 5 s | 3/3 pass |
| `NpcAutoLaunchLiveTests.Docked_npc_miner_auto_undocks_after_cooldown_then_mines` | ore 0 after undock | 3/3 pass |
| `BallotVotingLiveTests.Resign_passing_deactivates_the_side_and_ends_the_mission` | passed-ballot chat present; collection filter unmatched | 3/3 pass |
| `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` | unexpected ore receipts with fractions 228, 217 and 205 | 3/3 pass |
| P1091 1920/default Modern image | actual `1093B39B5B9BA161`, expected `28FB84F3BD41A188` | existing persistent software-GL characterization; not rerun |
| P1091 1920/default Classic image | actual `C100F69A43C7A4E8`, expected `DEAF3D5912741439` | existing persistent software-GL characterization; not rerun |

All four non-image signatures were already ledgered; all twelve fresh method
processes pass with artwork under the shared lock. The two image hashes match
prior characterization. This does not make the full Fast tier green. Exact
failures, six timings and isolation outcomes are appended to
[TEST_FLAKES.md](../TEST_FLAKES.md) and retained in the validation receipt.
No second Fast sweep ran; runtime causes were not reinvestigated in this
transport-only task. Initial Rust sweeps overlapped part of Fast; final acceptance
and measurements ran afterward.

## Ledger and repository hygiene

The required classifier ran after all public artifact paths existed:

```sh
python3 tools/rs-oracle/classify_changes.py --from 13225cb4 --to WORKTREE --audit-clean
```

Actual output: `no watched path changed (213 file(s) outside the watched set)`
with commit **PENDING**, impact **none**. Its audit row is assigned to **RS-H29**,
following ten manually classified transport/proof/documentation rows. All eleven
rows use PENDING / RS-H29 and pending Claude review. The original ledger byte
prefix is preserved; every appended row has eleven CSV fields with comma-bearing
fields quoted. All baseline ledger rows also validate. Parity CSV is LF-only;
glossary and ledger edits are additive.

Final content checks expand gzip before scanning. New public task artifacts are
below **0.7 MB**, within the 2 MB cap. No secret patterns, personal emails,
absolute home paths, real private endpoints, private decoded game data or media
were added. Only synthetic documentation-range, loopback and explicit invalid
link-local test inputs are used. Raw logs, caches, TRX and temporary mutants stay
in ignored task scratch. Final source/input hashes and performance source/binary
hashes match the working tree. The supplied untracked brief remains untouched.

HEAD remains `13225cb45`; the index is unchanged. No commits, pushes or stashes
occurred. No dependency, feature, lockfile, service, store, production port,
operator environment setting or backend entrypoint changed. The only H28 code
edit is the additive scheduler handoff method. No C# production source/seam,
client, wire, WebSocket, journal/replay, checkpoint, diff, state or tape source
changed. No deployment change is needed. All requested work remains reviewable
in the working tree.
