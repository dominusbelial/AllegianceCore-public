# P963 — independent server review

Base: local `master` at dispatch. Read-only review: no production, test, parity, or other documentation source was changed; this report is the only repository change.

## Method and coverage

The review began with `GLOSSARY.md`, `docs/TEST_FLAKES.md`, the parity matrices, and the P807/P960 game-over handoff, P958 seeded-RNG, P668/P669 snapshot/encode-once, P863/P863b projection, P884/P884b retirement, and P899 publisher reports. The baseline judged first was immutable snapshots + encode-once, P863 tick budgeting, parallel build, pooled TCP transport, native ship updates/GotoPlan, server GC, and interest tiers off. Default-off paths were reviewed only for dangerous failures.

Approximate coverage:

| Area | Coverage |
| --- | --- |
| Tick and mission lifecycle | Main `SimPass`, game-over rotation and all four migration phases, ready/countdown/start, side selection, peer release, world retirement, and shutdown read. Native reset/start rules compared with `FedSrv`. |
| Concurrency and transport | Host receive reservation/fair drain, snapshot capture/publisher, complete baseline TCP transport, and UDP's state/callback/teardown paths read. Lock ordering and connection shutdown were traced across components. |
| Broadcast and hot paths | Snapshot ownership, pooled packet leases, parallel peer/sector builders, ranking, encode-once caches, publication/coalescing, and per-world cache cleanup read. The 400-peer overload shape was analyzed from code, not measured on a rig. |
| Wire and trust boundaries | All 49 inbound dispatch routes and their P867 intent were inventoried. Logon/identity, privilege, ship pose, side/ready, economy, loadout, combat command, and player-created-game handlers received the deepest checks. This was not a fresh proof of every combat formula. |
| Native parity | Native citations used below were re-grepped at report time. Differences are classified as **bug**, **design**, or **era constraint**; intentional native behavior was not re-reported as a port defect. |
| Tests and reproduction | Existing tests were read only for intent. A small loopback shutdown reproduction was built and run under `.scratch/p963/`; no synthetic load, remote host, or full-suite run was used. |

Each finding has a concrete failure scenario, severity, confidence, current `file:line` evidence, and a suggested fix. “Confirmed” means either a reasoned exact interleaving or the bounded reproduction described below.

## Findings

| ID | Severity | Confidence | Area | File:line | Summary |
| --- | --- | --- | --- | --- | --- |
| P963-01 | high | confirmed | lifecycle | `src/Allegiance.Server/Server.Broadcast.cs:166-180`; `src/Allegiance.Server/Server.Lobby.cs:2110-2177` | Auto-restart/countdown can start a fresh match before its deferred peer migration finishes. |
| P963-02 | medium | confirmed | wire/rate limits | `src/Allegiance.Server/Server.Dispatch.cs:168-186` | A pending peer can request an unthrottled guaranteed LOGONACK + roster reply on every duplicate LOGONREQ. |
| P963-03 | medium | confirmed | provisioning trust | `src/Allegiance.Server/Server.Provisioning.cs:88-99`; `src/Allegiance.Server/PlayerGameProvisioning.cs:111-117` | Player-created missions bypass the map catalog and allow `ArtPath` escape. |
| P963-04 | medium | confirmed | transport shutdown | `src/Allegiance.Core/Transport/TcpTransport.cs:564-589,652-655,720-756` | Pending greetings are not owned by shutdown and can publish `OnPeerJoined` after it returns. |
| P963-05 | medium | confirmed | reconnect trust (default off) | `src/Allegiance.Server/Server.ReconnectGrace.cs:190-199` | Any caller naming a parked player with a wrong token can force the parked ship's retirement. |
| P963-06 | medium | confirmed | publication hot path | `src/Allegiance.Server/BroadcastSnapshot.cs:173-178,225-232` | Stale-stream checks can become quadratic in reliable deliveries while holding the publisher/simulation gate. |
| P963-07 | low | confirmed | connection cleanup | `src/Allegiance.Server/Server.Lifecycle.cs:2155-2201`; `src/Allegiance.Server/Server.Dispatch.cs:1933,2434-2453` | Abrupt disconnects retain one chat-budget entry per departed peer. |
| P963-08 | low | confirmed | transport cleanup | `src/Allegiance.Core/Transport/TcpTransport.cs:324-325,851,884-909` | `_peerEnded` grows permanently with historical connection churn. |
| P963-09 | low | confirmed | mission diagnostics | `src/Allegiance.Server/Server.Economy.cs:732-741`; `src/Allegiance.Server/Server.cs:166-167,903` | Bucket-completion history is never bounded or retired across matches. |

