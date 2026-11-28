# P1106 home sector saturation

Opt-in departure pacing brought both local 200v200 openings to combat. Across the four control sides, 27,349 home ejections and 25,291 home deaths occurred before any pilot crossed an aleph. All were attributed to native crowding. On the same seeds with pacing enabled, there were 18 home ejections, zero home deaths and 173 credited ship kills. All eight screen fighters stayed home. No side destroyed a station in the 360 s opening.

## Brief items

Elapsed times are wall time. Implementation, matches and verification overlapped.

| Item | Status | Evidence | Elapsed |
|---|---|---|---|
| 1. Measure Grand first | done | Reproduced the no-crossing opening with complete seats and scored casualties. Collected launch, occupancy, crossing, survival, contact and damage observations. | 9 min including setup, 374 s in match |
| 2. Occupancy-aware departure | done | Both matched treatments reached contact, used multiple observed exits and retained both screen fighters on each side. Saturation and epoch tests passed. | 17 min implementation and refinement, 12.4 min for the two final treated openings |
| 3. Preserve rules and default decisions | done | Default-off command transcript, collision and crowding suites passed. Legal docked purchase, launch and relaunch acknowledgements were exercised by the matches. | 16 min through initial unit and live checks, 2 min for the additional damage-label checks |
| 4. Run matched openings | done | Two 200v200 pairs and one 10v10 pair with complete seat and health receipts, fixed map, civs, sides, matchup seed and clock. | 37.3 min across the six matched runs, plus 12.4 min for two exploratory or instrument-check runs |
| 5. Fast regressions and deliberate breaks | done | All seven broken versions failed the intended assertion. All seven restored tests passed three times individually and in the full Fast selection. | 2 min for the final mutations, rebuild and 21 isolated executions |
| 6. Report and rig recommendation | done | Per-side time series, raw damage split, final scores, test qualification and paired rig protocol below. | 65 min from first report through final gate qualification |

## Matches

Each cell gives side 0 / side 1. Both Grand pairs used Offline Grand on the authored spider map `m2xspiderw.igc`, spectator start, PCore001, AI commanders, research tech, Showcase economy (5,000× income and 8× research), gunners on and bot LOD off. Each match had a 360 s simulation deadline, station-kill ranking and no conquest target. Side 0 was Iron Coalition (25) at home 1050 and side 1 was Ga'Taraan (3) at home 1051. Homes stayed fixed. The server's first matchup receipts recorded seeds 619945175 for A, 909155064 for B and 959 for Small. The offline seed option was 959 in every run. An authored map has fixed geometry. The proof explicitly replays the matchup receipt because the offline seed alone did not pin it in the first control. Real-time scheduling and pilot decisions can still vary within a pair.

All four Grand matches seated 200 per side using four workers, each with 50 pilots per side. The small pair used the Medium host's capacity with exactly ten pilots per side on a single worker. Each run had a fresh local server, driver and set of TCP clients. The server advanced through its normal paced tick loop with automatic time dilation. The lane exposed 16 logical CPUs across eight physical cores of a shared Ryzen 9 9955HX. Each Grand worker had a three-logical-CPU runtime budget and two bot compute threads. The measured matches ran one at a time. Builds and tests overlapped portions of the experiment. Wall time includes the startup countdown and comes from the observer clock.

### Living pilots beyond home

A pilot counts here while undocked, alive and outside its own home sector in a non-pod hull.

| Match | 60 s | 120 s | 180 s | 240 s | 300 s | 360 s |
|---|---|---|---|---|---|---|
| A control | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| A paced | 43 / 31 | 86 / 79 | 133 / 136 | 112 / 127 | 107 / 117 | 111 / 100 |
| B control | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| B paced | 38 / 31 | 81 / 74 | 119 / 122 | 122 / 113 | 115 / 92 | 111 / 85 |
| Small control | 4 / 3 | 7 / 8 | 9 / 9 | 8 / 5 | 8 / 1 | 6 / 2 |
| Small paced | 4 / 3 | 5 / 9 | 8 / 9 | 4 / 6 | 4 / 5 | 4 / 5 |

