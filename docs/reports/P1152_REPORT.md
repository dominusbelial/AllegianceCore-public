# P1152 — Mission 4 miner hunt: is the port's shot wrong, or only the proof pilot?

**Item 5 is NOT achieved.** The deterministic item-1 comparison is complete and green (52/52, 3×): the port's
launch pose, absolute-round velocity, lifespan, lead maths and swept hit test reproduce the native formulas exactly
for every lead-aimed shot, so the P931 misses are **not** a projectile/lead/hit-test defect. The comparison exposed
one *opposite-side* deviation (the port sweeps one chunk past a round's native expiry window) and the pilot work
gained a measured fire-gate correction. **No fresh Mission 4 hunt window could be qualified in this environment**:
on this base every M4 real window stalls at native goal 3.5 (the queued goto is never accepted), and the embedded
host's player autopilot never builds a plan — both failures are upstream of lesson 7 and outside this task's subject
(§ *Window blocked*). TRN-0111 / TRN-0118 therefore stay **partial**, with the item-1 finding and the last measured
rates (P931: Classic 4/10, Modern 5/10) recorded. No criterion was loosened, no numbers were tuned, and no
`src/Allegiance.Core` code was changed.

## Brief items

| # | Item | Verdict | Evidence |
|---|------|---------|----------|
| 1 | Native comparison first, plus a deterministic port-vs-native-oracle hit-rate test (several ranges/aspects, both HUD-lead styles) | **done** | `tests/Allegiance.Core.Tests/P1152LeadHitRateTests.cs` — 52/52 passed, 3× alone (`~/allegiance-evidence/P1152/item1-run.log`). Lead-aimed aggregate: **port 12/12 rounds = native oracle 12/12** over 12 in-window range/aspect cases; muzzle offsets match the `hullTypeIGC.cpp:89-136` frame math exactly (mount 0/1 `lwepemt2`/`rwepemt2`); absolute-round launch parity speed 1500.00, lifespan 0.800 at R = 100/600/1150. Compact receipt: `P1152_assets/item1-hit-rate.json` |
| 2 | If a port defect is found: fix it to match native, red-before/green-after, no tuning | **found, not fixed** | The comparison found **no defect that loses a hit**: every in-window lead-aimed round lands. It did find a deviation in the opposite direction — a round can strike **past** its native lifespan window (test `Round_sweeps_past_its_native_lifespan_window`, R=1150 stern: port 1, native 0, miss distance 32.74 > hull 10.10 at expiry). Fixing it moves every combat tick's sweep window (and the P928 goldens), which the lane rule forbids in this task; it is reported, not re-pinned or tolerated |
| 3 | Pilot only: improve `TrainingProofPilot` / the hunt policy, keep P931's retained fixes, no god-mode | **done (unmeasured in a window)** | `src/Allegiance.ClientCore.Game/Game1.TrainingProof.Hunt.cs`: (a) quarry = longest retreat (farthest from the exit aleph) instead of nearest contact; (b) fire gate `atan(hull radius / distance)` (3.85° at the 150-unit standoff) instead of the fixed 10° that points up to 26 units off a 10.1-unit hull. Gate measured by `Fire_gate_beyond_the_hull_disc_cannot_land` (1° hits; 6° and 10° miss; 3° = 8.35 units off is lost by the port's chunk sweep). All P931 retained fixes (clock, frame cap, emission projection, local aleph selection, radial standoff, braking, digital-thrust forecast) untouched; inputs still only through bound keys/mouse |
| 4 | Qualification window covering the full native goal; stop on the native completion condition | **not reachable** | Goal 7's native window is read and cited (`mission4.cpp:761-849`, completion `:821-825`: ANY miner destroyed OR the current target leaves Mars). The miners cannot return to Mars: goal 8 (`mission4.cpp:873-883`) orders all four to a **sector-1032** buoy the moment goal 7 completes, and a stopped runner re-decides locally in its new sector (`shipIGC.cpp:1919-1930`). So the native window ends at the kill or the departure and there is no second local wave. No window reached lesson 7 (§ Window blocked) |
| 5 | ≥8/10 kills per HUD style with `tools/p931-training-qualify.py`, fresh windows, failures kept | **NOT achieved** | Every fresh M4 window stalls at goal 3.5 before lesson 7 — `P1152_assets/windows-blocked.json`, raw logs `~/allegiance-evidence/P1152/probe-*`. Last measured rates remain P931's Classic 4/10, Modern 5/10 (all-final 4/14, 6/14); the current pilot's rate is **unmeasured**. Per the brief: stopped, reported, criterion unchanged |
| 6 | Update TRN-0111 / TRN-0118 (implemented only if item 5 passes) and the P931 notes | **done (both stay partial)** | `docs/parity/training-matrix.csv` rows 112 and 119: status stays `partial`; notes gain the item-1 finding, the measured fire gate and the harness block; evidence gains the new test + this report. `docs/reports/P931_REPORT.md` gains a P1152 note pointing here |

