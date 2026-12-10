# RS-H69G2 live host-rule remainder (H43/H46B/H44/H50)

**Continues RS-H69A+C+D+G.** Base `base/rs-h69g2` = `add2ce19 ledger: commit SHA for RS-H69G`
(`git log --oneline -1 base/rs-h69g2`; master carries RS-H69D `c7aab28b` and RS-H69G `91700aad`
beneath it). This lane owns `src/Allegiance.Server.Rust/src/server/live*`, `tools/rs-process-oracle/`,
the process fixtures and additive ledger/glossary/parity rows. The earlier reports
(`RS_H69G_LIVE_RULES_FAMILIES.md`, `RS_H69D_LIVE_WORLD.md`) and their ledger rows are untouched; this
is the lane's own receipt. Changes stay in the working tree (no commit, push, stash or staging).

Started **2026-12-10T19:21:52Z** (`date -u`); five-hour deadline **2026-12-11T00:21:52Z**. All item
windows below are UTC on 2026-12-10 taken from `date -u`; "strict" marks the final independent
re-confirmation (`process-strict.log`, 21:20).

## Brief items

| Item | Status | Start / end | Actual evidence |
|---|---|---|---|
| 1. H43 remainder (peer refunds, restock on dock, capture, carrier landing, turret seating) | **done** | 19:31 / 20:12 (strict 21:20) | `live/docking.rs` implements the host callbacks: `RefundHardware` (`Server.Docking.cs:1793-1805`), `RestockOnDock` + the `RefillAndRestock` core (`:1889-2037`), the capture side counter (`Server.Combat.cs:1516-1560`) and `PerformRelaunch` (`:1443-1614`). C#-compared scenarios (all raw-bit): `live-dock-restock` 20 snapshots (pools refilled), `live-board-refund` 10 (wallet 0→1500, parent 901, turret 1), `live-capture` 10 (side counter 1.0), `live-carrier-relaunch` 10 (fallback pose + pools). Compiled controls rejected: `live-refund-lost` (`world[0].ships[0].wallet`), `live-restock-lost` (`.fraction`), `live-capture-lost` (`baseCaptures[1]`). |
| 2. H46B remainder (wingman repair, carrier and resupply repair) | **done** | 19:41 / 20:13 (strict 21:20) | `live/support.rs` uses the alliance-aware `IsFriendlySide` (`shipIGC.cpp:1223-1224`) for both repair arms, composes `TryStartAmmoResupply` (`Ship.cs:8594-8698`) with the plan goto (`plan_goal`), the pre-plot latch clear (`Ship.TickOrder.cs:59-74`), the getting-ammo skip and the afterburner leg (`shipIGC.cpp:2752-2754,2830-2833`); carrier repair is `PerformRelaunch`'s restock + `RetaskAutopilotAfterRelaunch` (`Server.Docking.cs:1591-1614`). Scenarios `live-repair-allied` 100 snapshots, `live-wingman-resupply` 40, `live-carrier-relaunch` 10. Compiled controls rejected: `live-resupply-lost` (`world[0].ships[0].basis[0][0]`), `live-alliance-blind` (`repairTarget`). |
| 3. H44 automatic ripcord request leg | **done** | 20:02 / 21:10 (strict 21:20) | `live/navigation.rs` passes `allow_ripcord = (npc || autopilot) && unparented` at the plot phase — native `PlotShipMove`'s `m_pclusterRequestRipcord` leg (`Igc/shipIGC.cpp:2064-2078`) and the C# `TryRipcordOrDefer` call sites (`Core/Sim/Ship.cs:7415-7490`); the shipped H45 `try_ripcord`/`request_core` own the anchor, safety and countdown. Scenario `live-auto-ripcord` 120 snapshots (the active ripcord anchor sector, `ripcord` = 0, and the state word compared raw on both sides). Compiled control rejected: `live-ripcord-off` (`world[0].ships[0].basis[0][0]`). |
| 4. H50 remainder (alliances, CVH, cluster visibility, export latches) | **done** | 19:52 / 20:46 (strict 21:20) | `live.rs::set_alliance` writes `Side.AllyGroup` plus the `AlliedSidePairs` override; `sides_friendly` (`Mission.AreSidesFriendly`, `igc.h:4297-4305`) now gates the sweep's allied legs (pairs + `allied_viz` in `live/sight.rs`), docking, contact/damage friendly fire (`live/combat.rs` `DamageSite::allied`), repair and cluster friendliness. The host discovery latch (`Server/DiscoveryLatch.cs`, `FedSrv.CPP:10766-10775`) is composed per tick from the sweep's own rise edges (a station constructed inside the tick starts unseen) and published as `exports`/`exportObjects`; CVH dense-core occlusion stays the shipped `visibility/math.rs` rule over per-sector rocks. Scenario `live-alliance-visibility` 60 snapshots (allied seen bits + latch counts). Compiled control rejected: `live-alliance-blind` (`repairTarget`). |
| 5. Ledger and glossary | **done** | 20:03 / 20:11 | `classify_changes.py --from base/rs-h69g2 --to WORKTREE --audit-clean` (23 paths outside the watched set; `.scratch/rs-h69g2/classifier-draft.csv`); 5 additive `docs/plans/rust-server/ledger/changes.csv` rows, every row `PENDING` / owner `RS-H69G2` / 11 fields, LF only (Python `csv` validated, 645 rows all 11 fields); glossary bullet added (`GLOSSARY.md` link check OK, 1,882 paths); new `docs/parity/rs-h69g2-live-rules.csv` (header + 10 implemented rows, 9 fields, LF only). |

