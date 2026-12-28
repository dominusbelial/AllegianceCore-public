# Modern Allegiance: the plan

Status: approved for publication by Domingo on 2026-12-23. The pillars in section 3 describe the code at commit `0832cc90`
(2026-12-20). Work finished since then is listed here and marked **Done** in section 5.

**Finished since the plan was written (2026-12-23)**

- MA-004, MA-005, MA-006, MA-012, MA-013, MA-014, MA-015 and MA-016: 8 of the 54 tasks.
- Confirmed finished since, in the review of 2026-12-24 (`docs/reports/PLAN_STATUS_PL1.md`): MA-007, MA-008, MA-019, MA-020, MA-021,
  MA-022, MA-024, MA-027, MA-028, MA-030, MA-031, MA-033, MA-038, MA-039, MA-041, MA-042, MA-043, MA-047, MA-048,
  MA-049, MA-050, MA-051 and MA-052: 23 more. MA-007, MA-008, MA-027, MA-028, MA-030, MA-031, MA-038 and MA-051 are
  done but still need a person to look, play or try; MA-036 is partly done.
- After that review: MA-044 (`docs/reports/HULL_PARTS_MA044B.md`); MA-037, weekly challenge (`docs/reports/WEEKLY_CHALLENGE_MA037.md`), where a person still has to say whether the three are fun.
- Visual work beside the plan: explosion sparks, smoke and debris (flag, off by default), the native mining bolt, station
  damage smoke, shield flares on every hit, engine glow at every nozzle, and damage wear on remodelled hulls (flag, off by default).

## 0. How to read this plan

- **Citations.** Port code is `src/...:line`, the native C++ reference is `Allegiance/src/...:line`, and reports are `docs/...`. Lines were read in this checkout unless a claim is marked *(reported)*, which means it comes from an existing report and was not measured again.
- **"Not found"** means a search found nothing. It does not prove that nothing exists.
- **Nothing was built, run or played for this plan.** All performance and playtest figures are quoted from reports.
- **Native limits** are classified as **design** (chosen on purpose), **era** (limits of 2000 hardware, networks or services) or **bug**.
- **Layers.** *Presentation* changes what the player sees, hears or presses. *Ruleset* changes the game's outcome. *Infra* covers services, tools, tests and documents.
- **Effort** describes the size of a change, not calendar time:

| Size | Meaning |
|---|---|
| S | One area, a few files, one focused set of tests |
| M | One subsystem, with tests and captures in both HUD styles where relevant |
| L | Several subsystems, a wire or storage change, or a new tool |
| XL | Too big for one task. Split it before starting |

## 1. Executive summary

**What Modern Allegiance is.** The same game, made easy to enter, good to look at and simple to extend. Flight, combat, economy and tech stay native by default. Everything around them may modernise. Rule changes exist only as a named ruleset that a host turns on and players can see before they join.

**What already exists.** More than people often assume:

- The port reproduces 98.20 % of tracked native behaviour, weighted (`README.md:142`). It ran 394 connections with a median server tick of 16.2 ms *(reported, `docs/PERFORMANCE.md:71`)*.
- All shipped training missions (three tracked rows are still partial), a skirmish mode with three difficulty levels, full key rebinding, stick and throttle profiles, and a colour-blind palette for the Modern HUD.
- Accounts, careers, ranks, leaderboards, squads, events and lobby chat.
- An HDR scene with bloom, 3-D sound with Doppler, layered engine sounds, HD textures and an experimental PBR path.
- Desktop, browser, VR and Android/Quest clients. The browser already has one-click quick play.
- A replay recorder, a free camera and a director camera, used today for benchmarks, skirmish and administrators.

**What is missing.** Five gaps matter most:

1. **The first hour.** Desktop quick play (MA-007) and First Flight (MA-008) are built, but nothing connects the lessons to a live online match, and no plain-language explanation of parts, tech or HUD gauges exists yet. The five playtest reports (MA-009) and a reconnect default (MA-017) are also open.
2. **A visible choice of look.** This gap is closed for ships: looks swap live since MA-020 and compare in the hangar since MA-022. Light from the sector sky exists since MA-025, off by default. What remains is sound and shadows: only stand-in music (MA-026), and no shadows.
3. **Watching.** Recording and rewatching work from the menu since MA-039. A fair live seat is still missing: no spectator seat for ordinary players, no agreed delay or fog rule (MA-040), and no standing promise that old recordings keep opening.
4. **A ruleset mechanism.** The name and handshake exist since MA-042, and `modern-0` changes nothing. The content is missing: no two-part damage prototype or its judgement exists (MA-045, MA-046). Collision parts are named for three ships (MA-044), but only 12 of the 295 flyable hulls have both a clear engine part and a clear weapon part, so MA-045 cannot rest on collision parts alone.
5. **A way in for contributors.** There are still no issue templates, and `CONTRIBUTING.md` covers parity work only.

**Phases.** Each one ends on exit criteria, not on a date.

| Phase | Name | Outcome |
|---|---|---|
| 0 | Open the door | A newcomer can pick a task and finish it without asking for private context |
| 1 | The first hour | A new player goes from launch to a useful first match on desktop |
| 2 | Two looks, one match | Players choose and compare looks. Cockpit and VR get their first solid slices |
| 3 | Play and watch | Better bots, humans against AI, replays and fair spectating |
| 4 | The Modern ruleset | One two-part damage prototype, judged by bots, load tests and veterans |
| 5 | Made by the community | Packs, content tools and a public content library |

**Server.** The C# server is the only server. A Rust port was started but is stopped and frozen (2026-12-13); `docs/plans/RUST_SERVER_PLAN.md` is historical. Rules and wire changes target the C# server only. Presentation work still comes first, because it needs no balance work and is safe for Classic; ruleset work comes later because it needs bots, the 200v200 A/B and veterans, not because of a second server.

## 2. Rules every task follows

1. **Native rules by default.** A rule change ships only inside a named, opt-in ruleset. It is prototyped against bots, then judged by a two-match 200v200 A/B and by veterans.
2. **New presentation starts off**, behind a `visuals.*` flag in `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:62-66`. The default flips only after a real test and a recorded approval.
3. **Looks are equal.** Classic and remodelled looks play identically. No look, skin or flag may reveal more than another.
4. **One task proves one thing.** Every task states its scope, what is out of scope, and how it is verified.
5. **HUD work covers Classic and Modern** (`AGENTS.md`). Shared behaviour goes in the shared model.
6. **Rules and wire changes are versioned**: a ruleset/feature handshake, and older clients or servers refuse cleanly.

## 3. The pillars

### P1. Onboarding

**Native today**

- Training missions are the whole onboarding. The screen lists missions 1 to 6 and 8 (`Allegiance/src/WinTrek/trainingscreen.cpp:50-57`). Mission 1 is a slideshow, 7 was removed (`:27`), and 10 has no button.
- No tooltips were found in the game code, and there is no built-in skirmish.
- Native did have bots. The "Pig" framework lives in `Allegiance/src/Pigs/`, with scripts such as `Allegiance/src/Pigs/Piglets/dm.pig:188`. They connected as external clients.

| Native limit | Class | Why |
|---|---|---|
| Fixed, linear lessons | design | They teach the 2000 controls and core loop |
| No built-in skirmish | era | Multiplayer was the product. Bots were a separate program |
| Reminder `tm_2_33` names the wrong key | bug | Voice and screen disagree (`Allegiance/src/training/mission2.cpp:743-748`) |

**Port today**

- Missions 2, 3, 4, 5, 6, 8 and 10 are ported, for example `src/Allegiance.ClientCore/Training/Mission2.cs:14`. The training matrix has three partial rows left: TRN-0106, TRN-0111 and TRN-0118 (`docs/parity/training-matrix.csv`).
- Skirmish offers Easy, Normal and Hard (`src/Allegiance.SinglePlayer/SkirmishOptions.cs:7`). These change bot accuracy, reaction and aggression (`:149-155`), but not strategy.
- A fresh profile gets a one-time key hint (`src/Allegiance.ClientCore.Game/Rendering/ControlHint.cs:22`). The shop has hover information (`src/Allegiance.ClientCore.Game/Rendering/ShopHover.cs:23`).

**Gap**

- First Flight (MA-008) connects the lessons to an Easy skirmish (`src/Allegiance.ClientCore/Training/FirstFlight.cs:14`), but nothing connects them to a live online match.
- No plain-language answer to "what is this for?" on parts, tech and HUD gauges.
- No training entry was found in the browser client's pages, although its project compiles the training code (`src/Allegiance.ClientCore.Game.Browser/Allegiance.ClientCore.Game.Browser.csproj:66`).

**Recommended direction.** Build one short guided mission, "First Flight", on the existing training engine, ending in an easy skirmish. Label it as a port addition. Then add explanations, starting with one screen.

| Option | Effort | Verdict |
|---|---|---|
| First Flight mission with hand-off to skirmish | M | First |
| Explanations for one shop screen, then more | S, then M | Second |
| Training in the browser | M | After First Flight, because it needs the embedded host |

### P2. Controls, UI and accessibility

**Native today.** The full command list is in `Allegiance/src/Igc/igc.h:226-451`. There is one bitmap HUD, and the engine window defaults to 640×480 (`Allegiance/src/engine/enginewindow.cpp:39`). No scaling, colour-blind option or captions were found. The fixed-size HUD is an **era** limit. Mouse and joystick steering as the default is **design**.

**Port today**

