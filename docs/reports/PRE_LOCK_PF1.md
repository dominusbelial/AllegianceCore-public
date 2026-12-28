# PF1: the pre-lock in the target flower

Asked for by the owner on 2026-12-26. Option "Missile pre-lock" (Options, Visuals; `visuals.hud.preLock`), **off by default**.

## What the player sees

| State | Picture |
| --- | --- |
| Out of reach | the target square, no flower, as today |
| **Pre-lock**: a missile fired now would reach the target, but native's lock range has not begun | the same flower, same size and shape, in one cold white, with a small `IN RANGE` on a dark plate above it |
| Lock | brackets while the lock builds, then the full green and gold flower, exactly as today |

- Only for the current target, an enemy base, ship or probe in the same sector that the pilot can see, with a loaded and ready missile.
- When the pre-lock begins on a base there is one soft tone, none for ships and probes. It is the original's own ordinary-notice sound
  (`noncriticalmessage`), already in the tree and in `CREDITS.md`. It does not repeat if the pre-lock was gone for less than 3 seconds.
- Classic and Modern both show the flower. The jet HUD draws arcs instead of a flower: it shows its full arcs in grey with `MSL IN RANGE`,
  because `IN RANGE` there already belongs to the guns, and its own full lock is nearly white. VR shows the lock marker in white with the
  word. The browser client has the picture but no tone.

It says "can reach", not "will hit": chaff, a target that turns, and rocks in between are not looked at.

## The rule

Native's flower starts at `v*L + a*L*L/2` between the centres (launch speed, thrust, lifetime; `Igc/magazineigc.cpp:134-135`) and ignores
the ship's speed. The missile does not ignore it: it leaves with ship velocity + launch speed along the nose (`clintlib/clintlib.cpp:3158`).

`MissileReach.TouchTime` (`src/Allegiance.Core/Sim/MissileReach.cs`) flies the missile in steps of 0.05 s by the simulation's own law
(`Igc/missileigc.cpp:354-419`): start ahead of the ship, thrust and steering only after the ready time, turn rate with the side's missile
turn attribute (the only side attribute that changes the flight). It answers when the missile touches the target, or never. A base is hit on
its real shape, a ship on its sphere. There is no tuned distance in it, and every missile uses its own numbers.

`MissilePreLock` (`src/Allegiance.ClientCore/State/MissilePreLock.cs`) decides when the flower is up:

- **Margin:** it starts only if the missile arrives with 2 % of its life left for a base, 10 % for a ship.
- **No flicker:** once up, it stays until the missile cannot reach at all, and then 0.3 s more.
- **Nose:** the same question as the full flower. Seekers and Hunters need the nose inside their lock cone (`magazineigc.cpp:145-167`). The
  anti-base missiles, Killer, Dumbfire, EMP and Lightning have no cone, so today's full flower does not ask for the nose at all. For them the
  calculated flight decides: the further the nose is off, the later the pre-lock comes.

## Calculated against measured

Real missiles from `Ship.FireMissile`, flown by the simulation, ten launches each with their own scatter. Distances in metres to the
target's centre. "Flower today" is native's range. Speeds are the hull's basic top speed: Bomber 60, Fighter 100.

**The owner was told "LRM Anti-Base about 2,800 at full throttle". That is slightly high: 2,714 calculated, 2,733 measured** at a Garrison,
against 1,840 for today's flower. With the 2 % margin the pre-lock itself starts a little later, at about 2,630. Bases of another size,
speed upgrades and boost change the number.

