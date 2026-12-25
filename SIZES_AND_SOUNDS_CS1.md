# CS1: native sizes for classic shots and chaff, and the missing sounds

Three of the four sounds now play. The fourth, the turret at its stop, does not play in the original either, so it was not built.
Nothing is committed.

## What a player sees

| What | Before | Now | Who notices |
|---|---|---|---|
| Chaff | almost three times too large | the original's size | **everybody**, also with shot look A |
| Flag (the picture shown for it) | 1.4 times too large | the original's size | everybody |
| Round classic shots | almost three times too large | the original's size | only players with Weapon shots on `classic`, the browser and Android |
| Pulse Laser, classic | a hair-thin line, 30 times too thin | a proper red beam | the same players |
| Shot looks A and B, laser cannon looks | – | not one pixel changed | nobody |

Hits, damage, speed and the life of a chaff are unchanged; only the pictures changed.

![Classic shots of five weapons, old and new](docs/reports/CS1_assets/shots_old_new.jpg)

![Chaff at 60, 300 and 800 units: old, new, option a](docs/reports/CS1_assets/chaff_old_new.jpg)

**Chaff is now hard to see from far away.** At 500 to 800 units it is 4 to 5 pixels wide on a 1920x1080 screen. The original's size
stays the rule, and there is a new choice in Options, Visuals, row "Chaff" (`visuals.chaff.look`):

- `classic` (default): the original's picture and size.
- `a`: a small cloud of bright foil glints that tumble and fade. It is never larger than the old picture and is easier to see at 800 units.

4K pictures beside a fighter: [classic](docs/reports/CS1_assets/chaff_4k_native.jpg), [option a](docs/reports/CS1_assets/chaff_4k_option_a.jpg).

**Decision for the owner:** should `a` become the default? It is easier to see in the trailer, but it is not the original's look.

## What a player hears

| Moment | Sound | Who hears it |
|---|---|---|
| A station is being built | a deep hum at the building site, louder when you are near | everybody in that sector |
| Your cloak goes off in flight | "cloak disengaged" voice | the pilot, and gunners on that ship |
| Your side loses a miner, carrier or constructor | its own voice line; each constructor type has its own | your side only |
| Your side loses a tower or minefield layer | a short beep, as in the original | your side only |

- Docking, dying or leaving with the cloak on says nothing, as in the original.
- Gunners now also hear "cloak engaged" from the ship they sit on. They did not before; the original does this.
- **Ten constructors at once:** each site has one hum, which starts once and stops once. The mixer lets the loudest few world loops through:
  3 in the new mix, 8 in the classic one. At most the 16 nearest sites are followed.
- **200 against 200:** voices wait for each other and one that waits more than 10 seconds is dropped, so they do not pile up.
  Several beeps in the same moment become one. Losses of the other side are silent.
- This battle behaviour is checked by rules and tests, not by a real 400-player match.

Recordings, made by the client's own sound system in the new mix, are in `.scratch/CS1/sounds/` and are not for the commit:
`construction-hum.wav` (you fly away from the site after 3 seconds), `cloak-disengaged.wav`, `lost-miner.wav`, `lost-carrier.wav`,
`lost-outpost-constructor.wav`, `lost-layer-beep.wav`.

## Claims in the brief that were wrong

- **Turret at its stop.** `Igc/shipIGC.cpp:1672` is inside a block that is commented out (`:1651-1692`), and nothing else uses
  `turretLimitSound`. The original is silent there, so there is no fourth recording.
- **`docs/VOICE_LINES.md`** never said which lines are played; it lists files and texts. A note was added, no row was wrong.

## The rules, with the original's lines

| Picture | Rule | Native source |
|---|---|---|
| Round picture | reaches radius / √2 to each side (the port used 2 × radius) | `WinTrek/trekigc.cpp:1707-1716`, `engine/context.cpp:211-224` |
| Beam | radius long and width × radius wide, to each side | `engine/context.cpp:2322-2336` |
| Chaff | radius 1 to 5 in two seconds: 0.71 to 3.54 units (was 2 to 10) | `Igc/chaffigc.cpp:50,82-83` |
| Flag | radius 5: 3.54 units (was 5) | `Igc/treasureIGC.cpp:193` |
| Mines | already right, left alone | `effect/efgeo.cpp:75-84` |
| Probes, other pickups, missiles | drawn as models, left alone | – |