- Full rebinding on F6 (`src/Allegiance.ClientCore.Game/Rendering/InputActionCatalog.cs:8`) and two keyboard layouts (`src/Allegiance.ClientCore.Game/Rendering/InputLayouts.cs:10-27`).
- **Stick and throttle profiles exist.** They match devices by name and support split stick and throttle (`src/Allegiance.ClientCore.Game/Flight/JoystickBindings.cs`, `JoystickDeviceProfile` and `JoystickBindingResolver`). Two devices ship as built-in profiles. Players bind axes, buttons and hat directions on the joystick page (F6, then J), which saves to `joystick.json`.
- Three HUD skins sit in an ordered registry (`src/Allegiance.ClientCore.Game/Rendering/Skins/HudSkinSwitcher.cs:40-67`). Jet is behind a flag.
- `ColorBlindSafe` is stored (`src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs:83`), used by Modern (`src/Allegiance.ClientCore.Game/Rendering/ModernHudRenderer.cs:184`), and since MA-012 used by the Classic HUD too (`src/Allegiance.ClientCore.Game/Rendering/RadarBracketRenderer.cs:407`).

**Gap**

- The colour-blind option reaches Classic since MA-012 (`src/Allegiance.ClientCore.Game/Rendering/RadarBracketRenderer.cs:407`); Jet is still out of scope.
- The graphics panel is a keyboard row list (`src/Allegiance.ClientCore.Game/Game1.GpuBudget.cs:312-317`). No way to use it from a gamepad was found.
- Captions for voice lines exist since MA-016, off by default (`src/Allegiance.ClientCore.Game/Game1.OptionsMenu.cs:82`), but most warning, station and miner lines still have no text to show.
- User skins load from a `skins` folder since MA-048: `HudSkinFolder` calls `HudSkinCatalog.TryAdd` (`src/Allegiance.ClientCore.Game/Rendering/Skins/HudSkinFolder.cs:42`) and refuses a bad file with its reason.

**Recommended direction.** Finish what is half-built before adding anything new: colour-blind parity first (S), then a stick binding screen (M), captions (S to M) and gamepad access to options (M).

### P3. Getting into a game

**Native today**

- Internet play went through a lobby, with a game list and a filter dialog (`Allegiance/src/WinTrek/gamescreen.cpp:933-999`). Squads needed an online service (`Allegiance/src/WinTrek/SquadsScreen.cpp:14-18`).
- A dropped connection destroyed the player (`Allegiance/src/FedSrv/FedSrv.CPP:4549-4566`). This is an **era** limit, and so is the lack of quick play and crossplay.

**Port today**

- A lobby directory. Its server list is in memory (`src/Allegiance.Lobby/ServerRegistry.cs:56`), while accounts, careers and squads are in a database (`src/Allegiance.Lobby/Identity/IdentityStore.cs:71-78`).
- All eleven native Yes/No/Don't-care filters (`src/Allegiance.ClientCore.Game/LobbyGameSort.cs:238-281`), opened from the desktop lobby (`src/Allegiance.ClientCore.Game/Game1.Session.cs:531`).
- **Persistent squads** (`src/Allegiance.Lobby/Squad/SquadEndpoints.cs:26-87`; client in `src/Allegiance.ClientCore.Game/Game1.Squads.cs`).
- Quick play in the browser and, since MA-007, on the desktop (`src/Allegiance.ClientCore.Game/Game1.QuickPlay.cs:25`). Its flow model is shared code (`src/Allegiance.ClientCore.Game/Rendering/QuickPlayFlow.cs:6-27`).
- Reconnect grace, off by default on the server (`src/Allegiance.Server/ServerConfig.cs:1489-1493`). The client side exists (`src/Allegiance.ClientCore/Session/ConnectionSession.cs:347`). The browser always arms it (`src/Allegiance.ClientCore.Browser/Pages/Menu.Online.cs:287`), and desktop only on request (`src/Allegiance.ClientCore.Game/Game1.Session.cs:1347`).
- Player-hosted games with NAT traversal *(reported, `docs/reports/NAT_TRAVERSAL_P936.md`)*.
- On Quest, "Play Online" opens the connect screen (`src/Allegiance.ClientCore.Android/AndroidGameBoot.cs:52-60`). This has not been proven on a device.

**Gap**

- Desktop quick play exists since MA-007 (`src/Allegiance.ClientCore.Game/Game1.QuickPlay.cs:25`); its plan check, one real session with a desktop and a browser player on the same server, is still open.
- A short-lived party: friends who want to land on the same server and side.
- Reconnect has no approved default and no clear message for the player.

**Recommended direction**

| Option | Effort | Verdict |
|---|---|---|
| Desktop quick play on the shared flow | M | First. The browser has already proven the flow |
| Run the reconnect A/B, then add the player-facing messages | S, then S | Second. The recipe is written in `docs/reports/P813C_RECONNECT_GRACE.md` |
| Parties that extend squads and lobby chat | L | After quick play shows people want it |

### P4. Cockpits

**Native today**

- There is no cockpit interior. Native reads a per-hull eye point named `cockpt` from the collision file (`Allegiance/src/Igc/hullTypeIGC.cpp:80`) and uses it for the internal view (`Allegiance/src/WinTrek/WinTrek.cpp:7056-7064`).
- The missing interior is an **era** limit. The single flat HUD is **design**.

**Port today**

- The camera sits a fixed 14 m ahead on every hull (`src/Allegiance.ClientCore.Game/Rendering/CockpitCamera.cs:44`). No code in `src/` reads `cockpt`. This is a small parity gap of its own.
- All HUD data already passes through one shared model (`src/Allegiance.ClientCore.Game/Rendering/HudModel.cs:353`), so instruments need no new game data.
- The skin registry accepts more skins. It still expects Classic and Modern in fixed positions (`src/Allegiance.ClientCore.Game/Rendering/Skins/HudSkinSwitcher.cs:45-48`).
- The browser client does not use the registry (`src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs:884-930`). A cockpit starts as desktop and VR only.

**Gap.** A plain interior with contact protection and one live display exist since MA-027 and MA-028, both off by default (`src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:206,210`); no player has flown them yet, and no hull's own eye point is read (MA-029 is open).

**Recommended direction.** Follow the P1044 hybrid (`docs/reports/COCKPIT_3D_P1044.md:163-172`): one **generic** interior first, warnings and targeting always drawn sharp on top. One instrument display met the study's CPU target and three did not (`docs/reports/COCKPIT_3D_P1044.md:276-280`). Cost on a real graphics card was not measured.

The main risk is fairness. A canopy can hide a contact that Classic shows. The protection rule (`docs/reports/COCKPIT_3D_P1044.md:184-191`) must therefore work **before** any art is commissioned.

| Option | Effort | Verdict |
|---|---|---|
| Plain interior with contact protection, no displays | M | First |
| One live systems display | M | Second |
| Finished generic cockpit and its own skin | L | After veterans approve the first two |
| A cabin per class or faction | XL | Not planned until the generic one is liked |

### P5. VR

**Native today.** None, an **era** limit. Native does give VR a clean scale: one unit is one metre (`src/Allegiance.ClientCore.Game/Vr/VrEyeCamera.cs:14`).

**Port today**

- An OpenXR library used by the desktop and Android clients. Loader names cover Linux, Windows and Android (`src/Allegiance.ClientCore.Vr/VrOptions.cs:28-34`).
- A layered HUD drawn at real depths: aim, target markers, flight ring and display zones (`src/Allegiance.ClientCore.Game/Game1.VrHud.cs:382-470`).
- Touch controller flight (`src/Allegiance.ClientCore.Game/Game1.VrInput.cs:11-17`) and seated recentre (`src/Allegiance.ClientCore.Game/Game1.Vr.cs:37`).

**Gap**

- The zoned HUD keeps its Classic layout at every window size since MA-030 (`src/Allegiance.ClientCore.Game/Game1.VrHud.cs:222-226`); Modern and Jet zones are out of scope.
- Vignette and snap turn exist since MA-031, both off (`src/Allegiance.ClientCore.Game/Game1.VrComfort.cs:43`); no headset user has judged them yet.
- If the headset images cannot be allocated, the game now falls back to the flat screen (`src/Allegiance.ClientCore.Game/Game1.Vr.cs:71`; MA-031).
- No Quest device run has been recorded. Frame time there is unknown *(reported, `docs/reports/QUEST_Q5_ANDROID_OPENXR_P1117.md`)*.

**Recommended direction.** Make the present HUD hold at any size (M) and add comfort options (S). Measure Quest (S, needs the device) before designing any Quest texture or detail tier. The cockpit from P4 becomes the VR seat afterwards.

### P6. Damage

**Native today**

- One hull value and one shield value per ship. The shield absorbs, the rest leaks to the hull (`Allegiance/src/Igc/shipIGC.cpp:1212-1335`; `Allegiance/src/Igc/shieldIGC.cpp:140-195`). This is **design**: time to kill, bombers and nanites are balanced on it.
- Damage is visible. Up to ten smoke vents open as the hull drops (`Allegiance/src/effect/thinggeo.cpp:215`, `:1358-1382`), with hit sparks, a short-lived decal, a shield flare and a HUD flash.
- The ten-vent cap is an **era** limit. A partly repaired station keeping its smoke is a **bug** (`Allegiance/src/Igc/stationIGC.cpp:150-154`).

**Port today**

- `src/Allegiance.Core/Sim/Ship.cs:5742` ports the native damage path in order.
- The same ten smoke steps start at 90 % hull (`src/Allegiance.ClientCore.Game/Flight/DamageDebrisTracker.cs:56-64`), on desktop (`src/Allegiance.ClientCore.Game/Game1.Rendering.cs:115`) and in the browser. They do not depend on the ship art, so **both looks already have a low-hull cue**.
- The collision code knows which convex part was hit (`src/Allegiance.Core/Collision/CollisionEvent.cs:11`). Damage ignores it, and the hit message does not carry it (`src/Allegiance.Core/Wire/ProjectileHullHit.cs:44-59`).

