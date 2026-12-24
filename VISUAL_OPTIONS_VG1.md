# VG1 — report: the player visual-options page

Docs only. No C# built, no tests run, nothing committed. Two files written:
`docs/VISUAL_OPTIONS.md` (the page) and one line added to
`packaging/README-PLAYERS.txt` linking it. This report proves every claim in
the page with `file:line` and lists what I was not sure about.

Line numbers are from this worktree at the time of writing. Paths are relative
to the repo root.

## Where the flags live and how they are read

- The table of all 30 `visuals.*` flags:
  `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:219-396`
  (`VisualFlags.Definitions`). Each row carries key, label, description, kind,
  default, bounds, hotkey, dependency (`RequiresKey`) and `NeedsRockPack`.
- Live values: `VisualOptions.IsOn` reads the set value or the table default
  (`VisualFlags.cs:462-466`); `VisualOptions.Value` likewise for the one
  numeric flag (`VisualFlags.cs:469-471`).
- Startup resolution order: table default → profile `visuals` group →
  `--visuals` override → `--aleph-glimpse` for `aleph.glimpse` only
  (`VisualOptions.Resolve` `VisualFlags.cs:558-565`,
  `AlephGlimpseFlag.Resolve` `src/Allegiance.ClientCore.Game/AlephGlimpseFlag.cs:13-19`,
  called once at `src/Allegiance.ClientCore.Game/Game1.cs:1774-1777`; the
  legacy flag wins at `AlephGlimpseFlag.cs:17-18`, argument parsed at
  `src/Allegiance.ClientCore.MonoGame/Program.cs:400-411`).
- `--visuals` argument parsing: `Program.cs:251-260` (both `--visuals x` and
  `--visuals=x`), value rules (`on/off/true/false/1/0/yes/no`, bare key = on,
  numbers clamped, unknown keys warn) in `VisualOptions.ApplySpec`
  (`VisualFlags.cs:505-543`).
- Profile file: `player.json`, path overridable with `ALLEGIANCE_PLAYER_SETTINGS`
  (`src/Allegiance.ClientCore.Game/IntroPreferences.cs:163-169`); the `visuals`
  group is a flat JSON object, unknown keys ignored, writer emits every key
  (`VisualOptionsJsonConverter`, `VisualFlags.cs:634-662`).
- Menu: main-menu Options → "Visuals >" row (hotkey V)
  (`src/Allegiance.ClientCore.Game/OptionsMenuModel.cs:271`, page build
  `:259,278-320`); Enter/letter toggles the selected row, Raise/Lower (U/D)
  step the numeric flag (`Game1.OptionsMenu.cs:134-146`); the toggle mutates
  the live `_visuals` in place and saves the profile copy
  (`Game1.OptionsMenu.cs:243-255`), so it applies from the next frame
  (comment `Game1.OptionsMenu.cs:131-133`, `Game1.Lifecycle.cs:343-346`).
  `remoteTimeline` additionally updates the live world
  (`Game1.OptionsMenu.cs:249` → `Game1.BenchmarkSharing.cs:76-80`).
- **No environment variable switches any `visuals.*` flag.** I grepped every
  `ALLEGIANCE_*` name in `src/` (about 140); none feeds a visuals flag. The
  closest is `ALLEGIANCE_PLAYER_SETTINGS` (profile path, above). The page says
  this plainly because the brief listed "an environment variable" as a way.
- In-flight F6 panel (not the Visuals page): key default F6
  (`src/Allegiance.ClientCore.Game/Rendering/InputActionCatalog.cs:432`),
  rows incl. Debris cycle and Effects detail
  (`src/Allegiance.ClientCore.Game/Game1.GpuBudget.cs:319-460`).

## Restart behaviour

- Menu toggles apply live (above). Exception: `space.hdrPipeline` — the float
  scene target / output transform is built once at load
  (`Game1.Lifecycle.cs:871-885`, `_post.SetHdr` call site; the only other
  `SetHdr` mention is the definition, `Rendering/VfxPostProcessor.cs:88`), and
  `HdrScene` reads that built state (`Game1.cs:470`). Flipping the row mid-run
  changes the flag but not the scene path; the page says restart.
  Not tested at runtime — read from the code.
- File / launch changes apply at the next start (`Game1.cs:1769-1777` resolves
  once).
