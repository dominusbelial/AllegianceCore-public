# AllegianceCore port additions

This register records behavior and configuration AllegianceCore adds beyond native FreeAllegiance. It is a documentation-only inventory; it does not change any flag, default, rule, or parity score. Native FreeAllegiance C++ sources are not present in this worktree, so citations below are to this repository. Defaults are the current source defaults; where a later approval flipped a default, the approval column names that report or commit. `"not found"` means no approval report or task ID was located for that specific default.

"First Flight" is the port-made first lesson (MA-008, `TrainingMissionIds.PortFirstFlight`). It sits above the native training list and is not native Basic Flight, which has its own row below. Client-side host-binding, multicast and loopback default literals are intentionally omitted to keep this public document free of IP addresses and URLs.

| Name | Layer | Flag or setting | Default | Source | Approval |
| --- | --- | --- | --- | --- | --- |
| Radial visibility | presentation | `visuals.radialVisibility` | on | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:298` | `docs/reports/VISUAL_FLAGS_RADIAL_VISIBILITY_P979.md`; commit `b1d8a26ce` |
| Remote timeline | presentation | `visuals.remoteTimeline` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:305` | `docs/reports/REMOTE_TIMELINE_P985.md` |
| View range | presentation | `visuals.viewRange` | 10000 | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:311` | `docs/reports/VISUAL_FLAGS_RADIAL_VISIBILITY_P979.md` |
| Subtle dust | presentation | `visuals.subtleDust` | on | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:320` | `docs/reports/SIM_SPACE_FLAGS_P982.md`; commit `b1d8a26ce` |
| Sim stars | presentation | `visuals.simStars` | on | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:320` | `docs/reports/SIM_SPACE_FLAGS_P982.md`; commit `b1d8a26ce` |
| Sim glare | presentation | `visuals.simGlare` | on | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:321` | `docs/reports/SIM_SPACE_FLAGS_P982.md`; commit `b1d8a26ce` |
| Star streaks | presentation | `visuals.starStreaks` | on | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:322` | `docs/reports/SIM_SPACE_FLAGS_P982.md`; commit `b1d8a26ce` |
| HDR scene | presentation | `visuals.space.hdrPipeline` | on | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:327` | `docs/reports/HDR_FOUNDATION_P984.md`; commit `b1d8a26ce` |
| ACES output curve | presentation | `visuals.space.hdrAces` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:334` | `docs/reports/HDR_FOUNDATION_P984.md` |
| Sim palette | presentation | `visuals.space.simPalette` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:344` | `docs/reports/SIM_PALETTE_P989.md` |
| Instant build hand-off | presentation | `visuals.constructionHandoff` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:370` | `docs/reports/CONSTRUCTION_EFFECT_P997.md` |
| Loadout V2 | presentation | `visuals.hangar.loadoutV2` | on | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:376` | `docs/reports/LOADOUT_V2_RENDERER_P1014.md`; commit `dd5614364` |
| What is this for? | presentation | `visuals.hangar.itemPurpose` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:383` | `SHOP_TEXTS_MA010.md` |
| Jet HUD skin | presentation | `visuals.hud.jetSkin` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:390` | `docs/reports/JET_SKIN_SCAFFOLD_P1035.md` |
| Full ship detail | presentation | `visuals.ships.fullDetail` | on | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:395` | commit `c5d84d8a0`; report not found |
| Aleph glimpse | presentation | `visuals.aleph.glimpse` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:402` | `docs/reports/ALEPH_NATIVE_AND_FLAGS_P1123.md` |
| Aleph transit swell | presentation | `visuals.aleph.transitSwell` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:404` | `docs/reports/ALEPH_NATIVE_AND_FLAGS_P1123.md` |
| Aleph bomb pulse | presentation | `visuals.aleph.bombPulse` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:406` | `docs/reports/ALEPH_NATIVE_AND_FLAGS_P1123.md` |
| Aleph look | presentation | `visuals.aleph.look` (`classic`, `a` deep well, `b` spiral, `c` bent space) | `a` | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:410` | `ALEPH_LOOK_AL1.md`, `ALEPH_DEFAULT_AL2.md`; look `a` as the default approved by the owner 2026-12-24. `classic` is the picture of native's aleph (`effect/alephgeo.cpp:79-142`) |
| Shot look | presentation | `visuals.shots.look` (`classic`, `a` electric, `b` plasma); desktop only | `a` | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:414` | `SHOT_LOOKS_FX4.md`; look `a` as the default approved by the owner 2026-12-24. `classic` is the picture native draws (`Igc/projectileIGC.cpp:50-80`, `WinTrek/trekigc.cpp:1772-1803`) |
| Per-engine trail | presentation | `visuals.trail.perEngine` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:438` | `P1154_REPORT.md` |
| Explosion ejecta | presentation | `visuals.explosions.ejecta` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:474` | `EXPLOSION_EJECTA_FX1.md`; `EXPLOSION_TUNING_FX2.md` |
| Ship damage wear | presentation | `visuals.ships.damageWear` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:481` | `DAMAGE_WEAR_DW1.md` |
| Remodelled ship look | presentation | `ALLEGIANCE_REMODEL_PACK_PATH` | unset (classic look only) | `src/Allegiance.Core/ExternalPaths.cs:51` | `TWO_ART_SOURCES_MA019.md` |
| Ship look switch | presentation, input | `Alt+L` (`SwitchShipLook`); Ctrl+F6 row "Ship look"; exists only with a remodel pack | classic | `src/Allegiance.ClientCore.Game/Rendering/InputActionCatalog.cs:629` | `LIVE_LOOK_SWITCH_MA020.md` |
| Aleph look switch | presentation, input | `Alt+Y` (`CycleAlephLook`); Options, Visuals, row "Aleph look"; `player.json` keeps `aleph.look` only once a look was chosen | `a` | `src/Allegiance.ClientCore.Game/Rendering/InputActionCatalog.cs:668` | `ALEPH_LOOK_AL1.md` |
| Shot look switch | presentation, input | `Alt+O` (`CycleShotLook`); Options, Visuals, row "Weapon shots"; `player.json` keeps `shots.look` only once a look was chosen | `a` | `src/Allegiance.ClientCore.Game/Rendering/InputActionCatalog.cs:672` | `SHOT_LOOKS_FX4.md` |
| Laser cannon look | presentation | `visuals.laserCannon.look` (`standard`, `a` electric, `b` dense plasma); Options, Visuals, row "Laser cannon"; no key; desktop only; `player.json` keeps it only once a look was chosen | `a` | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:417` | `LASER_CANNON_FX5.md`; look `a` as the default approved by the owner 2026-12-24. `standard` follows `shots.look`. Only the types drawn with the native models `dn_ptlascan1` and `dn_ptlascan2` (`Igc/projectileIGC.cpp:50-56`) |
| Shield hit look | presentation | `visuals.shieldHits.look` (`classic`, `a` cells, `b` ripples) | `a` | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:420` | `EFFECT_LOOKS_FX3.md`; look `a` as the default approved by the owner 2026-12-24. `classic` is native's flare (`effect/thinggeo.cpp:1243-1304`) |
| Mining beam look | presentation | `visuals.miningBeam.look` (`classic`, `a` blue arc, `b` golden drill) | `a` | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:422` | `EFFECT_LOOKS_FX3.md`; look `a` as the default approved by the owner 2026-12-24. `classic` is native's bolt (`effect/efgeo.cpp:858-980`) |
| Damage flash | presentation | `visuals.damageFlash.look` (`full`, `edge`, `off`) | `edge` | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:425` | asked for by the owner 2026-12-24. Native only blinks the hull and shield gauges (`Artwork/dialog.mdl:2403-2506`, `WinTrek/WinTrek.cpp:8937-8955`), which `off` gives |
| Booster exhaust look | presentation | `visuals.booster.look` (`standard`, `classic` native, `a` jet, `b` blaze); Options, Visuals, row "Booster exhaust"; no key; desktop only; `player.json` keeps it only once a look was chosen | `a` | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:428` | `BOOSTER_EXHAUST_BP1.md`; look `a` as the default approved by the owner 2026-12-24. `standard` is the port's own picture since P358; `classic` is native's (`effect/thinggeo.cpp:758-917`), where a hull without a "smoke" or "rocket" frame shows nothing; `a` and `b` are additions |
| Model light look | presentation | `visuals.modelLights.look` (`classic`, `a` small lamps, `b` cinematic); desktop only | `a` | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:431` | asked for by the owner; look `a` as the default approved by the owner 2026-12-25; `MODEL_LIGHTS_NL1.md`. `classic` is native's decal (`effect/efapp.cpp:99-235`) |
| Chaff look | presentation | `visuals.chaff.look` (`classic` native, `a` foil glints); Options, Visuals, row "Chaff"; no key; desktop only | `classic` | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:535` | asked for by the owner, who has not chosen a default yet; `SIZES_AND_SOUNDS_CS1.md`. `classic` is native's picture at native's size (`Igc/chaffigc.cpp:42-85`) |
| Classic beam seen from the side | presentation | none; classic shots only | on | `src/Allegiance.ClientCore.Game/Rendering/ProjectileSpriteRenderer.cs` | `SIZES_AND_SOUNDS_CS1.md`; not separately approved. Native turns the strip of a beam edge-on when it crosses the view, so it disappears (`zlib/vector.cpp:6-31`, `engine/context.cpp:2322-2336`); the port keeps it upright and visible, as it did before |
| Faction art look | presentation | `visuals.factionArt.look` (`off`, `classic` native, `a` dim, `b` bright); Options, Visuals, row "Faction art"; no key; desktop only; `player.json` keeps it only once a look was chosen | `a` | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:434` | asked for by the owner 2026-12-25, look `a` until the owner has chosen; `FACTION_ART_FA1.md`. `classic` is native's picture (`WinTrek/load.cpp:845-858`, `WinTrek/teamscreen.cpp:2479-2491`); `a` and `b` are additions made from the same files |
| Shield hit look switch | presentation, input | `Alt+H` (`CycleShieldHitsLook`); Options, Visuals, row "Shield hits"; `player.json` keeps `shieldHits.look` only once a look was chosen | `a` | `src/Allegiance.ClientCore.Game/Rendering/InputActionCatalog.cs:660` | `EFFECT_LOOKS_FX3.md` |
| Mining beam look switch | presentation, input | `Alt+D` (`CycleMiningBeamLook`); Options, Visuals, row "Mining beam"; `player.json` keeps `miningBeam.look` only once a look was chosen | `a` | `src/Allegiance.ClientCore.Game/Rendering/InputActionCatalog.cs:661` | `EFFECT_LOOKS_FX3.md` |
| Saved ship look | presentation | `player.json:ShipLook` | absent (classic) | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:131` | `LIVE_LOOK_SWITCH_MA020.md` |
| Look comparison in the loadout screen | presentation, input | button "Compare looks" on the ship preview; exists only with a remodel pack, in Loadout V2 | closed | `src/Allegiance.ClientCore.Game/Game1.LookComparison.cs:14` | `HANGAR_COMPARE_MA022.md` |
| Local look packs | presentation, audio | `look-packs/*/pack.json` beside `player.json`; Ctrl+F6 rows "Look pack" exist only with packs | none; a found pack is off | `src/Allegiance.ClientCore.Game/LookPacks/LookPack.cs:31` | `LOOK_PACKS_MA047.md` |
| Saved look packs | presentation, audio | `player.json:LookPacks` | absent (none) | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:151` | `LOOK_PACKS_MA047.md` |
| Station damage wear | presentation | `visuals.stations.damageWear` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:486` | `DAMAGE_WEAR_DW1.md` |
| Remodelled asteroids | presentation | `visuals.asteroids.remodel` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:492` | `REMODELLED_ASTEROIDS_AS2.md` |
| Cockpit interior | presentation | `visuals.cockpit-interior` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:499` | `COCKPIT_INTERIOR_MA027.md` |
| Cockpit display | presentation | `visuals.cockpit-displays` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:505` | `COCKPIT_DISPLAY_MA028.md` |
| Crystal Lance beam | presentation, input | `visuals.crystalLance` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:512` | `CRYSTAL_LANCE_LOOK_P1164.md` |
| Compact HUD | presentation | `visuals.compactHud` | on | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:524` | `docs/reports/COMPACT_MODERN_HUD_P1107.md`; commit `4d9e599f5` |
| Visual launch override | presentation | `--visuals key=on,...` | none | `src/Allegiance.ClientCore.Game/Game1.Session.cs:163` | `docs/reports/VISUAL_FLAGS_RADIAL_VISIBILITY_P979.md` |
| Profile visual group | presentation | `player.json:visuals` | absent; table defaults | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:129` | `docs/reports/VISUAL_FLAGS_RADIAL_VISIBILITY_P979.md` |
| Visual options page | presentation | `Visuals` options group | follows flags | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:73` | `docs/reports/VISUAL_FLAGS_RADIAL_VISIBILITY_P979.md` |
| Side-tinted engine glow | presentation | `visuals.engine.factionTint` | on | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:445` | `ENGINE_GLOW_NG4.md`; `ENGINE_GLOW_SIZE_NG4B.md` |
| Engine glow from thrust keys | presentation | `visuals.engine.glowFromThrust` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:454` | `ENGINE_GLOW_SIZE_NG4B.md`; `ENGINE_GLOW_OPTIONS_NG4C.md` |
| Engine glow fade | presentation | `visuals.engine.glowFade` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:461` | `ENGINE_GLOW_OPTIONS_NG4C.md` |
| Calm nozzle glow | presentation | `visuals.engine.nozzleGlow` | off | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:467` | `ENGINE_GLOW_OPTIONS_NG4C.md` |
| Contact marker fade | presentation | `visuals.contacts.markerFade` | off (native: full strength at once) | `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:518` | `SHIP_SIGHT_SI1.md` |
| Own-scanner sight kept half a second | client rule | none | 0.5 s after the own scanner last had the ship (native: its side sweep keeps it until the next sweep) | `src/Allegiance.ClientCore/State/ClientWorld.OwnSight.cs:21` | `SHIP_SIGHT_SI1.md` |
| Enhanced explosion/smoke renderer | presentation | `--fx native,enhanced` | enhanced | `src/Allegiance.ClientCore.Game/Game1.Session.cs:172` | `docs/reports/P546_ENHANCED_EXPLOSIONS_AND_SMOKE.md` |
| Effects quality tier | presentation | `--fx` requested tier | platform default | `src/Allegiance.ClientCore.Game/Game1.Session.cs:179` | `docs/reports/P579_ADOPT_VOLUMETRIC_EXPLOSIONS.md` |
| Volumetric renderer choice | presentation | `--fx displaced` | RaymarchA | `src/Allegiance.ClientCore.Game/Game1.Session.cs:187` | `docs/reports/P582_VOLUMETRIC_BLACK_WORLD_AND_DISPLACED_EROSION.md` |
| Soft particles | presentation | `--soft` | on | `src/Allegiance.ClientCore.Game/Game1.Session.cs:196` | `docs/reports/P547_SHADERS_SOFT_PARTICLES_BLOOM.md` |
| Thresholded bloom | presentation | `--bloom` | off | `src/Allegiance.ClientCore.Game/Game1.Session.cs:205` | `docs/reports/P547_SHADERS_SOFT_PARTICLES_BLOOM.md` |
| Native ship meshes | presentation | `--ships` | native | `src/Allegiance.ClientCore.Game/Game1.Session.cs:213` | `docs/reports/P566_NATIVE_SHIP_MESHES.md` |
| Native asteroid meshes | presentation | `--asteroids` | native | `src/Allegiance.ClientCore.Game/Game1.Session.cs:222` | `docs/reports/P567_NATIVE_ASTEROIDS.md` |
| Sky tier | presentation | `--sky black,native,hd,procedural`; "Sky" row on the Visuals page (saved in `graphics.json`) | black | `src/Allegiance.ClientCore.Game/Game1.Session.cs:232` | `docs/reports/P588_BLACK_SKY_DEFAULT.md` |
| Procedural sky per sector, with a simple sun, tinted dust and grain at the output | presentation | `--sky procedural` (native shows a picture dome per sector: `Allegiance/src/Igc/clusterIGC.cpp:42-43`) | off | `src/Allegiance.ClientCore.Game/Rendering/Sky/ProceduralSky.cs:15` | `PROCEDURAL_SKY_SK1.md` |
| Faint veil of gas and more small stars all around the procedural sky | presentation | part of `--sky procedural`, no switch of its own (native shows a picture dome per sector: `Allegiance/src/Igc/clusterIGC.cpp:42-43`) | off | `src/Allegiance.ClientCore.Game/Rendering/Sky/SkyField.cs:202` | `SKY_VEIL_SK4.md` |
| New sun: a glowing sun per sector that ships, stations and rocks can hide, light over the scene, bright rims on HD-lit hulls | presentation | `visuals.space.sun` (native draws eight flare pictures and no test of what covers the sun: `Allegiance/src/effect/efimage.cpp:600-613, 704-749`) | off | `src/Allegiance.ClientCore.Game/Rendering/Sky/SunLook.cs:37` | `SUN_SU1.md` |
| Sky light: the computed sky colours ships, stations and rocks, in place of the flat ambient, the constant blue second light and the sheen on metal | presentation | `visuals.space.skyLight` (native: ambient 0.25 and a constant blue second light, `Allegiance/src/Igc/clusterIGC.h:321-334`) | off | `src/Allegiance.ClientCore.Game/Rendering/Sky/HullLight.cs:19` | `SKY_LIGHT_SK2.md` |
| Planets: a sector's planet is a turning globe with ground, clouds, air and a night side, lit by the sector's sun and able to cover it, in place of a flat picture that faces the camera | presentation | `visuals.space.planets` (native: an unlit square, `Allegiance/src/effect/efimage.cpp:515-565`) | off | `src/Allegiance.ClientCore.Game/Rendering/Sky/PlanetRenderer.cs:13` | `PLANETS_SK3B.md` |
| Planets, two more worlds: Rust (a dried-out sea with one storm) and Shatter (no air, a deep basin, a turning ring of rubble); the table from native's pictures to worlds uses all five | presentation | part of `visuals.space.planets` (native: an unlit square, `Allegiance/src/effect/efimage.cpp:515-565`) | off | `src/Allegiance.ClientCore.Game/Rendering/Sky/PlanetLook.cs:45` | `PLANETS_SK3D.md` |
| Sun glare strength (off, low, normal) | presentation | `SunGlare` in the graphics settings; row on the Visuals page | normal (acts only with the new sun) | `src/Allegiance.ClientCore.Game/Game1.Sun.cs:145` | `SUN_SU1.md` |
| HD sky intensity | presentation | `--sky-intensity` | 1.0 | `src/Allegiance.ClientCore.Game/Game1.Session.cs:270` | `docs/reports/P577_HD_SKY_TIER.md` |
| Low-resolution sky set | presentation | `--sky-lowres` | off | `src/Allegiance.ClientCore.Game/Game1.Session.cs:276` | `docs/reports/P577_HD_SKY_TIER.md` |
| Black-sky moons | presentation | `--moons off` | on | `src/Allegiance.ClientCore.Game/Game1.Session.cs:281` | `docs/reports/P589_SUN_FLARE_MOONS_DISTANT_OBJECTS.md` |
| Distant sky objects | presentation | `--distant-objects off` | on | `src/Allegiance.ClientCore.Game/Game1.Session.cs:286` | `docs/reports/P589_SUN_FLARE_MOONS_DISTANT_OBJECTS.md` |
| Deep-field galaxy field | presentation | `--galaxies off` | on | `src/Allegiance.ClientCore.Game/Game1.Session.cs:292` | `docs/reports/P589b_GALAXY_FIELD_FIX.md` |
| Giant sky object | presentation | `--giant-objects off` | on | `src/Allegiance.ClientCore.Game/Game1.Session.cs:298` | `docs/reports/P592_GIANT_MILKY_WAY_TERRA.md` |
| Remote dead reckoning | presentation | `--noDeadReckon` | on | `src/Allegiance.ClientCore.Game/Game1.Session.cs:120` | `docs/reports/P448B_REMOTE_SHIP_DEAD_RECKONING.md` |
| Remote Hermite interpolation | presentation | `--remoteHermite` | off | `src/Allegiance.ClientCore.Game/Game1.Session.cs:129` | `docs/reports/P813B_REMOTE_SHIP_SMOOTHING.md` |
| Own-ship prediction view | presentation | `--noPrediction` | on | `src/Allegiance.ClientCore.Game/Game1.Session.cs:138` | `docs/reports/P508_NATIVE_OWN_SHIP_CLIENT.md` |
| Ambient dust override | presentation | `--debris` | saved preference | `src/Allegiance.ClientCore.Game/Game1.Session.cs:146` | `docs/reports/P449A_AMBIENT_SPACE_DUST.md` |
| Flight camera FOV | presentation | `--flightFov` | 50 | `src/Allegiance.ClientCore.Game/Game1.Session.cs:155` | `docs/reports/P449B_CAMERA_JIGGLE_FOV.md` |
| Debug overview FOV toggle | tooling | `--debugMode` | off | `src/Allegiance.ClientCore.Game/Game1.Session.cs:100` | `docs/reports/P385_DEBUG_FOV_TOGGLE.md` |
| VR opt-in | presentation | `--vr` or `ALLEGIANCE_VR=1` | off | `src/Allegiance.ClientCore.Vr/VrOptions.cs:9` | `docs/reports/QUEST_Q5_ANDROID_OPENXR_P1117.md` |
| VR loader path | presentation | `ALLEGIANCE_OPENXR_LOADER` | default loader search | `src/Allegiance.ClientCore.Vr/VrOptions.cs:11` | `docs/reports/QUEST_Q5_ANDROID_OPENXR_P1117.md` |
| VR edge darkening (vignette) | presentation | `player.json:vrVignette` (Off, Low, Medium, High); Ctrl+F6 | off | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:92` | `VR_COMFORT_MA031.md` |
| VR snap turn | presentation | `player.json:vrSnapTurn`; Ctrl+F6; keys `VrSnapLeft`, `VrSnapRight` | off | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:96` | `VR_COMFORT_MA031.md` |
| VR fallback message and retry | presentation | `VrRecenter` (Ctrl+Home) or the Ctrl+F6 row while VR is off | always, when VR was asked for | `src/Allegiance.ClientCore.Game/Vr/VrFallbackNotice.cs:12` | `VR_COMFORT_MA031.md` |
| HUD settings file | presentation | `hud.json` or `ALLEGIANCE_HUD_SETTINGS` | user config path | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:161` | `docs/reports/UI_SKINS_P972.md` |
| HUD skin selection | presentation | `hud.skin` | fresh Modern; existing profile Classic | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:17` | `docs/reports/SKINS_1B_IDS_MIGRATION_P981.md` |
| Jet palette variant | presentation | `hud.jetPalette` | green | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:42` | `docs/reports/JET_AMBER_P1041.md` |
| HUD scale | presentation | `hud.size` | 1.0 | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:69` | `docs/reports/P833_HUD_SCALE.md` |
| Color-blind-safe HUD palette | presentation | `hud.colorBlindSafe` | off | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:70` | not found |
| Round radar border | presentation | `hud.roundRadar` | off | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:73` | `docs/reports/HUD4_RADAR_CONTACTS.md` |
| Translucent damage wash | presentation | `hud.damageWash` | on | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:77` | `docs/reports/HUD10_CHAT_STATUS_WARNINGS.md` |
| Gauge percentage readout | presentation | `hud.gaugePercentage` | off | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:81` | `docs/reports/HUD14_CLASSIC_GAUGES.md` |
| Chat pane configured lines | presentation | `hud.chatLines` | 7 | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:87` | `docs/reports/HUD11_LAYOUT_PERF.md` |
| Joystick turning indicator | presentation | `hud.showJoystickIndicator` | on | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:93` | `docs/reports/HUD19_CENTRE_HUD_BLEND.md` |
| Joystick page | presentation | F6 then `J`, with a joystick connected | available; one line on F6 without a joystick | `src/Allegiance.ClientCore.Game/Game1.JoystickPage.cs:21` | `JOYSTICK_BINDING_SCREEN_MA013.md` |
| Dead zone per joystick axis | presentation | `deadZone` on an axis in `joystick.json` | 0.1, native's small dead zone | `src/Allegiance.ClientCore.Game/Flight/JoystickBindings.cs:57` | `JOYSTICK_BINDING_SCREEN_MA013.md` |
| Centre HUD toggle | presentation | `hud.showCenterHud` | on | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:97` | `docs/reports/P805_HUD_LEFTOVERS.md` |
| Target HUD toggle | presentation | `hud.showTargetHud` | on | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:101` | `docs/reports/P805_HUD_LEFTOVERS.md` |
| 3-D target selection bracket | presentation | `hud.selectionBracket` | null; Classic off, Modern on | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:110` | `docs/reports/P805_HUD_LEFTOVERS.md` |
| Radar label declutter | presentation | `hud.radarDeclutter` | null; Classic off, Modern on | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:123` | `docs/reports/P828_LABEL_DECLUTTER.md` |
| Radar label cap | presentation | `hud.radarLabelMax` | 12 | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:130` | `docs/reports/P828_LABEL_DECLUTTER.md` |
| Radar label telemetry | presentation | `hud.radarLabelTelemetry` | off | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:133` | `docs/reports/P828_LABEL_DECLUTTER.md` |
| Modern HUD density level | presentation | `hud.level` | Tactical | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:138` | `docs/reports/P836_HUD_LEVELS.md` |
| One-time controls hint | presentation | `hud.controlHintSeen` | false | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:167` | `docs/reports/PORT_DEFAULT_LAYOUT_P949.md` |
| Client transport preference | infra | `hud.transport` | Auto | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:169` | `docs/reports/P897_REPORT.md` |
| Graphics settings file | presentation | `graphics.json` or `ALLEGIANCE_GRAPHICS_SETTINGS` | user config path | `src/Allegiance.ClientCore.Game/Rendering/UpscalingSettings.cs:55` | `docs/reports/DESKTOP_ANTIALIAS_P1057.md` |
| Antialiasing mode | presentation | `graphics.antialiasing` | off | `src/Allegiance.ClientCore.Game/Rendering/UpscalingSettings.cs:13` | `docs/reports/DESKTOP_ANTIALIAS_P1057.md` |
| FSR upscaling | presentation | `graphics.upscaling` | off | `src/Allegiance.ClientCore.Game/Rendering/UpscalingSettings.cs:14` | `docs/reports/P643_GPU_MEASURE_FSR1.md` |
| FSR preset | presentation | `graphics.preset` | Quality | `src/Allegiance.ClientCore.Game/Rendering/UpscalingSettings.cs:15` | `docs/reports/P643_GPU_MEASURE_FSR1.md` |
| FSR sharpness | presentation | `graphics.sharpness` | 0.5 | `src/Allegiance.ClientCore.Game/Rendering/UpscalingSettings.cs:19` | `docs/reports/P687_REAL_GPU_FSR_GC.md` |
| HD textures | presentation | `graphics.hdTextures` | on | `src/Allegiance.ClientCore.Game/Rendering/UpscalingSettings.cs:20` | `docs/reports/HD5_CLASSIC_HD_DEFAULT.md` |
| Experimental HD PBR | presentation | `graphics.hdPbr` | off | `src/Allegiance.ClientCore.Game/Rendering/UpscalingSettings.cs:25` | `docs/reports/HD6_PBR_TUNING.md` |
| Effects detail budget | presentation | `graphics.effects` | Medium | `src/Allegiance.ClientCore.Game/Rendering/UpscalingSettings.cs:26` | `docs/reports/LOOK1_EFFECTS_LIGHTING.md` |
| Dynamic resolution | presentation | `graphics.dynamicResolution` | off | `src/Allegiance.ClientCore.Game/Rendering/UpscalingSettings.cs:27` | `docs/reports/P687_REAL_GPU_FSR_GC.md` |
| Dynamic-resolution target | presentation | `graphics.targetFrameMs` | 16.667 | `src/Allegiance.ClientCore.Game/Rendering/UpscalingSettings.cs:28` | `docs/reports/P687_REAL_GPU_FSR_GC.md` |
| Player preferences file | presentation | `player.json` or `ALLEGIANCE_PLAYER_SETTINGS` | user config path | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:138` | `docs/reports/P731_INTRO_SCREEN.md` |
| Last server and port | presentation | `player.json:server`, `player.json:port` | empty / 6073 | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:23` | `docs/reports/P731_INTRO_SCREEN.md` |
| Last pilot and lobby | presentation | `player.json:pilot`, `player.json:lobby` | `pilot` / loopback URL | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:25` | `docs/reports/P731_INTRO_SCREEN.md` |
| Recent server list | presentation | `player.json:recent` | empty; cap 8 | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:31` | `docs/reports/P731_INTRO_SCREEN.md` |
| Remembered skirmish setup | presentation | `player.json:skirmish` | null | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:36` | `docs/reports/SP6_GAME_SPEED.md` |
| Startup training suggestion | presentation | `player.json:showStartupTrainingSuggestion` | true | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:44` | `docs/reports/TRAINING_REMINDERS_P1050.md` |
| Performance panel choice | presentation | `player.json:perfPanelShown` | null; Showcase only | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:49` | `docs/reports/P789_SHOWCASE_BENCHMARK_MERGE.md` |
| Chat player-only filter | presentation | `player.json:chatFilterPlayersOnly` | false | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:56` | `docs/reports/P757_PARITY_WAVE_UI8.md` |
| Filter everyone-chat in game | presentation | `player.json:filterChatsToAll` | true | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:64` | `docs/reports/P806_SCREENS_LOBBY_COMMANDER.md` |
| Force feedback | presentation | `player.json:enableForceFeedback` | on | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:72` | `docs/reports/P871_REPORT.md` |
| Positional 3D sound | presentation | `player.json:enable3DSound` | on | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:80` | `docs/reports/P893_REPORT.md` |
| Voice captions | presentation | `player.json:voiceCaptions`; Options → Sound **C** | false | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:84` | `VOICE_CAPTIONS_MA016.md` |
| Sound mix for large battles | presentation | `player.json:newSoundMix`; Options → Sound **X**; Alt+M anywhere (desktop only) | on; off is the classic mix | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:100` | `SOUND_LARGE_BATTLES_SD1.md` (owner, 2026-12-24, after listening) |
| Sound volumes: all, effects, own ship, voices and warnings, music | presentation | `player.json:volumes`; Options → Sound → Volumes **V** (not in the browser) | 100 each, which is today's level | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:97` | `SOUND_LARGE_BATTLES_SD1.md` |
| Invert mouse Y | presentation | `player.json:invertMouseY` | false | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:100` | `docs/reports/MOUSE_OPTIONS_P948.md` |
| Mouse sensitivity | presentation | `player.json:mouseSensitivity` | 0.6 | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:108` | `docs/reports/MOUSE_OPTIONS_P948.md` |
| Local pilot description | presentation | `player.json:pilotDescription` | empty | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:119` | `docs/reports/P761_PARITY_WAVE_UI10.md` |
| Record my matches | presentation | `player.json:recordMatches` | off | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:121` | `RECORD_AND_REWATCH_MA039.md` |
| Recordings size limit | presentation | `player.json:recordingLimitMb` | 500 | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:125` | `RECORD_AND_REWATCH_MA039.md` |
| Watch a recording | presentation | intro menu row (desktop) | available | `src/Allegiance.ClientCore.Game/IntroScreenModel.cs:191` | `RECORD_AND_REWATCH_MA039.md` |
| Recording: last 15 seconds again, sound mix key, start second | presentation | while watching **R** and **M**; digits in the list | available | `src/Allegiance.ClientCore.Game/MatchRecordingScreens.cs:191` | `SOUND_LARGE_BATTLES_SD1.md` |
| Recordings of other game versions | presentation | none; a note in the list | played when messages and core match | `src/Allegiance.ClientCore/Replay/MatchRecordingLayout.cs:17` | `OLDER_RECORDINGS_MA039B.md` |
| Weekly challenge | presentation | intro menu row (desktop); three shipped files, `player.json` folder `challenges` | available | `src/Allegiance.ClientCore.Game/IntroScreenModel.cs:194` | `WEEKLY_CHALLENGE_MA037.md` |
| Challenge goals | presentation | `goal` in a challenge file; judges only, changes no rule | none outside a challenge | `src/Allegiance.SinglePlayer/Challenges/ChallengeGoals.cs:33` | `WEEKLY_CHALLENGE_MA037.md` |
| Best challenge results | presentation | `player.json:challenges` | absent until a challenge was finished | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:40` | `WEEKLY_CHALLENGE_MA037.md` |
| Fixed local start | infra | `SkirmishOptions.StartSeed`, `start_seed` in `spawn_scenario`, `--start-seed` for the skirmish driver | off (random as before) | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:103` | `WEEKLY_CHALLENGE_MA037.md` |
| Mouse and gamepad on the main menu | presentation | click a row; D-pad, A and B on the main menu and the challenge pages | available | `src/Allegiance.ClientCore.Game/Game1.Challenges.cs:148` | `WEEKLY_CHALLENGE_MA037.md` |
| Offline skirmish mode | ruleset | `SkirmishOptions` | local/offline | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:14` | `docs/reports/P727_SINGLE_PLAYER_HOST.md` |
| Expansion core in Skirmish | ruleset | `SkirmishOptions.Core`; Content row on the Skirmish screen; driver-private `ALLEGIANCE_BOT_STATIC_CORE` | stock core; no row unless an expansion core is installed | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:34` | `EXPANSION_CORE_SKIRMISH_P1160B.md` |
| Bots prefer an expansion's own fighter and guns | ruleset | none; only on an installed expansion core | stock choices unchanged | `tools/allegiance-mcp/TechLoadoutSelector.cs:111` | `EXPANSION_CORE_SKIRMISH_P1160B.md` |
| Skirmish fleet sizes | ruleset | `SkirmishOptions.Size` | Small; up to Grand 200v200 | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:38` | `docs/reports/P789_SHOWCASE_BENCHMARK_MERGE.md` |
| Panel fleet sizes | ruleset | `SkirmishSize.Duo`, `SkirmishSize.Squad` | 2v2 / 4v4 choices | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:133` | `docs/reports/QUEST_Q4_OFFLINE_SKIRMISH_P1116.md` |
| Skirmish LAN hosting | ruleset | `SkirmishOptions.HostLan` | false | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:22` | `docs/reports/P901_REPORT.md` |
| Skirmish internet hosting | ruleset | `SkirmishOptions.HostInternet` | false | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:23` | `docs/reports/NAT_TRAVERSAL_P936.md` |
| Skirmish internet lobby URL | ruleset | `SkirmishOptions.InternetLobbyUrl` | empty | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:24` | `docs/reports/NAT_TRAVERSAL_P936.md` |
| Skirmish host port | ruleset | `SkirmishOptions.HostPort` | 6073 | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:26` | `docs/reports/P901_REPORT.md` |
| Skirmish game name | ruleset | `SkirmishOptions.GameName` | `LAN game` | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:27` | `docs/reports/P901_REPORT.md` |
| Skirmish password | ruleset | `SkirmishOptions.Password` | empty | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:28` | `docs/reports/P901_REPORT.md` |
| Skirmish map seed | ruleset | `SkirmishOptions.Seed` | null | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:29` | `docs/reports/P811_DEV_TOOLING.md` |
| Skirmish research speed | ruleset | `SkirmishOptions.ResearchSpeed` | 1 | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:30` | `docs/reports/P733_TECH_FINALE_AND_SPEED.md` |
| Skirmish spectator default | ruleset | `SkirmishOptions.SpectatorDefault` | false | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:31` | `docs/reports/SP5_SPECTATE_DROPIN.md` |
| Skirmish civilizations | ruleset | `PlayerCiv`, `EnemyCiv` | 25 / 3 | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:36` | `docs/reports/P702_TECH_TREE_PLANS.md` |
| Skirmish difficulty | ruleset | `SkirmishOptions.Difficulty` | Normal | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:39` | `docs/reports/P727_SINGLE_PLAYER_HOST.md` |
| Skirmish commander mode | ruleset | `SkirmishOptions.Commander` | AI | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:40` | `docs/reports/P728_SINGLE_PLAYER_COMMANDER.md` |
| Skirmish speed preset | ruleset | `SkirmishOptions.Speed` | Normal | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:41` | `docs/reports/SP6_GAME_SPEED.md` |
| Skirmish goal rotation | ruleset | `SkirmishOptions.GoalRotation` | null | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:49` | `docs/reports/P832G_GOAL_ROTATION.md` |
| Skirmish deadline station rule | ruleset | `SkirmishOptions.StationKillsDecideDeadline` | false | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:51` | `docs/reports/P914_REPORT.md` |
| Skirmish lives budget | ruleset | `SkirmishOptions.Lives` | unlimited | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:61` | `docs/reports/P799_LIVES_LIMIT.md` |
| Skirmish tech mode | ruleset | `SkirmishOptions.TechMode` | research | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:66` | `docs/reports/P705_SHOWCASE_TECH_MODE.md` |
| Skirmish bot gunners | ruleset | `SkirmishOptions.BotGunners` | true | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:71` | `docs/reports/P814_BOT_TURRET_GUNNERS.md` |
| In-process skirmish bots | ruleset | `SkirmishOptions.InProcessBots`, `ALLEGIANCE_SKIRMISH_INPROC` | false | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:76` | `docs/reports/SKIRMISH_INPROC_BOTS_P1114.md` |
| Skirmish tells late bots from stopped bots | presentation | none; `SkirmishBotsHost.AnswerLimit` | silent bots reported after 60 s, a stopped worker at once | `tools/allegiance-mcp/SkirmishBotsHost.cs:38` | `BOT_WORKER_MESSAGE_SW1.md` |
| Offline panel host | ruleset | `SkirmishOptions.OfflinePanel` | false | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:82` | `docs/reports/QUEST_Q4_OFFLINE_SKIRMISH_P1116.md` |
| Skirmish bot count override | ruleset | `SkirmishOptions.BotCounts` | null | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:90` | `docs/reports/SKIRMISH_INPROC_BOTS_P1114.md` |
| Pace home departures | ruleset | `SkirmishOptions.PaceHomeDepartures` | false | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:92` | `docs/reports/HOME_SECTOR_SATURATION_P1106.md` |
| Skirmish start: flying a scout, in the hangar or watching | ruleset | `SkirmishOptions.Start`; row "Start" on the Skirmish screen; `player.json:skirmish.Start` | Flying a scout, every size; code that sets nothing keeps the hangar, or the spectator view for Large/Epic/Grand | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:116` | owner, 2026-12-24; `SKIRMISH_START_SS2.md`; spectator view: `docs/reports/SP5_SPECTATE_DROPIN.md` |
| Skirmish side drawn for each match | ruleset | `SkirmishOptions.OnDrawnSide`; `ALLEGIANCE_SKIRMISH_SIDE=0` or `1` fixes it | drawn for the player's own starts; side 0 for watching, LAN and internet hosting, weekly challenges, First Flight, training and benchmarks | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:135` | owner, 2026-12-24; `SKIRMISH_START_SS2.md` |
| Quick Skirmish row | presentation | row on the main menu; `player.json:quickSkirmishSize` | offered where the offline skirmish is; Small 5v5 (Duo 2v2 on the headset) | `src/Allegiance.ClientCore.Game/Game1.SkirmishStart.cs:123` | owner, 2026-12-24; `SKIRMISH_START_SS2.md` |
| Skirmish sizing override | ruleset | `SkirmishOptions.Sizing` | null | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:101` | `docs/reports/P889_REPORT.md` |
| Skirmish countdown override | ruleset | `SkirmishOptions.StartCountdownSeconds` | null | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:107` | `docs/reports/P889_REPORT.md` |
| Skirmish loopback update floor | ruleset | loopback `broadcast.minUpdateHz` | 20 Hz | `src/Allegiance.SinglePlayer/SkirmishOptions.cs:170` | `docs/reports/P889_REPORT.md` |
| Training and Skirmish chooser | ruleset | Single Player entry | Training / Skirmish | `src/Allegiance.ClientCore.Game/TrainingScreenModels.cs:17` | `docs/reports/P727_SINGLE_PLAYER_HOST.md` |
| Offline training mode | ruleset | `--training` | off; mission list | `src/Allegiance.ClientCore.Game/Game1.Session.cs:50` | `docs/reports/TR2_TRAINING_PLAYABLE.md` |
| Basic Flight and native lessons | ruleset | Training mission list | Introduction, Basic Flight, Basic Weaponry, Enemy Engagement, Command View, Practice Arena, Nanite | `src/Allegiance.ClientCore.Game/TrainingScreenModels.cs:55` | `docs/reports/TR5_TRAINING_MISSIONS_8_10.md` |
| First Flight lesson and hand-off | ruleset | Training mission list, first row | available; selected at first until the player has finished a lesson, then native's recommendation | `src/Allegiance.ClientCore/Training/FirstFlight.cs` | `FIRST_FLIGHT_MA008.md`; plan task MA-008 (decision D4) |
| Training completion and reminders | ruleset | Training flow | enabled | `src/Allegiance.ClientCore.Game/TrainingScreenModels.cs:71` | `docs/reports/TRAINING_REMINDERS_P1050.md` |
| Training order steps pass when the order's target ship is dead (Command View 4.3; Enemy Engagement 8.5 and 9.3) | ruleset | none | always on; native waits for ever | `src/Allegiance.ClientCore/Training/TrainingMission.cs:313` | `MISSION5_STALL_P1173.md`; approval pending |
| Browser quick play entry | ruleset | URL `?play=1`, `?online=1`, `?server=` | not requested | `src/Allegiance.ClientCore.Browser/Pages/BrowserEntry.cs:23` | `docs/reports/BROWSER_QUICK_PLAY_P1132.md` |
| Desktop quick play | presentation | "Quick play" on the main menu | offered; runs only when chosen | `src/Allegiance.ClientCore.Game/Game1.QuickPlay.cs:44` | `DESKTOP_QUICK_PLAY_MA007.md` |
| Quick-play side balancing | ruleset | `server.quickPlayBalance` | false | `src/Allegiance.Server/ServerConfig.cs:1401` | `docs/reports/BROWSER_QUICK_PLAY_P1132.md` |
| Bot civilization strategy | ruleset | `server.bots.civStrategy` | false | `src/Allegiance.Server/BotsConfig.cs:6` | `docs/reports/CIV_STRATEGY_COMMANDER_P1001.md` |
| Bot strategy coverage share | ruleset | `server.bots.civStrategyCoverageShare` | 0.15 | `src/Allegiance.Server/BotsConfig.cs:7` | `docs/reports/CIV_STRATEGY_COMMANDER_P1001.md` |
| Bot strategy environment switch | ruleset | `ALLEGIANCE_BOTS_CIV_STRATEGY` | unset | `src/Allegiance.Server/BotsConfig.cs:8` | `docs/reports/CIV_STRATEGY_COMMANDER_P1001.md` |
| Showcase tech mode | ruleset | `server.showcase.techMode` | unlocked | `src/Allegiance.Server/ServerConfig.cs:12` | `docs/reports/P705_SHOWCASE_TECH_MODE.md` |
| Showcase income multiplier | ruleset | `server.showcase.incomeMultiplier` | 1 | `src/Allegiance.Server/ServerConfig.cs:13` | `docs/reports/P705_SHOWCASE_TECH_MODE.md` |
| Showcase research time scale | ruleset | `server.showcase.researchTimeScale` | 1 | `src/Allegiance.Server/ServerConfig.cs:15` | `docs/reports/P733_TECH_FINALE_AND_SPEED.md` |
| Showcase finale timeout | ruleset | `server.showcase.finaleTimeoutSeconds` | 300 | `src/Allegiance.Server/ServerConfig.cs:17` | `docs/reports/P733_TECH_FINALE_AND_SPEED.md` |
| Showcase match cap | ruleset | `server.showcase.matchCapSeconds` | 3600 | `src/Allegiance.Server/ServerConfig.cs:20` | `docs/reports/MATCH_CAP_P930.md` |
| Showcase deadline station rule | ruleset | `server.showcase.stationKillsDecideDeadline` | false | `src/Allegiance.Server/ServerConfig.cs:22` | `docs/reports/P914_REPORT.md` |
| Showcase loop research plans | ruleset | `server.showcase.loopResearchPlans` | false | `src/Allegiance.Server/ServerConfig.cs:23` | `docs/reports/P705_SHOWCASE_TECH_MODE.md` |
| Showcase goal rotation | ruleset | `server.showcase.goalRotation` | null | `src/Allegiance.Server/ServerConfig.cs:25` | `docs/reports/P832G_GOAL_ROTATION.md` |
| Showcase map rotation | ruleset | `server.showcase.mapRotation` | null | `src/Allegiance.Server/ServerConfig.cs:26` | `docs/reports/RS_F06_ROTATION_SEED_DRAWS.md` |
| Generated map | ruleset | `server.games[].mapGen` | null; file map | `src/Allegiance.Server/ServerConfig.cs:262` | `docs/reports/P397_MAPGEN_FOUNDATION.md` |
| Generated map seed | ruleset | `server.games[].mapGen.seed`, `--map-seed` | null | `src/Allegiance.Server/ServerConfig.cs:397` | `docs/reports/P811_DEV_TOOLING.md` |
| File map seed (warp places and added asteroids) | ruleset | `server.games[].mapSeed`, `--map-seed` | null (new each match) | `src/Allegiance.Server/ServerConfig.cs:206` | `MOVING_WARPS_WP1.md` |
| Research map asteroids keep clear of warps | ruleset | `showcase.techMode=research` | with that mode | `src/Allegiance.Server/Server.Showcase.cs:91` | `MOVING_WARPS_WP1.md` |
| Generated map topology | ruleset | `server.games[].mapGen.type` | empty | `src/Allegiance.Server/ServerConfig.cs:390` | `docs/reports/P398_MAPGEN_RING_FAMILY.md` |
| Generated map treasure/flag controls | ruleset | `mapGen.playerSector...`, `neutralSector...`, `he3Density`, `flagsGame`, `artifactsGame` | null | `src/Allegiance.Server/ServerConfig.cs:402` | `docs/reports/P399_MAPGEN_RADIAL_FAMILY.md` |
| Home assignment experiment | ruleset | `server.games[].homeSwap` | off | `src/Allegiance.Server/ServerConfig.cs:244` | `docs/reports/P924_REPORT.md` |
| Civilization rotation experiment | ruleset | `server.games[].civRotation` | off | `src/Allegiance.Server/ServerConfig.cs:249` | `docs/reports/P937_SHOWCASE_STALL.md` |
| Skirmish preset marker | ruleset | `server.games[].skirmishPreset` | false | `src/Allegiance.Server/ServerConfig.cs:72` | `docs/reports/P914_REPORT.md` |
| Auto next match | ruleset | `server.liveSettings.autoNextMatch.enabled` | true | `src/Allegiance.Server/ServerConfig.cs:470` | `docs/reports/P660_NEXT_MATCH.md` |
| Auto next-match intermission | ruleset | `server.liveSettings.autoNextMatch.intermissionSeconds` | 30 | `src/Allegiance.Server/ServerConfig.cs:472` | `docs/reports/P660_NEXT_MATCH.md` |
| Seen-warp routing | ruleset | `server.liveSettings.seenWarpRouting` | false | `src/Allegiance.Server/ServerConfig.cs:482` | `docs/reports/P923_REPORT.md` |
| Server debug mode | tooling | `server.liveSettings.debugMode` | false | `src/Allegiance.Server/ServerConfig.cs:499` | `docs/reports/P378_DEBUG_MODE.md` |
| Admin simulation time scale | tooling | `server.liveSettings.timeScale` | null; 1.0 | `src/Allegiance.Server/ServerConfig.cs:513` | `docs/reports/P612_CAMERAS_AND_CINEMATIC_MODE.md` |
| Automatic time dilation | ruleset | `server.liveSettings.timeDilation` | auto | `src/Allegiance.Server/ServerConfig.cs:538` | `docs/reports/P618_TIME_DILATION.md` |
| Time-dilation tuning | ruleset | `server.liveSettings.timeDilationAlpha` and five sibling ratio/rate fields | null | `src/Allegiance.Server/ServerConfig.cs:542` | `docs/reports/P618_TIME_DILATION.md` |
| Lifepod endurance override | ruleset | `server.liveSettings.lifepodEnduranceSeconds` | null; native 300 | `src/Allegiance.Server/ServerConfig.cs:579` | `docs/reports/P378_DEBUG_MODE.md` |
| Test harness economy grant | tooling | `server.liveSettings.testHarness.enabled` | false | `src/Allegiance.Server/ServerConfig.cs:644` | `docs/reports/P473_BOT_HARNESS_ECONOMY_GRANT.md` |
| Test harness name prefix | tooling | `server.liveSettings.testHarness.characterNamePrefix` | `mcp-` | `src/Allegiance.Server/ServerConfig.cs:649` | `docs/reports/P473_BOT_HARNESS_ECONOMY_GRANT.md` |
| Test harness wallet | tooling | `server.liveSettings.testHarness.money` | 0 | `src/Allegiance.Server/ServerConfig.cs:654` | `docs/reports/P473_BOT_HARNESS_ECONOMY_GRANT.md` |
| Test harness tech-gate bypass | tooling | `server.liveSettings.testHarness.ignoreTechGate` | true when section enabled | `src/Allegiance.Server/ServerConfig.cs:664` | `docs/reports/P473_BOT_HARNESS_ECONOMY_GRANT.md` |
| Test harness secret | tooling | `server.liveSettings.testHarness.secret` | null | `src/Allegiance.Server/ServerConfig.cs:639` | `docs/reports/P473_BOT_HARNESS_ECONOMY_GRANT.md` |
| Test unlock | tooling | `server.liveSettings.testUnlock.enabled` | false | `src/Allegiance.Server/ServerConfig.cs:705` | `docs/reports/P509_TEST_UNLOCK.md` |
| Test unlock all-tech | tooling | `server.liveSettings.testUnlock.allTech` | true when enabled | `src/Allegiance.Server/ServerConfig.cs:713` | `docs/reports/P509_TEST_UNLOCK.md` |
| Test unlock wallet | tooling | `server.liveSettings.testUnlock.money` | 0 | `src/Allegiance.Server/ServerConfig.cs:723` | `docs/reports/P509_TEST_UNLOCK.md` |
| Admin relocate cheat | tooling | `server.liveSettings.adminCheats.enabled` | false | `src/Allegiance.Server/ServerConfig.cs:747` | `docs/reports/P554_NETWORKED_ARENA.md` |
| Admin cheat names | tooling | `server.liveSettings.adminCheats.allowNames` | empty | `src/Allegiance.Server/ServerConfig.cs:754` | `docs/reports/P554_NETWORKED_ARENA.md` |
| Admin cheat secret | tooling | `server.liveSettings.adminCheats.secret` | null | `src/Allegiance.Server/ServerConfig.cs:759` | `docs/reports/P554_NETWORKED_ARENA.md` |
| Tick profiler | tooling | `server.profiler.enabled` | false | `src/Allegiance.Server/ServerConfig.cs:797` | `docs/reports/P600_TICK_PROFILE_AND_PER_SECTOR_DESIGN.md` |
| Profiler report interval | tooling | `server.profiler.reportIntervalSeconds` | 5 | `src/Allegiance.Server/ServerConfig.cs:801` | `docs/reports/P600_TICK_PROFILE_AND_PER_SECTOR_DESIGN.md` |
| Profiler CSV path | tooling | `server.profiler.csvPath` | null | `src/Allegiance.Server/ServerConfig.cs:806` | `docs/reports/P600_TICK_PROFILE_AND_PER_SECTOR_DESIGN.md` |
| Slow-tick capture | tooling | `server.profiler.slowTickCapture` | false | `src/Allegiance.Server/ServerConfig.cs:819` | `docs/reports/P619_STALL_GC_ALLOC.md` |
| Slow-tick threshold | tooling | `server.profiler.slowTickMs` | 250 | `src/Allegiance.Server/ServerConfig.cs:823` | `docs/reports/P619_STALL_GC_ALLOC.md` |
| Broadcast budget telemetry | tooling | `server.profiler.broadcastBudget` | false | `src/Allegiance.Server/ServerConfig.cs:789` | `docs/reports/BROADCAST_TELEMETRY_P983.md` |
| Scheduling metrics | tooling | `server.profiler.schedulingMetrics` | true | `src/Allegiance.Server/ServerConfig.cs:793` | `docs/reports/P907_REPORT.md` |
| Broadcast immutable snapshot | infra | `server.broadcast.immutableSnapshot` | true | `src/Allegiance.Server/ServerConfig.cs:846` | `docs/reports/P668_BROADCAST_SNAPSHOT.md`; `docs/reports/P887_REPORT.md` |
| Broadcast encode once | infra | `server.broadcast.encodeOnce` | true | `src/Allegiance.Server/ServerConfig.cs:851` | `docs/reports/P669_ENCODE_ONCE.md`; `docs/reports/P887_REPORT.md` |
| Pending stream index | infra | `server.broadcast.pendingStreamIndex` | false | `src/Allegiance.Server/ServerConfig.cs:857` | `docs/reports/PUBLISHER_STREAM_INDEX_P968.md` |
| Ship-status change gate | infra | `server.broadcast.shipStatusChangeGate` | true | `src/Allegiance.Server/ServerConfig.cs:881` | `docs/reports/SHIP_STATUS_CHANGE_GATE_P991.md` |
| Gunfire batching | infra | `server.broadcast.gunfireBatch` | true | `src/Allegiance.Server/ServerConfig.cs:887` | `docs/reports/GUNFIRE_BATCH_P994.md` |
| Fire audience cull | infra | `server.broadcast.fireAudienceCull` | false | `src/Allegiance.Server/ServerConfig.cs:911` | `docs/reports/FIRE_AUDIENCE_CULL_P993.md` |
| Interest tiers | infra | `server.broadcast.interestTiers` | false | `src/Allegiance.Server/ServerConfig.cs:915` | `docs/reports/P677_INTEREST_TIERS.md` |
| Tier 1/2 frequencies | infra | `server.broadcast.tier1Hz`, `tier2Hz` | 5 / 2 | `src/Allegiance.Server/ServerConfig.cs:916` | `docs/reports/P677_INTEREST_TIERS.md` |
| Tier ranges | infra | `server.broadcast.engagementRange`, `midDistanceRange` | 1500 / 6000 | `src/Allegiance.Server/ServerConfig.cs:919` | `docs/reports/P677_INTEREST_TIERS.md` |
| Tier promotion epsilon | infra | `server.broadcast.promotionEpsilon` | 200 | `src/Allegiance.Server/ServerConfig.cs:931` | `docs/reports/P813A_DISTANCE_TIERED_UPDATES.md` |
| Per-viewer pose floor | infra | `server.broadcast.minUpdateHz` | 2 | `src/Allegiance.Server/ServerConfig.cs:937` | `docs/reports/P659_UPDATE_CADENCE.md` |
| Parallel broadcast build | infra | `server.broadcast.parallelBuild` | null; resolver on for rig scale | `src/Allegiance.Server/ServerConfig.cs:950` | `docs/reports/P887_REPORT.md`; `docs/reports/P603_PARALLEL_BROADCAST_BUILD.md` |
| Parallel build degree cap | infra | `server.broadcast.maxDegreeOfParallelism` | null | `src/Allegiance.Server/ServerConfig.cs:960` | `docs/reports/P603_PARALLEL_BROADCAST_BUILD.md` |
| Ship update model | infra | `server.broadcast.shipUpdateModel` | null; native | `src/Allegiance.Server/ServerConfig.cs:977` | `docs/reports/P887_REPORT.md`; `docs/reports/P604_NATIVE_SHIP_UPDATE_BUDGET.md` |
| TCP gather writes | infra | `server.transport.tcpBatchWrites` | false | `src/Allegiance.Server/ServerConfig.cs:993` | `docs/reports/P898_REPORT.md` |
| Transport protocol | infra | `server.transport.protocol` | null; TCP | `src/Allegiance.Server/ServerConfig.cs:996` | `docs/reports/P895_REPORT.md` |
| Ship arrival mark | wire | none: `otTarget = -1` in SINGLE_SHIP_UPDATE | always sent | `src/Allegiance.Server/Server.Arrivals.cs`; `src/Allegiance.Core/Wire/SingleShipUpdate.cs` | `GHOST_SHIP_GH1.md` |
| Server time of a tick | client clock | none; poses carry a tick number, native's carry the time | always on | `src/Allegiance.ClientCore/Flight/ServerTickClock.cs` | `SERVER_CLOCK_SC1.md` |
| Server clock follows a server that fell behind | client clock | none; native's server clock is the wall clock and cannot | always on | `src/Allegiance.ClientCore/Flight/OwnShipServerClock.cs` | `SERVER_CLOCK_SC1.md` |
| Positions show ships without arrivals | infra | none: until the first arrival of a connection | on for older servers and recordings | `src/Allegiance.ClientCore/State/ClientWorld.SectorShips.cs` | `GHOST_SHIP_GH1.md` |
| Transport UDP port | infra | `server.transport.udpPort` | null | `src/Allegiance.Server/ServerConfig.cs:998` | `docs/reports/P895B_REPORT.md` |
| Transport send mode | infra | `server.transport.mode` | null; pool | `src/Allegiance.Server/ServerConfig.cs:1007` | `docs/reports/P887_REPORT.md`; `docs/reports/P605_SEND_WORKER_POOL_TRANSPORT.md` |
| Transport pool workers | infra | `server.transport.poolWorkers` | null; core count | `src/Allegiance.Server/ServerConfig.cs:1015` | `docs/reports/P605_SEND_WORKER_POOL_TRANSPORT.md` |
| Human liveness grace | infra | `server.transport.humanGraceSeconds` | null; 60 | `src/Allegiance.Server/ServerConfig.cs:1024` | `docs/reports/P619c_NONBLOCKING_LOGS.md` |
| Connection cap | infra | `server.transport.maxConnections` | null; 1024 | `src/Allegiance.Server/ServerConfig.cs:1029` | `docs/reports/P654_CONNECTION_TRAFFIC_LIMITS.md` |
| Per-address connection cap | infra | `server.transport.maxConnectionsPerIp` | null; 64 | `src/Allegiance.Server/ServerConfig.cs:1036` | `docs/reports/P654_CONNECTION_TRAFFIC_LIMITS.md` |
| Pending handshake cap | infra | `server.transport.maxPendingHandshake` | null; 256 | `src/Allegiance.Server/ServerConfig.cs:1041` | `docs/reports/P654_CONNECTION_TRAFFIC_LIMITS.md` |
| Inbound frame byte cap | infra | `server.transport.maxFrameBytes` | null; 65536 | `src/Allegiance.Server/ServerConfig.cs:1048` | `docs/reports/P654_CONNECTION_TRAFFIC_LIMITS.md` |
| Reliable one-shot park lane | infra | `server.transport.reliableOneShot` | null; false | `src/Allegiance.Server/ServerConfig.cs:1062` | `docs/reports/P813D_RELIABLE_TIER_AUDIT.md` |
| Data-frame read timeout | infra | `server.transport.dataFrameReadTimeoutSeconds` | null; 30 | `src/Allegiance.Server/ServerConfig.cs:1071` | `docs/reports/P654_CONNECTION_TRAFFIC_LIMITS.md` |
| Data-link idle timeout | infra | `server.transport.dataLinkIdleTimeoutSeconds` | null; 30 | `src/Allegiance.Server/ServerConfig.cs:1080` | `docs/reports/P671_KEEPALIVE.md` |
| Pre-logon timeout | infra | `server.transport.preLogonTimeoutSeconds` | null; 60 | `src/Allegiance.Server/ServerConfig.cs:1092` | `docs/reports/R1_TRANSPORT_LIMITS_P1023.md` |
| Chat budget profile | infra | `server.transport.chatBudgetProfile` | null; dedicated | `src/Allegiance.Server/ServerConfig.cs:1105` | `docs/reports/P654_CONNECTION_TRAFFIC_LIMITS.md` |
| Chat budget maximum | infra | `server.transport.chatBudgetMax` | null; 1000 | `src/Allegiance.Server/ServerConfig.cs:1112` | `docs/reports/P654_CONNECTION_TRAFFIC_LIMITS.md` |
| Chat budget cost | infra | `server.transport.chatBudgetCost` | null; 20 | `src/Allegiance.Server/ServerConfig.cs:1118` | `docs/reports/P654_CONNECTION_TRAFFIC_LIMITS.md` |
| Chat budget refill | infra | `server.transport.chatBudgetRefill` | null; 5 | `src/Allegiance.Server/ServerConfig.cs:1125` | `docs/reports/P654_CONNECTION_TRAFFIC_LIMITS.md` |
| Receive pipeline decoupling | infra | `server.receive.decouple` | false | `src/Allegiance.Server/ServerConfig.cs:1133` | `docs/reports/P673_RECEIVE_DECOUPLE.md` |
| Receive measurement | tooling | `server.receive.measure` | false | `src/Allegiance.Server/ServerConfig.cs:1135` | `docs/reports/P673_RECEIVE_DECOUPLE.md` |
| Tick-input journal | tooling | `server.journal.enabled` | false | `src/Allegiance.Server/ServerConfig.cs:1152` | `docs/reports/RS_H02_INPUT_JOURNAL.md` |
| Tick-input journal path | tooling | `server.journal.path` | null | `src/Allegiance.Server/ServerConfig.cs:1154` | `docs/reports/RS_H02_INPUT_JOURNAL.md` |
| WebSocket listener | infra | `server.webSocket.enabled` | false | `src/Allegiance.Server/Transport/WebSocketConfig.cs:14` | `docs/reports/BROWSER_WS_TRANSPORT_P1048.md` |
| WebSocket subprotocol | infra | `server.webSocket.subprotocol` | `allegiance-fed-v1` | `src/Allegiance.Server/Transport/WebSocketConfig.cs:12` | `docs/reports/BROWSER_WS_TRANSPORT_P1048.md` |
| WebSocket public URL | infra | `server.webSocket.publicUrl` | null | `src/Allegiance.Server/Transport/WebSocketConfig.cs:16` | `docs/reports/BROWSER_WS_TRANSPORT_P1048.md` |
| WebSocket port | infra | `server.webSocket.port` | 6080 | `src/Allegiance.Server/Transport/WebSocketConfig.cs:19` | `docs/reports/BROWSER_WS_TRANSPORT_P1048.md` |
| WebSocket bind address | infra | `server.webSocket.bindAddress` | loopback | `src/Allegiance.Server/Transport/WebSocketConfig.cs:20` | `docs/reports/BROWSER_WS_TRANSPORT_P1048.md` |
| WebSocket path | infra | `server.webSocket.path` | `/game` | `src/Allegiance.Server/Transport/WebSocketConfig.cs:21` | `docs/reports/BROWSER_WS_TRANSPORT_P1048.md` |
| WebSocket origins | infra | `server.webSocket.allowedOrigins` | empty | `src/Allegiance.Server/Transport/WebSocketConfig.cs:22` | `docs/reports/BROWSER_WS_TRANSPORT_P1048.md` |
| WebSocket known proxies | infra | `server.webSocket.knownProxies` | empty | `src/Allegiance.Server/Transport/WebSocketConfig.cs:24` | `docs/reports/BROWSER_WS_TRANSPORT_P1048.md` |
| WebSocket loopback development | infra | `server.webSocket.allowLoopbackDevelopment` | false | `src/Allegiance.Server/Transport/WebSocketConfig.cs:25` | `docs/reports/BROWSER_WS_TRANSPORT_P1048.md` |
| WebSocket connection caps | infra | `maxConnections`, `maxConnectionsPerIp`, `maxPendingHandshakes` | 1024 / 64 / 256 | `src/Allegiance.Server/Transport/WebSocketConfig.cs:26` | `docs/reports/WS_SECURITY_FIXES_P1052.md` |
| WebSocket handshake limits | infra | `handshakeAttemptsPerWindow`, `handshakeAttemptsPerIpPerWindow`, `maxTrackedSources`, `handshakeWindowSeconds` | 2048 / 128 / 4096 / 60 | `src/Allegiance.Server/Transport/WebSocketConfig.cs:29` | `docs/reports/WS_SECURITY_FIXES_P1052.md` |
| WebSocket deadlines | infra | `handshakeTimeoutSeconds`, `authenticationTimeoutSeconds`, `fragmentProgressTimeoutSeconds`, `messageTimeoutSeconds`, `idleTimeoutSeconds` | 10 / 60 / 5 / 30 / 30 | `src/Allegiance.Server/Transport/WebSocketConfig.cs:33` | `docs/reports/WS_SECURITY_FIXES_P1052.md` |
| WebSocket frame/queue caps | infra | `preLogonMaxMessageBytes`, `maxFragments`, `maxQueuedBytes`, `maxQueuedEntries` | 16384 / 256 / 32 MiB / 8192 | `src/Allegiance.Server/Transport/WebSocketConfig.cs:38` | `docs/reports/RS_H31_WS_FRAMES_BACKPRESSURE.md` |
| WebSocket guaranteed/send deadlines | infra | `maxGuaranteedAgeSeconds`, `sendTimeoutSeconds` | 60 / 30 | `src/Allegiance.Server/Transport/WebSocketConfig.cs:43` | `docs/reports/WS_SECURITY_FIXES_P1052.md` |
| Lobby discovery responder | infra | `server.discovery.enabled` | true | `src/Allegiance.Server/ServerConfig.cs:1552` | `docs/reports/P731_INTRO_SCREEN.md` |
| Lobby discovery port | infra | `server.discovery.port` | null; game port plus one | `src/Allegiance.Server/ServerConfig.cs:1557` | `docs/reports/P731_INTRO_SCREEN.md` |
| Discovery rate limit | infra | `server.discovery.rateLimitPerSecond` | 20 | `src/Allegiance.Server/ServerConfig.cs:1562` | `docs/reports/P731_INTRO_SCREEN.md` |
| Discovery multicast group | infra | `server.discovery.multicastGroup` | source default omitted | `src/Allegiance.Server/ServerConfig.cs:1567` | `docs/reports/P731_INTRO_SCREEN.md` |
| Reconnect grace | infra | `server.reconnect.enabled` | false | `src/Allegiance.Server/ServerConfig.cs:1499` | `docs/reports/P813C_RECONNECT_GRACE.md` |
| Reconnect grace length | infra | `server.reconnect.graceSeconds` | 5 | `src/Allegiance.Server/ServerConfig.cs:1504` | `docs/reports/P813C_RECONNECT_GRACE.md` |
| Lost connection message, tries and endings (Classic, Modern, Jet, browser page) | presentation | the server's offer (next row); `ALLEGIANCE_RECONNECT_GRACE_SECONDS` overrides it for tests, desktop only | off: a server with the default setting offers nothing | `src/Allegiance.ClientCore.Game/Game1.Reconnect.cs:32` | `RECONNECT_MA018.md`, `RECONNECT_OFFER_MA018B.md` |
| Offer in the logon answer: how long a lost ship is held (`LOGONACK` block `MA18`); online joins send the resume token | infra | `server.reconnect.enabled`, `server.reconnect.graceSeconds` | no offer, same bytes; the token is always sent | `src/Allegiance.Core/Wire/LogonAck.cs:46` | `RECONNECT_OFFER_MA018B.md` |
| A kick never holds the seat | infra | `server.reconnect.enabled` | off with the grace | `src/Allegiance.Server/Server.Lifecycle.cs:2580` | `RECONNECT_MA018.md` |
| Server self-update | infra | `server.updates.enabled` | false | `src/Allegiance.Server/ServerConfig.cs:1520` | `docs/reports/P810_AUTO_UPDATE.md` |
| Update feed URL | infra | `server.updates.feedUrl` | empty | `src/Allegiance.Server/ServerConfig.cs:1523` | `docs/reports/P810_AUTO_UPDATE.md` |
| Update public key | infra | `server.updates.publicKeyPem` | empty | `src/Allegiance.Server/ServerConfig.cs:1528` | `docs/reports/P810_AUTO_UPDATE.md` |
| Credential-guess limiter | infra | `server.credentialGuessLimits.enabled` | true | `src/Allegiance.Server/CredentialGuessGuard.cs:21` | `docs/reports/R1_DISPATCH_LIMITS_P1022.md` |
| Credential failures per connection | infra | `server.credentialGuessLimits.maxFailuresPerConnection` | 3 | `src/Allegiance.Server/CredentialGuessGuard.cs:27` | `docs/reports/R1_DISPATCH_LIMITS_P1022.md` |
| Credential failures per window | infra | `server.credentialGuessLimits.failuresPerWindow` | 5 | `src/Allegiance.Server/CredentialGuessGuard.cs:31` | `docs/reports/R1_DISPATCH_LIMITS_P1022.md` |
| Credential window | infra | `server.credentialGuessLimits.windowSeconds` | 60 | `src/Allegiance.Server/CredentialGuessGuard.cs:34` | `docs/reports/R1_DISPATCH_LIMITS_P1022.md` |
| Credential base lockout | infra | `server.credentialGuessLimits.baseLockoutSeconds` | 15 | `src/Allegiance.Server/CredentialGuessGuard.cs:38` | `docs/reports/R1_DISPATCH_LIMITS_P1022.md` |
| Credential maximum lockout | infra | `server.credentialGuessLimits.maxLockoutSeconds` | 300 | `src/Allegiance.Server/CredentialGuessGuard.cs:42` | `docs/reports/R1_DISPATCH_LIMITS_P1022.md` |
| Credential tracked-address cap | infra | `server.credentialGuessLimits.maxTrackedAddresses` | 4096 | `src/Allegiance.Server/CredentialGuessGuard.cs:47` | `docs/reports/R1_DISPATCH_LIMITS_P1022.md` |
| Server identity config | infra | `server.identity` | null | `src/Allegiance.Server/ServerConfig.cs:1167` | `docs/reports/P808A_ACCOUNTS_IDENTITY.md` |
| Identity issuer | infra | `server.identity.issuer` | empty | `src/Allegiance.Server/Server.Identity.cs:13` | `docs/reports/P808A_ACCOUNTS_IDENTITY.md` |
| Identity public key file | infra | `server.identity.publicKeyFile` | empty | `src/Allegiance.Server/Server.Identity.cs:14` | `docs/reports/P808A_ACCOUNTS_IDENTITY.md` |
| Identity audience | infra | `server.identity.audience` | empty | `src/Allegiance.Server/Server.Identity.cs:15` | `docs/reports/P808A_ACCOUNTS_IDENTITY.md` |
| Identity allow anonymous | infra | `server.identity.allowAnonymous` | true | `src/Allegiance.Server/Server.Identity.cs:16` | `docs/reports/P808A_ACCOUNTS_IDENTITY.md` |
| Server play log | tooling | `server.playLog.enabled` | false | `src/Allegiance.Server/PlayLog.cs:9` | `docs/reports/PERPETUAL_BATTLE_P1071.md` |
| Play log path | tooling | `server.playLog.path` | `data/plays.jsonl` | `src/Allegiance.Server/PlayLog.cs:10` | `docs/reports/PERPETUAL_BATTLE_P1071.md` |
| Play log bot names | tooling | `server.playLog.botNames` | default bot-name rules | `src/Allegiance.Server/PlayLog.cs:11` | `docs/reports/PERPETUAL_BATTLE_P1071.md` |
| Play log queue capacity | tooling | `server.playLog.queueCapacity` | 1024 | `src/Allegiance.Server/PlayLog.cs:12` | `docs/reports/PERPETUAL_BATTLE_P1071.md` |
| Play log file cap | tooling | `server.playLog.maxFileBytes` | 64 MiB | `src/Allegiance.Server/PlayLog.cs:13` | `docs/reports/PERPETUAL_BATTLE_P1071.md` |
| Require client file list | infra | `server.requireFileList` | false | `src/Allegiance.Server/ServerConfig.cs:1178` | `docs/reports/P871_REPORT.md` |
| Expected file-list CRC | infra | `server.expectedFileListCrc` | null | `src/Allegiance.Server/ServerConfig.cs:1182` | `docs/reports/P871_REPORT.md` |
| Refuse duplicate logons | infra | `server.alwaysRefuseDuplicateLogons` | false | `src/Allegiance.Server/ServerConfig.cs:1187` | `docs/reports/P894_REPORT.md` |
| Minimum client version | infra | `server.minimumClientVersion` | null | `src/Allegiance.Server/ServerConfig.cs:1200` | `docs/reports/P894_REPORT.md` |
| Moderator bearer secrets | infra | `server.moderatorAccounts` | empty | `src/Allegiance.Server/ServerConfig.cs:1246` | not found |
| Host sizing profile | infra | `server.hostProfile` | null; dedicated | `src/Allegiance.Server/ServerConfig.cs:1262` | `docs/reports/P889_REPORT.md` |
| Expected player count | infra | `server.expectedPlayers` | null | `src/Allegiance.Server/ServerConfig.cs:1272` | `docs/reports/P889_REPORT.md` |
| Server capture stream | tooling | `server.capturePath`, `--capture` | null | `src/Allegiance.Server/ServerConfig.cs:1349` | not found |
| Console verbosity | tooling | `server.consoleVerbose`, `--verbose` | false | `src/Allegiance.Server/ServerConfig.cs:1360` | `docs/reports/P318_CONSOLE_VERBOSITY.md` |
| Hit-location log | tooling | `server.hitLocationLog` (a file path) | off | `src/Allegiance.Server/ServerConfig.cs:1172` | `HIT_LOCATION_LOG_MA043.md` |
| Battle log | tooling | `server.battleLog` (`enabled`, `folder`, `maxFileMegabytes`), `ALLEGIANCE_BATTLE_LOG` | off; `battle-logs`, 2048 | `src/Allegiance.Server/ServerConfig.cs:1216` | `BATTLE_LOG_SB1.md` |
| Movement report | tooling | `server.movementReport` | false | `src/Allegiance.Server/ServerConfig.cs:1186` | `MOVEMENT_REPORT_MA041.md` |
| Server lobby heartbeat | infra | `server.lobby` | null | `src/Allegiance.Server/ServerConfig.cs:1365` | `docs/reports/P731_INTRO_SCREEN.md` |
| Lobby enrollment file | infra | `server.lobby.enrollmentFile` | empty | `src/Allegiance.Server/ServerConfig.cs:426` | `docs/reports/P871_REPORT.md` |
| Lobby directory URL | infra | `server.lobby.url` | empty | `src/Allegiance.Server/ServerConfig.cs:429` | `docs/reports/P731_INTRO_SCREEN.md` |
| Lobby display name | infra | `server.lobby.displayName` | empty | `src/Allegiance.Server/ServerConfig.cs:432` | `docs/reports/P731_INTRO_SCREEN.md` |
| Lobby public address | infra | `server.lobby.publicAddress` | empty | `src/Allegiance.Server/ServerConfig.cs:435` | `docs/reports/P731_INTRO_SCREEN.md` |
| Lobby heartbeat interval | infra | `server.lobby.heartbeatIntervalSeconds` | 25 | `src/Allegiance.Server/ServerConfig.cs:439` | `docs/reports/P731_INTRO_SCREEN.md` |
| Publish player names | infra | `server.lobby.publishPlayerNames` | false | `src/Allegiance.Server/ServerConfig.cs:448` | `docs/reports/P761_PARITY_WAVE_UI10.md` |
| Lobby advertised minimum version | infra | `server.lobby.minimumClientVersion` | null | `src/Allegiance.Server/ServerConfig.cs:456` | `docs/reports/P810_AUTO_UPDATE.md` |
| Lobby advertised location | infra | `server.lobby.location` | empty | `src/Allegiance.Server/ServerConfig.cs:463` | `docs/reports/P894_REPORT.md` |
| Warp re-entry guard | ruleset | `server.warpReEntryGuard` | null; off | `src/Allegiance.Server/ServerConfig.cs:1378` | `docs/reports/P594_PLAYER_AUTOPILOT_POD_PICKUP.md` |
| Side-select auto-seat | ruleset | `server.sideSelectAutoSeatSeconds` | null; off | `src/Allegiance.Server/ServerConfig.cs:1396` | `docs/reports/P763_SIDE_AUTOSEAT_FLAG.md` |
| Player-hosted lobby games | infra | `lobby.playerHostedGames` | false | `src/Allegiance.Lobby/LobbySettings.cs:11` | `docs/reports/NAT_TRAVERSAL_P936.md` |
| Lobby STUN bind address | infra | `lobby.stunBindAddress` | wildcard; source default omitted | `src/Allegiance.Lobby/LobbySettings.cs:12` | `docs/reports/NAT_TRAVERSAL_P936.md` |
| Lobby STUN ports | infra | `lobby.stunPrimaryPort`, `stunSecondaryPort` | 3478 / 3479 | `src/Allegiance.Lobby/LobbySettings.cs:13` | `docs/reports/NAT_TRAVERSAL_P936.md` |
| Lobby listing caps | infra | `lobby.maxEntries`, `maxEntriesPerAddress` | 384 / 4 | `src/Allegiance.Lobby/LobbySettings.cs:16` | `docs/reports/R1_LOBBY_LIMITS_P1024.md` |
| Lobby trusted proxies | infra | `lobby.knownProxies` | empty | `src/Allegiance.Lobby/LobbySettings.cs:19` | `docs/reports/R1_LOBBY_LIMITS_P1024.md` |
| Lobby sweep cadence | infra | `lobby.sweepIntervalSeconds`, `maxAgeSeconds` | 30 / 90 | `src/Allegiance.Lobby/LobbySettings.cs:22` | `docs/reports/P731_INTRO_SCREEN.md` |
| Lobby update advertisement | infra | `lobby.currentClientVersion`, `minimumClientVersion`, `updateFeedUrl` | null | `src/Allegiance.Lobby/LobbySettings.cs:33` | `docs/reports/P810_AUTO_UPDATE.md` |
| Lobby core/map catalogs | infra | `lobby.gameCores`, `gameMaps` | empty | `src/Allegiance.Lobby/LobbySettings.cs:48` | `docs/reports/P871_REPORT.md` |
| Lobby Zone web link | infra | `lobby.zoneWebUrl` | empty | `src/Allegiance.Lobby/LobbySettings.cs:58` | `docs/reports/P820B_SQUAD_GAMES_EVENTS.md` |
| Lobby event message | infra | `lobby.eventMessage.url` (secret), `allowPrivateAddresses` | empty (off) / false | `src/Allegiance.Lobby/Events/EventMessageSettings.cs:8` | `EVENT_MESSAGE_MA054.md` |
| Lobby protocol version | infra | `lobby.lobbyProtocolVersion` | current protocol version | `src/Allegiance.Lobby/LobbySettings.cs:66` | `docs/reports/P894_REPORT.md` |
| Lobby server allow/block list | infra | `lobby.allowedServers`, `serverFilterMode` | empty / allow | `src/Allegiance.Lobby/LobbySettings.cs:75` | `docs/reports/P894_REPORT.md` |
| Lobby percent-load formula | infra | `lobby.gameFactor`, `maxLoad` | 5 / 300 | `src/Allegiance.Lobby/LobbySettings.cs:87` | `docs/reports/P894_REPORT.md` |
| Native GotoPlan steering | ruleset | `server.sim.nativeGotoPlan` | true | `src/Allegiance.Server/SimConfig.cs:10` | `docs/reports/P817_NATIVE_GOTOPLAN.md` |
| Native broadcast order experiment | ruleset | `server.sim.nativeBroadcastOrder` | false | `src/Allegiance.Server/SimConfig.cs:21` | `docs/reports/P788C_NATIVE_TICK_ORDER_2.md` |
| Native ship phases experiment | ruleset | `server.sim.nativeShipPhases` | false | `src/Allegiance.Server/SimConfig.cs:24` | `docs/reports/P906_REPORT.md` |
| Native collision queue experiment | ruleset | `server.sim.nativeCollisionQueue` | false | `src/Allegiance.Server/SimConfig.cs:27` | `docs/reports/P906_REPORT.md` |
| Humans vs AI mode | ruleset | `games[].humansVsAi` (`humanSide`, `aiSide`); needs `botAuthenticationSecret`, which the bot driver sends from `ALLEGIANCE_BOT_SECRET` | absent (off) | `src/Allegiance.Server/HumansVsAiConfig.cs:6` | `HUMANS_VS_AI_P1156.md` |
| Humans vs AI: AI side sized by the humans | tooling | bot driver `--humans-vs-ai H:A`, `--min-ai` (by level, 5), `--ai-ratio` (by level, 1.5), `--min-human-side` (3); message `BOT_LOGINS(224)` to logged-in bots of a `humansVsAi` game | off | `tools/allegiance-mcp/HumansVsAiMode.cs:8` | `HUMANS_VS_AI_BOTS_P1156B1.md` |
| Humans vs AI: levels | tooling | bot driver `--difficulty easy\|normal\|hard`; label in the game list: `games[].humansVsAi.difficulty` | `normal`; no label | `tools/allegiance-mcp/BotDifficulty.cs:9` | `HUMANS_VS_AI_LEVELS_P1156B2.md` |
| Humans vs AI: bot commander beside the humans | tooling | bot driver `--ai-commander auto\|on\|off` | `auto` | `tools/allegiance-mcp/HumanSideCommand.cs:4` | `HUMANS_VS_AI_LEVELS_P1156B2.md` |
| Humans vs AI: small side strikes in repeated runs | tooling | follows bot driver `--humans-vs-ai H:A` | off | `tools/allegiance-mcp/BotManager.EarlyStrike.cs:75` | `HUMANS_VS_AI_LEVELS_P1156B2.md` |
| Zombie mode: infection meter | ruleset | `games[].zombieMode.enabled` (`infectingPartIds`, `curingPartIds`, `fullAtHullShare`, `holdAtLevel`, `fadeDelaySeconds`, `fadeSeconds`, `immuneClasses`) | off | `src/Allegiance.Server/ZombieModeConfig.cs:8` | `INFECTION_METER_P1166.md` |
| Zombie mode: conversion | ruleset | `games[].zombieMode.enabled` | off | `src/Allegiance.Server/Server.Conversion.cs:12` | `CONVERSION_P1168.md` |
| Zombie mode: leaving is no cure, next match human again | ruleset | `games[].zombieMode.enabled` | off | `src/Allegiance.Server/Server.InfectionReturn.cs:10` | `ZOMBIE_RECONNECT_P1168B.md` |
| Zombie mode: sides stay fair after a conversion | tooling | bot driver `--humans-vs-ai H:A` in a game with `games[].zombieMode.enabled` | off | `tools/allegiance-mcp/BackfillDriver.cs:162` | `FAIR_SIDES_P1172.md` |
| Zombie mode: bots dock when half infected, hive bots finish an infection | tooling | bot driver `ALLEGIANCE_BOT_INFECTION` (`0` turns it off), `ALLEGIANCE_BOT_INFECTING_PARTS`; only in a game with `games[].zombieMode.enabled` | on in zombie games | `tools/allegiance-mcp/InfectionPolicy.cs:11` | `INFECTION_BOTS_P1171B.md` |
| Zombie mode: infection gauge and warnings | presentation | Follows `games[].zombieMode.enabled`; message `INFECTION_UPDATE(223)` | off | `src/Allegiance.Server/Server.InfectionGauge.cs:11` | `INFECTION_GAUGE_P1170.md` |
| Zombie mode: the cure Lance brings converted pilots home | ruleset | `games[].zombieMode.curingPartIds`; the human side gets tech bit 398 from the server until P1190 | off (`[1011]` in zombie games) | `src/Allegiance.Server/Server.Cure.cs:9` | `CURE_LANCE_P1189.md` |
| Rules and content handshake | infra | Follows `games[].zombieMode.enabled`, `games[].ruleset` and an expansion core; tagged block `MA42` on `LOGONREQ`/`LOGONACK`, `rulesets`/`content` in the game lists | nothing sent | `src/Allegiance.Server/Server.GameTerms.cs:12` | `RULESET_HANDSHAKE_MA042.md` |
| Named ruleset | ruleset | `games[].ruleset` (`modern-0`, which changes nothing; `modern-1`, part damage) | unset | `src/Allegiance.Server/ServerConfig.cs:240` | `RULESET_HANDSHAKE_MA042.md` |
| Part damage: engines and guns fail by where a shot lands | ruleset | `games[].ruleset` = `modern-1`, for a local skirmish `ALLEGIANCE_SKIRMISH_RULESET=modern-1`; refused with `lobby`; message `PART_DAMAGE_UPDATE(225)` | off | `src/Allegiance.Core/Sim/PartDamage.cs:7` | `PART_DAMAGE_MA045A.md` |
| Crowding penalty override | ruleset | `server.sim.crowdingPenalty` | native | `src/Allegiance.Server/SimConfig.cs:30` | `docs/reports/P629_NATIVE_SECTOR_PENALTIES.md` |
| Headless capture mode | tooling | `--window`, `--borderless`, `--capture` | off | `src/Allegiance.ClientCore.Game/Game1.Session.cs:89` | not found |
| Benchmark launch mode | tooling | `--benchmark` | none | `src/Allegiance.ClientCore.Game/Game1.Session.cs:43` | `docs/reports/P729_BENCHMARK.md` |
| Machine sizing calibration | tooling | `--calibrate` | none | `src/Allegiance.ClientCore.Game/Game1.Session.cs:47` | `docs/reports/P889_REPORT.md` |
| Showcase performance panel | presentation | game-over `O` panel | Showcase shown; else hidden | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:49` | `docs/reports/P789_SHOWCASE_BENCHMARK_MERGE.md` |
| Crystal Parasite core (civ 150, Crystal Fighter 1500, Crystal Lance 1010, Cure Lance 1011) | content | `staticCore=PCrys001.igc` / `--staticcore`; built locally with `tools/build-crystal-core.sh` | off: `PCore001.igc` | `src/Allegiance.Server/ServerConfig.cs:1313`; `expansions/crystal/expansion.json:1` | `CRYSTAL_CORE_P1157.md`; approval pending |
| Crystal pack folder | content | `packs/crystal` beside `player.json`; `ALLEGIANCE_CRYSTAL_PACK_PATH` names another folder | not installed: no folder is read beyond this check, stock games unchanged | `src/Allegiance.Core/Content/ExpansionPack.cs:20`; `src/Allegiance.Core/ExternalPaths.cs:52` | `CRYSTAL_PACK_P1191.md`; decision 3 of 2026-12-23 |
| Shock ring axes from the drawn pose | presentation | none (native ring behaviour; only the source of the axes is ours) | on | `src/Allegiance.ClientCore.Game/Rendering/EjectBlastCues.cs:88` | `SHOCK_RING_BB2.md` |
| Shock ring around Volumetric fireballs | presentation | none (native ring on a port-made fireball; Volumetric effects only) | on | `src/Allegiance.ClientCore.Game/Rendering/ShockRingRenderer.cs:19` | `VOLUMETRIC_RING_BB3.md`; approved 2026-12-23 |
| Rebuild collision on hull import | tooling | `mdl-to-glb import --rebuild-collision` | off: the exported collision record is kept | `tools/mdl-to-glb/Program.cs:65` | `CRYSTAL_PLAYTEST_HULL_P1181A.md` |
| Remodel drawn at its classic model's scale | presentation | none (native has one model per ship) | on | `src/Allegiance.ClientCore.Game/Game1.TargetPreview.cs:413` | `SHIP_SIZE_SZ1.md` |
| Core checker and core compare | tooling | `corecheck check` / `corecheck compare` | none (run by hand; the game does not use it) | `tools/corecheck/CoreChecker.cs:20` | `CORE_CHECKER_MA049.md` |
| Remote timeline comparison | tooling | `ma038-delay-comparison compare` / `cadence` / `clips` | none (run by hand; the game does not use it) | `tools/ma038-delay-comparison/Program.cs:3` | `DELAY_COMPARISON_MA038.md` |
| Edited tables win over `.coremeta` | tooling | none (native has no `.coremeta`; the tables themselves are read as native reads them) | on | `src/Allegiance.Core/StaticCoreText/StaticCoreRoundtrip.cs:188` | `LAUNCHER_ROWS_LF1.md`; approved 2026-12-23 |
| Player HUD skins from a folder | presentation | `skins/*.json` beside `player.json`; chosen in the HUD style row | off: no folder, nothing changes | `src/Allegiance.ClientCore.Game/Rendering/Skins/HudSkinFolder.cs:10` | `USER_HUD_SKINS_MA048.md` |
| Miner `utl19` drawn at the size of its hit shape | presentation | none (native draws it at 57 % of its hit shape, because one level of detail is 1.75 times too large) | on | `src/Allegiance.ClientCore.Game/Rendering/NativeShipResolver.cs:131` | `ROCK_SIZE_RZ1.md`; approved 2026-12-23 |
| Bot conquest baseline | tooling | `tools/conquest-baseline.py run`; matches in `tools/conquest-baseline-set.json` | none (run by hand; the game does not use it) | `tools/p1007-skirmish-proof/MatchRun.cs:20` | `CONQUEST_BASELINE_MA033.md` |
| Name of the chosen wing on the command bar | presentation | none (native draws no name: `effect/combopane.cpp:88-90`) | on | `src/Allegiance.ClientCore.Game/Rendering/Hud10Layouts.cs:218` | `COMMAND_BAR_CB1.md` |
| WEAPONS, MISSILE and CARGO lines hidden while the command bar is out | presentation | none (the lines themselves are the port's; native shows its cockpit HUD only in the cockpit and chase views: `dialog.mdl:5387-5416`) | on | `src/Allegiance.ClientCore.Game/Rendering/HudModel.cs:309` | `COMMAND_BAR_CB2.md` |
| Wing menu on the command bar: choosing only moves the wing, gamepad Back also closes it | input | none (native also starts a chat to the wing and selects your own ship: `WinTrek/console.cpp:1134-1200`) | on | `src/Allegiance.ClientCore.Game/Game1.CommandBarMenu.cs:85` | `COMMAND_BAR_CB2.md` |
| Order name and wing menu in the Jet skin's own colours | presentation | Jet skin (`hud.jetSkin`); native has no Jet skin | on with Jet | `src/Allegiance.ClientCore.Game/Rendering/Jet/JetHudRenderer.Console.cs:931` | `COMMAND_BAR_CB2.md` |
| Map viewer | tooling | `mapview <map.igc>` (`--out`, `--json`, `--core`, `--teams`) | none (run by hand; the game does not use it) | `tools/mapview/Program.cs:18` | `MAP_VIEWER_MA052.md` |
| Early bot strikes | infra | `SkirmishOptions.EarlyBotStrikes`; `early_strikes` in `spawn_scenario`; `--early-strikes` for the skirmish driver | off: bots decide as before | `tools/allegiance-mcp/BotManager.EarlyStrike.cs:36` | `EARLIER_STRIKES_MA034.md` |
| Bot base truce | infra | `base_truce_minutes` in `spawn_scenario` (showcase preset) | 0: bombers head for the enemy base at once | `tools/allegiance-mcp/BotManager.BaseTruce.cs:19` | `EARLIER_STRIKES_MA034.md` |
| Deathmatch without an economy: fighters only, nobody scouts or mines | infra | only when the kill goal is the only goal and the map was made with 0 helium-3 rocks (`mapGen.*MineableAsteroids`) | on | `tools/allegiance-mcp/BotManager.Deathmatch.cs:87` | `docs/reports/P1133_REPORT.md`; `LONG_MATCH_LM1.md` |
| Battle log proof | tooling | `tools/sb1-battle-log-proof` (`cost`, `long`, `match`, `check`) | none (run by hand) | `tools/sb1-battle-log-proof/Program.cs:1` | `BATTLE_LOG_SB1.md` |
| Bot match runner | tooling | `tools/lm1-bot-match` (`--minutes`, `--bots`, `--kills`, `--seed`, `--out`) | none (run by hand) | `tools/lm1-bot-match/Program.cs:18` | `LONG_MATCH_LM1.md` |
| A pose from before the last bounce is left out | server | none; native takes it when it is within 20 m (`Allegiance/src/Igc/shipIGC.cpp:3177-3185`) and may bounce the ship twice | always on, for a pose at most 0.15 s younger than the contact that still flies at the wall | `src/Allegiance.Core/Sim/Ship.cs:854` | approved 2026-12-24; `CLIENT_BOUNCE_OS2.md` |
| Own-ship bounce only where the client is sure | client | none; native's client tests everything it knows | always on: no bounce off a rock being built on, a station it may board or be rescued by, or below 0.05 m/s closing speed | `src/Allegiance.ClientCore/Flight/OwnShipContacts.cs:21` | not yet approved; `CLIENT_BOUNCE_OS2.md` |
| One noise for a bounce that client and server both found | presentation | none; native's server sends no message for a player's own bounce to hear | always on, at most one noise in 0.1 s | `src/Allegiance.ClientCore/Flight/BounceFeedback.cs:11` | not yet approved; `CLIENT_BOUNCE_OS2.md` |
| Push off a rock or station drawn as a glide | presentation | none; native draws the ship where the rule puts it (`Allegiance/src/Igc/shipIGC.cpp:603-615`) | always on, 0.2 s, for a push of 1 m or more; the ship itself, shots, aim and the wire do not change | `src/Allegiance.ClientCore/Flight/BounceGlide.cs:11` | idea approved 2026-12-24, result not yet; `BOUNCE_PICTURE_OS4.md` |
| Bounce lab and window proof | tooling | `tools/os2-bounce-lab`, `tools/os2-window-proof` | none (run by hand) | `tools/os2-bounce-lab/Program.cs:1` | `CLIENT_BOUNCE_OS2.md` |
| A round launched inside a station passes out of it | server | none; native lets any round hit a station it is in (`Allegiance/src/Igc/missileigc.cpp:423-513`, `Allegiance/src/Igc/projectileIGC.cpp:161-230`) | always on, for a round launched inside the station's sphere and never outside it since; matters only where the station's shape is missing | `src/Allegiance.Core/Model/Sector.cs:2667` | P125; OS3 narrowed it at the owner's request, 2026-12-24; `MISSILE_THROUGH_STATION_OS3.md` |
| Missile lab and window proof | tooling | `tools/os3-missile-lab`, `tools/os3-window-proof` | none (run by hand) | `tools/os3-missile-lab/Program.cs:1` | `MISSILE_THROUGH_STATION_OS3.md` |
| Lights of a cloaked ship fade with its hull | presentation | none; native has no cloak fade, so its lights stay at full strength on a cloaked ship that is still seen (`Allegiance/src/effect/thinggeo.cpp:1501-1511`) | always on; the same opacity as the hull | `src/Allegiance.ClientCore.Game/Rendering/NativeStationLights.cs:35` | not yet approved; `MODEL_LIGHTS_NL1.md` |
| Three invented lights on a stand-in | presentation | none; native always has its model and shows only that model's own lights | always on, only while a ship is drawn as a stand-in without its native model | `src/Allegiance.ClientCore.Game/Rendering/NativeScene.cs:131` | P367, narrowed by NL1; `MODEL_LIGHTS_NL1.md` |
| Model light proof and shader tool | tooling | `tools/nl1-lights-proof`, `tools/nl1-lamp-shader` | none (run by hand) | `tools/nl1-lights-proof/Program.cs:1` | `MODEL_LIGHTS_NL1.md` |
| Faction art proof | tooling | `tools/fa1-faction-art-proof` | none (run by hand and by one test) | `tools/fa1-faction-art-proof/Program.cs:1` | `FACTION_ART_FA1.md` |