The full series includes every 30 s sample for both sides. It records distinct pilots seen undocked, current undocked home population including pods, the home pod subset, distinct pilots observed outside home, living pilots beyond home, first contact, running score and cumulative home damage. Empty contact cells mean the side had yet to make contact. [Per-side opening samples](HOME_SECTOR_SATURATION_P1106_assets/openings.csv)

### Scoring and contact

Contact is the first server tick when a sector contains a live non-pod friendly pilot and a hostile ship visible to that side. Hostiles include NPC ships. The observer checks this every tick. An ejection leaves a pod. A scored death increments the player death counter. Home counts join the victim and sector in the killing-blow log to that player's scoring event. Ship and station kills are the side's credited totals across all sectors. Every match reached its clock deadline.

| Match | Distinct pilots seen beyond home | First contact (s) | Home ejections | Home deaths | Ship kills | Station kills | Deadline winner | Wall (s) |
|---|---|---|---|---|---|---|---|---|
| A control | 0 / 0 | — / — | 6,819 / 6,831 | 6,331 / 6,353 | 0 / 0 | 0 / 0 | side 0 | 373.7 |
| A paced | 198 / 198 | 136.05 / 136.05 | 2 / 0 | 0 / 0 | 49 / 46 | 0 / 0 | side 0 | 373.6 |
| B control | 0 / 0 | — / — | 6,878 / 6,821 | 6,288 / 6,319 | 0 / 0 | 0 / 0 | side 0 | 374.4 |
| B paced | 196 / 172 | 157.55 / 157.55 | 0 / 16 | 0 / 0 | 44 / 34 | 0 / 0 | side 0 | 372.9 |
| Small control | 10 / 10 | 88.05 / 88.05 | 0 / 0 | 0 / 0 | 11 / 4 | 0 / 0 | side 0 | 372.9 |
| Small paced | 9 / 10 | 89.55 / 89.55 | 0 / 0 | 0 / 0 | 7 / 7 | 0 / 0 | side 0 | 373.0 |

In each Grand control, all 400 pilots had launched by 30 s. The paced arms started with 48 / 48 and 49 / 48 pilots undocked and had launched all 400 by 180 s. At that point there were 63 / 63 and 76 / 75 pilots still undocked in home, respectively. The server confirmed at least 23 scout-hull undocks per side before the match started in each paced run. The threshold governs the decision to launch. Grants in flight, returning pilots and the bounded wait can carry occupancy above it.

In pair A, first home crossings on side 0 split 86 and 112 between two mouths. Side 1 split 103, 51, 23 and 21 across four. Pair B split 87 and 109 on side 0 and 154, 14 and 4 on side 1. Warp receipts independently confirmed the distinct pilots seen beyond home. All four workers reported healthy in each Grand match. Both assigned screen pilots on each side stayed home through the deadline in both treatments.

All ten pilots on each small side were undocked at match start. Both arms had 4 / 3 living pilots beyond home at 60 s and reached contact within 1.50 s of each other. The small-fleet test independently confirms that the option allocates no pacing slots. Later combat scores varied. All deadline winners were side 0. The two Grand controls and the small paced match resolved equal kill scores on fewer deaths.

### Damage at home

Amounts are raw incoming damage units to pilots and their pods in their own home sector. The observer accumulates positive, unsuppressed amounts after the attacker's experience multiplier and before shield or armor resistance. Weapon damage combines gun, missile, mine and blast. A pilot's final hit and credited attacker are recorded independently. Out-of-bounds and oxygen deaths bypass the incoming-damage function and remain separately identifiable from the lethal records.

