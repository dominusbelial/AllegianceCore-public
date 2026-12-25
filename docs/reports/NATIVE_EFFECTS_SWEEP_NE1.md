# NE1b — Native visual-effects sweep

Read-only comparison of every native visual effect with the port, at base commit `6fc45bee2`. No source, test, tool or
config was changed, and nothing was built or run: every status below comes from reading code and artwork, not from
watching either game.

**Result:** 13 gaps beyond the two already being fixed (SS1, MB1). The three that matter most:

1. **Three kinds of explosion never appear**: a destroyed probe, a bombed aleph going off, and any gun round with blast
   power. The damage is applied; the fireball is not sent or created.
2. **Shield flares only show for gun hits the shield absorbs completely.** Missile hits, blast splash and shield-breaking
   hits show none.
3. **The Browser client draws every gun round as a plain coloured box**, not the weapon's own sprite.

## How to read this

- Paths: `G/` = `src/Allegiance.ClientCore.Game/`, `R/` = `src/Allegiance.ClientCore.Game/Rendering/`,
  `B/` = `src/Allegiance.ClientCore.Game.Browser/`. Other paths are repo-relative. Native cites start `Allegiance/src/`.
- Status: **ported**, **partial** (the note says what differs), **missing**, **changed** (deliberate; report or flag
  cited), **dead** (native code that never draws in the shipped game, so there is nothing to port).
- Tiers: **N** Native, **E** Enhanced, **V** Volumetric. "all" means the same drawing on every tier. Desktop defaults to
  Volumetric and mobile to Enhanced (`src/Allegiance.ClientCore/State/EffectsQuality.cs`).
- Browser "yes" means the Browser client calls the same renderer or an equivalent. It has no Enhanced tier.
- Model counts come from a throwaway script over the artwork and `static_core.igc`: 79 distinct hull models, 13 missile,
  9 probe, 41 station, 36 projectile types.

## Effects table

### Ships and engines

