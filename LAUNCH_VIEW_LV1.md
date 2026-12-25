# LV1 — three seconds outside when you launch

New option `visuals.launchView`: `off` (exactly today's launch), `classic` (the original's, **the default**), `a` **orbit**, `b` **fly-by**.
Change it under Options, Visuals, "Launch view", or with `--visuals launchView=a`. Only the client changed: no wire, server or simulation.
**Please choose between `classic`, `a` and `b`.** Nothing is committed.

## What a player sees and feels

| | Off (today) | Classic | A, orbit | B, fly-by |
| --- | --- | --- | --- | --- |
| First picture | Cockpit | In front of your ship, looking back at the station | In front and to the side, ship and open bay together | From a post ahead, through a long lens: your ship comes at you out of the bay |
| Next 3 s | Cockpit | The camera flies ahead of you; the station shrinks | One slow swing round to the stern | You fly past; the camera turns with you and catches up |
| Way back | None | 1 s glide that turns round and passes through your own hull | Slides into the cockpit from behind; the hull fades as it gets close | The same, a little sooner |
| Cockpit complete at | 0 s | 4.0 s | 4.0 s | 4.0 s |
| Keyboard steering | At once | **After 3.0 s** | At once; the cockpit is back 0.4 s later | At once; the cockpit is back 0.4 s later |

If you fly in the chase view, every look returns there, in 2 s instead of 1 s, as in the original.

**Classic**, one picture every 0.4 s:
![Classic](docs/reports/LV1_assets/classic.jpg)
**A**:
![A](docs/reports/LV1_assets/a.jpg)
**B**:
![B](docs/reports/LV1_assets/b.jpg)
**Big hull (Flagship, 400 units)**, A, then B:
![A, big hull](docs/reports/LV1_assets/a-big.jpg)
![B, big hull](docs/reports/LV1_assets/b-big.jpg)
**Nine garrison models**, look A at 0.3, 1.3 and 2.4 s:
![Stations](docs/reports/LV1_assets/stations.jpg)

Not for the commit, in `.scratch/LV1/`:

| File | Content |
| --- | --- |
| `clips/lv1-off.mp4`, `clips/lv1-classic.mp4`, `clips/lv1-a.mp4`, `clips/lv1-b.mp4` | Ga'Taraan Adv Fighter from a Ga'Taraan garrison, from the hangar doors to 2 s after the cockpit is back; 1280x720, 1.1 to 1.6 MB |
| `clips/lv1-classic-big.mp4`, `clips/lv1-a-big.mp4`, `clips/lv1-b-big.mp4` | The same with the Flagship |
| `clips/lv1-a-chase.mp4` | A for a player who flies in the chase view |
| `still/lv1-classic-4k-1.00.png`, `still/lv1-a-4k-1.00.png`, `still/lv1-b-4k-0.90.png` | One still per look, 3840x2160, without HUD |

## Recommendation: A for play, B for the trailer

- **A** shows ship and station well in every picture, turns gently (at most 90 degrees a second with ordinary hulls), and never takes the controls away.
- **B** is the stronger single shot. But the camera whips round as you pass: up to about 185 degrees a second with a fighter, 267 with the smallest hulls.
  That is good once in a trailer and tiring at the tenth launch.
- With a hull as long as the station (Flagship), both come in from above and tip forward quickly at the end: about 0.3 s, up to 230 degrees a second in A.
- **Classic** is right for players who want the original. Its price is 3 s in which the keyboard does not steer, just outside your own base.
- The default is `classic`, as the brief asks. I would change it to `a`.

## Every difference in control

Measured in the real game: same ship, same key, held through a launch.

| Test | Off (today) | Classic | A | B |
| --- | --- | --- | --- | --- |
| Turn left held from 0.5 s: turned at 1, 2, 3 s | 26.3, 86.3, 146.3 degrees | **0, 0, 0** | 26.3, 86.3, 146.3 | 26.3, 86.3, 146.3 |
| The same at 3.5 and 4.5 s | 176.3, then on round | 26.9, 86.9 | as off | as off |
| Throttle to zero at 1.0 s | Stopped at 3.0 s | the same | the same | the same |
| Speed after 5 s, only the booster key held | 94 to 95 | the same | the same | the same |