## P963-01 — restart can overtake deferred migration

**Severity / confidence:** high, confirmed. **Classification:** port lifecycle **bug**; native resets every player before the next start.

### Scenario

Use `GameConfig.AutoRestart=true` with a short `RestartCountdownSeconds` (the existing public configuration supports two seconds), `AllowEmptyTeams=true` (or balance settings that admit the partial fresh roster), and more than eight connected peers. When the old mission ends:

1. `RotateMissionAfterGameOver` creates the fresh mission, arms its deadline, and queues a deferred migration (`Server.Lobby.cs:670-788`). Migrations larger than eight peers do not complete synchronously (`:887-918`).
2. On the same tick, `SimPass` runs `AdvanceAutoRestarts` **before** `DrainPendingRotation` (`Server.Broadcast.cs:173-180`). Once the short deadline expires, `AdvanceAutoRestarts` calls `StartCountdown` (`Server.Lobby.cs:2134-2177`).
3. On a later tick `AdvanceStartCountdowns` runs before migration as well (`Server.Broadcast.cs:166-180`) and calls `CompleteStartCountdown` when the target expires (`Server.Lobby.cs:2110-2120,2181-2185`). Nothing in either method checks `_pendingRotations`.
4. A 400-peer handoff needs 14 latch-sweep ticks plus three phases of up to 50 eight-peer batches each (`Server.Lobby.cs:968,1015,1105,1144`). The new match can therefore enter `Started` while most peers are still unprepared, unreseated, or awaiting their fresh join burst. They join an already-running match piecemeal, rather than all starting from the reset lobby.

This contradicts P807's own operational assumption that the queue holds countdown. There is no such hold in the implementation.

### Native and port evidence

Native queues game over, resets player score state, vacates/reset the mission, and only then enters `STAGE_NOTSTARTED` and arms restart (`FedSrv/fsmission.cpp:3433-3546`; `ResetMission` at `:3527`). Its next start is consequently evaluated after the reset has completed. Native's ordinary start gate is at `FedSrv/FedSrv.CPP:8235-8241`.

The port correctly defers expensive join bursts, but failed to carry the prerequisite into the independent restart drivers. This is not an intentional batching difference: the missing gate changes roster and stage order.

### Suggested fix

Add a migration-prerequisite check keyed by fresh mission identity. Both `AdvanceAutoRestarts` and `AdvanceStartCountdowns` must leave that mission's deadlines intact and uncompleted while its `PendingRotationTail` exists. Evaluate the deadline after `FinishPendingRotation`, preserving the original absolute target rather than extending it on every tick. Also gate any new-joiner ready-up path on the same prerequisite. Add a >8-peer, short-restart test asserting that no `Starting`/`Started` or `ENTER_GAME` frame precedes every migrant's reseat and join burst.

## P963-02 — pending duplicate LOGONREQ is an unthrottled reply/CPU amplifier

**Severity / confidence:** medium, confirmed. **Classification:** bounded-input hardening **bug**; native has no pending-side-select retry flow.

### Scenario

A validated client remains in `_pendingSideSelect` and sends 256 duplicate LOGONREQs per tick (the per-peer fair-share limit). Every request independently:

- formats and emits an unthrottled log line;
- sends a guaranteed LOGONACK;
- calls `SendSideRoster`, which sends another guaranteed frame and rebuilds the roster by scanning `_peerShips` once per side.

`Server.Dispatch.cs:168-186` contains no chat/token budget, retransmission timer, or deduplication beyond reusing the reserved ship id. `BuildSideRoster` performs the per-side peer scans at `Server.Lobby.cs:5529-5544`, and `SendSideRoster` emits the guaranteed roster at `:5560-5568`. At 400 seated peers, six sides, and 256 duplicates in one tick, one attacking connection causes roughly 614,000 peer/side predicate evaluations plus 512 guaranteed frames and 256 log lines in that tick. The 4 MiB inbound reservation does not mitigate this small-message CPU/egress amplification.

### Evidence and native intent

The idempotency rule itself is sound: P646 prevents a second ship from one connection. Native simply asserts that an existing player never sends LOGONREQ (`FedSrv/FedSrv.CPP:4830-4848`). The port's additional pending state needs equivalent abuse resistance; reserving the same id does not require unlimited replies.

### Suggested fix

Keep the idempotent semantic but rate-limit retransmission. Return the cached ack/roster only after a short per-peer retry interval, and charge excess duplicates against the existing message budget or drop them without logging. Cache the roster bytes until roster state changes instead of rescanning on every duplicate. A flood test should assert bounded replies, bounded log emissions, and unchanged legitimate retry behavior.

## P963-03 — claimed map path escapes the catalog and artwork root

**Severity / confidence:** medium, confirmed. **Classification:** provisioning validation **bug**.

### Scenario

A player-created-game claim supplies `Map = "../outside/valid-map.igc"` (or an absolute path). `PlayerGameProvisioning.TryCreate` only trims/checks that the string is nonempty (`PlayerGameProvisioning.cs:111-117`). `ProvisionPlayerGame` then directly evaluates `Path.Combine(_config.ArtPath, config.Map)`, checks `File.Exists`, and assembles that file (`Server.Provisioning.cs:88-99`). It never calls the existing `ResolveCatalogMap` selector in `Server.StaticMaps.cs:41-49`.

Consequences are a file-existence/parse-result oracle and the ability to host any readable valid IGC map outside the advertised artwork catalog. Native has an explicit exact file/team catalog check, `VerifyUserMap` (`FedSrv/FedSrv.CPP:234-245`). The port's catalog loader already rejects non-basename entries (`Server.StaticMaps.cs:20-36`), but provisioning bypasses that policy.

### Suggested fix

Require an exact catalog file/team match for claimed games, using `ResolveCatalogMap` and rejecting a nonmatch rather than falling back to the supplied string. Independently require a relative basename, then verify `Path.GetFullPath` remains under the canonical artwork root before opening. Do not return path details in the ready/failure acknowledgement. Add `..`, rooted-path, wrong-team, and non-catalog tests.

## P963-04 — pending greetings outlive transport shutdown

**Severity / confidence:** medium, confirmed by bounded reproduction. **Classification:** transport lifecycle **bug**.

### Scenario and reproduction

1. A TCP client connects but sends no greeting. The accept loop creates a raw `new Thread(() => HandlePeer(...))` at `TcpTransport.cs:652-655`; this thread and its socket are not in `_peers` or `_threads`.
2. `Shutdown` stops only the listener, `_peers` senders, `_threads`, and pool (`:564-589`). The pending greeting is therefore not closed or joined.
3. The client sends a valid greeting after `Shutdown` returns. `HandlePeer` continues through peer insertion, `StartOrPool`, and `_site.OnPeerJoined` (`:720-756`), despite `_running == false`. It can create sender/read threads after pool teardown; the read loop subsequently notices the stopped flag and reaps the peer.

The scratch driver `.scratch/p963/shutdown-proof/` performed exactly this sequence. Its result was `joinedAfterShutdown=1 ids=[1]`, proving the post-shutdown callback. Build and run completed successfully within the 30-second bound.

