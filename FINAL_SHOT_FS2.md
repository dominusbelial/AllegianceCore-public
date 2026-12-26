# FS2: the final shot for every event that ends a match

2026-12-26. Builds on FS1, which showed only the fall of a base. Not committed.

**Read this first.**

- Every end of a match that has something to see now gets its replay: a base destroyed, captured or built, the last kill of a deathmatch,
  the last life of a side, a flag or an artifact brought home. You see the ship explode, not only the moment before.
- **The result now waits for all of these.** `liveSettings.finalExplosionSeconds` (6 in a skirmish and in the shipped server files, 0 without
  the setting) held it back only for a destroyed base. Who wins, and when that is decided, is unchanged.
- The server's tape costs about 0.2 ms per tick with 200 against 200, and 41 MB with 400 ships in one battle.
- **Not tried by a person.** I looked at films from a machine without a screen or sound. The last section says what to try.

## Every way a match can end

`fsm` is `FedSrv/fsmission.cpp`, `fed` is `FedSrv/FedSrv.CPP`.

| What decides it | Who did it | Native | Replay |
|---|---|---|---|
| The last base of a side is destroyed | the pilot who fired | fsm:3698-3714 | yes |
| A base is destroyed and that completes conquest or territory | the pilot who fired | fsm:3581-3679 | yes |
| A base is captured: the last one, or conquest or territory | the pilot who docked | `FedSrv/fsship.cpp:686-691` | yes |
| A base is built and that completes conquest or territory | the builder | fed:11509-11515 | yes |
| The last kill of a deathmatch | the pilot who gets the kill | fsm:3749-3763, fed:11872-11880 | yes |
| The last life of a side's last pilot | the pilot who fired | fed:12068-12072 | yes |
| The deciding flag comes home | the carrier | fed:13149-13158, fsm:3883 | yes |
| A flag comes home whose owner has no base left for it | the carrier | fed:13906-13920 | yes |
| The deciding artifact comes home | the carrier | fsm:3890 | yes |
| Zombie mode: the last human is infected | the pilot who infects | port only | yes |
| The clock runs out, with a winner or a draw | nobody | fsm:2339 | no |
| The showcase's own deadline | nobody | port only | no |
| The technology that wins | the side | fed:11273-11279 | no |
| A side resigns by vote | the side | fsm:6154-6163 | no |
| Both sides agree on a draw | both | fsm:6190-6194 | no |
| The last player of a side leaves | the player | fsm:5378-5419 | no |
| The cheat `winwinwin` | – | fed:2967 | not in the port |

With three or more sides, a side that is beaten while others fight on is out at once, as in native. There is no replay, because the match goes on.

## What the player sees

- **A kill:** the shooter, the missile, then the ship that is hit, in slow motion, until its fireball has burnt out.
- **A capture, a flag, an artifact:** the ship flying in, then the base. A captured base changes sides in the picture.
- **A line under the title:** "Ann destroys Bob", "Ann captures the Garrison", "Ann brings the flag home".
- As before: any key skips it, `Ctrl+F1` hides the title, it works with both HUD styles, and not in VR or in the browser.
- The option "Final shot" is still **off** by default.

**A pilot often survives the last kill of a deathmatch**, because the ship is lost and the pilot ejects in a pod. The replay shows the ship.

## Design

1. **One description of the event.** The place in the server that decides a match says what it was: kind, who, to what, where
   (`FinalEvent.cs`). The first event of a match counts, also when two come in one tick. While the result waits, nothing can change it.
2. **`FINAL_EVENT(228)`** goes to every player directly before the result, never earlier.
3. **The tape** (`Server.FinalTape.cs`) runs before anyone knows which shot decides. Twice a second the server asks where the match can end now
   and keeps the last 12 seconds of those sectors only:
   - the sectors of a side's last base;
   - where a side is within 3 kills of the goal, or closer than it came in the last seconds, and has an enemy in reach;
   - where a deciding flag or artifact is carried;
   - where a side's last three pilots fly on their last life;
   - where one more base would win.

   It is at most 96 MB for each match. After the event it keeps only that sector.
4. **What a kill needs.** The replay runs about 4.5 s past the event, so the shipped 6 s are enough. With 0 s the tape ends with one picture that holds
   the explosion, and the client lets that explosion run to its end.
5. **Where the pictures come from.** Your own sector: your recording. Elsewhere: the server's tape, in a skirmish always, online with
   `finalTape`. With that setting off the server keeps nothing.

**Old and new together**

