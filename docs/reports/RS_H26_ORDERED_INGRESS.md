# RS-H26 — ordered ingress

Codex lane; base `9f6134f9`, frozen C# oracle `85ec8623`. No commits, pushes,
stashes or staged changes. Started **2026-12-06T18:25:05Z**; final receipt
**2026-12-06T19:14:49Z**. All clocks below are UTC from `date`. Workstreams overlap; starts are
recorded workstream checkpoints and ends include the indicated validation.
This report was created before implementation and updated during the work.

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Ordered ingress and ownership | done | 2026-12-06T18:25:05Z | 2026-12-06T18:56:38Z | `net/ingress.rs`; ownership, concurrent producers, decoder isolation, mass-departure and allocation tests |
| 2. Both decoder-mode six-drain tape | done | 2026-12-06T18:32:38Z | 2026-12-06T19:00:22Z | Original P1101 four captured bodies and six expected strings; canonical production C#/Rust rows |
| 3. Edge-case differential rows | done | 2026-12-06T18:32:38Z | 2026-12-06T19:00:22Z | 26 scripts / 70 drains; tiny/invalid frames, rollback, handler failure, reentry/nesting, readiness cutoff, 513 departures |
| 4. H25 unchanged-client integration | done | 2026-12-06T18:35:58Z | 2026-12-06T19:00:22Z | Unchanged Bot; C# TCP→ServerHost and H25 callback→Rust ingress; both modes; LOGONREQ drain 1, position 1 |
| 5. Negative controls | done | 2026-12-06T18:37:27Z | 2026-12-06T19:00:22Z | Compiled disposable source mutants: rotation drain 2 / peer 2 / `deliveries[1].peer`; rollback drain 1 / peer 1 / `charges[0].bytes` |
| 6. Performance and allocations | done | 2026-12-06T18:39:02Z | 2026-12-06T18:58:16Z | Final five fresh Release samples per cell; [raw receipt](RS_H26_INGRESS_PERFORMANCE.json); zero warmed requests at 1/256 peers, both modes |
| 7. Ledger, glossary and parity | done | 2026-12-06T18:44:46Z | 2026-12-06T19:14:49Z | Glossary and 12 test-only parity rows validate; ten PENDING/RS-H26 rows; final WORKTREE audit |
| Verification | done | 2026-12-06T18:39:02Z | 2026-12-06T19:14:49Z | Required checks executed; Rust/build/oracle gates green; Fast red as detailed below; cargo-deny unavailable |

## Implementation and scope

`src/Allegiance.Server.Rust/src/net/ingress.rs` implements a single tick-owned
scheduler and cloneable producer handles. It is library/test scaffolding, with
no production backend, operator switch, listener entrypoint, deployment port,
crate or feature change. `#![forbid(unsafe_code)]` remains. Cargo.toml gains only
the two owned `[[test]]` blocks. Wire sources/tests and the parallel H11 lane
are untouched. No C# production source or new C# seam changed.

The brief's `src/Allegiance.Core/Transport/InboundPacket.cs` reference is stale:
the actual source is `src/Allegiance.Server/InboundPacket.cs`.

Admission charges payload + **96 bytes** and **one event slot**, with C#'s
inclusive **4 MiB / 2048 events per peer** defaults. Byte refusal rolls back the
whole byte charge; event refusal rolls back bytes and the slot. Borrowed input
is copied into a reusable body only after successful admission; owned Vec input
transfers its exact allocation. Handling releases accounting before the handler
runs, even if that handler fails. Ordered leave handling removes peer accounting;
release never inserts a departed peer. No new global admission cutoff is
invented: ServerHost has per-peer admission bounds and H25 separately limits
live connections. Departed peers with carried work remain charged until their
ordered leave is handled. The global drain budget bounds work.