| Match | Native crowding | Physical collision | Weapons |
|---|---|---|---|
| A control | 3,416,835.8 / 3,008,584.4 | 0.0 / 0.0 | 0.0 / 0.0 |
| A paced | 0.0 / 8,933.7 | 0.0 / 0.0 | 6.9 / 30.4 |
| B control | 3,438,198.5 / 3,004,074.1 | 0.0 / 0.0 | 0.0 / 0.0 |
| B paced | 16,460.1 / 36,077.9 | 0.0 / 0.0 | 301.9 / 1,067.4 |
| Small control | 0.0 / 0.0 | 0.0 / 0.0 | 0.0 / 874.3 |
| Small paced | 0.0 / 0.0 | 0.0 / 0.0 | 0.0 / 4.8 |

Both control logs show ships physically bumping in home. Every home ejection and scored home death in either Grand control had a crowding killing blow. Pair A's two treatment ejections were out-of-bounds. Pair B's 16 were 14 crowding and two gunfire. The small pair had zero home ejections and deaths. No physical contact contributed measurable incoming home damage in the six reported openings. The real ramming fixture separately verified the physical-contact attribution on an enemy collision and friendly-fire suppression on the same geometry.

## Departure policy

- Enable `pace_home: true` on `spawn_scenario`, pass `--pace-home` to the skirmish driver, or set `SkirmishOptions.PaceHomeDepartures`. The default is off. A side with at most 48 requested pilots receives the original spawn slots and launch decisions even with pacing enabled.
- Before partitioning the full roster, assign up to four lead scouts and two home screen pilots per side. Exclude support and boarder slots from screen duty. A pure scout fleet can supply screen pilots after the four lead scouts. The worker schedules the priority seats first and retains the existing stable recovery keys. These pilots bypass the hold. Screen pilots engage in home. Existing explicit orders and higher-priority game duties retain precedence.
- For other pilots, the larger of the local observation and fresh shared count determines whether home has reached 48 undocked occupants. A worker reports the number of its own participating pilots undocked in home and its observed home mouths. This makes worker counts additive without counting the same pilot from multiple views. Reports are keyed by mission cookie, client generation, research match epoch, side and sector. The supervisor drops mixed spawn epochs. Workers ignore mismatched or stale decisions and can act on local observations alone.
- A held pilot obtains an ordinary docked loadout purchase acknowledgement. It frees the spawner to seat the next pilot while it waits. Docked pilots recheck occupancy every 0.5 s. A pilot waiting continuously becomes eligible at 60 + (side ordinal modulo 120) seconds. Holding consumes no purchase retry. Initial launches and later lives use the existing legal buy-and-launch flow.
- Groups of three use their stable ordinal and the sorted list of known home exits. Each pilot keeps its selection while available and steers to aleph geometry its own client has received. Normal travel resumes after leaving home. The home threshold leaves headroom below PCore001's 72 weight-one player threshold for pods, drones and outstanding launches.

Native sector cost adds the base and weighted pod, turret, drone and player population, then scales positive cost by the tick interval and cluster divisor. An eligible undocked player takes that cost times maximum hull and fitted shield strength. ~~The native call uses an unattributed type-zero hit.~~ *Corrected in review (Claude, 2026-11-28):* native passes `c_dmgidCollision` (0xe0 = NoDebris|NoFlare|NoWarn, `Igc/igc.h:563`) at `Igc/shipIGC.cpp:422`; the port passes damage type 0 at `src/Allegiance.Core/Sim/Ship.cs:9798`, a pre-existing parity deviation outside P1106's scope (no rule change here). P1106 labels that one call for telemetry and adds sector to the killing-blow log. Physical contacts carry flag bits on damage row zero (`Igc/igc.h:558–564`). The observer masks these bits before classifying an otherwise untagged contact. The control and paced arms use identical game rules. Native references are `Igc/clusterIGC.cpp:162–198` and `Igc/shipIGC.cpp:408–423`, tracked in `docs/parity/sim-rules-matrix.csv` rows SIM-0061 (crowding cost accumulation) and SIM-0095 (crowding ship damage); SIM-0034–0039 are the cost constants. Legal docked purchases and launch use `FedSrv/FedSrv.CPP:6153–6172,6195–6207,6247–6259,6282–6303` and `WinTrek/hangarscreen.cpp:145–160`.