## What changed

`src/Allegiance.Server.Rust/src/server/live.rs` adds the graph-side state the host rules read and
publish: per-ship wallets keyed by mission identity (`PlayerWallet.Money`), per-side base captures
(`Side.BaseCaptures`, `fsship.cpp:617`), allied pairs and the `AlliedViz`/`NpcWingmanAmmoResupply`
flags, the `DiscoveryLatch`, the `Effect::Wallet`/`Effect::Capture` observations, the `carrierLanding`
stage hook and the graph entries `set_wallet`, `set_peer`, `set_alliance`, `set_allied_viz`,
`set_npc_resupply`, `board`, `dock_at`, `capture`, `relaunch`, `resupply`.

`live/docking.rs` is the H43 host callback owner: `refund` (`PartValue` packs-free / launcher-quantity
rule, `RefundableShipValue`, the int32 clamp, kernel-clears-first order), `restock` (`RefillAndRestock`:
successor walk via `required_techs_buyable`, free-amount reset, in-place part replacement,
`SetAmmo(MaxAmmo)` / `SetFuel(MaxFuel)` / max energy / fraction 1 / shield 1, then the `RestockOnDock`
value differential), `capture` (capturing side counter) and `relaunch` (`PerformRelaunch`'s
restock-first order, the no-bay fallback pose with three RNG draws, the autopilot re-task).
`State::carrier_landings` drives detection → relaunch in the sector's pair order.

`live/support.rs` composes the resupply and carrier support jobs. `live/navigation.rs` enables the
automatic ripcord request and flies the resupply plan goto through the shared H45 steer law.
`live/sight.rs` feeds alliances into the sweep and composes the export latch. `live/combat.rs` adds the
alliances term to the damage friendly-fire gate.

Oracle side (owned): `tools/rs-process-oracle/live_world.rs` learns the new inputs/actions and snapshot
fields (`wallet`, `parent`, `turret`, `gettingAmmo`, `plan`, `state`, `ripcord`, `baseCaptures`, and
`exports`/`exportObjects` under `observeExports`); `LiveWorld.cs` drives the **production** C# host
methods with a real `_peerShips` record set (`LiveShip` + `PlayerWallet`), implements the probe's
`IIgcSite` ripcord legs over the shipped host (`RequestRipcord`, `ContinueRipcord`, `UseRipcord`), wires
`ShipDocked`, `CarrierLanding`, `StationCaptured`, `RequestRipcordReceived` and `RipcordUsed`, applies
the shipped `DiscoveryLatch` to the sweep's rise edges and uses a silent `IServerTransport` sink
(`NullTransport.cs`) for the real notifies. `live_corpus.py` adds the priced/board/reload/ripcord cores
and the eight scenarios; `live_world.py` lists them and the six controls; `check.py`'s summary line
reports `live-world=75 live-controls=30`.

## C#-compared scenarios and compiled controls

New public fixtures (owned): `live-dock-restock`, `live-board-refund`, `live-capture`,
`live-carrier-relaunch`, `live-wingman-resupply`, `live-repair-allied`, `live-alliance-visibility`,
`live-auto-ripcord`, plus the cores `live/wallet.igc`, `live/capture.igc`, `live/reload.igc` and
`live/ripcord.igc`. Each runs its own tick count, compares every scalar as raw bits against the
production C# probe and keeps a committed gzip golden.

Actual output (`process-write.log`, re-confirmed by `process-strict.log`):