- `--fx`, `--sky`, `--bloom`, `--soft`, `--debris`, `--ships`, `--asteroids`,
  `--sky-intensity` are start options only (`Game1.Session.cs:148-285` field
  docs); Debris and Effects detail also have live F6-panel rows
  (`Game1.GpuBudget.cs:399-404,388-390` area — rows 9 and 20).

## Per-flag proof (default + effect)

Default lines are the `VisualFlags.cs` table rows (verified by opening the
file). "Effect" cites the use site; where I did not re-open the use site
myself, the line comes from `VISUAL_FLAGS_AUDIT_MA024.md` and is marked
(audit).

| Flag | Default | Effect (what draws it) |
| --- | --- | --- |
| `radialVisibility` | on — `VisualFlags.cs:221-227` (DefaultOn at 226) | `Rendering/RadialVisibility.cs:46-62` (far plane = max(10000, range×1.1); draw gate `distance − radius ≤ range`), verified; use sites `Game1.Rendering.cs:56-67,77-79` (audit) |
| `remoteTimeline` | off — `VisualFlags.cs:228-233` | `Game1.cs:1781-1782` sets `World.RemoteTimelineRemotes`; `State/ClientWorld.cs:1465-1502` draws on the stamped timeline; live switch `Game1.BenchmarkSharing.cs:76-80`, verified |
| `viewRange` | 10000 m (1000–50000, step 1000) — `VisualFlags.cs:234-242` (default at 239) | `RadialVisibility.cs:46-54`, verified; options page rows `OptionsMenuModel.cs:288-295` |
| `subtleDust` | on — `VisualFlags.cs:243` | `Rendering/NativeScene.cs:35-49`, verified (gated on the flag, density from Debris) |
| `simStars` | on — `VisualFlags.cs:244` | `Rendering/SpaceVisualMotion.cs:9`, verified; draw site `Rendering/NativeSkyRenderer.cs:201` (audit) |
| `simGlare` | on — `VisualFlags.cs:245` | `Rendering/SimGlare.cs:10-16` (0.35° disc, alpha 0.75, ghosts 0.25), verified; native flare comparison `Rendering/LensFlareRenderer.cs:136-146` (audit) |
| `starStreaks` | on — `VisualFlags.cs:246` | `SpaceVisualMotion.cs:11` (Streaks), verified; `Rendering/SpaceStarRenderer.cs:30` (audit) |
| `space.hdrPipeline` | on — `VisualFlags.cs:250-256` (DefaultOn at 255) | `Game1.Lifecycle.cs:871-897` (post-processor + SetHdr at load), `Game1.cs:468-477` (`HdrScene` reads the built state), verified |
| `space.hdrAces` | off — `VisualFlags.cs:257-265` (RequiresKey hdrPipeline at 264) | `Rendering/SimPalette.cs:36-39` (audit); grade resolved per frame `Game1.cs:450-465` (`SyncHdrGrade`), verified |
| `space.simPalette` | off — `VisualFlags.cs:267-274` (RequiresKey at 273) | `Rendering/SimPalette.cs:42-72` doc (no new pass; no-op without the float target), partially verified; `Game1.cs:458` reads the live flag, verified |
| `constructionHandoff` | off — `VisualFlags.cs:275-280` | `Game1.RenderSnapshot.cs:272-276` (`instantHandoff` picks `ConstructionVisuals` vs `BuildingEffects`), verified |
| `hangar.loadoutV2` | on — `VisualFlags.cs:281-287` (DefaultOn at 286) | effect described in the flag doc comment `VisualFlags.cs:116-124`; **use site not located/verified by me** (see doubts) |
| `hud.jetSkin` | off — `VisualFlags.cs:288-292` | gate `Game1.GpuBudget.cs:133` (`JetSkinEnabled`), switcher built with the gate `:92`, verified |
| `ships.fullDetail` | on — `VisualFlags.cs:293-299` (DefaultOn at 298) | `Game1.Rendering.cs:618-621` (`fullDetail` zeroes the far-sprite amount and skips the far-state change), verified |
| `aleph.glimpse` | off — `VisualFlags.cs:300-301` | `Rendering/AlephGlimpseRenderer.cs:20-26` (destination sky inside the funnel), doc verified; distance rules `:104-128,326-404` (audit) |
| `aleph.transitSwell` | off — `VisualFlags.cs:302-303` | `Rendering/AlephVisuals.cs:19-23`, `Rendering/WarpBombVisual.cs:46` (audit) |
| `aleph.bombPulse` | off — `VisualFlags.cs:304-305` | `WarpBombVisual.cs:50` (audit) |
| `trail.perEngine` | off — `VisualFlags.cs:307-313` | flag doc `VisualFlags.cs:147-156` (width caps, 2–4 thrust frames), verified in-file; use site `Game1.Rendering.cs:230` (audit) |
| `engine.factionTint` | on — `VisualFlags.cs:314-322` (DefaultOn at 320) | `Game1.Rendering.cs:1366` (audit); measured cost `ENGINE_GLOW_NG4.md:84-86` (tint on: 0.87 ms vs 0.53 ms at 1,172 glows, software rendering) |
| `engine.glowFromThrust` | off — `VisualFlags.cs:323-329` | `Rendering/EngineGlowRamp.cs:69` (`fromThrust` read per ship per frame), verified |
| `engine.glowFade` | off — `VisualFlags.cs:330-335` | `EngineGlowRamp.cs:71` (fade path only when fromThrust or fade on), verified |
| `engine.nozzleGlow` | off — `VisualFlags.cs:336-342` | `Game1.Rendering.cs:1367` (audit); calm-glow class doc `VisualFlags.cs:174-177` |
| `explosions.ejecta` | off — `VisualFlags.cs:343-349` | `Game1.ExplosionEjecta.cs:11-14` (gated by `ExplosionEjectaActive` = Volumetric tier AND flag, `VisualFlags.cs:185-186`), verified; measured cost `EXPLOSION_EJECTA_FX1.md:95-105` (+0.47…+2.36 ms mean, software rendering); smoke alpha `Rendering/EnhancedSmokeField.cs:16,37` (audit) |
| `ships.damageWear` | off — `VisualFlags.cs:350-354` | `Game1.Rendering.cs:125-130` (`ObserveShipWear`/`ShipWear` gated on the flag), verified; HD-pack requirement from flag doc `VisualFlags.cs:188-191` |
| `stations.damageWear` | off — `VisualFlags.cs:355-360` | `Game1.Rendering.cs:132-133`, `:2222` (grep-verified), verified |
| `asteroids.remodel` | off, row hidden without a rock pack — `VisualFlags.cs:361-367` (`NeedsRockPack: true` at 366) | `Game1.RockRemodel.cs:16` (`remodel.Enabled = _asteroidsNative && flag`), verified |
| `cockpit-interior` | off — `VisualFlags.cs:368-373` | `Game1.CockpitInterior.cs:57-60` (flag off → nothing runs), verified; gate `Rendering/CockpitInteriorGate.cs:56-72` (audit) |
| `cockpit-displays` | off — `VisualFlags.cs:374-380` (RequiresKey cockpit-interior at 379) | `Game1.CockpitInterior.cs:40-43` (needs both flags + drawn cabin), verified |
| `crystalLance` | off — `VisualFlags.cs:381-386` | `Game1.CrystalLance.cs:35-38` (`CrystalLanceOn`, `IsLance`), verified |
| `compactHud` | on — `VisualFlags.cs:387-396` (DefaultOn at 395) | Modern HUD receives the live object `Game1.Lifecycle.cs:343-348`, verified; Classic never reads it (row comment `VisualFlags.cs:394`) |

