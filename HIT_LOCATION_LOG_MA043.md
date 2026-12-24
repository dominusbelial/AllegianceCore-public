# MA043 — hit-location log

## What a player gets

Nothing to see. No message, no sound, no change in damage. The C# server can now write down, for every hit on
a ship, which piece of the ship was touched. It is off unless a developer turns it on. We need these numbers
before deciding whether damage to separate parts (engines, weapons) makes sense.

## The short answers

- **Do the parts match recognisable places? Yes, on the ships that have several.** On the three hulls below,
  every part is a place you can point at: a wing, the nose, the tail, a side pod.
- **But most ships have only one part.** 371 of the 447 hull types in the core (`PCore001.igc`), nearly all
  fighters, scouts and interceptors. For those the part number says nothing. The log therefore also keeps the
  **contact point** in the ship's own frame, which works for every hull.
- **The port's collision hulls were mirrored left to right** when this was measured. P1171 fixed it
  (`COLLISION_MIRROR_P1171.md`). The part numbers are the same, but **left and right swap**: the tables below
  now name the side each part is really on. A log written before P1171 has the sign of x in `at` reversed.

## How to use it

In `server.json`:

```json
"hitLocationLog": "logs/hits.jsonl"
```

Then:

```
tools/hit-location-table.py logs/hits.jsonl --zones
```

One line per hit:

```json
{"tick":1908,"time":95.45,"ship":8113,"hull":"Fighter/Bomber","hullId":162,"model":"tffig","parts":5,"attacker":8108,
 "source":"gun","weapon":"PW Mini-Gun 1","weaponId":120,"place":"part","part":3,"at":[6.3,-2.501,-8.542],
 "damage":4.4,"took":"hull","shieldDamage":0,"hullDamage":4.4}
```

`place` is where the hit landed; `took` is what paid for it. `at` is x right, y up, z back (the nose is -z).
`damage` is the damage that came in; `hullDamage` is what the hull lost after shield and armour.

| `place` | When | Part and point |
| --- | --- | --- |
| `part` | The hit touched the hull | yes |
| `shield` | A shield was up when the hit landed | never |
| `blast` | Area damage | never; a blast has a centre, not a contact point |
| `whole` | The ship has no collision file | point on the bounding sphere, no part |
| `none` | Nothing touched it (mines, sector edge, crowding, scripted), or a round reached a pod through the ship it just left | never |

**A hit that breaks the shield and reaches the hull in one step says `shield`**, with `took: "shield+hull"` and
the hull damage. Native tests a raised shield as an ellipse and goes back to the hull shape only once the shield is
down (`Allegiance/src/Igc/shieldIGC.h:126-147`), so such a hit has no hull part there either. A shield that is
already down stops nothing, and the hit is a normal `part`.

## Every path that damages a ship

| Path | Native | Logged as |
| --- | --- | --- |
| Gun round, direct | `Allegiance/src/Igc/projectileIGC.cpp:185` | `gun`, part or shield |
| Missile, direct | `Allegiance/src/Igc/missileigc.cpp:473` | `missile`, part or shield |
| Blast (rounds, missiles, warp bombs, chain explosions) | `Allegiance/src/Igc/clusterIGC.cpp:431` | `blast` |
| Minefield | `Allegiance/src/Igc/shipIGC.cpp:702` | `mine`, none |
| Ship against station | `Allegiance/src/Igc/shipIGC.cpp:807` | `collision`, part or shield |
| Ship against asteroid | `Allegiance/src/Igc/shipIGC.cpp:977` | `collision`, part or shield |
| Ship against ship (one line each) | `Allegiance/src/Igc/shipIGC.cpp:1172`, `:1181` | `collision`, part or shield |
| Outside the sector edge | `Allegiance/src/Igc/shipIGC.cpp:368-405` | `outOfBounds`, none |
| Crowded sector | `Allegiance/src/Igc/shipIGC.cpp:408-423` | `crowding`, none |
| Scripted damage in training | port training host | not logged: single player never opens the log |

Mines, the sector edge and crowding hurt a ship every tick, so each writes a line per ship per tick.

Not logged: repairs, friendly fire that is switched off, and ways to lose a ship without damage (a pod out of
oxygen, leaving, an admin, a constructor or layer that is used up).

## Results from bot matches

Two local matches of four minutes with real bots over the network: 4,002 hits (seed 43) and 5,083 hits (seed 44),
no lines dropped. Bots are timed by the real clock, so the same seed does not give the same numbers twice. The full
output is in `docs/reports/MA043_assets/tables.txt`.

**Small: Fighter/Bomber** (`tffig`, length 18.7): 1,692 hits, 904 on a part

| Part | Place | Hits | Share | Average damage |
| --- | --- | ---: | ---: | ---: |
| 0 | tail | 249 | 27.5% | 10.9 |
| 1 | middle of the body | 8 | 0.9% | 4.6 |
| 2 | nose | 62 | 6.9% | 6.6 |
| 3 | left wing | 242 | 26.8% | 20.9 |
| 4 | right wing | 343 | 37.9% | 9.5 |

**Medium: Bomber** (`bom400`, length 32): 2,527 hits, 1,727 on a part

| Part | Place | Hits | Share | Average damage |
| --- | --- | ---: | ---: | ---: |
| 0 | rear half | 947 | 54.8% | 7.2 |
| 1 | front half | 738 | 42.7% | 11.0 |
| 2 | right side pod | 42 | 2.4% | 15.0 |

**Large: Devastator** (`cap405`, length 225): 4,037 hits, 1,095 on a part

