# RS-H57 — reconnect grace and side departure (Rust server port)

Session 57 of 82. Base `f02ca81b` (master + RS-H52A victory/ties and RS-H52B
restart/rotation, merged). Home: `src/Allegiance.Server.Rust/src/session/resume*`
(declared with one line in `src/session.rs`) and `tools/rs-resume-oracle/`.
C# is the oracle; native has **no reconnect grace**, so every rule below is
classified native or C#-port policy.

Time cap 5 h. Started 2026-12-09 15:26 (-05), finished 17:15 (-05). No C# production source, client
code, `wire*`/`net*`/`transport*`, `sim`/`collision`/`session`/`rules`/
`visibility`/`broadcast`/`service` module, existing oracle, manifest, dependency
or shared manifest pin was modified; `Cargo.toml` gained only owned `[[test]]` /
`[[example]]` blocks.

## Brief items

| Item | Done? | Evidence |
|---|---|---|
| 1. Reconnect grace and departure (`session/resume*`) | done | `src/Allegiance.Server.Rust/src/session/resume.rs` + `resume/{model,wire,engine}.rs` (1,383 lines); tests `resume.rs` 16/16 and `resume_alloc.rs` 2/2, 3× alone; `cargo clippy … -D warnings` clean; `cargo fmt --check` clean |
| 2. Differential C#/Rust over the scripted battery | done | `python3 tools/rs-resume-oracle/check.py --write` then strict: 12 scripts, 65 rows, 69 resume-plane packets, all byte-equal (below) |
| 3. Negative controls | done | `lease-never-expires` caught at `rejoin-after-expiry` step 0 field `state.leases[0].expiresMs`; `rejoin-skips-epoch-check` caught at `stale-epoch-rotation` step 4 field `outcome` |
| 4. C# goldens `P813cReconnectGraceTests`, `P1026SideDepartureTests` 3× alone | done | 29/29 passed 3× alone (load average 13.5); an earlier attempt hit the ledgered load flake `P813cReconnectGraceTests.Voluntary_logoff_is_immediate_and_reports_quit`, which then passed 5/5 alone — see below |
| 5. Ledger + glossary + parity CSV | done | 4 `changes.csv` rows appended (commit `PENDING`, owner `RS-H57` on every row incl. the classifier audit row; validated 569 lines (568 data rows) × 11 fields by Python `csv`); `docs/parity/rs-h57-resume.csv` 21 rows LF; GLOSSARY bullet + `tools/check-glossary-links.py` OK |

Item work windows (clock times from `date`): item 1 15:33–17:00; item 2
15:56–16:31; item 3 16:11–16:12; item 4 16:13–16:57; item 5 16:18–17:02.
Finished 2026-12-09 17:15 (-05), inside the 5 h cap.

## What changed

- `src/Allegiance.Server.Rust/src/session/resume.rs` — module doc, submodules,
  re-exports, native/port provenance.
- `src/Allegiance.Server.Rust/src/session/resume/model.rs` — seats/ships/leases/
  missions/sides/counters, the shared `rules::rotation::Latches` cache catalog.
- `src/Allegiance.Server.Rust/src/session/resume/wire.rs` — LOGONACK,
  SHIP_DELETE, PROMOTE, SET_TEAM_LEADER, SET_MISSION_OWNER, QUIT_MISSION,
  QUIT_SIDE, GAIN_FLAG, AUTO_ACCEPT, DELPOSITIONREQ encoded through
  `crate::wire` (the shared schema), values chosen as the C# sites choose them.
- `src/Allegiance.Server.Rust/src/session/resume/engine.rs` — the state machine:
  `seat`, `disconnect` (park gate / `RetireDepartedPeer`), `rejoin`,
  `advance` (the per-tick sweep), `rotate` (drops leases, calls RS-H52B's
  `Retirement` for the ship caches), `depart_side` (`LeaveSideForSwitch`).
- `src/Allegiance.Server.Rust/src/session.rs` — one line: `pub mod resume;`.
- `src/Allegiance.Server.Rust/Cargo.toml` — one `[[example]]` + two `[[test]]`
  blocks, additive, no dependency.
- `tests/Allegiance.Server.Rust.Tests/resume.rs`, `resume_alloc.rs`.
- `tools/rs-resume-oracle/` — C# driver (`Program.cs`, `Probe.cs`, `Diff.cs`),
  Rust driver (`main.rs`, `driver.rs`), `check.py`, `make_scripts.py`,
  committed `world.json`, 12 committed `scripts/*.json`, 12 committed
  `goldens/*.json`, csproj.
