# HX1 — Hybrid explosions in large battles

`visuals.explosions.ejecta` with the raymarched new explosions ("hybrid"): fire, sparks, smoke, debris and the shock ring.

**Result:** in a large battle the hybrid explosions now cost the graphics card less than the plain new explosions, and the game thread
0.1 to 0.25 ms more. They end when the original's explosion ends. They are on by default in the New and Best looks.
**One target is missed:** with the camera inside the smoke of a large ship a frame can cost 4.3 ms more; the target was 3.

## Before and after

Arc Pro B50, milliseconds. "Flag off", "before" and "now" are the card's time for the whole frame, **median / 99th percentile**.
"Worst extra" is the largest difference between the explosion pass with and without the flag in the same frame. "CPU extra" is
the mean difference on the game thread for that pass.

| Picture, effects detail | Scene | Flag off | On, before | On, now | Worst extra, before | Worst extra, now | CPU extra, before | CPU extra, now |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 3840x2160 Medium | calm | 4.4 / 5.7 | 1.8 / 5.8 | **1.3 / 2.2** | +1.32 | -2.02 | +2.45 | +0.12 |
| 3840x2160 Medium | battle | 6.4 / 12.1 | 3.7 / 7.5 | **2.2 / 3.8** | +2.05 | +0.63 | +2.68 | +0.17 |
| 3840x2160 Medium | fill1 | 3.6 / 8.1 | 7.6 / 12.5 | **2.6 / 3.9** | +7.33 | +1.10 | +0.05 | +0.04 |
| 3840x2160 Medium | fill5 | 9.8 / 17.9 | 11.4 / 25.9 | **3.9 / 7.5** | +7.73 | 0.00 | +0.11 | +0.12 |
| 3840x2160 Medium | inside | 6.2 / 13.1 | 30.4 / 52.6 | **6.6 / 10.3** | +41.95 | +4.33 | +0.08 | +0.10 |
| 3840x2160 Medium | base | 8.9 / 11.7 | 6.2 / 8.7 | **2.6 / 3.1** | +2.89 | -1.14 | +0.09 | +0.05 |
| 3840x2160 Medium | far1 | 2.2 / 5.0 | 0.9 / 3.1 | **0.5 / 1.0** | +0.03 | +0.32 | +0.03 | +0.02 |
| 3840x2160 Medium | far5 | 4.4 / 6.0 | 2.1 / 6.5 | **0.8 / 1.8** | +0.83 | 0.00 | +0.09 | +0.05 |
| 3840x2160 Medium | far20 | 9.6 / 15.5 | 6.8 / 11.0 | **2.4 / 4.1** | +0.90 | 0.00 | +0.14 | +0.03 |
| 3840x2160 Medium | far100 | 17.2 / 20.2 | 11.1 / 16.9 | **3.7 / 5.8** | +1.05 | 0.00 | +0.38 | -0.09 |
| 3840x2160 High | calm | 5.1 / 6.6 | 2.4 / 6.5 | **1.9 / 3.8** | +1.85 | -0.82 | +2.54 | +0.17 |
| 3840x2160 High | battle | 7.3 / 13.1 | 4.6 / 8.6 | **3.5 / 5.7** | +2.19 | +0.99 | +2.85 | +0.24 |
| 3840x2160 High | fill1 | 4.2 / 8.8 | 9.2 / 14.5 | **3.5 / 6.0** | +8.11 | +2.09 | +0.06 | +0.06 |
| 3840x2160 High | fill5 | 10.8 / 18.6 | 15.1 / 31.5 | **5.1 / 8.9** | +11.88 | 0.00 | +0.16 | +0.19 |
| 3840x2160 High | inside | 7.0 / 13.2 | 34.6 / 57.6 | **7.7 / 11.5** | +45.27 | +4.67 | +0.10 | +0.14 |
| 3840x2160 High | base | 9.5 / 12.3 | 7.7 / 10.9 | **3.6 / 5.5** | +3.58 | -0.39 | +0.13 | +0.10 |
| 3840x2160 High | far1 | 2.7 / 5.6 | 1.5 / 4.0 | **1.1 / 2.6** | +0.05 | 0.00 | +0.04 | +0.03 |
| 3840x2160 High | far5 | 5.0 / 6.5 | 2.8 / 7.3 | **1.4 / 3.5** | +1.25 | 0.00 | +0.12 | +0.09 |
| 3840x2160 High | far20 | 10.4 / 16.1 | 8.0 / 12.1 | **3.3 / 5.0** | +1.19 | 0.00 | +0.21 | +0.09 |
| 3840x2160 High | far100 | 17.9 / 21.7 | 12.2 / 18.2 | **4.6 / 6.9** | +1.20 | 0.00 | +0.39 | -0.02 |
| 2560x1600 Medium | calm | 2.5 / 3.9 | 1.2 / 3.4 | **0.8 / 1.5** | +1.52 | -0.63 | +2.41 | +0.12 |
| 2560x1600 Medium | battle | 3.6 / 6.6 | 2.2 / 3.7 | **1.2 / 2.1** | +1.34 | -0.07 | +2.75 | +0.17 |
| 2560x1600 Medium | fill1 | 1.9 / 4.9 | 3.5 / 6.7 | **1.3 / 2.3** | +3.81 | +0.61 | +0.04 | +0.08 |
| 2560x1600 Medium | inside | 3.0 / 6.2 | 14.9 / 27.4 | **3.1 / 5.8** | +23.81 | +2.40 | +0.08 | +0.06 |
| 2560x1600 Medium | far20 | 5.4 / 9.0 | 3.4 / 6.4 | **1.3 / 1.9** | +0.84 | 0.00 | +0.13 | +0.06 |
| 5120x2160 Medium | calm | 5.7 / 7.2 | 2.0 / 8.4 | **1.5 / 3.5** | +2.60 | -1.40 | +2.40 | +0.12 |
| 5120x2160 Medium | battle | 8.4 / 16.6 | 4.7 / 11.4 | **2.8 / 5.3** | +2.55 | -0.23 | +2.65 | +0.16 |
| 5120x2160 Medium | fill1 | 3.8 / 8.4 | 9.0 / 14.3 | **3.3 / 5.5** | +9.18 | +1.70 | +0.05 | +0.05 |
| 5120x2160 Medium | inside | 8.9 / 17.6 | 39.5 / 69.3 | **8.9 / 13.5** | +54.84 | +4.89 | +0.07 | +0.10 |
| 5120x2160 Medium | far20 | 10.9 / 17.1 | 9.8 / 12.6 | **3.2 / 5.4** | +2.75 | 0.00 | +0.15 | +0.06 |