Speeds vary by up to 2 units a second between two runs of the same look, because a run may start one simulation step later.
The booster key made no difference between the looks, but this ship did not speed up in any of them, `off` included: **boosting during the
view is not proven by measurement**. Its key is not blocked in the code.

**Classic, A and B against today**

- Leaving a **station** sets full throttle and ends coasting, as the original does (`WinTrek/trekigc.cpp:2922-2924`). Today the throttle stays where you
  had it. A stick's own throttle counts again when you move it (`WinTrek/WinTrek.cpp:10858-10869`). Leaving a carrier changes neither
  (`WinTrek/trekigc.cpp:4238`).
- The carrier launch already had an outside view. With `off` it is the one of today.

**Classic, as the original**

- Not heard for 3 s: keyboard steering and throttle up/down (`WinTrek/Treki.h:140-143`, `WinTrek/WinTrek.cpp:10893-10936`), and every command key such
  as targets, ripcord, cloak, autopilot and views (`:8757-8762`). Chat, help, the mouse switch and screenshots work (`:9279-9345`).
- Heard: mouse and stick steering (`:7593-7612`), guns, missiles, booster, mines, chaff, thrusters, throttle presets, match speed
  (`:8253-8370`, `:10939-10975`).
- **Nothing the player does ends it.** Only time does (`:7673-7678`); damage does not.

**Classic, not as the original**

- A wall pulls the camera in. The original's camera goes through it.
- Docking or a warp ends it at once. In the original the hangar waits for the view to end (`WinTrek/trekigc.cpp:2853`).
- In the original a joystick button with a command on it still works (`WinTrek/trekinput.cpp:1008-1025`). I did not test this in the port.
- Keys only the port has keep working.

**A and B: the way out I added.** Steering (key, mouse, or a stick moved by more than a fifth), firing, a view key or a ripcord ends the view. The ship
obeys from the first moment; the picture follows in 0.4 s. A view key does only that. A key you already held at the launch does not count.
Booster, thrusters and throttle work without ending it. Escape opens the menu.

## Who gets it, and what ends it

- **Not shown:** in VR, to observers and turret gunners, in lessons, in recordings and measurements, on automatic flights, and for a ship that starts in space.
  Bots and headless clients have no camera.
- **A gunner aboard** sees the whole shot in the original, because the message that starts it goes to gunners too (`clintlib/appmsg.cpp:1044-1049`). Here a gunner keeps the
  turret view, as today and as the brief asks.
- **Death** replaces it with the death view (`WinTrek/trekigc.cpp:3101-3106`). Docking, a warp, or leaving the game ends it at once.
- **HUD:** both HUDs show place, lives, chat, target and map, but no gauges, crosshair or radar marks until 3.0 s, as the original
  (`WinTrek/WinTrek.cpp:6625-6640`).
- **Sound** is heard from the camera, as in the original (`WinTrek/WinTrek.cpp:646-691`).
- **Hangar doors:** their 0.7 s run when you point at the launch pane (`hangar.mdl:12`, `engine/frameimage.cpp:470-489`). They do not delay the launch.
- **Spawn guard:** the server's 8 s re-dock pause starts at the launch (`src/Allegiance.Core/Model/Sector.cs:2231`). It outlasts the view, so drifting does not
  put you back in the hangar during it.

## Walls

- 1,377 simulated launches from every station model and opening (68 types have openings), with an Observer (2 units), a Miner (25) and a Flagship (400), in each look. No picture
  is inside a station.
- 36 carrier launches and 15 patterns of rocks round the exit: clear.
- A and B fly the way ahead in advance and choose left or right, above or below, near or wide. In 12 cases, all A or B with the Flagship, no way
  is quite free and the camera is pulled in, to 65 % of its distance at worst (`ss99`, look B). Half of them are stations without an opening.