Arrivals enter one publication FIFO and append behind carried events in each
peer lane. At drain entry, arrival count and completed decoder sequence are
frozen. An incomplete or late-ready head carries its entire lane, including its
leave, while other peers remain eligible. Fair selection starts at the first
sorted peer greater than the last selected peer, wraps, and respects C#'s
**8192 global / 256 per-peer** defaults. The selected batch is then delivered
in **peer ID / FIFO order**. Zero/negative-budget and zero/negative-share seams
also reproduce C#'s actual behavior. Peer IDs 0 and uint32-max and the existing
SessionLost sentinel-key behavior are covered.

Predecode runs outside the short publication mutex and owns its body through
publication. Generic `P` carries state-independent validated results **or errors**;
no schema/CRC error changes admission or charging. Ordinary predecoded receives
require an open joined publication. The existing RS-H05 manual pending seam
bypasses that check exactly as C# `TestQueuePendingReceive` does. A pending
receive must complete once to unblock its lane; a leave never silently cancels
that work. H34 supplies handler-specific decoding/semantics. The proof uses the
existing H08/H10 Frame, PING and LOGONREQ codecs without changing them.

Callbacks run without the producer lock. Reentrant enqueue waits for the next
drain; an explicitly nested drain freezes its own batch and may select those
new arrivals. Result errors and unwinding panics cost one event, preserve the
next event, and recycle body/prepared ownership after the callback returns.
No live body is recycled while an outer handler still borrows it. Review found
and fixed historical-event growth in the first owned-only body-pool draft; the
regression asserts bounded capacity and exact owned pointer identity in both
modes, and the final Rust/oracle/performance gates rerun after that correction.

Queues, slot indices, selected batches and body vectors reuse high-water
capacity. Empty lane scratch follows C#'s 512 queues × 32 slots and 8192 selected
slots per batch. Rust pools a distinct batch at each observed nesting depth;
that cache policy avoids repeated nested scratch allocation while preserving
C# live-batch ownership. A 1600-peer Rust test releases every live event/account, including an
oversized lane. Rust deliberately pools byte capacity instead of retaining live
commands; idle bodies are bounded by observed simultaneous ownership, including
owned-only streams (1000 sequential owned receives retain one idle buffer). `storage()` distinguishes these, and `trim_body_pool` lets a match
boundary retire excess capacity without dropping admitted work. Joins, new
peaks, explicit trimming and allocating diagnostic snapshots are outside the
zero steady-state allocation claim. H24's drain/paused-drain hook remains the
future owner integration point; no game-handler integration is claimed here.

## Independent tape and loopback proof

The new one-off [oracle](../../tools/rs-ingress-oracle/README.md) calls unchanged
production ServerHost and InboundPacket through public APIs/reflection. Its
manifest pins actual source/input/golden hashes. The P1101 action tape is
reconstructed from `P1101IngressTests.Captured` and that test's arrival/drain
recipe: peers 3/1/2, four literal captured PING bodies each, ordered join/leave,
budget 4, share 2, six drains. The checker separately asserts all six original
expected delivery strings. This is a public action tape; it does not add an
ALJ reader, modify a tape format or integrate Rust with the journal.

All **26 scripts / 230 action observations / 70 drains** compare canonical UTF-8
JSON byte for byte in both decoder modes. Rows include delivered order and exact
bytes; packet/header/codec error classes/messages; prepared status; charges at
handler entry; per-peer byte/event remaining limits; global and per-peer drain
budget; carried order/readiness; shared arrival count; nested depth/failures;
and cumulative drained/deferred/received counters. Pending bytes are exclusively
decoder-owned, so carry observations expose length/readiness until completion;
full bytes are compared on delivery. There is no timing tolerance.

The existing C# RS-H05 pending/complete seams drive late readiness. For a result
published **after** this tick's ready-through snapshot, the existing
`InboundJournal.TestRecordTap` at TickBegin supplies a deterministic observation
point after both cutoffs were captured. It can complete the decoder and add an
arrival at that point. C# journal output goes to Stream.Null; Rust only uses its
corresponding boundary callback. Neither side waits for a decoder.

