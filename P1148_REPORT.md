# P1148_REPORT.md — server loadout buy parity: re-use unsold parts, launch only when everything was bought, arm bought parts, unseat crew on a hull change

- Started: 2026-12-16 (UTC)
- Base: `ee6a70d87` "fix(parity): P1147 starmap cluster-goto buoy takes the client's buoy-id counter, not a hard-coded 0"
- Lane: hermes, worktree `/home/domingo/wt-p1148`, branch `hermes/p1148`
- Scope: server buy path (`src/Allegiance.Server/Server.ShipCommands.cs`), the shared
  part model (`src/Allegiance.Core/Sim/Ship.cs`, `src/Allegiance.Core/Sim/MountedPart.cs`),
  bot-side partial-grant handling (`tools/allegiance-mcp`), tests, parity rows and
  `docs/TEST_FLAKES.md`. Rust frozen and untouched; no HUD/client change; no commit,
  push or `git stash` — all edits stay in the working tree.
- Environment: .NET SDK 10.0.405, Debian container, artwork `/srv/corpus/Artwork`, native
  `/srv/corpus/Allegiance/src` (read-only). Raw logs are outside the repo under
  `~/allegiance-evidence/P1148/logs/` and `~/allegiance-evidence/P1148/TestResults/`.

## Brief items

