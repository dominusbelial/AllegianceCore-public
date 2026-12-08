# RS-H54 — Rust server port: teams, owner and mission parameters

Hermes lane; base `54a42804` (master + RS-H53 mission join). No commits, pushes or
stashes; every change is left in the working tree. Time cap 5 h.

Clock note (honest): the brief asks for this report first; the session created it
late (the code and oracle were written first), so the per-item boundaries below
are the UTC mtimes of the artifact or log that ended each stage — taken with
`date -u` and `stat` on the host clock (`-05:00`). No boundary is claimed that no
artifact backs.

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Teams (`session/team*`) | done | 2026-12-08T02:12Z | 2026-12-08T04:22Z | `src/session.rs` + `session/team/{mod,wire}.rs` (one additive `pub mod team;` line); `cargo test --test team` 6/6 ×3 alone; owner growth/shrink, alliances, owner transfer, leader succession, squads, locks, auto-accept, rank bounds all byte-equal against the unchanged C# server below |
| 2. Differential | done | 2026-12-08T02:40Z | 2026-12-08T04:20Z | `python3 tools/rs-team-oracle/check.py`: 13 scripts / 158 rows / 10,580 per-recipient packets byte-equal (new mission definition bytes, lobby dirty marks and every membership event in order) against saved goldens |
| 3. Real session | done | 2026-12-08T02:50Z | 2026-12-08T02:58Z | `python3 tools/rs-team-oracle/live.py`: two unchanged `TcpTransport` clients log on, join and one changes a mission parameter against the Rust harness and the unchanged C# server; 381 join frames per client plus the post-burst team messages byte-equal after the two named per-run clock fields |
| 4. Negative controls | done | 2026-12-08T03:05Z | 2026-12-08T03:05Z | two real source mutants (disposable crate copy) caught and named by step, recipient and field (`check.py` output below) |
| 5. Performance note | done | 2026-12-08T03:05Z | 2026-12-08T03:08Z | Rust release vs C# Debug: 0.47 µs / 0.10 µs per parameter change / membership relay, 27 / 7 allocations per accepted op, 0 allocations for a refused edit (below) |
| 6. *(reserved)* | n/a | — | — | the brief reserves this item |
| 7. Ledger and glossary | done | 2026-12-08T03:10Z | 2026-12-08T03:19Z | glossary bullet; 6 `changes.csv` rows, commit `PENDING`, owner (7th field) `RS-H54` on every row incl. the audit row; 404 rows validated with Python `csv` (11 fields each, LF only); parity `docs/parity/rs-h54-teams.csv` 25 rows validated by `scripts/parity-scorecard.py` |
| Verification (gate) | see table | 2026-12-08T03:10Z | 2026-12-08T03:19Z | full table below |

## What landed

`src/Allegiance.Server.Rust/src/session/team/mod.rs` + `team/wire.rs`, declared by one
additive line in the shared `session.rs`, layered on the fixed RS-H53 join plane (called,
never modified):

- **Mission parameters** (`FM_CS_MISSIONPARAMS(113)`, native `FedSrv.CPP:7518-7597`,
  `fsmission.cpp:1796-1895`): owner-only gate, the `Invalid(true)`/club/lock-open/total-max
  echo guards, the `STAGE_NOTSTARTED` gate, `SetMissionParams` (IGC-static identity and
  club flag preserved; team shrink destroys sides with `QSR_SideDestroyed` boots and
  `SIDE_INACTIVE(68)`; grow creates sides through `InitSide`/`AddSide` with the slot's
  `rgCivID`, the native `Team N` name and the six-slot palette, then re-publishes
  `SIDE_ROSTER(211)`; the squad-game flip maintains/clears squads; `UpdateAlliances(NA, NA)`;
  side readiness recompute; rank-window boots with `QSR_RankLimits`), the whole-mission
  `MISSIONDEF(38)` re-advertisement (864 bytes: params block, cookie, owner, stage, leaders,
  per-side roster arrays) and the lobby dirty version.