| Missile, carrier, target | ship speed | flower today | computed reach | measured reach, 10 launches | hits 5 % inside | hits 5 % outside |
| --- | --- | --- | --- | --- | --- | --- |
| LRM Anti-Base (78), Bomber, at a Garrison | 0 | 1840 | 1934 | 1950-1950 | 10/10 | 0/10 |
| LRM Anti-Base (78), Bomber, at a Garrison | 30 | 1840 | 2324 | 2341-2342 | 10/10 | 0/10 |
| LRM Anti-Base (78), Bomber, at a Garrison | 60 | 1840 | 2714 | 2733-2733 | 10/10 | 0/10 |
| SRM Anti-Base 1 (39), Bomber, at a Garrison | 0 | 1000 | 1094 | 1113-1118 | 10/10 | 0/10 |
| SRM Anti-Base 1 (39), Bomber, at a Garrison | 30 | 1000 | 1244 | 1265-1270 | 10/10 | 0/10 |
| SRM Anti-Base 1 (39), Bomber, at a Garrison | 60 | 1000 | 1394 | 1417-1421 | 10/10 | 0/10 |
| XRM Anti-Base 1 (74), Bomber, at a Garrison | 0 | 3344 | 3382 | 3412-3413 | 10/10 | 0/10 |
| XRM Anti-Base 1 (74), Bomber, at a Garrison | 30 | 3344 | 3757 | 3788-3789 | 10/10 | 0/10 |
| XRM Anti-Base 1 (74), Bomber, at a Garrison | 60 | 3344 | 4132 | 4166-4166 | 10/10 | 0/10 |
| SRM EMP (8), Bomber, at a Garrison | 0 | 1000 | 1094 | 1113-1118 | 10/10 | 0/10 |
| SRM EMP (8), Bomber, at a Garrison | 30 | 1000 | 1244 | 1265-1270 | 10/10 | 0/10 |
| SRM EMP (8), Bomber, at a Garrison | 60 | 1000 | 1394 | 1417-1421 | 10/10 | 0/10 |
| XRP Anti-Base 1 (14), Bomber, at a Garrison | 0 | 3344 | 3380 | 3410-3410 | 10/10 | 0/10 |
| XRP Anti-Base 1 (14), Bomber, at a Garrison | 30 | 3344 | 3755 | 3787-3787 | 10/10 | 0/10 |
| XRP Anti-Base 1 (14), Bomber, at a Garrison | 60 | 3344 | 4130 | 4163-4164 | 10/10 | 0/10 |
| MRM Seeker 1 (35), Fighter, at a ship at rest | 0 | 1230 | 1164 | 1183-1185 | 10/10 | 0/10 |
| MRM Seeker 1 (35), Fighter, at a ship at rest | 50 | 1230 | 1464 | 1485-1488 | 10/10 | 0/10 |
| MRM Seeker 1 (35), Fighter, at a ship at rest | 100 | 1230 | 1764 | 1788-1790 | 10/10 | 0/10 |
| MRM Seeker 1 (35), Fighter, ship flies away at 60 | 0 | 1230 | 804 | 822-824 | 10/10 | 0/10 |
| MRM Seeker 1 (35), Fighter, ship flies away at 60 | 50 | 1230 | 1104 | 1125-1127 | 10/10 | 0/10 |
| MRM Seeker 1 (35), Fighter, ship flies away at 60 | 100 | 1230 | 1404 | 1427-1430 | 10/10 | 0/10 |
| MRM Seeker 1 (35), Fighter, ship crosses at 60 | 0 | 1230 | 0 | 0-161 | - | - |
| MRM Seeker 1 (35), Fighter, ship crosses at 60 | 50 | 1230 | 0 | 0-0 | - | - |
| MRM Seeker 1 (35), Fighter, ship crosses at 60 | 100 | 1230 | 0 | 0-0 | - | - |
| LRM Hunter 1 (37), Fighter, at a ship at rest | 0 | 1673 | 1605 | 1626-1631 | 10/10 | 0/10 |
| LRM Hunter 1 (37), Fighter, at a ship at rest | 50 | 1673 | 1955 | 1979-1983 | 10/10 | 0/10 |
| LRM Hunter 1 (37), Fighter, at a ship at rest | 100 | 1673 | 2305 | 2331-2336 | 10/10 | 0/10 |
| LRM Hunter 1 (37), Fighter, ship flies away at 60 | 0 | 1673 | 1185 | 1207-1210 | 10/10 | 0/10 |
| LRM Hunter 1 (37), Fighter, ship flies away at 60 | 50 | 1673 | 1535 | 1559-1564 | 10/10 | 0/10 |
| LRM Hunter 1 (37), Fighter, ship flies away at 60 | 100 | 1673 | 1885 | 1911-1916 | 10/10 | 0/10 |
| LRM Hunter 1 (37), Fighter, ship crosses at 60 | 0 | 1673 | 0 | 308-322 | - | - |
| LRM Hunter 1 (37), Fighter, ship crosses at 60 | 50 | 1673 | 0 | 0-0 | - | - |
| LRM Hunter 1 (37), Fighter, ship crosses at 60 | 100 | 1673 | 0 | 0-0 | - | - |
| LRM Killer 1 (20), Fighter, at a ship at rest | 0 | 1840 | 1776 | 1796-1801 | 10/10 | 0/10 |
| LRM Killer 1 (20), Fighter, at a ship at rest | 50 | 1840 | 2176 | 2199-2203 | 10/10 | 0/10 |
| LRM Killer 1 (20), Fighter, at a ship at rest | 100 | 1840 | 2576 | 2602-2606 | 10/10 | 0/10 |
| LRM Killer 1 (20), Fighter, ship flies away at 60 | 0 | 1840 | 1297 | 1316-1321 | 10/10 | 0/10 |
| LRM Killer 1 (20), Fighter, ship flies away at 60 | 50 | 1840 | 1697 | 1719-1723 | 10/10 | 0/10 |
| LRM Killer 1 (20), Fighter, ship flies away at 60 | 100 | 1840 | 2097 | 2122-2126 | 10/10 | 0/10 |
| LRM Killer 1 (20), Fighter, ship crosses at 60 | 0 | 1840 | 0 | 0-0 | - | - |
| LRM Killer 1 (20), Fighter, ship crosses at 60 | 50 | 1840 | 0 | 0-0 | - | - |
| LRM Killer 1 (20), Fighter, ship crosses at 60 | 100 | 1840 | 0 | 0-0 | - | - |
| SRM Dumbfire 1 (32), Fighter, at a ship at rest | 0 | 900 | 825 | 846-847 | 10/10 | 0/10 |
| SRM Dumbfire 1 (32), Fighter, at a ship at rest | 50 | 900 | 1025 | 1048-1050 | 10/10 | 0/10 |
| SRM Dumbfire 1 (32), Fighter, at a ship at rest | 100 | 900 | 1225 | 1250-1253 | 10/10 | 0/10 |
| SRM Dumbfire 1 (32), Fighter, ship flies away at 60 | 0 | 900 | 585 | 605-608 | 10/10 | 0/10 |
| SRM Dumbfire 1 (32), Fighter, ship flies away at 60 | 50 | 900 | 785 | 808-810 | 10/10 | 0/10 |
| SRM Dumbfire 1 (32), Fighter, ship flies away at 60 | 100 | 900 | 985 | 1011-1012 | 10/10 | 0/10 |
| SRM Dumbfire 1 (32), Fighter, ship crosses at 60 | 0 | 900 | 0 | 0-0 | - | - |
| SRM Dumbfire 1 (32), Fighter, ship crosses at 60 | 50 | 900 | 0 | 0-0 | - | - |
| SRM Dumbfire 1 (32), Fighter, ship crosses at 60 | 100 | 900 | 0 | 0-0 | - | - |
| MRR Lightning 1 (81), Fighter, at a ship at rest | 0 | 1313 | 1411 | 1460-1539 | 10/10 | 7/10 |
| MRR Lightning 1 (81), Fighter, at a ship at rest | 50 | 1313 | 1486 | 1538-1616 | 10/10 | 7/10 |
| MRR Lightning 1 (81), Fighter, at a ship at rest | 100 | 1313 | 1561 | 1615-1694 | 10/10 | 7/10 |
| MRR Lightning 1 (81), Fighter, ship flies away at 60 | 0 | 1313 | 1321 | 1370-1449 | 10/10 | 7/10 |
| MRR Lightning 1 (81), Fighter, ship flies away at 60 | 50 | 1313 | 1396 | 1448-1527 | 10/10 | 7/10 |
| MRR Lightning 1 (81), Fighter, ship flies away at 60 | 100 | 1313 | 1471 | 1525-1604 | 10/10 | 7/10 |
| MRR Lightning 1 (81), Fighter, ship crosses at 60 | 0 | 1313 | 1408 | 0-1536 | 5/10 | 3/10 |
| MRR Lightning 1 (81), Fighter, ship crosses at 60 | 50 | 1313 | 1484 | 0-1613 | 5/10 | 3/10 |
| MRR Lightning 1 (81), Fighter, ship crosses at 60 | 100 | 1313 | 1559 | 0-1692 | 5/10 | 3/10 |