| native effect | native cite | object types | port status | port cite | tiers | browser | notes |
|---|---|---|---|---|---|---|---|
| Engine nozzle glow | `Allegiance/src/effect/thinggeo.cpp:440-460`, `:1419-1443` | Ships, missiles (any model with "thrust" frames) | **full** (NG4; was partial) | `G/Game1.Rendering.cs:1313-1325`, `R/NativeShipResolver.cs:272`, `R/NativeScene.cs` (`GlowView`) | all | yes, same limits | Done in NG4, see `ENGINE_GLOW_NG4.md`. As found: native draws one glow per "thrust" frame. The port drew one per ship, at the first frame named rocket, thrust or smoke. 59 of 79 hulls have more than one thrust frame. Missiles got none. Gaps 4 and 8 |
| Afterburner plume, "smoke" frames | `Allegiance/src/effect/thinggeo.cpp:866-912`, `Allegiance/src/effect/particlegeo.cpp:154-206` | Ships | **partial** | `R/ShipEngineTrailParticles.cs:163`, `G/Game1.Rendering.cs:1286-1299` | N; E and V use enhanced smoke | yes, dropped under reduced load | Native emits `e_booster` particles from every "smoke" frame. The port emits the "rocket" fire+smoke pair from one aft-centre point on every hull. No hull in the core has a "rocket" frame. Setting 2 of `SmokeEffects` makes "smoke" frames act as "rocket" (`thinggeo.cpp:791`), which is the look the port has. Approximation recorded in `docs/reports/P358_SHIP_ENGINE_TRAIL.md`. Gap 5. **BP1 (2026-12-24):** native's own exhaust is the choice `classic` of `visuals.booster.look` on desktop (`R/BoosterClassicParticles.cs`); the default is still the picture described here, until the owner has chosen. `BOOSTER_EXHAUST_BP1.md` |
| Missile exhaust, "rocket" frames | `Allegiance/src/effect/thinggeo.cpp:798-864`, `Allegiance/src/Igc/missileigc.cpp:53-55` | Missiles | **full** (DS1; was partial) | `R/MissileTrailParticles.cs`, `G/Game1.Rendering.cs:1234-1242` | N; E and V use enhanced smoke | yes, same limits | Done in DS1: every "rocket" frame of the missile's own model, 1 to 3 pairs by the distance flown, native's size, lit when the motor is. 51 of the 56 missile types of `PCore001.igc` have such a frame; the other 5 have no exhaust in native either. `SMOKE_DENSITY_DS1.md`. As found: one fire+smoke pair per frame; native emits up to 3 by default (next row). Constant radius 2 and fixed tail offset (documented). Native starts at missile activation (`Allegiance/src/Igc/missileigc.cpp:363`), the port at spawn. Gap 6 |
| Smoke density setting | `Allegiance/src/WinTrek/WinTrek.cpp:3293`, `:5026-5071`, `Allegiance/src/effect/thinggeo.cpp:714`, `:773` | All smoke, fire and sparks | **partial** | `R/WarpTransitParticles.cs:107` uses 3; `R/ShipEngineTrailParticles.cs:109` and `R/DamageDebrisParticles.cs:89` use 1 | all | yes, same limits | Native loads `SmokeEffects` with default 3. The port took the variable's initial value of 1 (`Allegiance/src/effect/thinggeo.cpp:1679`), which that load overwrites. Gap 6. **BP1:** the ship exhaust uses 3 in the look `classic`. **DS1:** missiles and damage smoke use 3 (`R/NativeSmoke.cs`); the default ship exhaust is unchanged |
| Side-coloured motion ribbon | `Allegiance/src/effect/thinggeo.cpp:921-954`, `Allegiance/src/effect/efgeo.cpp:489-639` | Ships | **ported** | `R/ShipMotionTrailRibbons.cs:92`, `G/Game1.Rendering.cs:1346-1351` | all | yes | Not a missile gap: the missile `SetTrailColor` call is inside a comment block (`Allegiance/src/Igc/missileigc.h:69-76`). `trail.perEngine` is a port extra |
| Authored blinking model lights | `Allegiance/src/effect/efapp.cpp:114-235`, `Allegiance/src/effect/thinggeo.cpp:1509`, `:1630` | Any model with a `lights` export: ships, stations, probes | **ported** (NL1; was partial) | `R/NativeStationLights.cs`, `R/NativeScene.cs` (`AppendModelLights`), `G/Game1.ModelLights.cs` | all | yes, same limits | Done in NL1, see `MODEL_LIGHTS_NL1.md`. As found: Stations ported. Ships use three invented red/green/white lights at fixed positions (`docs/reports/P367_NAV_STROBE_LIGHTS.md`); 70 of 79 hulls carry authored ones. Probes: none drawn, 6 of 9 models have them. No missile model has any. Treasure models not checked. Gaps 7 and 9 |
| Damage smoke | `Allegiance/src/effect/thinggeo.cpp:699-755`, `:1358-1395` | Ships `Allegiance/src/Igc/shipIGC.cpp:1311`; stations `Allegiance/src/Igc/stationIGC.cpp:196`; probes `Allegiance/src/Igc/probeigc.h:143` | **partial** (probes done in NL1) | `R/ProbeDamageSmoke.cs`, `R/DamageDebrisParticles.cs`, `G/Flight/DamageDebrisTracker.cs`, `G/Game1.FlightInput.cs:2637`, `:2863` | N; E and V use enhanced smoke | ships and probes, off under reduced load | **DS1:** native's count by speed at 60 pictures a second, and native's size: `m_fSize` is half a decal's side (`Allegiance/src/engine/context.cpp:211-224`), the port had halved it again. Ships done. Stations: **SS1**. Probes: done in NL1; were missing, gap 9. Vent positions are hashed, not taken from the hit: gap 12 |
| Damage smoke hidden in own cockpit | `Allegiance/src/WinTrek/WinTrek.cpp:6602-6622` | Own ship | **ported** | `G/Game1.FlightInput.cs:2636` | all | yes (DS1); was missing | Also for the ship a gunner sits in (`GetSourceShip`), DS1 |
| Ripcord and aleph-approach sparks | `Allegiance/src/effect/thinggeo.cpp:619-696`, `Allegiance/src/WinTrek/WinTrek.cpp:7783-7803` | Ships | **ported** | `R/WarpTransitParticles.cs:93`, `R/NativeScene.cs` (`EmitTeleportLeadup`), `G/Game1.Rendering.cs:1251` | all | yes | |
| Mining lightning bolt | `Allegiance/src/WinTrek/WinTrek.cpp:8011`, `Allegiance/src/WinTrek/trekigc.cpp:2269`, `Allegiance/src/effect/efgeo.cpp:860` | Mining ships | **missing** | Not found | - | no | **MB1**, already being fixed |
| Cloak fade | Not found. Cloak changes signature and HUD state only | Ships | **changed** | `R/NativeScene.cs` (`Opacity`) | all | yes, `B/Game1.Flight.cs:770` | The shimmer is a port extra |

