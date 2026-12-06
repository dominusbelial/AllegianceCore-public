# RS-H27 — TCP output and transport mux

Codex lane; base `19ffd4a3`, C# oracle `85ec8623`. No commits, pushes, stashes
or staged changes. Started **2026-12-06T20:48:26Z**; final receipt **2026-12-06T21:27:47Z**.
The report was created before implementation and kept current. All clocks below
are UTC from `date`; starts are recorded workstream checkpoints, which overlap.

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Writer | done | 2026-12-06T20:48:26Z | 2026-12-06T21:12:54Z | Shared frame pool, ordered/keyed/park lanes, both modes, bounded gather, partial offsets, flush/close, exact reasons/high-water; 12 behavior + 1 allocation tests pass 3× alone |
| 2. Mux | done | 2026-12-06T20:48:26Z | 2026-12-06T21:12:54Z | Full-width inner IDs, collision, duplicate cursor consumption, retirement/exhaustion and shared 256-recipient fan-out; independent mux goldens |
| 3. Scripted writer differential | done | 2026-12-06T20:54:14Z | 2026-12-06T21:13:35Z | 102 scripts / 772 canonical per-step dumps; both modes, batch off/on; fresh independent production C# regeneration |
| 4. Real sockets and unchanged Bot | done | 2026-12-06T20:59:33Z | 2026-12-06T21:13:35Z | 100 real socket tapes; natural EAGAIN/neighbor/resumption test; four normal socket-writer Bot receive cells, each 92 exact bytes / 3 frames |
| 5. Negative controls | done | 2026-12-06T21:04:09Z | 2026-12-06T21:13:35Z | Actual compiled source mutants: lane order step 5 / connection 1 / offered bytes; offset step 1 / connection 1 / in-flight bytes |
| 6. Performance note | done | 2026-12-06T21:13:35Z | 2026-12-06T21:14:30Z | Five fresh Release samples per cell at 1/256 connections; real socket call probe; all warmed Rust requests/bytes 0/0; 4096-byte sensitivity control |
| 7. Ledger and glossary | done | 2026-12-06T21:06:23Z | 2026-12-06T21:27:47Z | Glossary and 12 parity rows validate; nine PENDING/RS-H27 rows; WORKTREE classifier and public scan pass |
| Verification | done | 2026-12-06T21:01:12Z | 2026-12-06T21:27:47Z | All required commands executed; Rust/build/oracles pass; Fast red and cargo-deny unavailable, as documented below |

## Implementation and scope

The library surface is `src/Allegiance.Server.Rust/src/net/writer.rs` and
`src/Allegiance.Server.Rust/src/net/mux.rs`. Cloneable producers enqueue without
IO; one writer owns completion. A socket callback runs outside the queue lock.
Immutable pooled frame leases survive concurrent enqueue, keyed replacement,
close and partial completion. Safe Rust remains enforced with
`#![forbid(unsafe_code)]`. No dependency, feature or lockfile changed; Cargo.toml
gains only the two owned test blocks.

No C# production seam or behavior, client, wire-lane source/test, schema corpus,
journal/replay/determinism path, service, port or environment setting changed.
This is the output library and test/oracle pump. No production listener startup,
fixed worker thread service, readiness runtime, handlers or runnable backend is
introduced. Existing H25 read and H26 ingress remain separate consumers; the IO
owner publishes departures through H26. Sole writer ownership can be partitioned
among IO workers. The caller serializes mux membership changes.

Pending priority is park → ordered → stream, preserving FIFO within each lane.
A later pending key replaces in place, including its guarantee and exact byte
charge. A promoted or gathered key is released immediately, so an in-flight
frame cannot be replaced. Already committed batch entries precede new pending
traffic. Gather limits are 32 segments and 16 KiB including the remaining head;
an oversized head is sent alone. Key-zero traffic is never pressure shed; only
oldest non-guaranteed stream entries can be removed. Replacement and reliable
parking reproduce C#'s specific shed-bypass branches.

Capacity excludes the remaining current head, includes reserved batch bytes,
and the instrumentation high-water includes all outstanding bytes. Entry maxima
also reproduce C#'s transient active gather segment count. Timed overflow and
no-progress tests retain the inclusive limits and human exemption; the absolute
32 MiB cap applies to every peer. The default soft cap is 8 MiB, overflow 5 s,
no-progress 30 s and human grace 60 s. Liveness checks run at enqueue, as in C#.

