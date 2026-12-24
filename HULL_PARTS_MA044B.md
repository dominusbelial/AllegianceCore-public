# MA044B: engine, weapon, body or unknown

**Date:** 2026-12-24 · **Base:** `d6e92b095`. Nothing is committed. Nothing in the game changes; this is a list, a tool and tests.

## Does the idea of MA-045 work for the whole game? No

**Collision parts cannot tell an engine hit from a weapon hit on most ships.** The stock core has 295 hulls a player can buy:

| | Hulls | Models |
| --- | ---: | ---: |
| All | 295 | 138 |
| **Only one collision part** | **253** | **113** |
| Several parts | 42 | 25 |
| With a clear engine part | 23 | 13 |
| With a clear weapon part | 18 | 10 |
| **With both** | **12** | **6** |
| With neither | 266 | 122 |

The 12 are the Fighter/Bomber, the Devastator, two Stealth Bombers, two Troop Transports, the Guardian and five of the Corvette and
Flagship family. Nearly every fighter, scout and interceptor is one single part.

**What could work instead: the contact point.** The log already knows where a hit landed. For 261 of the 295 hulls we also
know where the engines and guns are, and on 252 of them the two are at least a quarter of the ship's radius apart. MA-045 could ask "was the hit
close to an engine or a gun?" instead of "which part was hit?". I have not tried this. The other 34 hulls lack engine points, guns, or gun positions.

**For you to decide before MA-045:** use the contact point for all ships (my recommendation), or limit the prototype to the 12 hulls.

## The three ships

Hits are the shares from MA043's bot matches. Its raw log was not kept, so I used its table.

**Fighter/Bomber** (hull 162, `tffig`)

| Part | Place | Hits | By numbers | By eye | **Final** |
| --- | --- | ---: | --- | --- | --- |
| 0 | tail | 27.5% | engine | engine | **engine** |
| 1 | middle of the body | 0.9% | body | body | **body** |
| 2 | nose | 6.9% | weapon | body | **weapon** |
| 3 | left wing | 26.8% | body | body | **body** |
| 4 | right wing | 37.9% | body | body | **body** |

**Bomber** (hull 124, `bom400`)

| Part | Place | Hits | By numbers | By eye | **Final** |
| --- | --- | ---: | --- | --- | --- |
| 0 | rear half | 54.8% | unknown | engine | **unknown** |
| 1 | front half | 42.7% | unknown | body | **unknown** |
| 2 | right side pod | 2.4% | body | weapon | **body** |

**Devastator** (hull 144, `cap405`)

| Part | Place | Hits | By numbers | By eye | **Final** |
| --- | --- | ---: | --- | --- | --- |
| 0 | centre hull | 46.8% | body | body | **body** |
| 1 | gun under the centre | 0.0% | weapon | weapon | **weapon** |
| 2 | left side hull | 4.9% | engine | engine | **engine** |
| 3 | right side hull | 31.1% | engine | engine | **engine** |
| 4, 5 | upper right and left fin | 5.6%, 0.1% | body | body | **body** |
| 6, 7 | lower left and right fin | 0.0%, 1.6% | body | body | **body** |
| 8 | ridge on top | 10.0% | body | body | **body** |

`data/hull-parts/ma044-parts.json` holds the final list with each part's box, engine points, gun mounts and both mappings.

**Even good names are coarse.** Each engine part of the Devastator is a whole side hull, as long as the ship. A hit on its nose would count as an engine hit.

## The four differences

The mappings agree on 13 of 17 parts.

| Part | Settled as | Why |
| --- | --- | --- |
| Fighter/Bomber, nose | weapon | All three gun mounts lie inside it. The model shows no barrels, so the eye could not see them. The cockpit is in there too |
| Bomber, rear half | unknown | It holds both engine points and the lower turret |
| Bomber, front half | unknown | It is the main hull, but the nose gun and upper turret are in it |
| Bomber, side pod | body | It looks like a gun but is the cockpit: the file's cockpit point lies inside it, and no gun mount is near |

So the Bomber has no usable engine or weapon part, although it has three parts.

## Method

**By numbers** (`tools/hull-parts`, works for any hull). Distances are shares of the ship's radius.

1. An engine point or gun mount belongs to the closest part, if it is inside or within 5%.
2. It is doubtful at 5 to 10%, or when a second part is less than 2% further away. Beyond 10% it says nothing.
3. Only engine points: engine. Only guns: weapon. Neither: body. Both, or only doubtful ones: unknown.
4. A part with more than half of the ship's volume is never "engine" or "weapon". So a ship of one part is always unknown.
5. If the model has no engine point, no part is called body, because nobody knows where the engine is.