### Hits and explosions

| native effect | native cite | object types | port status | port cite | tiers | browser | notes |
|---|---|---|---|---|---|---|---|
| Hull-hit flash and metal bits | `Allegiance/src/effect/thinggeo.cpp:1324-1345`, `Allegiance/src/effect/efgeo.cpp:647-852`, `Allegiance/src/Igc/projectileIGC.cpp:178-226` | Ships, stations, probes, asteroids | **ported** | `src/Allegiance.Core/Model/Sector.cs:2557`, `:2622`, `:2718`, `:2809`; `G/Game1.Rendering.cs:1398-1415` | all | yes | All four target types raise the event |
| Drilling debris (builder on asteroid) | `Allegiance/src/Igc/shipIGC.cpp:875-890` | Asteroids | **ported** | `src/Allegiance.Server/Server.Combat.cs:94` | all | yes | |
| Shield flare | `Allegiance/src/Igc/shieldIGC.cpp:170-171`, `Allegiance/src/effect/thinggeo.cpp:1243-1311`, `Allegiance/src/WinTrek/trekigc.cpp:1624` | Ships only | **partial** | `src/Allegiance.Core/Model/Sector.cs:2899`, `G/Game1.Rendering.cs:1430-1467`, `R/ShieldFlareParticles.cs` | all | yes, same limits | Shape, 0.75 s life and limit of 4 are ported. Trigger is too narrow, and shielded stations flare when native ones do not. At the limit native refuses the new flare; the port drops the oldest. Gap 2 |
| Ship explosion | `Allegiance/src/WinTrek/trekigc.cpp:95-177`, `Allegiance/src/clintlib/appmsg.cpp:2853` | Ships | **ported** | `src/Allegiance.Server/Server.Combat.cs:2067`, `src/Allegiance.ClientCore/State/ExplosionPreset.cs` | N, E, V | N and V | `explosions.ejecta` (V only) is a port extra |
| Station explosion | `Allegiance/src/clintlib/appmsg.cpp:525` | Stations | **ported** | `src/Allegiance.Server/Server.Combat.cs:1118-1120` | N, E, V | N and V | |
| Asteroid explosion | `Allegiance/src/clintlib/appmsg.cpp:1704` | Asteroids | **ported** | `src/Allegiance.ClientCore/State/ClientWorld.Interface.cs:94` | N, E, V | N and V | |
| Missile explosion | `Allegiance/src/Igc/missileigc.cpp:516-532` | Missiles | **ported** | `src/Allegiance.Server/Server.Combat.cs:444` | N, E, V | N and V | |
| Mine pop on a struck ship | `Allegiance/src/Igc/shipIGC.h:2024` | Mines | **ported** | `src/Allegiance.Server/Server.Combat.cs:793` | N, E, V | N and V | |
| Probe explosion | `Allegiance/src/Igc/probeigc.cpp:242`, reached from `Allegiance/src/clintlib/appmsg.cpp:1761-1772` | Probes, shot or expired | **missing** | `src/Allegiance.ClientCore/State/ClientWorld.cs:3809` only removes the probe | - | no | Gap 1 |
| Aleph-bomb explosion | `Allegiance/src/Igc/warpIGC.h:57-87`, `Allegiance/src/Igc/clusterIGC.cpp:407` | Alephs | **missing** | `src/Allegiance.Core/Model/Sector.cs:4819-4840` applies damage only | - | no | Gap 1 |
| Blast-round explosion | `Allegiance/src/Igc/projectileIGC.cpp:131`, `:212` | Projectiles with blast power (9 of 36 types) | **missing** | `src/Allegiance.Core/Model/Sector.cs:2540-2549` and siblings apply damage only | - | no | Gap 1 |
| Shock-wave ring | `Allegiance/src/effect/explosion.cpp:143-176` | Explosions with a wave | **ported** (BB2) | `R/ShockRing.cs` | all | yes | Lies in the object's plane, as native, since BB2; it faced the camera before. The volumetric tiers draw it since BB3 |
| Explosion fill limit | `Allegiance/src/effect/explosion.cpp:231-236` | All explosions | **missing** | Not found | - | no | Native drops later explosions when they cover the screen twice over. A performance guard; no task proposed |
| Red damage flash (HUD) | `Allegiance/src/WinTrek/trekigc.cpp:4283`, `Allegiance/src/WinTrek/WinTrek.cpp:8922-8960` | Own ship | **ported** | `G/Game1.Rendering.cs:2303-2305` | all | yes, `B/Game1.Flight.cs:878-880` | |