The calculation is always about one simulation step (15 to 35 m) short, which is the safe side, except for the scatter of Lightning.

**A ship that crosses gets no pre-lock from a homing missile, and that is right.** Beyond the lock range the missile leaves with lock 0 and
steers as if the target stood still (`missileigc.cpp:386`), so it passes behind. Lightning flies straight; aimed ahead by hand, about half hit.

With the nose off the target:

| Missile, carrier, target | ship speed | flower today | computed reach | measured reach, 10 launches | hits 5 % inside | hits 5 % outside |
| --- | --- | --- | --- | --- | --- | --- |
| LRM Anti-Base (78), Bomber, at a Garrison, nose 20 degrees off | 0 | 1840 | 1915 | 1932-1939 | 10/10 | 0/10 |
| LRM Anti-Base (78), Bomber, at a Garrison, nose 20 degrees off | 30 | 1840 | 2263 | 2284-2293 | 10/10 | 0/10 |
| LRM Anti-Base (78), Bomber, at a Garrison, nose 20 degrees off | 60 | 1840 | 2594 | 2620-2633 | 10/10 | 0/10 |
| SRM Anti-Base 1 (39), Bomber, at a Garrison, nose 20 degrees off | 0 | 1000 | 990 | 1009-1023 | 10/10 | 0/10 |
| SRM Anti-Base 1 (39), Bomber, at a Garrison, nose 20 degrees off | 30 | 1000 | 1121 | 1141-1155 | 10/10 | 0/10 |
| SRM Anti-Base 1 (39), Bomber, at a Garrison, nose 20 degrees off | 60 | 1000 | 1252 | 1273-1288 | 10/10 | 0/10 |
| LRM Anti-Base (78), Bomber, at a Garrison, nose 45 degrees off | 0 | 1840 | 1616 | 1687-1776 | 10/10 | 5/10 |
| LRM Anti-Base (78), Bomber, at a Garrison, nose 45 degrees off | 30 | 1840 | 1830 | 1771-1779 | 10/10 | 0/10 |
| LRM Anti-Base (78), Bomber, at a Garrison, nose 45 degrees off | 60 | 1840 | 569 | 619-1992 | 10/10 | 10/10 |
| SRM Anti-Base 1 (39), Bomber, at a Garrison, nose 45 degrees off | 0 | 1000 | 588 | 625-733 | 10/10 | 9/10 |
| SRM Anti-Base 1 (39), Bomber, at a Garrison, nose 45 degrees off | 30 | 1000 | 528 | 543-606 | 10/10 | 5/10 |
| SRM Anti-Base 1 (39), Bomber, at a Garrison, nose 45 degrees off | 60 | 1000 | 493 | 498-542 | 10/10 | 5/10 |
| MRM Seeker 1 (35), Fighter, at a ship at rest, nose at the edge of the lock cone | 0 | 1230 | 1161 | 1180-1183 | 10/10 | 0/10 |
| MRM Seeker 1 (35), Fighter, at a ship at rest, nose at the edge of the lock cone | 50 | 1230 | 1454 | 1475-1478 | 10/10 | 0/10 |
| MRM Seeker 1 (35), Fighter, at a ship at rest, nose at the edge of the lock cone | 100 | 1230 | 1744 | 1767-1771 | 10/10 | 0/10 |
| LRM Hunter 1 (37), Fighter, at a ship at rest, nose at the edge of the lock cone | 0 | 1673 | 1589 | 1610-1618 | 10/10 | 0/10 |
| LRM Hunter 1 (37), Fighter, at a ship at rest, nose at the edge of the lock cone | 50 | 1673 | 1917 | 1940-1949 | 10/10 | 0/10 |
| LRM Hunter 1 (37), Fighter, at a ship at rest, nose at the edge of the lock cone | 100 | 1673 | 2237 | 2262-2274 | 10/10 | 0/10 |

