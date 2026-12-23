# P1162: your own shots appear at the native moment

Base `9534cc923`, branch `claude/P1162`. Nothing is committed; all changes are in the working tree. On by default, no switch.

## What a player gets

- **Your screen now shows the shots you really fire.** A gun's first shot appears one burst after you press, where native
  draws it and about when the server fires it. Before, a shot appeared at once that did not exist.
- **No more volley after a pause.** Pressing again used to replay up to 10 old shots per frame, for several frames.
- **No more double shots from slow guns.** The invented first shot of a one-second gun was followed by the real one.
- **A quick tap shows its shot.** It appears one burst after the press, even though the trigger is already up.

Damage, ammo, energy and hits are unchanged: the server decides them and was already right. No server, message or core
data change, and no infection or Lance code.

### Does firing feel worse?

The first shot does appear later. **Which guns this touches matters:**

| Guns in the stock core | First shot after the press, before | After |
|---|---|---|
| 37 fast guns (Gat, Mini-Gun, Mini-AC, AutoCan, Vulcan, SkyRip, laser, ion, disruptor) | next frame | 67 to 100 ms |
| 16 (Sniper, Disruptor, Galvonic, Lancer, Stinger, Seismic, Utility) | next frame | 125 to 167 ms |
| 18 (SkyCap, EMP, Nanite, Hammer, Striker) | next frame | 250 to 300 ms |
| 2: PW A-B Omega 1 and 2 | next frame | 1.0 s |
| 1: EW A-B Can 3 | next frame | 1.25 s |
| 4: EW A-B Can 1 and 2, EW Hvy A-B Can 1 and 2 | next frame | 1.5 s |
| 3: EW Gauss Gun, EW A-BS Can, PE MassDriver | next frame | 2.0 s |
| 1: Rocket Targeting (its burst is 1,000 s) | next frame | never, as in native |

The delay is always the gun's own burst time, give or take a frame. The slow guns are where a player will notice. The
early shot they saw was never real, so aiming by it was misleading, but it was also the only sign that the press had
registered. I added no substitute cue, because native has none beyond the gun's activate sound.

For the exact figure of every gun: `p1162-own-shot-proof --list`. The full list is not in the repository because the brief
forbids tables exported from a stock core.

## Before and after

![Timeline of drawn and real shots](docs/reports/P1162_assets/shot-timeline.svg)

The real client in a real window (800x480, software GL), a real server at 20 updates per second, and the real fire key.
Drawn shots / shots the server fired:

| Gun | Connection | Before | After | First shot after each of 3 presses, before | After |
|---|---|---|---|---|---|
| PW Gat Gun 1 (0.1 s) | no added delay | 88 / 36 | 40 / 39 | 28, 27, 4 ms | 100, 125, 102 ms |
| | 150 ms round trip | 89 / 39 | 40 / 39 | 39, 0, 18 ms | 101, 91, 99 ms |
| | 150 ms each way | 93 / 38 | 40 / 39 | 40, 16, 16 ms | 99, 91, 97 ms |
| PW A-B Omega 1 (1 s) | no added delay | 8 / 5 | 6 / 5 | 39, 17, 23 ms | 1004, 1001, 1012 ms |
| | 150 ms round trip | 9 / 6 | 6 / 5 | 28, 1, 18 ms | 1033, 1008, 995 ms |
| | 150 ms each way | 10 / 6 | 6 / 6 | 32, 22, 16 ms | 980, 1000, 1007 ms |