### Weapons and dropped objects

| native effect | native cite | object types | port status | port cite | tiers | browser | notes |
|---|---|---|---|---|---|---|---|
| Projectile sprite, beam or model | `Allegiance/src/Igc/projectileIGC.cpp:59-80`, `Allegiance/src/WinTrek/trekigc.cpp:1772-1814` | Projectiles | **ported** on desktop | `G/Game1.Rendering.cs:924-976` | all | **missing**: `B/Game1.Flight.cs:853-863` | Browser draws a stretched box. Gap 3 |
| Multi-frame decals (2 s cycle) | `Allegiance/src/WinTrek/trekigc.cpp:1779-1786` | Projectiles, chaff, buoys, flags | **partial** | `R/ProjectileSpriteRenderer.cs` draws one image | all | no | No effect with standard art: every projectile, chaff, buoy and flag texture in `static_core.igc` is square, so one frame. `cc_16.igc` has one strip (`fx92`, 128x16). No task proposed |
| Minefield cloud and thinning | `Allegiance/src/effect/efgeo.cpp:15-93`, `Allegiance/src/Igc/mineigc.h:142`, `:180` | Mines | **ported** | `R/MineFieldGeometry.cs`, `R/MineRenderer.cs:97` | all | yes | |
| Chaff decal | `Allegiance/src/Igc/chaffigc.cpp:42-55` | Chaff | **ported** | `R/ChaffAnimation.cs`, `R/ChaffRenderer.cs:86` | all | yes | |
| Treasure models and flag decal | `Allegiance/src/Igc/treasureIGC.cpp:118-171` | Treasures | **ported** | `R/NativeTreasureRenderer.cs` | all | yes | |
| Waypoint buoy decal | `Allegiance/src/Igc/buoyigc.cpp:39-53`, `Allegiance/src/Igc/buoyigc.h:67` | Buoys | **partial** | `G/Game1.TrainingRendering.cs:14`, gated at `G/Game1.Rendering.cs:1133` | all | no | Drawn only with the in-process training host. Gap 11 |
| Construction shells | `Allegiance/src/effect/efgeo.cpp:101-241`, `Allegiance/src/WinTrek/trekigc.cpp:1762` | Building effects | **ported** | `R/BuildingEffectRenderer.cs:69`, `G/Game1.Scene.cs:203` | all | yes | `constructionHandoff` optionally hides the shell early (`docs/reports/CONSTRUCTION_EFFECT_P997.md`) |

### Space, sky, light and camera

