# PLAN_TEXT_PL2.md — what changed in the plan text, and the proof

Date: 2026-12-24. Documents only. The only file changed is `docs/plans/MODERN_ALLEGIANCE_PLAN.md`.
No build, no tests (the brief says none are needed). `python3 tools/check-glossary-links.py` passes
(2312 distinct paths). No commits, no pushes.

## 1. Section 1, "What is missing" — rewritten

The five points now say what is still missing today. Proof for each new claim:

1. **The first hour.** Quick play is built (`src/Allegiance.ClientCore.Game/Game1.QuickPlay.cs:25`,
   `DESKTOP_QUICK_PLAY_MA007.md`); First Flight is built (`src/Allegiance.ClientCore/Training/FirstFlight.cs:14`,
   `FIRST_FLIGHT_MA008.md`). Nothing connects training to a live online match: no such code or report was found.
   MA-009 (five playtest reports) and MA-017 (reconnect A/B) are Open in `PLAN_STATUS_PL1.md`.
2. **A visible choice of look.** Live swap: `LIVE_LOOK_SWITCH_MA020.md` (Alt+L, graphics menu row), caches keyed
   by look at `src/Allegiance.ClientCore.Game/Rendering/NativeShipRenderer.cs:69-74`. Hangar comparison:
   `HANGAR_COMPARE_MA022.md`. Still open: sky light (no flag found in `VisualFlags.cs`; MA-025), music
   (`src/Allegiance.ClientCore.Game/Audio/PlaceholderMusicFactory.cs:14` still the music; MA-026), shadows
   (none found; `src/Allegiance.ClientCore.Game/Shaders/NativePbr.fx:114-118` is a two-colour sheen only).
3. **Watching.** Record and rewatch: `RECORD_AND_REWATCH_MA039.md`,
   `src/Allegiance.ClientCore.Game/Game1.MatchRecording.cs:7`, `Game1.Rewatch.cs:14`. Spectator seat and the
   fair-spectating rule are Open (MA-040); the replay screen still says chat is not recorded
   (`Game1.Rewatch.cs:326`), and MA-039B is the start of the "old recordings keep opening" promise.
4. **A ruleset mechanism.** Name and handshake: `RULESET_HANDSHAKE_MA042.md`,
   `src/Allegiance.Server/ServerConfig.cs:1489-1493` area and the MA-042 report; `modern-0` changes nothing.
   MA-044 is Partly and MA-045/MA-046 are Open in `PLAN_STATUS_PL1.md`.
5. **A way in for contributors.** Kept: no `ISSUE_TEMPLATE` exists anywhere (`PLAN_STATUS_PL1.md`, MA-002) and
   `CONTRIBUTING.md` still describes parity work only (MA-003).

## 2. Phases — one status line each

Each phase 0 to 5 now ends with one "Status after the review of 2026-12-24" line saying which exit criteria are
met and which are open. The criteria themselves are unchanged. Every met/open call comes from
`PLAN_STATUS_PL1.md` (read and checked) plus the code citations already in the plan; nothing new was measured.

## 3. P7 gap and recommended direction — corrected where false

- "Ship meshes cannot be swapped live" was no longer true (MA-019 to MA-022 are done). The gap bullet now says
  ships swap live since MA-020, cites the per-look caches (`NativeShipRenderer.cs:69-74`) and the switch
  (`LIVE_LOOK_SWITCH_MA020.md`), and keeps the true part: the classic art folder is still fixed at launch
  (`src/Allegiance.ClientCore.Game/Assets/AssetSources.cs:31`) and the second look comes from the remodel pack
  (`TWO_ART_SOURCES_MA019.md`).
- The P7 "Recommended direction" now says the switch, setting and hangar comparison are done and sky light comes
  next. The order is unchanged. I did **not** touch the P7 options table (it still lists the done options as
  options); see "Not sure" below.

## 4. Corrected references

Every `file:line` in the plan was opened and checked against its sentence. All native `Allegiance/src/...`
citations could not be checked: the FreeAllegiance tree is not in this checkout and not on this machine (see
"Not checked"). All in-repo paths named without a line exist.

