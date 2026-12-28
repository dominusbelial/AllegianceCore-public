# SKY_TESTS_TF9 — the two slow sky tests

TF9 made the two sector-sweeping sky tests fast without checking less. Test files changed:
`tests/Allegiance.ClientCore.MonoGame.Tests/{HullLightTests.cs,SunTests.cs}`, new
`tests/Allegiance.ClientCore.MonoGame.Tests/ShippedSkyCache.cs`, plus one additive overload in
`tools/sk1-sky-proof/Measure.cs` (see "One deviation"). No change to the sky or the light.

## 1. What took the time

- 38 sectors in the 7 shipped maps (the old count assertion, `HullLightTests.cs:130` at HEAD).
- SK2 computed a **full** 64-a-side sky per sector, stars included
  (`HullLightTests.cs:134` at HEAD: `ProceduralSky.Create(SectorLook.From(s.c), 64, 1)!.Light`).
- SU1 computed a **clouds-only** 64-a-side sky per sector inside `Measure.WithSun`
  (`Measure.cs:105-108` at HEAD, `cloudsOnly: true`).
- So the two did **not** compute the same sky: the cube faces are identical, but SK2's `SkyLight`
  also adds the star field, and SU1 never reads it.
- Measured (probe, this machine, 1 thread): full 64 sky 0.3 s (Wisps), 0.3 s (Emission),
  **2.6–3.0 s (Dust)**; clouds-only 0.1–0.2 s; the SU1 pixel loop 0.13–0.28 s. The Dust cost is the
  64 000-star field (`ProceduralSky.cs:162`), built single-threaded (`ProceduralSky.cs:157`).
  Sequential totals: SK2's skies 43 s, SU1's skies 5.7 s. Both tests also parsed the same 7 `.igc`
  files separately.
- Baseline here: SK2 12 s, SU1 7 s (the brief saw 90 s / 59 s; the machine load varies a lot).

## 2. What changed

- `ShippedSkyCache.cs` (test project): parses each map once and computes each sector's small sky
  **once**, lazily, shared between the two test classes. Size 64 (`ShippedSkyCache.cs:22`) — the
  size both tests already used; the game's own "small" size is `SmallFaceSize = 512`
  (`ProceduralSky.cs:25`, `ProceduralSkyRenderer.cs:89`), which is for rendering and would be 64×
  the work per face. Threads: the cores that are there, at most 4 (`ShippedSkyCache.cs:25`); the
  result does not depend on the count (`ProceduralSky.cs:43`).
- Each test keeps its full sweep (same checks, now on the shared sky) and gains a quick version in
  the fast tier: every sky family plus, per family, the brightest and darkest sector by cloud light,
  plus any sector without a usable sun direction (none shipped has one).
  - SK2 quick `In_the_quick_sectors_...` (`HullLightTests.cs:126`), full `In_every_shipped_sector_...`
    now `Trait("Tier", "Live")` (`HullLightTests.cs:141`). The per-direction check is unchanged, in
    `NoSideIsDarker` (`HullLightTests.cs:150`).
  - SU1 quick `Sky_and_sun_in_the_quick_sectors_...` (`SunTests.cs:153`), full `Sky_and_sun_together_...`
    now `Trait("Tier", "Live")` (`SunTests.cs:167`). Per-sector limits moved unchanged into
    `CheckSector` (`SunTests.cs:177`).
- `Measure.cs` gained `WithSun(ProceduralSky, SunGlare)` (`Measure.cs:112`) so SU1 can measure the
  shared sky; the old signature delegates to it (`Measure.cs:106`). The faces do not depend on the
  stars or the thread count, so the numbers are the same.

**Quick set (6 of 38):** XXV_simple/1057 (Dust), XXV_simple/1061 (Wisps), m2xspiderw/1051 (Emission),
m2xspiderw/1058 (Wisps), m2xspiderw/1059 (Dust), training_1/1010 (Emission). It leaves out 32
sectors: m2xspiderw 1050, 1052, 1053, 1054, 1055, 1056, 1057, 1060, 1061, 1062; XXV_simple 1051,
1052, 1053, 1054, 1055, 1056, 1058, 1059, 1060, 1062, 1063; training_3 1030, 1031, 1032;
training_5 1050, 1051, 1052; training_6 2080, 2081, 2082; training_nan 1051, 1052.

## 3. Assertions, before and after

- Full sweeps: **same assertions, same order of checks.** SK2: `sectors >= 38` and the no-side-is-
  darker result (the 400-direction comparison per sector moved verbatim into `NoSideIsDarker`).
  SU1: per sector the four limits, the veil, the burnt-out-core check, and `kinds >= 4` over the
  whole set.
- Quick sets add: `quick.Count >= 3` and one assertion per family that the family is covered (3).
  SU1's quick set drops `kinds >= 4`: with 6 sectors the sun-kind count is not guaranteed; the full
  Live test still asserts it. This is the only check the fast tier no longer makes, and the brief's
  quick-version rule allows exactly that split.
- File totals (`Assert.` lines): HullLightTests 32 → 35, SunTests 46 → 48.

## 4. Times (this machine, `dotnet test`, artwork present, temp `player.json`)

| test | alone ×3 | beside the other quick test |
|---|---|---|
| SK2 quick | 2 s, 2 s, 3 s | 3 s |
| SU1 quick | 6 s, 7 s, 6 s | 3 s |
| SK2 full (Live), ×1 | 11 s | — |
| SU1 full (Live), ×1 | 40 s | — |

Both quick tests are under 10 s alone; run beside each other they share the cache (SU1 drops to 3 s).
The SU1 full sweep is slower than the old clouds-only path (≈7 s here) because it now reads the
shared **full** sky: the 12 Dust sectors' star fields cost ≈2.6 s each, single-threaded inside
`ProceduralSky.Create`. That is the price of "compute each sky once and share it"; SU1's quick set
still pays it for 2 Dust sectors. Both full sweeps are in the Live tier now (the repo puts ~100 s
tests there, e.g. `ModernHudTests.cs:66`), and in a combined run the cache means the second test
reuses the first's skies instead of recomputing.

## 5. One deviation

The brief said "test files only". `Measure.cs` lives under `tools/sk1-sky-proof/` but is compiled
into the test project (`Allegiance.ClientCore.MonoGame.Tests.csproj` links it). `WithSun` built its
own sky inside, so sharing the sky with SU1 was impossible without touching it. The change is one
additive overload; the old signature and the tool's call (`Sun.cs:55`) are unchanged, and the tool
still builds (it is a project reference of the test build). No `src/` file changed.

## 6. Not checked / other finds

- Did not run: the fast suite, Live lessons, `tools/build-tools.sh`, AOT publish, the GL tests
  (unchanged, need a GPU), `tools/run-tests.sh --tier` end to end (the tier traits follow the
  existing pattern, `TierTestFramework.cs:34` requires exactly one `Tier` per test, which they have).
- Times were taken on a busy machine; absolute numbers move with load.
- Only the four tests named here were run, 3× alone each (plus the once-beside run).
- Other finds (one line each):
  - `MakeStars` runs single-threaded inside `ProceduralSky.Create` (`ProceduralSky.cs:157`); it is
    the whole cost of Dust skies and could be parallelised in the sky code — out of scope here.
  - If sharing were relaxed, SU1's full sweep could keep its own clouds-only sky (≈7 s here) instead
    of 40 s; faces are identical either way.
  - GLOSSARY.md got one bullet for the cache (link check passes); no parity CSV needed — no
    behaviour ported.
