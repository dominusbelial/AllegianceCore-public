# RS-H48 — Rust server port: economy and paydays (donate/request, payroll, side attributes, bucket debits)

Started **2026-12-08T02:46:42Z**; finished **2026-12-08T04:33:00Z** (UTC, actual `date` readings and file
clocks cited per item). Base `e133d04e`; lane-mac lane; no commits, pushes or stash — changes remain in
the working tree. The five-hour cap is respected (≈1 h 47 m). Production C# and clients are unchanged; no
C# seam was added; no Rust process backend is enabled; **no new dependency was needed** (the brief's
stop-condition never triggered). `#![forbid(unsafe_code)]` stays (the allocation meter's unsafe forwarding
lives only in the test binary, the established pattern).

## Brief items

| # | Item | Status | Evidence (actual run output) | Start UTC | End UTC |
|---|------|--------|------------------------------|-----------|---------|
| 1 | Economy in `src/rules/economy*` | done | `src/Allegiance.Server.Rust/src/rules/economy.rs` (+ one line in the new `src/rules.rs`, itself one line in `lib.rs`): wallets, side treasuries, donate/request, payroll/paydays (cadence, amounts, civ/attribute multipliers), bucket purchases/debits/refunds, every refusal and message; `cargo test --test economy` 8/8, `--test economy_alloc` 1/1 (zero steady-state allocation across 10,000 ticks / ~166 paydays) | 2026-12-08T02:46:42Z | 2026-12-08T03:52:30Z |
| 2 | Differential (C# vs Rust per step) | done | `tools/rs-economy-oracle/check.py`: smoke 4 steps `2edbcad9…`, scripted 34 steps `09e59c7e…` (multi-side, several paydays, donate, request granted/refused, duplicate payment ×2, insufficient funds, bucket funded exactly at zero, unbuyable full refund, chain-resolved autodonate + leadership pass both ways, mid-sequence side attribute change), strict run "all C#/Rust canonical bytes and owned source/golden hashes match" | 2026-12-08T03:22:00Z | 2026-12-08T03:55:06Z |
| 3 | Live-sourced run | done | The public RS-H36 `v1/combat.json` timeline (provenance `tapeSha256 90b5b019…`, seed 74004) replayed twice as the economy clock — 2,400 ticks, 2 periodic paydays (steps 1195/2395), 109 economy messages; wallet/side totals, bucket state, payday events and every outbound packet compared after every tick: 41,017 rows bit-equal, golden `1766c695…` | 2026-12-08T03:26:00Z | 2026-12-08T03:55:06Z |
| 4 | Negative controls | done | Compiled mutants (disposable crates, tree never patched): `off-by-one-payday-interval` (fire gate `>=`→`>`) caught at **step 14 / side 0 / conn 700's missing PAYDAY(114) packet**; `skipped-insufficient-funds-check` (FedSrv.CPP:7148 gate dropped) caught at **step 8 / player 0 / outcome `funds`→`ok`** | 2026-12-08T03:42:00Z | 2026-12-08T03:55:06Z |
| 5 | Performance note (report only) | done | [performance.json](RS_H48_assets/performance.json): Rust **2.54 ns**/tick vs C# **108,933 ns**/tick (median of 5 alternating fresh runs, 200k iterations); Rust 0 allocations (external proof above); C# ~34.5 KB managed/tick. Scope note: the C# figure is the full production `Mission.Update` (side/bucket pass + payday gate + map sector walk) — a superset of the Rust economy-only tick | 2026-12-08T03:48:00Z | 2026-12-08T03:50:00Z |
| 6 | *(reserved)* | n/a | — | — | — |
| 7 | Ledger and glossary | done | Glossary bullet (additive; `tools/check-glossary-links.py`: OK, 1664 paths); [rs-h48-economy.csv](../parity/rs-h48-economy.csv) 20 test-only rows, LF only, `parity-scorecard.py` 20/20 implemented; `changes.csv` 5 new rows (classifier audit row + 4 implementation rows), every row 11 fields, commit `PENDING`, owner `RS-H48` incl. the audit row, comma fields double-quoted (Python `csv` validated) | 2026-12-08T04:10:00Z | 2026-12-08T04:25:00Z |

## Implementation and provenance

`src/Allegiance.Server.Rust/src/rules/economy.rs` ports the C# economy slice at identical integer/float
widths and expression order (no FMA, no reassociation): wallets are 32-bit `i32` (native `AGCMoney`,
AGCIDL.idl:246), side treasuries 64-bit `i64` (the C# widening of native `Money`, Side.cs `Money`), the
payday income expression keeps its exact f32-multiply → i64-truncate → i64-add order (fsmission.cpp:2536).

- **Paydays**: cadence seeded at start + interval and kept in phase (`+=`, never re-anchored;
  fsmission.cpp:2253, 2514-2519; the `now == LastUpdate` no-op guard makes a duplicate tick a no-op);
  income `(long)(IncomePerPayday × (1 + civ.IncomeMoney)) + station income` with the side-attribute
  multiplier being the civ `IncomeMoney` factor; payout splits the treasury by the side's player count
  (integer division), broadcasts `PAYDAY(114)` to the side's peers, keeps the remainder and credits each
  wallet share to its auto-donate target (else self) clamped to `[0, int.MaxValue]`
  (fsmission.cpp:2294-2326; Server.Economy.cs `OnPayday`). Zero-player sides keep the treasury
  (fsmission.cpp:2298-2299); `delta <= 0` pays nothing. The starting treasuries
  (`StartingMoneyPerSide × (1 + civ.BonusMoney)`) seed and pay out immediately with the cadence anchored
  at the real start (fsmission.cpp:1992-2004, 2278; `ApplyStartingMoneyAndInitialPayday`);
  `GiveSideMoney` accrues-then-pays with the zero no-op and negative clamp (fsmission.cpp:1777-1787).
- **Bucket donations** (FedSrv.CPP:7137-7211, P198): stage/bucket/negative/per-player-wallet refusals,
  the `CanBuy` spend gate (sideigc.h:224-281), `AddMoney`'s cap-at-owed with the actually-spent return
  (bucketigc.h:281-293), the side-wide negative `MONEY_CHANGE(60)` (sidTo == sidFrom == donor),
  `BUCKET_STATUS(65)` (side group; whole mission for the `c_didTeamMoney` development) and the excess
  refund `MONEY_CHANGE(60)` to the donor alone (sidFrom = NA). Bucket time accrues only while funded,
  clamps to the money-proportional share `mim` and completes money-full AND time-full
  (bucketigc.h:40-74); percent transitions relay `BUCKET_STATUS(65)`; the team-money completion runs the
  `DevelopmentCompleted` economy legs — `DEV_COMPLETED(8)` side group, tech-only gas gate, element-wise
  GA multiply (igc.h:935-946) and whole-mission `SIDE_ATTRIBUTE_CHANGE(76)` (FedSrv.CPP:11259-11276,
  11313-11318).
- **Player donations** (FedSrv.CPP:7213-7262, P203): the positive-amount/funds gates (softened traps),
  the same-side-or-allied test (`AlliedSides`, igc.h:4297-4304 — the donor's NA group refuses), the
  redundant second funds re-test (FedSrv.CPP:7234) whose guard skips the recipient itself (a self-donation
  transfers net-zero with the full fan-out), the real transfer with both side-group relays (the same-side
  duplicate collapses to one send — documented C# port policy) and the no-op bounce-back echo.
- **Auto-donate** (FedSrv.CPP:5516-5658; `SetAutoDonate`, fsship.cpp:1293-1352): amount validation and
  the wallet clamp, the leader-only `-1` toggle, the chain resolution (including the "already donating to
  us" clear-then-set branch), the one-time gift with its receiver guards (an unresolvable receiver skips
  the transfer silently — `LiveOf(null)` — rather than refusing), the `AUTODONATE(116)` side-group
  broadcast and the donation-confidence leadership pass (`PickNewLeader`, FedSrv.CPP:13981-14024 →
  `SetLeader`: `SET_WINGID(106)` side group + `SET_TEAM_LEADER(121)` whole mission,
  fsmission.cpp:1533-1553).
- **Request money** (FedSrv.CPP:5361-5406, P199): never transfers — forwards to the funding auto-donate
  target else the richest OTHER same-side teammate (native's `>` scan from `amount - 1`), silently dropped
  when none resolves.

### Frozen-world methodology (and its honesty boundary)

The C# oracle driver boots the **unchanged** production `Allegiance.Server` (XXV_simple.igc +
PCore001.igc) and drives the real handlers; private/internal members are reached by reflection only and no
C# economy logic is re-implemented. The world facts the Rust side needs (core constants, civ attributes,
station income, the bucket catalog with prices/build-times/`CanBuy`) are **measured** from that production
world and frozen into the scripts; the C# driver **re-asserts every frozen fact against the live state on
every run** (fail-closed drift detection — a stale freeze fails loudly). Two facts are frozen rather than
recomputed in Rust, both because the tape never changes them: per-side station income (Mission.cs
`StationIncomeFor`) and per-bucket `CanBuy` (sideigc.h:224-281 — the tech/station machinery behind the gate
is asserted live, not ported). The scripted tape pre-seeds both sides' development techs with the
team-money effect bit so its completion cannot trigger the out-of-scope station-successor upgrade. The
`TransferCommandTime` command-score bookkeeping of `SetLeader` is inert under the tape's constant sim
clock and is not modelled (reported here, cited fsmission.cpp:1470,1480).

Outbound packets are captured through the `TestPublicationCapture` seam and filtered to the economy fmid
set (8/60/65/75/76/106/114/116/121/182): the scripted tape's 450 s completion tick also runs the treasure
subsystem, whose `DESTROY_TREASURE(30)` traffic is outside RS-H48's scope. Every economy packet is
single-message, so the filter is exact; Rust emits the identical `FedPacket` framing (wire/frame.rs), so
compared bytes cover recipient, id and full packet.

## Verification (actual run output)

- `cargo fmt --check` clean; `cargo clippy --workspace --all-targets --locked -- -D warnings` clean;
  `TMPDIR=/tmp cargo test --workspace --locked` **3×**: `run1/2/3 passed=336 failed=0`;
  `cargo deny --locked check` (available): "advisories ok, bans ok, licenses ok, sources ok".
- `dotnet build AllegianceCore.slnx -p:NuGetAudit=false`: **Build succeeded. 0 Warning(s) 0 Error(s)**
  (`-p:NuGetAudit=false` used, per the brief's allowance). `tools/build-tools.sh`: "all 187 tool projects
  built" (0 warnings, 0 errors) — includes the new `tools/rs-economy-oracle` project.
- **New oracle**: `python3 tools/rs-economy-oracle/check.py --write --negative-controls` then strict
  `check.py --negative-controls`: smoke `2edbcad9…`, scripted `09e59c7e…`, live `1766c695…`; both compiled
  mutants caught and named (item 4); receipt in `.scratch/rs-h48/last-check.json`
  (`2026-12-08T03:54:57Z → 03:55:06Z`).
- **Every existing oracle still clean** (each run at this base, none needed a pin refresh):
  `rs-igc-oracle/check.py` ("H23: 1144 … match", "H22: 794 … match"), `check_h24.py` ("9 scripts
  regenerated"), `rs-cvh-oracle` ("447 hulls, 143 stations match C#"), `rs-oracle/bundles` ("19 hashed
  payload files match"), `rs-oracle/schema` ("4 file(s) match"), `rs-tcp-oracle` (H25 clean),
  `rs-ingress-oracle` (H26 clean), `rs-output-oracle` (H27 clean), `rs-udp-oracle` (H28: "91 scripts / 614
  steps"), `rs-udp-oracle/schedule` (H29: "55 scripts / 1626 steps"), `rs-ws-oracle` (H31 clean),
  `rs-motion-oracle`, `rs-directory-oracle` + `live.py` (H32: 190 rows), `rs-stage-oracle`,
  `rs-broadphase-oracle`, `rs-narrowphase-oracle`, `rs-contacts-oracle`, `rs-identity-oracle`
  (`--write` once then strict; H33: 111 rows) + `live.py`, `rs-logon-oracle` (`--write` once then strict;
  H34: 76 rows) + `live.py`, `rs-crypto-vectors` ("262 rows — C# == Rust == Wycheproof"),
  `rs-join-oracle` (`--write` once then strict; H53: 86 rows, 5,532 packets) + `live.py`,
  `rs-equipment-oracle` (`--negative-controls --core $ALLEGIANCE_ARTWORK_PATH/PCore001.igc`: mass mutant
  caught at step 0 / ship 2 / field `mass`).
- No C# seam was added, so no C# test-tier runs were required.

## Hygiene and scope notes

- No secrets, personal emails, absolute home paths, private IPs or private game data in the tree or this
  report; scratch evidence lives under `.scratch/rs-h48/` (git-ignored); committed goldens total ≈140 KB
  (well under the 2 MB cap). No commits, pushes or stash; all changes are in the working tree.
- Out of scope and untouched: research/construction completion effects beyond the money debit (drone/
  station spawns, prosperity game-over), combat, AI, network projection, any C# behaviour change.
- Parallel-session files (`src/sim/fire*`, `src/session/team*`, their oracle dirs) and all other
  no-edit paths were not touched; `Cargo.toml` gained only the RS-H48 `[[example]]`/`[[test]]` blocks and
  `lib.rs` one module line.