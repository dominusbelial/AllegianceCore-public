# P1166: infection meter on the server

2026-12-23. Off by default.

## What a player gets

**In a normal game: nothing changes.** Every packet stays the same.

**In a zombie game**, the server now tracks how infected each ship is:

- Lance hits that reach the hull fill a meter. Hits stopped by the shield do not count.
- The meter is full once Lances have removed half of the ship's full hull.
- Below half full, it starts to fade 3 seconds after the last Lance hull hit.
- At half full or more, it stays until the pilot docks at a friendly station, which clears it.
- Repairs do not lower it. Landing on a carrier does not clear it.
- Capital ships, miners, constructors, lifepods and gunners in someone else's ship are immune.
- Pilots cannot switch sides during the match, whatever `allowDefections` says.

**Players cannot see any of this yet.** A full meter only writes a line to the server log and the ship flies on. P1168 adds
the conversion and P1170 the gauge.

## How to turn it on

```json
"games": [ { "zombieMode": { "enabled": true, "infectingPartIds": [1010] } } ]
```

The percentages, fade times and immune classes are settings too; `docs/GUIDE.md` lists them. Part 1010 is the Crystal
Lance. The server warns at boot if the loaded core has no such gun, and refuses invalid values.

## Seams for the next tasks

All three are in `src/Allegiance.Server/Server.Infection.cs`.

| For | Use | Notes |
|---|---|---|
| P1168 conversion | `InfectionFilled` | Raised once per full meter, after the mission tick and before that tick's broadcast. Carries victim, attacker, hive side, weapon part and time |
| P1170 gauge | `InfectionOf(ship)` | Level 0 to 1, and whether it is holding. Sends nothing |
| P1170 reason | `ClearInfection`, `LogInfectionEnd` | Where a meter ends: docked, death, ship changed or faded |

I rely on two existing things: `HitSource`, which already carries the gun's part id, and `Projectile.SourcePartId`. They were
telemetry only; zombie games now depend on them.

**P1168 should know:**

- A meter that fills in the same tick as a dock, a death or a hull change is not reported. A kill beats an infection.
- `TryJoinSide` does not check `allowDefections`, so forcing it off does not block the conversion. It also updates the
  pilot's last side, so they cannot switch back.
- The event also fires for bots and computer-flown fighters. P1168 must apply rule 7 (bots are not converted) and rule 6
  (no live hive station, or a full hive).

## Choices I made

1. **Fade speed.** "Empty in 60 s" is the time for a whole meter, so one just below half is clean in about 30 s.
2. **Capital ship** means a hull without native's fighter flag. Native has no capital flag, but asks this same question for
   warnings (`Allegiance/src/Igc/igc.h:5386-5394`) and docking bays (`Allegiance/src/Igc/common.cpp:1513-1515`).
3. **Mine and tower layers** count as constructors.
4. **An allied station** also counts as friendly.
5. **Own side is safe.** With friendly fire on, a Lance does not infect its own or an allied side.
6. **Any enemy holding a Lance infects.** The rule goes by part id, not race. If a human can salvage and mount a Lance, it
   would infect hive pilots. The core data should prevent that, or P1168 can check the side.

## Plan against code

- The seam sits where native subtracts hull (`Allegiance/src/Igc/shipIGC.cpp:1294-1301`), as the plan says. Native has no such callback.
- `allowDefections` defaults to on (`Allegiance/src/Igc/igc.h:1255`) and is checked at `Allegiance/src/FedSrv/fsmission.cpp:4583-4590`, as the plan says.
- I recalculated the plan's no-shield fighter and interceptor rows from the prototype core at 12.8 damage. They match:
  full at 2.5 s and 4.0 s, dead at 5.5 s and 8.5 s. I did not recalculate the shielded rows.
- The prototype core still has the old 25.6 damage. Changing it belongs to the core task.

## Gate

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 233 built |
| New tests, 3 times alone | 21 of 21 each time, including the real Lance from the prototype core |
| P928 Live goldens, 3 times (gate G) | 2 of 2 each time |
| Same seeded fight with the setting absent, off and on | 2,516 packets, all identical per player |
| One fast suite | **FAIL**: 18,310 passed, 6 failed, 8 not executed, and 505 without a result |

About the fast suite:

- `Allegiance.Core.Tests`, which covers the changed code, had no failures. All six failures are in client tests.
- **Two fail every time:** the 1920 HUD picture tests, Classic and Modern. They are already in the flake ledger with the same hashes.
- **Four passed 3 of 3 alone.** Three are in the ledger. `P862bFlareOcclusionTests.Samples_within_a_small_rectangle_share_one_readback`
  is new there; it is a rendering test, and this task does not touch rendering.
- **The 505 cases** were lost to a client keep-alive crash that is already in the ledger. I ran them separately and all passed.

`docs/TEST_FLAKES.md` has the details. The Lance test needs `ALLEGIANCE_CRYSTAL_CORE` set to the core file and is skipped without
it, so it did not run inside the fast suite.

## Not done

- **Captures:** none, because nothing is visible yet.
- **A live match:** the tests use an in-process server, not two running clients.
- **The frozen Rust server's settings list** does not know `zombieMode`. Its hand-run config check will report the difference.
- **`scripts/publish-guard.sh`:** not completed, because it needs push arguments. I searched the new code for home paths and IP addresses and found none.

## Needs a person

- Decide whether the fade speed in choice 1 is what you meant.
- Fly it once P1168 lands. Whether half the hull and 60 seconds feel right cannot be tested here.