Count check: 30 rows in `Definitions` — the brief's "about 30" is exact.

## The three ready sets

- **Like the original**: every flag off, `viewRange=10000`, `--fx native
  --sky black`. Every "off" restores the path the flag's own doc comment calls
  native's (each `VisualFlags.cs` row above); tiers default: desktop effects
  Volumetric (`Game1.Session.cs:174-187`), sky black (`Game1.Session.cs:224-247`,
  `EffectiveSkyTier` default black).
- **Best looking**: every flag on, `viewRange=50000` (the table max,
  `VisualFlags.cs:240-241`), `--fx volumetric --sky hd --bloom on`
  (`Game1.Session.cs:174-187,198-205,224-247`). `remoteTimeline` left off
  (experimental, draws behind truth — `VISUAL_FLAGS_AUDIT_MA024.md` table row).
  Set in file or at launch because `space.hdrPipeline` builds at startup
  (above). Pack dependencies noted on the page (rock pack, HD lighting).
- **Slower computer**: ejecta off (measured +0.5…+2.4 ms mean,
  `EXPLOSION_EJECTA_FX1.md:95-105`), faction tint off (measured ~+0.3 ms,
  `ENGINE_GLOW_NG4.md:84-86`), `ships.fullDetail=off` (restores native far
  sprites/simpler meshes — code-proven lighter path, `Game1.Rendering.cs:607-621`
  + native `thinggeo.cpp:1618-1624` as cited by the audit; not measured),
  dust/streaks/cabin/remodel/palette off (only add drawing; no report measured
  them — the page says so), `viewRange=10000`, `--fx native --sky black
  --bloom off`, Effects detail Low (F6 row; `Game1.GpuBudget.cs:17-27` drops
  soft+bloom at Low). Radial visibility kept on: measured negligible
  (`docs/reports/VISUAL_FLAGS_RADIAL_VISIBILITY_P979.md:183`, ~0.01% of a
  16.7 ms frame).