### Suggested fix

Track pending greeting socket/thread ownership from accept through establishment. Shutdown must mark the generation stopped, close every pending socket, and join every greeting thread before destroying the pool. `HandlePeer` should re-check `_running`/generation before inserting a peer and before invoking `OnPeerJoined`; late connections must fail closed without creating workers. Repeat the reproduction while asserting zero join callbacks and zero live peers/threads after shutdown.

## P963-05 — wrong reconnect token retires the victim

**Severity / confidence:** medium, confirmed; reconnect grace is default off, but this is dangerous when enabled. **Classification:** extension trust-boundary **bug**.

### Scenario

While grace is enabled and a victim is parked, any client that knows the victim's callsign and mission sends LOGONREQ with that name and any incorrect nonzero `ResumeToken`. The name lookup succeeds, the token comparison fails, and `TryResumeParkedPeer` removes the parked entry and calls `RetireDepartedPeer` (`Server.ReconnectGrace.cs:190-199`). Thus an unauthenticated third party can terminate the victim's ship/seat during the grace window and then proceed through fresh logon handling. Authentication should reject the claimant without altering the victim.

There is a related stale-entry edge at `:211-219`: the `nameTaken` branch also retires the ship but does not remove `_parkedShips`, allowing a second retirement at expiry. The wrong-token branch is the direct trust violation and is sufficient on its own.

### Suggested fix

On token mismatch, make no change to the parked record or ship and reject only the requesting logon. Retire on normal expiry, game over, or a server-verified replacement policy—not merely a name collision. Remove the entry exactly once in the `nameTaken` path before any retirement. Add an impostor test proving the original parked ship remains resumable after both wrong-token and name-collision attempts.

## P963-06 — stale publication check is quadratic under reliable backlog

**Severity / confidence:** medium, confirmed by exact loop structure. **Classification:** publication scalability **bug** (no native behavioral difference).

### Scenario

Suppose publication falls two or more ticks behind while reliable work is arriving (a join/death/export surge at 400 peers). For every delivery in the active snapshot, `Run` locks `_gate` and, when the delivery is guaranteed, calls `HasNewerStream` (`BroadcastSnapshot.cs:225-232`). That helper linearly scans the pending snapshot (`:173-178`).

If active and pending each contain N guaranteed deliveries, the publish turn performs O(N²) peer/key comparisons while repeatedly holding `_gate`. Key-zero reliable events take this path even though the following `stale && delivery.Key != 0` condition can never drop them. `Submit` needs the same gate to merge the next simulation snapshot (`:110-151`), so this work also delays the simulation publisher rather than remaining isolated on the worker.

### Suggested fix

Skip staleness logic entirely for `delivery.Key == 0`, and maintain a `(Peer, Key)` hash index each time `Submit` replaces/coalesces the pending snapshot. The freshness check can then read the current immutable index under the gate without scanning it; preserve the per-delivery freshness rule, reliable order, and existing stream replacement semantics. Add a reliable-heavy stalled-publisher test with a comparison/work counter.

## P963-07 — abrupt disconnect leaks chat-budget entries

**Severity / confidence:** low, confirmed. **Classification:** connection-lifetime **bug**.

### Scenario

A peer sends any budget-charged message, creating `_chatBudgets[from]` (`Server.Dispatch.cs:2434-2450`), then drops without LOGOFF. `ReleasePeerWithReason` removes many peer collections (`Server.Lifecycle.cs:2155-2201`) but never removes `_chatBudgets`. Only the graceful LOGOFF handler calls `RemoveChatBudget` (`Server.Dispatch.cs:1933,2453`). Since connection ids increase, each abrupt chatting peer leaves another permanent entry. The field comment in `Server.cs:473-479` explicitly claims the opposite lifecycle.

Native stores chat budget on the player object (`FedSrv/fsship.cpp:950-978`), so player destruction naturally retires it; this is a port map-ownership omission.