| Item | Status | Evidence / native cites |
|---|---|---|
| 1. Part re-use from the old ship (`Igc/shipIGC.h:1044-1096`), launcher top-up and leftover ruling | **done** | `src/Allegiance.Server/Server.ShipCommands.cs:3062-3228` plans against an `oldPool` of old equipped + cargo parts (`Igc/shipIGC.cpp:1516-1549` holds both in `m_parts`); a part the docked station cannot sell is matched by exact part type, removed from the pool once, and moved as the **same** `MountedPart` instance through `src/Allegiance.Core/Sim/Ship.cs:3609-3658` `RemountReusedPart` (native `ppart->SetShip(this, mountID); ppart->Arm();` `shipIGC.h:1051-1052`). A non-launcher keeps its old amount (native does not call `SetAmount`), a launcher keeps its own rounds and scavenges the other old same-type instances while below requested `maxAmmo` (`shipIGC.h:1057-1090`); overflow keeps the positive `newAmmo - maxAmmo` leftover in the pool for a later requested entry (else destroyed at `:1102-1110`). `RemountReusedPart` keeps instance identity/PartId/Type/FreeSpawn, updates Amount/MountId, re-realizes a weapon and arms it. Cost accounting stays native `new ship value - old ship value` (`FedSrv.CPP:6183-6193`): a paid re-used part appears on both sides and nets to 0; `FreeHardware`/`FreeSpawn` keeps only all-free contributors free. Tests: `P1148LoadoutBuyParityTests.Unsellable_carried_part_is_reused_as_the_same_instance_and_armed`, `Reused_unsellable_part_lets_the_ship_launch`, `Reused_launcher_is_topped_up_and_the_native_intent_leftover_is_positive`; existing `BuyLoadoutPricingLiveTests.Owned_Unsellable_Part_Is_Reused_Not_Dropped`, `P1140DockRestockParityTests.Re_used_launcher_conserves_the_ships_owned_rounds`. |
| 2. Launch only when everything was bought (`FedSrv.CPP:6247`) | **done** | `Server.ShipCommands.cs:3078` tracks native `bComplete` (`Igc/shipIGC.h:1025-1112`); `:3392-3407` sets `FBoughtEverything` and `FLaunch = fLaunch && bComplete` in the ACK; `:3437` only `PerformUndock` when `bLaunch`. Unknown part (`:1028-1029`), `CanMount` failure, occupied mount (`:1029-1031`), successor mount failure, and an unsellable part with no old instance make the buy incomplete; a successful re-use stays complete. The ACK carries the real resulting inventory (`:3391`). Native literal note: C++ clears `bComplete` only in the outer `else` at `shipIGC.h:1097`, so the reuse-failure branch does not clear it there; the port treats a requested part that is neither bought nor re-used as not bought per the P1148 acceptance rule and P1017's incomplete-buy client contract. Zero-part hull-only keeps the historical `FBoughtEverything=false` for P26/P27/P28 wire compatibility while `bComplete/bLaunch` stay true, so hull-only launches still work. Tests: `P1148LoadoutBuyParityTests.Unsellable_part_not_carried_is_absent_but_the_buy_is_complete_and_launches_as_native`, `Everything_bought_with_fLaunch_launches`; existing `P1017LoadoutBuyServerTests`, `P1017BuyFlowLiveTests`, `LoadoutRoundTripTests`, `LaunchUndockTests`, `P653EconomyLoadoutIntegrityTests`, `P996LifepodRespawnLiveTests`. |
| 3. Arm every bought / re-used part (`Igc/shipIGC.h:1039-1040`, `:1052`) | **done** | Fresh buys already used `FullyMounted` from P1017 (`P1017LoadoutBuyServerTests.Every_bought_part_is_armed_whatever_fraction_the_client_sends`); P1148 verifies the native `Arm()` state for the re-used path too: `RemountReusedPart` (`Ship.cs:3609-3658`) sets mount fraction 1, weapon `NextFire = LastUpdate` (`weaponIGC.h:149-153`), launcher `TimeLoaded = LastUpdate` (`magazineigc.h:100-104`, `dispenserigc.h:101-105`), shield charge full (`shieldIGC.h:99-103`); pack `Arm()` is a no-op (`packigc.h:93-95`), cloak/afterburner set fraction 1 (`cloakigc.h:114-117`, `afterburnerIGC.h:167-170`). `Server.ShipCommands.cs:3328-3349` mounts every plan entry armed with `ExpandedPartData.FullyMounted`. Tests: new `P1148LoadoutBuyParityTests` reused-armed cases + existing P1017 arming test / `Bought_parts_arrive_fully_mounted_Live`. |
| 4. Unseat crew on a hull change / same-hull lost turret part (`FedSrv.CPP:6212-6245`) | **done — verified, already landed in P1017; no gap remained** | `Server.ShipCommands.cs:3464-3504` `BootPassengersAfterPurchase` (called at `:3384` before the ack). Native `SetBaseHullType` re-seats turret gunners by number and clears `TurretID` only when the new hull lacks that turret (`Igc/shipIGC.cpp:1379-1399`); `FedSrv.CPP:6214-6224` then boots only `GetTurretID() < 0` observers on a hull change. A gunner whose new turret has no gun stays (the gunless check is the same-hull branch `:6225-6245`; nothing else in `FM_C_BUY_LOADOUT` `:6151-6293` boots it), and a gunner with no turret becomes an observer and leaves. Same hull with turrets: any passenger whose turret id matches no part mount id leaves (cargo included; observer slab NA=-1 matches the first cargo mount). `PerformLeave` (`Server.Docking.cs:233-294`) is native `LeaveShip` (`FedSrv.CPP:2277-2320`): lifepod hull, docked, side-wide `LEAVE_SHIP(94)` (`:2312-2316`). Tests: `P1017LoadoutBuyServerTests` (hull change re-seat/boot, hull without turrets, same hull turret/no-part, observer/cargo-slot both ways), `P1017BuyFlowLiveTests.Hull_change_boots_a_gunner_and_an_observer_Live` / `Same_hull_buy_boots_the_gunner_whose_turret_lost_its_gun_Live` (clients receive LEAVE_SHIP; final state verified). |

### Bot side check (no server weakening)

- `src/Allegiance.Bot` has no autonomous loadout picker: `Bot.SendBuyLoadout`
  (`src/Allegiance.Bot/Bot.cs:1176-1180`) is a generic wire sender and the console
  `Program.cs:96` sends a hull-only `fLaunch:true`; there is no "launch even when a part
  was dropped" assumption in that project.
- The showcase/skirmish bot manager (`tools/allegiance-mcp`) **did** assume a partial
  grant could still launch (`BotManager.Lifecycle.cs:418` comment) and would have stayed
  docked repeating the dropped part. Fixed on the bot side, not the server:
  - `SpawnLaunch.Confirm` (`SpawnLaunch.cs:65-118`) now treats a matching ACK with
    `fLaunch=false` as the final answer to that attempt, ignores ACKs seen before the
    retry send, and re-sends the REAL granted loadout (new optional `resend` callback)
    instead of the refused request; the native client does the same (`load.cpp:2193-2205`
    copies the real ship after an incomplete purchase, and the next Launch sends it).
  - `BotManager.BuyAndConfirmLaunch` (`BotManager.cs:741-750`) passes
    `resend: ack => SendBuyLoadout(ack.HullId, true, ack.Parts)` from both plain Bot and
    ConnectionSession spawn paths (`:637-639`, `:855-859`).
  - `BotManager.Lifecycle.RelaunchDockedPod` (`BotManager.Lifecycle.cs:216-253`) detects a
    refused launch whose hull was granted (`granted.HullId == bot.HullId` or successor) and
    re-requests that granted hull/loadout (skipping the tech repick), while a full refusal
    (e.g. funds, old hull kept) still uses the previous-legal-loadout fallback.
  - `BotManager.Routines.SendRoutineLaunch` (`BotManager.Routines.cs:222-232`) does the
    same for the 3-second docked routine retries, using the previous ACK's granted hull/parts.
  - Test: `tests/Allegiance.ClientCore.Tests/P657SpawnReliabilityTests.cs:215`
    `Partial_grant_retries_with_the_granted_loadout_without_the_dropped_part`.

