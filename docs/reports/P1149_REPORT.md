# P1149_REPORT.md — client loadout parity: default cargo fill, same-hull RestoreLoadout, custom slots on disk, turret gunner seat

- Started: 2026-12-16 (UTC)
- Base: `410d0ffa2` "docs(p1148): drop the lane home path from the report"
- Lane: hermes, worktree `~/wt-p1149`, branch `hermes/p1149`
- Scope: client-only — shared `src/Allegiance.ClientCore.Game` loadout model/UI glue,
  browser `src/Allegiance.ClientCore.Game.Browser/HangarLoadout.cs`, client
  `ClientWorld` saved loadout, profile storage whitelist, tests, parity/glossary.
  Rust frozen and untouched; no server buy-path change (P1148 final); no bot-side
  change (`src/Allegiance.Bot` has no `ShopModel` use). No commit, push or
  `git stash`; all edits remain in the working tree.
- Environment: .NET SDK 10.0.405, Debian container, artwork `/srv/corpus/Artwork`,
  native `/srv/corpus/Allegiance/src` (read-only). Raw logs/TRX:
  `~/allegiance-evidence/P1149/logs/` and `~/allegiance-evidence/P1149/TestResults/`.

## Brief items

| Item | Status | Evidence / native cites |
|---|---|---|
| 1. Default loadout fills the cargo hold | **done** | Native `clintlib.h:2143-2296`. Port: `src/Allegiance.ClientCore.Game/Rendering/ShopModel.cs:810-839` seeds the docked cargo into the pending loadout at native negative wire mounts `-5..-1` (`Igc/igc.h:845`); `:1616-1798` `DefaultLoadoutFor` → `DefaultMountedLoadoutFor` + `AddDefaultCargo` ports the fill in native order: nanite successor of part 91 when hull mount 0 accepts its mask (`:1697-1701`), ammo pack only when a mounted weapon has `CAmmoPerShot > 0` (two packs when `MaxWeapons > 2`, `:1677-1687`, `:1727-1731`), fuel pack only with a mounted afterburner (second on combat ships, `:1672-1675`, `:1733-1734`), one dispenser item on combat ships (`:1736`), non-combat `prox` successor (twice for GT scouts when `cargo < -2`) or Technoflux plasma generator (`:1735-1751`), then spare missiles/dispenser/fuel/ammo/chaff over the remaining slots (`:1754-1776`). Station `CanBuy` is the tech-filtered offer list (`InCatalog`; successor resolution `FurthestOfferedPartOrDefault`, `:1292-1303`); amounts use the native hull `SetAmount` clamps via `Ship.ClampPartAmount` (`:1703-1712`). Pending cargo is part of `ChosenParts` (`:118`, `:839`), saved by custom slots, priced by `ValueOf`/`NewLoadoutValue` (`:200-263`) so shown cost stays new ship minus old ship (`FedSrv.CPP:6183-6193`), and sent on Buy/Launch (`LoadoutBuyFlow.Purchase`, `Game1.AutoProof.cs`). `Slots`/`SlotRows` remain mounted-only; cargo is edited by Default/Restore/custom slots and carried. Tests: `P1149LoadoutClientParityTests` `Default_loadout_fills_the_cargo_hold_in_native_order_and_amounts`, `Combat_default_fills_ammo_then_spares_without_fuel`, `Fuel_needs_an_afterburner_and_ammo_needs_an_ammo_weapon`, `Cargo_parts_the_station_cannot_buy_are_skipped`; live `P1149DefaultLoadoutCargoLiveTests.Default_loadout_with_cargo_buys_and_launches_and_wallet_matches_shown_cost_Live`; existing P1012/P1017/P571 expectations adapted to the now-mandatory cargo entries. |
| 2. Same-hull `RestoreLoadout` at screen open | **done** | Native `WinTrek/load.cpp:534-538` → `clintlib.h:1480-1636`, same-hull branch `:1489-1628`. Port: `ShopModel.cs:938-1318` `RestoreSavedLoadout` dispatches `savedHullId == CurrentHullId` to `RestoreSameHullLoadout` (`:1068-1171`): budget = money + `CurrentShipValue` minus the successor hull's price (`:1075-1078`, native `:1480,1505` / `:1880`); successor hull `BuyableHullOrDefault` (`:1072`, native `:1499-1503`); each docked mounted part is re-bought as the station successor via `BuyPartOnBudget` (`:1097-1106`, native `:1516-1527`) or re-used with its old amount when unbuyable (`:1107-1136`, native `:1528-1555`); cached duplicate marking follows native backwards sorted search (`MarkCachedDuplicated :1175-1193`, native `:1557-1578`); cached unconsumed entries fill empty module slots or the cargo hold starting at `-c_maxCargo` (`:1139-1161`, native `:1586-1622`) with `BuyablePartOrDefault` / `ResolveSimilarPart` (`:1272-1290`, native `GetSimilarPart :453-470`); an upgraded hull fills remaining mounted slots with `TryToBuyPartsOnBudget` (`:1253-1270`, native `:1624-1628`). `ClientWorld.SavedLoadout` now stores cargo (`ClientWorld.cs:379-382,420-432`, native `SaveLoadout` `clintlib.h:1437-1478`); desktop `Game1.Panes.cs:2305-2339` and browser `HangarLoadout.cs:318-340` invoke the branch once at dock/screen open (property `ShopModel.RestoredAtOpen :964`). **Native defect ruling:** `clintlib.h:1546` reads `else if (budget >= price) amount = 0`, which drops affordable non-launchers and keeps unaffordable ones; the unambiguous intent is `budget < price` (same defect class/ruling as P1148's `shipIGC.h:1075`), and the port implements the intent (`ShopModel.cs:1127`). Tests: `P1149LoadoutClientParityTests` `Same_hull_restore_rebuys_mounted_parts_as_successors_and_refills_cargo_and_empty_slots`, `Same_hull_restore_upgrades_the_hull_to_its_buyable_successor`, `Same_hull_restore_budget_stops_the_refill_as_native`, `Same_hull_restore_reuses_an_unbuyable_mounted_part`, `A_different_hull_does_not_take_the_same_hull_branch`; existing P996 tests stay green. |
| 3. Custom loadout slots saved to disk | **done** | Native `SaveCustomLoadoutFile`/`LoadCustomLoadoutFile` `clintlib.h:1901-1975`, one file per core `loadouts_<IGCStaticFile>` (`:1908-1909,1956-1957`), loaded at mission entry `clintlib/appmsg.cpp:3043`; import drops unknown hulls/parts `clintlib.h:2035-2107`. Port: `ShopModel.cs:1920-2140` `ShopCustomLoadouts` stores all Ctrl+digit slots per core in `loadouts_<core>.json` through `Platform/ProfileStorage.cs` (`LoadCore :1956-1971`, `SaveCustomLoadoutFile :2062-2116`, atomic `.tmp` + move, manual JSON writer/reader); desktop starts with `IntroPreferences.DirectoryPath`, browser uses the same logical file names via `Platform/ResidentProfileStorage.cs:10-37` whose whitelist now accepts `loadouts_<core>.json` (letters/digits/`._-` only aside from the fixed prefix/suffix). Desktop loads at startup (`Game1.Lifecycle.cs:401-407`) and switches to the mission core at dock (`Game1.Panes.cs:179-183`); Ctrl+digit saves the file and cues `positiveButtonClickSound` only on save success (`Game1.Panes.cs:424-432`); browser loads the core at dock and shares the store (`HangarLoadout.cs:88-104,241-247`) with `SaveCustomLoadoutToSlot`/`RestoreCustomLoadout` exposed on `BrowserHangarModel` (browser Ctrl+digit hotkeys are not bound in the browser input map — hand-off). Missing/corrupt/other-core payloads leave an empty store without throwing and never touch player.json/hud.json; stale hull/part ids are dropped on load (`ShopModel.cs:1973-2055`). Tests: `P1149LoadoutClientParityTests` `Custom_loadout_slots_survive_a_restart_per_core_without_touching_other_files`, `Browser_resident_storage_keeps_custom_loadouts_per_core`, `Corrupt_other_core_and_stale_slot_files_degrade_safely`. |
| 4. Turret slot gunner seat | **done (verified; the seat drawing already landed in P1014/P1018)** | Native `WinTrek/load.cpp:176-205`, mount arithmetic `GetMount() + pht->GetMaxFixedWeapons() - partShipHull->GetMaxFixedWeapons()` `:183-185`. Base already had `LoadoutV2Model.SlotRows` filling `GunnerName` (`LoadoutV2Model.cs:440-484`), `LoadoutV2Presentation.GunnerMount` (`:54-55`) and `SlotRow` drawing `"Gunner: " + (GunnerName ?? "<open>")` (`:174`), wired in desktop `Game1.LoadoutV2.cs:50-60` and browser `HangarLoadout.cs:329-336` from live seating `HudInventoryPaneBuilder.SourceShipOccupants` (`HudInventoryPane.cs:83-96`, ParentId/BoardTurretId). P1149 verifies the live resolver/mapping and both styles: test `P1149LoadoutClientParityTests.Turret_slot_rows_use_live_seating_and_native_mount_mapping_in_both_styles`; fresh real-window captures (same fixture/real Game1/loopback, P1018_PASS 8 checks each) in `docs/reports/P1149_assets/classic-1920x1080-hardpoint-bomber.png` and `modern-1920x1080-hardpoint-bomber.png`, both individually viewed: TURRET 1 shows `PW AutoCan 1` + `Gunner: Proof gunner`, TURRET 2 shows `Gunner: <open>`, and the preview label reads `TURRET 1 / Proof gunner`. |