## Verification

Each row is one Fast test and one deliberate source change. Each broken version compiled and failed the named test in isolation. Source was restored between mutations.

| P1106 test (common prefix omitted) | Deliberate break |
|---|---|
| `occupancy_holds_at_capacity_and_releases_when_home_clears` | Use the smaller of local and shared occupancy. |
| `persistent_saturation_bounds_a_dock_wait_without_spending_retries` | Continue holding any pilot with a known home after its deadline. The test observes the relaunch sender and attempt count. |
| `groups_take_different_known_exits_and_keep_their_mouth` | Assign every group the first known exit. |
| `each_side_keeps_two_home_fighters_and_launches_lead_scouts` | Reduce the screen from two pilots to one. |
| `ten_pilots_bypass_pacing_with_option_on` | Apply pacing above five pilots. |
| `default_off_replays_the_original_launch_requests` | Allocate a departure slot with the option disabled. The original transcript requests hull 15 with launch set at 0, 5 and 10 seconds. |
| `sibling_reports_sum_own_pilots_only_within_the_same_match_and_side` | Use the largest single worker's count in place of the sum. |

Debug and Release solution builds completed with zero warnings and zero errors after the final telemetry correction (15.26 s and 40.08 s). `tools/build-tools.sh --drop-bins` built all 159 tool projects. The glossary checker validated 1,211 paths and the parity scorecard passed.

The P1106 tests passed 7/7 in each of three grouped runs as well as all 21 single-test runs. The following suites or cases passed three isolated runs apiece.

| Area | Checks |
|---|---|
| Native damage and attribution | P629 sector penalty and live penalty, ship–ship, ship–asteroid and ship–station collisions, killing-blow attribution. The extended friendly/enemy ramming assertion first failed with the old flag handling and passed three times after the correction. |
| Bot commands and worker coordination | P657 spawn reliability, P658 supervisor, P682b worker scenarios, P986 and P987 decision corpora, docked pod buy-and-launch. |
| Normal skirmish and loadout paths | P727 skirmish options and live process lifecycle, P704 loadouts and live purchases, P900 fleet recovery (all 11 cases). |

The P900 child driver initially failed to load its logging assembly from the test output, matching the existing P900 ledger entry in three runs. Giving the child access to the restored packages through a scratch-local .NET shared store produced three complete 11/11 passes.

The first unfiltered Fast sweep reached all 16,261 cases. It hit the existing 1920-wide Classic and Modern HUD goldens, a station-destruction shot timeout, five bundle-path assertions under a checkout-local temporary directory, and a pool-sizing assertion under a four-CPU runtime limit. The station test passed on all three isolated reruns. The bundle class passed 9/9 three times when the fixture could see its scratch directory without inheriting the checkout's configuration. The pool test passed three times with all 16 CPUs visible.

The second unfiltered invocation used the corrected scratch path and the full CPU allocation. A Core test host exited on a background TCP read. The two active named mission fixtures each passed three times alone. Five previously ledgered loadout, support and commander cases exceeded the calibrated time limit while passing assertions. All five methods passed three subsequent isolated runs. The new background exception is recorded in the [flake ledger](../TEST_FLAKES.md).

Both HUD goldens failed on all three isolated class runs. The other 19 viewport and style cases passed each time. Direct captures reported zero geometry errors and software-rendered digest prefixes `C100F69A43C7A4E8` (Classic) and `1093B39B5B9BA161` (Modern), matching the previously recorded P1091 signature.


