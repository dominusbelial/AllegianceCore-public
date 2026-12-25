# DS1 — damage and missile smoke as thick as native's

Damaged ships, stations and probes, and all missiles, now smoke as much as in the original. It looks the same at every frame
rate. There is no new option.

## What a player sees

![Before and after, every tier](docs/reports/DS1_assets/before_after.jpg)

Each row is one scene: a Ga'Taraan Adv Fighter at 80, 50 and 20 % hull, near and far; a garrison at 40 %; a Dumbfire, a Seeker
and a Nuke, near and far (the near tiles cut off the uppermost one). Columns: before and after on Native, Enhanced, Volumetric.

- **Missiles** changed most. They had a faint thread. Now they have a yellow flame and a long trail of smoke.
- **Damaged ships, Native tier:** the smoke was nearly invisible. It is now a clear cloud around the tail, about five times the light.
- **Damaged ships, Enhanced and Volumetric:** there was already as much smoke as in native, but in a few small, solid balls that
  flickered. It is now one soft cloud, larger and thinner. The amount is about the same (80 %: +16 %, 50 %: −15 %, 20 %: +1 %).
- **Stations:** the same smoke, in larger and softer puffs. It still hangs just off the hull, where SS1 put it.
- **Your own ship from outside, top tiers:** about twice the smoke of before, all around the hull.

![Own ship, cockpit, incoming missile, and the clip](docs/reports/DS1_assets/own_and_clip.jpg)

Clips, 6 s, 1280x720, 0.8 MB each, Volumetric tier (not in the commit): `.scratch/DS1/before-chase.mp4` and
`.scratch/DS1/after-chase.mp4`. A fighter weaves at 45 %, later 28 % hull with a Seeker behind it.

The flame burns a little behind the missile, not at its tail. Native does that: it starts from the place of the last picture
(`effect/thinggeo.cpp:802`). In a turn the trail swings outward, because the smoke keeps the missile's speed (`:833-836`, `:857-860`).

## The brief's claims, checked

| Claim | Result |
| --- | --- |
| Native uses 3 particles a picture, the port 1 | **Right.** `SmokeEffects` loads as 3 (`WinTrek/WinTrek.cpp:3293`) over the 1 in `effect/thinggeo.cpp:1679` |
| So the port's damage smoke has too few puffs | **Only for fast ships.** The count is `clamp(int(speed * dt), 1, 3)` (`:711-716`). At 60 fps that is 1 below 120 units a second, 2 from there, 3 from 180. Below 120 the port already had native's count |
| What was really missing | **Size.** Native's size is half a puff's side (`engine/context.cpp:211-224`). The port halved it once more, so each puff had a quarter of its area |
| Setting 2 of `SmokeEffects` means 2 particles | **No.** It means 1 particle and the performance mode (`WinTrek/WinTrek.cpp:5024-5033`) |
| Missiles may use "rocket" or "smoke" frames | **Only "rocket".** No missile model has a "smoke" frame, so that part of native has nothing to do |

**Missiles without a trail:** 5 of the 56 types in `PCore001.igc`: XRP Anti-Base 1 and 2, SRP Killer 1 and 2, Kinetic Torpedo.
Their models have no "rocket" frame, so native shows no trail either, and now neither do we. The other 51 smoke from their own
frames, in their own size. `tools/ds1-smoke-proof table` lists all.

## Numbers

Puffs alive for one damage vent, and particles alive for one missile (fire and smoke, size 0.83), at 30 / 60 / 144 fps:

| What | Speed | Native | Before | Now |
| --- | --- | --- | --- | --- |
| Damage vent | 0 | 11 / 21 / 50 | 11 / 21 / 50 | 21 / 21 / 21 |
| | 110 | 32 / 21 / 50 | 11 / 21 / 50 | 21 / 21 / 21 |
| | 130 | 32 / 42 / 50 | 11 / 21 / 50 | 42 / 42 / 42 |
| | 200 | 32 / 63 / 50 | 11 / 21 / 50 | 63 / 63 / 63 |
| Missile | 20 | 70 / 140 / 336 | 70 / 140 / 336 | 140 / 140 / 140 |
| | 60 | 210 / 280 / 336 | 70 / 140 / 336 | 279 / 279 / 280 |
| | 150 | 210 / 419 / 671 | 70 / 140 / 336 | 419 / 419 / 420 |

**The rule:** the number per second is what native has at 60 fps. Births are spread evenly in time, not per picture. So at
144 fps a slow damaged ship has *less* smoke than before: it had 2.4 times too much.

What the smoke does to the picture. "Light" is the brightness it adds; "left" is how much of the contrast in the picture stays
visible through it:

| Scene | Native tier, after | Volumetric, before | Volumetric, after |
| --- | --- | --- | --- |
| Fighter 80 % | 704, 100 % left | 802, 98 % | 933, 99 % |
| Fighter 50 % | 2016, 99 % | 2978, 96 % | 2545, 97 % |
| Fighter 20 % | 3344, 99 % | 3803, 94 % | 3843, 96 % |
| Garrison 40 % | 451 | 629 | 554 |
| Three missiles, near | 3855 | 598 | 4488 |

Enhanced and Volumetric draw this smoke the same way: one puff of their own for each native particle, 30 % as dense as their
other smoke. That was measured, not guessed.

## Does it get in the way?

- **Own cockpit:** native hides the own damage smoke from inside, also for a gunner aboard (`WinTrek/WinTrek.cpp:6602-6621`).
  Desktop did that for the pilot only, the Browser not at all. Both are fixed.