**P6-A, visible damage (presentation)**

- **DW2, classic low-hull cue.** It mostly exists already. Turn it into an audit: is the smoke readable at combat distance in both looks? Tune only if it is not.
- **DW1, wear on remodels.** Merged on 2026-12-22, off by default. It follows the same ten steps as the smoke, so it is never readable where the smoke is not. A smooth wear mask would tell remodel users more than Classic users.

**P6-B, subsystem damage (ruleset)**

Many native systems assume one hull value. A prototype must answer for each of these:

| System | Native source | Question for the ruleset |
|---|---|---|
| Nanite repair | `Allegiance/src/Igc/shipIGC.cpp:1244-1267` | Does repair fix the hull, the part, or both? |
| Docking repair | `Allegiance/src/Igc/stationIGC.cpp:463-472` | Is a free full repair still right? |
| Powerups | `Allegiance/src/Igc/shipIGC.h:1328-1335` | Do they restore parts? |
| Kill credit and death | `Allegiance/src/Igc/shipIGC.cpp:1314-1335` | Does only hull zero kill? |
| Ramming | `Allegiance/src/Igc/shipIGC.cpp:807`, `:977`, `:1172`, `:1181` (`:393-405` is the sector edge) | Which part takes the hit? |
| Drone and miner retreat | `Allegiance/src/Igc/shipIGC.cpp:1740-1748`; `Allegiance/src/Igc/shipIGC.h:2230-2235` | Does a ship without engines call for help? |
| Damage table by armour class | `Allegiance/src/Igc/missionigc.cpp:2786-2806` | How do bombers and capital ships change? |
| Radar and target bars | `Allegiance/src/WinTrek/radarimage.cpp:985-986` | What does the enemy see? |
| Training conditions | `Allegiance/src/training/GetShipIsDamagedCondition.cpp:56` | Lessons stay native |
| Port messages, bots, replay checks | `src/Allegiance.Core/Wire/ServerShipUpdate.cs:76`; `src/Allegiance.Core/Determinism/StateCanon.cs:329` | Where does part state travel? |

- **Most hulls have only one collision part** (measured by MA-043: 371 of the 447 hull types in the core, nearly all fighters, scouts and interceptors). For those the part index says nothing about the place; only the contact point does.
- **Collision hulls were mirrored left to right until P1171.** Native negates x when it loads a `.cvh` (`Allegiance/src/_Utility/HitTest.cpp:715`, `:735-737`); `src/Allegiance.Core/Collision/Collider.cs` now does the same, so a part that is "left" in native is "left" in the port. Hit logs made before P1171 have left and right swapped. Evidence: `docs/reports/COLLISION_MIRROR_P1171.md`.
- **Stations and rocks collided unturned until HS1.** Native gives both hit tests the object's attitude (`Allegiance/src/Igc/stationIGC.cpp:58-62`, `asteroidigc.cpp:41-45`); the port now does too, and client and server agree on a spinning rock. Evidence: `docs/reports/TURNED_HIT_SHAPES_HS1.md`.
- **A sub-hull index is geometry, not a part.** Weapon mounts have named frames (`src/Allegiance.Core/Collision/HullWeaponPositions.cs:41-53`). Engines have none in the collision file, though the visual models carry thrust frames (`Allegiance/src/effect/thinggeo.cpp:1428`).
- **Collision parts cannot carry engine and weapon damage for the whole game** (measured by MA-044 on the 295 flyable hulls): 253 have one part, 23 have a clear engine part, 18 a clear weapon part and 12 both. Engine points and weapon mounts are both known for 261 hulls, so the contact point is the wider basis. Evidence: `docs/reports/HULL_PARTS_MA044B.md`.
- **While the shield is up, native tests hits against an ellipse** (`Allegiance/src/Igc/shieldIGC.h:135`, `:143`), so there is no part to name. The port skips that shape switch (`src/Allegiance.Core/Sim/Ship.cs:6151-6154`). Part damage must apply only to hits that reach the hull.
- **A "you hit the engine" message only in the Modern HUD would break the equal-looks rule.** Hit location starts as a developer log.

**Recommended direction.** DW2 audit (S), hit-location log (M), then a two-part prototype inside a ruleset (L), engines and weapons only. A six-part model is not planned.

### P7. Visuals and audio

**Native today**

- Each sector has its own sky, light colours and a fixed ambient level (`Allegiance/src/Igc/clusterIGC.h:321-334`).
- The renderer is fixed-function, with no shadows, HDR or materials. This is an **era** limit.
- Sound is true 3-D through DirectSound (`Allegiance/src/soundengine/`). The per-hull engine sounds are **design**.

**Port today**

- The visual flags live in one table (`src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:62-66`): 30 at the MA-024 audit (`docs/reports/VISUAL_FLAGS_AUDIT_MA024.md`). HDR is on by default (`:251-255`), and bloom turns on with the High effects setting (`src/Allegiance.ClientCore.Game/Game1.GpuBudget.cs:25-26`). In the same flag table, ACES, sim palette, aleph transitions and per-engine trails are off (`src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:258-312`).
- HD textures and PBR switch live (`src/Allegiance.ClientCore.Game/Game1.GpuBudget.cs:414-415`). HD textures with classic lighting are the default when the pack is installed *(reported, `docs/reports/HD5_CLASSIC_HD_DEFAULT.md`)*. PBR is experimental.
- 3-D sound with rolloff and Doppler (`src/Allegiance.ClientCore.Game/Audio/Sound3D.cs:39`), layered ship sounds (`src/Allegiance.ClientCore.Game/Audio/ShipLoopBeds.cs:23`) and a limit on simultaneous voices (`src/Allegiance.ClientCore.Game/Audio/VoiceBudget.cs:234`). That limit acts one frame after a sound has started; a second mix for large battles decides before, off by default (`docs/reports/SOUND_LARGE_BATTLES_SD1.md`).
- The Hull Inspector already orbits a ship and compares native with replacement art: M swaps, S shows both, H compares HD (`src/Allegiance.ClientCore.Game/Game1.Inspector.cs:594-602`; `docs/HULL_INSPECTOR.md`).

**Gap**

- **Ship meshes swap live since MA-020.** The renderer keeps one cache per look (`src/Allegiance.ClientCore.Game/Rendering/NativeShipRenderer.cs:69-74`), and Alt+L or the graphics menu swaps every ship mid-match (`docs/reports/LIVE_LOOK_SWITCH_MA020.md`). The classic art folder is still fixed at launch (`src/Allegiance.ClientCore.Game/Assets/AssetSources.cs:31`); the second look comes from the remodel pack named in `local.env` (`docs/reports/TWO_ART_SOURCES_MA019.md`).
- No shadow maps were found, and no light from the sky. PBR only has a small two-colour sheen (`src/Allegiance.ClientCore.Game/Shaders/NativePbr.fx:114-118`).
- Music is a generated stand-in (`src/Allegiance.ClientCore.Game/Audio/PlaceholderMusicFactory.cs:14`). Two voice-overs are missing (`src/Allegiance.ClientCore.MonoGame/Content/voice-over-missing.txt`).
- The remodel pack is outside this repository. Its coverage could not be checked.

**Options**

| Option | Effort | Main risk |
|---|---|---|
| Live classic/remodel switch: two art sources, cache keyed by look | M | Memory for two sets; a visible hitch at the swap |
| Hangar comparison: both looks side by side, slowly turning | S to M | Needs the switch first |
| "Classic look / Remodelled look" setting saved per player | S | Wording must be clear |
| Environment light from the sector sky, PBR path only | M | Hulls become easier or harder to see than in Classic |
| Shadows | L | Cost in large battles; contacts lost in the dark |
| Real music | S to add, plus artist work | Licensing |

**Recommended direction.** Switch, setting and hangar comparison are done (MA-019 to MA-022); sky light is built (MA-025, SK2) and waits to be judged. Leave shadows until sky light has been judged in a large battle.

Two rules protect fairness. A look may replace models and textures, but **never collision files (`.cvh`) or core data (`.igc`)**: the client uses collision files for docking and muzzle positions (`src/Allegiance.ClientCore.Game/Game1.DockApproach.cs:29`), and the server loads its own copy (`src/Allegiance.Server/Server.Lifecycle.cs:878-884`). Every new light or effect is also checked for whether distant ships become easier to spot.

### P8. AI and single player

**Native today**

- The Pig bots described in P1, plus drone behaviour inside the ship code, such as retreat at low hull (`Allegiance/src/Igc/shipIGC.cpp:1740-1748`). Running bots as external programs is **design**.
- No campaign was found.

**Port today**

- Bots play full matches: economy, research, building, scouting and attack. A match can have an AI commander or the player as commander (`src/Allegiance.SinglePlayer/SkirmishOptions.cs:6`). Sizes run from 2v2 to 200v200 (`:5`, `:131-142`).
- The deathmatch bots do read hull when deciding to rearm (`tools/allegiance-mcp/BotManager.Routines.cs:281-284`).
- The public battle fills empty seats with bots and gives those seats back to people (`docs/PUBLIC_PERPETUAL_BATTLE.md:47`).

**Gap**

- Bots seldom finish a conquest. `docs/reports/BOT_REVIEW_R1.md:11-21` names five causes: travel time, reserves, salvo range, recovery, and regrouping after the first wave. MA-033 fixed the starting point: 0 of 24 matches finished by conquest (`docs/reports/CONQUEST_BASELINE_MA033.md`).
- Difficulty changes aim and pace, not decisions.
- Humans against AI exists on the server since P1156 (`games[].humansVsAi`, off by default; `src/Allegiance.Server/HumansVsAiConfig.cs:6`; `docs/reports/HUMANS_VS_AI_P1156.md`), and the AI side grows with the humans (P1156B1). Difficulty levels and an AI commander that steps aside for a human are done (P1156B2, `docs/reports/HUMANS_VS_AI_LEVELS_P1156B2.md`). One real session is open, and orders to humans are P1156c.
- Three weekly challenges ship (MA-037, `docs/CHALLENGES.md`); there is no campaign.