| Fact | Where it comes from |
| --- | --- |
| Engine points | Model frames with `thrust` in the name, where native draws the glow (`Allegiance/src/effect/thinggeo.cpp:1432`) |
| Gun mounts | The core's frame names, looked up in the collision file (`Allegiance/src/Igc/hullTypeIGC.cpp:89-136`) |
| Cockpit | Frame `cockpt` (`Allegiance/src/Igc/hullTypeIGC.cpp:80-81`) |
| Left and right | x negated on load (`Allegiance/src/_Utility/HitTest.cpp:715`, `:735-737`, `:797`). A test compares the boxes with the shape the server tests |
| Hulls a player can buy | Group id 0 or more (`Allegiance/src/WinTrek/load.cpp:1601-1606`) |

**The result hardly depends on the limits.** I halved and doubled the distances, tried margins of 0 and 4%, and set the main-hull limit to 40% and 66%.
Hulls with an engine part stay between 19 and 26, with a weapon part between 18 and 20, with both between 12 and 14.
On the three ships one name changes: at 66% the Bomber's front half becomes "weapon".

**By eye.** A separate agent got three pictures and the four names with a short meaning each. It was told to open nothing else, and it made
three file reads. The pictures had no engine or gun marks.

**How separate were they?** The eye mapping was finished before the rule ran on these ships. I set the limits from the other 135 models, but I had
read the eye's answer by then. Both mappers are also AI, not two people as the plan asks.

## Pictures

Columns: from above, right, behind; then from below, left, front. Upper two rows: the drawn ship. Lower two: the collision parts, with **white dots for
engine points and black dots for gun mounts**. The eye mapping saw them without the dots.

- ![Fighter/Bomber](docs/reports/MA044B_assets/fighter.png)
- ![Bomber](docs/reports/MA044B_assets/bomber.png)
- ![Devastator](docs/reports/MA044B_assets/capital.png)

## Good to know for MA-045

- **Guns without a place.** Four of the Devastator's five gun mounts and one of the Bomber's four have no frame in the collision file. Native puts
  them at the ship's centre (`Allegiance/src/Igc/hullTypeIGC.cpp:102`, `:132`). The rule leaves them out.
- **Some ships are drawn smaller than their collision shape**, in native too: the Devastator at 81%, the Fighter/Bomber at 90%, the Bomber at
  98%. I measured in the units the model was built in, where parts and drawing fit. Using the drawn glow positions changes one hull of the 42.
- **Missile racks** are not counted as weapons. The core lists them apart from the gun mounts.

## Files

- `tools/hull-parts/`: the rule and the tool. `-- 162 124 144` shows ships, `-- all` gives the totals above in about 10 seconds.
- `tools/ma043-hit-location-proof`: new command `six` for the pictures.
- `tests/Allegiance.Core.Tests/MA044BHullPartTests.cs`: 16 cases for the rule, the data file and the cockpit pod.
- Updated: the plan (MA-044 done, the finding in pillar P6), `GLOSSARY.md`, `docs/TEST_FLAKES.md`, a pointer in `HIT_LOCATION_LOG_MA043.md`.
- No row in `docs/PORT_ADDITIONS.md`: there is no new behaviour or option. The HUD is untouched.

## Gate

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 267 tool projects built, no warnings |
| New tests, three times alone | 16 of 16 each time |
| **One Fast suite** | **FAIL**: 3 of 20,458 failed, 9 not executed, 47 over the time limit on a busy machine. None is from this task |
| Glossary links, port additions, parity scorecard | pass |
| `scripts/publish-guard.sh` | not run: it reads commits only. A search for home paths, addresses and emails in the changed files finds nothing |

| Fast suite failure | Verdict |
| --- | --- |
| `P1091HudOverlapTests.Painted_mount_rows...`, 1920 Classic and Modern (2) | Known: same picture hashes as in `docs/TEST_FLAKES.md` |
| `SideEliminationLiveTests.Eliminating_side2...` | Known flake, in quarantine. Passes 3 of 3 alone |

I did not rerun the 47 slow tests. The sweep is recorded in `docs/TEST_FLAKES.md`.

## What still needs a person

1. The decision for MA-045 above: contact point, or only the 12 hulls.
2. A look at the four settled differences by someone who knows the ships.