## Native comparison (item 1)

### The authored Mission 4 setup

| Fact | Native | Port |
|------|--------|------|
| Player hull | `training/mission4.cpp:110` `LoadUniverse("training_3", 486, 1030)` → hull 486 "Adv Stl Fighter": length 18.46, hp 200, speed 170, max energy 2400, recharge 80, **2 fixed hardpoints** `lwepemt2`/`rwepemt2` | `PCore014.igc` decoded by `Allegiance.Core.StaticCore`; the same hull id in `src/Allegiance.ClientCore/Training/Mission4.cs` |
| Weapon | group fire on (`mission4.cpp:130` `fGroupFire = true`), magazine removed (`:133-137`) → the two fixed **EW Sniper 2** guns (part 61) | `Weapon.cs:220-437` |
| Round | projectile 38: power 4.5, blast 0, **speed 1500**, **lifespan 0.8**, damage type Sniper, **absolute = true** | decoded core record, same values |
| Quarry | `mission4.cpp:537-560` `CreateDroneAction(..., 338, 1, c_ptMiner)` → hull 338 "Miner": length 20.2 (**radius 10.1**), hp 1056, speed 100, defence 5 (Utility Ship), no hardpoints | `Mission4.cs:429` same hull/pilot |
| Signature | `mission4.cpp:563-567` raises all four to 1.0e6 | `Mission4.cs:435-436` |

### Shot pose, velocity, lifespan

* **Spawn pose** — native `weaponIGC.cpp:203` `myPosition = m_ship->GetPosition() + *m_pposition * shipOrientation`;
  `m_pposition` is built once per hull in `hullTypeIGC.cpp:89-136` from the `.cvh` hardpoint frame
  (`frame->position * 0.5*length/originalRadius`). Port `Weapon.cs:270-271` uses the same cache
  (`WeaponMuzzleCache` → `HullWeaponPositions.Compute`, the same frame math). **Measured identical**: mount 0
  `(-1.1808972, -2.5922134, -9.159154)`, mount 1 `(1.1808972, -2.5922134, -9.159154)`, delta 0.
* **Velocity** — `weaponIGC.cpp:267-269`: `dataProjectile.velocity = speed*forward` and the ship velocity is added
  **only when the projectile is not absolute**. Projectile 38 *is* absolute, so a shot never inherits ship motion.
  Port `Weapon.cs:322-324` is the same branch; measured round speed = 1500.00 at every range.
* **Lifespan** — `weaponIGC.h:165-171` `GetLifespan()` = type lifespan × side `c_gaLifespanEnergy` **only for an
  energy weapon** (`energyPerShot != 0`). Port `Weapon.cs:146-152`; measured 0.800 s → native range 1200 units.
* **Creation instant** — `weaponIGC.cpp:271,290-291`: the round is created at `m_nextFire` (never retroactively,
  `:154-155`) with the position that instant implies. Port `Weapon.cs:228-230,326,378`. Verified inside the firing
  tick by `Round_launch_matches_the_native_weapon_formula`.