**Options**

| Option | Effort | Verdict |
|---|---|---|
| One conquest fix at a time, measured in local matches | M each | First. Every other mode depends on it |
| Humans against AI, built from existing backfill and side rules | M | Second |
| Weekly challenge: a fixed seed, map and goal | M | Third. Generated maps already accept a seed (`src/Allegiance.Core/MapGen/MapGenParams.cs:31`) |
| Bot commander for a human team without one | M | Needs a veto and hand-over rule |
| Story campaign | XL | Not planned |

**Recommended direction.** Better bots first, then humans against AI. Do not tune faction balance from bot results. One faction won 34 of 56 bot matches, and the report itself says this does not show that human play is unbalanced (`docs/reports/CIV_BALANCE_P999.md:13-22`).

### P9. Netcode, scale and spectating

**Native today**

- The client flies its own ship and reports its position. The server checks it and corrects it when it strays too far (`Allegiance/src/Igc/shipIGC.cpp:3139-3210`; `Allegiance/src/FedSrv/FedSrv.CPP:4851-4864`). This is **design** for flight feel, and an **era** compromise for cheating.
- An "observer" is a passenger without a turret (`Allegiance/src/FedSrv/fsship.cpp:277`), not a free camera. No replay system was found.

**Port today**

- The same model, with the native 20 m tolerance plus an allowance for delayed updates (`src/Allegiance.Server/Server.Dispatch.cs:2676-2738`). It also refuses a speed above the hull's limit and more travel than time allows; native checks distance only. MA-041 counts these corrections (`docs/reports/MOVEMENT_REPORT_MA041.md`).
- TCP by default, with an optional UDP listener and automatic choice in the client (`docs/UDP_TRANSPORT.md`).
- Smoother remote ships using server time, off by default (`src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:229-233`; `src/Allegiance.ClientCore/Flight/RemoteShipTimeline.cs:22`).
- A free camera (`src/Allegiance.ClientCore.Game/Game1.Spectator.cs`) and a director camera (`src/Allegiance.ClientCore.Game/Game1.Director.cs`). Watching from no ship works in local skirmish (`src/Allegiance.ClientCore.Game/Game1.SkirmishObserver.cs:14`). Online, viewing any sector is for administrators only (`src/Allegiance.Server/Server.Spectate.cs:52`).
- A versioned match recorder and a player for it (`src/Allegiance.ClientCore/Replay/WireRecording.cs:8-47`). Since MA-039 the player records their own matches and watches them from the menu (`src/Allegiance.ClientCore.Game/Game1.MatchRecording.cs:7`, `Game1.Rewatch.cs:14`), and since MA-039B newer versions play older recordings when their messages still fit (`docs/reports/OLDER_RECORDINGS_MA039B.md`). The benchmark still records too (`src/Allegiance.ClientCore.Game/Game1.Benchmark.cs:252`).

**Gap**

- No spectator seat for ordinary online players, and no delay or fog rule for one (MA-040 is open).
- The replay menu exists (MA-039), newer versions play older recordings with a note (MA-039B), and chat is not recorded — the playback screen says so (`src/Allegiance.ClientCore.Game/Game1.Rewatch.cs:326`). What is missing is a standing promise that old recordings will keep opening, not a menu.
- The smoother timeline was measured under delay and loss and the report keeps the flag off (`docs/reports/DELAY_COMPARISON_MA038.md`); three pilots have not yet given their blind preference, and no long-distance test decides the UDP default.
- No anti-cheat system was found beyond position checks, ordinary server validation, and an optional operator report of unusual movement corrections (MA-041; `src/Allegiance.Server/MovementReport.cs:14`), which is log only.

**Options**

| Option | Effort | Verdict |
|---|---|---|
| "Watch last match" from the player's own recording | M | First. It shows only what that player already received |
| Play tests with added delay and loss, timeline on and off | S to M | Decides an existing flag |
| Spectator seat, side-locked or delayed | L | After the fair-spectating rule (MA-040) is agreed |
| Server report of implausible movement, log only | M | Evidence before any penalty |
| Rewinding shots for lag | XL | **Rejected.** It changes native combat (`docs/reports/FS2OPEN_STUDY_P978.md:108`) |

**Recommended direction.** Replays before live spectating. They reuse finished code and cannot leak live information.

### P10. Modding and content

**Native today**

- The game loads named cores and maps from the art folder. The tree includes a model editor (`Allegiance/src/mdledit/`) and a core-to-text path in the server (`Allegiance/src/FedSrv/FedSrv.CPP:10385-10480`).
- Data-driven cores are **design**, and a strength. The lack of a safe way to share content is an **era** limit.

**Port today**

- `tools/core2txt/README.md` describes a lossless text form of a core. Community cores can be edited as tables.
- The client loads the server's named core from its **own** folder (`src/Allegiance.ClientCore/State/ClientMissionCoreCache.cs:10-18`). Nothing is downloaded.
- Generated maps with seeds (`src/Allegiance.Core/MapGen/MissionMapGenerator.cs`), a model import and export workflow (`docs/GUIDE.md:679-687`) and per-hull art overrides (`src/Allegiance.ClientCore.Game/Rendering/ShipArtOverride.cs:30`).
- A layered asset source that puts one folder over another, used today for the sky pack only (`src/Allegiance.ClientCore.Game/Assets/LayeredAssetSource.cs:12`; `src/Allegiance.ClientCore.Game/Assets/AssetSources.cs:41`).

**Gap.** Look packs load from a folder and toggle in the client since MA-047 (`src/Allegiance.ClientCore.Game/LookPacks/LookPackCheck.cs:21`), and a map viewer exists since MA-052 (`tools/mapview/`). Still missing: a rules pack format, any map or core editor, and a content library.

**Options**

| Option | Effort | Verdict |
|---|---|---|
| Local look packs: a manifest, allowed file types, on/off | M | First. It extends the two-looks work |
| Core checker that explains mistakes in plain words | S to M | Useful straight away for balance authors |
| Core compare: what changed between two cores | S | Supports ruleset review |
| Map viewer, then map editor | M, then L | Viewer first |
| Public content library with reviewed licences | M | Once packs load |
| Automatic download from game servers | L | Not planned until packs are signed and size-limited |

**Recommended direction.** Separate **look packs** (client only, always allowed) from **rules packs** (core plus ruleset, chosen by the host, always shown to players).

### P11. Community

**Native today.** Ranks, squads and statistics existed through online services that have since closed. This is an **era** limit.

**Port today**

- Accounts with passkeys or outside sign-in (`src/Allegiance.Lobby/Identity/IdentityEndpoints.cs:39-75`), careers and a leaderboard (`src/Allegiance.Lobby/Career/CareerEndpoints.cs:26-61`), and events (`src/Allegiance.Lobby/Events/EventEndpoints.cs:26-55`).
- Lobby chat with mute (`src/Allegiance.Lobby/Chat/ChatEndpoints.cs:30-63`), squads (see P3), and web pages for ladder, profile, squads and events under `src/Allegiance.Lobby/wwwroot/`.
- Results are stored per match and player (`src/Allegiance.Lobby/Identity/IdentityStore.cs:71`).

**Gap**

- Stored match results are not shown to players as a history.
- No Discord integration and no news panel inside the game were found.
- Contributors have no templates, labels or starter list. `CONTRIBUTING.md` describes parity work only.

**Recommended direction.** Contributor kit first, since every other pillar benefits. Then match history (S to M), then an optional event announcement to an address the operator configures (S).

## 4. Phased roadmap

Phases describe priority, not a queue. Work in a later phase may start early if its dependencies are finished and it does not take reviewers away from the current phase.

**Phase 0: Open the door**

Tasks MA-001 to MA-006. Exit when:

- This plan, or an approved public version, is in the public repository.
- A person who did not write the kit has finished one starter issue using only public documents.
- Every open task shows whether it is free, taken or reserved.

Status after the review of 2026-12-24 (`docs/reports/PLAN_STATUS_PL1.md`): met — the plan is published and MA-004 to MA-006 are done. Open — no starter issue finished by an outsider is recorded, and the free/taken/reserved board lives on the hosting service, so the repository cannot confirm it.

**Phase 1: The first hour**

Tasks MA-007 to MA-018. Exit when:

- On a fresh desktop profile, one action leads into a suitable online match, or states clearly why it cannot.
- First Flight can be completed in both HUD styles and hands over to an Easy skirmish.
- At least five new or returning players have tried it, and their reports are filed as issues.
- Reconnect has an A/B result and a recorded decision, whichever way it goes.

Status after the review of 2026-12-24 (`docs/reports/PLAN_STATUS_PL1.md`): met — desktop quick play (MA-007) and First Flight (MA-008) are built. Open — no first-hour playtest reports (MA-009), no reconnect A/B or decision (MA-017, MA-018), and both built tasks still wait for a person.

**Phase 2: Two looks, one match**

Tasks MA-019 to MA-032. Exit when:

- A player can switch looks during a match without restarting, and compare both in the hangar.
- The information audit finds no case where one look reveals more, or each case has a fix.
- The cockpit interior passes its contact-protection test, or is shelved with the reason written down.
- The VR HUD passes its size tests, and one Quest run is recorded.

Status after the review of 2026-12-24 (`docs/reports/PLAN_STATUS_PL1.md`): met — looks swap live and compare in the hangar (MA-020 to MA-022), and the information audit is done (MA-024). Open — the cockpit interior has not been flown (MA-027, MA-028), the VR HUD has not been looked at in a headset (MA-030), and no Quest run is recorded (MA-032).

