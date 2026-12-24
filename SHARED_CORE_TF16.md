# SHARED_CORE_TF16 — tests that change game data other tests share

## The code the table rests on

- `StaticCoreCache.Shared` is one cache per process (`src/Allegiance.Core/Model/StaticCoreCache.cs:25`).
- `Load(name, path)` keys entries by name and loads file `path` (`StaticCoreCache.cs:50-69`). A server passes the core
  file path as both name and path, so **two servers on the same core file share one instance**
  (`src/Allegiance.Server/Server.Lifecycle.cs:857`).
- A mission keeps the core alive but does not register a foreign core: `Retain` only increments an entry that is
  already in the cache (`Mission.cs:815`, `StaticCoreCache.cs:93-105`). So a core a test parsed itself
  (`StaticCore.Load`) never enters the shared cache.
- The debug ship spawner hands the closure the mission's own core: `ShipSpawner(mission.Core, mission, shipId)`
  (`src/Allegiance.Server/Server.Lobby.cs:4633-4634`). A test that writes there writes into the shared instance.
- HullTypes / PartTypes / StationTypes are plain `Dictionary` instances behind `IReadOnlyDictionary`
  (`StaticCore.cs:30-47`), and `Constants` is a record whose `float[]` is edited in place (`StaticCore.cs:52-62`).

## 1 + 2. Every test that writes into a core, and where its core comes from

### A. Wrote into the core every server in the process shared — now given a core of its own

| Test | Writes (file:line) | Core came from | Change (file:line) |
| --- | --- | --- | --- |
| `P651EquipmentLiveTests` | `MissileTypes` 60, 104 | `Boot` via spawner core, 63, 107 | `Config` art path 19 |
| `P653DPodPurchaseLiveTests` | `Sell` 55, 56; `PartTypes`/`HullTypes` 58, 60 | `Boot` 29 | art path 29 |
| `P720EquipmentSwapTests` | `HullTypes` 270 | `Boot` 273, spawner core | art path 276 |
| `P996LifepodHangarRestoreLiveTests` | `Sell` 87, 88; `PartTypes`/`HullTypes` 90, 92 | `Boot` 48 | art path 50 |
| `DockLoadoutLiveTests` | `Sell` 282 | `Boot` 145, 194, 263 | `Config` 49 |
| `FullSessionKillIntegrationTests` | `Sell` 318 | `Boot` 204 | `Config` 58 |
| `BuyLoadoutPricingLiveTests` | `Sell` 249, 250, 296, 458 | `Boot` 166 | art field 43 |
| `HullSwapLiveTests` | `Sell` 113, 213-215 | `Boot` 99, 173 | art field 34 |
| `LiveTeleportDockTests` | `Sell` 288 | `Boot` 210, 270, 344, 376, 437, 471 | art field 34 |
| `LoadoutRoundTripTests` | `Sell` 121 | `Boot` 84 | `Config` 50 |
| `P470RemovePlayerFlyableBuilderTests` | `Sell` 162 | `Boot` 96 | art field 36 |
| `P996LifepodRespawnLiveTests` | `Sell` 274 | `Boot` 175 | art field 46 |
| `P998DeadShipPartsLiveTests` | `Sell` 219, 239, 253 | `Boot` 263, 447, 512 | art field 44 |
| `TeammateLoadoutBroadcastTests` | `Sell` 141 | `Boot` 88 | `Config` 48 |
| `ShopLauncherMountNumberingLiveTests` | `Sell` 236 | `Boot` 192 | `Config` 56 |

The `Sell` rows write through `EconomyLoadoutTestSetup.Sell`, which puts a sellable hull or part straight into
`mission.Core.HullTypes` / `PartTypes` (`tests/_shared/EconomyLoadoutTestSetup.cs:25,32`). Every row above booted its
server with the plain artwork path, so `mission.Core` was the cached instance: in one process all fifteen classes, and
any later test that booted the same core file, saw each other's types. That is the fiftieth sweep's fault
(`docs/TEST_FLAKES.md`, fiftieth sweep): the pins compare bytes, and since SH1 the starting scout depends on what is
for sale.

