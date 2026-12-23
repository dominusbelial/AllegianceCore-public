# MA016: captions for voice lines

Base: `f15498edf`, branch `claude/MA016`. Nothing is committed; all changes are in the working tree.

## What a player gets

Options → Sound has a new row, **Voice Captions**. It is off, and the choice is saved with the player's other settings.

With it on, the text of a voice line shows while the line plays, with the speaker's name in front: "Longflight: Our base
in under attack. Request assistance." A red bar marks an urgent line. At most two captions show at once. They look for
free room near the lower middle of the screen and never cover the crosshair, warnings, chat, target data or training
prompts. They work in the Classic and Modern HUD and in the hangar.

**Expect few captions for now.** The text list has words for 293 of its 486 recordings, and nearly all of those are quick
chat, which the chat pane already shows. The brief asks not to show text twice, so such a caption appears only when the
chat pane does not show the line in full: it is filtered, has scrolled away, is cut short, or the player is in the hangar.
The lines that would gain most, the computer's warnings and the station, miner and match-timer lines, have no text in the
list. They get captions as soon as someone writes down what is said ([below](#what-still-needs-a-person)).

| | Classic | Modern |
|---|---|---|
| 1920x1080 | [flight](docs/reports/MA016_assets/flight-classic-1920x1080.png) | [flight](docs/reports/MA016_assets/flight-modern-1920x1080.png) |
| 800x480 | [flight](docs/reports/MA016_assets/flight-classic-800x480.png) | [flight](docs/reports/MA016_assets/flight-modern-800x480.png) |
| 800x480, everything on at once (test scene) | [crowded](docs/reports/MA016_assets/crowded-classic-800x480.png) | [crowded](docs/reports/MA016_assets/crowded-modern-800x480.png) |

[Hangar at 800x480](docs/reports/MA016_assets/hangar-800x480.png). The flight and hangar pictures come from the real game in
a real window, joined to a local server. I looked at every picture.

## Where voice lines pass through

There is no single place; there are two, both in `Audio/SoundManager.cs`, and both are covered:

1. **Everything except training slides**: quick chat, own-ship warnings, station events, the match timer and lines played
   by number. All become managed voices, and `ApplyVoiceBudget` decides each frame which ones play. The caption is
   reported there, after the decision, so a muted, dropped, refused or still-waiting line shows nothing. A line dropped
   halfway takes its caption with it.
2. **Training slides**: `PlaySlideSound` plays its recording directly. It reports the line itself, as "Training".

Native Allegiance has no captions. Its nearest behaviour is quick chat, which puts the text in the chat list and plays the
sound (`Allegiance/src/WinTrek/trekigc.cpp:4507-4545`). That stays as it was.

## Choices made

| Question | Choice |
|---|---|
| How long | 0.8 s plus 1 s per 14 characters, from 2 to 8 seconds, or until the recording ends if that is later. |
| Third line while two show | It waits up to 4 seconds for a place, then is skipped. |
| Urgent lines | Lines in native's top queue priority (20), attack and critical alarms, and "our base is under attack" and "inbound enemy" calls. An urgent line replaces a routine one at once; a routine line never replaces an urgent one. |
| Who speaks | The sender of the chat; "Station computer" for the announcer; "Training" for slides. If the client does not know, no name is shown. |
| Same words again from the same speaker | The caption stays longer instead of appearing twice. |
| No free room | The caption is not drawn. It never covers something else. |
| Wording | Exactly as in the list. "Our base **in** under attack" is the original game's own typing error. |

- **Data file.** `scripts/generate-voice-captions.py` writes `Content/voice-captions.json` from `docs/VOICE_LINES.md`. A
  test fails when they differ; `--check` does the same by hand, and `--silent` lists the lines without a caption.
- **The plan matches the code** here; nothing in it needed correcting.

## Where captions do not show

- In the VR eyes and the browser (both out of scope), the experimental Jet HUD, with the HUD hidden, while spectating or
  in the director's camera. The lobby and training slides show their own text.
- Panels a player opens draw over captions.
- The training missions' own `tm_*` recordings are not in the list. One slide asks for a sound, `droneReport4Duty`
  (`TrainingSlideData.cs:88`), that is not among the shipped files, so it looks silent already. I did not change it.

## Checks

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| Tool projects | all 233 build, 0 warnings (see note) |
| New tests, three times alone | 32 of 32 passed each time, none skipped |
| Pixel check: every HUD scene, 4 window sizes, both styles, plus HUD sizes 0.75 and 1.5 | no caption covers a HUD pixel |
| Real game in a window, 1920x1080 and 800x480 | passed |
| Captions match the list; voice list; glossary links; additions register | passed |
| Fast suite | **red**: 18,220 tests, 9 failed, and one test project crashed partway. All are known flakes, none in captions (see below) |

- **Tool projects.** `tools/build-tools.sh` was too slow beside the other task, so I stopped it after its first 92 projects
  and built the other 141 separately. 14 of those failed when built without their dependencies, and all 14 passed when
  built the normal way.
- **The pixel check** draws each scene with and without captions. In Modern at 800x480, 39 of 42 test captions found room;
  the other 3 were left out. All other sizes placed 42 of 42.
- **Live training lessons were not run.** The only change on that path is that a slide's voice line is reported to the
  captions, and only when they are on.
- **The publish guard was not run**, because it reads commits and there are none.
  I searched the changes for home paths, email addresses and private network addresses instead and found none.

### The fast suite

It ran once, beside another task's builds. All nine failures are in `docs/TEST_FLAKES.md` already.

| Test | Alone, three times |
|---|---|
| `P1091HudOverlapTests.Painted_mount_rows…`, 1920 Classic and Modern | fails 3 of 3, with exactly the picture signature the ledger records for this kind of machine. The match also shows captions leave the HUD unchanged when off. |
| `P1017BuyFlowLiveTests.Money_change_while_docked…` | passes 3 of 3 |
| `P974SessionOwnershipTests.Overall_deadline…` | passes 3 of 3 |
| `WarpTransitServerTests.ShipInsideWarp…` | passes 3 of 3 |
| `SideEliminationLiveTests.Destroying_last_restart…` | passes 3 of 3 |
| `P864dTeamLobbyClientListLiveTests.A_lobby_player_requests…` | passes 3 of 3 |
| `ChaffTests.Live_firing_mounted_probe…` | passes 3 of 3 |
| `AsteroidCombatLiveTests.Cross_side_missile…` | passes 3 of 3 |

`Allegiance.ClientCore.Tests` also crashed with "not connected" in a keep-alive thread, so 487 of its tests did not run. The
ledger lists this crash as an open problem tied to `P1104c_Collection_cost…`. I ran the whole project again without that
test: 2,719 passed, none failed. That test alone passed 3 of 3. Nine tests also went over the 10-second limit.

## What still needs a person

1. **Listen to the 187 recordings without text** and add the words to `docs/VOICE_LINES.md`, then run the generator. Start
   with the 75 `vo_sal_` lines: those are the computer's warnings.
2. **Choose the wording for six lines** that have more than one. They show nothing until then.
3. **Play a match with captions on** and judge the reading time and the place on screen. No person has done so yet.
4. **Review the seven new pictures** before a push.

### More than one wording (6)

| Recording | Wordings in the list |
|---|---|
| `vo_player_attack` | Attack enemy fighter / Attack enemy capital ship / Attack enemy base / Attack! |
| `vo_player_defend` | Defend fighter / Defend capital ship / Defend! |
| `vo_player_defendbase` | Defend base. / All pilots defend our base |
| `vo_player_follow` | Follow me! / Come along |
| `vo_player_meetatjump` | Goto aleph / Meet you at the jump point |
| `vo_player_needrescue` | Pickup lifepod / I need rescue. Help! |

### No text yet (187)

- **`vo_player_`** (1): `haveanartifact`
- **`vo_sal_`** (75): `artifact`, `autopilotdisengage`, `autopilotengage`, `bombersighted`, `booted`, `boundryexceeded`, `capitalsighted`, `cargofull`, `carrieratrisk`, `carrierattack`, `carrierdetected`, `chaffdepleted`, `clearedwall`, `cloakdisengage`, `cloakengage`, `commencescan`, `completeddev`, `completeddramatic`, `completedfabrication`, `completedmod`, `completedradical`, `contactsinrange`, `coremeltdown`, `crimsonsighted`, `dispenserempty`, `enemyjoiners`, `enemyleaves`, `enemytroops`, `enteredwall`, `hullcritical`, `ironsighted`, `lowenergy`, `madecommander`, `madeinvestor`, `mia`, `minercritical`, `minerpartial`, `missilesdepleted`, `missiletech`, `mustbeatstation`, `newequip`, `noammo`, `nofuel`, `noripcord`, `noturrets`, `playerboarded`, `playerwaiting`, `quit`, `recruitsarrived`, `redalert`, `reloading`, `reloadingammo`, `reloadingchaff`, `reloadingdispenser`, `reloadingfuel`, `reloadingmissiles`, `researchcomplete`, `ripcordaborted`, `rixsighted`, `sectorcrowded`, `sectorlost`, `sectorsecured`, `shieldsdown`, `shieldsoffline`, `shipcantripcord`, `shipisrepaired`, `shiptech`, `stationrisk`, `stationupgrade`, `teleportsighted`, `traitor`, `transportsighted`, `watchfire`, `welcomehome`, `weptech`
- **`vo_attack_`** (23): `expansion`, `expansionbuilder`, `garrison`, `garrisonbuilder`, `mine`, `minebuilder`, `miner`, `outpost`, `outpostbuilder`, `palisade`, `palisadebuilder`, `refinery`, `refinerybuilder`, `research`, `researchbuilder`, `shipyard`, `shipyardbuilder`, `supremecy`, `supremecybuilder`, `tactical`, `tacticalbuilder`, `teleport`, `teleportbuilder`
- **`vo_destroy_`** (25): `carrier`, `enemyexpansion`, `enemygarrison`, `enemymine`, `enemyoutpost`, `enemypalisade`, `enemyrefinery`, `enemyresearch`, `enemyshipyard`, `enemysupremecy`, `enemytactical`, `enemyteleport`, `expansion`, `garrison`, `mine`, `minebuilder`, `miner`, `outpost`, `palisade`, `refinery`, `research`, `shipyard`, `supremecy`, `tactical`, `teleport`
- **`vo_capture_`** (18): `enemyexpansion`, `enemygarrison`, `enemymine`, `enemyoutpost`, `enemypalisade`, `enemyresearch`, `enemyshipyard`, `enemysupremecy`, `enemytactical`, `expansion`, `garrison`, `mine`, `outpost`, `palisade`, `research`, `shipyard`, `supremecy`, `tactical`
- **`vo_critical_`** (1): `station`
- **`vo_builder_`** (15): `aintgonnawork`, `expansion`, `garrison`, `mine`, `nobuild`, `outpost`, `palisade`, `refinery`, `research`, `shipyard`, `supremecy`, `tactical`, `teleport`, `teleportenemy`, `teleportprobe`
- **`vo_cover_`** (1): `builder`
- **`vo_detect_`** (2): `builder`, `miner`
- **`vo_miner_`** (7): `cantdothat`, `dontgetpaid`, `enemyonscope`, `intransit`, `mining`, `underattack`, `yougotit`
- **`vo_request_`** (9): `buildercarbon`, `buildergeneric`, `builderhelium`, `buildersilicon`, `builderuranium`, `minefield`, `miner`, `special`, `tower`
- **`vo_secured_`** (3): `artifact`, `enemyflag`, `flag`
- **`vo_stolen_`** (2): `enemyflag`, `flag`
- **`vo_time_`** (5): `10min`, `15sec`, `1min`, `30sec`, `5min`