### Native defect classification — launcher top-up overflow (`Igc/shipIGC.h:1075`)

Native writes `ppartOther->SetAmount(maxAmmo - newAmmo)` inside
`if (newAmmo > maxAmmo)`, which is a NEGATIVE number (`newAmmo - maxAmmo` is the
leftover; `short` `SetAmount` only clamps the upper bound — `magazineigc.h:107-126`,
`dispenserigc.h:108-127` — so the negative quantity actually becomes the part amount).
The surrounding loop clearly intends to set the other old instance to the leftover and
keep it in `partsOld` for a possible later requested entry (it is terminated by the
cleanup at `shipIGC.h:1102-1110` only if never re-used). **Classification: native bug**
(sign inverted, not native design/era constraint; the intent is unambiguous from the
variable name and the subsequent `ppart->SetAmount(newAmmo)`). The port implements the
intent: `Server.ShipCommands.cs:3200` stores `newAmmo - maxAmmo` as a positive leftover,
keeps that old instance in the pool for a later request, and destroys it at the end if
unused. Test `Reused_launcher_is_topped_up_and_the_native_intent_leftover_is_positive`
pins the leftover on the old instance (`oldCargo1.Amount == 3` after 4+4+4 with max 9) and
the re-used second part carrying 3 rounds. This refines P1140 C-06 (which classified the
sign bug and dropped excess in the no-overflow test); the ruling is recorded in parity row
543.

## Native intent

The hangar is a shop with a single settlement rule: trade in the old ship's value and pay
for the new ship's value. A part the station no longer sells still belongs to the player:
native moves that exact old instance onto the new ship, arms it, and — if it is a
launcher — consolidates the ship's other rounds into it up to the requested loadout
amount, keeping the remainder. Launch is "buy this and go": if any requested part could
not be bought/re-used at all, the purchase reports incomplete and the ship stays docked;
otherwise the same request launches it. Parts are ready the moment they are mounted
(`Arm()`), and crew only stay aboard while the hull still has their seat.

## Modern approach

The port keeps one projection pass before mutation (`Server.ShipCommands.cs:3058-3262`):
it resolves the requested hull/parts, walks a small `oldPool` mirroring native
`partsOld`, decides bought vs moved instance, arms every entry, prices the projected ship
with the existing `PartValue`/`RefundableShipValue`/`FreeHardware` rules, and refuses
before touching the ship if the wallet cannot cover the cost. Re-used instances are moved
by one shared `Ship.RemountReusedPart` primitive rather than copying wire records, so
instance identity, type and free-spawn provenance survive; the ACK and launch decision
come from the same projected result. Bot retries are handled in the bot's spawn/relaunch
scheduler using the ACK's real granted loadout, leaving the server rule strict.

## Verification

All .NET test runs used the shared lock (`/tmp/allegiance-test-tiers.lock`) and
`--disable-build-servers -p:UseSharedCompilation=false -p:NuGetAudit=false` (offline NuGet
cache). Raw logs: `~/allegiance-evidence/P1148/logs/`; TRX/log dirs under
`~/allegiance-evidence/P1148/TestResults/`.

- **Red run on base `ee6a70d87`** (before server/model changes; `red-test.log`):
  `P1148LoadoutBuyParityTests` — **4 failed, 1 passed**. Failures: reused-part instance
  identity/amount (`Assert.Same`, old code created a fresh part with requested amount 20
  instead of moving the old amount-1 instance), reused-launcher identity/leftover (old
  code mounted fresh 9/3 records), unsellable-not-carried still launched (`FLaunch=true`,
  ship undocked), and the reused-launch identity case. `Everything_bought_with_fLaunch_launches`
  passed on base. Items 3/4 (fresh arming, crew) were already fixed by P1017; their old-code
  red runs are recorded in `docs/reports/LOADOUT_V2_BUY_FLOW_P1017.md`, and P1148 keeps
  those tests green while adding reused-instance arming.