- Three errors showed only in pictures and path numbers of the real game, and are fixed: the camera flew through a station whose shape was not loaded yet, look B lost a big
  hull from the picture after 2 s, and look A twitched for one picture as it entered the hull.

## Cost

About 3.1 ms once at the launch beside a station and 40 rocks, then 0.035 ms a picture. No memory is allocated per picture.

## The camera path, for Blender

- Units are the game's. The origin is the ship's middle at the launch. x is starboard, y up, z astern, so the ship flies towards **-z**. For Blender use
  (x, -z, y).
- The camera is upright and does not roll, except for a few degrees in the turn into the cockpit in `classic`. FOV is the game's own camera angle: the angle from the bottom to the top of the picture. In Blender set Sensor Fit to Vertical.
- The ship in these runs has radius 7 (length 14). It leaves at 46 to 48 units a second and nears its top speed: 60 after 1 s, 72 after 2 s, 81 after 3 s.
- For another hull, scale the camera's distance from the ship with the radius. A and B add 3 units to it, and B's post adds 10 to the side.
- Each picture (30 a second) with exact position, direction and up: `docs/reports/LV1_assets/path-classic.csv`, `path-a.csv`, `path-b.csv`, and
  `path-a-big.csv`, `path-b-big.csv` for the Flagship.

### A, orbit

A direction from the ship and a distance, both eased. The angle from the stern goes from 158 to 4 degrees, slow at both ends, and the height from 7 up
to 20 degrees and back. Distance is 4.8 radii at the ends and 3.9 abeam. It looks a little towards the station until 2.6 s. From 2.85 s the distance goes to zero.

| Time, s | Ship has flown | Camera from the ship: starboard, up, astern | Looks towards | FOV |
| --- | --- | --- | --- | --- |
| 0.0 | 0 | 13.6, 4.5, -33.7 | -0.33, -0.11, 0.94 | 50 |
| 0.2 | 10 | 13.2, 5.8, -32.5 | -0.32, -0.15, 0.93 | 50 |
| 0.4 | 20 | 13.0, 7.0, -31.2 | -0.33, -0.18, 0.93 | 50 |
| 0.6 | 31 | 13.4, 8.0, -29.7 | -0.35, -0.21, 0.91 | 50 |
| 0.8 | 42 | 14.7, 8.9, -27.8 | -0.39, -0.24, 0.89 | 50 |
| 1.0 | 54 | 16.8, 9.5, -25.4 | -0.46, -0.27, 0.84 | 50 |
| 1.2 | 66 | 19.7, 10.0, -22.1 | -0.56, -0.29, 0.78 | 50 |
| 1.4 | 79 | 23.0, 10.3, -17.7 | -0.68, -0.31, 0.67 | 50 |
| 1.6 | 92 | 26.0, 10.4, -11.9 | -0.80, -0.32, 0.51 | 50 |
| 1.8 | 106 | 28.1, 10.3, -4.9 | -0.90, -0.34, 0.26 | 50 |
| 2.0 | 120 | 28.4, 10.1, 3.0 | -0.94, -0.34, -0.04 | 50 |
| 2.2 | 135 | 26.8, 9.7, 11.0 | -0.88, -0.32, -0.34 | 50 |
| 2.4 | 150 | 23.2, 9.2, 18.3 | -0.75, -0.30, -0.59 | 50 |
| 2.6 | 165 | 18.1, 8.3, 24.4 | -0.57, -0.27, -0.77 | 50 |
| 2.8 | 181 | 11.7, 6.8, 29.2 | -0.36, -0.21, -0.91 | 50 |
| 3.0 | 197 | 5.8, 4.5, 31.3 | -0.16, -0.12, -0.98 | 50 |
| 3.2 | 213 | 1.9, 2.0, 25.7 | -0.05, -0.05, -1.00 | 50 |
| 3.4 | 230 | 0.4, 0.5, 12.4 | -0.01, -0.01, -1.00 | 50 |
| 3.6 | 247 | 0.0, 0.1, -2.4 | 0.00, 0.00, -1.00 | 50 |
| 3.8 | 264 | 0.0, 0.0, -12.0 | 0.00, 0.00, -1.00 | 50 |
| 4.0 | 281 | 0.0, 0.0, -14.0 | 0.00, 0.00, -1.00 | 50 |

