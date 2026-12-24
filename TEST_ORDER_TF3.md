# TF3 — four tests that checked a message before it had to be there

Four tests that fail in the full run, repaired at the root. Tests only: no `src/` change.
Evidence (logs, packet-capture frames): `~/allegiance-evidence/TF3/`.

| Test | Before (20 alone) | After (20 alone) |
| --- | --- | --- |
| `ChaffTests.Live_firing_mounted_probe_launcher_creates_probe_decrements_ammo_and_broadcasts` | 20/20 with the fast `dotnet exec vstest` runner, **19/20** with `dotnet test` (run 5 failed at `ChaffTests.cs:692`) | 20/20 |
| `ThreePeerSeededSessionTests.SeedThreePeers_TwoSameSide_OneCrossSide_DeterministicVisibility` | 14/20 (6 fails, `ThreePeerSeededSessionTests.cs:260`) | 20/20 |
| `BallotVotingLiveTests.Draw_end_to_end_offer_then_accept_then_game_over` | 20/20 alone; 12 copies four-at-a-time under load average 113, none failed | 20/20 (unchanged file) |
| `LivePositionRequestTests.Empty_side_request_auto_accepts` | 17/20 (3 fails, `LivePositionRequestTests.cs:254`) | 15/20 (unchanged file — see cause 4) |

Each line is a separate process, one at a time, `set -a; . ./local.env; set +a`, and
`ALLEGIANCE_PLAYER_SETTINGS` pointed at a temporary `player.json`. Runs are seconds each.

## 1. ChaffTests — the probe test (repaired)

**Checked:** `Assert.Contains(observer.FireExpendables, …)` at `tests/Allegiance.Core.Tests/ChaffTests.cs:692`,
straight after `PumpUntil(… observer.ProbeExports.Count >= 1 …)` at `:681`.

**Which message is checked, and which was waited for.** The check reads the
`FIRE_EXPENDABLE(87)` echo; the wait ended on `EXPORT(26)/OT_probe`.

**What orders them, and what does not.** The EXPORT is sent from `ProbeCreatedEvent`, raised
*inside* `Ship.FireDispenser` (`src/Allegiance.Core/Sim/Ship.Equipment.cs:184`), wired to
`BroadcastExportProbe` (`src/Allegiance.Server/Server.Lifecycle.cs:1022`), which sends it at
`src/Allegiance.Server/Server.Combat.cs:905`. The FE(87) packet is packed and sent only *after*
`FireDispenser` returns (`src/Allegiance.Server/Server.ShipCommands.cs:819`, `833-856`). Both use
the ordered lane (`SendPeer` → key 0, `src/Allegiance.Server/Server.Lifecycle.cs:1207-1216`), so
on the wire the FE is in a **later frame** than the EXPORT. What is not ordered is the client
having decoded that later frame: the test read the FE the instant the EXPORT had been read.
Failure text (before, `before_probe_dotnettest_run5.log`): `Assert.Contains() Failure: Filter not
matched in collection / Collection: []` at `ChaffTests.cs:692`.

**Fix (`ChaffTests.cs:694-701`):** a bounded `PumpUntil` (8000 ticks) for the same FE the check
reads, then the assertion unchanged.

**Same shape elsewhere (not repaired, one line):** the mine sibling has it too —
`ChaffTests.cs:651` (FE read straight after `observer.MineExports`, same send order).

## 2. ThreePeerSeededSessionTests — the three-peer seed (repaired)

Two causes.

