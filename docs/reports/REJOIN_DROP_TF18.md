# TF18 — Why does a player drop out in the middle of a test?

> **Solved on review (2026-12-24). No connection drops and the server is not at fault; the conclusions below are wrong.**
> The test logged its three bots on at the same time. In about 1 of 100 runs the server handled Bee's side request first:
> Bee on side 0, Ace alone on side 1. The test then moved Ace to side 0, which emptied side 1, and the match ended by
> elimination, as it should. The finished match was replaced by a fresh one, so the test waited for a ship that was gone.
> The `[conn-drop]` lines come about 290 lines **after** that, when the failed test disposes its bots.
> All five failing runs of the second batch (480 runs, one console file each) show `[quitside] ship 8098 … SwitchingSides`
> followed by `[sideinactive] side 1`; none of the 475 others does. With Bee forced to be first, the old test fails every time.
> The bots now join one after another. (The sixth failure was a `MissileBroadcastTests` position check, not looked into.)

`GameOverPlayersWireTests.Rejoined_player_accumulates_time_across_stints_in_roster` failed once in
TF17's 480 batch runs: the test waited for a ship the server had already removed
(`[quit] ship … left mission (reason LinkDead)`). TF18 reproduced it, followed the connection from
`ReleasePeerWithReason` back to the transport, and ruled the brief's first idea out. The one piece
of evidence that would close it — the failing run's own `[conn-drop] … reason=…` line — could not be
isolated in the time box. No fix was applied; the brief says don't guess one.

## 1. What failed, exactly

Reproduced before any change: the five-class company batch (`GameOverPlayersWireTests` +
`MissileCombat` + `MissileBroadcast` + `ProjectileBroadcast` + `MissileLifetimeQueue`, one process,
four copies side by side) run **480 times**: **4 failures**, all this test, all identical —
`ServerSeat` (`GameOverPlayersWireTests.cs:93-98`) timed out with *"the server must hold ship 8099"*.
The stack frame is **line 495 — the first-stint `TryJoinSide` wait for BEE's ship**, not the rejoin
wait. A second, instrumented batch (console capture, see §4) added **1 more failure in ~420 runs**,
same signature. Ship ids shift per run: NPC miners take ids before the players (captured run: miners
8096-8097 → Ace1=8098, Bee=8099, Cee=8100, a2=8101), so "8099" is Bee's ship in a two-miner run and
TF17's "8098, Bee's" is the same ship in a one-miner run. TF17's attribution to Bee was right.

Order of events, established:

1. Bee seats: the server registers her in `_peerShips` and sends the join burst
   (`Server.cs:1019`, `Ships => _peerShips.Values`).
2. Bee's connection is dropped by the transport — exactly once, with one reason
   (`RaisePeerLeftOnce`, `TcpTransport.cs:1246-1267`; the `[conn-drop] peer N left reason=…` line is
   `:1265`).
3. The sim-thread drain turns that into `PeerLeftEvt` → `ReleasePeer` →
   `ReleasePeerWithReason(id, LinkDead)` (`Server.Lifecycle.cs:2354-2364`, `:2388`, `:2440`), which
   removes the seat from `_peerShips` (`:2497` — the **only** production remover; the test seams are
   `Server.BroadcastTestSeams.cs:55,106`) and logs `[quit] ship … (reason LinkDead)`
   (`Server.Lobby.cs:2647-2654`).
4. The test's wait for Bee's ship then times out (4000 ticks) — the ship is gone and never returns.

So **the transport ends the connection**, and the server does the one thing it is coded to do with a
departed peer. The open question is only *which* transport reason, and whether it was fair.

## 2. The brief's first idea is ruled out

"a player who rejoins quickly would lose the new ship" — the first-stint bot's late disconnect
cannot reach the second stint's ship, by construction:

- Connection ids are monotonic (`TcpTransport.cs:907`) — a late `PeerLeftEvt` cannot hit a new
  connection.