Cases include 0–3-byte direct-host input, the legal empty 4-byte FedPacket,
minimum messages, short headers, a valid-CRC malformed PING, complete byte/event
rollback, failure followed by valid input, enqueue during a handler, nested
drains, never-insert release and **513 peers leaving in one drain**. The tiny
host inputs deliberately bypass TCP; H25 independently rejects bodies shorter
than four bytes before ingress. Additional Rust tests cover owned pointer
identity, borrowed-source overwrite, 256 concurrent producers, a paused decoder
with a live neighbor, panic cleanup, and 1600-peer storage retirement.

The integration endpoint connects H25's borrowed packet callback directly to
reserved/copied ingress. In both modes an **unchanged Bot.Connect /
Bot.SendLogonRequest** run is compared against a second real C# TCP→ServerHost
run: join position 0, exact **1160-byte LOGONREQ at drain 1 / position 1**. Proof
credentials and all public input are synthetic; no gameplay handlers/replies
are required. Goldens and their source/hash/control manifest live under
`tests/Allegiance.Server.Rust.Tests/fixtures/ingress/`.

Both negative controls compile actual mutated ingress source in disposable
scratch workspaces. Reversing the rotating-start predicate is caught at
**drain 2, peer 2, `deliveries[1].peer`**. Refunding only payload bytes instead
of payload + overhead is caught at **drain 1, peer 1, `charges[0].bytes`**.
The real source tree, wire lane and lockfile are never modified for controls.

## Native and oracle revision reconciliation

Native ownership/serializer references were checked in the mounted source:
`_Utility/Messages.cpp:278-290,303-329,916-935,1012-1022` and the existing bad-CRC
handler `FedSrv/FedSrv.CPP:4591-4603`. Budgets, fairness, cutoff and decoder
publication hardening are C# port policies, explicitly marked in
[the parity sheet](../parity/rs-h26-ordered-ingress.csv). These 12 rows are
test-only and earn no production gameplay parity credit.

InboundPacket and ITransport are byte-identical to frozen `85ec8623`.
ServerHost's existing differences from that SHA are the RS-H02 journal
instrumentation and RS-H05 read-only/pending replay seams (97 insertions,
6 deletions); the budget, fair rotation, delivery sort and release rules are
unchanged. Source hashes pin the exact actual oracle rather than silently
assuming those seams existed in the frozen SHA. H26 changes none of that C#.

## Report-only performance

Five fresh-process Release samples per cell, one valid 20-byte PING per peer
per tick. Each process warms 1000 ticks, then measures 100000 ticks at one peer
or 2000 ticks at 256 peers. Producer and tick are serial in this microbenchmark.
Scope is borrowed admission, optional state-independent preparation, selection,
empty callback and recycling. IO, joins, journal, JSON, logging, world handlers
and contention are excluded. Rust uses pinned Release thin LTO/system allocation;
C# uses Release with tiered compilation disabled and a compiled production Drain
delegate bound before timing. Full method and raw samples are in the
[performance receipt](RS_H26_INGRESS_PERFORMANCE.json).

| Peers | Predecode | Rust median ns/event | C# median ns/event | Rust allocation requests | C# managed B/event |
| ---: | --- | ---: | ---: | ---: | ---: |
| 1 | off | 107.42 | 177.96 | 0 | 160.00 |
| 256 | off | 97.84 | 149.58 | 0 | 96.25 |
| 1 | on | 146.15 | 306.84 | 0 | 464.00 |
| 256 | on | 135.73 | 265.97 | 0 | 400.25 |

Rust reports **0 allocation requests / 0 requested bytes** across all 6,120,000
measured events. The external glibc meter's sensitivity control sees one
4096-byte allocation. The separate single-test forwarding allocator also
sensitizes itself and asserts zero warmed requests at both peer counts in both
modes. Only that test allocator uses unsafe; production remains forbidden.
C# retains its real InboundPacket/InboundMessage/boxed-PING allocation behavior;
Rust uses a small owned validated result. These are ingress cost observations,
not a full-server speedup, contended scheduling or tail-latency certification.