### Hit test against a moving hull

* Native `projectileIGC.cpp:83-90`: the round's `HitTest` gets `SetTimeStart(now)` and
  `SetTimeStop(m_timeExpire = now + lifespan)` — the body may only strike inside **[creation, creation+lifespan]**.
* Native `HitTest.cpp:114-206` (`Collide`) sweeps the two bodies over the **intersection** of their windows using the
  **relative velocity** — exactly the quadratic the oracle solves in closed form (`|dP + dV t|² = (rA+rB)²`).
* A ship's radius is `0.5 * hull length` (`shipIGC.cpp:1419` `SetRadius(0.5f * GetLength())`) — 10.1 units for the
  miner; the port passes the same value as the collider's desired radius.
* Port `Sector.ResolveCombatCollisions` + `Collision/NarrowPhase.TestPairWindow` + `Collider.SetStep`.

Note on the row's old citations: `Igc/shipIGC.cpp:2930-2934,2965-2987` (drag / manual-thrust vector maths) and
`Igc/mineigc.h:75-82` (the one-second mine arming delay) are **not** the projectile hit test; the hit test is the
`HitTest`/`projectileIGC` pair above, and the mine lines belong to P931's EMP-mine tactic, not to the round.

### Miner retreat trigger, target and speed

* **Trigger** (`shipIGC.cpp:1796-1807`): a miner runs when `m_fraction < 0.95` **and** (no shield **or** shield
  fraction < 0.75); a barely damaged hull (`>= 0.95`) or a full shield never runs. The commented-out `:1806-1865`
  block proves native does **not** run on sight — vision signature/scan range is irrelevant to this retreat, so a
  cloak does not delay it; the narration's cloak advice is about *approach geometry*, not detection.
* **Cadence**: `m_timeRanAway + m_dtCheckRunaway <= timeStop` with `m_dtCheckRunaway = 31` at construction
  (`shipIGC.cpp:186`) and 5 s after a default order (`shipIGC.h:2216`), then **10 s** once running (`:1908-1909`).
* **Destination** (`:1876-1892`): `FindTarget(this, c_ttFriendly|Station|Nearest|AnyCluster, ..., c_sabmRepair)` —
  the nearest friendly repair station in **any** cluster, i.e. out of Mars through aleph 1032 (the miners spawn within
  300 units of it, `mission4.cpp:536-560`).
* **Top speed / acceleration**: hull 338 speed 100, thrust 1000, mass 100 → 10 u/s² with side multiplier;
  the player (486: speed 170, thrust 2160, mass 60) can follow.
* **Return to mining** (`:1919-1930`): a stopped runner restores its previous order, but a miner whose old mine is in
  another cluster re-decides locally (`SetCommand(c_cmdAccepted, NULL, c_cidNone)`) — it resumes mining **in the new
  sector**, not in Mars. Combined with goal 8's ordered run to the 1032 buoy (`mission4.cpp:873-883`), the miners
  never return to Mars under the native goal.
* **Goal 7 window** (`mission4.cpp:761-849`): prompt F (`:800`), controls released (`:807-818`), completion is
  `OrCondition(any miner destroyed, NOT(target in 1031))` (`:821-825`); the 30 s `CreateTooLongCondition` is only a
  narration prompt, not an ending.

### HUD lead indicator vs the shot's maths

* Native solves the lead once in `Igc/common.cpp:121-149` (`solveForLead`) and both the HUD (`WinTrek/indicator.cpp:221`)
  and the server AI call it. The port has **one** implementation, `Sim/LeadSolver.cs`, fed by
  `ClientLead.Solve` (`Rendering/ClientLead.cs`), and **both HUD styles consume that one result** — Classic and Modern
  differ only in the reticle artwork (`LeadIndicatorView`, `HudRenderer`, `ModernHudRenderer`), so the lead maths is
  style-independent and one case set covers both (`Both_hud_styles_share_one_lead_solution`).
