# P1108 crowding and out-of-bounds collision damage type

Both environmental damage sites now carry the shared native collision type, **0xe0**, while retaining damage amounts, scoring and cause labels. All task-specific proofs pass. The complete Fast sweep remains red on existing renderer/timing signatures qualified below. Changes stay in the working tree; no commits or pushes.

## Brief items

Times are elapsed wall time, with overlapping verification noted where applicable.

| Item | Status | Evidence | Elapsed |
|---|---|---|---|
| 1. Trace damage-type consumers | done | Source trace below completed before production edits; native source read locally. | 3 min |
| 2. Fix both sites with a shared collision constant | done | All 11 new cases passed, including full server log/credit/loss assertions; both producer reverts and the lethal-byte revert failed as expected. | 1 min implementation; 4 min through initial proofs |
| 3. Update parity tracking and preserve P1106 review record | done | SIM-0094/SIM-0095 updated; P1106 review retains the historical deviation and adds a fixed-in-P1108 link. Parity scorecard and glossary link checker passed. | 2 min |
| 4. Fast regression tests and deliberate reverts | done | Combined final affected proof: 53 methods × 3 fresh hosts, 234/234 cases, zero skips. Five deliberate breaks rejected. All diagnostic failures retried 3×; only the known HUD goldens persist. | 5 min initial tests/mutations; 6.7 min initial repetitions; 13 min fixture repair/checks; 5.6 min diagnostic qualification |
| 5. Report and gate qualification | done | Consumer trace, visible effects, five deliberate breaks, complete Fast results and three-run exception qualification recorded; glossary/parity/hygiene checks pass. | 67 min from initial report, overlapping builds/tests |
| Light gate: completely green Fast sweep | not done | 16,342 passed / 3 failed / 7 skipped; two known HUD goldens persist. Scene allocation and two timing signatures pass three isolated runs each. No assertions, tiers or time limits relaxed. | 11.3 min sweep; 2.5 min exception qualification |

## Consumer trace

The two pre-change producers were `Ship.ApplyOutOfBoundsDamage` (`src/Allegiance.Core/Sim/Ship.cs:9617,9620`) and the crowding block (`Ship.cs:9797-9798`). Native producers are `Igc/shipIGC.cpp:398,423`; `Igc/igc.h:558-564` defines the three flags and collision value. The following trace was completed before editing either producer. Port line references below identify the final tree. In the local native checkout, the crowding call is line 423 (the cost assignment is 422) and the collision constant is `igc.h:564`; the brief cites 422 and 563 respectively. The cited ranges include the actual declarations/calls.

