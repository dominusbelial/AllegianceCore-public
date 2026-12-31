# SD1: sound for battles of 200 ships

Base: `618eecc3a`, branch `claude/SD1`. Everything is uncommitted in the working tree.

**I cannot hear.** Everything below is what the numbers show. Whether it sounds good is for the owner to judge.
**Decided 2026-12-24:** the owner compared both in a replayed battle and chose the new mix. It is now the default on the desktop;
M, Alt+M and the Sound options still switch back to the old one, now called "classic". The text below was written before that.

## What a player hears

With the new mix on:

- **The game is quieter, and quiet moments are clearly quieter than fights.** Today a calm flight is only about 3 dB
  below the heaviest battle, and both are far over full scale. Now it is 12 dB below.
- **The rattle has a cause, and it is gone from the numbers.** Today about 250 sounds a second start in the heaviest
  moment, and 92 % of them are silenced after a single picture frame. The ear gets the first sixtieth of a second of
  the same few samples, over and over. The new mix decides before it starts a sound: 27 a second start, and none is
  silenced after one frame.
- **Near and important things keep their own sound.** The rest becomes a soft "distant battle" that comes from the
  direction of the fight and grows with it.
- **Shots at you, hits on you, your target, a missile at you, and big ships and stations blowing up come first.**
- **Every gun near you has its own weapon's sound.** Today you hear only their
  bolts in flight or, within 150 m, your own gun's sound.
- **The "new enemy in sight" tone no longer drones.** This is the steady tone near 480 and 820 Hz (measured: 489 and
  810 Hz, 2 seconds long). It played for every ship that came into view; at a sector jump, 123 played at once.
  Now one sounds immediately, and the next only after a pause of 3 to 15 seconds while ships keep coming.
- **Your own engine and cockpit hum are far below the guns.** They step back further when a voice, a warning, a hit on
  you or a big blast sounds.

For everybody, in both mixes:

- **Five volumes** in Options, Sound, Volumes: all, effects, own ship, voices and warnings, music. At 100 %, the
  default, nothing changes from today.
- **While watching a recording:** **M** switches the mix and shows its name, **R** plays the last 15 seconds again, and
  typing digits in the list sets the start second.
- **Alt+M** switches the mix anywhere, also in flight. So does the row "Sound mix" in the Sound options.

## How to compare

1. **In the game:** intro menu, "Watch a recording", select the match, type `268`, ENTER. Then M and R.
2. **As files:** `.scratch/sound/pairs/`, twelve WAVs, with `LISTEN.md` saying what to listen for.
   **Start with the volume low**: today's files are about 9 to 20 dB louder. `pairs/same-loudness/` has the same clips with
   today's turned down, to compare character without level.

The clips come from the owner's recording and are in a git-ignored folder. The 5v5 clip is a bot match I made.

## What the owner must decide by ear

1. **Should the new mix become the default?** It should not before you have listened. It also makes the game much quieter
   for everybody, so players will have to turn up their speakers once.
2. **Is the distant battle a battle or just noise?** One number, `CrowdDb`.
3. **Is the own ship too quiet now?** `EngineDb`, `HumDb`, `BoostDb`.
4. **Is one "new enemy" tone enough when many arrive?** `ContactCueGate`.
5. **Are near guns too sparse or too busy?** `Cap`, `SameGunGap`, `NearRadius`.
6. **Is a hull hit clear enough?** It is the weakest cue in the new mix (table below).
7. **Is 40 ms more delay noticeable on your own gun?** The new mix buffers four blocks of 10 ms.

All these numbers are at the top of `src/Allegiance.ClientCore.Game/Audio/BattleMix.cs`.

## Design