Pool sends use nonblocking vectored writes; legacy sends use blocking write-all.
`Writer::into_tcp` binds one owned socket and configures mode/timeout **once**,
including the C# 250 ms defensive pool send option and 10 s legacy default.
Would-block/zero retains all offsets. Unknown-progress timeouts close
`SendTimeout`; hard errors close `SendError`. The bound adapter shuts down its
socket and releases queues on Dead or owner drop. Custom sink owners observe
Dead and explicitly close/reap. Close-after-flush rejects later offers, finishes
pending partial/batch bytes, and closes `Shutdown`; its absolute fallback timer
is serviced by the IO owner. The tick never performs this IO or waits for flush.

Reusable slabs/nodes/key tables/batches retain observed high-water capacity.
Only unleased slabs can be mutated. `storage()` distinguishes retained capacity
from live leases; `trim_idle()` discards idle capacity without dropping work.
The allocation test covers both modes, both batching flags and 1/256 recipients,
including keyed replacement and shared fan-out. Joins, new peaks, diagnostics,
explicit trimming, kernel buffers and RSS are outside the steady allocation claim.

Mux IDs never encode listener bits. Identical uint32-max IDs on different
listeners get separate opaque outer IDs. Duplicate inner IDs reproduce C#'s
cursor increment before Dictionary.Add rejection. Departed outer IDs never recur;
uint32 exhaustion fails closed with ProtocolError. Unknown/stale route sends
are no-ops. C# mux has no fan-out method, and current EnqueueData copies into
per-peer pools. Rust's convenience fan-out preserves individual send order while
sharing a single immutable framed slab across all targets.

## Independent differential and socket proof

The [oracle README](../../tools/rs-output-oracle/README.md) provides reproduction
commands, canonical fields, clocks, ownership and measurement scope. It calls
unchanged production C# PeerSender and ServerTransportMux through their existing
public/reflection surfaces and fake-send hooks. No C# queue logic is transcribed.

Actual final-source regeneration output:

```text
102 scripts / 772 step dumps byte-equal in both modes, batch off/on
100 real loopback scripts with one-byte throttled readers byte-equal
negative control swapped-lane-order: step 5, connection 1, field row.calls[0].offered
negative control wrong-partial-offset: step 1, connection 1, field row.peers[0].inflightBytes
unchanged Bot pool batch=False: 92 outbound bytes / 3 frames equal to C#
unchanged Bot pool batch=True: 92 outbound bytes / 3 frames equal to C#
unchanged Bot legacy batch=False: 92 outbound bytes / 3 frames equal to C#
unchanged Bot legacy batch=True: 92 outbound bytes / 3 frames equal to C#
H27 independent TCP output/mux oracle clean
```

Each row records step/connection, each call's offered/written bytes and segment
lengths, pending lane order and exact frame bytes, queued/in-flight/outstanding
bytes, partial offset, offered/written totals, coalesced count, byte/entry
high-water, flush flag, reason, full-width routes and lifecycle/receive callbacks.
Canonical output is ordinal-key, two-space UTF-8 JSON with terminal LF.
Independent goldens and source/input/control hashes are pinned in
`tests/Allegiance.Server.Rust.Tests/fixtures/output/manifest.json`.

Scripts cover every boundary of a nine-byte frame, keyed replacement while a
partial is in flight, guaranteed behind keyed traffic, committed gather priority,
would-block/zero/error/timeout, flush during partial, empty/expired flush, stream
shedding, guarantee changes, park priority, all caps/human grace, fan-out and
full-width collisions/retirement/exhaustion. Rust also checks exact inclusive
liveness/time boundaries, 32-segment/16 KiB limits, concurrent close ownership,
owner-drop release and bound-socket flush EOF. All 12 behavior tests and the
allocation test pass 3× alone on the final implementation.

C# wall time is not virtualized. Stale/overflow cases set existing private
baselines well beyond their real thresholds. Flush expiry waits for the actual
100 ms test timer callback with a completion bound. Canonical rows contain no
wall timestamps or elapsed ages. Rust tests exact boundaries with injected time.

Real scripted loopbacks use a bounded acceptance adapter: accepted bytes cross
a real socket and one-byte readers validate every chunk. Would-block, timeout
and error actions are deliberately injected; this does not claim that the OS
naturally reproduces each exact scripted outcome. A separate Rust socket test
reaches natural EAGAIN with a 16 MiB stream and no reader, writes a healthy
neighbor on the same caller turn, then resumes against a throttled reader that
validates all headers/body bytes. Kernel-dependent partial offsets are not goldens.