| Consumer / port location | Native reference | Crowding / out-of-bounds reach today; effect of 0xe0 |
|---|---|---|
| Hull and shield matrix lookup: `src/Allegiance.Core/Sim/Ship.cs:5742-5751,5823-5871` | `Igc/missionigc.h:148-155`; `Igc/shipIGC.cpp:1233,1280-1300`; `Igc/shieldIGC.cpp:145-187` | Crowding reaches both; bounds bypasses both. Masking selects row 0 for 0 and 0xe0, preserving absorption, leakage and hull loss. |
| Fallback collision classification: `Ship.cs:5523`; killing-blow record: `Ship.cs:5632-5636`; `src/Allegiance.Core/Sim/HitSource.cs:6-15` | Native has no HitKind telemetry; native credit selection is `Igc/shipIGC.cpp:1319-1331` | Crowding's explicit PendingHit wins over the masked-zero fallback; bounds sets OutOfBounds directly. Kind/name/time/credit stay unchanged; the lethal record's damage-type byte becomes 224. |
| Incoming and skill/strategy telemetry: `Ship.cs:5496-5509,5524-5525`; `src/Allegiance.Core/Model/SkillTelemetry.cs:92-113`; `src/Allegiance.Server/Server.CivStrategy.cs:112-118` | Port-only counters; native damage tracking: `Igc/shipIGC.cpp:1270-1278` | Incoming observer sees Crowding and the same raw amount. Bounds never calls ReceiveDamage. Skill and strategy damage require a Ship attacker, so neither environmental hit reaches them. They retain full type bytes for actual weapon hits; no flag tests. |
| Ship alert NoWarn gate: `src/Allegiance.Server/Server.Combat.cs:1304-1309`, via `src/Allegiance.Server/ServerHost.cs:1065-1068` | `FedSrv/FedSrv.CPP:12089-12095` | Both nonlethal callbacks reach the host. Bounds' surviving-hit amount is below 1; crowding's null launcher exits before the flag gate. No alert or throttle change, even before the fix. |
| Station alert NoWarn gate: `Server.Combat.cs:1181-1186`; station matrix `src/Allegiance.Core/Sim/Station.cs:741-750` | `FedSrv/FedSrv.CPP:12183-12188`; `Igc/stationIGC.cpp:138,159,195` | Neither producer targets a station. No change. Station damage smoke is also inferred from fractions rather than per-hit AddDamage. |
| Projectile hit NoDebris gate: `src/Allegiance.Core/Model/Sector.cs:2784-2816`; `src/Allegiance.Core/Wire/ProjectileHullHit.cs:17-58` | `Igc/projectileIGC.cpp:220-226` | Neither producer is an ordnance collision. No ProjectileHitEvent, hull spark or shield-hit message from either path, before or after. |
| Hull AddDamage / continuous smoke: `src/Allegiance.ClientCore.Game/Flight/DamageDebrisTracker.cs:33-49,78-84`; desktop `Game1.Rendering.cs:115`; browser `src/Allegiance.ClientCore.Game.Browser/BrowserCombatEffects.cs:95` | `Igc/shipIGC.cpp:1310-1311`; `effect/thinggeo.cpp:699-755,1358-1395` | No per-hit AddDamage consumer exists in Core. Both hits can change streamed hull fractions; the renderer infers vents from those fractions. Its documented omission of NoDebris remains. Smoke does not change. |
| Shield flare: `src/Allegiance.Core/Sim/Ship.cs:5823-5871`; `src/Allegiance.ClientCore.Game/Rendering/ShieldFlareParticles.cs:29-66`; `Game1.Rendering.cs:1419`; browser `BrowserCombatEffects.cs:118` | `Igc/shieldIGC.cpp:170-171`; `effect/thinggeo.cpp:1243-1301` | No NoFlare bit reader exists in port code. Flare admission consumes ProjectileHullHit.AbsorbedByShield, never an environmental damage event. Crowding's shield math emits no flare; bounds bypasses shields. No flare before or after. |
| Other matrix-mask consumers: `src/Allegiance.Core/Sim/Asteroid.cs:360`, `Missile.cs:133`, `Probe.cs:685`; `src/Allegiance.Core/Strategy/CivProfile.cs:149`, `CivPortfolio.cs:266`; `src/Allegiance.ClientCore.Game/Game1.TrainingProof.Advanced.cs:397` | Shared native lookup `Igc/missionigc.h:148-155` | Neither ship penalty reaches those recipients or loadout/proof calculations. Row masking is unchanged. |
| Kill log, loss tallies and scoring: `Server.Combat.cs:1886-1888,1981-1999`; `src/Allegiance.Core/Model/Mission.ShipLosses.cs:9-28` | Port-only cause labels; native scoring/kill wire `FedSrv/FedSrv.CPP:11790-11915`, `Inc/Messages.h:696-703` | Both kills reach these. Cause labels and loss keys depend on Kind, not full type. `[kill]` remains `via crowding` / `via outofbounds`; numeric `dmgtype` changes from 0 to 224. Native credit does not depend on these flags. |
| Wire / ClientCore: `src/Allegiance.Core/Wire/KillShip.cs:27-32,51-62`; `ProjectileHullHit.cs:40-58`; `VictimDamaged.cs:16-28`; `src/Allegiance.ClientCore/State/ClientWorld.cs:4038-4066` | `Inc/Messages.h:696-703`; projectile same-process cue `Igc/projectileIGC.cpp:224-226` | No damage-type byte is sent in these messages. Kill credit/death bits, hull/shield fractions and boundary/crowding warnings remain. VictimDamaged needs an attacker and is emitted by ordnance/blast paths, not these penalties. No wire damage-type flag reader or type-zero comparison exists. `src/Allegiance.Core/Wire/ShipWarningUpdate.cs:13-22` still sends only the warning mask. Physical-contact sound/jiggle messages (`src/Allegiance.Server/Server.Combat.cs:233-246`) require Sector collision events (`src/Allegiance.Core/Model/Sector.cs:3041,3310,3552`); neither penalty emits one. |

Search scope: all `src/` damage-type fields and local `type`/`dmg`/`damage` bit operations and zero comparisons, including shared desktop/browser presentation and wire encoders/decoders. `BlastDamage.NoWarn` / `NoDebris` in Sector's blast producer OR flags into a type; they do not consume penalty hits. The training host's existing type-zero collision constant is a separate producer outside this task.

## Change and player-visible effects