- Ship ids are never reused within a run (`AllocateShipId`, `Server.Docking.cs:2383-2396`;
  `_nextShipId = 8096`, `Server.cs:249`).
- Release is keyed by connection id and idempotent (`Server.Lifecycle.cs:2497-2504`); one logon per
  connection (`Server.Dispatch.cs:192`).
- Reconnect-grace parking is default-off (`Server.ReconnectGrace.cs:13-17`; the boot banner prints
  `reconnect.enabled=false`) and needs a LOGONREQ resume token (`Server.Dispatch.cs:179`) — the
  test's `Request()` sends none (`GameOverPlayersWireTests.cs:69-78`).
- The failing wait is a **first-stint** wait (line 495) and the removed ship is Bee's **first-stint**
  ship. The rejoined ship (a2) is never the one lost. The `[quit] ship 8098 … LinkDead` line TF17
  saw is a first-stint ship leaving — either Bee's flaky drop or Ace's expected `a.Dispose()`
  departure (`GameOverPlayersWireTests.cs:513`); both log the same way.

## 3. Who could have dropped Bee — and what is missing

The `[conn-drop]` reason line of a failing run names it. Candidates, all in `TcpTransport.cs`:

- `ReadErrorOrEof` (`:64`) / `SendError` (`:61`) — Bee's socket broke or closed first. The captured
  console shows these races are routine when the **test** closes a socket: 47 `SendError` drops in
  ~400 runs, every one at a point the test itself disposes a bot (Ace mid-test, Bee at stint 2,
  teardown). Bee is not disposed before line 495, so a `ReadErrorOrEof`/`SendError` on her would mean
  her socket broke on its own — machine-level, not test logic.
- `QueueOverCapacity` (5 s over 8 MiB, `:246`,`:272`), `NoWriteProgress` (30 s, `:255`),
  `SendTimeout` (10 s/write, `:226`), `QueueHardCap` (32 MiB, `:285`) — the server dropping a bot
  that cannot keep up under four-way load. This is the strict, by-design bot policy (P311/P611);
  humans are exempt, bots are not (`:264-271`).
- `DataLinkIdleTimeout` (30 s silence, `:194`) — needs a 30 s stall; the whole test runs ~6 s, so
  only extreme machine starvation fits.

**Missing:** the failing run's reason. The instrumented batch wrote every run's server console to one
shared file; four workers interleaved into it, and the one failing run's segment could not be
separated reliably. In the ~400 captured (passing) runs there is **no early Bee drop at all**, and
the capture's per-line file writes may themselves have shifted the timing (1 fail in ~420 captured
runs vs 4 in 480 unpatched). Next step, one line: rerun the same 480-run batch with **one console
file per run** (no shared append), and read the `[conn-drop] peer N left reason=…` line of whatever
run fails. If the reason is a queue/liveness timeout, the server's strict bot policy fired on a bot
starved by the four-way batch — a test-environment fault, and the fix belongs in the test harness
(run fewer copies, or give the bot the human grace), not in `src/`. If it is `ReadErrorOrEof`/
`SendError`, Bee's socket broke outside the test's doing and the evidence points at the machine.
Until that line is read, no fix is justified — and per the brief, `src/` is not changed anyway.

No skipped forced-order test was written: the order to force (which transport reason, against which
bot state) is not established, and writing one would be a guess.

## 4. The two shared-core hazards (SHARED_CORE_TF16 §6)

Both are in `tests/`, not `src/` — the brief places `CoreConstantOverride` on the `src/` side; the
code does not. The real `src/`-side twin is described below. **Nothing writes through either hazard
today.**

- **`P932TrainingLoadoutTests.PrivateCore`** (`tests/Allegiance.ClientCore.MonoGame.Tests/P932TrainingLoadoutTests.cs:23-32`):
  clones the core, replaces only `PartTypes`/`HullTypes`/`MissileTypes`; keeps the shared `Constants`
  and the other tables. Writes today: none — the class writes only the three replaced tables (no
  `Constants`/`StationTypes`/… write exists in the file). **Fixed with `OwnCoreArtRoot`**: the test
  that clones now boots `TrainingHost` on `OwnCoreArtRoot.Path()`
  (`P932TrainingLoadoutTests.cs:39-44`), so the host's core is a private cache entry and the clone
  can never reach the shared one. 3 of 3 alone pass.