**Phase 3: Play and watch**

Tasks MA-033 to MA-041. Exit when:

- Bots finish conquests more often than the recorded starting point, over the same maps and seeds.
- One humans-against-AI session has been played with people and reviewed.
- A player can record and rewatch their own match from the menu.
- Spectating has an agreed information rule before any code for a live seat is merged.

Status after the review of 2026-12-24 (`docs/reports/PLAN_STATUS_PL1.md`): met — a player can record and rewatch from the menu (MA-039), and the conquest baseline is recorded (MA-033). Open — no conquest fix yet (MA-034), no reviewed humans-against-AI session (MA-036), and no fair-spectating rule (MA-040).

**Phase 4: The Modern ruleset**

Tasks MA-042 to MA-046. Exit when:

- With no ruleset chosen, behaviour and traffic are the same as before.
- The prototype has a bot comparison, a two-match 200v200 A/B and a written veteran verdict.
- Domingo has decided to continue, change or drop it. **Dropping it is a valid result.**

Status after the review of 2026-12-24 (`docs/reports/PLAN_STATUS_PL1.md`): met — with no ruleset chosen, behaviour and traffic are unchanged (MA-042). Open — the two-part prototype and its judgement are not started (MA-045, MA-046). The parts of three ships were named after that review (MA-044, `docs/reports/HULL_PARTS_MA044B.md`).

**Phase 5: Made by the community**

Tasks MA-047 to MA-054. Exit when:

- Someone outside the core team has published a look pack and a core that others can install from written instructions.
- Every item in the library has a recorded author and licence.

Status after the review of 2026-12-24 (`docs/reports/PLAN_STATUS_PL1.md`): met — look packs, the core checker, core compare, the core guide and the map viewer exist (MA-047 to MA-052). Open — no outsider has published a pack or core from written instructions, and no content library with authors and licences exists.

## 5. Task backlog

54 tasks. **★ marks the 15 good first issues, of which 8 are done.** "Veteran + Claude Code" means no C# is needed: the person supplies knowledge and judgement, and Claude Code handles the tools.

Tasks that change code also pass the gates in `AGENTS.md`: a build with 0 warnings, `tools/build-tools.sh`, new tests run three times alone, and one fast test tier. The verification lines below list what is specific to each task.

| Task | Title | Pillar | Layer | Effort | Depends on |
|---|---|---|---|---|---|
| MA-001 | Publish the plan and a task board | P11 | infra | S | decision D1 |
| MA-002 ★ | Issue templates | P11 | infra | S | none |
| MA-003 | Contributor guide for people who do not write C# | P11 | infra | M | MA-002 |
| MA-004 ★ | **Done.** Correct stale notes in code and documents | P11 | infra | S | none |
| MA-005 | **Done.** Decide what to do about home paths in old reports | P11 | infra | S | decision D1 |
| MA-006 ★ | **Done.** A register for port additions | P11 | infra | S | none |
| MA-007 | **Done, needs a person: one real desktop and browser session.** Desktop quick play | P3 | presentation | M | none |
| MA-008 | **Done, needs a person: no one has played it yet.** First Flight mission | P1 | presentation | M | decision D4 |
| MA-009 ★ | First-hour playtest reports | P1 | infra | S | MA-002 |
| MA-010 | Explain one screen: ship parts | P1 | presentation | M | MA-011 |
| MA-011 ★ | Plain-language wording for parts and tech | P1 | presentation | S | none |
| MA-012 ★ | **Done.** Colour-blind option in the Classic HUD | P2 | presentation | S | none |
| MA-013 | **Done.** Joystick binding screen | P2 | presentation | M | none |
| MA-014 ★ | **Done.** Hat switches as buttons | P2 | presentation | S | none |
| MA-015 ★ | **Done.** Voice-over text list | P2 | presentation | S | none |
| MA-016 | **Done.** Captions for voice lines | P2 | presentation | S | MA-015 |
| MA-017 | Reconnect: run the A/B | P3 | infra | S | none |
| MA-018 | Reconnect: tell the player | P3 | presentation | S | MA-017 |
| MA-019 | **Done.** Two art sources in memory | P7 | presentation | M | none |
| MA-020 | **Done.** Live look switch for all ships | P7 | presentation | M | MA-019 |
| MA-021 | **Done.** Saved look setting | P7 | presentation | S | MA-020 |
| MA-022 | **Done.** Hangar comparison view | P7 | presentation | M | MA-020 |
| MA-023 ★ | DW2: is low hull readable in both looks? | P6 | presentation | S | none |
| MA-024 ★ | **Done.** Information audit of visual flags | P7 | presentation | S | none |
| MA-025 | **Done, needs a person to judge the look.** Light from the sector sky | P7 | presentation | M | MA-024 |
| MA-026 | Real music for one state | P7 | presentation | S | decision D8 |
| MA-027 | **Done, needs a person: no one has flown it yet.** Cockpit interior with contact protection | P4 | presentation | M | none |
| MA-028 | **Done, needs a person: no one has flown it yet.** One live cockpit display | P4 | presentation | M | MA-027 |
| MA-029 | Native eye position per hull | P4 | presentation | S | decision D2 |
| MA-030 | **Done, needs a person: no headset look yet.** VR HUD at any image size | P5 | presentation | M | none |
| MA-031 | **Done, needs a person: two headset comfort reports.** VR comfort options and safe fallback | P5 | presentation | M | none |
| MA-032 | First recorded Quest run | P5 | infra | S | a Quest device |
| MA-033 | **Done.** Conquest baseline for bots | P8 | infra | S | none |
| MA-034 | Conquest fix: launch strikes earlier | P8 | infra | M | MA-033 |
| MA-035 ★ | Watch bots and describe what looks wrong | P8 | infra | S | none |
| MA-036 | **Server side done** (P1156, `docs/reports/HUMANS_VS_AI_P1156.md`) and **AI side sized by the humans** (P1156B1, `docs/reports/HUMANS_VS_AI_BOTS_P1156B1.md`), also after conversions in a zombie game (P1172, `docs/reports/FAIR_SIDES_P1172.md`); **difficulty and an AI commander for the humans** (P1156B2, `docs/reports/HUMANS_VS_AI_LEVELS_P1156B2.md`); open: a real session, orders to humans (P1156c). Humans against AI mode | P8 | ruleset | M | MA-034 |
| MA-037 | **Done, needs a person: are the three fun?** Weekly challenge | P8 | presentation | M | MA-033 |
| MA-038 | **Done, needs a person: blind ratings from three pilots.** Delay and loss comparison | P9 | infra | M | none |
| MA-039 | **Done.** Record and rewatch my match | P9 | presentation | M | none |
| MA-040 | Rule for fair spectating | P9 | ruleset | S | decision D6 |
| MA-041 | **Done.** Implausible movement report | P9 | infra | M | none |
| MA-042 | **Done.** Ruleset name and handshake | P6 | ruleset | L | decisions D3 and D5 |
| MA-043 | **Done.** Hit-location log | P6 | infra | M | none |
| MA-044 ★ | **Done.** Map hull parts to names for three ships | P6 | ruleset | S | MA-043 |
| MA-045 | **Partly: rules and server done, display and bots open (MA045B).** Two-part damage prototype | P6 | ruleset | L | MA-042, MA-043, MA-044 |
| MA-046 | Judge the prototype | P6 | ruleset | M | MA-045 |
| MA-047 | **Done.** Local look packs | P10 | presentation | M | MA-020 |
| MA-048 ★ | **Done.** Load a skin definition from a folder | P10 | presentation | S | none |
| MA-049 | **Done.** Core checker | P10 | infra | M | none |
| MA-050 | **Done.** Core compare | P10 | infra | S | none |
| MA-051 ★ | **Done, needs a person: nobody has followed it yet.** How to edit a core, step by step | P10 | infra | S | none |
| MA-052 | **Done.** Map viewer | P10 | infra | M | none |
| MA-053 | Match history | P11 | presentation | M | decision D7 |
| MA-054 ★ | Event announcement hook | P11 | infra | S | none |

### Phase 0: Open the door

#### MA-001 Publish the plan and a task board

- **Pillar / layer / effort:** P11 / infra / S
- **Depends on:** decision D1
- **Good for:** developer
- **Scope:** Put the approved plan in the public repository. Create one label per pillar, layer and effort, plus *free*, *taken* and *reserved*.
- **Out of scope:** Writing the issues for every task at once.
- **Verification:** Phase 0 and 1 tasks exist as issues with labels. The publish guard passes.

#### MA-002 Issue templates ★

- **Pillar / layer / effort:** P11 / infra / S
- **Depends on:** none
- **Good for:** veteran + Claude Code, developer
- **Scope:** Four forms: bug, parity difference, playtest report, task proposal. None exist today; `.github` holds workflows only.
- **Out of scope:** Bots or automatic triage.
- **Verification:** Each form is filled in once with a real example, and a reader can act on it without asking questions.

#### MA-003 Contributor guide for people who do not write C#

- **Pillar / layer / effort:** P11 / infra / M
- **Depends on:** MA-002
- **Good for:** veteran + Claude Code, developer
- **Scope:** Extend `CONTRIBUTING.md` and add a public `CLAUDE.md`, following section 6. Keep `AGENTS.md` as the single source of the technical rules.
- **Out of scope:** Changing the test gates.
- **Verification:** One person new to the project completes a starter issue from the guide. Their stumbling points are fixed.

#### MA-004 Correct stale notes in code and documents ★ (done)