At 45 degrees off the result jumps from launch to launch; the calculation is only a guide there. It never promised a hit beyond native's range
that all launches missed.

## Firing in the pre-lock

Nothing refuses it. The client sends the shot when the missile is ready (`Game1.FlightInput.cs`, `Game1.VrInput.cs`), and the server's
`Ship.TryFireMissile` accepts any lock, also zero. Lock, range, damage and the server are unchanged.

## Proof

- **Tool:** `tools/pf1-prelock-proof`: `reach` (the tables), `cost`, `types`, `pictures <folder>`.
- **Pictures**, looked at by the author, outside the tree in `/tmp/pf1-pictures`. Real HUD renderers at 4K; station and sky are made up.
  Columns: nothing, pre-lock, building lock, full lock. Rows: dark sky, bright planet, explosion.
  - `classic-states.png`, `modern-states.png`, `jet-states.png`, and `classic-no-artwork-states.png` (the fallback without the original art)
  - the same as `...-states-red-green-blind.png` and `...-states-grey.png`; whole screens as `...-4k-prelock.png`
  - Seen and corrected: the first Modern version faded in front of white, and the jet's pre-lock looked like its full lock. Now a dark edge
    and grey. In grey the flowers differ mostly by brightness; the word tells them apart.
- **Off is as before:** 36 whole 4K frames (Classic, Classic without art, Modern, jet; nothing, building, full; three skies) are identical,
  byte for byte, to the same frames drawn by the tree before this change.