| Old | New | Why |
|---|---|---|
| `README.md:147` | `README.md:142` | line 147 is blank; 142 carries the 98.20 % figure |
| `Rendering/HudSettings.cs:70` | `:83` | line 70 is a Jet palette hook; `ColorBlindSafe` is at 83 |
| `Rendering/ModernHudRenderer.cs:168` (P2 and MA-012 scope) | `:184` (both) | 168 measures an "ARMOR" string; 184 passes `ColorBlindSafe` to the radar |
| `Pages/Menu.Online.cs:278` | `:287` | 278 is a decoder hook; `EnableAutoReconnect()` is at 287 |
| `Game1.Session.cs:1316` | `:1347` | 1316 is an unrelated comment; the desktop opt-in call is at 1347 |
| `Game1.Rendering.cs:114` | `:115` | 114 is a brace; the `DamageFrameCount` call is at 115 |
| `Game1.GpuBudget.cs:364-365` | `:414-415` | 364-365 is the joystick-indicator comment; the HD/PBR menu toggles are cases 5 and 10 at 414-415 |
| `Game1.GpuBudget.cs:315` | `:312-317` | 315 alone shows only the panel height; 312-317 covers the row list and the keyboard update |
| `Allegiance.ClientCore.Game.Browser.csproj:62` | `:66` | 62 lists a LAN screen file; the Training compile item is at 66 |
| `Game.Browser/Game1.Flight.cs:884-932` | `:884-930` | the file has 930 lines; 884-930 is the HUD composition that bypasses the registry |
| `Server/ServerConfig.cs:1494` | `:1489-1493` | 1494 is blank; the reconnect grace default is documented at 1489-1493 |
| `Rendering/VisualFlags.cs:158` (rule 2) | `:62-66` | 158 is inside the engine-glow doc, and that flag is default ON; 62-66 is the flag-table doc |
| `Rendering/VisualFlags.cs:158-260` (P7) | `:62-66` | the range did not cover the table; the table doc names it |
| `VisualFlags.cs:189` (HDR on by default) | `:251-255` | 189 is ejecta code; the HDR entry with `DefaultOn: true` is at 251-255 |
| `VisualFlags.cs:196-246` (ACES, palette, aleph, trails off) | `:258-312` | 196-246 covers asteroids and cockpit keys; the four named entries are at 258-312 |
| `VisualFlags.cs:167` (remote timeline off) | `:229-233` | 167 is an engine-glow doc; the timeline entry (no `DefaultOn`) is at 229-233 |
| `Rendering/CockpitCamera.cs:43` | `:44` | the `forwardOffset = 14f` parameter is on line 44 |
| `Rendering/HudModel.cs:503` | `:353` | 503 is a closing brace inside a helper; the `HudModel` class starts at 353 |
| `Rendering/InputActionCatalog.cs:430` | `:8` | 430 is one command entry; line 8 is the "catalogue of every rebindable command" doc |
| `Lobby/ServerRegistry.cs:54` | `:56` | 54 is a size constant; the in-memory dictionary is at 56 |
| `SinglePlayer/SkirmishOptions.cs:116-129` | `:131-142` | the size switch (`TeamSizeOf`) is at 131-142 |
| `SkirmishOptions.cs:137-143` | `:149-155` | the accuracy/reaction/aggression `Knobs` switch is at 149-155 |
| `Game1.VrInput.cs:124` | `Game1.VrInput.cs:11-17` and `Game1.Vr.cs:37` | 124 reads a mouse state; touch-controller flight is the VrInput slice doc, seated recentre is `RecenterVr()` at Vr.cs:37 |
| `docs/GUIDE.md:590` | `:679-687` | 590 is about faction pathfinding; the `mdl-to-glb` import/export workflow is at 679-687 |
| `Sim/Ship.cs:5730` | `:5742` | 5730 is inside the doc comment; `ReceiveDamage` is at 5742 |
| `Sim/Ship.cs:6107` | `:6151-6154` | 6107 starts the shield-damage doc; the "shape switch ... skipped" comment is at 6151-6154 |
| `Server.Lifecycle.cs:1272` | `:878-884` | 1272 is a map-seed comment; the server's `.cvh` collision loading is at 878-884 |
| `Rendering/NativeShipRenderer.cs:57-62` | removed with the sentence it proved | the sentence was false (see section 3); replaced by the per-look cache cite `:69-74` |

