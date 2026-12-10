# RS-H69G live rules families (H42–H50 remainder)

**Partial delivery.** One rules remainder landed end to end (H47 dead-drop loot and own-side
flag secure) but no single brief item 1–7 is complete; each says exactly why. Ordinary Games,
claimed-game creation and every host/session path stay gated exactly as RS-H69D left them.

Base: `base/rs-h69g` = `e637b9a5 ledger: commit SHA for RS-H69D`
(`git log --oneline -1 base/rs-h69g`). Started **2026-12-10T17:31:54Z** (`date -u`); five-hour
deadline **22:31:54Z**; verification finished **2026-12-10T18:57:42Z** (elapsed 1 h 25 m 48 s).
Changes stay in the working tree; no commits, pushes, staging or stash.

## Brief items

All times are UTC on 2026-12-10 (`date -u`). An item counts as done only with its own
C#-compared scenario(s) and a compiled control the checker rejects.

| Item | Status | Start / end | Actual evidence |
|---|---|---|---|
| 1. H42 launchers | not done | 17:31:54 / 18:16:00 | Not attempted beyond assessment: launcher part rows do decode (`data/core_parts.rs:428-498` `Table<Launcher>`), but `sim/equipment.rs` has no launcher subtype, mount or reload branch (its own doc comment says "no decoded launcher row"), and `src/sim/*` is call-only for this lane; on top of that the live graph lacks the `dispensers`/`missileLock`/`missileFire` phases, missile lock/fire admission (`Core/Sim/Ship.cs:4807-4986`), probe/chaff bodies and missile ordnance in the H42 combat pass (`Kind::Missile`, probe static colliders, warp-bomb contacts). Recorded, not half-wired. |
| 2. H44 automatic ripcord + production warp RNG | not done | 17:31:54 / 18:16:00 | The warp-exit stream is already the mission RNG on both sides (`Server.Lifecycle.cs:78,923-931`; `live.rs` passes `state.random` to `transit.hit_warp`), but the automatic request leg is native `shipIGC.cpp:2066-2078` driven by the H45 goal/`m_pclusterRequestRipcord` owner, which the live graph does not own. No scenario added; nothing is claimed. |
| 3. H43 remainder (peer refunds, restock, capture, carrier, turret) | not done | 17:31:54 / 18:16:00 | Refund, `RestockOnDock`, capture, carrier landing and turret seating are H43 host methods (`Server.Docking.cs:77-1402`, `Server.Combat.cs:3179`) over `PlayerWallet` and the dock site's `refund`/`restock` hooks. Out of this lane's home and not attempted; no adapter added. |
| 4. H46B remainder (wingman, carrier, resupply) | not done | 17:31:54 / 18:16:00 | `Ship.UpdateWingmanRepair` (`Core/Sim/Ship.cs:8231-8294`) needs the ship's command/turret state and the `SolveForImpact`/`TurnWingmanToFace` helpers; carrier/resupply run through the H43 host docking path. Assessed only. |
| 5. H47 remainder | not done | 17:31:54 / 18:57:42 | 2 of 3 legs delivered and proved: root-ship death drops (`live-loot-kill`, `live-loot-ammo`, `live-loot-fuel`, `live-lethal-bounds`) and own-side flag secure with per-side counters (`live-flag-secure`, `live-flag-secure-refused`); 4 compiled controls caught. Peer wallets/acknowledgements are **not** composed: `TREASURE_ACK` and the per-peer wallet are session/output (H54/H56) and the graph has no peers. Item therefore not done. |
| 6. H49 remainder (spawning, upgrades, loadout, global allocation, caps) | not done | 17:31:54 / 18:16:00 | H49's production owner is a 2,159-line rules module already used for research completion; spawning/upgrade/loadout admission is host-side purchase dispatch (`Server.ShipCommands.cs`) and was assessed only. |
| 7. H50 remainder (alliances, CVH, cluster visibility, export latches) | not done | 17:31:54 / 18:16:00 | The sweep/latch owner exists (`src/visibility/*`, call-only here); alliances and the CVH/export latches are broadcast-side and not composed. No adapter added. |
| 8. Ledger and glossary | done | 17:31:54 / 18:45:00 | Classifier executed (`--from base/rs-h69g --to WORKTREE --audit-clean`, 87 paths outside the watched set); four additive `changes.csv` rows, every row `PENDING` / owner `RS-H69G` (audit row included) / 11 fields, LF only; glossary bullet added (1,879 paths check OK); new parity matrix `docs/parity/rs-h69g-live-rules.csv` validates (6 rows, LF only). Logs: `.scratch/rs-h69g/classifier-draft.csv`, `.scratch/rs-h69g/classifier.err`. |