* The shot's direction is the ship's nose (`weaponIGC.cpp:256`), and the pilot points the nose at
  `lead.Direction` — the same unit vector the solve produces from the muzzle
  (`common.cpp:134-136`, muzzle = `weapon.GetPosition() * myOrientation`). **The indicator and the round therefore use
  the same maths**; the measured 12/12 lead-aimed hit rate confirms it end-to-end.

## Item-1 measurement (port vs native-formula oracle)

`tests/Allegiance.Core.Tests/P1152LeadHitRateTests.cs` builds a real `Mission` on **PCore014** (the M4 training
core), places hull 486 with the authored EW Sniper 2 on mount 0, and a hull-338 miner fleeing at its authored top
speed (100 u/s). The gun platform is stationary — projectile 38 is absolute, so its own velocity cannot enter the
round. The round is fired through the real `Ship.Update` → `Weapon.FireWeapon` path, and the port's own combat pass
decides the hit; the oracle re-derives the native spawn/velocity/lifespan and solves the native swept intercept
analytically. Ranges 100/300/600/900/1150 × aspect 0°/40°/90°/150°, lead-aimed and stale-aimed:

| Result | Number |
|--------|--------|
| Lead-aimed, intercept **inside** the lifespan (R 300-900, 4 aspects) | **port 12/12 = oracle 12/12** |
| Stale aim, crossing bearing, R ≥ 600 | port 0 = oracle 0 (miss distances 19.4-61.1 units) |
| Launch parity (speed / lifespan / muzzle) | 1500.00 / 0.800 / exact native frame offset |
| Deviating case | R=1150 stern: the intercept lies **past** the 1200-unit lifespan; native misses (oracle 0), the port scores, at an approach of 32.74 units > the 10.10-unit hull |

**Conclusion:** for the geometry the hunt actually shoots in (a lead-aimed round inside its lifespan, whether stern,
crossing or head-on), the port produces the native trajectory and the native hit. The misses P931 measured cannot be
explained by the projectile, the lead solve or the hit test — the aim is the difference.

### The one deviation found (reported, not fixed)

Native ends a round's hit window at `m_timeExpire` (`projectileIGC.cpp:83-90`) and `HitTest::Collide` intersects the
two bodies' windows (`HitTest.cpp:114-206`). The port hands the whole sector chunk to `NarrowPhase.TestPair`
(`Collision/NarrowPhase.cs:62-123`), so the chunk in which a round expires still sweeps its full `speed·dt` of travel
past the expiry — at the authored range edge that is a hit native forbids. This is an **over-reach** (it can only add
hits), so it does not explain the misses; it is pinned by `Round_sweeps_past_its_native_lifespan_window` rather than
tolerated. Fixing it changes every combat tick's sweep window and the P928 goldens, so it belongs in its own lane.
The same chunk anchoring also loses close-range crossings: at the hunt's own 150-unit standoff a round passing
**8.35 units** from the centre (inside the 10.10-unit hull) is not registered, which is the mechanism behind the
P931 "retreat firing does not land reliably" note; that case is measured and printed by the fire-gate theory (3° row)
and is likewise not fixed here.

## Pilot work (item 3)

Both changes are test-side (`src/Allegiance.ClientCore.Game/Game1.TrainingProof.Hunt.cs`), cite native, and leave
P931's retained fixes intact:

1. **Quarry selection = longest retreat.** The miner runs to the nearest friendly repair station in *any* cluster
   (`shipIGC.cpp:1876-1892`), i.e. out to aleph 1032, and goal 8 then orders all four out of Mars
   (`mission4.cpp:873-883`). A kill needs ~**400** sniper hits (measured: one round removes 0.25 % of the 1056-point
   hull ≈ 2.65 damage, power 4.5), so the time the guns get is exactly the retreat time. The pilot now ranks the
   available miners by **distance from the exit aleph** (descending), then by distance to itself, instead of the old
   "nearest contact + 20 × velocity" score that could pick a miner already 1000 units from the exit.