| native effect | native cite | object types | port status | port cite | tiers | browser | notes |
|---|---|---|---|---|---|---|---|
| Aleph funnel and twin stars | `Allegiance/src/effect/alephgeo.cpp:126-251` | Alephs | **ported** | `R/WarpRenderer.cs`, `G/Game1.Rendering.cs:758-787` | all | yes | |
| Aleph star swell before a bomb | `Allegiance/src/Igc/warpIGC.h:143-164`, `Allegiance/src/WinTrek/trekigc.cpp:1594-1601` | Alephs | **ported** | `R/WarpBombVisual.cs:21`, `R/WarpVortex.cs:46` | all | yes | Only the countdown; the blast itself is gap 1. Glimpse, transit swell and red pulse are flags (`docs/reports/ALEPH_NATIVE_AND_FLAGS_P1123.md`) |
| Cockpit zoom entering an aleph | `Allegiance/src/WinTrek/WinTrek.cpp:404-423` | Camera, alephs | **missing** | Not found. Left out of scope by `docs/reports/P449B_CAMERA_JIGGLE_FOV.md` | - | no | Gap 10 |
| Camera shake (afterburner, impacts) | `Allegiance/src/WinTrek/WinTrek.cpp:379-402`, `Allegiance/src/WinTrek/trekigc.cpp:4992-5003` | Camera | **ported** on desktop | `R/FlightJiggle.cs`, `G/Game1.RenderSnapshot.cs:349-357` | all | **missing** | Gap 13 |
| Space dust | `Allegiance/src/effect/debrisgeo.cpp:17-205` | Camera surroundings | **changed** | `R/DebrisGeo.cs:63`, `R/NativeScene.cs` (`GatherDust`) | all | yes, off under reduced load | `subtleDust` (default on) replaces the native look; off restores it |
| Stars and turn streaks | `Allegiance/src/effect/starimage.cpp:55-175` | Sky | **changed** | `R/Starfield.cs`, `R/SpaceStarRenderer.cs:22` | sky tier, not effects tier | yes | Streaks present (`starStreaks`, on); `simStars` (on) replaces the star set |
| Environment dome | `Allegiance/src/Igc/clusterIGC.cpp:43`, `Allegiance/src/WinTrek/WinTrek.cpp:3625-3631` | Sky | **changed** | `R/NativeSkyRenderer.cs:261` | sky tier `native` | no, black sky | Default is a black sky (`docs/reports/P588_BLACK_SKY_DEFAULT.md`) |
| Planet poster | `Allegiance/src/effect/efimage.cpp:494-569` | Sky | **ported** | `R/PlanetPoster.cs:103` | sky tier | yes | |
| Lens flare | `Allegiance/src/effect/efimage.cpp:577-756` | Sun | **changed** | `R/LensFlareRenderer.cs:96`, `src/Allegiance.Core/Rendering/LensFlareElements.cs` | sky tier | yes | Native element table ported; `simGlare` (on) uses a restrained version |
| Two-sided sector lighting | `Allegiance/src/WinTrek/WinTrek.cpp:4928-4937`, `Allegiance/src/Igc/clusterIGC.h:306-334` | All lit models | **ported** | `src/Allegiance.Core/Rendering/SectorLighting.cs` | all | yes | The blue back light is a native constant and matches |

### Native effects that never draw

| native effect | native cite | why |
|---|---|---|
| Muzzle flare | `Allegiance/src/effect/efimage.cpp:405-486`, `Allegiance/src/WinTrek/WinTrek.cpp:7307-7318` | `Render` and `AddMuzzleFlare` bodies are commented out |
| Pulse sphere | `Allegiance/src/effect/efgeo.cpp:367-481` | Created, but its `AddPulse` call is commented out (`Allegiance/src/WinTrek/trekigc.cpp:213`) |
| Turret wire sphere | `Allegiance/src/effect/efgeo.cpp:249-359` | Only caller is in a commented-out block (`Allegiance/src/WinTrek/WinTrek.cpp:3845-3867`) |
| Cone | `Allegiance/src/effect/conegeo.cpp:153` | Only caller is a disabled test in the model editor (`Allegiance/src/mdledit/mdledit.cpp:735`) |
| Damage particle type | `Allegiance/src/effect/particlegeo.cpp:132` | Empty render; no caller found. Damage smoke uses the smoke type |

The rest of the 43 files in `effect/` are panes, popups, sound, help and editor windows, with no in-world effect. They are
covered by rows EFX-0012, 0015 and 0016 of `docs/parity/effect-matrix.csv`.