- **Builds:** `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` → **0 warnings, 0 errors**
  (`build-final.log` on the finished tree; `solution-build-3.log` after the last code edit).
  `tools/build-tools.sh` (with a `DOTNET` wrapper injecting `-p:NuGetAudit=false`) →
  **all 220 tool projects built**, exit 0 (`build-tools-final.log`; `build-tools.log`).
  AOT publish
  `dotnet publish src/Allegiance.Server/Allegiance.Server.csproj -c Release -r linux-x64
  --self-contained -p:PublishAot=true` → success, **0 IL2026/IL3050 warnings** (`aot-publish.log`).
- **Targeted tests 3× alone (`--no-build`):**
  - New `P1148LoadoutBuyParityTests`: **5/5 ×3** (`core-3x.log`).
  - Existing buy/loadout server+live classes (`P1017LoadoutBuyServerTests`,
    `BuyLoadoutPricingLiveTests`, `LoadoutRoundTripTests`, `HullSwapLiveTests`,
    `P1140DockRestockParityTests`, `P653EconomyLoadoutIntegrityTests`, `LaunchUndockTests`,
    `P996LifepodRespawnLiveTests`, `TestHarnessEconomyGrantLiveTests`): **62/62 ×3**.
  - MonoGame `P1017BuyFlowLiveTests` + `P1017BuyFlowTests`: **18/18 ×3** (`client-3x.log`).
  - ClientCore `P657SpawnReliabilityTests`: **25/25 ×3**; `P704TechLoadoutTests` +
    `P682bLifecycleTests`: **8/8 ×3**; after the stale-ACK fix,
    `P693TeamLimitsLiveTests` + `ClientReadyUpUnfreezesNormalMapLiveTests` +
    adapted `HullSwapClientLiveTests` + `P657SpawnReliabilityTests`: **33/33 ×3**
    (`bot-tests-3x.log`, `fix-tests-3x.log`).
- **Fast suite sweep (final tree, locked, `--tier fast --no-build`):** sweep 1
  `17,971` cases in 653.9 s exposed the bot spawn stale-ACK bug and the P334 hull-swap
  expectation; fixed and re-run. Final sweep 2 (`fast-tier-2.log`): **17,971 cases in
  700.1 s**, Fast infrastructure PASS; remaining failures are ledgered non-task families
  and passed 3× alone: MonoGame `P1091HudOverlapTests` 1920/default Classic+Modern
  (ledgered software-GL hashes, fail 3/3 as recorded), ClientCore
  `P877MineDamageLiveTests.Chased_bot_wake_mine_damages_pursuer` (**pass 3/3**), Core
  `P813cReconnectGraceTests.Wrong_token_refuses_only_the_claimant_and_the_original_resumes`,
  `P467E2eGunDamageDevLiveTests.Completing_dev_143_raises_gun_damage_in_combat`,
  `MinerDecisionCycleLiveTests.Idle_npc_repeats_mine_sell_cycle_indefinitely_after_first_sell`
  (**pass 3/3** each). Sweep 1's other non-task failures (`JetTargetLockTests` allocation,
  `NaniteThreatBonusLiveTests`, `FullSessionIntegrationTests`) also passed 3/3 alone.
  Over-limit Fast cases are the ledgered heavy-fixture families; no threshold/quarantine
  changed. Ledger entry: `docs/TEST_FLAKES.md` P1148 section.
- **P928 Live goldens 3×:** `P928AllocationTests` (both golden cases) **2/2 ×3**
  (`p928-goldens-3x.log`); **no golden changed**.
- **Showcase 5×:** `P700ShowcaseLiveTests.Local_showcase_never_parks_with_target_for_five_seconds`
  passed **5/5** isolated under the shared lock (`showcase-summary.log`, `showcase-1..5.log`):
  7 m 44 s, 7 m 43 s, 5 m 15 s, 4 m 20 s, 2 m 55 s at host load 7.99–23.36.