- `docs/reports/RS_H57_RECONNECT_RETIREMENT.md`, `GLOSSARY.md` (one additive
  bullet), `docs/parity/rs-h57-resume.csv`, `docs/plans/rust-server/ledger/changes.csv`
  (4 appended rows).

## Native vs C#-port classification

| Rule | Native | Class | P-task |
|---|---|---|---|
| A dropped connection deletes the player and its ship at once | `FedSrv/FedSrv.CPP:4549-4566`, `FedSrv/fsship.cpp:58-68` | native | — |
| A LOGOFF deletes the player inside the handler, never a timeout | `FedSrv/FedSrv.CPP:5801` | native | — |
| An unrequested drop parks the seat for a window and defers the native delete | no native equivalent | C#-port policy | P813c |
| The resume token rides a LOGONREQ port extension (32 bits, second factor) | `Inc/Messages.h:43-44` (`dwCookie` selects the mission only) | C#-port policy | P883 |
| One held seat per (mission, name); a second same-name drop is refused, never overwriting | — | C#-port policy | P966 (P963-05) |
| A wrong token refuses only the claimant; the parked seat stays resumable | — | C#-port policy | P966 |
| Duplicate-name rejoin refusal-as-flag (native USEAUTH removes the old player) | `FedSrv/FedSrv.CPP:602-629` | C#-port policy (LOB-0033) | P966/P1026 |
| A resumed seat carries the parked verified account | — | C#-port policy | P808a |
| A parked ship coasts with neutral controls and cleared state bits | `Igc/igc.h:1666-1670`, `Igc/shipIGC.cpp:2308-2348` | C#-port policy (decision) | P813c |
| A parked leader keeps leadership for the window (native promotes at once) | `FedSrv/fsmission.cpp:895-921` | C#-port policy | P813c |
| Expiry runs the native removal: ship delete, succession, QUIT_MISSION | `FedSrv/FedSrv.CPP:4549-4566`, `FedSrv/fsship.cpp:58-68,995`, `FedSrv/fsmission.cpp:895-921` | native | — |
| A rotation discards the parked seats with the world and announces nothing | `FedSrv/fsmission.cpp:2604-2622` | C#-port policy (calls RS-H52B) | P813c/P884b |
| A lease from a previous match is refused and its expiry never retires a reused id | — | C#-port policy (epoch = C# mission-object identity) | P813c/P884b |
| Voluntary side departure: flag drop, passenger promotion, succession, QUIT_SIDE, Reset, lobby park | `FedSrv/fsmission.cpp:875-893,904-921,917-1099,1130-1145` | native | — |
| Side emptied pre-start → AUTO_ACCEPT whole mission | `FedSrv/fsmission.cpp:934-941,1158` | native | — |
| Side emptied mid-game → pending requests implicitly rejected | `FedSrv/fsmission.cpp:945-951` | native | — |
| The departing wallet is zeroed/surrendered to the old side | `FedSrv/fsmission.cpp:1042-1068,1141` | native (treasury economics stay RS-H48; wallet zeroing ported) | — |
| Departing from the team lobby is a no-op | `FedSrv/fsmission.cpp:4748-4750` | native | — |
| A resumed WS peer retires its pre-logon deadline | — | C#-port policy | P1023 |
| The grace sweep runs once per tick with zero steady-state allocation | — | C#-port policy | P813c |
| Win-by-inactive-sides after a departure-emptied side | `FedSrv/fsmission.cpp:5371-5427` | native, **RS-H51's plane** (only the deactivation gate is modelled here) | — |

Client-test policies named by the brief (P813c reconnect client UI, P1051, P1106)
are client tests and were not run; the server-side goldens they exercise are
item 4.

## Differential design (what is compared, and the module split)

`tools/rs-resume-oracle/check.py` replays 12 committed scripts through the
unchanged C# server and the Rust plane. The C# driver boots a real server on the
artwork corpus, seats peers through the production logon/position path, arms the
production grace, and drives the real `ReleasePeerWithReason`,
`ReleasePeerOnRequest`, `TryResumeParkedPeer` (and, where a fresh-logon
fall-through would mint ids through the RS-H52B world rebuild, the handler's
first step alone), `AdvanceReconnectGrace`, `DropParkedShipsForMission` (via the
real game-over rotation) and `MoveToTeamLobby`. Every step compares:

* the ordered outgoing **resume-plane packets as raw hex** (recipient included);
* the **lease table** (cookie, name, ship, token, expiry ms, reason, ready,
  carried account);
* the **seat/ship table** (peer, ship id, name, side, station, mission, ready,
  controls-neutral, account, pre-logon pending);
* the **surviving planted latch keys** (teammate export, player info, detected,
  loadout, cross-side status);
* sides/owner/stage, the four grace counters, pending pre-logon deadlines and
  the live+parked ship ids — plus the ids minted in the step ("draws": the grace
  plane itself draws no random numbers; the logon plane's ship-id allocator is
  the only draw and only a fresh fallback consumes it).

Split of ownership, stated so nothing is silently skipped:

* A **rejoin step compares only LOGONACK** — the resume plane's own frame. The
  rest of the frame stream is the RS-H53 join burst the seat replays; it is
  already proven byte-exact by `tools/rs-join-oracle`, and the Rust resume plane
  deliberately does not duplicate it (call-only boundary).
* A **seat step** (scenario setup) is the join plane's seat path; its packets
  are filtered out for the same reason, while its state is compared.
* Fresh-logon fallbacks are driven through the real admission path on both
  arms, so the refusal/welcome ACK bytes and the reserved ship id are compared.
* The **join burst's spurious SET_TEAM_LEADER/SET_MISSION_OWNER** frames (the
  burst's lobby-state block, message ids 121/123, also used by the departure
  path) are exactly why the rejoin step's filter is the ACK id: the alternative
  would have hidden genuine departure announcements.

### Scripted battery

`timely-rejoin-tcp`, `timely-rejoin-ws`, `rejoin-after-expiry`, `wrong-cookie`,
`wrong-token`, `wrong-account`, `name-taken`, `stale-epoch-rotation`,
`logoff-during-grace`, `voluntary-departure-member`,
`voluntary-departure-leader`, `many-peers` (12 peers, 10 drops, expiry sweep,
8 rejoins). The battery covers:

* **timely rejoin (TCP and WS)**: the same ship id 8098 and the same seat kept,
  the parked account carried, the WS pre-logon deadline retired (the seat's
  hull/wallet are game state, not wire-visible; the ship object is the same);
* **rejoin after expiry**: the native removal (`SHIP_DELETE` →
  `SET_TEAM_LEADER` → `SET_MISSION_OWNER` → `QUIT_MISSION`), then a fresh seat
  with a new id;
* **wrong cookie**: no mission → the lease stays parked;
* **wrong token**: refused claimant, lease untouched, a later right-token
  rejoin resumes;
* **wrong account with the right name**: resumed, parked account kept;
* **name taken**: refusal-as-flag, lease kept, the taker seated;
* **stale epoch across a rotation**: the real rotation drops the lease
  (counter +1, ship ids gone); a reimported `ParkedPeer` is refused at rejoin
  (`stale-epoch`, no refusal counter, as C#), and its later expiry retires
  nothing from the new match (wire-id reuse defence);
* **LOGOFF during grace**: resumed then a voluntary quit → immediate
  retirement, never parked twice;
* **voluntary departure (member and leader/owner)**: `QUIT_SIDE` to the
  mission (member) and `SET_TEAM_LEADER` + `SET_MISSION_OWNER` then
  `QUIT_SIDE` (leader), lobby park, station/sector detached.

## Verification (actual runs)

### Rust gates

```
$ cargo fmt --check                          # clean (exit 0)
$ cargo clippy --workspace --all-targets --locked -- -D warnings   # clean
$ cargo test --workspace --locked   (TMPDIR=/tmp)  ×3
run 1 exit=0 failed=0 ok=100 tests=605
run 2 exit=0 failed=0 ok=100 tests=605
run 3 exit=0 failed=0 ok=100 tests=605
$ cargo test --test resume --test resume_alloc   ×3 alone
16 passed / 2 passed, three times
$ cargo deny --locked check                  # cargo-deny is NOT installed on this host
```

`#![forbid(unsafe_code)]` unchanged in `src/lib.rs`.

### New oracle (C# unchanged vs Rust)

```
$ python3 tools/rs-resume-oracle/check.py --write
timely-rejoin-tcp: 5 rows / 1 packet
timely-rejoin-ws: 4 rows / 1 packet
rejoin-after-expiry: 5 rows / 5 packets
wrong-cookie: 3 rows / 1 packet
wrong-token: 5 rows / 2 packets
wrong-account: 3 rows / 1 packet
name-taken: 4 rows / 1 packet
stale-epoch-rotation: 7 rows / 0 packets
logoff-during-grace: 4 rows / 5 packets
voluntary-departure-member: 2 rows / 2 packets
voluntary-departure-leader: 2 rows / 6 packets
many-peers: 21 rows / 44 packets
negative control lease-never-expires: caught at rejoin-after-expiry step 0 field [0].state.leases[0].expiresMs: 31000 != 9223372036854775807
negative control rejoin-skips-epoch-check: caught at stale-epoch-rotation step 4 field [4].outcome: 'stale-epoch' != 'refused'
H57 independent reconnect/departure oracle clean (65 scripted rows, 69 resume-plane packets, 12 scripts)
```

Strict mode (`check.py --no-build`, goldens only as committed files) prints the
same lines and exits 0.

### .NET gate

```
$ dotnet build AllegianceCore.slnx … -p:NuGetAudit=false
Build succeeded.  0 Warning(s)  0 Error(s)
```

```
$ tools/build-tools.sh
build-tools: all 209 tool projects built          (exit 0)
```

C# goldens (`dotnet test tests/Allegiance.Core.Tests`, filter
`P813cReconnectGraceTests|P1026SideDepartureTests`), 3× alone:

```
Passed!  Failed: 0, Passed: 29, Total: 29   (run 1)
Passed!  Failed: 0, Passed: 29, Total: 29   (run 2)
Passed!  Failed: 0, Passed: 29, Total: 29   (run 3)   load average 13.5
```

Two earlier attempts hit the ledgered load flake
`P813cReconnectGraceTests.Voluntary_logoff_is_immediate_and_reports_quit`
under the concurrent lanes; that test then passed 5/5 alone (load average
10.9). The clean 29/29×3 run above is the final gate evidence.

The flake is already recorded in `docs/TEST_FLAKES.md` (same test, load-only,
no reconnect path changed); no C# production code was touched this session.

Existing oracles that touch this area (strict unless noted):

```
tools/rs-join-oracle/check.py --write then --no-build
  H53 independent mission join/roster oracle clean (86 scripted rows,
  5532 per-recipient packets, 12 scripts)
tools/rs-join-oracle/live.py
  join-sync streams byte-equal: 376 frames, 20 distinct ids, 376 messages
tools/rs-logon-oracle/check.py --write then --no-build
  H34 independent logon/ping/leave oracle clean (76 scripted rows, 16 scripts)
tools/rs-logon-oracle/live.py
  streams byte-equal after the named per-run field (6 frames each)
tools/rs-rotation-oracle/check.py
  H52B independent restart/rotation oracle clean (39 scripted rows,
  196 rotation-plane packets, 7 scripts)
tools/rs-ws-oracle/check.py
  every upgrade/peer script byte-equal; negative controls inflight-replaceable
  and fragment-deadline-idle caught; "H31 independent WebSocket framing/queue
  oracle clean" (exit 0)
```

## Unfinished / notes

* `cargo deny --locked check` could not run: `cargo-deny` is not installed here.
* The victory plane after a departure-emptied side is RS-H51's; the battery
  never lets a started mission's side empty, so no RS-H51 path is entered and
  the deactivation gate is a compared state field.
* The treasury credit / `DoPayday` amounts stay RS-H48's economy plane; the
  resume plane zeroes the departing wallet and records the payday decision.
* `tools/rs-ws-oracle/check.py` needs a one-time scratch seed on a fresh
  worktree: its mutant crates have no `Cargo.lock`, and offline resolution
  rejects the yanked `ecdsa 0.17.0` required by `p256 0.14.0`. Seeding
  `.scratch/cargo-home` with `ecdsa 0.17.1` (a scratch-only fetch, no repo
  change) makes the strict run pass; on the base the same seed is needed
  because no dependency changed.
* One C# golden run hit the ledgered load flake
  `P813cReconnectGraceTests.Voluntary_logoff_is_immediate_and_reports_quit`
  (passes 5/5 alone at load average 10.9; no C# production code changed).