The page's "Heavy?" column lists only these measured numbers, with the
software-rendering caveat the source reports themselves give
(`EXPLOSION_EJECTA_FX1.md:95-97`, `ENGINE_GLOW_NG4.md:84-86` context,
`VOLUMETRIC_DEPTH_VX1.md:87-92`).

## Where I was not sure / did not check

- `hangar.loadoutV2`: I verified the default and the flag doc but did not find
  the render use site (dock menu), so the page describes it only as the flag's
  own doc says ("three-column loadout presentation").
- Use sites marked (audit) above I took from `VISUAL_FLAGS_AUDIT_MA024.md`
  without re-opening every file: `SpaceStarRenderer.cs:30`,
  `LensFlareRenderer.cs:136-146`, `AlephVisuals.cs:19-23`,
  `WarpBombVisual.cs:46,50`, `Game1.Rendering.cs:230,1366-1367`,
  `AlephGlimpseRenderer.cs:104-128,326-404`, `EnhancedSmokeField.cs:16,37`.
  Spot checks of the audit's other lines all matched, so I trust the table.
- The restart claim for `space.hdrPipeline` is read from the code
  (`SetHdr` only called at `Game1.Lifecycle.cs:884`), not tested.
- I did not check the browser or Android/Quest heads: whether the Visuals page
  exists there, and their own sky/camera paths. The options-menu code says it
  is shared with the browser intro lifecycle (`Game1.OptionsMenu.cs:8`), but I
  did not trace it.
- The measured costs are software-rendering (llvmpipe) relative numbers; the
  reports say so and the page repeats it. No new measurements were taken.
- Whether every flag's use site truly reads the live object per frame: I
  verified several (dust, glow ramp, ejecta gather, wear, cockpit, crystal,
  remodel, full detail) but not all 30.
- `--flightFov`, window size and the F6 panel's resolution-scaling rows are
  real look levers but not `visuals.*` flags; the audit notes them and the
  page's "Related start options" table covers the tier options only. I did not
  document them further.
- I did not verify the exact per-OS `player.json` directory beyond
  `IntroPreferences.cs:163-169` and the paths already printed in
  `packaging/README-PLAYERS.txt:58-61`.

## Where the brief differed from the code

- The brief lists "an environment variable" as one of the ways to switch an
  effect. **None exists** for any `visuals.*` flag (grep of all `ALLEGIANCE_*`
  in `src/`); the page states this and points at `ALLEGIANCE_PLAYER_SETTINGS`
  as the only related variable.
- "About 30" flags: exactly 30 (`VisualFlags.cs:219-396`).

## Other finds (one line each)

- `--aleph-glimpse` is a legacy standalone switch that silently outranks both
  the profile and `--visuals` for one flag (`Program.cs:400-411`); the page
  documents it, but it is a candidate for removal.
- The in-flight F6 panel and the main-menu Visuals page edit different stores
  (`hud.json`/`graphics.json` vs `player.json`), which is easy to confuse; not
  changed here.
- `docs/plans/MODERN_ALLEGIANCE_PLAN.md:734` still says 19 visual flags
  (noted stale by the audit); not touched.

## Gate

- `python3 tools/check-glossary-links.py` — run, result below.
- No C# build, no tests, no commits (docs only, per the brief).

## Corrected at the review

- The graphics panel in flight opens with Ctrl+F6 (`InputActionCatalog.cs:432`); F6 alone opens the controls.
- The "best looking" set had every switch on, including the Jet HUD, the cockpit cabin and the darker palette. It now holds light, engines, explosions, damage and detail.