The unchanged Bot proof uses the actual socket writers and a transparent
one-byte proxy. C# independently encodes LOGONACK and two PING packets. The Bot
receives identical 92-byte framed streams from both endpoints in all four cells,
and its existing WaitForAck decodes name `rs-h27-pilot`, ship 27, cookie 123 and
validated=true. Its normal automatic side request is forwarded; no handler is
installed. Synthetic fixtures have no credentials or private media.

The two controls compile actual source mutations in disposable scratch crates:
swapped lane selection and wrong offset advancement. Neither source tree,
wire lane, Cargo.lock nor Git index is mutated in place. Both controls identify
the requested first differing step, connection and field.

## Oracle and native reference reconciliation

ServerTransportMux and Bot are byte-identical to `85ec8623`. TcpTransport differs
only by the pre-existing 17-line RS-H05b BeginHostWithoutListener addition;
none of its output methods changed and this proof never invokes that seam.
Actual source hashes, rather than the short revision label alone, are pinned.

Mounted native sources were checked directly: `_Utility/Messages.cpp:549-563`
selects high-priority guaranteed/coalesced traffic and 500 ms best effort;
`FedSrv/FedSrv.CPP:4189-4195` sends ship-state updates best effort;
`FedSrv/FedSrv.CPP:5787-5801` forwards LOGOFF before deleting the player.
The mounted `Inc/messagecore.h:45` defines DPID as DWORD (the historical frozen
C# comments cite line 23, before added forward declarations). TCP outer framing,
queue caps, partial offsets, mux ID policy and flush timers are explicitly C#
port policies, with no invented DirectPlay equivalent. All 12 new parity rows
have test-only reachability and earn no production gameplay credit.

## Performance observations

Five fresh-process Release samples per cell. Each process warms 1000 ticks,
then measures 100000 ticks at one peer or 1000 ticks at 256 peers, with eight
ordered 20-byte bodies per peer per tick. Timed work covers framing, mux fan-out,
queueing and known-byte fake completion. Rust frames once for all recipients;
C# performs its real per-peer pooled copy. Bound C# delegates avoid reflection
in the hot region. JSON, IO, readiness polling, admissions, worker scheduling and
contention are excluded; these numbers are not full-server speedups.

| Connections | Mode | Batch flag | Rust median ns/frame | C# median ns/frame | Real socket calls / eight-frame batch | Rust allocation requests / bytes |
| ---: | --- | --- | ---: | ---: | ---: | ---: |
| 1 | pool | false | 104.89 | 227.44 | 8 | 0 / 0 |
| 1 | pool | true | 81.41 | 270.62 | 1 | 0 / 0 |
| 1 | legacy | false | 104.54 | 224.58 | 8 | 0 / 0 |
| 1 | legacy | true | 104.77 | 226.29 | 8 | 0 / 0 |
| 256 | pool | false | 79.10 | 249.67 | 8 | 0 / 0 |
| 256 | pool | true | 55.28 | 310.95 | 1 | 0 / 0 |
| 256 | legacy | false | 78.83 | 248.35 | 8 | 0 / 0 |
| 256 | legacy | true | 78.03 | 246.34 | 8 | 0 / 0 |

The untimed real TCP probe uses actual socket writers and a synchronized reader.
It counts successful socket API write calls, not every process/kernel syscall.
Batch-on is effective only for pool, matching C# TcpTransport.cs:916. The script
fails on an unexpected call count. Loopback probes use ordinary OS kernel buffers;
C# production's 8 KiB send-buffer sizing/readiness service is not reproduced by
this std-only library proof. H25 already supplies TCP_NODELAY on admitted sockets.
No production backpressure latency or worker-service throughput is certified.

All warmed Rust measured regions report **0 requests / 0 requested bytes**;
the separate sensitivity control reports **1 request / 4096 bytes**. C# also
reports zero warmed managed bytes in these cells. C# thread-local managed bytes
and Rust process allocation requests are different measures; neither counts RSS
or kernel buffer memory. The [raw performance receipt](RS_H27_OUTPUT_PERFORMANCE.json)
includes samples, host/toolchains, flags, source/binary hashes and exact scope.

## Verification

Solution build uses `-p:NuGetAudit=false`: **0 warnings, 0 errors**.
`tools/build-tools.sh`: **all 173 tool projects built**, with writable task-local
NuGet package/HTTP caches and the existing cache as read-only fallback. The first
tool-build wrapper pointed at an absent dotnet location and failed before any
build; resolving the real executable fixed it. No repository setting changed.

Final Rust fmt and all-target clippy pass. Both new test binaries pass 3× alone:
**12/12 behavior and 1/1 allocation each time**. All three final workspace runs pass: **143 passed / 0 failed / 2 existing
ignored doctests each run**. The single Fast disposition is recorded below. Cargo deny is unavailable (`no such command:
deny`); no dependency, feature or lockfile changed.

The bundle oracle passes **908 source vectors / 19 hashed payload files** with
private corpus hashes. IGC H18–H23 public/private checks pass, including **1144
complete population boots / 794 topology streams**. CVH passes **627 input/decode
digests, 447 hulls and 143 stations**. H24 passes nine regenerated scripts.
Schema regeneration passes all four corpus files, including H08 framing,
H09 compact records/messages/refusals and H11 EXPORT; the shared corpus is
unchanged. H25 passes all twenty timelines, unchanged Bot LOGONREQ and both
negative controls. H26 passes its twenty-six scripts, both Bot decoder modes
and both compiled mutation controls.

Final strict H27 regeneration (without `--write`) passes at **2026-12-06T21:15:17Z**.
Command clocks, actual exits and compact output are retained in the
[validation receipt](RS_H27_OUTPUT_VALIDATION.json).

| Final gate | Actual result |
| --- | --- |
| fmt / all-target clippy with warnings denied | pass |
| New writer and allocator binaries, 3× alone | 12/12 + 1/1 each run |
| Locked Rust workspace, 3× with TMPDIR=/tmp | 143 passed / 0 failed / 2 existing ignored doctests each run |
| cargo deny | attempted; unavailable (not installed) |
| Solution / tools | 0 warnings, 0 errors / all 173 projects built |
| Bundle; IGC H18–H24; CVH; schema; H25; H26; H27 | all strict public/mounted-private checks clean |
| Single Fast tier | red; exact disposition below |
| Glossary / parity / WORKTREE audit / public hygiene | pass |

## Fast disposition

The one requested Fast sweep finishes **17,696 executions: 17,685 passed,
7 skipped, 4 initial assertion failures**, in **618.3 s**. Coverage and all nine
infrastructure checks pass. Seven assertion-passing cases exceed the unchanged
calibrated **11.817 s** limit. Fast remains red.

The two P1091 1920/default Classic/Modern cases have the exact previously
ledgered software-GL hash prefixes. Combat scoring misses KILL_SHIP within its
observation budget, matching the existing receipt-timeout family; it passes
**3/3** fresh method-only processes with artwork and the shared lock
(0.447 / 0.474 / 0.464 s). The already-quarantined part-pickup case sees a cash
spawn plus the declined part instead of one treasure; the runner's automatic
method retry passes. Its initial failure remains in the sweep counts.

Timing overruns are P796 civ 35 (14.914 s), SC2 Nanite support civ 25 (19.220 s),
P814 gunner (18.760 s), SC2 civ 3 (12.204 s), P750 showcase rocks (14.835 s),
P1000 profile civ 3 (12.254 s), and P999 reachability civ 5 (19.578 s). Each family
has prior ledger entries. Exact observations are appended to
[TEST_FLAKES.md](../TEST_FLAKES.md) and the validation receipt. No assertion,
filter, quarantine, tier, duration limit or C# behavior changed. Isolation and
a passing automatic retry do not make the full Fast gate green.

## Ledger and hygiene

The glossary bullet and twelve test-only parity rows validate. Eight
implementation/proof/measurement/documentation rows and the classifier audit row
use **PENDING**, task owner **RS-H27**, empty implemented SHA and pending Claude
review. The required WORKTREE classifier command is run without touching the
Git index:

```sh
python3 tools/rs-oracle/classify_changes.py --from 19ffd4a3 --to WORKTREE --audit-clean
```

Actual final classifier result:

```text
PENDING: no watched path changed (236 file(s) outside the watched set)
```

The generated audit row is explicitly assigned RS-H27 in changes.csv. The
final content scan reports **235 changed/untracked files excluding the original
brief, zero secret/personal-email/absolute-home/private-IP findings**, and less
than **0.9 MB** of public H27 fixture/report evidence (limit 2 MB). Source and
fixture hashes match the final tree. Glossary validates 1527 paths; parity
validates all 12 new test-only rows; diff whitespace is clean.

Final clock **2026-12-06T21:27:47Z** (UTC from `date`). HEAD remains **19ffd4a30**, with no
staged changes, commits, pushes or stashes. Protected C#/client/wire/replay paths
are unchanged. Shared glossary/ledger/flake additions preserve existing content.
The pre-existing untracked brief is unchanged. All seven brief items are done;
the overall Fast gate remains red for the documented existing signatures.