### Suggested fix

Call `RemoveChatBudget(id)` unconditionally near the other connection-scoped removals in `ReleasePeerWithReason`, before either the parked or early-return branch. Extend the abrupt-churn cache test to cover peers that actually spent budget, not just connected peers.

## P963-08 — TCP ended-peer tombstones are unbounded

**Severity / confidence:** low, confirmed. **Classification:** transport lifetime **bug**.

### Scenario

Every disconnect wins `_peerEnded.TryAdd(id, 0)` at `TcpTransport.cs:892`. That dictionary is read by `IsPeerClosed` (`:851`) but has no removal or compaction path; `_closingPeers` is removed at `:906`, `_peerEnded` is not. A long-running public process therefore retains one concurrent-dictionary entry per historical connection, including failed-after-greeting/churn peers. The self-pruning `_threads` list does not address these tombstones.

### Suggested fix

Do not keep permanent tombstones for monotonically increasing ids. Retire an ended marker only after the receive thread has exited and every queued inbound event for that peer has drained; retain only a bounded recent window needed for late-packet suppression, and re-arm tombstones before id wrap/reuse. A churn test should assert ended-marker storage returns to a small bound while late packets remain ineligible.

## P963-09 — bucket-completion diagnostic history never retires

**Severity / confidence:** low, confirmed. **Classification:** diagnostics lifetime **bug**.

### Scenario

Every completed bucket appends its id to `_bucketCompletions` at `Server.Economy.cs:740`. The only public accessor copies the entire list (`Server.cs:903`), and there is no clear, per-mission key, capacity bound, or rotation cleanup anywhere in the server. Long-running research games and every subsequent match therefore grow the list and the cost of each `BucketCompletions` snapshot. Ids repeat across worlds, so the history is not needed for identity.

### Suggested fix

If this is only a diagnostic seam, use a bounded ring (or per-window/per-mission records) and clear it at rotation/shutdown. If production consumers need counts rather than history, keep counters keyed by the live mission and retire them with it. Avoid copying an unbounded history on every read.

## Verification notes

- The shutdown reproduction used a real loopback TCP connection and the production `TcpTransport`; it passed build/run and produced the post-shutdown join described in P963-04. Raw scratch remains under `.scratch/p963/shutdown-proof/` during review.
- No finding depends on a load test or on a test-suite flake. The other findings are established by the cited exact code paths/interleavings; no performance duration is claimed.
- No whole-solution build, full Fast tier, AOT publish, or 200v200 run was performed because this was a read-only review with no production change to qualify.

## Areas not covered

- Exhaustive re-certification of every combat, weapon, NPC, docking, and economy formula; those files were searched and their trust/audience/lifecycle paths sampled rather than every rule re-proved.
- Deep NAT-traversal behavior and interoperability measurement for optional UDP, and detailed judgment of default-off interest tiers/native broadcast order. TCP is the baseline result above.
- Live 200v200 timing/allocation measurements, rig/mini/Mac access, public-host contact, and full-suite/AOT gates. Publisher cost in P963-06 is algorithmic code evidence, not a benchmark.
- Client, ClientCore, Android, Lobby internals, MCP bots, and test implementation review, which were outside scope.

## Native intent

Native Allegiance resets the mission and its players before evaluating the next start, scopes object ownership to the connection/world, and uses an explicit static-map catalog. Port-specific batching, immutable broadcast snapshots, bounded queues, and renderer-support messages should preserve those observable contracts. Native's own intentional cancellation or era-specific behavior was not reported as a bug merely because a modern server might choose another policy.

## Modern approach

Make migration completion an explicit lifecycle barrier, treat every client-supplied name/path/token as untrusted, and attach all transient state to a bounded connection/world generation. Use single-owner simulation state, immutable cross-thread snapshots, O(1) publication indexes, and shutdown generations that prevent late callbacks. Reconnect failure must be fail-closed for the claimant and side-effect-free for the parked player.