## What landed (H47 remainder, item 5)

`src/Allegiance.Server.Rust/src/server/live/loot.rs` rolls the root-ship loot block inside the
live kill callback, exactly where production C# does it
(`src/Allegiance.Server/Server.Combat.cs:2228-2351`, native `FedSrv/FedSrv.CPP:11686-11762`):
one 1-in-5 roll per mounted part in mount order (the treasure carries the part's mounted amount,
`Server.Combat.cs:2274`), then the ammo-pack and fuel-pack rolls with their pools zeroed either
way, then the carried-flag jettison unless the position is outside the universe radius
(`Server.Combat.cs:2362-2371`). All geometry/roll arithmetic stays in H47's `sim::treasure`
(`drop_treasure`, `create_flag_treasure`, `random_direction`); the adapter lends the canonical
ships, the mission object allocator and the one process RNG. The out-of-bounds death enters the
same block (`live/health.rs`; C# `Ship.ReceiveDamage` raises `KillShipEvent` for that leg too).

`src/Allegiance.Server.Rust/src/server/live/docking.rs` adds `secure_flag_at`: after a successful
dock of this pass, the carrier's carried flag is secured at an own-side station through H47's
`secure_flag` gate (native `FedSrv.CPP:13111-13159`, C# `Server.Combat.cs:3087-3121`). Per-side
flag/artifact counters live beside the graph in `src/Allegiance.Server.Rust/src/server/live.rs`
and are published as `sideFlags` (C# `Side.Flags`/`Side.Artifacts`).

Composition policies, both cited in the parity matrix: the probe pins `Server._rand` and the
warp-exit stream to the mission RNG (`Server.Lifecycle.cs:78,923-931`), so the live graph's single
`state.random` is the same draw order on both sides; the C# side wires the real private
`OnShipDocked` delegate into `ServerHost.ShipDocked` (`Server.Lifecycle.cs:959`) instead of
re-implementing the rule. Host death/eject/scoring (`Server.Combat.cs:1834-1940`) stays RS-H69F's;
this lane composes only the drop and the secure legs. `TerminatePartsOnDeath` is deliberately not
run on either side, so the compared snapshots stay a pure drop/secure proof.

## C#-compared scenarios and compiled controls

Public fixtures (owned): `tests/Allegiance.Server.Rust.Tests/fixtures/process/live-loot-kill.json`, `live-loot-ammo.json`,
`live-loot-fuel.json`, `live-flag-secure.json`, `live-flag-secure-refused.json`, core
`live/loot.igc` (the two reload-pack rows the ammo/fuel legs resolve). Each runs 60 snapshots and
compares every scalar as raw bits against the production `Mission.Update` probe. The four legs are
covered explicitly: killed shield part (payload 102), ammo pack (111, amount 7), fuel pack (112,
amount 20) and the jettisoned flag (code 5), each with the flag treasure geometry; secure moves
side 0's counter to 1 and clears the carrier's flag; a foreign-sector approach neither docks nor
secures on either side.

Actual output (`.scratch/rs-h69g/live-write.log`):

```
live-loot-kill: snapshots=60 raw state/shot records exact
live-loot-ammo: snapshots=60 raw state/shot records exact
live-loot-fuel: snapshots=60 raw state/shot records exact
NEGATIVE_CONTROL live-loot-no-parts caught scenario=live-loot-kill first_divergence=world[5].treasures[0].amount
NEGATIVE_CONTROL live-loot-no-flag caught scenario=live-loot-kill first_divergence=world[5].treasures[1]
NEGATIVE_CONTROL live-secure-kept-flag caught scenario=live-flag-secure first_divergence=world[0].ships[0].flag
NEGATIVE_CONTROL live-secure-no-counter caught scenario=live-flag-secure first_divergence=world[0].sideFlags[0][0]
PROCESS_LIVE_WORLD_PASS scenarios=67 snapshots=6321
```

The 20 pre-existing controls still all catch their named divergences; the four new ones are
real altered builds of `loot.rs`/`docking.rs` (lost part rolls, lost flag jettison, kept flag,
skipped counter). `live-lethal-bounds` additionally pins the out-of-bounds drop leg (ammo/fuel
zeroing) against C#.

## Verification

All logs under `.scratch/rs-h69g/` (ignored). No production C# seam was added, so no fast tier
was required; `src/Allegiance.Server` and `src/Allegiance.Core` are untouched.

- `cargo fmt --check`: clean (after formatting my own edits).
- `cargo clippy --workspace --all-targets --locked -- -D warnings`: clean.
- `cargo test --workspace --locked` with `TMPDIR=/tmp`, **3×**: each run **790 passed / 0 failed /
  2 ignored** (the existing schema doctests) across 114 test binaries (`cargo-test-{1,2,3}.log`).
- `cargo deny --locked check`: unavailable on this host (`error: no such command: deny`); no
  dependency was added and `Cargo.toml` is unchanged (no new target).
- `dotnet build AllegianceCore.slnx -p:NuGetAudit=false --disable-build-servers -nodeReuse:false
  -p:UseSharedCompilation=false`: **0 warnings / 0 errors** (`solution.log`). `-p:NuGetAudit=false`
  was needed for the NuGet advisory below, not for my change.
- `tools/build-tools.sh`: the plain run fails 4 pre-existing proof tools on NU1903
  (`Microsoft.Extensions.Validation 10.0.10`, GHSA-rqwp-67g9-2w53, from
  `Allegiance.ClientCore.Game.Browser`), nothing this lane touched (`build-tools.log`); the same
  script with `NuGetAudit=false` builds **all 217 tool projects** (`build-tools-nuget.log`).
- `tools/rs-process-oracle/check.py --write` then strict `check.py`: both **PASS**
  (`process-write.log`, `process-strict.log`): 3 transports + mixed services/drain, 10 briefings,
  2 provisioning cases, 3 research consumers, 3 process controls, **67 live-world scenarios /
  6,321 snapshots / 24 compiled live controls**; the regenerated manifest holds **143 owned
  relative paths and no shared-file pin**.
- Legacy oracle sweep (`legacy-summary.txt`, one log per tool): **all 14 steps PASS** —
  `clients-check`, `clients-smoke`, `admin-check`, `admin-live`, `join-write`, `join-strict`,
  `join-live`, `events-check`, `events-live`, `resume-check`, `directory-check`,
  `directory-live`, `metrics-check`, `config-check` (`LEGACY_ALL_PASS`). The join golden was
  regenerated once (`--write`) and the strict run that follows it passed unchanged.
- Public-repo hygiene: 90 changed paths, 1.20 MB total (goldens included, under the 2 MB
  evidence cap), no new media, and a direct scan of every changed file found no secret
  pattern, personal email or `/home/<user>` path. `scripts/publish-guard.sh` is vacuous here
  because this lane makes no commits by design.


## Exact remaining work and reason

- Item 1 H42 launchers: needs `sim::equipment` launcher subtype/mount/reload (a fixed owner this
  lane may only call), the `dispensers`/`missileLock`/`missileFire` ship phases with
  `Ship.FireDispenser`-equivalent admission, missile/probe/chaff bodies in the stage model list,
  and missile ordnance in the H42 combat pass (`Kind::Missile`, probe static colliders, warp-bomb
  contacts). That is a multi-session port on its own; a half-wired version would break the green
  graph and was not attempted.
- Item 2 H44 automatic ripcord: the AI-side request (`shipIGC.cpp:2066-2078`) belongs to H45
  navigation/`m_pclusterRequestRipcord`, outside this lane; the warp-exit RNG leg is already in
  place but without the automatic request there is nothing to prove as the item.
- Item 3 H43 remainder: refund/restock/capture/carrier/turret are H43 host methods over
  `PlayerWallet`, `RestockOnDock` and the dock site hooks; implementing them here would edit
  `src/Allegiance.Server` (read-only) or duplicate host policy.
- Item 4 H46B remainder: wingman repair needs the ship commander/turret state; carrier/resupply
  ride the H43 host docking path.
- Item 5 peer wallets/acknowledgements: `TREASURE_ACK` and wallet credit are session/output
  (H54/H56) and require peers; the peerless drain already credits side money exactly as the C#
  non-peer branch does.
- Items 6/7: H49 purchase/spawn/upgrade dispatch and H50 alliance/CVH/export latches are host and
  broadcast composition (H58/H54), not live-graph adapters.
