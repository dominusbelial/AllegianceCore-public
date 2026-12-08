# RS-H55 — Rust server port: lobby commands and moderation

Hermes lane; base `56fe8c81` (master + RS-H41 weapons, RS-H48 economy, RS-H54
teams). No commits, pushes or stashes; every change is left in the working
tree. Time cap 5 h. Evidence paths are relative (`.scratch/...`) per the public
repo-hygiene rule; raw run logs stay under `.scratch/`.

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Social (`session/social*`) | done | 2026-12-08T05:41Z | 2026-12-08T09:08Z | `cargo test --locked --test social` ×3: 8/8 passed each; refused/over-budget chat allocates 0 allocs / 0 B per op at 1 and 200 players (`bench.py`) |
| 2. Differential | done | 2026-12-08T09:06Z | 2026-12-08T09:08Z | `python3 tools/rs-social-oracle/check.py`: 13 scripts / 246 rows / 122 per-recipient packets byte-equal against saved goldens (audiences, budget, moderation ×4, ballots ×3, ready/start ×3, command relay) |
| 3. Real session | done | 2026-12-08T09:08Z | 2026-12-08T09:08Z | `python3 tools/rs-social-oracle/live.py`: two unchanged clients log on, join, chat all/team/whisper, start a ballot, vote and mark ready; 381 join frames + 18/334 social frames per client byte-equal after the four named per-run clock fields |
| 4. Negative controls | done | 2026-12-08T09:07Z | 2026-12-08T09:08Z | two real source mutants caught and named by step, recipient and field (`check.py` output below) |
| 5. Performance note | done | 2026-12-08T09:08Z | 2026-12-08T09:09Z | `python3 tools/rs-social-oracle/bench.py`: chat fan-out, whisper, ballot create+resolve, refused chat at 1 and 200 players, Rust release vs C# Debug, allocations |
| 6. *(reserved)* | n/a | — | — | the brief reserves this item |
| 7. Ledger and glossary | done | 2026-12-08T09:09Z | 2026-12-08T09:12Z | glossary bullet; `docs/parity/rs-h55-social.csv` (20 rows, LF); 6 ledger rows (`PENDING`, owner `RS-H55`); `check-glossary-links.py` OK; `parity-scorecard.py` validated 20 rows |
| Verification (gate) | done | 2026-12-08T09:12Z | 2026-12-08T10:12Z | see the gate table: fmt/clippy clean, workspace tests ×3, dotnet 0/0, tools 190/190, 30 oracle runs (one pre-existing red), fast tier 17,749 tests with only the two ledgered flake families |

## Scope boundaries (stated up front)

- The social plane owns chat routing/audience selection and the per-peer chat
  budget, ballot creation/casting/resolution, player/force ready, the start
  countdown, the moderation boot paths and the accepted-command relay.
- Team/squad mutations stay in the RS-H54 plane (`session::team`, called, never
  modified except one additive release accessor, justified below).
- Native has no server-side mute: `MUTE`(117) is `DEFINE_FEDMSG(C, MUTE, 117)`
  (`Inc/Messages.h:762-765`) with zero send/receive sites in `FedSrv.CPP`; the
  server's `ForwardChatMessage` has no mute gate (`FedSrv.CPP:3355-3599`), so
  muting is client-local UI state (already documented in
  `docs/LOBBY_SOCIAL_NA_FINDINGS_P129.md`). Porting a server mute would invent
  behaviour.

## Item 1 — social plane

`src/Allegiance.Server.Rust/src/session/social.rs` (wire encoders in
`social/wire.rs`) on `TeamSession`: `chat` (chat controls → budget → audience
switch → re-encoded relay with the sender ship stamped), `select_targets`
(reused scratch: nothing is allocated while routing), `charge`/`tick` budget,
`vote`/`tick`→`resolve_ballots` ballots, `player_ready`/`force_team_ready`/
`recompute_side_ready`, `f_all_ready`/`try_auto_start`/`start_countdown`,
`start_game`, `quit_mission`/`boot`, `set_accepted_command`/`relay_sweep`.