- **Pillar / layer / effort:** P11 / infra / S
- **Depends on:** none
- **Good for:** veteran + Claude Code, developer
- **Scope:** Fix comments that say repair never happens (`src/Allegiance.Core/Sim/Ship.cs:5720-5723`, `src/Allegiance.Core/Sim/Station.cs:523-525`), the Android VR note (`src/Allegiance.ClientCore.Game/Vr/IVrFrameSink.cs:6`), the controller note in `knowledge/vr-hud-design.md`, and the scope note in `docs/LOBBY_FILTER_FIND_P274.md`.
- **Out of scope:** Any behaviour change.
- **Verification:** The solution builds with 0 warnings. The diff contains only comments and documents.

#### MA-005 Decide what to do about home paths in old reports (done)

- **Pillar / layer / effort:** P11 / infra / S
- **Depends on:** decision D1
- **Good for:** developer
- **Result:** Local paths and addresses were replaced with placeholders in the tracked files. The publish guard now checks every path, and a test scans the whole tracked tree.
- **Out of scope:** Rewriting git history.
- **Verification:** A short list by category with counts, and a recorded decision. New documents are covered by the guard if so decided.

#### MA-006 A register for port additions ★ (done)

- **Pillar / layer / effort:** P11 / infra / S
- **Depends on:** none
- **Good for:** veteran + Claude Code, developer
- **Scope:** One table listing features that native never had (skirmish, First Flight, quick play and others), each with its layer, flag, default and approval.
- **Out of scope:** Changing parity scores.
- **Verification:** Every flag in `VisualFlags.cs` has a row, and a reviewer can find who approved each default.

### Phase 1: The first hour

#### MA-007 Desktop quick play (done, needs a person)

- **Pillar / layer / effort:** P3 / presentation / M
- **Depends on:** none
- **Good for:** developer
- **Scope:** A "Quick play" entry on the desktop intro that picks an open, compatible server and drives the shared `QuickPlayFlow` through join, side, ship and launch, with limited retries.
- **Out of scope:** Parties, skill matching, server changes.
- **Verification:** Tests for the choice rules and every failure message, a loopback join, and one real session with a desktop and a browser player on the same server.

#### MA-008 First Flight mission (done, needs a person)

- **Pillar / layer / effort:** P1 / presentation / M
- **Depends on:** decision D4
- **Good for:** developer, lesson plan by veteran + Claude Code
- **Scope:** A labelled port addition on the existing training engine with five steps: launch, throttle, turn, shoot a parked target, dock. It ends with an offer to start an Easy skirmish.
- **Out of scope:** New voice, new art, browser support, economy lessons.
- **Verification:** Completed without a display through the real input path. Callouts captured in both HUD styles. `tools/run-training-tests.sh --no-build --repeat 3` passes.

#### MA-009 First-hour playtest reports ★

- **Pillar / layer / effort:** P1 / infra / S
- **Depends on:** MA-002
- **Good for:** veteran + Claude Code
- **Scope:** Play from a fresh profile for one hour, and note each moment of confusion with a screenshot and the expected behaviour.
- **Out of scope:** Proposing rule changes.
- **Verification:** Five reports by different people, each split into separate issues.

#### MA-010 Explain one screen: ship parts

- **Pillar / layer / effort:** P1 / presentation / M
- **Depends on:** MA-011
- **Good for:** developer
- **Scope:** Add a one-sentence "what is this for?" to the existing shop hover information, for one faction. Behind a flag, in both HUD styles.
- **Out of scope:** Tech tree, HUD gauges, other factions.
- **Verification:** Every part of that faction has text or a visible "missing" entry in a test. Captures at small and large window sizes.

#### MA-011 Plain-language wording for parts and tech ★

- **Pillar / layer / effort:** P1 / presentation / S
- **Depends on:** none
- **Good for:** veteran + Claude Code
- **Scope:** Write one sentence per part and per tech item for one faction, saying when to use it. Deliver a table.
- **Out of scope:** Code and numbers that already appear on screen.
- **Verification:** A second veteran checks each line against the core data. Disagreements are noted, not hidden.

#### MA-012 Colour-blind option in the Classic HUD ★ (done)

- **Pillar / layer / effort:** P2 / presentation / S
- **Depends on:** none
- **Good for:** developer, colour review by veteran + Claude Code
- **Scope:** Route Classic side and target colours through the same choice Modern uses (`src/Allegiance.ClientCore.Game/Rendering/ModernHudRenderer.cs:184`).
- **Out of scope:** New palettes, Jet.
- **Verification:** With the option off, Classic output is identical pixel for pixel. With it on, captures show friend, foe and neutral as distinct.

#### MA-013 Joystick binding screen (done)

- **Pillar / layer / effort:** P2 / presentation / M
- **Depends on:** none
- **Good for:** developer, testing by veteran + Claude Code
- **Scope:** Show the connected device and its profile, let the player bind axes and buttons, and save to the existing `joystick.json`.
- **Out of scope:** Force feedback, cloud profiles, VR.
- **Verification:** Save and reload tests, a stick and a separate throttle tested by a player, and an unchanged result for people with no stick.

#### MA-014 Hat switches as buttons ★ (done)

- **Pillar / layer / effort:** P2 / presentation / S
- **Depends on:** none
- **Good for:** developer
- **Scope:** Read hat directions and let `joystick.json` bind them to actions.
- **Out of scope:** The binding screen.
- **Verification:** Tests for all eight directions and release. One real device confirmed.

#### MA-015 Voice-over text list ★ (done)

- **Pillar / layer / effort:** P2 / presentation / S
- **Depends on:** none
- **Good for:** veteran + Claude Code
- **Scope:** A table of sound name and spoken text for the most common in-flight voice lines. Mark lines that could not be understood.
- **Out of scope:** Displaying the captions.
- **Verification:** A second listener checks a sample. Names match the shipped sound list.

#### MA-016 Captions for voice lines (done)

- **Pillar / layer / effort:** P2 / presentation / S
- **Depends on:** MA-015
- **Good for:** developer
- **Scope:** Show the text while a listed line plays. Off by default, in both HUD styles.
- **Out of scope:** Translation, sound-effect captions.
- **Verification:** Captions never cover warnings or chat at the smallest supported window. Captures in both styles.

#### MA-017 Reconnect: run the A/B

- **Pillar / layer / effort:** P3 / infra / S
- **Depends on:** none
- **Good for:** developer
- **Scope:** Follow the recipe in `docs/reports/P813C_RECONNECT_GRACE.md`: two full matches with the option off and two with it on.
- **Out of scope:** Any code change.
- **Verification:** Report tick time, ghost ships, score and resumed connections, then record a decision on the default.

#### MA-018 Reconnect: tell the player

- **Pillar / layer / effort:** P3 / presentation / S
- **Depends on:** MA-017
- **Good for:** developer
- **Scope:** Show "connection lost, reconnecting", the result, and what to do if it fails. Arm it on desktop when the server supports it.
- **Out of scope:** Longer grace time, saving a seat across matches.
- **Verification:** Fault-injection tests for success, timeout and refusal, with captures in both styles.

### Phase 2: Two looks, one match

#### MA-019 Two art sources in memory (done)

- **Pillar / layer / effort:** P7 / presentation / M
- **Depends on:** none
- **Good for:** developer
- **Scope:** Load one ship type from two art sources, with the model cache keyed by look. Measure memory and swap time.
- **Out of scope:** Menus, other object types, browser and Quest.
- **Verification:** One ship swaps in place in the Hull Inspector. Collision data and mount points are read from the same source before and after.

#### MA-020 Live look switch for all ships (done)

- **Pillar / layer / effort:** P7 / presentation / M
- **Depends on:** MA-019
- **Good for:** developer
- **Scope:** A key and a graphics-menu row that swap every ship between Classic and Remodelled, behind a flag. A missing remodel falls back to classic.
- **Out of scope:** Stations, asteroids, new art.
- **Verification:** Swap during a recorded battle: same targets, hits and positions, no crash, and the worst frame reported.

#### MA-021 Saved look setting (done)

- **Pillar / layer / effort:** P7 / presentation / S
- **Depends on:** MA-020
- **Good for:** developer
- **Scope:** A per-player "Classic look / Remodelled look" choice in the options and first-run setup.
- **Out of scope:** Changing anyone's current look.
- **Verification:** Existing profiles keep their look. The choice survives a restart.

#### MA-022 Hangar comparison view (done)

- **Pillar / layer / effort:** P7 / presentation / M
- **Depends on:** MA-020
- **Good for:** developer, framing by designer
- **Scope:** Show the docked ship in both looks, side by side and slowly turning. Reuse the hangar orbit (`src/Allegiance.ClientCore.Game/Rendering/DockedHullOrbit.cs:27`).
- **Out of scope:** Comparing ships of different types.
- **Verification:** Both ships at the same scale and angle in captures. Buying and launching still work while it is open.

#### MA-023 DW2: is low hull readable in both looks? ★

- **Pillar / layer / effort:** P6 / presentation / S
- **Depends on:** none
- **Good for:** veteran + Claude Code
- **Scope:** Capture the existing smoke at 90, 60, 30 and 10 % hull, near and far, on a small and a large ship, in each look available.
- **Out of scope:** Changing the effect.
- **Verification:** A contact sheet and a verdict per case. If tuning is needed, it becomes its own task for both looks.

#### MA-024 Information audit of visual flags ★ (done)

- **Pillar / layer / effort:** P7 / presentation / S
- **Depends on:** none
- **Good for:** veteran + Claude Code
- **Scope:** For each of the 19 flags, answer: does this let a player see something earlier, further or more exactly? Start with view range and aleph glimpse.
- **Out of scope:** Fixing what is found.
- **Verification:** A table with evidence per flag. Each "yes" becomes an issue.

#### MA-025 Light from the sector sky (done, needs a person)