| Part | Place | Hits | Share | Average damage |
| --- | --- | ---: | ---: | ---: |
| 0 | centre hull | 512 | 46.8% | 5.8 |
| 1 | gun under the centre | 0 | 0.0% | - |
| 2 | left side hull | 54 | 4.9% | 22.0 |
| 3 | right side hull | 340 | 31.1% | 5.8 |
| 4 | upper right fin | 61 | 5.6% | 8.2 |
| 5 | upper left fin | 1 | 0.1% | 110.0 |
| 6 | lower left fin | 0 | 0.0% | - |
| 7 | lower right fin | 17 | 1.6% | 4.4 |
| 8 | ridge on top | 110 | 10.0% | 4.5 |

The place names are my reading of the picture. P1171 corrected left and right. The hits themselves were made
against the mirrored hulls, so the shares per side are not those of the game today. The Devastator's shares lean on a few long attacks from one side, so do not balance anything on them.

![Coloured parts](docs/reports/MA043_assets/parts.png)

Per ship, two rows: Fighter/Bomber, Bomber, Devastator. Views: from above with the nose up, from the right, from
behind. Upper row: the drawn ship, coloured by nearest part, with the logged hits as white dots (dots on the far
side are drawn too). Lower row: the parts the server tested then, mirrored, over a faint ship. The corrected
picture is `docs/reports/P1171_assets/parts.png`.

### For MA-044

**Done since:** the parts of these three ships are named engine, weapon, body or unknown in `HULL_PARTS_MA044B.md`.

- The parts are good enough to name on ships like these three. "Tail" is not "engine", though: the collision file
  has no engine marks, and one part holds the engine and the hull around it.
- "One fighter" needs care: almost every fighter has a single part. The Fighter/Bomber is an exception.
- For the single-part ships, naming has to start from the contact point (rear third, wing tips). The point is logged.
- The mirroring is settled (P1171): "left" and "right" have swapped for every part number since the first version of this report.

## Found on the way

**The collision hull was mirrored left to right (fixed by P1171).** Native negates x for each hull centre and vertex when
it loads the file (`Allegiance/src/_Utility/HitTest.cpp:715`, `:735-737`). The port kept the file's x in
`src/Allegiance.Core/Collision/Collider.cs`, although it did flip the gun mounts and docking bays. The Bomber shows it:
its side pod is drawn on the right, and the dots of real hits hang in empty space on the left.

I compared 179 ship models with their drawn mesh. Mirroring like native fits better on 37, worse on none, and makes no
difference on the rest (`docs/reports/MA043_assets/mirror.txt`). The largest gap is 7% of the ship's radius. Stations
and asteroids go through the same code; P1171 measured them too, and they were worse off.

**The plan** did not mention either point. I added both to pillar P6 in `docs/plans/MODERN_ALLEGIANCE_PLAN.md`.

## Choices

- **One option, a file path.** Empty means off. JSON lines, so a cut-off log is still readable.
- **The tick never waits for the disk.** The line is built in the tick and written by a background task. The file
  stops at 256 MB, and dropped lines are counted at shutdown.
- **No names or addresses in the log**, only ship ids.
- **The contact point is computed only when the log is on**, from the bodies the collision step already used.
- **The Rust server refuses the option.** Its config check compares every C# setting with a ledger, so I added the
  ledger row and regenerated the 78 fixtures with the repo's own tool. Each gained this one field.
- **Classic and Modern:** nothing on the HUD, so there are no game window captures.

## Gate

SDK 10.0.405, shared machine under heavy load from another task.

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 233 projects built. A first run was cut off by my own time limit at project 81; I ran it again from the start |
| New tests (`MA043HitLocationTests`, 22 cases), alone | 22 of 22, three times |
| Live goldens `P928AllocationTests`, `RSH04StateHashTests`, `RSH05ReplayTests` | 17 of 17, three times |
| Table script tests | 2 of 2 |
| Config check (`tools/rs-oracle/config/check.py`) | 109 fixtures match |
| Glossary and port-additions checks | pass |
| One Fast suite | **FAIL**: 18,695 cases, 7 failed, 7 not run; 18 slow-test warnings |

**Log on and off give the same game.** Three of the new cases prove it:

- A 500-tick fight with guns, collisions and kills gives the same state, event order, random draws and damage. It is
  run in two variants, and unrounded values are compared as well.
- A 32-tick server run gives the same tick hashes and the same packets.

With the log off, 1,000 passes through the hit path allocate 0 bytes.

**The seven Fast failures:**

- `P1091HudOverlapTests`, 1920 Classic and Modern: known image mismatch, same hashes as in the ledger. Not rerun.
- Five network tests failed under load and passed three of three alone. Four are in the ledger (`P590PodRescueTests`,
  `SideEliminationLiveTests`, `WarpTransitServerTests`, `KillShipLiveTests`).
- The fifth is **new**: `P974ClientConnectTests.Shutdown_during_connect_rejects_a_late_real_socket_before_starting_workers`
  timed out. This task does not touch connection code. All are recorded in `docs/TEST_FLAKES.md`.

**Not run:** the Rust tests, because this machine has no Rust toolchain. CI should confirm the regenerated fixtures.

**SDK:** `global.json` asks for 10.0.405, and `~/.dotnet` only has 10.0.404. I used the official 10.0.405 from a
temporary folder and changed neither.

## What still needs a person

1. ~~Decide on the mirrored collision hulls.~~ Done in P1171.
2. **Check the place names** in the three tables. MA-044 asks for two people.
3. **Decide what part damage means for single-part ships** before MA-045, or limit the prototype to hulls with several.
