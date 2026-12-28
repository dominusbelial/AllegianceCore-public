# MA024 — does any visual setting let a player see more?

Reading only: no code changed, nothing run, no screenshots.

**Corrections at review (these replace what the text below says):**
- **View range does help with large ships.** The numbers below assume a radius of 15 to 40 m and a 720-line screen. The Attack Carrier has a radius of 150 m (`SHIP_SIZE_SZ1.md:63`): at 20 km that is about 12 pixels on 720 lines and 35 on a 4K screen.
  Native stops drawing at 10 km. Its HUD marker is there either way, so a player learns no position from it, but does see the hull and its engine glow earlier.
- **Aleph glimpse is not secret information.** The sky appears only when the client already knows the partner aleph (`WarpDestinationResolver.cs:36-37`), the same data that autopilot and the sector routes use. It's more convenient than native, no more than that.
- **"Effects detail" is a yes, like the effects tier:** Low has less smoke, so it covers less.
- The field of view (`--flightFov`) belongs in the same list: a narrower one enlarges distant things. It was found but not examined.

Scope checked: the visuals flag table (30 rows, not the plan's 19 — `docs/plans/MODERN_ALLEGIANCE_PLAN.md:734`
is out of date), every use site of those flags, and the client-only graphics settings in `Game1.Session.cs`
(sky tier and its options, effects tier/detail, bloom, soft particles, debris, ship/asteroid art source).
For each one: does on/off let a player see a ship, missile, mine, probe, station, aleph or its destination
earlier, further, more exactly, or through something?

One rule frames all of it: the flags are client-side drawing only. The server decides who is told about
what (per-side sensor net, `src/Allegiance.Server/Server.Broadcast.cs:1797-1822` — a peer receives ship
telemetry for its side's seen ships in its own cluster), and every flag draws from that same wire truth
(`VisualFlags.cs:29-31`, `Game1.Rendering.cs:601-604`). No flag can make the server tell a player more.

## The four that matter most, in plain words

1. **View range** (`visuals.viewRange`). This is the only setting that changes the *distance* you can see
   at. Its default is native's 10 km; it can be raised to 50 km, which draws things in every direction out
   to 50 km instead of native's 10 km dead ahead (up to 14.1 km at 45° off-axis). Only big things gain:
   a station is ~15 px wide at 50 km, a rock ~3 px, a ship under 1 px. Ships, missiles, mines and probes
   gain nothing you can see — and the radar bracket already shows every known ship's range, hull and shield.
2. **Aleph glimpse** (`visuals.aleph.glimpse`). Not a look: it shows the destination sector's sky (planet,
   nebula, stars) inside an aleph's funnel from 3400 units out, full strength at 430 units. Native shows no
   destination at all. It gives away where an aleph leads before anyone would otherwise know — no ships,
   sky only.
3. **Explosion smoke and ejecta** (`visuals.explosions.ejecta` plus the effects tier). The one that can
   *take* sight away. Smoke puffs reach alpha 0.40 each, and only the own ship is protected from them
   (chase-view occluder); other ships, missiles and rocks behind a blast can be blanketed. A player who
   turns effects down sees more of a fight than one who turns them up.
4. **The sun and its glare** (`visuals.simGlare`). Native draws its nine-element lens flare at full alpha
   and size (biggest element 1.5×); the sim version draws a small 0.35° disc at alpha 0.75 with ghosts
   fading to 0.25. A hull near the sun is less washed out with the flag on. Small, and cosmetic for knowing
   where a ship is.

Everything else in the table is backsplash, art or HUD: it changes how things look, not what a player can
learn.

## The table

Defaults are the table defaults (`VisualFlags.cs:219-396`), i.e. a fresh profile. "Yes" = a real change in
what can be seen; "No" = look only; "Can't tell" = the code does not settle it.

