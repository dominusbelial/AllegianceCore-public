# MA-048: your own HUD skins from a folder

2026-12-23. With no `skins` folder, nothing changes.

## What a player gets

- Put a small text file in a folder called `skins`, next to `player.json`, and start the game. The skin is then one more choice in
  the **HUD style** row (Ctrl+F6) and in the Shift+F12 cycle, after the built-in ones.
- A skin takes the Classic or the Modern HUD and gives it five colours and a name.
- A bad file is skipped, and the rest still load. The HUD style row says that something is wrong and, when selected, lists each
  file with its reason. The log has the same lines.
- If the skin used last time is gone, the game uses Modern. It says so in the first seconds of flight, on the options screen and
  in the log.
- Guide: [`docs/HUD_SKINS.md`](docs/HUD_SKINS.md). Example: [`docs/skins/ember.skin.json`](docs/skins/ember.skin.json).

| Picture | What it shows |
|---|---|
| [Modern](docs/reports/MA048_assets/flight-modern-1920x1080.png), [Ember](docs/reports/MA048_assets/flight-ember-1920x1080.png), [Ember, 800x480](docs/reports/MA048_assets/flight-ember-800x480.png) | The example on Modern |
| [Classic](docs/reports/MA048_assets/flight-classic-1920x1080.png), [test skin](docs/reports/MA048_assets/flight-frost-1920x1080.png), [test skin, 800x480](docs/reports/MA048_assets/flight-frost-800x480.png) | A Classic skin in loud colours, to show how little it reaches |
| [Options](docs/reports/MA048_assets/options-selected-1920x1080.png), [Options, 800x480](docs/reports/MA048_assets/options-selected-800x480.png) | Three refused files and a missing skin |

## What a definition could really change

Before this task, almost nothing:

| Field | Effect before | Now, in a player's file |
|---|---|---|
| `Name` | Text in the HUD style row and the switch message | Same |
| `Palette` | Read by the Jet skin only | Colours Classic and Modern too |
| `Defaults.SelectionBracket`, `Defaults.RadarDeclutter` | Checked, then read by nothing. The style decided | Used, unless the player set the option |
| `Defaults.Level` | Checked, then read by nothing | Refused: it is the player's own option |
| `Id`, `Schema`, `Version` | Identity only | Same |
| `Variant` | Jet's amber colours | Refused |

**That was too little to be useful.** The plan is also wrong that calling `TryAdd` is enough: it *replaced* built-in skins, and the list
of choices never looked at what it added.

**The extension built** is one new field, `Base` (`classic` or `modern`), which says whose drawing code to use, plus the palette on
those two. There is no new renderer. `Jet` is not allowed as a base while it is behind its switch.

## A skin may not show more than Classic

**Changed at review:** Domingo decided on 2026-12-23 that a Modern skin shows everything Modern shows, because any player can choose
Modern. The three extras below are therefore shown. The pictures of Ember at 1920x1080 were made before that.

| What could show more | What happens |
|---|---|
| `Defaults.SelectionBracket: true`, the 3-D box with the target's hull, shield and closing speed. Native marks the target on the radar contact only (`Allegiance/src/WinTrek/radarimage.cpp:307-319,352`) | The file is refused |
| `Base: "modern"`: Modern shows the target's time to intercept, a hit-confirmation mark and percentages in the player's gauges. Our Classic shows none of them | Allowed, and shown (see above) |
| `Defaults.RadarDeclutter: false` | Allowed: it shows the labels Classic shows |
| `Defaults.Level` | Refused. No level shows more than Classic |
| Colours | Allowed. Team, gauge and radar colours cannot be changed |

I found the three Modern extras by comparing which values each HUD reads, and by eye in the captures. The player's own options still work
with a skin: someone who turned the 3-D box on keeps it, as in Classic.

## Choices

- **Limits:** 32 files, 16 KB each. `*.json` directly in the folder; links are refused and sub-folders ignored. No field is a path.
- **Numbers:** no field takes one, and a number is refused everywhere. Colours must be exactly `#RRGGBB`.
- **Unknown or repeated fields are errors**, so a spelling mistake is not silently ignored.
- **Names are protected as well as ids**, because the options row shows only the name. Among a player's own files, the first by
  file name wins.
- **`TryAdd` no longer replaces built-in skins.** One old test expected that, and I changed it
  (`JetSkinScaffoldTests.A_bad_palette_colour_rejects_the_whole_definition_and_keeps_the_prior_skin`).
- **A missing skin is forgotten:** the game saves Modern at that start. A player who restores the file must choose it again.
- **VR:** one check now asks which HUD draws, not which skin is chosen, so that a Classic skin keeps Classic's VR layout. Not tried in VR.
- The browser client does not read the folder.

## Gate

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | All 246 built |
| New tests, 3 times alone | 55 of 55 each time |
| Real window, 1920x1080 and 800x480 (`tools/ma048-skin-proof`) | All checks pass |
| One Fast suite | **FAIL**: 19,303 tests, 5 failed, 9 not run, 21 over the time limit |

All five failures are already in `docs/TEST_FLAKES.md`:

- `P1091HudOverlapTests` at 1920, Classic and Modern. The image hashes are the ones recorded before this task, so both HUDs draw that
  scene exactly as before. It was not repeated alone.
- `P1042ScreenBoundaryTests.Jet_screen_draw_allocates_nothing_per_frame`, `DeadLatchRespawnLiveTests.Remote_client_sees_victim_again...`
  and `ChaffTests.Live_firing_mounted_mine_launcher...`. Each passed 3 of 3 alone.

The 21 slow tests are in the bot and core projects, none in the HUD's. The machine was busy with other work (load up to 71 earlier in
the session).

## What still needs a person

1. ~~Is the Modern rule right?~~ Decided, see above.
2. **Classic skins change little**: labels, speed and a few lines. Most of Classic is original pictures. Is that worth offering?
3. **Look at Ember** on a real screen. The captures use software graphics, and I chose the colours.
4. **Windows and macOS** were not run. The folder names in the guide come from how .NET places settings there.
5. **The plan's status** for MA-048 is unchanged; mark it done when this is merged.