## Already being fixed (not re-scoped)

- **SS1**: station damage smoke. Its brief describes stations only, so probes (same native call) are gap 9.
- **MB1**: mining lightning bolt.

## Ranked gaps

Ordered by my judgement of how much a player sees: how often it happens and how large it is. "Parity" means on by default;
"flag" means a presentation idea. All 13 are parity.

### 1. Missing explosions: probes, bombed alephs, blast rounds — missing, parity
- **Scope:** Create the native explosion for a destroyed or expired probe (type `SmallShip`), a detonating aleph bomb (type `BigShip`, at the far mouth, and at the near one for dual bombs), and each blast-power round on impact or expiry (type `Missile`). Desktop and Browser.
- **Out of scope:** Damage, blast radius, new explosion art, the existing five senders.
- **Verification:** Tests that each case yields exactly one explosion of the right type, place and sector, and none for viewers who should not know of it; one capture of each.

### 2. Shield flares on every shield hit — partial, parity
- **Scope:** Raise a flare whenever a ship's working shield takes damage: missile hits, blast splash, mines, and hits that break through (native shows flare and spark together). Honour `c_dmgidNoFlare` and refuse a fifth flare. Stop flares on stations.
- **Out of scope:** Flare shape, art and lifetime; damage rules; hit sounds beyond keeping them unchanged.
- **Verification:** Tests per damage source, for a downed shield, a collision (no flare), a leaking hit (both effects) and a shielded station (none); capture of a missile hit.

### 3. Browser projectile sprites — missing in Browser, parity
- **Scope:** Draw Browser rounds through the desktop choice of billboard, beam or model, with the box only as fallback, and deliver the needed textures in the Browser packs.
- **Out of scope:** Desktop rendering, projectile simulation, new art.
- **Verification:** Tests that each visual kind picks the same renderer as desktop; matching captures of three weapons; Browser frame time in a large fight.

### 4. One engine glow per nozzle — partial, parity
- **Scope:** Draw one glow at every frame whose name contains "thrust", and none when a native model has no such frame. Keep the aft-centre fallback for stand-in models. Desktop and Browser.
- **Out of scope:** Glow colour and size curve, plume particles, missiles (gap 8).
- **Verification:** Tests with 0, 1, 2 and 4 thrust frames, and a smoke-only hull; inspector capture of a twin-engine fighter.

### 5. Afterburner plume from the real nozzles — partial, parity
- **Status (BP1, 2026-12-24):** done on desktop as the choice `classic` of `visuals.booster.look`, beside two new looks that burn in the real nozzles. `classic` is not the default (`a` is); missing in the browser, whose art pack has no `e_booster`. The count below is corrected there: of the 179 hull models of `PCore001.igc`, 121 have a "smoke" frame, none a "rocket" frame, and 58 have neither. `BOOSTER_EXHAUST_BP1.md`.
- **Scope:** Emit from every "smoke" frame using the native `e_booster` particle (ejection 12-15, random velocity spread, bright orange start), and keep fire+smoke only for "rocket" frames. A native hull with neither frame gets no plume.
- **Out of scope:** Afterburner physics, sound, missile exhaust, per-engine ribbons.
- **Verification:** Tests on emitter count, position and particle type per frame name; capture beside the current look. Show the owner first: 24 of 79 hulls would lose the plume they have now.

### 6. Smoke and exhaust density, missile exhaust timing — partial, parity
- **Status:** the ship part is done in the look `classic` (BP1, 2026-12-24). Missiles and damage smoke are done for everyone (DS1, 2026-12-25), `SMOKE_DENSITY_DS1.md`. Two corrections: at 60 pictures a second native lets a damage vent go one puff below 120 units a second, so the count was right there and the puffs' size was the larger gap; and setting 2 of `SmokeEffects` also turns on the performance mode (`Allegiance/src/WinTrek/WinTrek.cpp:5024-5033`).
- **Scope:** Raise the particles-per-frame limit from 1 to native's shipped default of 3 for missile exhaust, ship plume and damage smoke (sparks already use 3). For missiles, add the native distance-based count, start at activation, and use the type's real radius and "rocket" frame.
- **Out of scope:** Particle curves and art, a new smoke option, which frames ships emit from (gap 5).
- **Verification:** Tests of particle count against speed and frame time, and none before missile activation; capture of a missile beside the current look; frame time in a large fight, since pools and Browser budgets fill faster.