| Part | What it does |
|---|---|
| Decide first | A sound gets its own voice if it concerns the pilot or is near. "Near" is 6 km in a small fight and shrinks to 900 m at 60 events a second, so small fights keep all their sounds |
| Distant battle | Everything else, gathered into two kinds (fire, blasts) and six directions. Twice the shots make it 2 dB louder. All cells together never exceed one at full level |
| Shortest gaps | Same wave 90 ms, hits on me 70 ms, one ship's gun 70 ms, warnings 250 ms |
| No equal repeats | Pitch varies by about a semitone and level by 1.5 dB |
| No cuts | A voice that must leave fades over 120 ms |
| Distance | Highs fade with distance: open to 200 m, about 5 kHz at 1.2 km |
| Stepping back | While a voice or warning sounds: own ship -10 dB, distant battle and music -7 dB, other effects -4 dB |
| Limiter | Two of them, looking 5 ms ahead. The first holds everything but voices at -6 dBFS, the second holds the sum at -1 dBFS |

**Loudness targets:** quiet flight about -30 LUFS, the heaviest battle about -16 LUFS, no peak over -1 dBFS. Games
commonly aim near -24 LUFS on average (from memory, not looked up); a battle game needs room above and below that.

**Why it cannot clip:** the gain at any sample is an average of values that are each small enough for that sample. The
proof is in the comment on `PeakLimiter`, and a test feeds it extreme signals.

**Voices and warnings are never turned down by the mix.** One exception you should know: the final limiter acts on the
sum, so in the loudest instants it lowers voices together with everything else. The most measured was 4.9 dB, in the
missile clip. Today the sound card clips at that point.

**Native** plays one sound per event too. Its comment at `Allegiance/src/WinTrek/trekigc.cpp:2087-2094` already asks for
a limit on the new-ship sound. It turns effects down 8 dB and voices 13 dB by default (`WinTrek/WinTrek.cpp:2926-2929`)
and the cockpit hum another 15 dB (`sounddef.mdl:1012`). The port plays all three at full level, which is part of why it is so loud.

## Numbers

Recording `battle4.alrec` (50v50v50v50), played by the real client, with OpenAL's output written to a file. Each clip is
15 seconds. Loudness in LUFS, the rest in dBFS; above 0 is over full scale, which a sound card cuts off.

| Moment (second) | Mix | Loudness | Peak | Below 120 Hz | 120 Hz to 2 kHz | Above 2 kHz |
|---|---|---|---|---|---|---|
| Quiet flight (50) | today | -8.7 | +3.8 | -6.3 | -15.7 | -41.3 |
| | **new** | **-28.4** | **-14.6** | -31.6 | -29.5 | -45.5 |
| First contact (134) | today | -5.8 | +19.1 | -6.2 | -8.1 | -25.6 |
| | **new** | **-16.0** | **-1.0** | -24.9 | -18.1 | -37.8 |
| Heaviest (268) | today | -5.3 | +9.7 | -5.3 | -9.7 | -17.5 |
| | **new** | **-16.1** | **-1.0** | -19.5 | -17.7 | -27.9 |
| Missile in a crowd (326) | today | -4.1 | +9.7 | -5.6 | -7.6 | -16.1 |
| | **new** | **-13.3** | **-1.0** | -16.8 | -16.4 | -24.8 |
| Far from the fight (228) | today | -1.5 | +31.6 | -5.7 | -2.4 | -21.1 |
| | **new** | **-16.1** | **-1.0** | -25.4 | -18.7 | -30.8 |
| Small 5v5 (134) | today | -5.0 | +9.3 | -5.0 | -10.3 | -16.7 |
| | **new** | **-17.1** | **-1.7** | -23.3 | -20.8 | -26.6 |

- "Far from the fight" is as loud as the battle in the new mix because of voices. The distant fight alone is about
  -25 to -28 LUFS.
- Today's peaks at first contact and far away vary between runs (+17 to +35), depending on how many contact tones start
  in the same instant.
- The missile clip is 3 dB over the battle target: the pilot is hit and shot down in it.

### Starts and cuts per second