### B, fly-by

The camera stands still at (24, -4.2, -77.4) until 1.3 s: 2 radii and 10 units to the side, 0.6 radii below, where the ship passes at 1.35 s. The lens opens
from 24 to 50 degrees meanwhile. Then it catches up to 4 radii behind the ship by 2.4 s, and goes in from 2.5 s.

| Time, s | Ship has flown | Camera from the ship: starboard, up, astern | Looks towards | FOV |
| --- | --- | --- | --- | --- |
| 0.0 | 0 | 24.0, -4.2, -77.4 | -0.30, 0.05, 0.95 | 24 |
| 0.2 | 10 | 24.0, -4.2, -67.5 | -0.33, 0.06, 0.94 | 24 |
| 0.4 | 21 | 24.0, -4.2, -56.9 | -0.39, 0.07, 0.92 | 26 |
| 0.6 | 32 | 24.0, -4.2, -45.8 | -0.46, 0.08, 0.88 | 32 |
| 0.8 | 43 | 24.0, -4.2, -34.2 | -0.57, 0.10, 0.81 | 40 |
| 1.0 | 55 | 24.0, -4.3, -22.0 | -0.73, 0.13, 0.67 | 46 |
| 1.2 | 68 | 24.0, -4.3, -9.4 | -0.92, 0.16, 0.36 | 50 |
| 1.4 | 81 | 24.0, -4.3, 3.7 | -0.97, 0.17, -0.15 | 50 |
| 1.6 | 95 | 23.8, -4.2, 17.8 | -0.79, 0.14, -0.59 | 50 |
| 1.8 | 109 | 20.2, -3.6, 29.6 | -0.56, 0.10, -0.82 | 50 |
| 2.0 | 123 | 13.7, -2.4, 33.5 | -0.36, 0.07, -0.93 | 50 |
| 2.2 | 138 | 7.9, -1.4, 31.5 | -0.21, 0.04, -0.98 | 50 |
| 2.4 | 153 | 4.5, -0.8, 30.6 | -0.11, 0.02, -0.99 | 50 |
| 2.6 | 168 | 2.5, -0.4, 30.8 | -0.04, 0.01, -1.00 | 50 |
| 2.8 | 184 | 1.1, -0.2, 28.4 | -0.01, 0.00, -1.00 | 50 |
| 3.0 | 201 | 0.3, -0.1, 21.6 | 0.00, 0.00, -1.00 | 50 |
| 3.2 | 217 | 0.0, 0.0, 11.3 | 0.00, 0.00, -1.00 | 50 |
| 3.4 | 234 | 0.0, 0.0, 0.3 | 0.00, 0.00, -1.00 | 50 |
| 3.6 | 251 | 0.0, 0.0, -8.5 | 0.00, 0.00, -1.00 | 50 |
| 3.8 | 268 | 0.0, 0.0, -13.1 | 0.00, 0.00, -1.00 | 50 |
| 4.0 | 286 | 0.0, 0.0, -14.0 | 0.00, 0.00, -1.00 | 50 |

### Classic

From the ship, 6 radii along the line away from the station's middle, and 0.75 radii to the side; it looks along that line at the station
(`WinTrek/WinTrek.cpp:6848-6883`, `:7199-7206`).

