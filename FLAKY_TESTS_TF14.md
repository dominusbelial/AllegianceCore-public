# TF14 — two old races in tests (first one fixed)

## 1. `MA043HitLocationTests.Tick_hashes_and_published_packets_are_identical_with_the_log_on`

### What differs

The test runs the same 32-tick crowded scenario twice in one process (hit log off, then on) and compares
three things: the journal records (`Assert.Equal(off.HashRecords, on.HashRecords)`, 6,944 S/O records),
the published-packet digest (`CaptureDigest`) and the canonical world digest (`WorldDigest`)
(`tests/Allegiance.Core.Tests/MA043HitLocationTests.cs:403-420`).

Only the **published-packet digest** differs. In every failing run the journal records and the world
digest are equal: the match itself is bit-identical with the log on. That is the same signature the
ledger recorded for the MA045A batch ("published-packet digest differs; world and tick hashes agree").

### Why — the publisher, not the hit log

The published bytes are not a function of the simulation. The server has one publishing thread
(`src/Allegiance.Server/BroadcastSnapshot.cs:117-119`, `Run` at `:251-350`); each tick's snapshot is
`Submit`ted (`:132-187`) and its deliveries are encoded there with `Parallel.For` on the *thread pool*
(`:273-285`). Two normal, designed behaviours make the published set depend on how much CPU that thread
gets:

- `Submit` coalesces into a snapshot that is still pending and drops the keyed streams it supersedes
  (`:138-170`, counter `DroppedStreamFrames` at `:159`).
- At send time the publisher skips a keyed delivery whose stream a newer pending snapshot already carries
  (`:294-312`).

The offer hashes are recorded from the snapshot *before* `Submit` (`src/Allegiance.Server/Server.BroadcastSnapshot.cs:181`
then `:186`; `Server.TickHashes.cs:270-323`), which is why the records stay identical when frames are shed.

So the two runs are set up the same, and nothing in `src/` is shared between them — the sim, the RNG
ordinals and the callback sequence agree in all 6,944 records of every pair. What is shared is the CPU:
the run whose publisher fell behind publishes a different packet set.

### Reproduction

The naked batch did **not** reproduce here: 30 runs of `MA043 + CombatDamage + CombatShield + NaniteRepair`
in one process, four copies side by side, 0 failed (load 5.8-8.2 on 16 cores); the ledger's 2 of 12 was
written at much higher load. A `--no-build` run of the same batch after the fix: 16 runs, 0 failed.

The race is reproducible deterministically with the publisher's own stall seam
(`BroadcastPublisher.BeforeEncode`, `BroadcastSnapshot.cs:102`): stall only the second run's publisher by
200 ms per snapshot. 3 of 3 runs:

```
BEFORE: run 1 coalesced=0 dropped=0 published=32 | run 2 coalesced=29 dropped=644 published=3
        captureEqual=False  worldEqual=True  recordsOff=6944 recordsOn=6944  records equal
AFTER : run 1 coalesced=0 dropped=0 published=32 | run 2 coalesced=0  dropped=0   published=32
        captureEqual=True   worldEqual=True  recordsOff=6944 recordsOn=6944  records equal
```

Run 2 published 3 of 32 snapshots: from the second tick on, a new snapshot was submitted while the
previous one was still pending, so its frames were coalesced away or shed. Logs:
`~/allegiance-evidence/TF14/probe-run-{1,2,3}.log`.

### Fix — the test (not `src/`)

Wait for the publisher's state instead of hoping the timing is kind. `StateHashScenario` gained an opt-in
`DrainPerTick` (`tools/rs-oracle/state-hash-runner/Scenario.cs:51-57`): after every tick the scenario waits
for the publisher's queue to drain (`:179-190`, `Server.TestPublisher` seam `Server.BroadcastSnapshot.cs:20`),
so every frame of the tick is published before the next tick can supersede it. The drain is excluded from
the reported tick mean. The MA043 comparison turns it on for **both** runs
(`MA043HitLocationTests.cs:403-420`); nothing was weakened — the same assertions compare the same
quantities, now free of the scheduling term. Default `false`: the perf runner and the other scenarios record
exactly what they did before.

Verification: `MA043HitLocationTests` alone 3/3 (22 cases, 15 s each); stall probe 3/3 fail-before /
pass-after; company batch 16/16 after. Evidence: `~/allegiance-evidence/TF14/`.

### Could two matches on one server disturb each other?

On the wire only: one publisher thread per server serves every mission, so a heavy match delays a light
match's snapshots and the light match loses superseded latest-wins frames (guaranteed own-ship poses only
when a newer one is pending). No authoritative state is touched — the journal records and the world digest
were equal in every probe pair. That is the port's own shedding design (P608/P788c), not a fault; it is a
latency coupling to know about, and the reason the digest is not a stable observable under load.

### Same flaw elsewhere (one line)

`RSH04StateHashTests.Recorder_off_produces_the_same_packets_and_state` and
`MA041MovementReportTests` compare `CaptureDigest` the same way, so they can flake the same way under load;
both could pass `DrainPerTick = true`. **Done at the merge**, for every in-process run of the first.

## 2. `GameOverPlayersWireTests.Rejoined_player_accumulates_time_across_stints_in_roster`

Not reproduced and not changed (no time left). The failing read is
`server.Ships.First(s => s.Ship.Id == b.ShipAssignment!.Ship.ShipId)`
(`tests/Allegiance.Core.Tests/GameOverPlayersWireTests.cs:471`; the rejoin has the same shape at `:513`).
It reads the server's live-ship table (`Server.Ships` = `_peerShips.Values`, `src/Allegiance.Server/Server.cs:1019`)
immediately after `PumpUntil` saw the *client-side* assignment message, so the test reads a server state that
has not arrived yet; it should pump until `server.Ships` holds that ship id.

## What I did not check

- No reproduction under real host load (forbidden here); the rate is from the ledger.
- Only the four named test classes were run (plus the temporary probe, removed). No fast suite, no AOT publish.
- The rest of `MA043HitLocationTests` and the damage/shield/nanite classes were not changed.
