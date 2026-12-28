# HH1 — sparks and electric arcs on a hit hull

Option `visuals.hullHits.look` (Options, Visuals, row "Hull hits"): `classic` (default) or `a`. No message, rule or sound was changed.

## What the player sees

With `a`, once the shield is down and a shot reaches the hull:

- a small flash and a spray of thin sparks along the hit's normal, white-hot, then orange, then dark red, gone within a second;
- light on the plating round the hit, and a hot point that cools;
- one to three jagged blue-white arcs that crawl over the hull for 0.3 to 0.8 seconds and strike anew about fourteen times a second.

A hit that the shield takes looks exactly as before. Stronger rounds and larger ships give a larger effect, within limits. Many hits on one
place keep it hot, but each further hit throws fewer sparks, so it does not become a white ball.

- **Own ship from outside:** the same, at three quarters of the light.
- **Cockpit:** a few sparks at the side of the view. Nothing within 24 degrees of where the pilot looks; a hit from behind shows nothing.
- **Cloaked ship:** sparks at the hit, which `classic` also marks today. No light and no arcs on the hull, and the sparks do not take on
  its speed.

## Is classic as large and as bright as native? Yes

Checked in the native source and measured; **no repair was made**, because the flash is neither too small nor too dim.

| | Native | Port |
|---|---|---|
| Size | half size 0.1 + 10 x age, up to 2.0 (`effect/efgeo.cpp:718-724`) | the same |
| Colour and blend | white, added (`engine/RasterD3D9.cpp:295-302`) | the same |
| Brightest point | the picture's own 242 of 255 | adds 232 |

At 1920x1080 and at 3840x2160 the hit covers the same share of the picture (0.173 % and 0.174 %) and adds the same light. It looks modest
because the picture itself is mostly dark: a small burst and one long thin spark, 7 of 255 on average.

Three things do differ from native. None makes the flash smaller or dimmer, so I only note them:

1. The `fx11bmp` picture is turned by 90 degrees: the long spark lies along the hull instead of standing up from it
   (`engine/context.cpp:211-250` against `HullHitSparkRenderer.DrawFlashes`).
2. Native's flash travels with the ship (`effect/thinggeo.cpp:1573-1582`); the port's stays where the hit was.
3. Native picks the card's second axis in the eye's space (`engine/context.cpp:2322-2336`), the port in the world's.

*Added at the merge:* the first two were repaired in `next` on the same day, before this work was merged (`HullHitSparkRenderer`,
`HullHitSparkParticles.MoveFlash`), and `classic` is that repaired flash. The pictures and hashes of this report show the older one.

## Which damage shows it

| Damage | Message | Look `a` |
|---|---|---|
| Shots, beams, Crystal Lance | hull hit (213) | yes |
| Collisions | collision (216), without who took damage | sparks and arcs, only on a ship whose shield is at zero |
| Missiles, mines, rounds with a blast | none; they send an explosion | no |
| A hit on a rock | hull hit (213) | stays classic: no plating |

The collision row is an addition: native shows no hull hit there. The brief's claim that message 213 carries neither damage nor weapon is
right. The client therefore takes the strength from the shooter's nearest round that it knows, and a low middle value when it knows none.

## Design

- **On the hull.** At a hit, 49 lines are sent through the drawn model and give a 7 x 7 height map in the ship's own axes. Light and arcs
  are laid on that map, so they turn and fly with the ship at no further cost. I chose this over a flat disc, which floats off curved hulls,
  and over following the triangles each frame, which costs more and looks the same at this size.
- **Place.** The server's place is slightly ahead of or behind the drawn ship. The place is found anew on the drawn model along native's
  normal; if that line passes through a gap between wing and body, the nearest hull beside it is taken.
- **Models.** Classic and remodelled ships, pods, probes and bases use the model they are drawn with. A large model is prepared on another
  thread, normally while the shield still takes hits. Until it is ready, and for hulls without an original model, there are sparks alone.
- **Limits.** 1,024 sparks, 48 spots, 5 spots a hull, 64 arcs, 6 new height maps a frame. Arcs fade with distance; everything is gone at
  2,600 units.
- **Drawing.** At most 3 draw calls, one 256 x 256 picture made in code, no new shader. The colours go above white, so HDR and bloom make
  them glow; without them they are drawn plainly.
- **Falls back.** Low effects: sparks alone. Browser and Android: classic.

Code: `HullHitLook.cs` (numbers), `HullPatch.cs`, `HullHitBursts.cs`, `HullHitQuads.cs`, `HullHitLookRenderer.cs`, `HullSurfaces.cs` in
`src/Allegiance.ClientCore.Game/Rendering/`, and `Game1.HullHitLook.cs`.

## Cost

**Software rendering on the processor (llvmpipe), 1920x1080, not a graphics card.** This is the time of the effect's own drawing, not of the
whole frame. Hits are spread over 8 fighters; the middle of 15 rounds of 10 draws, after 1.2 seconds of hits.