- `calm`: a recorded 200-player battle, 196 ships and 57 blasts a second in the sector. `battle`: the same with close blasts of every
  kind added. `fill1`, `fill5`: one and five blasts that fill the picture. `inside`: the camera in a large ship's blast. `base`: a base
  falls. `far1` to `far100`: that many blasts at 500 to 2000 units.
- "Before" is the look the owner had approved, with its longer smoke. A part of the gain comes from the shorter life.
- Each value is the median of the same frame in three passes, flag off and on by turns, on a fixed clock without vertical sync.

| Target (3840x2160 Medium, large battle) | Result |
| --- | --- |
| at most 1.5 ms more on the card | met: 4.2 ms less on average, worst frame +0.6 ms |
| at most 0.3 ms more on the game thread | met: +0.17 ms; it was +2.7 ms |
| no frame over 8.3 ms only because of the flag | met: 0 of 420, also with High and at 5120x2160 |
| no allocation per frame | nearly: about 0.1 to 0.3 KB more than with the flag off; the pass itself fell from 213 to 23 KB |
| no hitch at the first blast | nearly: the very first blast takes 12.9 ms in one frame, 9.0 with the flag off. Unchanged by this work |
| a screen-filling blast at most 3 ms more | met by `fill1` (+1.1) and `fill5` (none); missed by `inside` (+4.3; it was +42) |

To bring `inside` under 3 ms the fire would need fewer steps or an eighth of the resolution, and both can be seen. It was left.

## Low effects detail