**(a) The logon drain order (the brief's cause).** `ThreePeerSeed.Boot` connected and logged all
three peers at once (old `ThreePeerSeededSessionTests.cs:134-138`). The server seats a peer in
the side-select stage in **its own** join order — `AdvanceSideSelection` orders pending peers by
`JoinSeq` (`src/Allegiance.Server/Server.Lobby.cs:6322`) — and nothing orders the arrival of
three separate sockets. The spawn counter that makes peer 0 and peer 1 same-side keys off that
seat order (`:111-121` before this change), so which peer was cross-side was luck, and when it
diverged the helper's own guard threw (`:163-167` before this change; now `:172-176`).

**(b) The checked value.** After the same-side EXPORTs landed the test waited for "any ship in the
table" (`p0.World.Ships.Count > 0 && p1.World.Ships.Count > 0`, old `:252`) and then read
`p1cross.SideId` (`:260`). A ship's side label is filled by later messages: `PLAYERINFO`
(`src/Allegiance.ClientCore/State/ClientWorld.cs:4555-4559`), `JOIN_SIDE`
(`ClientWorld.cs:6041-6052`) and `QUIT_SIDE` (`src/Allegiance.ClientCore/State/ClientWorld.Interface.cs:120`,
which writes -2); the server sends an unseated player's `PLAYERINFO` with `SideId ?? SideTeamLobby`
(`src/Allegiance.Server/Server.Lobby.cs:6217`). The test read the label while it was still -2. Failure text (6 runs):
`Expected: 1 / Actual: -2` at `ThreePeerSeededSessionTests.cs:260`.

**Fix:** (a) log on one peer at a time, waiting for its ship before the next logon
(`ThreePeerSeededSessionTests.cs:134-156`); (b) bounded waits (4000 ticks) for the label each check
reads to be final, in both blocks (`:261-272`, `:284-291`). Every existing assertion stays.

## 3. BallotVotingLiveTests — #draw end to end (not changed: not reproducible)

The lists it reads are `b.Ballots` (`:584`), `a.Ballots` (`:585`) and `a.Chats` (`:609`). The test
already carries the TF1 receipt barrier (`ReceiveThroughCurrentTick`, `:583` and `:605`): it
flushes the queued broadcasts and then sends an ordered PING marker behind them. The message the
test reads after the marker — the "(Alpha: 1 for)" announcement — is produced in the same tick
that flips the mission to Over: `ResolveBallots` runs at `src/Allegiance.Server/Server.Broadcast.cs:256`,
`AnnounceBallotResult` (`src/Allegiance.Server/Server.Lobby.cs:3480-3484`) →
`SendChatAnnouncement` (`:3489-3520`) → `SendToMissionPeers` (`:2594-2604`) → `SendPeer` key 0,
i.e. the ordered lane that the marker is queued behind.

So I found no read that outruns its message here, and I could not reproduce a failure: 20/20 alone
and 12 copies run four at a time under load average 113, none failed. No fixed tick count and no message count is
involved, so nothing was weakened by leaving it. If the ledger's entry is right, the failure is
not in this file's ordering.

## 4. LivePositionRequestTests — empty-side auto-accept (cause found, test left alone)

**Checked:** `Assert.Empty(b.DelPositionReqs)` at `tests/Allegiance.Core.Tests/LivePositionRequestTests.cs:254`
(and `Assert.Empty(b.PositionReqs)` at `:253`), after the seat and the TF1 drain at `:246`.

**Cause — not this pattern, and not the test.** The bot harness sends `POSITIONREQ(NA = -1)`
**twice**. `MaybeAutoSelectSide` (`src/Allegiance.Bot/Bot.cs:1393-1400`) checks and sets
`_autoSideSelectSent` **outside** the session's `_gate`, and it is called from the `ShipAssignment`
getter (`Bot.cs:240-247`); the receive thread sends the same auto-pick **inside** `lock (_gate)`
when `LOGONACK` validates (`Bot.cs:1955-1968`). Both can pass the flag, so two NA requests go out.
The second arrives after the peer is seated; the server answers it exactly as native does — a
request whose side does not resolve gets `DELPOSITIONREQ(iSide, DPR_SideGone)` to the requester
only (native `FedSrv/FedSrv.CPP:6688-6704`; port `src/Allegiance.Server/Server.Dispatch.cs:1043-1051`).

**Evidence.** A server packet capture of a failing run (`position_capture_frames.txt`) shows
`POSITIONREQ(39)` with `iSide = -1` at frames 5 and 379, the `DELPOSITIONREQ(shipID 8098, iSide -1,
reason 14 = SideGone)` at frame 380 (right behind the second), and the test's own `iSide = 1`
request at frame 607. Before: 3/20 failures, all at `:254` with
`Collection: [DelPositionReq { Reason = SideGone, ShipId = 8098, SideId = -1 }]`.

**Left unchanged** because the test's assertions are right and the defect is in `src/Allegiance.Bot`,
which this brief puts out of scope. The one-line fix for a `src`-scope task: hold `_gate` across the
flag check-and-set in `MaybeAutoSelectSide` (a getter should not send at all). After: 15/20 with the
same failure (unchanged code, so the rate moved with the machine, not with this task).

## Text for `docs/TEST_FLAKES.md` (do not edit the file itself)

```markdown
## TF3 — four tests that checked a message before it had to be there (2026-12-24)

Tests only, no `src/` change; report [TEST_ORDER_TF3.md](../TEST_ORDER_TF3.md). 20 runs each alone,
one at a time, with the artwork path set. Evidence: `~/allegiance-evidence/TF3/`.

| Method | Seen | Alone, before | Alone, after | Cause |
| --- | --- | --- | --- | --- |
| `ChaffTests.Live_firing_mounted_probe_launcher_creates_probe_decrements_ammo_and_broadcasts` | empty collection | 1/20 (19/20 pass, `dotnet test` runner) | pass 20/20 | the FE(87) echo is read as soon as the probe's EXPORT(26) lands, and the FE is a later frame (ChaffTests.cs:681,692) |
| `ThreePeerSeededSessionTests.SeedThreePeers_TwoSameSide_OneCrossSide_DeterministicVisibility` | logon drain order | 6/20 fail (`Expected: 1 / Actual: -2`) | pass 20/20 | three logons at once (seat order by server drain order) plus a side label read while still parked at -2 (:252/:260) |
| `BallotVotingLiveTests.Draw_end_to_end_offer_then_accept_then_game_over` | empty collection | pass 20/20; 12/12 at 4 concurrent | pass 20/20 | not reproduced here: every read is behind the ordered receipt marker; not repaired |
| `LivePositionRequestTests.Empty_side_request_auto_accepts` | counted messages | 3/20 fail (3 → capture shows it) | 5/20 fail (unchanged) | `Bot.MaybeAutoSelectSide` (src/Allegiance.Bot/Bot.cs:1393-1400) sends POSITIONREQ(NA) twice outside `_gate`; the stray is answered DPR_SideGone. Needs a one-line src fix; test left as it is. |

Also seen (one line, not repaired): `ChaffTests.Live_firing_mounted_mine_launcher_creates_mine_decrements_ammo_and_broadcasts`
reads its FE(87) echo straight after the mine EXPORT, the same send order (ChaffTests.cs:651).
```

## What I did not check

- No full suite, no fast tier, no bot matches, no `tools/build-tools.sh`, no AOT publish (per the brief).
- Only the two test projects I touched were built (`Allegiance.Core.Tests`, `Allegiance.ClientCore.Tests`,
  0 warnings, 0 errors), and only the four tests plus the capture probe were run.
- Ballot test: no reproduction under load, so no proof either way.
- Position test: the failure is still there; the fix belongs in `src/Allegiance.Bot`.
- The mine sibling test was not repaired or measured.
- A property getter that sends (`Bot.ShipAssignment` → `MaybeAutoSelectSide`) is the shape that
  made cause 4 possible; that is a `src` note for whoever takes the fix.

## Added at the review

- The bot no longer asks for a side twice: `MaybeAutoSelectSide` checks and marks the request under the same lock as the receive thread.
- The mine test in `ChaffTests` waits for its message in the same way as the probe test.