| Hits a second | Distance | classic ms | classic draw calls | `a` ms | `a` draw calls | arcs |
|---|---|---|---|---|---|---|
| 1 | 70 | 0.02 | 2 | 0.19 | 3 | 2 |
| 20 | 70 | 0.16 | 52 | 0.71 | 3 | 17 |
| 100 | 70 | 0.72 | 256 | 1.91 | 3 | 32 |
| 400 | 70 | 1.43 | 514 | 2.15 | 3 | 42 |
| 1 | 800 | 0.20 | 2 | 0.13 | 3 | 0 |
| 20 | 800 | 0.17 | 52 | 0.30 | 3 | 0 |
| 100 | 800 | 0.95 | 256 | 0.56 | 3 | 0 |
| 400 | 800 | 1.37 | 514 | 0.88 | 3 | 0 |

At 400 hits a second the limits hold (1,024 sparks, 30 spots). Drawing allocates nothing in `a`; `classic` allocates up to 20 KB a frame.
With the option on `classic`, the new code does no drawing at all. Not measured: the work at the moment of a hit, and any real graphics card.

## Proof

`tools/hh1-hull-hits-proof` flies the real game window against a frozen server. It needs the artwork; its options are at the top of
`Program.cs`. I looked at every picture and at frames of the clip. They are in `.scratch/HH1/final/`, which git ignores, because they show original art:

| File | Shows (left `classic`, right `a` where both are there) |
|---|---|
| `distance.png` | fighter at 45, 150 and 500 units, bomber |
| `fourk.png` | fighter at 3840x2160 |
| `planet.png` | fighter and bomber before a bright planet |
| `t1.png` | fighter and bomber, `a` only |
| `t2.png` | base, probe, hull hit beside a shield hit, 60 hits in a second; `a` only |
| `base.png` | base from 700 units; the lower row, from 300, does not show the hits |
| `own.png`, `own2.png` | chase view, cockpit, cloaked ship |
| `clip-a-0.mp4` | 5 seconds: bursts on a turning fighter |

- **`classic` is unchanged:** compared with the base commit by the hash of the whole picture. Identical: fighter with one and six hits,
  fighter beside a shield hit, chase view, cockpit, base and probe. Base and probe have two or more possible pictures from one run to the
  next in the same build; both builds gave the same ones. A fast-flying ship differs between two runs of the *same* build, so it could not be compared.
- **A shield hit shows nothing new:** six absorbed hits give the same picture hash with `classic` and `a`.
- **Tests:** `HH1HullHitLookTests`, 12 tests: setting, profile, options row, sparks and arcs at the point, arcs follow the ship, times,
  strength and size, limits, distance, cloak, Low effects, cockpit, no allocation.

## Checks

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tests/Allegiance.Core.Tests`, browser client, `tools/hh1-hull-hits-proof`, each by itself | 0 warnings, 0 errors |
| New tests, three times alone | 12 of 12 each time |
| One fast suite, 22,463 tests | **the run is red**: 7 failed, 10 not executed, 21 over the time limit of 10 s (none of them HH1's) |
| `check-port-additions.py`, `check-glossary-links.py` | pass |

The seven failures:

| Test | Cause |
|---|---|
| `RendererDisposalGuardTests.Every_disposable_renderer_field...` | **mine**: the new renderer was disposed, but missing from the test's own list. Added; passes 3 of 3 alone |
| `NL1ModelLightsTests.Queueing_lights_allocates_nothing` | counted 6,192 bytes once; passes 3 of 3 alone. Not in `docs/TEST_FLAKES.md`, and it runs none of this code; probably noise under load |
| `P1098SkyTests.Sky_and_both_HUDs_match...` black, native, hd | known: the three hashes in `docs/TEST_FLAKES.md` |
| `P1091HudOverlapTests.Painted_mount_rows...` 1920, Classic and Modern | known: the two hashes in `docs/TEST_FLAKES.md` |

I did not run the whole suite again after the correction, because the brief asks for one run. I did not add the NL1 failure to
`docs/TEST_FLAKES.md`. The live and perf tiers were not run.

## What a person has to look at

1. In a real fight on a real screen: is `a` clear enough at normal fighting distance (150 to 500 units)? There the arcs are only a few pixels.
2. A base: sparks and arcs are small beside it. Larger is one number (`HullHitShape.Unit`).
3. The cockpit: are the sparks at the edge helpful or in the way?
4. Frame time on a real graphics card, and one look in VR.
5. Remodelled ships. The pack is not on this machine, so I have no picture of one. The same goes for pods.
6. Whether `a` should become the default.

## Notes

- A sound would suit it: a very short, dry electrical crackle, much quieter than the hit itself, at most once every 0.3 seconds a ship.
- `classic` appears to emit its hits a second time for the second eye in VR; seen in the code, not changed.
- The line numbers of older `VisualFlags.cs` rows in `docs/PORT_ADDITIONS.md` are now 3 to 6 lines off; left alone to keep the change small.