- **Pillar / layer / effort:** P7 / presentation / M
- **Depends on:** MA-024
- **Good for:** developer, look review by artist
- **Scope:** Derive a small ambient light from each sector's sky and use it in the PBR path only, behind a flag.
- **Out of scope:** Classic lighting, shadows. The owner's brief SK2 (2026-12-23) added a small reflection on metal and the same light for models without HD maps. See `docs/reports/SKY_LIGHT_SK2.md`.
- **Verification:** Flag off is identical. Captures in a bright, a dark and a coloured sector, with ship contrast measured against Classic.

#### MA-026 Real music for one state

- **Pillar / layer / effort:** P7 / presentation / S
- **Depends on:** decision D8
- **Good for:** artist (music), developer
- **Scope:** Replace one placeholder with a licensed track through the existing music system.
- **Out of scope:** Interactive scoring.
- **Verification:** Loops cleanly and follows the music volume. Author and licence are in `CREDITS.md`.

#### MA-027 Cockpit interior with contact protection (done, needs a person)

- **Pillar / layer / effort:** P4 / presentation / M
- **Depends on:** none
- **Good for:** developer, visibility review by veteran + Claude Code
- **Scope:** A plain generic interior behind a flag. It fades or disappears wherever it would cover a contact, warning or aiming mark.
- **Out of scope:** Displays, finished art, a new skin, VR.
- **Verification:** Flag off is identical. With it on, a contact placed behind every rail and edge stays visible, at 800×480 and 1920×1080.

#### MA-028 One live cockpit display (done, needs a person)

- **Pillar / layer / effort:** P4 / presentation / M
- **Depends on:** MA-027
- **Good for:** developer
- **Scope:** One display with thrust, fuel, hull, shield, ammunition and energy from the shared HUD model, with a flat fallback when it is too small.
- **Out of scope:** More displays, moving existing HUD elements.
- **Verification:** Values match the flat HUD in every tested state. Added frame cost is reported as median and 95th percentile.

#### MA-029 Native eye position per hull

- **Pillar / layer / effort:** P4 / presentation / S
- **Depends on:** decision D2
- **Good for:** developer, feel review by veteran + Claude Code
- **Scope:** Read `cockpt` from the collision file and offer it behind a flag in place of the fixed 14 m.
- **Out of scope:** Field of view, zoom, aiming rules.
- **Verification:** Position tests for a small, a medium and a large hull, plus a list of hulls with no such frame.

#### MA-030 VR HUD at any image size (done, needs a person)

- **Pillar / layer / effort:** P5 / presentation / M
- **Depends on:** none
- **Good for:** developer
- **Scope:** Compute the display zones from what is actually drawn instead of fixed 1280×720 positions. Classic first.
- **Out of scope:** Modern and Jet zones, cockpit.
- **Verification:** Tests at six sizes with no overlaps and no text under the current minimum angle. The 1280×720 layout does not change.

#### MA-031 VR comfort options and safe fallback (done, needs a person)

- **Pillar / layer / effort:** P5 / presentation / M
- **Depends on:** none
- **Good for:** developer, headset review by veteran + Claude Code
- **Scope:** Add optional vignette and snap turn, both off. Return to the flat screen if the headset images cannot be created.
- **Out of scope:** Changing defaults or aim.
- **Verification:** A test for the forced failure, and a written comfort report from at least two headset users.

#### MA-032 First recorded Quest run

- **Pillar / layer / effort:** P5 / infra / S
- **Depends on:** a Quest device
- **Good for:** developer with the device
- **Scope:** Record frame time, image size and temperature in one offline skirmish, then try joining a desktop-hosted game.
- **Out of scope:** Optimising anything.
- **Verification:** A report with raw numbers. It states whether online play worked.

### Phase 3: Play and watch

#### MA-033 Conquest baseline for bots (done)

- **Pillar / layer / effort:** P8 / infra / S
- **Depends on:** none
- **Good for:** developer
- **Scope:** Fix a set of maps, seeds and sizes, and record how often and how quickly bots finish a match.
- **Out of scope:** Changing bot behaviour.
- **Verification:** The same set run twice gives results close enough to notice an improvement. The spread is reported.

#### MA-034 Conquest fix: launch strikes earlier

- **Pillar / layer / effort:** P8 / infra / M
- **Depends on:** MA-033
- **Good for:** developer
- **Scope:** Apply priority 1 of `docs/reports/BOT_REVIEW_R1.md:13`, behind a bot option. It changes opponents, not game rules.
- **Out of scope:** The other four priorities. Each is a later task.
- **Verification:** Compared with the baseline on the same maps and seeds. Kept only if conquests improve and bot processor cost does not grow noticeably.

#### MA-035 Watch bots and describe what looks wrong ★

- **Pillar / layer / effort:** P8 / infra / S
- **Depends on:** none
- **Good for:** veteran + Claude Code
- **Scope:** Spectate three local skirmishes and list moments where a human would act differently, with time and sector.
- **Out of scope:** Proposing code.
- **Verification:** Each observation has a map, seed and time so that someone else can find it.

#### MA-036 Humans against AI mode

- **Pillar / layer / effort:** P8 / ruleset / M
- **Depends on:** MA-034
- **Good for:** developer
- **Scope:** A host option: people join one side, bots fill the other. Build on the existing seat backfill.
- **Out of scope:** Special enemy powers, story, rewards.
- **Verification:** Tests for people joining and leaving, no human placed on the AI side, the mode shown in the game list, and one real session.

#### MA-037 Weekly challenge (done, needs a person)

- **Pillar / layer / effort:** P8 / presentation / M
- **Depends on:** MA-033
- **Good for:** developer, design by veteran + Claude Code
- **Scope:** One fixed map seed, settings and goal, played locally with a result screen.
- **Out of scope:** Online leaderboard, prizes.
- **Verification:** The same challenge file gives the same map and start on two computers.

#### MA-038 Delay and loss comparison (done, needs a person)

- **Pillar / layer / effort:** P9 / infra / M
- **Depends on:** none
- **Good for:** developer, blind review by veteran + Claude Code
- **Scope:** Compare remote ship movement with the smoother timeline on and off, under several fixed delay and loss settings.
- **Out of scope:** Changing hit rules.
- **Verification:** Position error for each setting and a blind preference from at least three pilots, then a recommendation for the flag.

#### MA-039 Record and rewatch my match (done)

- **Pillar / layer / effort:** P9 / presentation / M
- **Depends on:** none
- **Good for:** developer
- **Scope:** Menu entries to record one's own match and play it back with pause and the director camera. Show a clear message for files from another version.
- **Out of scope:** Rewind, sharing, server-side recording.
- **Verification:** Record and replay a full local match. Truncated or foreign files are refused safely. Whether chat is included is stated on screen.

#### MA-040 Rule for fair spectating

- **Pillar / layer / effort:** P9 / ruleset / S
- **Depends on:** decision D6
- **Good for:** veteran + Claude Code, designer, developer
- **Scope:** A one-page decision: who may watch, from which side, with what delay, and what fog applies.
- **Out of scope:** Code.
- **Verification:** Agreed by Domingo and at least two veterans. It covers a spectator talking to a player.

#### MA-041 Implausible movement report (done)

- **Pillar / layer / effort:** P9 / infra / M
- **Depends on:** none
- **Good for:** developer
- **Scope:** Count position corrections per player and log unusual patterns for the operator.
- **Out of scope:** Kicks, bans, client scanning.
- **Verification:** Normal, laggy and deliberately false movement are told apart in tests. A 200v200 run shows no meaningful added cost.

### Phase 4: The Modern ruleset

#### MA-042 Ruleset name and handshake (done)

- **Pillar / layer / effort:** P6 / ruleset / L
- **Depends on:** decisions D3 and D5
- **Good for:** developer
- **Scope:** A ruleset name and version set by the host, shown in the game list and before joining. The first one, `modern-0`, changes nothing. Clients and servers that do not know a name refuse it clearly.
- **Out of scope:** Any gameplay change, any menu for editing rules.
- **Verification:** With no ruleset, traffic is identical byte for byte. Tests for known, unknown and older versions.

#### MA-043 Hit-location log (done)

- **Pillar / layer / effort:** P6 / infra / M
- **Depends on:** none
- **Good for:** developer
- **Scope:** On the server, keep the convex part index of hits that reach the hull, and write it to a developer log.
- **Out of scope:** HUD messages, wire fields, any effect on damage.
- **Verification:** Damage results are identical with the log on and off. Hits on an active shield are reported as "shield", never as a part.

#### MA-044 Map hull parts to names for three ships ★ (done)

- **Pillar / layer / effort:** P6 / ruleset / S
- **Depends on:** MA-043
- **Good for:** veteran + Claude Code
- **Scope:** For one fighter, one bomber and one capital ship, name each collision part: engine, weapon, body or unknown.
- **Out of scope:** Deciding damage values.
- **Verification:** Two people map the same ship separately, and differences are resolved or marked unknown.

#### MA-045 Two-part damage prototype (partly)

- **Pillar / layer / effort:** P6 / ruleset / L
- **Depends on:** MA-042, MA-043, MA-044
- **Good for:** developer, rules by veteran + Claude Code
- **Status:** Rules (`docs/PART_DAMAGE_RULES.md`), server, message and the client's flight and fire are done (MA045A, `docs/reports/PART_DAMAGE_MA045A.md`). The display in both HUD styles and the bots' reaction are open (MA045B).
- **Scope:** In `modern-1`, engines lose thrust and one weapon mount can go offline. Hull damage and death stay native. Repair rules are written down before coding. Skirmish only.
- **Out of scope:** Sensors, shield generator, cockpit, public servers.
- **Verification:** Without the ruleset, all damage tests are unchanged. With it, both HUD styles show the same part state, bots react to it, and repair works.