- **Parity/docs checks:** `python3 scripts/parity-scorecard.py` exit 0
  (`parity-matrix.csv: validated 723 rows`, `sim-rules-matrix.csv: validated 863 rows`);
  `python3 tools/check-glossary-links.py` OK (2006 paths); `grep -c $'\r'` = 0 on both
  edited CSVs (LF preserved). Edited parity rows: 538 (hull crew verified), 539 (arming,
  reused instance), 542 (launch only when everything bought → done), 543 (re-use → done
  with overflow ruling); SIM-0600 evidence/notes updated.
- **Changed files:** `src/Allegiance.Core/Sim/MountedPart.cs`,
  `src/Allegiance.Core/Sim/Ship.cs`, `src/Allegiance.Server/Server.ShipCommands.cs`,
  `tools/allegiance-mcp/SpawnLaunch.cs`, `BotManager.cs`, `BotManager.Lifecycle.cs`,
  `BotManager.Routines.cs`, `tests/Allegiance.Core.Tests/P1148LoadoutBuyParityTests.cs`
  (new), `tests/Allegiance.ClientCore.Tests/P657SpawnReliabilityTests.cs`,
  `tests/Allegiance.ClientCore.Tests/HullSwapClientLiveTests.cs`,
  `docs/parity/parity-matrix.csv`, `docs/parity/sim-rules-matrix.csv`,
  `docs/TEST_FLAKES.md`, `P1148_REPORT.md`.
- **Not run / unfinished:** the Live training gate (`tools/run-training-tests.sh
  --no-build --repeat 3`) was not run (light gate, over two hours in this lane); its
  headless training tests in the Fast sweep passed and free-hardware tracking is off in
  local training. Next-match showcase/finale Live tiers run on Claude's mini runner per
  lane rules.

## Native sources read

- `Igc/shipIGC.h:989-1112` (`PurchaseShipLoadout`: hull gate/successor `:996-1004`, old
  parts set aside `:1008-1017`, `bComplete` `:1025`, bought successor `:1033-1040`,
  re-use `:1044-1094`, launcher top-up `:1057-1090`, overflow bug `:1075`, cleanup
  `:1102-1110`), `Igc/shipIGC.h:1395-1438` (`SetTurretID`), `Igc/shipIGC.cpp:1379-1399`
  (hull-change gunner re-seat), `Igc/shipIGC.cpp:1480-1585` (`DeletePart`/`PartLocation`/
  `GetMountedPart` includes cargo), `Igc/stationIGC.h:383-440` (`CanBuy`/`GetSuccessor`),
  `Igc/hullTypeIGC.h:163-213` (`CanMount`/`GetPartMask`), `Igc/igc.h:3879-3884`
  (`IsLauncherType`), `Igc/weaponIGC.h:149-153`, `Igc/magazineigc.h:100-126`,
  `Igc/dispenserigc.h:101-127`, `Igc/packigc.h:93-123`, `Igc/shieldIGC.h:99-103`,
  `Igc/cloakigc.h:114-117`, `Igc/afterburnerIGC.h:167-170` (`Arm`/`SetAmount`).
- `FedSrv/FedSrv.CPP:6174-6293` (`FM_C_BUY_LOADOUT`: pricing `:6183-6193`, money change
  `:6195-6209`, passenger leave `:6211-6245`, `bLaunch` `:6247`, ACK `:6250-6261`,
  launch `SetStation(NULL)` `:6282-6291`), `:902-909` (free spawn hull rule),
  `:2277-2320` (`LeaveShip` lifepod/docked/side-wide `LEAVE_SHIP`).
- `clintlib/appmsg.cpp:3176-3221` (ACK handling / lock-down release),
  `WinTrek/load.cpp:2193-2210` (`OnPurchaseCompleted` copies the real ship).

## Claude review follow-up — 2026-12-16

The brief contradicted itself on an unsellable part the old ship does not carry
(item 2 said match native; the test list said "not bought → no launch"). Domingo
ruled **match native**: `shipIGC.h:1044-1094` finds no old instance and nothing
clears `bComplete` (only the outer `else` at `:1097` does), so the part is absent,
`fBoughtEverything=true` and a requested launch goes ahead (`FedSrv.CPP:6247`).
`Server.ShipCommands.cs` no longer clears `bComplete` in that branch (the part is
still counted as skipped for the log only), and the test is now
`Unsellable_part_not_carried_is_absent_but_the_buy_is_complete_and_launches_as_native`.