| Moment | Mix | Asked for | Started | Silenced after one frame | Cut later | Merged |
|---|---|---|---|---|---|---|
| First contact | today | 194 | 194 | 186 | 6 | 0 |
| | new | 246 | 9 | 0 | 0 | 91 |
| Heaviest | today | 253 | 253 | 234 | 27 | 0 |
| | new | 351 | 27 | 0 | 4 (faded) | 180 |
| Missile | today | 193 | 193 | 155 | 48 | 0 |
| | new | 283 | 28 | 0 | 11 (faded) | 129 |
| Far | today | 166 | 166 | 149 | 18 | 0 |
| | new | 245 | 9 | 0 | 1 (faded) | 109 |
| Small 5v5 | today | 28 | 28 | 11 | 17 | 0 |
| | new | 24 | 11 | 0 | 3 (faded) | 9 |

In the heaviest moment today, bolts in flight are 163 of the starts (159 silenced at once) and hits on others 82 (74).
The new mix asks for more because others' guns now count. Bolts without a voice of their own feed the distant battle and
are not in "merged".

### Can the important sounds be heard?

How far each stands out of the battle around it, in dB, in the frequency band where it stands out most. First number:
half of the time; second: in the loudest tenth. Below 0, the battle is louder.

| Sound | Heaviest, today | Heaviest, new | Missile, today | Missile, new |
|---|---|---|---|---|
| Missile warning | 1.9 / -1.7 | **11.6 / 7.2** | -0.2 / -1.7 | **9.1 / 5.2** |
| Lock on the target | 4.1 / 0.4 | **13.6 / 9.3** | 1.9 / 0.2 | **11.3 / 7.9** |
| Voice ("shields offline") | 8.4 / 1.2 | **18.6 / 9.4** | 5.2 / 3.7 | **14.6 / 6.8** |
| New enemy in sight | 4.6 / -2.4 | **15.0 / 3.8** | 1.0 / -2.8 | **11.9 / 4.1** |
| Hit on my shield | 0.8 / -1.7 | **8.7 / 4.8** | -0.4 / -2.2 | **5.4 / -2.7** |
| Hit on my hull | -4.5 / -8.9 | **4.8 / -4.4** | -7.3 / -9.1 | **2.3 / -5.5** |
| Enemy gun at 300 m | -5.7 / -7.6 | **2.2 / -2.7** | -7.6 / -9.7 | **-0.3 / -8.2** |

This is calculated by comparing levels, not a hearing test. Everything improves, but in the loudest tenth a hull hit and
an enemy gun at 300 m still go under. Direction (left, right) and distance use the same model as today.

## Cost

Processor time of the game thread for sound, and memory allocated by it, per frame at 60 frames a second:

| Moment | Time today | Time new | Allocated today | Allocated new |
|---|---|---|---|---|
| Quiet flight | 180 µs | 89 µs | 16.7 kB | 6.6 kB |
| First contact | 480 µs | 267 µs | 67.4 kB | 40.0 kB |
| Heaviest | 369 µs | 438 µs | 95.1 kB | 62.0 kB |
| Missile | 253 µs | 173 µs | 63.6 kB | 33.9 kB |
| Far | 259 µs | 191 µs | 74.1 kB | 42.7 kB |
| Small 5v5 | 91 µs | 154 µs | 20.3 kB | 9.3 kB |

- **No allocation per frame is added**; it falls in all six moments. What remains was there before.
- **The new mix also has its own thread:** 0.8 to 5.3 % of one core. A test mixes 300 voices without allocating.
- **The times are one run each on a busy machine** (load 20 to 27 on 16 cores), so differences of some 100 µs mean little.
  The timer was temporary and has been removed. It leaves out the few own-ship loops.
- **Possible dropouts:** in that run the mixer came late 1 to 2 times in three of the six new clips, each a short gap
  in the sound. The count is per program run, not per clip. The other three had none. Try it on a normal machine.

## In a recording

Going back means playing silently from the start: **0.4 to 0.7 seconds at minute 6**; a start at second 142 takes 0.8 seconds.
The replay mutes itself while paused or at another speed, and this no longer touches the saved volumes (checked).