| Time, s | Ship has flown | Camera from the ship: starboard, up, astern | Looks towards | FOV |
| --- | --- | --- | --- | --- |
| 0.0 | -0 | -4.8, 1.4, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 0.2 | 10 | -4.8, 1.4, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 0.4 | 21 | -4.9, 1.3, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 0.6 | 32 | -4.9, 1.3, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 0.8 | 43 | -4.9, 1.3, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 1.0 | 55 | -4.9, 1.3, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 1.2 | 68 | -4.9, 1.2, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 1.4 | 81 | -4.9, 1.2, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 1.6 | 95 | -4.9, 1.2, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 1.8 | 109 | -4.9, 1.1, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 2.0 | 123 | -4.9, 1.1, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 2.2 | 138 | -4.9, 1.1, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 2.4 | 153 | -5.0, 1.1, -42.0 | -0.01, -0.03, 1.00 | 50 |
| 2.6 | 168 | -5.0, 1.0, -42.0 | -0.01, -0.02, 1.00 | 50 |
| 2.8 | 184 | -5.0, 1.0, -42.0 | -0.01, -0.02, 1.00 | 50 |
| 3.0 | 201 | -5.0, 1.0, -42.0 | -0.01, -0.02, 1.00 | 50 |
| 3.2 | 217 | -4.5, 0.9, -24.4 | -0.30, -0.02, 0.95 | 50 |
| 3.4 | 234 | -3.2, 0.7, -10.5 | -0.89, -0.02, 0.46 | 50 |
| 3.6 | 251 | -1.7, 0.3, -6.2 | -0.88, -0.01, -0.47 | 50 |
| 3.8 | 268 | -0.5, 0.1, -10.2 | -0.29, 0.00, -0.96 | 50 |
| 4.0 | 286 | 0.0, 0.0, -14.0 | 0.00, 0.00, -1.00 | 50 |

## Changed records

- `docs/parity/parity-matrix.csv`, row "Buy and launch own ship": the camera lines are gone from its source, because it never covered them. A new row "Three seconds seen from
  outside" has them, with weight 1.
- New rows in `docs/PORT_ADDITIONS.md` and `docs/VISUAL_OPTIONS.md`, a new entry in `GLOSSARY.md`. Tool: `tools/lv1-launch-proof`.

## Gate

| Check | Result |
| --- | --- |
| Whole solution | 0 warnings, 0 errors, on the final code |
| `tools/lv1-launch-proof` | builds, 0 warnings |
| New tests, alone, final code | 44 of 44, three times |
| One fast suite (`tools/run-tests.sh --tier fast`, under xvfb) | 21,377 passed, **8 failures**, see below; 27 tests over the time limit, none of them new ones |
| Glossary links, register of additions, parity scorecard | pass |

| Failure in the suite | Cause |
| --- | --- |
| `P1124HudWiringTests.Every_desktop_adapter_argument…`, in two projects | **Mine, fixed after the suite.** The test reads the source text of the HUD call, which I had reworded. It passes in both projects now |
| `P1091HudOverlapTests…` 1920, Classic and Modern | Known, same hashes as in `docs/TEST_FLAKES.md` |
| `P1098SkyTests…` black, native, hd | Known, same hashes as in `docs/TEST_FLAKES.md` |
| `NpcAutoLaunchLiveTests.Docked_npc_miner…` | Known, timing under load; alone it passes 3 of 3 |

- I did not run a second full suite after the P1124 fix, because the brief allows one. I ran that test in both projects, all tests with "Hud" in the name, the option tests and
  the new tests. Of these only the five known picture failures and the four below failed.
- `MA027CockpitInteriorTests.No_pixel_of_a_contact…` (4 cases, not in the fast tier) fails, but not because of this work: `tools/ma027-cockpit-proof/Checks.cs:377` does not know the
  field `Lifespan` that commit `ceed9b391` (FX4) added. All picture comparisons before that point showed 0 changed pixels in the case I looked at. I left the tool alone.
- `scripts/publish-guard.sh` checks commits, so it has nothing to check yet. I searched the new files for home paths, addresses and e-mails: none.

## What needs a person at the controls

1. **Feel.** Ten launches with each look. Does `classic` without keyboard steering annoy you? Is A still pleasant at the tenth launch?
2. **A stick or gamepad,** also with a throttle lever: full throttle at the launch until you move it, and no accidental way out from a stick that trembles.
3. **The booster** during the view, with a ship that has one.
4. **Sound** while the camera moves. My runs had no sound device.
5. **A real graphics card and a live server** with some delay. My runs used software drawing and a server in the same process.
6. **Android** shares this code and has the option, but was neither built nor tried.