`cargo test --locked --test social` (three runs, `TMPDIR=/tmp`):

```
test result: ok. 8 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out
test result: ok. 8 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out
test result: ok. 8 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out
```

The eight tests: `chat_audiences_and_no_echo`, `chat_budget_paid_unpaid_and_refill`,
`ballots_create_tie_and_deadline`, `ready_propagates_to_the_start_countdown`,
`force_ready_is_leader_only`, `moderation_boot_gates`,
`moderation_ban_boots_a_lobby_player`, `accepted_command_relay_latches_then_relays`.

The chat path allocates nothing once routing is done — the counting-allocator
bench shows the steady-state refusal (exhausted budget) at **0 allocations /
0 bytes per op** at 1 and at 200 players; an accepted relay allocates only the
packet bodies it emits (see item 5).

## Item 2 — differential (unchanged C# vs Rust, byte equality)

`python3 tools/rs-social-oracle/check.py` (goldens saved from the C# arm with
`--write` once, then strict), log `.scratch/rs-h55-check-strict.tsv`:

```
audiences.script: 27 rows / 15 packets byte-equal
budget.script: 21 rows / 4 packets byte-equal
moderation.script: 22 rows / 6 packets byte-equal
moderation-locked.script: 14 rows / 0 packets byte-equal
moderation-ban.script: 18 rows / 16 packets byte-equal
moderation-moderator.script: 17 rows / 5 packets byte-equal
ballots.script: 22 rows / 6 packets byte-equal
ballot-deadline.script: 18 rows / 9 packets byte-equal
ballot-draw-chain.script: 18 rows / 9 packets byte-equal
ready-start.script: 19 rows / 24 packets byte-equal
start-not-owner.script: 15 rows / 6 packets byte-equal
start-owner.script: 17 rows / 21 packets byte-equal
command-relay.script: 18 rows / 1 packets byte-equal
H55 independent social oracle clean (246 scripted rows, 122 per-recipient packets, 13 scripts)
```

Requested cases are all in the battery: unprivileged refusal vs authorized boot
(`moderation*`), vote passing on the deadline tick and the tie (`ballot-deadline`,
`ballots`), whisper/group with no echo (`audiences`), chat over budget
(`budget`), ready propagation to start (`ready-start`). Compared per step:
ordered per-recipient packets (recipient, id, bytes), readiness, budget and
ballot state.

## Item 3 — real session (unchanged clients, real TCP)

`python3 tools/rs-social-oracle/live.py`, log `.scratch/rs-h55-live.tsv`. Two
unchanged `TcpTransport` clients log on, join, chat everyone/team/whisper,
start a ballot (`#mutiny`), vote and mark ready against the Rust harness
(`examples/social_serve.rs`) and the unchanged C# server:

```
client a join-sync: 381 frames byte-equal (…2, 11, 211, 10, 10, 991, 38, … 90, 90, 155)
client a social:    18 frames byte-equal (10, 125, 52, 126, 125, 23, 23, 45, 45, 46, 37, 35, 14, 35, 128, 37, 17, 23)
client b join-sync: 381 frames byte-equal (…2, 11, 211, 10, 10, 10, 991, … 121, 37, 90, 90, 155)
client b social:   334 frames byte-equal (52, 126, 125, 191, 65 ×316, 23, 23, 23, 45, 45, 46, 37, 35, 14, 35, 128, 37, 17, 23)
```

The named per-run fields zeroed before comparison: `ServerShipUpdate.time`
(7), `ShipStatus.StateTime` (90), `Ping.TimeServer` (35), `SET_START_TIME.
TimeStart` (14) and `BALLOT.TimeExpiration` (17).

## Item 4 — negative controls

Two real source mutants compiled in a disposable crate copy (tree never
mutated), from the same `check.py` run:

```
negative control skipped-leader-check: caught at moderation step {'step': 16, 'op': 'quit'} packet {'recipient': 14, 'fmid': 124} field [16].packets.length
negative control echoed-whisper: caught at audiences step {'step': 15, 'op': 'chat'} packet {'recipient': 11, 'fmid': 23} field [15].packets.length
```