| | New server | Old server |
|---|---|---|
| **New client** | everything | a fallen base, as in FS1 |
| **Old client** | skips message 228; gets the old tape form, and only for a fallen base | as before |

## Two faults found in FS1, both fixed

- Other pilots' ships were invisible in a replay from the server's tape.
- The camera pointed beside the fireball when your own ship was the one that exploded.

## Proof

- **Tests:** every row of the table except the cheat, each replay row with and without the wait; two deciding events in one tick; the old tape and
  the old request; damaged messages; memory. 93 tests (the new ones and those next to them), each project's run three times alone, all pass. The
  nine live tests of match rotation, which are not in the fast tier, pass too.
- **Builds:** solution, each test project by itself, both browser clients, and every tool that uses the replay: 0 warnings, 0 errors.
  I did not run `tools/build-tools.sh` over all the other tools.
- **Fast suite:** 22,522 tests, 8 failed. All 8 are in `docs/TEST_FLAKES.md` with the same symptoms: five picture comparisons that
  also fail without this change, and three that pass alone (one of them six times, because it is about kills). 39 tests were over the time limit,
  none of them new. I stopped a first run in its opening minute to add three tests, so this is the only complete one.
- **Films:** 20, made with `tools/fs1-final-shot-proof`. I looked at the picture sheet of each; all show the event. They are in `/tmp/fs2-films/<name>/`
  (`sheet.png`, `final-shot.avi`), not in the tree. That folder does not outlive the machine's temporary files.

| Event | Own sector | Another sector | From a server |
|---|---|---|---|
| Kill | `kill-here`, `death-here` (your own ship) | `kill-elsewhere` | `kill-remote` |
| Last life | `lastlife-here` | `lastlife-notape` (no tape) | – |
| Capture | `capture-here`, `capture-classic` (Classic HUD) | `capture-elsewhere` | `capture-remote` |
| Base built | `built-here` | `built-elsewhere` | – |
| Flag | `flag-here` | `flag-elsewhere` | – |
| Artifact | `artifact-here` | `artifact-elsewhere` | – |
| Base destroyed | `base-here`, `base-leaves` (you leave the sector) | `base-elsewhere` | – |

`kill-hidden` has the title hidden. Some films were made before the last change of wording and say "captures Garrison" without "the".
Skipping with a key is FS1's code, unchanged, and is not in a film.

## Cost

**Memory, 400 ships in battle with 400 missiles and 1,600 shots in the air:** 41 MB, the same after 13 and after 30 seconds. The tape one client gets is
129 to 243 KB.

**Server time, 200 against 200:** `tools/p906-tick-order-proof`, 400 real clients in one battle in the recorded sector. The tool had only 100 against 100; I
added `--clients` and `--tape`, and without them it does what it did.

| | Tape off (3 runs) | Tape on (3 runs) |
|---|---|---|
| Mean tick | 27, 43, 46 ms | 35, 43, 45 ms |
| Slowest 5 % of ticks, from | 53, 83, 90 ms | 81, 82, 82 ms |
| Memory allocated per tick | 459 to 480 KB | 579 to 622 KB |

These tick times cannot show the cost: other work on the machine moves them more than the tape does. So I timed the tape's own step in the same
battle, in two more runs of 400 ticks: **0.17 and 0.18 ms on average, less than 1 % of a tick**; 95 % of the steps took under 0.3 ms, and the slowest single
one took 16 ms.

## What the brief says that is not quite so

- "Deathmatch kill … the ship that explodes": right for the ship, but the victim is usually alive in a pod.
- "The last ship of a side without lives": what counts is the pod. A pilot who ejects still has that life, so the replay shows the pod's end.
- "The four test projects the solution skips": here the solution file lists seven of them and none was left out. I still built each by itself.

## Known limits

- In another sector the sky can stay black for up to the first 2 seconds of the replay. FS1 has this too.
- A base built in another sector appears at once: the tape has no asteroid and no construction glow.
- With two games on one server whose sectors have the same numbers, an explosion of the other game may appear in the replay. FS1 has this too.

## What a person has to try

1. Switch on Options, Visuals, "Final shot". Play a skirmish deathmatch to its last kill, once beside it and once from another sector.
2. **Is the camera at the right distance** for a fighter, a bomber and a capital ship, and is the slow motion long enough?
3. **Is 6 seconds of waiting right after a flag or a capture?** There is no explosion to wait for. One setting covers all events now.
4. Skip the replay with a key, and listen to the sound. I could do neither here.
5. Online with `"finalTape": true`: two people in different sectors, and one of them with an older client.