"150 ms delay" can mean either, so I ran both. These are single runs. After the change no server copy was drawn as a
second shot in any of them. They predate the last small edit (see [Gate](#gate)); three of the six "after" runs repeated on
the final code gave 40 / 39, 6 / 6 and 6 / 6, again with no second copies.

**The remaining difference of one shot is native too.** The client tells the server about the trigger every 150 ms
(`Allegiance/src/Inc/Messages.h:226`, `Allegiance/src/clintlib/clintlib.cpp:1832`), so the two can disagree by a shot
around a release. A tap shorter than 150 ms can miss the server completely and still draw a shot.

Captures 50 ms after a press that follows a pause, and one burst later:

| | Before, 50 ms | After, 50 ms | After, one burst |
|---|---|---|---|
| 1920x1080, Classic | [five shots stacked](docs/reports/P1162_assets/before-1920-050ms.jpg) | [none yet](docs/reports/P1162_assets/after-1920-050ms.jpg) | [one shot](docs/reports/P1162_assets/after-1920-burst.jpg) |
| 800x480, Modern | [five shots stacked](docs/reports/P1162_assets/before-800-050ms.jpg) | [none yet](docs/reports/P1162_assets/after-800-050ms.jpg) | [one shot](docs/reports/P1162_assets/after-800-burst.jpg) |

I looked at all six. "0/0, NOT READY" in the weapon panel comes from the proof tool putting the gun on the ship directly.

## The native rule, checked in the source

| Rule | Native (`Allegiance/src/...`) |
|---|---|
| A press arms the gun, first shot one burst later | `Igc/weaponIGC.h:51-52`, `:103-115` |
| The trigger is read when the shot is due; released means one last shot, then disarm | `Igc/weaponIGC.cpp:157`, `:245`, `:326-327` |
| Never fire retroactively | `Igc/weaponIGC.cpp:153-155` |
| Out of energy or ammo: a held trigger stays armed | `Igc/weaponIGC.cpp:160`, `:170` |
| Changing the mount disarms | `Igc/weaponIGC.cpp:104-110` |
| The activate sound plays while the gun is armed | `WinTrek/trekigc.cpp:984-986` |

The port's server (`src/Allegiance.Core/Sim/Weapon.cs`) already follows the firing rules. Only the client's drawing did not.

## Choices I made

1. **Not a copy of `d63ad3170`.** It fixes both faults, but it drops the shot owed after a release, so a tap would show
   nothing until the server's copy arrived. Its rule that slow guns are drawn only from the server is Lance work and is
   not here.
2. **The clock runs every flight frame, trigger up or down.** Skipping those frames caused the volley.
3. **The server can be slightly ahead.** On a short connection its shot can arrive just before ours is due. Ours is then
   drawn on the next frame and the server's copy dropped. This part is the port's own: native clients get no such copy.
4. **The window for recognising the server's copy went from 400 to 600 ms.** The old figure left out the 150 ms between
   trigger updates. It only ever tests shots the server says are ours, so it cannot hide another ship's.
5. **The activate sound follows the armed gun.** Otherwise it would have started a burst late.
6. **Flying through an aleph keeps a held gun armed**, as the server does. Only the old sector's rounds are cleared.
7. **A gap of more than 0.5 s disarms** (docked, dead, or a long stall), so nothing left over fires on launch.

No row in `docs/PORT_ADDITIONS.md`: this restores native behaviour and adds no setting. The rules are in
`docs/parity/p1162-own-shot.csv`, `SIM-0132` cites the new test, and `GLOSSARY.md` has an entry. The Modern Allegiance plan
has no P1162 task; I followed `PLAN_V2.md`, and its claim about the code is right.

## Seams other tasks may rely on

- `OwnShotEcho.Update` must be called every flight frame, also with the trigger up.
- `OwnShotEcho.IsArmed(mount)` is native's `fActive()` for the own ship.
- P1158 (Lance): the client now predicts it like any gun, one burst after the press.

## Gate

- **Build:** `AllegianceCore.slnx` 0 warnings, 0 errors on the final code.
- **New tests, 3 times alone:** 26 of 26 each time. They include the comparison with the server's own weapon for every
  burst time in the installed core.
- **Fast suite, once:** 18,858 tests, 885 s, **FAIL**: 9 failed cases, 20 tests over the 10 s limit on a busy machine.
  - 4 cases of `P698FlightEffectsTests` were **caused by this task**: the fixture expected a round on the first update.
    Fixed; they are among the 26 above.
  - The other 5 are in `docs/TEST_FLAKES.md` already. `P467E2eGunDamageDevLiveTests`, `SpectatorFrameLiveTests` and
    `AddPartTests.Part_pickup_decline_recreates_treasure_at_current_position` passed 3 of 3 alone. The two
    `P1091HudOverlapTests` cases fail with the same picture hashes as before this task.
  - One of the 20 slow tests was my server comparison (21 s). It now does one gun per burst time and takes under a second.
- **Edited after the suite:** the two test fixes, plus keeping a held gun's clock through a sector change. I therefore
  ran the whole client test project again (7,890 cases). It failed the same two `P1091` cases and the ledgered
  `FO1FlareOcclusionAsyncTests.Refresh_rate_is_kept_when_the_gpu_is_fast`, which passed 3 of 3 alone. I did not repeat the
  full suite.
- **`tools/build-tools.sh`:** all 236 built, before those last edits; the proof tool was built and run again after them.
- **Not run:** the training Live lessons (`tools/run-training-tests.sh`). No training code changed, but trainees see their
  shots at the new moment. A held trigger through a real aleph is covered by a unit test only.

## What still needs a person

- **Fly the 1 to 2 second guns** and decide whether native's silent wait is acceptable.
- **Listen.** The proof ran without a sound device, so the shot and activate sounds are unheard.
- **A real internet connection.** The delay here was steady, with no loss or jitter.

Repeat the proof (`Xvfb` is enough):
`dotnet run --project tools/p1162-own-shot-proof -- --gun 215 --delay 75 --out shots.csv`