`skipped-leader-check` removes the `target.side_id != sender.side_id ||
side.leader != Some(sender.ship_id)` guard in `quit_mission`; the extra boot
packet to the non-leader's ship is named. `echoed-whisper` adds the sender's
own ship to the whisper recipient set; the extra echo packet is named. The
echo control's mutant anchor was stale in this oracle (it still matched the
pre-refactor `select_targets` body); the anchor now targets the current
`select_targets(sender_side, chat)` shape — the oracle source, not the port,
was changed.

## Item 5 — performance note (report only)

`python3 tools/rs-social-oracle/bench.py`, 2,000 iterations per op, Rust
release (`examples/social.rs`, counting global allocator) vs the unchanged C#
dispatch in Debug:

| op | players | Rust release µs/op | C# Debug µs/op | Rust packets/op | Rust allocs/op | Rust B/op |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| chat everyone | 1 | 0.15 | 13.40 | 1.0 | 8.4 | 331 |
| whisper | 1 | 0.10 | 5.54 | 1.0 | 6.0 | 134 |
| ballot create+resolve | 1 | 0.54 | 129.32 | 2.0 | 32.0 | 1320 |
| chat (budget empty) | 1 | 0.01 | 1.62 | 0.0 | 0.0 | 0 |
| chat everyone | 200 | 10.34 | 167.29 | 200.0 | 406.8 | 19306 |
| whisper | 200 | 1.21 | 14.20 | 1.0 | 6.0 | 134 |
| ballot create+resolve | 200 | 13.06 | 312.06 | 200.0 | 454.0 | 45184 |
| chat (budget empty) | 200 | 0.01 | 1.33 | 0.0 | 0.0 | 0 |

Fan-out is ~2 allocations per emitted recipient packet (the body + the
packet); routing itself and every refused line allocate nothing. This is a
note only, no rig work.

## Item 7 — ledger and glossary

- Glossary: new bullet "Rust lobby commands and moderation (RS-H55)" at the
  end of the Rust-server-port section; `python3 tools/check-glossary-links.py`
  → `GLOSSARY.md link check OK (1683 distinct paths checked)`.
- Parity: `docs/parity/rs-h55-social.csv`, 20 rows, LF only, every row
  `implemented` / `test-only`; `python3 scripts/parity-scorecard.py
  docs/parity/rs-h55-social.csv` → `validated 20 rows`, `test-only: 20 rows; 20
  eligible; 20 implemented; implemented weight 44`.
- Ledger: `python3 tools/rs-oracle/classify_changes.py --from 56fe8c81 --to
  WORKTREE --audit-clean` emits the single audit row (`no watched path changed
  (18 file(s) outside the watched set)`); it was appended with owner `RS-H55`
  plus five implementation rows, all `commit=PENDING`, `due_cycle=next review
  (<=2 working days)`, `verifier=Claude (review)`, `status=classified`. A
  Python `csv` pass confirms 11 fields on every row and column 7 `RS-H55` on
  all six new rows; the file is LF only (0 CR bytes).

## Gate

| Check | Result |
| --- | --- |
| `cargo fmt --check` | clean |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | clean |
| `cargo test --workspace --locked` ×3, `TMPDIR=/tmp` | all passed, exit 0 in each run |
| `cargo deny --locked check` | **not available** — `cargo-deny` is not installed on this host |
| `dotnet build AllegianceCore.slnx` (`-p:NuGetAudit=false`) | Build succeeded: 0 warnings, 0 errors |
| `tools/build-tools.sh` | green: `build-tools: all 190 tool projects built`, 0 warnings, 0 errors, exit 0 |
| `tools/rs-social-oracle/check.py` (new) | clean: 246 rows / 122 packets; 2 controls caught |
| `tools/rs-social-oracle/live.py` (new) | 381 join frames + 18/334 social frames byte-equal |
| `tools/check-glossary-links.py` | OK (1683 paths) |
| `scripts/parity-scorecard.py docs/parity/rs-h55-social.csv` | valid, 20 rows |
| `tools/run-tests.sh --tier fast` (ONE run) | see the fast-tier section |