`P1189ModeOffPinTests:48`, `P1168bReturnPinTests:37` and `MA042RecordedTrafficTests:48` already read a core of their
own (SH1's fix); they now call the moved helper.

### B. Wrote into a core it parsed or built itself — harmless, unchanged

| Test | Writes | Its own core |
| --- | --- | --- |
| `ChaffTests` | `HullTypes` 427 | `StaticCore.Load` 50 (the running server reads the shared core; the test's ships use the copy it edited) |
| `MineCombatTests` | `FloatConstants` 438 | `StaticCore.Load` 62 |
| `P1017LoadoutBuyServerTests` | `HullTypes` 62-69, `PartTypes` 96 | `StaticCore.Load` 46, mission built on it |
| `P1030CombatGatesTests` | `PartTypes` 137 | `StaticCore.Load` 54 |
| `P1108EnvironmentalDamageTypeTests` | `FloatConstants` 125 | own mission from `P629SectorPenaltyTests.Domain` 123; its booted case detaches with `SetFloatConstant` 168 |
| `P1137RipcordAnchorTests` | `StationTypes` 70 | 46 |
| `P1141DroneOrderSimTests` | `StationTypes` 60 | 39 |
| `P1148LoadoutBuyParityTests` | `HullTypes` 70, 168; `PartTypes` 99, 183 | 56 |
| `P629SectorPenaltyTests` | `FloatConstants` 100, 138 | 12 |
| `P649CombatBlastParityTests` | `FloatConstants` 158, 466 | synthetic `IgcFile` 48 |
| `P650SimRulesTests` | `FloatConstants` 49, 69, 81, 111, 147 | 11 |
| `P651EquipmentRulesTests` | `FloatConstants` 13, 196, 263; `MissileTypes` 56 | 12 |
| `P653EconomyLoadoutIntegrityTests` | 54, 83, 89, 194, 242, 243, 250, 278, 316, 384 | 38 |
| `P655GameStateIntegrityTests` | `MissileTypes` 307, 494 | 32 |
| `P676SimRulesTests` | 46, 116, 134, 229, 282, 288, 290 | 15 |
| `P690EquipmentReadinessTests` | `FloatConstants` 14 | 13 |
| `P692EquipmentLifecycleTests` | 15, 40, 46, 52, 167, 194, 268, 289 | 14 |
| `P708ShipUpdateTests` | 46, 211, 276 | 15 |
| `P739TimerLiveTests` | `FloatConstants` 89 | booted, but `CoreConstantOverride` (61) swaps in a clone with its own float array |
| `P767WingmanAmmoTests` | `StationTypes` 38 | 35 |
| `P816SimLeftoversTests` | `FloatConstants` 78 | 36 |
| `P856FriendlyFireAlliedVizTests` | `ProjectileTypes` 306 | 335 |
| `P864cMissionGenerationTests` | `StationTypes` 76, 98, 150 | synthetic `IgcFile` 38 |
| `P872NativeBehaviourTests` | `ProjectileTypes` 68 | 37 (its booted cases 420, 450 write nothing) |
| `P928TraversalTests` | `ProjectileTypes` 86, 126 | synthetic 12 |
| `P748InterfaceTests` | `Developments` 276-277 | 269 |
| `P932TrainingLoadoutTests` | 41, 53, 67 | `PrivateCore` 23-32 swaps in a clone that owns copies of the three tables |
| `P935TechOverrideTests` | `Civilizations` 158-159, `StationTypes` 160-162, `HullTypes` 163-164, `Developments` 165-168 | synthetic 155 (its booted cases 62, 99, 126 write nothing) |
| `_shared/P1126RadarFixture` | 108, 113 | `GetUninitializedObject` 111 — a core object never in the cache |
| `_shared/P1130CommandsFixture` | 95 | `GetUninitializedObject` 93 |

Not writer tests, listed so nobody looks again: `LiveLifepodOxygenTests:209` and `LiveP378DebugModeTests:148` only
mention `FloatConstants[31]` in text.

## 3. What changed

- `tests/_shared/OwnCoreArtRoot.cs` — the moved helper, one method: the artwork folder plus `/.` repeated so the path
  is new to the cache while the files are the same. It replaced `PinnedTraffic.OwnCoreArtPath()`
  (`tests/Allegiance.Core.Tests/PinnedTraffic.cs`, now only the arrival test), because three projects need it.
  Linked into `Allegiance.Core.Tests`, `Allegiance.ClientCore.Tests`, `Allegiance.ClientCore.MonoGame.Tests` (csproj).
- The fifteen classes in table A now hand their server that path (one line each, in the class's shared `Config` or
  `ArtPath` field), so the server loads a private copy of PCore001 and the shared entry stays clean.
  No test's checks changed; no `src/` change.
- `tests/_shared/EconomyLoadoutTestSetup.cs`: the doc now says callers must boot with that path.
- `GLOSSARY.md` §9: one entry for the rule and the helper.

## 4. The guard

`tests/Allegiance.Core.Tests/SharedCoreWriteGuardTests.cs`:
`The_shared_stock_core_holds_only_the_types_the_file_has` takes the stock path through `StaticCoreCache.Shared`
(the instance an earlier test would have polluted), parses the same file afresh and compares every table and the
constants with `Assert.Equivalent(strict: true)`; it fails on any leftover type. `A_type_put_into_a_core_is_visible_to_the_guard`
puts a hull into a private core and shows the comparison catches it, so the guard is not vacuous.
Limit: it sees pollution only when the offending test ran before it in the same process, and only for the stock path;
it is cheap (213 ms) but it is a tripwire, not a fence.

## 5. Verification

- Builds, `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`: `Allegiance.Core.Tests`,
  `Allegiance.ClientCore.Tests`, `Allegiance.ClientCore.MonoGame.Tests` — 0 warnings, 0 errors each.
- Every class in table A plus the three pin classes and the guard, 3 runs each (each project's set run as one filtered
  `dotnet test` per pass, so each class ran three times but in a shared process, not alone):
  Core set 34 passed / 0 failed / 0 skipped per pass; ClientCore set 7 passed; MonoGame set 59 passed;
  guard alone 2 passed (3 runs). After the last doc edit one more pass of all three sets: 35 + 7 + 59, 0 failed.
- Artwork was present (`/srv/corpus/Artwork`), `ALLEGIANCE_PLAYER_SETTINGS` pointed at a temporary `player.json`.
  Logs are in the TF16 evidence directory outside the repo.

## 6. Not checked

- No fast tier, no tools build, no AOT publish, no bot matches (the brief replaces the gate; Claude runs the full gate).
- The other test projects (`Allegiance.Lobby.Tests`, `Allegiance.Update.Tests`, browser and Rust projects) were searched
  for the same casts and have none; they were not built or run.
- I did not re-create the original failure (that would need an unfixed class); the fix is shown by the code path
  (cache keyed by path) and the three passing runs, not by a before/after pin comparison.
- Two latent hazards, unchanged: `P932TrainingLoadoutTests.PrivateCore` and `CoreConstantOverride` clone the core but
  keep the old type dictionaries, so a later write through such a mission would still reach the shared instance.