Moved the existing collision value from Sector into the existing shared `BlastDamage` helper, expressed as `NoDebris | NoFlare | NoWarn`. All six physical-collision recipients reuse it. Crowding now passes it to ReceiveDamage and bounds to DamageShipEvent; both penalty cause records retain the full byte. The hot path adds only compile-time byte constants and no allocations. Formulae, hull/shield paths, damage-track credit, scoring and wire layouts are unchanged. No bot code was touched.

No new player-visible difference is expected in the existing renderer: environmental hits already emit no projectile spark or shield-flare cue and generate no attacker alert. Boundary/crowding warning cues, damage smoke inferred from hull fraction, shield/hull status, ejection and death effects remain. Native's per-hit NoDebris smoke suppression remains the port's explicitly documented pre-existing divergence. Operator `[kill]` lines retain `crowding` / `outofbounds`, with numeric `dmgtype 224` instead of 0.

## Tests, deliberate breaks and gate results

`tests/Allegiance.Core.Tests/P1108EnvironmentalDamageTypeTests.cs` is Fast by default and uses the local artwork corpus. Initial restored run: **11/11 passed, zero skips**. Each new method subsequently passed three fresh isolated hosts: **33/33 case executions, zero skips**. It checks literal type 0xe0 and each flag, row 0, unmodified warnings, no projectile/VictimDamaged event, and:

- `Crowding_delivers_collision_flags_with_identical_row_zero_damage_and_split`: four cases (no shield, full shield, partial shield with leakage, down shield), effective hull 2,000 / shield 1,500, distinct armor/shield matrix multipliers. Each compares the actual penalty with the old type-zero control and explicit expected fractions.
- `Bounds_delivers_collision_flags_with_identical_direct_hull_loss_and_untouched_shield`: three boundary constants. A 0.1 s step at four times the ellipsoidal boundary loses 0.006 hull fraction, leaves shields at 0.8 and bypasses incoming-damage observation and armor.
- `Environmental_kills_keep_server_cause_labels_loss_tallies_and_credit`: four server cases, each observing a nonlethal callback then a lethal hit, with/without a prior enemy hit. Actual `[kill]` lines retain cause labels and Mission loss tallies. Crowding still credits the existing top damage dealer; bounds still passes null even with that prior damage. Side kills/deaths/ejections and the unchanged alert throttle are asserted.

Updated the directly affected P629 shield/GA test to require 0xe0 instead of 0.

### Deliberate breaks

Each producer/tag mutation compiled, ran all 11 P1108 cases and was restored before the next mutation. After correcting fixture cleanup, all four were repeated with identical failure counts. The final server fixture detaches its float array with Mission.SetFloatConstant and leaves the loaded matrix untouched. Omitting that detachment is also deliberately tested; the server cases assert private float ownership and unchanged shared arrays. Failures were assertion failures, not build failures.

| Temporary source break | Failed cases | Tests rejecting it |
|---|---|---|
| Crowding ReceiveDamage type restored to 0 | 6/11 | All four crowding damage/split cases and both crowding server cases. |
| Bounds DamageShipEvent type restored to 0 | 5/11 | All three bounds amount/fraction cases and both bounds server cases. |
| Bounds lethal record type restored to 0 | 2/11 | Both bounds server cases (nonlethal callback still correct). |
| Crowding explicit PendingHit tag removed | 6/11 | All four crowding observer cases and both crowding server cause-label cases. |
| Fixture per-mission constant copy omitted | 4/11 | All four server cases require detached float ownership before configuring the fixture. |

Thus every new test and every theory row fails upon reverting its producer change. Scratch receipts: `.scratch/p1108/mutations/summary.json`; restored source is used for the final gate.

### Gate

Final-source Debug and Release solution builds passed with **zero warnings and errors** (19.33 s and 18.86 s wall time). `tools/build-tools.sh --drop-bins` passed all **160** tool projects in 517.64 s, with zero warnings/errors. The final new methods passed **33/33 case executions** in three fresh hosts each. The 50 unchanged affected methods also passed three fresh hosts each. Combined affected proof: **53 methods, 159 hosts, 234 case executions, zero skips**. Their production paths have not changed during fixture repair.

This covers real live crowding/ejection, boundary warnings and production-bot travel, all physical collision pairs, projectile hit/flare cue admission, ship alert/throttle rules, row-zero killing-blow classification and warning wire/lifecycle checks. Glossary and parity validation passed.

The clean, unfiltered `tools/run-tests.sh --tier fast --no-build --parallel 2` completed **all 16,352 cases in 678.2 s: 16,342 passed, three failed, seven skipped**. All **nine infrastructure checks passed**. Core had **6,854 passes / three skips / zero failures**, and ClientCore **2,615 passes / zero failures**. All 11 P1108 rows passed in the full sweep. The diagnostic contamination cluster did not recur.