Citations checked and left unchanged (examples): `docs/PERFORMANCE.md:71`, `docs/PUBLIC_PERPETUAL_BATTLE.md:47`,
`BOT_REVIEW_R1.md:11-21` and `:13`, `CIV_BALANCE_P999.md:13-22`, `COCKPIT_3D_P1044.md:163-172`, `:184-191`,
`:276-280`, `FS2OPEN_STUDY_P978.md:108`, `VisualFlags.cs:206,210`, `RadarBracketRenderer.cs:407`,
`Game1.Benchmark.cs:252`, `Game1.Rewatch.cs:14` and `:326`, `Server.Dispatch.cs:2676-2738` (the 20 m tolerance
is commented at 2687 and 2709), `SkirmishOptions.cs:5-7`, `Game1.Vr.cs:71`, `Game1.VrHud.cs:222-226` and
`:382-470`, `Game1.VrComfort.cs:43`, `DamageDebrisTracker.cs:56-64`, `ProjectileHullHit.cs:44-59` (no part
field in the layout), `HullWeaponPositions.cs:41-53` (`FrameName` at 52), all `src/Allegiance.Lobby` endpoint
ranges, `Game1.Session.cs:531`, `LobbyGameSort.cs:238-281`, `SquadEndpoints.cs:26-87`, `ChatEndpoints.cs:30-63`
(the mute route is at 54), and the rest of the in-repo list.

## 5. Summary counts — checked, unchanged

"Finished since the plan was written" lists 8 + 23 = 31 tasks. The section 5 table marks exactly those 31 Done
(plus MA-036 and MA-044 as partly, which the summary names). The star count holds: 15 ★ tasks, 8 of them Done
(MA-004, MA-006, MA-012, MA-014, MA-015, MA-024, MA-048, MA-051). No change needed.

## 6. What I am not sure about

- **Native citations.** About 30 `Allegiance/src/...:line` citations (and the shorthand `asteroidigc.cpp:41-45`)
  were not checked: the FreeAllegiance tree is not in this checkout. They may have drifted like the C# ones did.
- **P7 options table.** It still lists "Live classic/remodel switch", "Saved look setting" and "Hangar
  comparison" as options to do. I left it because it reads as a direction list, not a status claim, and the brief
  said not to change scopes or priorities. The Recommended direction line next to it now says they are done.
- **P4 "Gap" wording.** "no hull's own eye point is read (MA-029 is open)" — confirmed by
  `CockpitInteriorMesh.cs:26` via `PLAN_STATUS_PL1.md`, not re-measured.
- **Phase status lines** rely on `PLAN_STATUS_PL1.md` for task states; I did not re-open every task report.
- **MA-001** is not marked Done in the section 5 table, and the summary does not list it. `PLAN_STATUS_PL1.md`
  calls it "Done, needs a person: the task board itself". I left both as they were because the brief said the
  counts must match the table, and they do.

## 7. Other finds, one line each

- `Game1.Rewatch.cs:14` and `asteroidigc.cpp:41-45` appear as shorthand (no directory); the first resolves to
  `src/Allegiance.ClientCore.Game/Game1.Rewatch.cs:14` and checks out, the second is a native file.
- The plan's section 0 says lines were read "in this checkout"; after this pass the in-repo lines were read again
  on 2026-12-24.
- `VisualFlags.cs` holds 30 `new VisualFlag(` entries, matching the plan's "30 at the MA-024 audit".

## 8. What I did not check

- No build, no tests, no fast suite, no bot matches, no `tools/build-tools.sh`, no AOT publish (the brief).
- The native FreeAllegiance tree (not present on this machine).
- The hosting service (issues, labels, board), the remodel pack, artwork counts and every performance figure:
  quoted from reports, not measured.