- **Team info** (`FM_CS_SET_TEAM_INFO(15)`, native `FedSrv.CPP:7430-7467`): stage/lock gate,
  the four `TrapHackBoot`s, the leader race check, squad re-point vs. `SetSideName`
  (truncated to `c_cbName-1 = 24`, relayed with the side's squad id).
- **Owner** (`FM_CS_SET_MISSION_OWNER(123)`, native `FedSrv.CPP:7690-7715`): bot-authenticated,
  own side in range, target side leader exists, whole-mission `SET_MISSION_OWNER(123)`.
- **Locks** (`LOCK_SIDES(44)`/`LOCK_LOBBY(43)`, native `FedSrv.CPP:6940-6962`), **auto-accept**
  (`AUTO_ACCEPT(52)`, native `FedSrv.CPP:6908-6936` + `fsmission.cpp:4974-5011` sweep).
- **Alliances** (`CHANGE_ALLIANCE(196)` + `UpdateAlliances`, native `fsmission.cpp:5638-5811`):
  the native bitmask merge/validation algorithm, unconditional `CHANGE_ALLIANCES(197)`; the
  extra owner gate is the stated C#-port policy (`Server.Dispatch.cs` P190 divergence).
- **Side switch / invite accept-decline** (`POSITIONREQ(39)`/`POSITIONACK(41)`, native
  `FedSrv.CPP:6692-6747`, `fsmission.cpp:4749-4769`): `CheckPositionRequest` order (defections,
  lock, paused, invitation, base, cap, imbalance/rank balance, squad gates), requester-only
  refusals, the pending park (`QUIT_SIDE(126 QSR_SwitchingSides)` + `POSITIONREQ(40)`), accept
  (`JOIN_SIDE(125)` + `SendSideTechToPeer`'s `CREATE_BUCKETS(191)`/`BUCKET_STATUS(65)` to the
  switcher) and decline (`DELPOSITIONREQ(42 DPR_Rejected)`).
- **Leader change / leave** (`HandleLeaderSuccession`, native `fsmission.cpp:848-1160`,
  `RemovePlayerFromMission` `:460-525`): successor promotion, owner migration, the pre-start
  emptied-side `AUTO_ACCEPT(52)`, the leaver's `QUIT_MISSION(124)` and pending-request rejects.
- **Squads** (`fsmission.cpp:1612-1641,1683-1739`): `SetSideSquad` boots non-members
  (`QUIT_SIDE(126 QSR_SquadChange)`), `MaintainSquadLeadership`, the FNV-1a wire squad id.

No dependency was added; `#![forbid(unsafe_code)]` is untouched; the shared `wire/` modules
are called, never edited. Mission-parameter edits and membership relays allocate (they build
relay packets, exactly like C#); a refused edit returns an empty vector and allocates nothing
(measured below). There is no per-tick team hot path: the team plane is driven by inbound
messages only, and the RS-H53 drain's steady state stays at 0 allocations.

Item 1 run output (`cargo test --locked --test team`, three identical runs with `TMPDIR=/tmp`):

```
test result: ok. 6 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
```

## Item 2 — differential (ordered per-recipient packets, byte for byte)

`python3 tools/rs-team-oracle/check.py` (strict, goldens saved from the C# arm):

```
wrong-role.script: 14 rows / 733 packets byte-equal
wrong-stage.script: 12 rows / 735 packets byte-equal
grow-3-sides.script: 12 rows / 747 packets byte-equal
alliance-3.script: 14 rows / 739 packets byte-equal
owner-transfer.script: 11 rows / 735 packets byte-equal
switch-request-accept.script: 12 rows / 1062 packets byte-equal
switch-request-decline.script: 12 rows / 747 packets byte-equal
lock-sides.script: 11 rows / 736 packets byte-equal
team-imbalance.script: 12 rows / 736 packets byte-equal
rank-bounds.script: 11 rows / 738 packets byte-equal
squad-join-boot.script: 14 rows / 1070 packets byte-equal
leader-leave.script: 10 rows / 738 packets byte-equal
leader-succession.script: 13 rows / 1064 packets byte-equal
negative control skipped-owner-check: caught at wrong-role step {'step': 8, 'op': 'missionparams'} packet {'recipient': 11, 'fmid': 197} field [8].packets.length
negative control wrong-side-count-rule: caught at grow-3-sides step {'step': 8, 'op': 'missionparams'} packet {'recipient': 11, 'fmid': 197} field [8].packets[0].messages[0].hex
H54 independent team/owner/params oracle clean (158 scripted rows, 10580 per-recipient packets, 13 scripts)
```

Each row is the ordered list of packets `{recipient, messages[{fmid, hex}]}` plus the seat /
side / owner / leader / squad state **and the lobby dirty marks** (`lobbyMarks`, the observable
form of `Server.LobbyDirtyVersion` counted from the adoption step). The dirty marks are bumped
at the same native `SetLobbyIsDirty` sites: `SetMissionParams`, `SetSideSquad`, the team-lobby
park and side change of a switch, `SetMissionOwner`, `LOCK_SIDES`/`LOCK_LOBBY`, `AUTO_ACCEPT`
and a player release — so the C# 2→3→4 rise over a grow/shrink and the 2→5 rise over a
squad flip + switch + re-point are both byte-equal, not merely the packets. Both arms start from the same C# `probe` world dump and
the same mission params block. Cases from the brief: wrong role, wrong stage, legal 2→3 side
growth (and the 3→2 shrink), leave, side switch, team imbalance and lock, owner transfer,
leader change, invite accept/decline, squad join/boot — all present. The C# arm is the
unchanged server's `TestProcessDatagram` replay on a booted mission with the production
`ParamsOf`/`SetMissionParams`/`UpdateAlliances`/`CheckPositionRequest` paths, captured through
the server's own `_testSendCapture` hook. Two harness-only seams are stated and tested, not
production changes: the rank override writes the public `PlayerScore.Rank`, and the squad
claims are injected into `_peerIdentities` exactly as a verified join token would (the signed
token path is RS-H33's oracle). The `SET_MISSION_OWNER` gate is exercised by adding the peer to
the server's `_botAuthenticated` set (the native `isBot == true` gate).

## Item 3 — real session (unchanged clients)

`python3 tools/rs-team-oracle/live.py`:

```
client a join-sync: 381 frames byte-equal (... ids ending 121, 123, 37, 90, 90, 155)
client a team: 4 frames byte-equal (125, 121, 197, 38)
client b join-sync: 381 frames byte-equal (... ids ending 121, 123, 121, 37, 90, 90, 155)
client b team: 2 frames byte-equal (197, 38)
evidence: .scratch/rs-h54-live
```

Two unchanged `Allegiance.Core.Transport.TcpTransport` clients log on, pick side 0 and side 1,
receive the whole not-started lobby/join burst, and the first re-sends the `MissionParams`
block it read from its MISSIONDEF with the shipped codec (concession goal + a smaller
per-team cap). The Rust harness (`examples/team_serve`, RS-H25 reader + RS-H27 writer) and the
unchanged C# server produce the same streams: the join prefix is byte-equal after zeroing the
two named per-run fields — `ServerShipUpdate.time` (SET_CLUSTER bytes 14:18) and
`ShipStatus.StateTime` (SHIP_STATUS bytes 20:24) — and the post-burst team messages
(MISSIONDEF, CHANGE_ALLIANCES, the leader/owner/join announcements) are byte-equal. No other
field is normalised.

## Item 4 — negative controls

Both controls compile a real source mutant in a disposable copy of the crate (the tree is
never mutated) and are named by step, recipient and field — see the two `negative control`
lines above:

- **skipped role check** — the owner guard removed from `mission_params`: the non-owner
  `wrong-role` step emits the relay it must not (`[8].packets.length`, first extra packet
  recipient 11, fmid 197 CHANGE_ALLIANCES).
- **wrong side-count rule** — the growth condition changed to skip the side creation: the
  `grow-3-sides` step's first relay differs at `[8].packets[0].messages[0].hex` (recipient 11,
  fmid 197), i.e. the side table is now wrong.

## Item 5 — performance note (report only)

No production setting changed. Rust is the `--release` example with the counting global
allocator; the C# arm is the oracle's Debug build (the unchanged server as it ships in tests),
both with four seated peers:

| Measurement | Rust release | C# Debug |
| --- | ---: | ---: |
| Mission-parameter change (per op, 4 peers) | 0.490 µs | 62.2 µs |
| Membership relay (`SET_TEAM_INFO`, per op) | 0.103 µs | 7.30 µs |
| Allocations per accepted parameter change | 27 (5.25 kB) | n/a (Debug, not instrumented) |
| Allocations per membership relay | 7 (278 B) | n/a |
| Refused edit (non-owner), per op | **0 allocations / 0 bytes** | n/a |

Packets emitted: 8 per parameter change (2 peers × SIDE_INACTIVE/SIDE_ROSTER/CHANGE_ALLIANCES/
MISSIONDEF) and 2 per rename. The C# figures are single-shot Debug timings and noisy; the
allocation columns and the zero-allocation refusal are the meaningful comparison.

## Item 7 — ledger and glossary

- Glossary: one additive `- **Rust teams, owner and mission parameters (RS-H54)**` bullet in
  the Rust server port section.
- `docs/TEST_FLAKES.md`: one append-only `RS-H54 Fast receipt` section — the same ledgered
  P1091 software-GL pair plus the three contention families (P817 allocation, P864d relay,
  NpcWingman lead gate), each isolated **47/47 pass in 3/3 runs**; no new family or signature.
- `docs/plans/rust-server/ledger/changes.csv`: 6 appended rows — the classifier's audit row
  (owner changed to `RS-H54`) plus one per concern (team module + session line, proof driver
  and harness, oracle tooling, tests + owned target blocks, parity/glossary/flakes/ledger/report).
  Every row has commit `PENDING`, owner (7th field) `RS-H54`, `verifier` `Claude (review)`.
  Validated with Python `csv`: 404 rows, every row 11 fields, 6 rows owner `RS-H54`, 6 rows
  `PENDING`, no CR bytes.
- `docs/parity/rs-h54-teams.csv`: 25 rows (`implemented`, weight 1–2, reachability
  `test-only`), LF only; `scripts/parity-scorecard.py` reports the file as valid and
  `test-only: 25 rows; 25 eligible; 25 implemented; implemented weight 35` (test-only rows
  earn no headline credit, as with RS-H34/RS-H53).

## Verification gate

Host: shared box; Rust tests use `TMPDIR=/tmp`; .NET builds use
`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false` and
`-p:NuGetAudit=false`. No `src/Allegiance.Server` or `src/Allegiance.Core` production file
changed (the oracle's rank/identity/bot seams are test-harness state only), so no C# seam and
no rig AOT publish applies.

| Check | Result |
| --- | --- |
| `cargo fmt --check` | clean |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | clean |
| `cargo test --workspace --locked` ×3 (`TMPDIR=/tmp`) | all 62 test targets `ok`, 0 failed, identical across the runs |
| `cargo test --locked --test team` ×3 alone | 6/6 passed each run |
| `cargo deny --locked check` | **not available** — `cargo deny` is not installed on this host |
| `dotnet build AllegianceCore.slnx` (`-p:NuGetAudit=false`) | Build succeeded: 0 warnings, 0 errors |
| `tools/build-tools.sh` | green: all 185 tool projects built, 0 warnings, 0 errors |
| `tools/rs-team-oracle/check.py` (new) | clean: 13 scripts, 158 rows, 10,580 packets; 2 controls caught |
| `tools/rs-team-oracle/live.py` (new) | 381 join frames per client + 4/2 post-burst team frames byte-equal |
| `tools/check-glossary-links.py` | OK (1651 distinct paths checked) |
| `scripts/parity-scorecard.py docs/parity/rs-h54-teams.csv` | valid; 25 rows, `test-only: 25 eligible; 25 implemented; weight 35` |
| `tools/run-tests.sh --tier fast` (ONE run, flocked) | see the fast-tier section below |

### Fast tier (ONE run, `tools/run-tests.sh --tier fast`)

`17,749 tests, 660.7 s, FAIL` — the only reds are the ledgered P1091 software-GL
pair (1920/default Classic `C100F69A43C7A4E8`, Modern `1093B39B5B9BA161`, the exact
signatures in `docs/TEST_FLAKES.md`) plus three load-sensitive Core families: the
fast run recorded `Allegiance.Core.Tests` 6946/3 failed (P817 native-goto allocation,
P864d team-lobby relay and the NpcWingman fire gate) and `MonoGame.Tests` 7119/2 failed
(the P1091 pair). Re-running the three Core classes alone under the tier lock passed
**47/47 in each of three runs** (0.90 s / 0.86 s / 0.95 s), and every one of the three
is already ledgered in `docs/TEST_FLAKES.md` as a contention/allocation flake
(P817: `pass/pass/pass`; P864d: `pass/pass/pass`; NpcWingman: the ledgered live family).
The five `SLOW FAST` timing offenders (SC2NaniteSupport 19.8 s, P796 15.2 s, P814b
20.2 s, P750 14.4 s, P999 14.3 s) all **passed**. Infrastructure checks PASS;
P744 factor 1.242 / limit 12.419 s. Summary: `.scratch/fast-tier.log`
(TRX/logs under the ignored `TestResults/tiers-20261208T035740.608321Z/`).

### Existing oracles (every listed check run, all exit 0)

`rs-igc-oracle/check.py` (14 tests OK), `check_h24.py`, `rs-cvh-oracle`, `rs-oracle/bundles`,
`rs-oracle/schema`, `rs-tcp-oracle`, `rs-ingress-oracle`, `rs-output-oracle`, `rs-udp-oracle`,
`rs-udp-oracle/schedule`, `rs-ws-oracle`, `rs-motion-oracle`, `rs-directory-oracle` +
`live.py`, `rs-stage-oracle`, `rs-identity-oracle` (one `--write` seed then strict, 111 rows) +
`live.py`, `rs-broadphase-oracle`, `rs-crypto-vectors`, `rs-logon-oracle` (seed then strict) +
`live.py`, `rs-narrowphase-oracle`, `rs-join-oracle` (seed then strict, 86 rows / 5532 packets)
+ `live.py`, and the new `rs-team-oracle` `check.py`/`live.py`. Unlike the RS-H53 run there are
no pre-existing reds on this base: the H24 manifest and the H19 catalog fixture are clean at
`54a42804`.

No C# seam, no dependency, no shared-file pin (only owned files pinned/registered), and no
`[[test]]`/`[[example]]` block beyond the three owned registrations (`team`, `team_serve` and
the `team` test target) were added.
