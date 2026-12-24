# PL3 — the planet picture in the older skies, at the native size

## What a player sees

The map's planet picture now stands at the size the original draws it: at the
usual radius 125 it is a 34.7°-wide square (was 12.5°), about two thirds of the
screen height in a 50° field of view. The picture's own detail reads: bands,
storms and the great red spot of `nebplnt33bmp` resolve at 1920x1080 without
visible pixelation (the 2048² art is downsampled about 2.8 times). The night
side stays the colour-keyed cut-out it always was — stars show through it —
because the client keys near-black pixels the same way as before. All three
older sky tiers change together because they share one poster:
`NativeSkyRenderer.cs:220`, `HdSkyRenderer.cs:201` and `BlackSkyRenderer` all
draw through `PlanetPoster`. The new painted planets (`Rendering/Sky/Planet*`),
the sky domes and the sun are untouched.

## The formula, with sources

Native passes the cluster's `planetRadius` as a poster scale
(`Igc/clusterIGC.cpp:45-58`, the `AddPoster(..., float(m_data.planetRadius))`
call at :55-57). `PosterImageImpl::AddPoster`
(`effect/efimage.cpp:515-525`) does `m_mat.SetScale(scale)` (:523) and stands
the quad at `vec * 400.0f` (:524). The quad is `Geo::GetSquare`
(`effect/efimage.cpp:554`), a unit square — vertices ±1 with the whole image
mapped over it, upper corners at V=0 (`engine/geometry.cpp:563-583`). So the
picture is a square of half-width `radius` at distance 400:

    half-angle = atan(radius / 400)          full width = 2·atan(radius / 400)

radius 50 → 7.125° half (14.25° wide); 125 → 17.354° (34.71°, the brief's
"about 34"); 200 → 26.565° (53.13°). The picture has no empty border to
correct for: measured on `nebplnt63.png` (2048²), the non-black content spans
about 99 % of the frame, so the square's angle is the visible planet's angle.
The old port drew `radius / 100 * 5` degrees half-angle
(pre-fix `PlanetPoster.PlanetAngularScale`): 6.25° at radius 125, 2.78 times
too small, exactly the factor SK3B found.

One correction to the brief: it cites `MoonRenderer.cs:89` as the size of the
picture, but in the code that line is the moon *placement* offset handed to
`SpaceObjectMath.PlaceMoon`; the picture itself is drawn by `PlanetPoster`
(`PlanetPoster.cs:111`, size from `PlanetAngularScale`). I followed the code
and changed the poster; the moons are below.

## What changed

- `src/Allegiance.ClientCore.Game/Rendering/PlanetPoster.cs` — new
  `internal static float PlanetHalfAngle(radius) = atan(radius /
  PlanetLook.NativeDistance)` (the 400 lives in
  `Rendering/Sky/PlanetLook.cs:33-35`, the same constant the painted worlds
  already use); `PlanetAngularScale` is now `tan` of it. Every older sky tier
  draws the native angle.
- `tests/Allegiance.ClientCore.MonoGame.Tests/PL3PlanetSizeTests.cs` — 13
  tests: the angle for radii 50, 125, 200 against the native formula written
  out independently in the test; the degree values; a regression that the old
  too-small formula is gone; agreement with `PlanetLook.NativeHalfAngle`; and
  that the direction is unchanged (`NativeSkyMath.PlanetDirection` vs the
  native `clusterIGC.cpp:44-57` rule, plus unit length). Run 3× alone, 13/13
  each time, with `ALLEGIANCE_PLAYER_SETTINGS` at a temporary `player.json`.
- `docs/parity/sk3b-planets.csv` — the size row now says the older tiers
  implement the native square; `scripts/parity-scorecard.py` still validates.
- `Rendering/MoonRenderer.cs`, `SpaceObjectMath.PlaceMoon` (added in review) — our
  own moons (0-2 per sector, black sky) stood 5-25° from the planet's centre, so
  most would now sit on its face. They move out by what the planet grew; their
  size and the gap to the planet's edge stay.
- `Rendering/BlackSkyRenderer.cs` (added in review) — galaxies and other far
  objects were painted after the planet and showed on its face. They are drawn
  before it now, the moons after it.
- Pixel tests that change: **none**. No test in the repo pins the poster's
  on-screen size or a rendered hash (the planet-adjacent tests are
  `PlanetTests` for the new globes and decode/orientation tests such as
  `P916TextureOrientationTests`); the new angle tests are the pin. So no old
  pixel values needed re-taking.
- No new artwork.

## Seen in the real client (done in review)

`tools/blacksky-proof` on a desktop GPU, 2560x1440,
all three older skies, three sectors. The size is right, the moons stand clear of
the planet and nothing far away shows on it. Not flown in a match.

## What I did not check

- The full gate (fast suite, bot matches, `tools/build-tools.sh`, AOT) was not
  run, per the brief. I built only the projects I touched, with 0 warnings.
- The browser head was not built; the change is in shared, platform-neutral
  code and the browser uses the same `PlanetPoster`.

## Other finds (one line each)

- `tools/hud2-proof/SectorPixelProof.cs:28-29` hard-codes `PlanetRadius = 100`
  clusters for pixel proofs; it asserts orientation, not size, so it is
  unaffected.
- `tools/blacksky-proof/Program.cs:60` fixes its window at 2560x1440; a size
  flag would make future real-window captures easier.