- **Cost:** at most 0.06 ms, at most 20 times a second, and only with an enemy target and a loaded missile; next to nothing when the target
  is far away. No allocation per frame; the test for it found three small ones, now gone.
- **Tests:** `PF1MissileReachTests`, `PF1MissilePreLockTests`, `PF1PreLockHudTests` (desktop and browser client), `PF1PreLockArtTests`, one
  new jet test. They cover the function against real missiles, the states, nothing without a target, no flicker at the edge and both styles.

**Gate**

- `AllegianceCore.slnx` (with the browser client), `tests/Allegiance.Core.Tests` alone and the proof tool: 0 warnings, 0 errors. The other
  proof tools were not rebuilt (`tools/build-tools.sh` is not in this task's light gate).
- New tests three times alone: all pass.
- One fast suite, 22,491 tests: **red, with 5 failures, all known on this machine.** `P1091HudOverlapTests` (1920, Classic and Modern) and
  `P1098SkyTests` (black, native, hd) fail with exactly the picture hashes in `docs/TEST_FLAKES.md`, where they are put down to this
  machine's software graphics or already failed on an unchanged tree. 43 passing tests took longer than the suite's 14.5 s limit.


## What a person has to try

1. Turn the option on, take a Bomber with LRM Anti-Base, target an enemy Garrison from 3,500 m and fly at it at full speed. The white flower
   should come at about 2,630 m, the coloured one at 1,840 m. Fire as soon as it is white: the missile should hit.
2. The same at half throttle: later, at about 2,240 m.
3. **Listen to the tone.** This machine has no sound; nobody has heard it in place. Is it soft enough, and does it stand out from other notices?
4. Chase a fighter with a Seeker. Does the margin for ships (10 %) feel honest, or does it come too late?
5. Look at it on a real 4K screen, in a real fight, and once in VR.

## For the owner to decide

- Between pre-lock and full flower, Seekers and Hunters still show today's brackets while the lock builds, so the picture goes white flower,
  brackets, coloured flower. This was left because the lock itself must stay as it is.
- Alephs (warp-breaking missiles), minefields and rocks get no pre-lock. Enemy probes were added at the review, asked for by the owner.

## Noticed, not changed

- `HudRenderer.cs` hands `DrawLockBracket` only centre, state and time, so in Classic and Modern the brackets do not shrink while the lock
  builds, as they do in native (`WinTrek/radarimage.cpp:325-332`).

## Shared code touched outside the feature

`CollisionShapes.Get` no longer allocates for a shape it already has, and `OwnShipSimulator.Forward` gives the nose without a copy. Behaviour
is the same.