#### MA-046 Judge the prototype

- **Pillar / layer / effort:** P6 / ruleset / M
- **Depends on:** MA-045
- **Good for:** veteran + Claude Code, developer
- **Scope:** Run a batch of bot skirmishes with sides swapped, a two-match 200v200 A/B, and veteran sessions.
- **Out of scope:** Tuning during the test.
- **Verification:** A report on time to kill by ship class, match length, repair use and server cost, and a decision: continue, change or drop.

### Phase 5: Made by the community

#### MA-047 Local look packs (done)

- **Pillar / layer / effort:** P10 / presentation / M
- **Depends on:** MA-020
- **Good for:** developer
- **Scope:** A pack is a folder with a manifest: name, version, author, licence. The client lists packs and turns them on or off. Only models, textures and sounds are accepted.
- **Out of scope:** Downloads, collision files, core data, scripts.
- **Verification:** A pack containing a forbidden file is refused with a reason. Turning a pack off restores the previous look.

#### MA-048 Load a skin definition from a folder ★ (done)

- **Pillar / layer / effort:** P10 / presentation / S
- **Depends on:** none
- **Good for:** developer
- **Scope:** Call the existing `HudSkinCatalog.TryAdd` for definition files in the player's folder, and report invalid ones. First confirm which fields a definition can change.
- **Out of scope:** New renderers, skin sharing.
- **Verification:** A valid file is accepted, a broken one is refused with its reason, and built-in skins cannot be replaced.

#### MA-049 Core checker (done)

- **Pillar / layer / effort:** P10 / infra / M
- **Depends on:** none
- **Good for:** developer, messages by veteran + Claude Code
- **Scope:** Check a text core for missing references, impossible values and unknown fields, and explain each problem in plain words.
- **Out of scope:** Judging balance.
- **Verification:** All shipped cores pass. A set of deliberately broken cores gives the expected message.

#### MA-050 Core compare (done)

- **Pillar / layer / effort:** P10 / infra / S
- **Depends on:** none
- **Good for:** developer
- **Scope:** List what changed between two cores by item name, old value and new value.
- **Out of scope:** Merging.
- **Verification:** Comparing a core with itself shows nothing. One known edit shows exactly one row.

#### MA-051 How to edit a core, step by step ★ (done, needs a person)

- **Pillar / layer / effort:** P10 / infra / S
- **Depends on:** none
- **Good for:** veteran + Claude Code
- **Scope:** A guide that changes one value with `core2txt`, runs it in a skirmish and restores the original.
- **Out of scope:** Balance advice.
- **Verification:** A second person follows it without help.

#### MA-052 Map viewer (done)

- **Pillar / layer / effort:** P10 / infra / M
- **Depends on:** none
- **Good for:** developer
- **Scope:** Open a map file and show sectors, links, bases and asteroids.
- **Out of scope:** Editing.
- **Verification:** Object counts match what the server loads for all shipped maps.

#### MA-053 Match history

- **Pillar / layer / effort:** P11 / presentation / M
- **Depends on:** decision D7
- **Good for:** developer
- **Scope:** Show a player their recent stored matches on the profile page, and in the desktop career screen.
- **Out of scope:** New statistics, other people's private data.
- **Verification:** Access tests, an empty state, paging, and correct handling of removed accounts.

#### MA-054 Event announcement hook ★

- **Pillar / layer / effort:** P11 / infra / S
- **Depends on:** none
- **Good for:** developer
- **Scope:** When an event is published, send a short message to an optional address set by the operator. Off by default. Update `docker-compose.yml` for the new setting.
- **Out of scope:** Chat bridging, account linking.
- **Verification:** Tested against a local receiver. A failed send never delays the lobby, and the address never appears in logs.

## 6. Contributor kit (outline only)

**Public `CLAUDE.md`**

- What the project is, in five lines, and the two layers: presentation and ruleset.
- A pointer to `AGENTS.md` for technical rules and to `GLOSSARY.md` for finding things. No copied rules.
- How to work: read the issue, stay inside its scope, cite native lines, stop and ask when a rule would change.
- What Claude must never do: change rules silently, flip a default, commit art without a licence, include private paths or secrets.
- How to report: what changed, what was tested, what was not tested.

**`CONTRIBUTING.md`**

- Three routes with one example each: "I know the game", "I write code", "I make art".
- Setup for each route. The first route should need the smallest possible setup.
- Where artwork comes from, and what works without it.
- The path of a change: issue, flag, proof, review, approval, default.
- Parity work, kept from today's file.
- How to claim, pause or hand back a task, and what "reserved" means.
- Art rules: author, licence, source files, tools used including AI tools.

**Issue templates**

- *Bug*: version, client, steps, expected, actual, map and seed.
- *Parity difference*: what native does, how you know, what the port does.
- *Playtest report*: setup, moments with times, what felt wrong, what felt right.
- *Task proposal*: the fields used in section 5.

**First starter issues**

The tasks marked ★ that are not done. Open these four first, because they need no other task and suit different people:

| Task | Suits |
|---|---|
| MA-011 Plain-language wording for parts and tech | Veteran |
| MA-023 Is low hull readable in both looks? | Veteran |
| MA-035 Watch bots and describe what looks wrong | Veteran |
| MA-054 Event announcement hook | Developer |

## 7. Risks

| Risk | What could happen | How the plan limits it |
|---|---|---|
| Balance | Part damage shortens the life of bombers and capital ships, and lowers the value of nanites | Two parts only, skirmish only, native hull and death, and a real option to drop it |
| Weak evidence | Two 200v200 matches show stability and cost. They cannot prove balance | Add swapped-side bot batches and veteran sessions. Never judge factions from bot wins alone |
| Scope creep | Cockpits per class, a six-part damage model, a campaign, a map editor | These are marked "not planned" until a smaller version is approved |
| Community split | Classic and Modern players stop meeting | Looks share every match. Rulesets are few, named and visible. Native stays the default |
| Unfair looks | A canopy, wear texture or light reveals or hides a ship | Equal-looks rule, the audit in MA-024, contact protection in MA-027 |
| Performance at 200v200 | Two art sets, sky light or cockpit displays slow large battles | Each task reports the worst frame as well as the average. Flags stay off until measured |
| Old clients and servers | A ruleset or wire change reaches a client or server that does not know it | Versioned handshake; unknown rulesets are refused (MA-042) |
| Art licensing | A contribution or AI-made asset has unclear rights | Author, licence and source required before review. Remodel and HD art keep their credits |
| Reviewer time | Many contributors, few people who can approve | Small tasks, a limit on open tasks per person, veterans reviewing game feel |
| Private details in public | Old reports and new contributions contain local paths | Cleaned in MA-005. The publish guard and a test keep it that way |

**Licensing status.** The code is MIT, and `NOTICE` covers the original Microsoft and FreeAllegiance material. Some sky images require attribution under CC BY 4.0. The HD textures are derived from the original art by an upscaling tool. The remodel pack is a separate repository under the MIT licence, and its `NOTICE` lists the original artwork and the tools used.

## 8. Decisions

D1, D2, D4 and D5 are decided. D10 was overtaken by events. The others are open, with a recommendation.

| # | Decision | Recommendation |
|---|---|---|
| D1 | Publish this plan as it is, or a shorter version? | **Decided 2026-12-23:** publish the full plan |
| D2 | Cockpit first, or VR HUD first? And should the native eye position return? | **Decided 2026-12-23:** the VR HUD (MA-030) comes before the cockpit. The native eye position is offered behind a flag (MA-029) |
| D3 | What is the ruleset called, and who decides its content? | "Modern". Domingo decides, with a written opinion from at least two veterans for each rule |
| D4 | Do port-made lessons sit beside the native missions? | **Decided 2026-12-23:** yes. First Flight sits above the native list with a "new" label. The native list is unchanged |
| D5 | Does ruleset work wait for anything server-side? | **Decided:** no. The C# server is the only server. Ruleset work waits only for its own gates: skirmish prototype, 200v200 A/B and veteran verdict |
| D6 | Who may spectate online? | Start with replays. For live viewing, lock spectators to one side's view with that side's fog. Allow a full view only with a delay |
| D7 | Is match history public? | Visible to the player first. Public display is a separate choice each player makes |
| D8 | Which music and art licences are accepted? | MIT, CC0 and CC BY 4.0. Refuse non-commercial and unclear terms |
| D9 | When does part damage start? | After Phase 1. The hit-location log (MA-043) may start earlier, because it changes nothing |
| D10 | Does DW1 (wear on remodels) stay parked? | **Overtaken:** wear on remodels was merged on 2026-12-22 and follows the same ten steps as the smoke. MA-023 still checks that both looks read equally |
| D11 | Should reconnect be on by default? | Decide from MA-017. If the A/B is clean, turn it on for dedicated servers |
| D12 | Is Quest online play a goal? | Not yet. Decide after MA-032 shows whether it works and how fast it runs |

## 9. Not verified

- Anything that needs a headset, a Quest, a large test machine or real players.
- The remodel pack, which is outside this repository.
- Artwork counts quoted by the reports, and the default key map, which ships with the art.
- Performance numbers, which come from the cited reports.

## 10. Visual targets added after review

| Target | Status |
|---|---|
| Mining bolt from miner to rock, as native draws it (`Allegiance/src/WinTrek/WinTrek.cpp:8011`) | Done |
| Enhanced mining beam: a glowing core, a hot nozzle and warm light on the hull and the rock. Needs local lights in the PBR path, which fits with MA-025 | Not started. Behind a flag |
| Asteroid remodels: cratered, warm and crystal-studded rock | In progress. Each type must stay as recognisable as native, because players pick rocks by look |
| Explosions with sparks, smoke and debris | Done. Off by default until a 200v200 shows the cost |
