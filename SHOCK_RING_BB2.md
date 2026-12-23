# BB2: the explosion ring now lies flat with the ship, as in the original

When a ship, station or mine blows up, the glowing ring used to face you from every angle. It now spreads out in the plane of
the thing that exploded. From above you see a full circle, at an angle an ellipse, and from the side a thin line or nothing.
You can see it from both sides. The fireballs, sizes, colours, timing and sounds are the same as before.

**Many desktop players will see no difference.** The default desktop effects setting, Volumetric, has never drawn a ring. The
ring appears with `--fx native` and `--fx enhanced`, on desktops that fall back to Enhanced, on Android, and in the browser
unless Volumetric is switched on there.

## Decisions for you
1. **Should the Volumetric effects draw the ring too?** Native always draws it. A code comment said Volumetric did as well,
   but it does not; I corrected the comment. Adding it is a new effect there, so I left it out. I recommend a small follow-up,
   because otherwise most desktop players never see this change.
2. **Is the ring good enough without a change to the network message?** I recommend yes: in the bot matches every ship blast
   found its ship's orientation (see "Bot matches").

## Captures
Columns: from above, at 45°, from the side. The side camera is exactly in the ring's plane, so the ring disappears completely.

**Fighter, 1920x1080.** Rows: native before, native after, enhanced before, enhanced after.

![Fighter blast](docs/reports/BB2_assets/fighter.png)

**Station, 1920x1080.** Same rows.

![Station blast](docs/reports/BB2_assets/station.png)

**Fighter, 640x480 window.** Rows: native after, enhanced after.

![Small window](docs/reports/BB2_assets/small.png)

## How each blast gets its direction
| What exploded | Direction of the ring | In native |
| --- | --- | --- |
| Ship, yours or another | As last drawn; if it was not being drawn, its last position update from the server | The ship's own (`WinTrek/trekigc.cpp:180-193`) |
| Ship whose pilot ejects | As last drawn | Same, before the pod replaces the ship (`clintlib/appmsg.cpp:2850-2857`) |
| Station | The station's own | Same (`clintlib/appmsg.cpp:525-528`) |
| Asteroid | Its own, but asteroid blasts have no ring | Same (`clintlib/appmsg.cpp:1704`) |
| Mine, probe, aleph bomb | Native's fixed directions | Same (`Igc/shipIGC.h:2024`, `Igc/probeigc.cpp:242`, `Igc/clusterIGC.cpp:407`) |
| Missile, blast round | Fixed, but these have no ring | Same (`Igc/missileigc.cpp:531`) |
| Ship or station this client never saw | Native's fixed directions, as a stand-in | See "Also found" |

Native paths are under `Allegiance/src/`. The ring itself follows `effect/explosion.cpp:149-202`.

## Choices I made
- **Finding the ship.** The blast message (207) does not say what exploded. The server sends each death as an unbroken run:
  killed, blast, removed. For a station it is destroyed, then blast. The client uses that order to match blast and object.
- **Removed in the same frame.** A ship leaves the picture before its blast arrives, so its last drawn direction is kept for
  one second.
- **Behind the camera.** The ring is dropped when its middle is not in front of you, as native does
  (`engine/context.cpp:2299-2301`).
- **Cockpit interior.** The protected area now follows the flat ring instead of a circle facing the camera.
- **Asteroid spin** is left out of the stored direction. It would only matter if asteroid blasts had a ring.

## Bot matches
Real server and bots, 12 against 12, 300 seconds each. Every bot counted what its own client saw in its sector.

| Match | Different blasts | Times seen | Ship deaths seen, direction known | Direction unknown |
| --- | --- | --- | --- | --- |
| Without economy | 4 | 96 | 96 of 96 | 0 |
| With economy | 89 | 2,136 | 120 of 120 | 0 |

- In the second match the other 2,016 sightings were mines, missiles and one expired probe, which use native's fixed directions.
- Only nine ships died in total, all fighters with everyone in the same sector.
- No station died. Ejections are not in this count, because the client makes those blasts itself. Both are covered by tests only.
- Bots do not draw, so this measures the server's last known direction, not the last drawn one.

## Gate
| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | All 238 built, 0 warnings |
| New and touched tests, three runs alone | 333 of 333 each time (300 desktop, 33 browser) |
| One fast suite, 19,037 tests | **The runner reports FAIL:** 6 tests failed and 20 went over its time limit |
| Parity, glossary and port-additions checks | Pass |

All six failures are already in `docs/TEST_FLAKES.md`. I reran each three times alone:

| Failed test | Alone | Ledger |
| --- | --- | --- |
| `P1091HudOverlapTests.Painted_mount_rows...`, 1920 default, Classic and Modern (2) | Fail 3 of 3 | Known image mismatch, same hashes `C100F69A43C7A4E8` / `1093B39B5B9BA161` |
| `P974SessionOwnershipTests.Overall_deadline_includes...` | Pass 3 of 3 | Known, same missing answer |
| `BallotVotingLiveTests.Draw_end_to_end...` | Pass 3 of 3 | Known, intermittent |
| `LivePositionRequestTests.Empty_side_request_auto_accepts` | Pass 3 of 3 | Known, intermittent |
| `P847MissionRulesCertifyTests.Npc_cash_pickup...` | Pass 3 of 3 | Known, once before in a full suite |

The 20 slow tests ran while the machine was shared. None of them is a new BB2 test, and I did not time them again alone.

## What still needs a person
- **A look in a real game**, with `--fx native` and `--fx enhanced`, on a real graphics card. My captures use software rendering
  and a staged scene.
- **The browser.** Its use of the drawn direction is tested, but I did not run it in a browser.
- **The cockpit interior.** I checked the protected area with numeric tests, not with a capture.

## Also found, not changed
- **Quiet removals.** The server's code sends a blast even for a ship removed without damage
  (`src/Allegiance.Server/Server.Combat.cs:2115-2127`). Native blasts only on a kill message, sent when there was damage
  (`FedSrv/FedSrv.CPP:11791`). I did not check whether this happens in play.
- **Unseen stations.** We show a blast for a station this client never saw; native does not (`clintlib/appmsg.cpp:522-525`).

## Where it is
- **Direction:** `ShockRingAxes.cs` and `ClientWorld.ShockRing.cs` in `src/Allegiance.ClientCore/State/`; the last drawn
  direction in `src/Allegiance.ClientCore.Game/Rendering/EjectBlastCues.cs`.
- **Drawing:** `src/Allegiance.ClientCore.Game/Rendering/ShockRing.cs`, used by both renderers and the cockpit protection.
- **Tests:** `BB2ShockRingTests` (95 cases) and two browser cases in `P1079CombatTests`.
- **Captures and match count:** `tools/bb2-shock-ring-proof`, run with `<out-dir> native|enhanced [w h]` or
  `match [seconds] [bots per side] [economy]`.
- **Documents corrected:** `docs/EXPLOSION_VFX_P263.md`, the NE1, P1079 and BB1 reports and the browser parity row. New: parity
  row EFX-0036, a glossary entry and a `docs/PORT_ADDITIONS.md` row.