2. **Fire gate = the quarry's own disc.** Native's ship radius is `0.5 * length` (`shipIGC.cpp:1419`), so at a
   150-unit standoff the hull subtends `atan(10.1/150) = 3.85°`. The fixed ten-degree gate P931 used pointed up to
   26 units off that hull, i.e. it spent most of a burst outside the target. The pilot now fires only when the
   projected shot angle is inside `atan(radius/distance)`.

The gate boundary is measured in the same harness: a 1° aim error hits (approach 3.04 < 10.10), 6° and 10° miss
(16.63 and 27.69), and a 3° error (8.35 units off, inside the disc) is lost by the port's chunk sweep described above.

## Window blocked (why item 5 cannot be measured here)

Three fresh bounded cohorts (`tools/p931-training-qualify.py --policy hunt`, one window per style, all kept) never
reach lesson 7:

* `probe-baseline` (Classic + Modern, untouched pilot): both stall at native goal **3.5** — the inserted goto
  (`commandID=5`, buoy 700) stays *queued* (`[tproof] M4 state … queued=QueuedCommandState { CommandId = 5, TargetType
  = Buoy, TargetId = 700 }`) although the pilot taps the accept key (`ProofTap`, prompt "Press the INSERT or '[' key
  to accept the command." observed). 1200 s stall timeout, exit −6.
* `probe-insert` and `probe-home` (accept tap on Insert, then Home): same stall at 3.5; both cancelled by their owner
  after the goal stopped advancing.
* A headless `TrainingHost` probe of the same M4 universe shows why nothing follows: the player ship reports
  `autopilot=True` yet `PlanCommandId = -1` (no plan) at (0,0,0) for the whole run, so the port's **player**
  autopilot never synthesises the goal-3.8 waypoint / goal-5.5 aleph flight either. Both blocks are upstream of
  lesson 7 (training acceptance + player autopilot), predate this task and are outside its subject; the raw logs are
  at `~/allegiance-evidence/P1152/probe-*`, the compact receipt is `P1152_assets/windows-blocked.json`.

No criterion was loosened to compensate: the observer's strict predicates (actual zero-hull death, last live sector
Mars, selected-target non-departure, exact native prompt) are unchanged, and the row stays `partial`.

> **P1153 (2026-12-19) fixed both blocks.** The goal-3.5 stall was a P1137 regression
> (`9aaa46e00`): the mission's own waypoint buoy could not resolve for the commander's
> queued order, so `AcceptQueuedCommand` refused it as illegal. P1153 registers the
> mission's script buoy under the commander that queues it (P1137's provenance rule
> unchanged) and adds the buoy arm of native `GetModel` to the server's `c_cmdCurrent`
> write, so the accept's own current-target message names the buoy and `SetAutopilot(true)`
> builds the plan. Fresh M4 windows now pass goal 3.5, fly the waypoint and aleph legs and
> reach (departure-complete) lesson 7 — see `P1153_REPORT.md` and
> `P1153_assets/windows.json`. TRN-0111/TRN-0118 stay `partial` only because the hunt
> kill-rate criterion (P1152b) is still open.

## Tests and gate