The final full Fast run covered all 16,261 cases in 688.5 s with two concurrent projects and an eight-CPU test runtime. **16,250 passed, four failed and seven were skipped.** All nine runner infrastructure checks passed. Two failures were the HUD goldens above. The other two were the previously ledgered warp peer-status and asteroid-mining broadcast cases. Each passed all three isolated reruns. A passing P814 turret-carrier selection also exceeded the calibrated 13.83 s limit at 15.18 s and passed in about 3 s on each isolated run. The Fast gate remains red. All task-specific tests and the matched live proof passed. [Existing failures and timing signatures](../TEST_FLAKES.md)

## Reproduce the comparison

From the repository root, load the local artwork settings and build the Release driver and proof. The following runs arm A's treatment. Omit the final driver switch for its control. Use a fresh output directory for every run. Substitute the B seed for the second Grand pair, or use ten pilots and seed 959 for the small pair.

```sh
set -a
. ./local.env
set +a
dotnet build -c Release tools/allegiance-mcp
dotnet build -c Release tools/p1106-home-proof
driver=tools/allegiance-mcp/bin/Release/net10.0/allegiance-mcp
out=.scratch/p1106-a-paced
mkdir -p "$out"
DOTNET_PROCESSOR_COUNT=16 dotnet run -c Release --no-build \
    --project tools/p1106-home-proof -- "$driver" "$out" 200 360 619945175 --pace-home > "$out/server.log"
python3 tools/p1106-home-proof/summarize.py "$out"
```

The proof and summarizer check real worker health and complete per-side seat receipts, saves per-tick-derived observations every 30 s, and joins authoritative warp, score and lethal events at the end. The report uses final-policy measurements for both matched comparisons. Two earlier paced runs are outside the paired tables. An exploratory version at B reached contact at 118.05 s and ended with 107 / 90 living pilots beyond home. The first final-policy run at A reached contact at 128.55 s and ended with 112 / 97 beyond home. That run exposed a missed physical-contact label (0.366 raw units). Pair A was replayed after correcting the observer. One screen pilot in that earlier A run crossed an aleph in a pod after taking enemy fire in home. The warp and pod-trip logs distinguish that from a screen fighter leaving its post.

## Rig recommendation

Keep the option off by default. On the rig, replay paired 200v200 openings with the current rig settings, same civs, sides, home map, seed, clock and worker split within each pair. Alternate which arm runs first. Capture home ejections and scored deaths by cause, time to first hostile contact, living non-pod pilots beyond home at 60, 120 and 180 s, and assigned screen crossings. The rig already reaches combat. Use its healthy control as the reference for how quickly it does so and how many pilots reach contact. Continue paired games through their normal end to measure credited station kills and end reason before making a default decision.

## Review notes (Claude, 2026-11-28)

- **Crowding/out-of-bounds damage type fixed in P1108:** both now carry native `c_dmgidCollision` (0xe0); the pre-existing deviation recorded above is retained as history. See [P1108 trace and verification](CROWDING_DAMAGE_TYPE_P1108.md).

- **Kill-log labels changed.** Before P1106 the collision label keyed on damage type 0, so native-style physical
  collisions (type 0xe0) were logged as `none` and crowding (type 0 in the port) as `collision`. Now crowding logs as
  `crowding` and physical collisions as `collision`. `[kills]` summaries and `tools/p999-civ-strategy/audit.py` gain
  crowding columns, and historical rig "collision" counts are crowding — not comparable one-to-one with new ones.
- **Rig A/B (b121 pace_home on vs b122 control, same build, 133/133/134, 2 full matches each):** 0 crowding deaths
  in either arm, so the rig never saturates its home sectors. Pacing reduced activity (match 2: 3,570 vs 4,431 deaths)
  and tick cost only because fewer ships flew. `pace_home` stays **off**; it is for local hosts with more than 48 pilots
  per side launching into one home sector.