Low keeps the simple explosions, so the flag changes nothing there. That makes Low the more expensive choice now: the simple
explosions use the older fire shader, which this work did not touch.

| Picture, effects detail | Scene | Flag off | On, before | On, now | Worst extra, before | Worst extra, now | CPU extra, before | CPU extra, now |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 3840x2160 Low | calm | 4.0 / 5.2 | 1.6 / 5.7 | **4.0 / 5.6** | +1.23 | +1.22 | +2.53 | 0.00 |
| 3840x2160 Low | battle | 6.1 / 11.6 | 3.9 / 8.4 | **6.1 / 11.5** | +2.55 | +1.42 | +2.73 | 0.00 |
| 3840x2160 Low | fill1 | 3.3 / 7.8 | 6.7 / 11.1 | **3.4 / 7.9** | +6.60 | +1.59 | +0.03 | 0.00 |
| 3840x2160 Low | fill5 | 9.8 / 18.0 | 9.2 / 23.2 | **9.9 / 17.7** | +5.05 | +1.49 | +0.08 | 0.00 |
| 3840x2160 Low | inside | 6.3 / 13.2 | 25.5 / 47.9 | **6.2 / 13.4** | +41.00 | +1.47 | +0.06 | 0.00 |
| 3840x2160 Low | base | 9.4 / 12.2 | 6.0 / 8.2 | **9.5 / 12.3** | +2.98 | +1.58 | +0.04 | 0.00 |
| 3840x2160 Low | far1 | 2.2 / 4.8 | 0.8 / 2.5 | **2.1 / 4.7** | +0.01 | +0.04 | +0.02 | 0.00 |
| 3840x2160 Low | far5 | 4.4 / 5.8 | 1.9 / 6.1 | **4.4 / 6.0** | +0.82 | +0.04 | +0.05 | 0.00 |
| 3840x2160 Low | far20 | 9.6 / 15.4 | 6.6 / 10.0 | **9.6 / 15.3** | +1.41 | +1.38 | +0.07 | 0.00 |
| 3840x2160 Low | far100 | 17.2 / 21.3 | 10.5 / 16.6 | **17.1 / 20.9** | +1.15 | +1.89 | +0.33 | 0.00 |

Compare `far100`: 17.1 ms at Low, 3.7 ms at Medium. Fire from the new shader without sparks, smoke and debris would fix that, but changes
how Low looks. It is a decision for the owner.

## Where the time went, and what was done

| Part, `battle`, 3840x2160 Medium | Card before | Card now | CPU before | CPU now |
| --- | --- | --- | --- | --- |
| Shock rings | 0.26 | 0.07 | 2.54 | 0.05 |
| Fire | 2.63 | 0.84 | 0.14 | 0.08 |
| Smoke | 0.16 | 0.37 | 0.04 | 0.04 |
| Sparks and debris | 0.03 | 0.02 | 0.02 | 0.02 |
| Gathering | 0 | 0 | 0.10 | 0.07 |

- **Shock rings:** one draw for all instead of one each; a small ring has fewer cells, one outside the picture none.
- **Fire:** the noise is read from a small repeating texture. Computed, it took 32 hashes a step. Hidden pixels leave the loop at once,
  and all balls of a pass go in one draw.
- **Smoke:** large puffs that together cover more than the picture are drawn at a quarter of the resolution and brought back along the scene's
  depth. In the battle the smoke costs a little more than before (+0.2 ms), most likely this way back; from inside it saves far more.
- **Length:** the blast ends at `ExplosionPreset.TotalDurationSeconds`: 4.25 s for a small ship, 5.25 s for a large one, 7.65 s for a large base.
- **A defect found on the way:** the fire's noise moved faster the longer the game had been running. After ten minutes each frame showed
  another pattern. It now runs on a fixed clock, so the fire boils more calmly than in a long session before.

## Pictures

2560x1600, Medium, at 0.1, 0.3, 0.8, 2 and 4 s. In each pair the upper row is before, the lower one now.

Small ship, then large ship, near:

![](HX1_assets/near.jpg)

Small ship at middle distance, then a large base, near:

![](HX1_assets/mid.jpg)