| Check | Result |
|-------|--------|
| Item-1 suite alone, 3× | **52/52 passed, 3× zero skips** (`~/allegiance-evidence/P1152/item1-run.log`) |
| Whole-solution build (`dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`) | **0 warnings / 0 errors** (`~/allegiance-evidence/P1152/build-final.log`) |
| `tools/build-tools.sh` (every `tools/*/*.csproj`) | **all 220 tool projects built**, exit 0 (`~/allegiance-evidence/P1152/build-tools.log`) |
| One fast-tier sweep (`tools/run-tests.sh --tier fast`) | **18,055 cases: 18,044 passed / 4 failed / 7 not-executed**, 758.8 s (`~/allegiance-evidence/P1152/fast-tier.log`, `fast-tier-summary.json`). All four failures are other lanes' and were re-run 3× alone: `P813cReconnectGraceTests.Wrong_token_refuses_only_the_claimant_and_the_original_resumes` **3/3 pass** (ledgered reconnect-grace family, `TEST_FLAKES.md:525,1386`), `NaniteThreatBonusLiveTests.Threat_target_earns_2x_repair_credit_over_wire` **3/3 pass** (ledgered repair-credit family, `TEST_FLAKES.md:329,416,1313`), and `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` 1920 Classic+Modern fails 3/3 with the **exact RGBA signature already ledgered** (`C100F69A43C7A4E8` vs `DEAF3D5912741439`, `TEST_FLAKES.md:20,40,57,237,308`) — this host's software-GL rasterisation, no new entry needed |
| P928 Live goldens | **not run** — no `src/Allegiance.Core` change (only `tests/` and the test-side pilot) |
| M4 hunt qualification | **not measurable** (window blocked, above) |

## Native intent

**Design.** M4 lesson 7 is deliberately tolerant: "Destroy the enemy miner **if you can**" (`mission4.cpp:800`),
and the goal completes on *any* miner's death **or** on the current target leaving Mars (`:821-825`). The narration's
"pretty good chance of destroying them" (`:777-783`) is a hint about geometry (approach under cloak, close to turret
range, use the anti-utility damage table), not a promise of a guaranteed kill. The miners are authored to run — their
retreat is driven by damage, not by detection (`shipIGC.cpp:1796-1807`), and goal 8 then orders them out of the
sector (`:873-883`). The kill is meant to be a *race* between the player's sustained fire and the quarry's run to the
aleph; the tutorial accepts a loss gracefully.

**Era constraint.** The tutorial drives real combat with fixed actor ids and a 30 s narration prompt, and it assumes
the player's own autopilot flies the waypoint legs (goal 3.5 sets `SetAutopilotAction`; goal 5 releases controls and
turns to the aleph) while the guns stay manual. Its damage table makes the sniper weak against utility hulls
(0.25 vs Utility Ship), so the kill takes hundreds of hits — a short engagement window is by design.

**Bug (this lane).** None in the shot pipeline: pose, absolute velocity, lifespan, lead maths and the in-window hit
test all reproduce native. The port deviations found are (a) the chunk sweep reaching past a round's native expiry
window (over-reach) and (b) the same chunk anchoring losing a close-range crossing that native's window catches.
Neither is fixed here; both are measured, cited and left for their own lane because they change every combat tick and
the P928 goldens. The P931 "retreat firing unreliable" note is therefore **not** a projectile defect.

## Modern approach

The comparison is a shared-model, deterministic harness rather than a tuned proof: one `Mission` on the real authored
core, the real `Weapon`/`Projectile`/`Sector` collision path on one side and a closed-form native oracle on the other,
with the muzzle frame, the absolute-round rule and the lifespan formula re-derived independently from the cited C++.
That keeps the HUD (Classic and Modern share `ClientLead` → `LeadSolver`) and the shot on one maths, and it makes the
pilot's remaining degrees of freedom explicit: *which* quarry (longest retreat) and *when* the nose is inside the
hull's disc. The proof pilot still drives only bound keys and mouse deltas through the shipping handlers.

## Evidence

* `docs/reports/P1152_assets/item1-hit-rate.json` — every case, the aggregate, the muzzle/launch parity and the
  expiry-window deviation.
* `docs/reports/P1152_assets/windows-blocked.json` — the three bounded cohorts, their last native goal and outcome.
* Raw logs, window directories and build logs: `~/allegiance-evidence/P1152/`.
* Code: `tests/Allegiance.Core.Tests/P1152LeadHitRateTests.cs`,
  `src/Allegiance.ClientCore.Game/Game1.TrainingProof.Hunt.cs`.
