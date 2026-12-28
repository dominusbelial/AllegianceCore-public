# MA004 — stale notes corrected in code comments and documents

**Status:** done. Comments and documents only; no behaviour, wire or asset change. Six stale notes corrected —
the five named in the brief plus the class-remark twin of the Station repair claim — and one status block added;
every fix cites the code or native `file:line` that decides the new wording.
Base commit: `fac4366e4` (`hermes/MA004`). Changes are left in the working tree, uncommitted.

## What was corrected

### 1. `src/Allegiance.Core/Sim/Ship.cs` — repair is not dead code

| | |
|---|---|
| Old lines | `src/Allegiance.Core/Sim/Ship.cs:5720-5723` |
| Old claim | "Repair path retained structurally. A negative amount (repair) restores hull fraction capped at 1.0, per shipIGC.cpp:1244-1267 **minus the repair-stat awarding; no repair source exists yet, so it is dead code in practice.**" |
| New lines | `src/Allegiance.Core/Sim/Ship.cs:5720-5734` |
| New wording | "Repair path is live." The branch restores the hull fraction and awards the launcher's nanite repair credit (P299); a nanite gun is a weapon whose projectile `Power` is negative, so the combat pass's direct hit, the blast queue and the same-side friendly gate all feed this branch. |

Evidence that repair really reaches this branch:

- `src/Allegiance.Core/Model/Sector.cs:2511-2517` — combat pass direct hit on a ship: `ship.ReceiveDamage(ord.DamageType, ord.Power * gaMul, …)`.
- `src/Allegiance.Core/Model/Sector.cs:4326` — blast queue: `ship.ReceiveDamage(type, amount, …)`.
- `src/Allegiance.Core/Model/Sector.cs:2469-2482` — the friendly-fire gate passes a NEGATIVE-power round through to a same-side hull (P277 nanite gun).
- `src/Allegiance.Core/Sim/Ship.cs:9601` — production code reads the same sign: the wingman retreat exemption for a weapon with `ProjectileType.Power < 0`.
- `src/Allegiance.Core/Sim/Ship.cs:5792-5834` — the repair branch itself, including the P299 credit (`AddRepair`, 5827-5833).
- `src/Allegiance.Core/Sim/BlastDamage.cs:24-27` — suppression only applies to `amount >= 0`.
- Native: `Igc/shipIGC.cpp:1244-1266` (`if (amount < 0.0f)` … `pIship->AddRepair(repairFraction)`), gate sign at `Igc/shipIGC.cpp:1222-1228`.
- Tests with real shots: `tests/Allegiance.ClientCore.Tests/P911TrainingArenaTests.cs:218` (mounts nanite part 190 through the production recipe and repairs a ship with real projectiles), `tests/Allegiance.ClientCore.Tests/SC2NaniteSupportLiveTests.cs:120` (legal nanite loadout repairs a ship, then its own station). Direct unit calls: `tests/Allegiance.Core.Tests/NaniteThreatBonusTests.cs:160`, `tests/Allegiance.Core.Tests/SC1SkillTelemetryTests.cs:78-79`.

### 2. `src/Allegiance.Core/Sim/Station.cs` — the same claim in the repair branch

| | |
|---|---|
| Old lines | `src/Allegiance.Core/Sim/Station.cs:523-525` |
| Old claim | "…heals hull fraction, clipped at 1.0… **No repair source exists yet — dead code in practice**, retained for faithfulness (Ship.cs:906-914 precedent)." |
| New lines | `src/Allegiance.Core/Sim/Station.cs:526-534` |
| New wording | The repair path is live: a nanite round's negative `Power` reaches it from the combat pass and the blast queue, the friendly gate does not stop it, and the launcher earns `NaniteStation`. |

Evidence:

- `src/Allegiance.Core/Model/Sector.cs:2667-2673` — station hit in the combat pass (`ord.Power * gaMul`).
- `src/Allegiance.Core/Model/Sector.cs:4346` — station hit from the blast queue.
- `src/Allegiance.Core/Sim/BlastDamage.cs:24-27` — a negative amount is never suppressed.
- `src/Allegiance.Core/Sim/Station.cs:601-602` — the `NaniteStation` skill recorded for a repairing launcher.
- Native: `Igc/stationIGC.cpp:147-156` (`if (amount < 0.0f)` … hull fraction clipped at 1.0).
- Tests: `tests/Allegiance.ClientCore.Tests/SC2NaniteSupportLiveTests.cs:194` (real projectiles raise a damaged station's hull and the `NaniteStation` counter), `tests/Allegiance.Core.Tests/SC1SkillTelemetryTests.cs:91-92` (direct negative-amount calls).

The removed `Ship.cs:906-914` citation was itself wrong: those lines document `LastLaunchTime`, not a repair branch.

### 3. `src/Allegiance.Core/Sim/Station.cs` — class-remark twin of the same claim

| | |
|---|---|
| Old lines | `src/Allegiance.Core/Sim/Station.cs:51-55` |
| Old claim | "Repair path retained structurally… **no repair source exists yet, so it is dead code in practice** (same precedent as `Ship.ReceiveDamage`'s repair branch, Ship.cs:906-914)." |
| New lines | `src/Allegiance.Core/Sim/Station.cs:51-58` |
| Why also fixed | Same sentence, same claim, same file: correcting only the method comment would have left the class remarks contradicting the code beside them. |

Evidence: same as item 2.

### 4. `src/Allegiance.ClientCore.Game/Vr/IVrFrameSink.cs` — Android head does carry the VR dependency

| | |
|---|---|
| Old lines | `src/Allegiance.ClientCore.Game/Vr/IVrFrameSink.cs:3-6` |
| Old claim | "the OpenXR code lives in **the desktop head's** Allegiance.ClientCore.Vr project, so the shared library and the browser **and Android heads carry no VR dependency**." |
| New lines | `src/Allegiance.ClientCore.Game/Vr/IVrFrameSink.cs:3-14` |
| New wording | `Allegiance.ClientCore.Vr` is referenced by both heads — the DesktopGL head and the Android/Quest head (P1117) — and only the browser head carries no OpenXR dependency. |

Evidence:

- `src/Allegiance.ClientCore.MonoGame/Allegiance.ClientCore.MonoGame.csproj:34` — DesktopGL head → `Allegiance.ClientCore.Vr`.
- `src/Allegiance.ClientCore.Android/Allegiance.ClientCore.Android.csproj:111` — Android head → `Allegiance.ClientCore.Vr` (the P1117 comment just above it, lines 108-109).
- `src/Allegiance.ClientCore.Android/VrActivity.cs:1-30` — the immersive Horizon OS activity that runs `OpenXrPresenter` on the Quest.
- `src/Allegiance.ClientCore.Browser/Allegiance.ClientCore.Browser.csproj` and `src/Allegiance.ClientCore.Game.Browser/Allegiance.ClientCore.Game.Browser.csproj` — no `Allegiance.ClientCore.Vr` reference; the browser compiles this seam with the shared library only.
- `src/Allegiance.ClientCore.Vr/Allegiance.ClientCore.Vr.csproj:3-11` — its own header already records the Android reference; the seam comment was the stale side.

### 5. `knowledge/vr-hud-design.md` — the controller note

| | |
|---|---|
| Old lines | `knowledge/vr-hud-design.md:32-35` |
| Old claim | "**No motion controllers.** … There is no wrist or hand UI and **no pointing at panels**; every HUD element is read, not touched… **HOTAS support itself is deferred** (node `ragesaq-006`)." |
| New lines | `knowledge/vr-hud-design.md:32-42` |
| New wording | Controllers fly the ship and point at the screens that have a pointer surface; the HUD itself is still read and switched with keys or stick buttons; HOTAS per-device bindings have landed. |

Evidence:

- `src/Allegiance.ClientCore.Game/Vr/VrControllerState.cs:19-37` — the controller frame (sticks, grips, triggers, face buttons, aim pose).
- `src/Allegiance.ClientCore.Game/Vr/VrFlightMapping.cs:24-42` and `src/Allegiance.ClientCore.Game/Game1.VrInput.cs:124-207` (`ApplyVrFlight`) — sticks/grips fly the ship; trigger fires; target/menu buttons act.
- `src/Allegiance.ClientCore.Game/Game1.VrInput.cs:79-106` (`VrPointerActive`, `ReadVrPointerMouse`) — the aim pose is a pointer on the docked hangar/loadout, the starmap and the intro/connect screens; `src/Allegiance.ClientCore.Game/Vr/VrScreenPointer.cs:22-85` hit-tests the screen quad.
- `src/Allegiance.ClientCore.Game/Vr/VrActionCatalog.cs:14-53` — the action set and its profiles.
- `src/Allegiance.ClientCore.Game/Flight/JoystickBindings.cs:134-166` (per-device profile) and `:210` (the
  `JoystickBindingResolver`) with `src/Allegiance.ClientCore.Game/Game1.cs:1180-1186` — a split HOTAS is two devices
  matched by name, i.e. HOTAS support is no longer deferred.

### 6. `docs/LOBBY_FILTER_FIND_P274.md` — the scope note

| | |
|---|---|
| Old lines | `docs/LOBBY_FILTER_FIND_P274.md:17-27` |
| Old claim | "`ServerListing` … **does NOT carry native's game-mode-type metadata** (conquest/deathmatch/prosperity/countdown/artifact/flags/territorial) **nor lives / scores-count / developments / zone** — those `FilterDialogPopup` combos are explicitly out of scope." |
| New lines | `docs/LOBBY_FILTER_FIND_P274.md:18-33` |
| New wording | The P274 scope was that minimum; the listing now carries the native `MissionInfo` settings and the filter dialog's eleven combos are implemented, with the name substring still the predicate that rule uses. |

Evidence:

- `src/Allegiance.ClientCore.Game/ServerListing.cs:17-77` — the record: the P274 fields plus `Game`, `Verified`, `IdentityServerId`, `MinClientVersion`, `Missions`, `CurrentGames`/`MaxGames`, `Location`, `PercentLoad`, `StartTimeUtc`, `PasswordRequired`, `WebSocketUrl`.
- `src/Allegiance.ClientCore.Game/ServerListing.cs:212-220` — `Matches`, the name-substring predicate (native `WinTrek/gamescreen.cpp:997-999`).
- `src/Allegiance.ClientCore.Game/LobbyGameMetadata.cs:24-60` — `GameParams`: developments, lives, scores count, object-model ("zone"), the seven win conditions, rank window, running state (P806/P866).
- `src/Allegiance.ClientCore.Game/LobbyGameSort.cs:284-304` — `LobbyGameFilters.Apply` evaluates all eleven flags, native `WinTrek/gamescreen.cpp:933-999`; `LobbyGameSort.cs:308-314` — an unknown published flag fails a set filter rather than passing it.

### 7. `docs/plans/RUST_SERVER_PLAN.md` — status block

| | |
|---|---|
| Old | no status line anywhere in the file (`grep -n '\*\*Status'` → nothing) |
| New lines | `docs/plans/RUST_SERVER_PLAN.md:3-7` |
| New wording | **Status: STOPPED — frozen on 2026-12-13 by the owner.** No further Rust dispatch runs, the Rust tree and RS2 artifacts stay as they were, the C# server stays the only authoritative dedicated server, and the document is history, not an active plan. |

Evidence: the owner's stop decision of 2026-12-13 as recorded in this task's brief (`MA004_BRIEF.md:9`), which
supersedes the plan's own "Decision, 4 December 2026" line (`docs/plans/RUST_SERVER_PLAN.md:9`). The rest of the
file is untouched: `git diff` on it is a single insertion at line 3 and no other hunk.

## Other stale notes found, NOT fixed (out of scope per the brief)

1. `src/Allegiance.Core/Sim/Station.cs:47-50` — "**No experience multiplier.** … this port's ships have no
   accumulated experience (Ship.cs:880-881), so the multiplier is 1.0". Contradicted by P278: `Ship.cs:107-177`
   accumulates `_experience`/`ExperienceMultiplier`, and `Station.cs:515-520` applies the launcher's multiplier. The
   `Ship.cs:880-881` citation is also stale (those lines are the P591c warp-guard docs).
2. `knowledge/vr-hud-design.md:200` — decision-table row "Input | joystick and keyboard, or HOTAS and keyboard; **no
   motion controllers**, no wrist UI | … ragesaq, 2026-11 | 2026-11-25". The same stale claim as item 5, kept
   because the brief named the controller note (the constraint bullet above it), not the decision record.
3. `knowledge/joystick-input.md:15-16` — "**A split HOTAS does not work**: the client reads one joystick…".
   Contradicted by `src/Allegiance.ClientCore.Game/Flight/JoystickBindings.cs` (per-device profiles, split HOTAS
   path) and `src/Allegiance.ClientCore.Game/Game1.cs:1180-1186`; its status line (`:5`) still says "in progress".
4. `docs/LOBBY_FILTER_FIND_P274.md:36,57` — the "What was built" paths `src/Allegiance.ClientCore.MonoGame/ServerListing.cs`
   and `src/Allegiance.ClientCore.MonoGame/Rendering/KeyBindingTable.cs` no longer exist; both files now live under
   `src/Allegiance.ClientCore.Game/` (project split). The scope note above the list was corrected; these path lines
   were left alone.

## Verification

- `~/.dotnet/dotnet build -c Release AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`
  → **Build succeeded, 0 Warning(s), 0 Error(s)**. Log: `~/allegiance-evidence/MA004/build-solution.log`.
- `tools/build-tools.sh` → **all 221 tool projects built**, no `error CS`/`warning CS` line.
  Log: `~/allegiance-evidence/MA004/build-tools.log`.
- AOT publish (lane rule: `src/Allegiance.Core` changed):
  `dotnet publish src/Allegiance.Server/Allegiance.Server.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=true`
  → native `Allegiance.Server` produced, **0 IL2026/IL3050** hits, no warnings. Log:
  `~/allegiance-evidence/MA004/aot-publish.log`.
- Fast tier: one run, `python3 tools/test-tiers/runner.py --tier fast` — see the result block below.
- `git diff` contains **only** comment lines in `.cs` files and `.md` files:
  `docs/LOBBY_FILTER_FIND_P274.md`, `docs/plans/RUST_SERVER_PLAN.md`, `knowledge/vr-hud-design.md`,
  `src/Allegiance.ClientCore.Game/Vr/IVrFrameSink.cs`, `src/Allegiance.Core/Sim/Ship.cs`,
  `src/Allegiance.Core/Sim/Station.cs` (6 files, +73/−26). Every added or removed line inside `src/` starts with
  `//` or `///` (checked by filtering the diff).
- Public-repo hygiene on the added lines: 0 home paths, 0 owner LAN addresses, 0 personal emails, 0 secret
  patterns (`git diff | grep '^+'` against the `publish-guard.sh` patterns).
- HUD styles, game rules, wire and assets untouched: comments/docs only, so Classic/Modern rendering is byte-identical
  by construction and no test needed a style capture.

## Fast tier result (one run)

`python3 tools/test-tiers/runner.py --tier fast` (Debug build step, then 7 projects): **18,119 tests,
673 s, runner verdict FAIL** — 5 test failures and 5 timing-guard overruns, all explained below.
Logs: `~/allegiance-evidence/MA004/fast-tier.log`, `fast-tier-summary.json`, `fast-tier-summary.txt`,
plus the two failing projects' full logs (`fast-monogame-tests.log`, `fast-core-tests.log`).

| project | result |
|---|---|
| Allegiance.ClientCore.Browser.Tests | 69 passed |
| Allegiance.ClientCore.Game.Browser.Tests | 581 passed |
| Allegiance.Lobby.Tests | 332 passed |
| Allegiance.Update.Tests | 55 passed |
| Allegiance.ClientCore.MonoGame.Tests | 7,258 passed, 4 skipped, **2 failed** |
| Allegiance.ClientCore.Tests | 2,707 passed |
| Allegiance.Core.Tests | 7,105 passed, 3 skipped, **3 failed** |

The runner's quarantine pass (re-running previously quarantined tests) also ran and passed: 2 in
`Allegiance.ClientCore.Tests`, 17 in `Allegiance.Core.Tests`.

### Failures, and whether they are in `docs/TEST_FLAKES.md`

1. `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` — 1920/default **Classic and
   Modern** (`Allegiance.ClientCore.MonoGame.Tests`). Classic observed `C100F69A43C7A4E8…` instead of
   `DEAF3D5912741439…`; Modern observed `1093B39B5B9BA161…` instead of `28FB84F3BD41A188…`. That is
   **exactly** the ledgered host software-GL rasterisation signature — **in the ledger**
   (`docs/TEST_FLAKES.md:18`, `:51`, `:93`, `:124`, `:161`, `:223`, `:341`, `:412`). No renderer or HUD source
   was touched by MA004 (comment lines only), so the goldens cannot be a MA004 effect.
2. `SideEliminationLiveTests.Side_with_two_restart_stations_survives_losing_one` (18 s, "first station must be
   destroyed") and `SideEliminationLiveTests.Destroying_last_restart_station_eliminates_side_and_declares_winner`
   (18 s, "lethal cross-side hit must destroy the station") — the ledgered live-wire elimination timing family,
   **in the ledger** (`docs/TEST_FLAKES.md:1654`, `:2841`, `:9102`, `:11416`, `:11876`, `:12019`).
   Isolation: the class ran 3× alone — run 1 and run 2 failed one member each at the 20 s lethal-hit timeout,
   run 3 passed all 5 in 1 s; each failing method ran alone 3× and passed **3/3** (0.624-0.685 s per run).
   1-minute load average on the shared host during those isolation runs: 6.0-8.9 (other lanes).
3. `P1029RepositionSyncTests.Relaunched_player_cookie_rotates_and_the_next_ship_update_is_accepted` (62 ms,
   "accepted pose not applied: … vs …"). **Not yet in the ledger.** Ran 3× alone → **3/3 pass**
   (794 / 696 / 531 ms). It is a live server test whose assertion allows a 12 m position band; under load the
   ship had drifted ~120 m from the sampled pose. Load flake, not a MA004 effect (no code changed); a ledger
   entry for this signature is worth adding.
4. Timing guard: 5 Fast executions went over the calibrated 10 s limit — all of them **passed** and all are
   ledgered timing families: `SC2NaniteSupportTests.Support_selection_obeys_research_dock_budget_and_mounts`
   (civ 25, 17.6 s; ledger `:291`, `:370`, `:488`), `P999CivStrategyTests.Every_profile_…` (civ 5, 17.7 s;
   `:294`, `:375`, `:437`), `P1000CivProfileTests.Every_loaded_civ_…` (civ 3, 15.0 s; `:293`, `:374`) and the
   two `SideEliminationLiveTests` above. The runner counts overruns as an error, which is why its verdict is
   FAIL; they ran while another lane held the fast-tier lock and while the Release build finished.

No test was added or changed by MA004, so the "new/affected test 3× alone" rule had nothing new to run; the
3×-alone rule was applied to the failing tests above instead.

## Evidence

Raw logs (outside the repo, per the lane rules): `~/allegiance-evidence/MA004/` —
`build-solution.log`, `build-tools.log`, `aot-publish.log`, `fast-tier.log`, `fast-tier-summary.{json,txt}`,
`fast-monogame-tests.log`, `fast-core-tests.log`, `p1029-run{1,2,3}.log`, `sidelim-run{1,2,3}.log`,
`single-<method>-{1,2,3}.log`.