```
live-dock-restock: snapshots=20 raw state/shot records exact
live-board-refund: snapshots=10 raw state/shot records exact
live-capture: snapshots=10 raw state/shot records exact
live-carrier-relaunch: snapshots=10 raw state/shot records exact
live-wingman-resupply: snapshots=40 raw state/shot records exact
live-repair-allied: snapshots=100 raw state/shot records exact
live-alliance-visibility: snapshots=60 raw state/shot records exact
live-auto-ripcord: snapshots=120 raw state/shot records exact
NEGATIVE_CONTROL live-refund-lost caught scenario=live-board-refund first_divergence=world[0].ships[0].wallet
NEGATIVE_CONTROL live-restock-lost caught scenario=live-dock-restock first_divergence=world[0].ships[0].fraction
NEGATIVE_CONTROL live-capture-lost caught scenario=live-capture first_divergence=world[0].baseCaptures[1]
NEGATIVE_CONTROL live-resupply-lost caught scenario=live-wingman-resupply first_divergence=world[0].ships[0].basis[0][0]
NEGATIVE_CONTROL live-alliance-blind caught scenario=live-repair-allied first_divergence=world[0].ships[0].repairTarget
NEGATIVE_CONTROL live-ripcord-off caught scenario=live-auto-ripcord first_divergence=world[0].ships[0].basis[0][0]
PROCESS_LIVE_WORLD_PASS scenarios=75 snapshots=6691
PROCESS_ORACLE_PASS transports=3 separate+mixed TCP/WS same-seat services/drain clocks=2 briefings=10 provisioning=2 research-transports=3 research-consumers=3 process-controls=3 live-world=75 live-controls=30
```

The 24 pre-existing live controls still catch their named divergences. The exported-map control
(`live-exported-active-flag`) re-targets its named field from `eye` to the same seen-bit proof now that
the latch snapshot follows it (`live_world.py`, one line); its mutant is still caught at the same
scenario. No C# seam was added: `src/Allegiance.Server` and `src/Allegiance.Core` are untouched, and the
manifest holds only owned paths (156 relative paths, no shared-file pin).

## Verification

Logs are under `.scratch/rs-h69g2/` (ignored).

- `cargo fmt --check`: clean.
- `cargo clippy --workspace --all-targets --locked -- -D warnings`: clean (`clippy.log`).
- `cargo test --workspace --locked` with `TMPDIR=/tmp`, **3×**: each run **798 passed / 0 failed /
  2 ignored** (the existing schema doctests) — `cargo-test-{1,2,3}.log`.
- `cargo deny --locked check`: unavailable on this host (`error: no such command: deny`, `deny.log`);
  no dependency was added and `Cargo.toml`/`Cargo.lock` are unchanged.
- `dotnet build AllegianceCore.slnx -p:NuGetAudit=false --disable-build-servers -nodeReuse:false
  -p:UseSharedCompilation=false`: **0 warnings / 0 errors** (`solution.log`). `-p:NuGetAudit=false`
  was needed only for the pre-existing NuGet advisory below.
- `tools/build-tools.sh`: the plain run fails the four `p1065..p1069` proof tools on the pre-existing
  NU1903 (`Microsoft.Extensions.Validation` 10.0.10, GHSA-rqwp-67g9-2w53, pulled by
  `Allegiance.ClientCore.Game.Browser`), nothing this lane touched (`build-tools.log`); the same script
  with `NuGetAudit=false` builds **all 217 tool projects** (`build-tools-nuget.log`,
  `build-tools: all 217 tool projects built`, exit 0).
- `tools/rs-process-oracle/check.py --write` then strict `check.py`: both **PASS**
  (`process-write.log`, `process-strict.log`) — 3 transports + mixed services/drain, 10 briefings,
  2 provisioning cases, 3 research consumers, 3 process controls, **75 live-world scenarios / 6,691
  snapshots / 30 compiled live controls**.
- Legacy oracle sweep (`legacy-summary.txt`, one log per tool): **all 14 steps PASS** —
  `clients-check`, `clients-smoke`, `admin-check`, `admin-live`, `events-check`, `events-live`,
  `resume-check`, `directory-check`, `directory-live`, `metrics-check`, `config-check`,
  `join-write`, `join-strict`, `join-live`.
- Public-repo hygiene: 105 changed paths (1.36 MB total, goldens included, under the 2 MB cap), no new media, no secret pattern, personal email or
  `/home/<user>` path in any changed code/test/tool file (the glossary's own pre-existing prose is the
  only match for the scan words). No commits or pushes.

## Remaining

Nothing in brief items 1–5. The carry-over families keep their owners: H49 purchase/loadout (the desired
loadout list `RestockOnDock` re-buys is `BUY_LOADOUT`'s write), session peers/acknowledgements
(RS-H69F/H69H), launchers/missiles/probes/chaff (RS-H42B), host death/eject/scoring and PendingHit
output, ordinary Games activation, the H24 registry unification, coverage audit, performance work and
the rig runs stay outside this lane. The carrier-landing *detection* geometry (bay planes) needs the
artwork corpus, so the scenario drives the host's relaunch body directly, as the brief's
"ship inputs/commands" method allows; detection itself is H43's shipped kernel.