### 7. Authored ship lights — done in NL1 (was partial), parity
- **Scope:** Use each hull's own `lights` data (position, colour, timing) with the station code and its 32-pixel cutoff. Keep the three-light layout only for models that are not native.
- **Out of scope:** Station lights, probe lights (gap 9), bloom.
- **Verification:** Tests that light count, position and phase match the model, and that a native hull without lights shows none; captures of three hulls.

### 8. Missile engine glow — missing, parity
- **Scope:** Draw the full-power glow at each missile's "thrust" frame once the missile activates. All 13 missile models have one. Desktop and Browser.
- **Out of scope:** Missile smoke and fire, homing, a coloured ribbon (native has none).
- **Verification:** Test for glow position, and none before activation; capture of a missile in flight.

### 9. Probe damage smoke and lights — done in NL1 (was missing), parity
- **Scope:** Vent smoke from damaged probes using the hull fraction the client already receives (`src/Allegiance.ClientCore/State/ProbeEntity.cs:35`), and draw authored lights on probe models. Reuse SS1's emitter if it has landed.
- **Out of scope:** Stations (SS1), probe explosions (gap 1), probe damage rules.
- **Verification:** Tests for smoke starting at 90% hull and stopping on repair, and for lights on a lit and an unlit model; one capture.

### 10. Cockpit zoom when entering an aleph — missing, parity
- **Scope:** In cockpit view, inside the nearest aleph's radius, narrow the field of view to `(range / radius) × 50°`, never below 0.1° or above the current zoom. Desktop and Browser.
- **Out of scope:** External cameras, transit flash and sparks, aleph physics.
- **Verification:** Tests at the edge, half radius and centre, and with a player zoom active; a transit recording. Check picking and HUD markers use the same view.

### 11. Waypoint buoys in normal games — partial, parity
- **Scope:** Draw the spinning white buoy decal (radius 20) for waypoint orders the player gave or received, from `ClientWorld.CommandBuoys`, as training already does. Desktop and Browser.
- **Out of scope:** Order messages, buoy ids, HUD markers, sector-only orders.
- **Verification:** Tests for sector filtering, hidden buoys and removal when the order ends; two-client capture. Native buoys are visible unless marked hidden (`Allegiance/src/Igc/igc.h:1921`; the one hidden case is `Allegiance/src/Igc/shipIGC.cpp:2730`).

### 12. Damage smoke at the point of impact — partial, parity
- **Scope:** Place each new vent toward the hit that opened it, at one third of the hit offset, using hit positions the client already has. Do not open vents for `c_dmgidNoDebris` damage, which includes all blast splash.
- **Out of scope:** Smoke look, vent count thresholds, stations until SS1 lands.
- **Verification:** Tests that a nose hit vents at the nose while the ship turns, and that splash opens none; needs a decision on hits the client is not told about.

### 13. Browser cockpit view — missing in Browser, parity
- **Status (DS1, 2026-12-25):** the own damage smoke no longer draws in the Browser cockpit. The jiggle is open.
- **Scope:** Apply the shared `FlightJiggle` to the Browser cockpit view for afterburner and collisions, and stop the own ship's damage smoke drawing there, as desktop does.
- **Out of scope:** Other cameras, desktop behaviour, tuning.
- **Verification:** Tests that cockpit shakes and chase does not, that own smoke shows only outside the cockpit, and that mouse picking stays steady.

## Not found or not verified

- **Not found:** a native cloak fade; a caller that makes the cone visible in the game; the native header `Igc/buildingeffectigc.h` cited by `GLOSSARY.md` (absent from the source tree used here).
- **Not verified:** authored lights on treasure models; whether a station id can equal a ship id, which would put a station-hit flare on that ship (gap 2 removes the case).