- **`CoreConstantOverride`** (`tests/Allegiance.Core.Tests/CoreConstantOverride.cs:14-29`): clones the
  core and detaches `Constants` (the only thing its users write), but keeps the shared type tables.
  Writes today: none — its five users (`P739TimerLiveTests.cs:61,89`, `P650ServerRulesTests.cs:29,54,94`,
  `P904CertificationTests.cs:116-117,186`, `P869bReviewTests.cs:127`,
  `MineCrossSideVisibilityLiveTests.cs:142`) write constant slots only. `OwnCoreArtRoot` would also
  fit their boot configs if a type-table write were ever added; that five-class sweep was not done
  (no writes today; out of this job's scope).
- **The `src/`-side twin (described, not changed):** `StaticCore.WithFloatConstant`
  (`src/Allegiance.Core/Model/StaticCore.cs:55-62`) via `Mission.SetFloatConstant`
  (`src/Allegiance.Core/Model/Mission.cs:161`) — `MemberwiseClone`, keeps the shared type tables.
  `TrainingHost` calls it at boot (`src/Allegiance.SinglePlayer/Training/TrainingHost.cs:266-267`),
  so the training mission's core shares its type tables with the cached `PCore014` entry. Nothing in
  `src/` writes a type table through a core today (every indexed access in `src/` is a read;
  purchases only read, `TrainingHost.Purchase.cs:60`). A future type-table write through a training
  mission would reach the shared instance.

## 5. Proof and state of the tree

- Before: 4 fails / 480 runs (unpatched). The only code change is the one-line P932 art path above —
  a different project and test; it cannot affect this flake, so an equal-size "after" batch would
  measure nothing. The instrumented batch (1 fail / ~420) is additional evidence, not a fix proof.
- Builds: `Allegiance.Core.Tests` and `Allegiance.ClientCore.MonoGame.Tests`, 0 warnings, 0 errors.
- `Rejoined_player_accumulates_time_across_stints_in_roster`: 3 of 3 alone, after the diagnostic was
  removed (the tree carries no diagnostic code — `git status` shows only the P932 change and the
  brief).
- Logs of every run: `/tmp/tf18/logs` (480-run batch) and `/tmp/tf18/huntlogs` (instrumented batch),
  outside the repo.

## 6. What I did not check

- The failing run's `[conn-drop]` reason — the one missing piece (§3). No fix was applied, so no
  before/after pair at 480 runs each.
- No fast suite, no bot matches, no `tools/build-tools.sh`, no AOT publish (the brief replaces the
  gate). Only the named tests plus the batch were run.
- The other four classes in the batch did not fail in any run; their own stability was not re-examined.
- Whether a five-way-sweep of `CoreConstantOverride` users onto `OwnCoreArtRoot` is warranted.

## Found on the way (one line each)

- `Bot.ShipAssignment` records **any** received SET_CLUSTER as the bot's own assignment without an
  ownership check (`src/Allegiance.Bot/Bot.cs:1972-1980`); harmless today because the server only
  sends SET_CLUSTER to the owning connection (`Server.Combat.cs:3097-3110`, `Server.Docking.cs:710,2592`,
  `Server.Lobby.cs:6098-6110`), but it is a trap for any future fan-out of SET_CLUSTER.
- `dotnet test` swallows the in-process server's `Console.WriteLine` output; capturing it needs a
  test-side `Console.SetOut` (as `MA018BReconnectOfferTests.cs:116` does), and four workers must not
  share one capture file.
- The batch's own disposal races produce `[conn-drop] … reason=SendError` in ~15% of runs
  (47/~400) — expected, but indistinguishable from a real drop without the run's own log.