### Browser hangar (`src/Allegiance.ClientCore.Game.Browser/HangarLoadout.cs`) per item

- **1 cargo/default:** shares `ShopModel` verbatim (`EnterDock` builds the same `ShopModel` with `own.Cargo`), so the default cargo fill, pricing and wire request are the desktop/shared model's; no browser-only rule.
- **2 same-hull restore:** shares `ShopModel.RestoreSavedLoadout`; `BrowserHangarModel.RestoreLifepodLoadout` (`HangarLoadout.cs:318-340`) now calls the same-hull branch when the saved hull equals the docked hull (combined saved mounted+cargo), once per dock via `RestoredAtOpen`.
- **3 slot files:** shares `ShopCustomLoadouts`; `EnterDock` loads `loadouts_<core>.json` from `ProfileStorage.Default` (the browser's `ResidentProfileStorage` whitelist accepts it), and the model exposes `CustomLoadouts`, `SaveCustomLoadoutToSlot(int)` and `RestoreCustomLoadout(int)` (`:88-104`). Browser Ctrl+digit input bindings are not part of the browser input map; wiring those keys to these two methods is the remaining browser UI hand-off.
- **4 gunner seat:** shares `LoadoutV2Model`/`LoadoutV2Presentation` and already wires the resolver from `SourceShipOccupants` through `GunnerMount` (`:329-336`); both styles draw the same rows.

### Bot side check

No bot-side code uses `ShopModel` (`grep -rn ShopModel src/Allegiance.Bot tools/allegiance-mcp` finds none); bot loadout sends remain unchanged. No server buy-path file was modified.

## Native intent

A ship is bought as a whole ship: native `BuyDefaultLoadout` fills the hull's mounted slots and then the five cargo slots in a fixed tactical order (nanite, ammo for ammo weapons, fuel for afterburners, a combat dispenser, scout prox/plasma, then spare launchers), each part only if the docked station sells it and at the quantity the hull's `SetAmount` allows. Opening the hangar runs `RestoreLoadout`: for the ship's own hull it upgrades to the station's furthest buyable hull successor, re-buys the mounted kit as station successors (or keeps an unsellable old part), refills cached cargo and empty module slots, and spends no more than money + old ship value; the buy price is always new ship value minus old ship value. Ctrl+digit slots are a client-owned, per-core disk file read when entering the game. A turret slot shows the seated gunner's name or `<open>`, mapped from the chosen hull's absolute turret mount back to the current ship's relative seat.

## Modern approach

The shared pure `ShopModel` carries one pending inventory list containing mounted parts and cargo at native negative wire mounts; one `AddDefaultCargo` table feeds Default, hull-change replay and custom slots; one `RestoreSameHullLoadout` path handles the cache within a single budget function mirroring native `BuyPartOnBudget`; and `ShopCustomLoadouts` is a small JSON store bound to the shared profile-storage abstraction (desktop files, browser resident snapshot) with defensive parsing and core-table filtering. The existing V2 presentation draws the turret seat from the live client world without duplicating rules. Desktop and browser share every model rule; browser persistence uses the same ProfileStorage whitelist.

## Native sources read

- `clintlib/clintlib.h:1305-1381` (`BuyPartOnBudget`, `TryToBuyParts`), `:1425-1478` (`SaveCustomLoadout`/`SaveLoadout`), `:1480-1636` (`RestoreLoadout`, same-hull branch `:1489-1628`, native defect `:1546`), `:1790-1868` (`ReplaceLoadout` clone/fallback), `:1901-2107` (`LoadCustomLoadoutFile`/`SaveCustomLoadoutFile`/import/export), `:2110-2298` (`BuyDefaultLoadout` mounted+cargo).
- `WinTrek/load.cpp:58-122,176-205` (slot/mount/gunner or `<open>`), `:534-538` (`LoadoutImpl` constructor `RestoreLoadout`), `:1476-1531` (BuyHull/Buy/Launch), `:1639-1648` (Default), `:2219-2250` (Ctrl+digit save file/cue and restore).
- `clintlib/appmsg.cpp:2022-2027,3043`; `Igc/igc.h:845-846` (`c_maxCargo`/`c_mountNA`), `:549-550` (pack types); `Igc/stationIGC.h:383-470` (`CanBuy`/`GetSuccessor`/`GetSimilarPart`); `Igc/shipIGC.h:396-406` (`GetValue`), `:848-873` (`EquivalentShip` cargo), `:1490-1513` (`CreateAndAddPart`/`SetAmount`); `Igc/magazineigc.h:107-126`, `Igc/dispenserigc.h:108-129`, `Igc/packigc.h:102-124`; `FedSrv/FedSrv.CPP:6183-6193`.

## Tests

New tests (all in `tests/Allegiance.ClientCore.MonoGame.Tests/`):

- `P1149LoadoutClientParityTests.cs` — 13 cases:
  - item 1: `Default_loadout_fills_the_cargo_hold_in_native_order_and_amounts`, `Combat_default_fills_ammo_then_spares_without_fuel`, `Fuel_needs_an_afterburner_and_ammo_needs_an_ammo_weapon`, `Cargo_parts_the_station_cannot_buy_are_skipped` (real PCore001 hulls 92/124/123; exact native order/amounts at mounts -5..-1).
  - item 2: `Same_hull_restore_rebuys_mounted_parts_as_successors_and_refills_cargo_and_empty_slots`, `Same_hull_restore_upgrades_the_hull_to_its_buyable_successor`, `Same_hull_restore_budget_stops_the_refill_as_native`, `Same_hull_restore_reuses_an_unbuyable_mounted_part`, `A_different_hull_does_not_take_the_same_hull_branch`.
  - item 3: `Custom_loadout_slots_survive_a_restart_per_core_without_touching_other_files`, `Browser_resident_storage_keeps_custom_loadouts_per_core`, `Corrupt_other_core_and_stale_slot_files_degrade_safely`.
  - item 4: `Turret_slot_rows_use_live_seating_and_native_mount_mapping_in_both_styles`.
- `P1149DefaultLoadoutCargoLiveTests.cs` — live loopback: default Lxy Scout with 5 cargo parts buys+launches through the P1148 server rule (ACK `FBoughtEverything=true`, `FLaunch=true`), server `CargoHold` has 5 parts and wallet moves by exactly the shown `ShopModel.Cost` ($500).

**Red run on base `410d0ffa2`** (`~/allegiance-evidence/P1149/logs/red-test.log`): the first 9 new tests compiled against the unchanged model and ran: **8 failed, 1 passed**. Failures were the cargo-fill expectations (no cargo entries on base), same-hull restore outcomes (base lifepod branch dropped/ignored docked mounted parts and budget), including 8 assertions across the four item-1 tests and four item-2 tests; the item-4 regression passed because that seat display was already landed by P1014/P1018. Item-3 persistence tests reference the new per-core `ShopCustomLoadouts` API and `ResidentProfileStorage` whitelist, which do not exist on base (API/compile red), and passed after implementation.

Changed existing tests (behavior now intentionally carries cargo):

- `P571DefaultLoadoutTests`: mounted-part assertions skip negative cargo mounts; `Selecting_adv_scout...` asserts the mounted default set and leaves cargo to the P1149 tests.
- `P1012HullSwitchCarryOverTests`: `Shape` compares mounted parts; `Current_ship_value_counts_the_cargo_hold` now expects the carried cargo (`NewLoadoutValue 300`, `Cost 0`) instead of the old sell-back; fewer-mount check signs mount ids.
- `P1012HullSwitchMoneyLiveTests`, `P1017BuyFlowLiveTests`: live ack comparisons count mounted + cargo; `P1017BuyFlowTests` hull-only case uses a bare hull fixture (no preferred parts/hardpoints/sockets) because default loadouts now carry cargo.

## Gate

All runs used the lane's anti-hang flags (`--disable-build-servers -nodeReuse:false
-p:UseSharedCompilation=false`, offline `-p:NuGetAudit=false`), the shared test lock
(`/tmp/allegiance-test-tiers.lock`), and `TMPDIR` outside the worktree. Raw logs/TRX:
`~/allegiance-evidence/P1149/logs/` and `~/allegiance-evidence/P1149/TestResults/`.

- **Builds:** `dotnet build AllegianceCore.slnx` → **0 warnings, 0 errors**
  (`logs/build-solution2.log`, 19.8 s). `tools/build-tools.sh` (DOTNET wrapper with
  the anti-hang flags) → **all 220 tool projects built**, 0 warnings/errors
  (`logs/build-tools-2.log`). Client-only change: no `src/Allegiance.Server` or
  `src/Allegiance.Core` modification, so the Server AOT publish gate does not apply
  (and was not run).
- **Resume re-verification (after the lane was interrupted, on the final tree):**
  solution build → 0 warnings / 0 errors (`logs/build-solution-verify.log`); the 14
  new tests → **14/14 ×3** (`logs/verify-new-run1..3.log`); the affected existing set
  → **407/407 ×3** (`logs/verify-affected-run1..3.log`, re-run because the first
  affected pass ran against binaries older than the last source edit,
  `Game1.Lifecycle.cs`); browser `P1070HangarTests` **20/20 ×3** and ClientCore
  `P996LifepodSavedLoadoutTests` **6/6 ×3** (`logs/verify-browser-run*.log`,
  `logs/verify-cc-run*.log`); both screenshots re-opened and described
  (`docs/reports/P1149_assets/`: TURRET 1 `PW AutoCan 1` / `Gunner: Proof gunner`,
  TURRET 2 `PW AutoCan 1` / `Gunner: <open>`, preview `TURRET 1 / Proof gunner`;
  Classic gold text vs Modern cyan panels).
- **New tests 3× alone:** `P1149LoadoutClientParityTests` (13) +
  `P1149DefaultLoadoutCargoLiveTests` (1) → **14/14 ×3** (`logs/p1149-new-run1..3.log`).
- **Affected existing tests 3× alone:** 407 tests across `ShopModelTests`,
  `ShopLauncher*`, `P571DefaultLoadoutTests`, `P764*`, `P996LifepodHangar*`,
  `P1012*`, `P1014*`, `P1015*`, `P1016*`, `P1017*`, `P1018*`, `LoadoutV2*`,
  `P394*`, `ShopLayoutTests`, `PartInfoLayoutTests`, `P787B*`, `DockedHullOrbit`,
  `ShopNoAutoLaunch`, `P1006ScreenInput` → **407/407 ×3** (`logs/affected-run1..3.log`).
  Browser `P1070HangarTests` **20/20 ×3** (`logs/browser-run1..3.log`);
  ClientCore `P996LifepodSavedLoadoutTests` **6/6 ×3** (`logs/cc-run1..3.log`).
- **Red run on base:** `logs/red-test.log` (8 failed / 1 passed out of 9 compiled
  item-1/item-2/item-4 tests; item-3 tests are API-red because the per-core
  `ShopCustomLoadouts` constructor/save API and Resident whitelist do not exist on
  base). See Tests section above.
- **ONE Fast suite sweep, final tree:** `tools/run-tests.sh --tier fast --no-build
  --results-dir ~/allegiance-evidence/P1149/fast-results` (`logs/fast-tier.log`,
  `fast-results/summary.json`) → **17,985 tests in 636.9 s: FAIL** (runner exit 1).
  Every project except MonoGame passed: Browser 69/69, Update 55/55, Game.Browser
  567/567, Lobby 332/332, ClientCore 2,697 passed (2 quarantine passed), Core 7,039
  passed + 3 skipped, quarantines 17+2 passed. MonoGame: **7,197 passed, 3 failed,
  4 not executed** — all three failures are already-ledgered non-task families:
  `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` 1920
  default Classic+Modern (software-GL hashes, **fail 3/3** isolated, 19 passed each
  run) and `Skins.JetTargetLockTests.Draw_with_a_locked_leading_ordered_target_allocates_nothing`
  (allocation, **pass 3/3** isolated). Six over-limit executions are the ledgered
  heavy-fixture families (P796 civ 35/25, SC2 nanite civ 3/25, P814b, P999 civ 5);
  no threshold/quarantine changed. Ledgered in `docs/TEST_FLAKES.md` (P1149 section).
- **Screenshots (new media, individually viewed with vision):**
  `docs/reports/P1149_assets/classic-1920x1080-hardpoint-bomber.png` (441,106 B) and
  `modern-1920x1080-hardpoint-bomber.png` (441,770 B), produced by the production
  Game1 + loopback server proof (`--hardpoints=bomber`, `P1018_PASS` 8/8 checks each,
  `logs/shot-classic.log`, `logs/shot-modern.log`) and reviewed: both show TURRET 1
  `PW AutoCan 1 / Gunner: Proof gunner`, TURRET 2 `PW AutoCan 1 / Gunner: <open>`,
  and preview label `TURRET 1 / Proof gunner`.
- **Parity/docs checks:** `python3 scripts/parity-scorecard.py` exit 0
  (`parity-matrix.csv: validated 723 rows`, `sim-rules-matrix.csv: validated 863
  rows`; rows 533/536/537/724 moved to done, SIM-0325 updated);
  `python3 tools/p832a-mission-rules-audit.py --native-root /srv/corpus/Allegiance/src --check`
  exit 0 (351 bodies/cases); `python3 tools/check-glossary-links.py` OK (2,008 paths);
  `grep -c $'\r'` 0 on both edited CSVs.
- **Showcase never-parks 5×:** ClientCore `P700ShowcaseLiveTests.Local_showcase_never_parks_with_target_for_five_seconds`
  5 sequential locked runs (`logs/showcase-run1..5.log`, `logs/showcase-summary-clean.log`):
  **4 pass + 1 fail** (3m33s–8m04s each). The failure is run 2's
  `Most showcase ships must reach their objectives` arrival-window assertion
  (reached 23/30 vs the ≥24 threshold; longest speed<1 with a target 2.004 s,
  so the 5-second park rule never fired; 11 kills, 2,124 hits) — the ledgered
  load-sensitive arrival-window family (P996-era, 5 pass + 1 fail per 6-run arm),
  not a park violation and unrelated to this client-only lane. **3× isolated
  follow-up: pass / pass / pass** (6m33s / 2m28s / 4m13s,
  `logs/showcase-isolated-run1..3.log`) — ledgered in `docs/TEST_FLAKES.md`
  (P1149 section).
- **Not run / unfinished:** browser Ctrl+digit custom-loadout hotkeys are not bound
  in the browser input map (shared model/store + exposed BrowserHangarModel methods
  are in place); the Live training gate (`tools/run-training-tests.sh --no-build
  --repeat 3`) was not run (light gate, client-only change, no training changes).