| Setting | Default | Answer | Why | file:line |
|---|---|---|---|---|
| `radialVisibility` | on | No (on its own) | Draws by true camera distance instead of the planar far clip, at the *same* 10 km: nothing new appears dead ahead (native's plane is 10 km there) and off-axis native could show up to 14.1 km (10000/cos45°), so the sphere is not a range gain — it removes pop-in. The range comes from `viewRange`. | `Rendering/RadialVisibility.cs:53-62`, `Game1.Rendering.cs:56-67,77-79`; native `WinTrek/WinTrek.cpp:323`; `Rendering/ExternalCameras.cs:48` |
| `viewRange` | 10000 m (1000–50000, step 1000) | **Yes** | Far plane = max(10000, range×1.1) (`RadialVisibility.cs:46-54`), and the per-object gate cuts at range−radius. Raised to 50000 that is 5× native's dead-ahead 10 km in every direction. At 720p/50° FOV: station r≈1000 m ≈ 15 px at 50 km, rock r≈200 m ≈ 3 px, ship r≈15–40 m < 1 px, missile/mine below a pixel already at 10 km. Only stations, rocks and alephs gain perceptible size. Every player can set it (options page, launch `--visuals`); the default equals native, so nobody gains unless they raise it. For ships it is cosmetic: the radar bracket carries range, hull and shield for every ship it lists (the per-kind radar LOD can thin friendly contacts). | `VisualFlags.cs:234-242`, `RadialVisibility.cs:53-62`, `Game1.Rendering.cs:63-66`; page `OptionsMenuModel.cs:278-290`; `MonoGame/Program.cs:251`; HUD `Game1.RadarRoster.cs:330-407` |
| `remoteTimeline` | off | No | Remote ships are drawn on a server-stamped playout timeline with a measured delay — behind truth, never ahead of it. At worst a small minus for aiming. | `Game1.cs:1781-1782`, `State/ClientWorld.cs:1487-1497` |
| `subtleDust` | on | No | Faint additive dust grains placed ahead of the eye, drawn behind the ships; same field density as native's Debris preference. It neither hides nor reveals an object. | `Rendering/NativeScene.cs:35-49`, `Game1.Rendering.cs:562-573` |
| `simStars` | on | No | Sparse star points at infinity — backdrop only. | `Rendering/SpaceVisualMotion.cs:9`, `Rendering/NativeSkyRenderer.cs:201` |
| `simGlare` | on | **Yes** (small) | With it off, native's flare table draws every element at full alpha and size (elements up to 1.5×, native `effect/efimage.cpp:601-613`); with it on, the sun is a 0.35° disc (alpha 0.75) and the ghosts fade to 0.25. A hull near the sun is less washed out, so slightly easier to make out. The HUD marker is unaffected, so this is only about the hull pixels. | `Rendering/SimGlare.cs:10-16`, `Rendering/LensFlareRenderer.cs:136-146`; native `effect/efimage.cpp:601-613` |
| `starStreaks` | on | No | Short tails on star points while the view turns, capped at 8 px at 540 lines; no scene pixels are sampled. | `Rendering/SpaceVisualMotion.cs:47`, `Rendering/SpaceStarRenderer.cs:30` |
| `space.hdrPipeline` | on | No | Float scene target plus one output transform; a tone curve over the same geometry. | `Game1.Lifecycle.cs:871-889` |
| `space.hdrAces` | off | No | Picks ACES or neutral in the same transform — a comparison switch. | `Rendering/SimPalette.cs:36-39` |
| `space.simPalette` | off | No (minus at most) | Exposure 0.9 (10% darker), saturation 0.75, bloom threshold 1.2 / contribution 0.08, applied to the scene only (the HUD draws after the transform). Darkening cannot help you see; at most it slightly hurts. | `Rendering/SimPalette.cs:66-70`, `Game1.cs:458` |
| `constructionHandoff` | off | No | The finished station is drawn either way; the flag only retires the shrinking build shell sooner. | `Game1.RenderSnapshot.cs:272`, `VisualFlags.cs:109-114` |
| `hangar.loadoutV2` | on | No | Dock menu layout only. | `VisualFlags.cs:116-119` |
| `hud.jetSkin` | off | No | HUD skin; with it off Jet is not in the skin cycle at all. | `Game1.GpuBudget.cs:76-80` |
| `ships.fullDetail` | on | No (cosmetic) | No far sprite and no simpler native mesh, so a distant hull keeps its shape — but the pilot marker already carries the hull-specific icon plus range/hull/shield, and native never *hides* the ship, only simplifies its mesh (native `effect/thinggeo.cpp:1624`). | `Game1.Rendering.cs:607-621`, `Game1.RadarRoster.cs:378-407` |
| `aleph.glimpse` | off | **Yes** | Destination sector's sky drawn inside the funnel: resting disc 1.3× funnel radius at opacity 0.55, faded in from 3400 u and full at 430 u; a transit pulse opens it to 2.4× / 0.92. Up to 6 alephs, nearest first. Sky only — stars, planet, nebula — no ships or station state. Native draws no destination at all. Nobody gets it by default. | `Rendering/AlephGlimpseRenderer.cs:21-24,104-128,326-404`, `VisualFlags.cs:142-145` |
| `aleph.transitSwell` | off | No | Swells the warp star when a ship crosses the aleph; the ship crossing is drawn anyway, and native has no aleph animation at all (`WinTrek/trekigc.cpp:2976-2991`). | `Rendering/AlephVisuals.cs:19-23`, `Rendering/WarpBombVisual.cs:46` |
| `aleph.bombPulse` | off | No | A red funnel pulse beside the bombing countdown that is already on the wire and already drawn natively (native bomb star swell is unconditional). | `Rendering/WarpBombVisual.cs:50`, `VisualFlags.cs:142-145` |
| `trail.perEngine` | off | No | One ribbon per engine instead of one; widths are capped so the set is never wider than the native ribbon, and the trail is drawn either way. | `VisualFlags.cs:147-156`, `Game1.Rendering.cs:230` |
| `engine.factionTint` | on | No (cosmetic) | Halo in the ship's side colour; the side is already the radar bracket's colour. | `Game1.Rendering.cs:1366`, `Game1.RadarRoster.cs:349` |
| `engine.glowFromThrust` | off | No | Glow follows the thrust keys instead of the throttle axis; both the keys and throttle are in the state every viewer already receives, and native shows thrust at once (`WinTrek/WinTrek.cpp:8008`). | `Rendering/EngineGlowRamp.cs:69`, `VisualFlags.cs:163-168` |
| `engine.glowFade` | off | No | A ~0.3 s ramp instead of native's instant change — slower, so nothing earlier. | `Rendering/EngineGlowRamp.cs:71`, `VisualFlags.cs:170-172` |
| `engine.nozzleGlow` | off | No | Softer, evenly lit nozzles, and not while the afterburner fires. | `Game1.Rendering.cs:1367`, `VisualFlags.cs:174-177` |
| `explosions.ejecta` | off (Volumetric tier only) | **Yes — a minus** | Sparks, smoke and debris thrown out by blasts. Smoke puffs reach alpha 0.40 each, premultiplied alpha-blended, and the chase-view occluder that fades smoke over the hull covers the OWN ship only. Other ships, missiles and rocks behind a blast can be covered, so a player with this and the enhanced smoke on sees less of a fight than one on the Native tier. How much cannot be measured without playing. | `Game1.ExplosionEjecta.cs:11-20`, `Rendering/EnhancedSmokeField.cs:16,37`, `Rendering/EnhancedSmokeSizing.cs:189-199` |
| `ships.damageWear` | off | No (cosmetic) | Seams, edge wear and cracks driven by the same hull value that drives the native damage smoke, and every ship's hull fraction is already in its radar contact. Native keeps one texture at any hull strength. | `Game1.Rendering.cs:123-130`, `Game1.RadarRoster.cs:384` |
| `stations.damageWear` | off | No (cosmetic) | Same wear look on stations; no position, size or state readout changes. | `Game1.Rendering.cs:133,2218-2224`, `VisualFlags.cs:187-194` |
| `asteroids.remodel` | off (needs a rock pack) | No | Remodelled rocks only; position, radius, collision and spin stay native. | `Game1.RockRemodel.cs:16`, `VisualFlags.cs:196-199` |
| `cockpit-interior` | off | No (it can only take sight away, and is built not to) | A cabin drawn around the pilot that gives way to every scene object and HUD element, and is skipped while the view moves, while a target is kept, in VR, touch, other skins and modal screens. | `Game1.CockpitInterior.cs:57`, `Rendering/CockpitInteriorGate.cs:56-72`, `VisualFlags.cs:199-206` |
| `cockpit-displays` | off | No | A copy of the own ship's gauges on the cabin console; every value stays on the HUD, and it needs the cabin. | `Game1.CockpitInterior.cs:40`, `VisualFlags.cs:208-210` |
| `crystalLance` | off | No | Crystal-race projectile drawing from the server's round; no stock projectile uses that texture, so it changes nothing for a normal game. | `Game1.CrystalLance.cs:33`, `VisualFlags.cs:212-216` |
| `compactHud` | on | No | Smaller Modern labels/gauges and a bar-style target hull; smaller text reads less well, not more. Modern HUD only. | `VisualFlags.cs:386-395` |
| Sky tier `--sky black\|native\|hd` | black | No | Backdrop only: black = point stars + planet poster, native/HD add the per-sector dome. It changes contrast behind a hull, but no rule hides or reveals an object. | `Game1.Session.cs:224-247`, `Game1.Lifecycle.cs:517`, `Game1.Rendering.cs:2007-2009` |
| `--sky-intensity` | 1.0 (0–2) | Can't tell (it cannot help; it can only wash out) | Brightness of the whole HD backdrop. There is no rule that hides or reveals an object, but a 2× brighter sky lowers the contrast a hull is read against; whether that actually hides a distant hull depends on the artwork and was not measured. | `Game1.Session.cs:253-257` |
| `--sky-lowres`, `--moons`, `--distant-objects`, `--galaxies`, `--giant-objects` | lowres off; the four cut-outs on | No | Asset resolution and extra black-sky cut-outs (moons, galaxies, one giant galaxy). Backdrop only. | `Game1.Session.cs:259-285` |
| Effects tier `--fx native\|enhanced\|volumetric\|displaced` | platform default Volumetric on desktop, Enhanced on Android | **Yes — a minus** (same as ejecta) | Native = sprite explosions, Enhanced = flipbooks + smoke, Volumetric = raymarched fireballs. The tier is the smoke/bloom budget, not a range rule; the heavier tiers put more smoke on screen, which is the covering risk above. | `State/EffectsQuality.cs:16,26-46`, `Game1.Session.cs:174-187` |
| Effects detail (Low/Medium/High) | platform default | No | Low drops soft particles and bloom; it changes smoke/bloom, not what is drawn. | `Game1.GpuBudget.cs:17-27`, `State/EffectsDetail.cs:4` |
| `--bloom on\|off` | off | No (minus at most) | Thresholded bloom composited over the scene (HUD drawn after). Glow over bright areas can wash out highlights; it never adds detail. | `Game1.Session.cs:198-205`, `Game1.GpuBudget.cs:25-27` |
| Soft particles `--soft` | on | No | Fades smoke where it meets opaque geometry; it stops hard smoke edges, it does not hide or reveal objects. | `Game1.Session.cs:189-196` |
| Ambient debris `--debris` / Debris preference | saved preference (native default 1.0); 0 = off | No | Density of the space-dust field (see `subtleDust`). 0 removes the field, which neither helps nor hurts. | `Game1.Session.cs:140-146`, `Rendering/NativeScene.cs:35-49` |
| `--ships native\|meshy`, `--asteroids native\|imported` | native | No | Art source only: same hulls, rocks, positions, sizes. | `Game1.Session.cs:207-222` |

## One line of advice per "yes"

- **viewRange**: keep its default at native's 10000 m and treat anything above it as the player's own
  choice; if that feels wrong for competition, cap it at 10000 or say in the options row that it exceeds
  native visibility. Either way it is one line in the table, not a code change in the renderer.
- **viewRange for ships**: since the radar bracket already gives range/hull/shield for every known ship,
  do not sell the slider as "see ships further"; it is a scenery rule (stations, rocks, alephs).
- **aleph.glimpse**: this is the one real information gain. Decide whether "where does this aleph lead"
  should be free; if not, leave it off by default (it is) and say so in its options row rather than
  pretending it is only a look.
- **explosions.ejecta / effects tier**: if competition matters, the safe default is the Native tier or
  ejecta off; a smoke cloud that covers other hulls is a see-less for the player who enables it, so document
  it as a look with a cost instead of a pure improvement.
- **simGlare**: harmless and mildly helpful (less washout near the sun); keep the 0.35° disc as a constant
  so it cannot grow into a real visibility difference per sector.

## What SU1 (sun) and SK2 (sky light) should watch out for

- The sun's screen size is what washes out the area around it: `SimGlare.HalfAngleDegrees = 0.35°` and the
  native flare table (elements up to 1.5×, `effect/efimage.cpp:601-613`) are what currently bound it. A
  bigger or brighter sun makes hulls, missiles and the HUD markers near it harder to read — that is a real
  (if small) visibility difference between players, so keep the disc a fixed, player-facing constant.
- The flare only draws when the light is on screen and it does not depth-test the scene
  (`Rendering/LensFlareRenderer.cs:100-101,136-146`); a new sun must keep that backdrop treatment or it will
  start clipping against rocks.
- The destination glimpse renders through the SAME sky-tier renderer (`Game1.Lifecycle.cs:517`), and its
  cache is invalidated only by the stars/glare signature (`Rendering/AlephGlimpseRenderer.cs:481-495`). If
  SU1/SK2 adds a per-sector sun disc or light, that signature must include it, or a cached destination will
  keep an old sky.
- `radialVisibility` leaves the backdrop alone because it has its own infinite-range placement
  (`Rendering/RadialVisibility.cs:29-33`); a new sun must not be placed inside the radial far plane, or it
  will pop at the range edge when the player changes `viewRange`.
- Light on ships: per-object lighting is not a visibility gate anywhere in the code. Keep it that way — no
  shadow or dark-side rule may make a hull, rock or station invisible at range, because the HUD does not
  depend on light either (the radar bracket is depth- and light-independent).
- The output transform and bloom the new sun will land in are exposure 0.9 / saturation 0.75 / bloom
  threshold 1.2 (`Rendering/SimPalette.cs:66-70`, `Game1.GpuBudget.cs:25-27`); that is where a bright sun
  turns into washed-out targets.

## What I did not check

- The server's sensor/fog rules themselves (I read only the broadcast comment that ship telemetry follows
  the side's seen ships in its own cluster, `Server.Broadcast.cs:1797-1822`); per-flag parity of those rules
  is not this task.
- The Android/Quest head, the browser interpreter and the VR repeat pass — their own camera and sky paths.
- No run, no screenshot: the smoke/ejecta covering amount and the "what a player notices" side of the four
  "yes" answers are reasoned from the code, not measured. No pixel measurements were taken.
- How the options page renders each row, and whether any of these rows are hidden on a platform.
- `--flightFov` (client-only, default native 50°, `Game1.Session.cs:148-155`) and window size/aspect are
  real field-of-view levers in the same sense; they are not visuals flags, so they are only noted here.