The engine, afterburner, own shots, hits on you and warnings now play in a recording. Before, own shots played the
wrong sound, and the afterburner, ship warnings, countdown and match-end sounds were missing. **What still differs from flight:**

- Own guns play one sound per round. The burst loop and the switch-on sound of some weapons are missing.
- The turret's turning loop, menu clicks, and the sounds of choosing a target are missing. They were never recorded.
- The recording does not know your target, so hits on it are not favoured.
- The afterburner follows the server's value, not your own ship's simulation, so its ramp is slightly coarser.
- While docked you see and hear the outside, as before.

## Other versions of the game

| | New mix | Volumes |
|---|---|---|
| Desktop | yes | yes |
| Android, Quest, iOS | no: today's mix, no row or key | yes. Not built or tried here |
| Browser | no | no: it only plays its menu click through this code |

## Checks

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| Tool projects | all 280 built, 0 warnings, 0 errors. `tools/build-tools.sh` did 102; I then built the other 178 in one build, because the script would have taken much longer on the busy machine |
| New and changed tests, 3 times alone | 84 of 84 each time. After the last two fixes I ran the 44 desktop ones again, 3 times, with the help, key and afterburner tests: all pass |
| Real window, 960x540, Classic and Modern | all 20 checks each: volumes by keys, mouse and wheel, saving, start second, M, R, Alt+M, pause |
| Fast suite, once | 20,876 passed, 6 failed, 9 not executed; details below |
| Glossary and port-additions checks | pass |
| `scripts/publish-guard.sh` | not usable: it only reads commits. I searched the changed files for home paths, names and emails by hand: none |
| Gamepad | **not tried with a real one**; the code uses the same input as the intro menu |
| Real sound card | **not tried** |

**The six failures of the fast suite.** The suite ran before the last two fixes and was not repeated; the failed tests were.

| Test | In the suite | Since then |
|---|---|---|
| `P1003BoosterSoundGateTests.Production_call_site_passes_mounted_state_and_real_power` | **mine**: I had changed the live afterburner line | fixed, the live line is as it was; passes 3 of 3 |
| `HelpOverlayTests.ControlsPage_fits_with_two_rows_of_headroom` (720p) | **mine**: the Alt+M row made the text too small | fixed, the row moved to the "System" group; passes 3 of 3 |
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct`, Classic and Modern | known picture mismatch, same hashes as in `docs/TEST_FLAKES.md` | still fail |
| `SideEliminationLiveTests.Eliminating_side2_sends_side_only_gameover_to_it_alone` | known flake, quarantined | see below |
| `LiveCombatScoringTests.Real_two_peer_kill_updates_both_player_scores` | known flake, in the ledger | see below |

The last two are server tests that play no sound. I ran them together six times: five runs passed, and in one of them one of the two
failed. I did not note which. 64 tests were over the suite's time limit on the busy machine; one was mine (20.7 s), and I have shortened it.

`SD1_BRIEF.md` is untracked and must not be committed (the publish guard refuses briefs).

## Found on the way, not changed

- In the options menu, some letter keys (S, G) act on the highlighted row instead of their own.
- On the Sound page, M switches the music twice, so nothing happens.
- In today's mix, any shot fired within 150 m of you counts as your own and plays your gun at full level.
- The plan's P7 line about the voice limit was right but incomplete; I added that it acts one frame late.

## The burst at a launch, classic mix (2026-12-31)

At the launch every friend near the base came into sight in one frame, and the classic mix started `newtargetenemy` once for each: one wave many
times on the same sample. In two recordings of large skirmishes the sound stood at full scale (-1 dB) for 0.45 s after -35 dB. The classic mix now
starts the same signal once a frame. Loops of the world (rocks, alephs, stations, probes, construction) start silent and get their volume from the
voice budget in the next frame; before, all rocks of a sector sounded for the first frame, because the budget had already run.

One launch with 25 pilots a side, sound written to a file: first 0.2 s -5.2 dB before, -10.0 dB after; the signal's gain 1.10 before, 0.55 after.