Size, brightness, smoke, sparks and ring are the same; the folds in the fire lie elsewhere, because the noise is a new one. Some near fire is
greenish yellow in both. With the flag off, 45 of 45 pictures from the card and 60 of 60 from the software renderer are byte-identical to before.

## How much a blast hides

Share of the picture behind a blast that is more than half hidden, as a multiple of the fireball's own disc. Without the flag the fire
only adds light and hides nothing.

| Seconds after the blast | 0.5 | 1.5 | 2.5 | 3.5 | 4 | 5 | 5.5 | 7 | 7.5 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Small ship | 0.8 | 1.2 | 0.9 | 0.5 | 0.3 | 0 | 0 | 0 | 0 |
| Large ship | 0.7 | 1.1 | 0.8 | 0.7 | 0.6 | 0.2 | 0 | 0 | 0 |
| Large base | 0.5 | 0.7 | 0.6 | 0.6 | 0.6 | 0.6 | 0.7 | 0.5 | 0 |

So a ship right behind a blast is hard to see for about 4 s (small ship) to 7 s (large base). Names, brackets and the radar are drawn over it.
(Software renderer, 960x600, Medium; the opaque text bar of the tool is subtracted.)

## Repeated with the final build

After the table a last change made the fire boil more calmly from inside and removed some arrays per frame. The heaviest scenes were
measured again (3840x2160, flag off -> on, median / 99th percentile): Medium `calm` 4.5 / 5.9 -> 1.3 / 2.3, `battle` 6.4 / 11.8 -> 2.2 / 3.7,
worst extra +0.5; High `battle` 7.3 / 12.9 -> 3.6 / 5.5, worst extra +0.3; `fill1` worst extra +1.6; `inside` worst extra +3.9, with 43 of its
frames over 8.3 ms only because of the flag. Game thread +0.18 ms in the battle.

## Defaults

| Effect | Original | New | Best |
| --- | --- | --- | --- |
| `explosions.ejecta` | off | on | on |
| `hud.preLock` | off | off | on |
| `finalShot` | on | on | on |

- The browser keeps `explosions.ejecta` and its own settings as they were.
- `finalShot` is no part of a look. With nothing to show the result came 0.2 to 0.3 s after the end of the match, with a replay 17 s. A new
  match or Escape ends the replay at once. Every match is now recorded to a temporary file, at most 512 MB, deleted when the game closes.
- **Players who come from 1.0.0 keep the old setting.** Their profile lists every switch, so `explosions.ejecta: false` looks like a choice,
  and their look then reads "Your own". Choosing New or Best again in the options sets the new defaults.

## Other effects of the battle launcher that no ready look has

Each switched on alone, `calm`, 3840x2160 Medium, whole frame on the card. Two runs without any change gave a median of 4.4 and 4.6 ms.

| Effect | Median | 99th percentile |
| --- | --- | --- |
| `space.hdrAces=on` | 4.6 | 6.3 |
| `trail.perEngine=on` | 4.5 | 6.3 |
| `engine.glowFromThrust=on` | 4.5 | 6.3 |
| `engine.glowFade=on` | 4.5 | 6.0 |
| `engine.nozzleGlow=on` | 4.5 | 6.2 |
| `ships.fullDetail=off` | 4.3 | 6.0 |

None can be told from the noise of the measurement, nor can those that only Best has (4.4 to 4.6 ms; `aleph.bombPulse` was not measured). The scene is a recording from one place, so an effect that needs a hit, an aleph or the
own engine close by may hardly have been drawn. `launchView=b` is a camera, it has no cost to measure. None was switched on.

## Not verified

- Only one graphics card was measured. Other cards, Windows and the browser were not.
- The battle is a recording played back, not a live match with the server and the bots on the same computer.
- The browser uses the new shaders only where it has the raymarched explosions, and was only checked by its tests.
- From inside a blast the picture changes from frame to frame as much as before (largest change 8.9 levels, before 8.8). Nobody has yet flown
  through one with this build.

## Measuring again

`tools/hx1-hybrid-cost` has the commands `cost`, `pictures`, `series` and `hide`; its first lines explain them.