Existing oracles (each run; log `.scratch/rs-h55-oracles.log`, 30 runs): all exit 0
except one pre-existing red. `rs-igc-oracle/check.py` **13/14**,
`check_h24.py`, `rs-cvh-oracle`, `rs-oracle/bundles`, `rs-oracle/schema`,
`rs-tcp-oracle`, `rs-ingress-oracle`, `rs-output-oracle`, `rs-udp-oracle`,
`rs-udp-oracle/schedule`, `rs-ws-oracle`, `rs-motion-oracle`, `rs-stage-oracle`,
`rs-broadphase-oracle`, `rs-crypto-vectors`, `rs-narrowphase-oracle`,
`rs-contacts-oracle`, `rs-equipment-oracle`, `rs-fire-oracle`,
`rs-economy-oracle`; `rs-identity-oracle`, `rs-logon-oracle`, `rs-join-oracle`
and `rs-team-oracle` (one `--write` seed then strict); `live.py` for identity,
logon, join, team and directory; `rs-directory-oracle/check.py` + `live.py`.
The rs-ws oracle queued ~24 min on the shared `/tmp/allegiance-test-tiers.lock`
(another lane's run) before its peer phase, then finished clean — the lock is
shared, so the wait is expected.

Pre-existing red (not caused by this diff): `rs-igc-oracle/check.py`
`test_public_catalog_oracle_drift` fails with `cases.json` differing only in
the `é` case name (`"e\u0301"` expected vs `"\u00E9"` generated). The committed
fixture was produced on a normalization-insensitive filesystem (HFS+ returns
the decomposed form when the `é.json` file name is read back), so the check
cannot pass on this ext4 host; the diff intersects no catalog path and no
`rs-igc-oracle` file. Unchanged from the base.

### Fast tier (ONE run, `tools/run-tests.sh --tier fast`)

The runner takes `/tmp/allegiance-test-tiers.lock` itself; wrapping it in
`flock` deadlocks it against its own lock, so the run is launched unwrapped and
queues on the shared lock internally.

`17,749 tests, 607.7 s, FAIL` — the only reds are ledgered host/flake families, not
this diff:

- `Allegiance.ClientCore.MonoGame.Tests`: 7119 passed, 4 not executed, **2 failed**
  — `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct`
  at 1920/default **Classic and Modern**, the persistent software-GL renderer
  pair already ledgered with the exact hashes `C100F69A43C7A4E8` /
  `1093B39B5B9BA161` (`docs/TEST_FLAKES.md:20,138`) — this host's rasterisation,
  not layout and not RS-H55.
- `Allegiance.ClientCore.Tests`: 2646 passed, **1 failed** —
  `P890OwnAimLoopbackTests.Turning_and_firing_preserve_client_aim(training: False,
  model: "port")`, the ledgered load-sensitive loopback family
  (`docs/TEST_FLAKES.md:21`). Re-run alone under the shared lock **3×: 4/4
  passed each run (12/12)** — load flake, not mine.
- `Allegiance.Core.Tests` 6932 passed / 3 not executed; `Allegiance.Lobby.Tests`
  332 passed; `Allegiance.Update.Tests` 55 passed; Browser 567 passed;
  infrastructure PASS, P744 factor 1.152 (limit 11.518 s); the `SLOW FAST`
  timing offenders all passed (P999 civ 5: 20.234 s included).

Summary `TestResults/tiers-20261208T095947.440266Z/summary.json`; full log
`.scratch/rs-h55-fast-tier.log`.

## Notes

- No new dependency; `Cargo.toml` gained only the three owned blocks (`social`
  and `social_serve` examples, the `social` test target); the social oracle has
  no oracle manifest at all, so it pins no shared file;
  `#![forbid(unsafe_code)]` untouched.
- The one additive accessor is `TeamSession::release_with_reason` (used by
  `boot`/`quit_mission`), justified at its definition in
  `src/Allegiance.Server.Rust/src/session/team/mod.rs`: it calls the same
  private `release` the RS-H54 LOGOFF/disconnect paths use, so the packet order
  is RS-H54-validated and no team rule moved.