## Verification and repository hygiene

Live command clocks/outcomes are retained in the
[validation receipt](RS_H26_INGRESS_VALIDATION.json). All .NET test/oracle executions wait for
`/tmp/allegiance-test-tiers.lock`; regenerators are never wrapped in flock.
NuGet audit is disabled for builds (`-p:NuGetAudit=false`) with writable local
package/HTTP caches and the existing package cache as a read-only fallback.
No dependency changed. Raw logs, caches and disposable mutants stay in ignored
`.scratch/rs-h26/`; private decoded data/media are never published.

| Check | Current result |
| --- | --- |
| `cargo fmt --check` | pass |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | pass |
| New `ingress` and `ingress_alloc` binaries, each 3× alone | 10/10 and 1/1, every final run |
| `cargo test --workspace --locked`, 3× with `TMPDIR=/tmp` | Final three runs: 117 passed, 0 failed, 2 existing ignored doctests each run |
| `cargo deny --locked check` | unavailable (`cargo-deny` is not installed); no dependency/feature/lockfile change |
| `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 172 projects built |
| H06 bundle, H18–H24 IGC, H20 CVH, H08/H09/H10 schema, H25 TCP, H26 ingress | all strict regenerations pass, public and mounted private corpora |
| Single Fast tier | red: 17,685 passed / 7 skipped / 4 assertion failures; 5 duration overruns; 659.1 s |
| Glossary links and H26 parity validation | pass; 1507 paths / 12 rows |

## Fast disposition

The single requested Fast sweep completed **17,696 executions: 17,685 passed,
7 skipped, 4 assertion failures**, in 659.1 s. Coverage and all nine
infrastructure checks pass. Five assertion-passing cases exceed the calibrated
12.027 s limit: P814 gunner (19.308 s), P796 varied purchases civ 35
(15.588 s), SC2 Nanite support civ 25 (16.919 s), P999 profile reachability civ 5
(13.991 s), and P1000 immutable profile civ 3 (14.129 s). These timing families
have prior ledger entries; the full Fast gate remains red.

The two P1091 1920/default Classic/Modern failures match the exact ledgered
software-GL hash prefixes. Core also reports two existing families: standby
wingman displacement (146.514 m) and an early missile terminal position
(1663.7029 m versus 1848.558 m). Each non-image method ran three times in fresh
isolated processes with artwork and the shared lock. Wingman passes **3/3**;
missile is **fail/pass/pass**, with the isolated failure at 1155.3489 m versus
1848.558 m, also matching an existing ledger entry. The missile failure remains
reproducible alone; this is not a root-cause or resolved-flake claim.

Exact observations, durations and isolated outcomes are appended to
[TEST_FLAKES.md](../TEST_FLAKES.md). No C# production/client/test source,
assertion, filter, quarantine, tier or duration limit was changed. No extra
full Fast sweep was run. All existing P1101 ingress/ownership/retention cases
pass inside this sweep.

## Final ledger and hygiene

The required command was run against the complete working tree:

```sh
python3 tools/rs-oracle/classify_changes.py --from 9f6134f9 --to WORKTREE --audit-clean
```

It reports **no watched path changed (78 file(s) outside the watched set)**. Its audit row is
assigned to RS-H26 alongside nine manually classified implementation/proof/
measurement/documentation rows. All ten use commit **PENDING**, an empty
implemented SHA and pending Claude review. The glossary and all 12 test-only
parity rows validate; no production gameplay credit is claimed.

Public evidence remains below 2 MB. Content checks cover secrets, personal
emails, absolute home paths, private IPs, new media, protected lane paths and
staged files. Original artwork/native inputs stay mounted and private; no
private game data is added. The original untracked brief is unchanged.
HEAD remains **9f6134f995a5232b4288b6b3e3bf374dc32508bb**. No commits, pushes,
stashes or index changes were made; all H26 changes remain in the working tree.