The calibrated Fast limit was **12.466 s**. Two passing cases exceeded it; both and every failed method were then repeated three times alone. **The full Fast gate remains red.** These signatures are already recorded in [the flake ledger](../TEST_FLAKES.md); no baseline, assertion, tier or time budget was changed.

| Full-sweep exception | Three fresh isolated runs | Qualification |
|---|---|---|
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct`, Classic and Modern, 1920/default scale | Both cases fail in every run; other 19 theory rows pass each time. | Ledgered software-renderer RGBA signatures: Classic `C100F69A43C7A4E8`, Modern `1093B39B5B9BA161`; expected prefixes `DEAF3D5912741439` / `28FB84F3BD41A188`. |
| `P1066NativeSceneTests.Warm_shared_light_strobes_and_dust_preparation_allocate_zero_bytes`, MonoGame project | pass / pass / pass, 0.018 / 0.017 / 0.018 s | Sweep measured 3,056 B against zero. Matches the P1100 merge-gate allocation family. Browser copy passed in the sweep. |
| `P814GunnerTests.P814b_TurretCarrier_pref_keeps_or_beats_the_Best_hulls_turret_seats` | pass / pass / pass, 3.581 / 3.610 / 3.574 s | Sweep passed in 12.909 s; existing calibrated-limit signature. |
| `P999CivStrategyTests.Every_profile_is_reachable_in_catalog_and_actual_side_buy_gates`, civ 5 | All ten theory rows pass in each of three hosts; all below the calibrated limit. | Sweep's civ-5 row passed in 12.811 s; existing timing signature. |

The initial diagnostic also saw Jet target-lock and probe-rescue allocation checks measure 7,408 B and 7,656 B respectively. Both passed all three subsequent exact-method runs. Their observations are recorded in the ledger. Final receipts preserve outcomes and durations; raw logs remain scratch-local.

### Fixture isolation caught by the diagnostic sweep

The first diagnostic sweep exposed a real regression in the new test fixture. Server boots can share a core through `StaticCoreCache.Shared` (`src/Allegiance.Server/Server.Lifecycle.cs:822`). The fixture changed that core's universe constants and damage matrix, so later missions could inherit the changes while another fixture retained a lease (`src/Allegiance.Core/Model/StaticCoreCache.cs:101-105`). Later fixtures then took unintended bounds damage. That contaminated diagnostic run was interrupted and is not counted as a passing gate or classified as a flake.

The final server test uses the existing `Mission.SetFloatConstant` copy boundary before overriding private floats. It leaves the shared damage matrix untouched and asserts private float ownership and unchanged shared arrays. Only privately loaded Core fixtures use explicit armor/shield matrix overrides. Omitting the copy fails all four server cases. This avoids modifying shared data even temporarily. All 41 diagnostic-failure methods were repeated three times in fresh hosts. All passed except the two known P1091 default-scale, 1920-wide HUD golden cases, which failed in every retry with their ledgered software-renderer digests. The final new methods also passed all three repetitions. The clean complete Fast sweep then passed every Core and ClientCore assertion, including the entire prior contamination cluster.

### Reproduction

Use the local artwork settings and scratch-local package/config caches. With the SDK on PATH:

```sh
set -a
. ./local.env
set +a
export NUGET_HTTP_CACHE_PATH="$PWD/.scratch/p1108/nuget-http"
export NUGET_PACKAGES="$PWD/.scratch/p1108/nuget-packages"
export XDG_CONFIG_HOME="$PWD/.scratch/p1108/xdg"
dotnet build AllegianceCore.slnx
dotnet build AllegianceCore.slnx -c Release
tools/build-tools.sh --drop-bins
for method in \
    Crowding_delivers_collision_flags_with_identical_row_zero_damage_and_split \
    Bounds_delivers_collision_flags_with_identical_direct_hull_loss_and_untouched_shield \
    Environmental_kills_keep_server_cause_labels_loss_tallies_and_credit
do
    for repeat in 1 2 3; do
        dotnet test tests/Allegiance.Core.Tests --no-build \
            --filter "FullyQualifiedName=Allegiance.Core.Tests.P1108EnvironmentalDamageTypeTests.$method"
    done
done
tools/run-tests.sh --tier fast --no-build --parallel 2
python3 tools/check-glossary-links.py
python3 scripts/parity-scorecard.py
```

The [portable verification receipt](CROWDING_DAMAGE_TYPE_P1108_assets/verification.json) records the full exact-method repetition list, individual outcomes and mutation failures. Raw logs and TRX files remain under `.scratch/p1108/`.
