# EG1 — half spheres of light in the engines

The glow of the engines did not sit in the engines: on the Ga'Taraan ships it hung in the air behind them. Now every engine has a
seat, measured on the model that is drawn, and a lit half sphere comes out of it, with the original's star on top. You chose version B
of three on 2026-12-28.

![Before and after](EG1_assets/overview.jpg)

## What a player sees

| Look | Engines |
| --- | --- |
| New | Half spheres. They follow the throttle, as the original's glow does |
| Best looking | Half spheres. They also follow W and S, and every change is smooth (`engine.glowFromThrust`, `engine.glowFade`) |
| Original | The original's star alone, unchanged |

- The option is `engine.halfSphere` (Options, Visuals, **Z**). It is on by default; only the Original look turns it off.
- 0 percent, or S held with the rule of Best looking, is a dark engine. More power is a larger, hotter and brighter half sphere. Little power is a small hot spot in a deep colour of the side, not a darker ball.
- The glow colours the rim of the engine. Without that, the white rings painted on the Ga'Taraan fighter outshone it.
- Under the rule of Best looking, full throttle is only half of the range; W and the booster need the rest.

![Power, rule of Best looking: 0, 50, 100 percent, W, booster](EG1_assets/throttle.jpg)

Measured brightness of the half sphere on the Ga'Taraan fighter, seen at a slant with bloom and the wide light range (100 % = white):

| Rule of Best looking | 0, or S held | 50 % | 100 % | W held | Booster |
| --- | --- | --- | --- | --- | --- |
| Middle | 2 % | 77 % | 84 % | 89 % | 95 % |
| Edge | (paint) | 49 % | 64 % | 74 % | 88 % |

At 0 percent the edge shows the white paint of the engine itself, 53 %. The New look reaches the 50 and 100 percent columns at 25 and
50 percent of throttle, and is nearly white at full throttle.

## The old calm glow is gone

`engine.nozzleGlow` (NG4C) has no use any more and is removed. The half spheres have a **new** name, because every saved profile
contains `engine.nozzleGlow: false`, chosen or not: under the old name nobody who has played before would get them. The browser has neither: it draws the star with the side's halo, as before.

## Saved looks

A profile holds every option, not the name of the look. So a player who had picked Best looking would find "Your own" in the menu,
because two of its options are new. Now a profile from 1.0.0 that is exactly New, Best looking or Original gets that look as it is
today, once, with a line in the log. A profile that differs in any option of the look stays as the player left it; the half spheres
are then on, unless it has the original's engine glow. The table is in `src/Allegiance.ClientCore.Game/Rendering/SavedLooks.cs`; an
option that a later version adds to a look belongs in there too.

## The engines, measured

`tools/eg1-engine-proof table` compares the place that the original's glow uses (the "thrust" point of the model) with the opening that
is there: 158 hulls, 419 engines. Units are those of the model; a fighter's engine has a radius of about 0.27.

| | Classic ships | Remodelled ships |
| --- | --- | --- |
| Engines whose point is more than 0.1 beside or behind the opening | 142 on 66 hulls | 67 on 37 hulls |
| Engines whose old measured radius was under 80 % of the real one | 57 | 196 |
| Openings / flat ends / not made out | 101 / 318 / 0 | 351 / 64 / 4 |

| Ship | Point behind the opening, classic | remodelled | Radius before, remodelled | Radius now |
| --- | --- | --- | --- | --- |
| Ga'Taraan fighter `wc_gtfig` | 0.48 | 0.32 | 0.08 | 0.27 |
| Ga'Taraan interceptor `wc_gtint` | 0.51 | 0.39 | 0.22 | 0.27 |
| `faohshcar` | 1.09 | under 0.1 | | |
| `cap404` | 0.85 | 0.15 | 0.11 | 0.18 |
| `cap403` | 0.05, and 0.15 beside | 0.19, and 0.15 beside | 0.27 | 0.45 |
| `raincarr` | 0.49 | 0.49 | 0.19 | 0.19 |

- The old measure stopped at the first thing it met: a plug or an inner ring made the opening too small. The new one looks at the engine from behind as a map of depths, finds the rim, and follows a slanted or an oval one.
- Not made out, so the half sphere has the default size at the model's point: `bom01b` (two engines), `dn_fadrshcon`, `fig03`. On `fig03` it is partly hidden in its ring.
- The flames of the booster now start at the same seat. They keep their size: on remodelled ships that is still the default 0.22, because their size is measured after the geometry has been dropped. That was so before; not changed here.

## The dark arc over the right exhaust

Reproduced on the scout. It is not a fault in the model: the star is a flat picture at the engine, and seen from slightly above, the
upper lip of the rim stands nearer to the camera and covers it. The new glow is moved towards the eye, so the arc is gone. The look
Original still has it, as the original does.

## Cost

Arc Pro B50, 3840x2160, 400 ships with 950 engines, only the glows drawn and nothing hidden behind a hull. Mean of two runs, on
the computer with other light work, so read them as about right. Milliseconds a frame:

| | Star and halo, processor | Half spheres, processor | Star and halo, all | Half spheres, all |
| --- | --- | --- | --- | --- |
| Battle, 60 to 3,000 units away | 0.13 | 0.25 | 0.15 | 0.32 |
| All 400 within 400 units, the worst case | 0.13 | 1.01 | 0.33 | 1.42 |

"All" is the time until the picture is finished. One draw call for the rims, one for the half spheres, one for the halos, one for the
stars (a second one for the half spheres when very many are near). No new memory per frame. Far away a half sphere is a soft spot in
the halos' draw call. The seats are measured in the background: about 0.2 seconds for the largest model, nothing in flight; until
then a ship has the star.

## Checked

- The whole solution builds without warnings, the browser and the picture tools included.
- Client tests, on a computer without a graphics card: 9,729 passed, 8 skipped, 5 failed; browser tests: 1,026 passed. The five
  (`P1098SkyTests`, three; `P1091HudOverlapTests` at 1920, two) compare pictures by checksum, and also fail there in two other branches
  without this change. On the computer with the Arc Pro B50 they pass, with and without this change.
- The Original look, the star with the side's halo, distant stand-in ships and missiles: 16 pictures of four ships, on the Arc Pro B50, are the same to the last bit as before the change.
- New tests: `EG1EngineBulbTests` (seats, sizes, steps of power, colours, looks) and `SavedLooksTests` (every look, an own mix, saved once).

## Not verified

- How it looks to you in flight. Every picture here comes from `tools/eg1-engine-proof`, which runs the real game but places the ships itself.
- VR, and Android.
- The hull inspector (`--inspect`) does not draw the half spheres.
- Cost on other graphics cards than the Arc Pro B50.