- **Incoming missile:** all smoke stays behind the missile (tested). Head-on you see the missile in front of its own flame, so it is
  easier to notice than before.
- **A target in its smoke:** on the top tiers it hides less than before, but 2 to 3 points more than native, because this smoke
  covers and native's only adds light.
- **Own ship from outside:** an earlier rule (P561) removed all smoke between camera and ship on the top tiers. With the new, thin
  smoke nearly nothing was left, so half of it now stays. 95 % of the contrast remains (97 % before).

## Large battles

| Battle | Wanted | Alive | Pool |
| --- | --- | --- | --- |
| 20 damaged ships, 5 vents each | 2,100 | 2,100 | 51 % of 4,096 |
| 100 / 200 / 400 damaged ships | 10,500 / 21,000 / 42,000 | about 3,900 | 95 % |
| 20 missiles | 8,388 | 5,850 | 95 % of 6,144 |
| 100 / 200 missiles | 41,940 / 83,880 | about 5,850 | 95 % |

About 37 such ships, or 14 fast missiles, fit in full. Beyond that a quarter of the pool is spread thinly over everyone and the
nearest get the rest in full. Native has 768 places for everything and drops the oldest (`effect/particlegeo.cpp:266`, `:314-327`).

## Cost

`tools/ds1-smoke-proof perf`, 1920x1080, **software rendering**, milliseconds per frame (time of the calls / until the picture is done):

| Scene | Native before | Native now | Enhanced, Volumetric before | now |
| --- | --- | --- | --- | --- |
| 20 damaged ships | 0.51 / 0.83 | 0.50 / 1.86 | 2.08 / 2.36 | 0.76 / 1.33 |
| 100 | 0.97 / 1.70 | 0.97 / 3.57 | 4.38 / 4.93 | 1.31 / 2.41 |
| 200 | 0.98 / 1.95 | 1.03 / 4.69 | 4.42 / 5.19 | 1.36 / 2.98 |
| 20 missiles | 0.22 / 1.09 | 1.13 / 1.71 | 0.82 / 2.48 | 1.53 / 1.68 |
| 100 missiles | 0.19 / 0.89 | 1.16 / 1.97 | 0.75 / 2.01 | 1.58 / 1.92 |

"Before" is the old way of drawing in the same run. The top tiers got cheaper: one puff per particle instead of three. No memory
is allocated per frame (1.3 MB before, with 100 or more damaged ships on the top tiers).

## Gate

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| Tools that use the changed classes (13) | all build. The full `tools/build-tools.sh` was **not** run: the disk is 95 % full |
| New and changed tests, 3 times alone | 143 of 143 desktop, 32 of 32 Browser, each time |
| Fast suite, once | 21,492 cases, **5 failed**, 9 not executed, 22 over the time limit (none of them DS1's) |
| Glossary links, port additions, parity scorecard | pass |
| Booster (BP1), four looks, two views | the same pixels as before |
| Lamps (NL1), three looks: fighter, station, undamaged probe | the same pixels as before |

The five failures are not DS1's:

- `P1091HudOverlapTests.Painted_mount_rows…` (2): the hashes already recorded in `docs/TEST_FLAKES.md`.
- `P1098SkyTests.Sky_and_both_HUDs…` (3): recorded there too. The code before DS1 gives the same three hashes on this machine.

Changed expectations in older tests: they expected exactly one new puff per call, born at that moment. Births are now spread over the
frame, for the reason in "Numbers". No recorded picture had to change.

## What needs a person

1. **Reviewer with a real card:** `tools/ds1-smoke-proof/bin/Release/net10.0/ds1-smoke-proof perf`. It takes about a minute. All my
   times are from a software renderer and say little about a real card.
2. **Owner, on Volumetric:** is the soft cloud on a damaged ship right, or too thin beside the old solid balls? The one number is
   `NativePuffOpacity` in `src/Allegiance.ClientCore.Game/Rendering/EnhancedSmokeSizing.cs`.
3. **Owner:** half of the own ship's smoke in the outside view (`NativePuffOverOwnShip`, same file) is my choice.

## How it is built

- `Rendering/NativeSmoke.cs`: the count, the even births, who gets the places of a full pool, and each missile model's exhaust.
- `Rendering/DamageDebrisParticles.cs`, `Rendering/MissileTrailParticles.cs`: the two pools use it. Each puff keeps its own turn and
  picture for life, as in native (`effect/particlegeo.cpp:237`). They were drawn anew every frame, which was the flicker.
- `Rendering/MissileMotionSmoother.cs`: the server sends no velocity for missiles. One interval between updates is off by up to
  a frame, and the trail showed that as scatter. The velocity is now fitted over six updates.
- Missiles light up after their ready time (`Igc/missileigc.cpp:104`, `:363`), not at launch.
- The Browser uses the same code with its own small limits (384 missile particles, 128 damage puffs), so one fast missile fills its pool.
- Nobody has tried this in a live match. All pictures come from a frozen server with scripted flight.

## Seen on the way, not changed

- Native draws a missile's mesh scaled to the type's radius (`Igc/missileigc.cpp:72`); the port draws it unscaled, so a Seeker is
  about twice native's length.
- `ParticleDensityBudget` never refuses a puff when it is full, so `MaxSmokeOnScreen = 320` limits nothing.
- The default booster exhaust (`standard`) and the engine trail still use the halved puff size. BP1 owns them.
- Vents opened by one hit share a place in native (`effect/thinggeo.cpp:1358-1382`); ours are always spread.
