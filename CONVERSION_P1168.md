# P1168: a full meter puts the pilot in the hive

2026-12-23. Off by default. Server only; nothing is committed.

## What a player gets

**In a normal game: nothing changes.**

**In a zombie game**, when Lances have filled your infection meter:

- Your ship explodes and you eject, as in any kill. The attacker's side gets the kill.
- You are then in the hive, docked in a pod at one of its stations. You can buy a ship, launch and shoot your old teammates.
- Everybody reads one line: "ROOKIE was infected and has joined Hive."
- You keep your match score. Your money goes to the side you left.
- If you led your team, a teammate takes over. You do not take over the hive.
- If you had a gunner, they get their own pod and stay on their side.
- If the hive has no station left that can restart pilots, or is full, you lose the ship but stay on your side, in a pod.
- Bots lose their ship and stay on their side.

If you are killed in the same tick in which the meter fills, it counts as an ordinary kill and you stay on your side.

| Teammate's view, Modern, 1920x1080 | Classic, 1024x768 | The converted pilot, docked in the hive |
|---|---|---|
| ![](docs/reports/P1168_assets/teammate-view-modern-1920x1080.png) | ![](docs/reports/P1168_assets/teammate-view-classic-1024x768.png) | ![](docs/reports/P1168_assets/pilot-docked-in-hive-1024x768.png) |

The pictures come from the real client in a real window with software GL. A small throwaway server set up the scene and applied the infecting hit.

## Needs a person

1. **Solo play ends at conversion.** Converting the last human empties their side, so the hive wins at once, as native does. The plan
   recommends that solo play carries on (decision 5), and you put that decision off until the first playable has been flown. A solo test
   flight will run into it. Connected bots on the old side keep the match going; server drones do not.
2. **An upgraded Lance would not infect.** The meter goes by part number. If a shop sells a successor of the Lance, its number must be in
   `infectingPartIds` too. In my test the stock shop did exactly this. P1157 should check it for part 1010.
3. **Any side holding a Lance infects.** I did not limit it to one race. If a human can salvage a Lance, they can convert hive pilots.
4. **A human with a bot-like name is not converted**, until bots log in as bots (P1156). The names are in `playLog.botNames`.
5. **Every player needs the server's core file.** The client refuses to join without it, so the crystal pack must include it.
6. **Two bugs in stock games**, which I left alone because stock must not change:
   - The client hides server notices sent to everybody during a match, by default. Native hides only lines sent by a ship
     (`Allegiance/src/WinTrek/trekigc.cpp:4481-4498`).
   - In an ordinary kill, a gunner stays attached to the pilot's pod. Native gives each gunner a pod
     (`Allegiance/src/FedSrv/FedSrv.CPP:11678-11684`).
7. **Fly it.** No two people have played this against each other yet.

## Choices I made

- **Score kept, money rule kept**, as the brief asks. The kill bonus still resets, as in any change of side.
- **Kill credit follows native:** it goes to whoever did the most damage (`FedSrv.CPP:11645-11654`), who may not be the one whose Lance filled the meter.
- **The blast is sent by the server.** Clients draw an ejection's blast one frame later, and by then this pod has left the sector. If a frame
  falls exactly in between, a client may draw two.
- **The chat line goes to each pilot separately**, because of the first bug above. My first version was sent to everybody; the packet tests
  passed, but the captures showed nobody would have seen it.
- **Gunners get native's behaviour on this path only**, for the same stock reason.
- **Team balance does not stop an infection.** Only `maxPlayersPerTeam` does.

**What the two sides learn:** the old side is not told which hive station the pilot is in. The pilot loses the old side's chat, orders,
waypoint and map, and sees what the hive finds later. Teammates also see the existing line "is switching sides".

## Seams I rely on

| Seam | From |
|---|---|
| `InfectionFilled` and `InfectionFull` in `Server.Infection.cs` | P1166. I act right after the event |
| `KillShipEvent`, `EjectSurvivor` | the ordinary kill path |
| `TryJoinSideCore`, `DockSideJoiner` | the ordinary change of side, with a new `converting` switch |

- **For P1170:** the pilot's own line can hang on `ConvertPilot` in `Server.Conversion.cs`. The hangar screen in the picture shows no chat
  line, so without P1170 a converted pilot may not know what happened.
- **For P1186a:** the log line `[infection] ... would have converted (computer pilot)` has the seconds from first hit to full, and each match ends with totals.
- **For P1168b:** reconnecting and the next match are not handled.

## Plan against code

- The plan is right that the eject path sends no blast and that `DockSideJoiner` gives up silently without a base.
- `TryJoinSide` alone was not enough. It judged the empty old side before the pilot had a seat, and the old side would have been told the hive
  station in the same tick.
- `docs/plans/MODERN_ALLEGIANCE_PLAN.md` has no entry for P1168; I followed `PLAN_V2.md`.

## Gate

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 237 built, before the last small change (how the chat line is sent) |
| P1168 and P1166 tests, 3 times alone | 36 of 36 each time |
| P928 Live goldens, 3 times (gate G) | 2 of 2 each time |
| One fast suite | **FAIL**: 18,926 passed, 3 failed, 7 not executed |

- **The three failures are client tests already in `docs/TEST_FLAKES.md`.** Two HUD picture tests fail every time, with the known hashes. One
  flare test passed 3 of 3 alone. All core and server tests passed.
- 33 tests also ran over the suite's time limit. Other work was loading the machine.
- **Tested with two real clients over loopback**, with a stock gun and with `PCoreX.igc` and its own Lance: convert, dock, buy, launch, shoot a
  former teammate. The infecting hit is applied by the test; the later shots are real rounds. The victim's position is set by the test.
- **Also tested:** leader converted, last human converted, pod killed in the same tick, hive station lost in the same tick, full hive, gunner
  aboard, bots, two ships in one tick, chat and map secrets.
- **Stock unchanged:** the same seeded fight gives identical packets with the setting absent, off, and on below a full meter.
- I changed three P1166 tests that expected the ship to fly on with a full meter.
- **SDK:** the pinned 10.0.405 is not in `~/.dotnet`, so I used a copy from the P1157 worktree, in the ignored `.scratch` folder.
- **Not run:** `scripts/publish-guard.sh`, which checks commits and there are none. I searched the new code for home paths, addresses and emails: none.
  The three pictures need a review before a push.