| Sound | Native source |
|---|---|
| Hum | `WinTrek/trekigc.cpp:1440-1442,694-724`, `sounddef.mdl:380` |
| Cloak | `Igc/shipIGC.cpp:1595-1615`, `WinTrek/trekigc.cpp:4975-4983` |
| Lost drones | `clintlib/appmsg.cpp:2857-2897` |

**One small difference is kept on purpose.** The original turns a beam edge-on when it crosses your view, so it vanishes. The port keeps it visible, as before.

## Other native sounds without a caller

None found. I compared all 146 live `PlaySoundEffect` and `PlayNotificationSound` calls with the port by sound name and parity row.
I did not re-check the exact condition of each call.

## Not done, or worth knowing

- **Browser:** it gets the new sizes, but none of these sounds and no "Chaff" row. It has no world sounds and no voice queue; it only plays clicks and chimes.
- **New game file:** `constructionsound.ogg` (18 KB) was copied from the artwork into `src/Allegiance.ClientCore.MonoGame/Content/Sounds/`,
  where the other game sounds are. It comes from the same MIT-licensed FreeAllegiance artwork. **Please confirm this before committing.**
- **Artwork manifest:** `packaging/generate-manifest.py` could not run, because the artwork folder on this machine is not a git checkout.
  The hum is already listed (`packaging/artwork-manifest.txt:690`).
- **Two builder names:** in about 13 old cores two station types share the builder name "Refinery". The one with the lower number gives the voice.
- `CREDITS.md` says 460 game sounds; there are 663 `.ogg` files.
- `Igc/buoyigc.cpp:39-48`: the original draws buoys in flight, the port does not.
- `SoundManager.PlayRockHitSound` has no caller; rock hits play through `PlayHitSound`.

Corrected documents: `docs/reports/P787B_SOUND_CALLBACK_CLOSURE.md`, `docs/reports/P735_PARITY_WAVE22.md`, `docs/P267_AMBIENT_EVENT_SOUNDS.md` and
parity rows SIM-0248, SIM-0345 and SIM-0434. New parity rows: EFX-0044 and EFX-0045.

## Checks

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| Shot and cannon looks A and B, before against after | 404 of 404 picture hashes equal |
| New tests and their neighbours, three times | 108 of 108 and 53 of 53, each time |
| All tools | 288 of 289 compile. `rs-flight-oracle` does not: it needs files that its `prepare.py` writes to `.scratch/rs-h56/`, which this worktree does not have. Compiled only, instead of `tools/build-tools.sh`, whose output (about 340 MB for each tool) would have filled the disk |
| Fast suite, once | 21,394 tests: 21,379 passed, 6 failed, 9 not run (see below) |
| Document checkers (parity, glossary, port additions, voice lines) | pass |
| `scripts/publish-guard.sh` | not run: it checks commits, and there are none. Searched the changes by hand for its patterns: no home path, email, private address or key |

The six failures of the fast suite:

- `P1098SkyTests.Sky_and_both_HUDs_match…` (3) and `P1091HudOverlapTests.Painted_mount_rows…` (2) are known. They give exactly the picture
  hashes that `docs/TEST_FLAKES.md` lists as failing without this work.
- `P591dMinefieldExportAudienceTests.Npc_layer_drone_minefield_reaches_same_side_seated_peer` ran out of steps (60,000). Alone it passed 5 of 5.
  The list has the same timeout for its sister test. It is a server test, and no server or Core code changed.

The suite also reports 66 tests over its time limit on this machine. None of them is new.

One old test changed its expectation: `OwnCloakUncloaks_NoEvent` is now `OwnCloakUncloaks_RecordsCloakDisengaged`, because of
`Igc/shipIGC.cpp:1606-1611`. Core and the server were not touched, so the P928 live goldens were not run. No bot match was needed.

## What needs a person with a screen and speakers

1. Fly past a building site: is the hum loud enough beside engines and guns, and not annoying?
2. Switch the cloak off, and lose a miner: are the voices clear and at the right moment? The recordings were measured, not listened to.
3. Drop chaff in a real fight with `classic` and with `a`: can you still see it as a cue?
4. The cost of look `a` on a real graphics card was not measured. It is one draw call for all chaff.
