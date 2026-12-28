# OS4 — the push off a big rock is drawn smoothly

Base: `1de5c251e`. Nothing is committed. The rule is unchanged; only the picture is different.

## What a player sees

- **No more jump off a big rock.** The ship still turns round in the frame of the touch. The push that used to move it up to 60 m in one frame is now
  drawn as a quick glide of 0.2 s, fast at first and then slowing. Ship, camera, cockpit, engine glow, trail start and the bang move together.
- **Close to the wall the glide is cut short**, so that ship and camera stay out of it. This shows most in the cockpit, where your eye is 14 m ahead of the ship's
  middle: off the 500 m rock the first 7 m still come at once, and one 5 m push off a station was not smoothed at all.
- **Not smoothed:** pushes under 1 m, warp, ripcord, docking, death and a server reset. If the crash destroys your ship, the pod appears at the real place, as before.
- The browser game has the same glide.

## Numbers

Largest step of the drawn ship in one picture, before → after, in metres (`tools/os2-bounce-lab glide`, 60 pictures/s, 40 directions per cell, chase view; the cockpit
is within 0.2 m). A ship at 250 m/s moves 4.2 m per picture anyway.

| | 30 m/s | 120 m/s | 250 m/s | Gun line off at 600 m: at once / after 0.05 / 0.1 / 0.15 s |
| --- | --- | --- | --- | --- |
| rock, 100 m radius | 16.8 → 2.8 | 16.4 → 3.7 | 16.2 → 5.2 | 1.5 / 0.9 / 0.4 / 0.1° |
| rock, 200 m | 34.2 → 5.6 | 34.4 → 6.1 | 33.3 → 7.3 | 3.1 / 1.8 / 0.8 / 0.2° |
| rock, 500 m | 61.4 → 10.1 | 60.9 → 11.1 | 58.6 → 12.5 | 4.2 / 2.3 / 1.0 / 0.3° |
| round rock, 500 m | 16.6 → 3.0 | 17.7 → 4.1 | 19.2 → 5.7 | 0.5 / 0.3 / 0.1 / 0.0° |
| rock blown up to 1,500 m | 183 → 36 | 182 → 30 | 181 → 31 | 13.2 / 7.5 / 3.4 / 0.8° |
| station (Garrison) | 41.4 → 7.0 | 40.2 → 7.9 | 38.4 → 9.4 | 2.6 / 1.5 / 0.6 / 0.2° |
| 12 s along a wall | 15.6 → 2.7 | 16.4 → 2.9 | 15.7 → 2.8 | 1.1 / 0.6 / 0.3 / 0.1° |
| corner | 6.0 → 1.2 | 6.4 → 2.2 | 7.7 → 4.2 | 0.4 / 0.2 / 0.1 / 0.0° |

- **Aim:** shots leave from the real ship, so the gun line on screen is off by the amounts above (worst case) and exact again after 0.2 s. For the first tenth of a second
  off a rock of 200 m or more, that is enough to miss a small target. The lead marker and the chase sight are worked out from the real ship.
- **The simulated ship is the same to the last bit** with and without the glide, in every cell.
- **Nothing builds up:** the offset never grows without a new push. It is gone after 12 pictures, or at most 24 in a corner with two bounces.
- **Inside a rock or station:** nearly the same count as for the real ship. Each cell of about 3,560 pictures has 0 to 2 more. The ones I checked, before the last
  change, were grazes of under about 1 m in the picture of the touch.
- **Real window, 41 m/s into a 500 m rock:** the ship moved 33 to 34 m in one picture; the drawn ship moved 0.1 to 0.3 m (chase) or 7.4 to 7.5 m (cockpit), then
  about 5 m per picture. The server corrected nothing.

## How it works

Nothing in the client smoothed the own ship: a server reset snaps, and the camera easing only covers changes of view. So this is one new, small offset
(`src/Allegiance.ClientCore/Flight/BounceGlide.cs`), used only for drawing. The native game draws the ship where the rule puts it
(`Allegiance/src/Igc/shipIGC.cpp:603-615`), so there is a new row in `docs/PORT_ADDITIONS.md`. The plan has no entry for OS1, OS2 or OS4.

## Checks

- Solution build: 0 warnings, 0 errors. All 281 tool projects build. I ran them as one combined build instead of `tools/build-tools.sh`, whose output could have filled the disk.
- New tests, three times alone: 17 of 17 and 4 of 4 each time. They cover the fade, corner, wall, warp, dock, reset, same bits and no allocation.
- Fast suite, once: 21,041 tests, 2 failed, 9 not executed. Both failures are the known picture mismatch in `P1091HudOverlapTests`, with the same hashes as in
  `docs/TEST_FLAKES.md`; I did not rerun them. 34 tests ran over the 13.5 s limit, none of them new ones. I added the run to that list.
- Real window: rock in chase and cockpit, Classic and Modern, at 1920x1080 and 1024x640; station at 1024x640. I looked at pictures from right after the bounce in all six flights.
- The window tool started about half its flights in the wrong direction. That was a fault in the tool and is fixed there.
- **Not run:** a real network, a sound card, the browser game (only built), the live and performance tests.

## What still needs a person

1. Fly into a large rock and a station, in both views. Is 0.2 s right, and is the shorter glide in the cockpit good enough?
2. Shoot straight after a bounce off a large rock. Does the gun line bother you?
3. Then approve the row in `docs/PORT_ADDITIONS.md`; it says "result not yet".
