# MA012 — Colour-blind option in the Classic HUD (Modern Allegiance MA-012)

Base: `40630705c` (the commit this worktree was cut at; branch `pi/MA012`).
Changes left uncommitted in the working tree for the dispatcher.

## What the task was

The Modern HUD honours `HudSettings.ColorBlindSafe` (the graphics-options panel's
"Colour-blind safe palette" row, `src/Allegiance.ClientCore.Game/Game1.GpuBudget.cs:316`):
its radar passed the flag at `src/Allegiance.ClientCore.Game/Rendering/ModernHudRenderer.cs:168`
(`_radar.Draw(model, viewport, _settings.ColorBlindSafe)`), and its gauges, target
bracket, target pane and console text mapped side hues through `HudPalette`.
The Classic HUD ignored the option entirely: Classic's radar delegate, its ship
side tags and its selection bracket all drew native side hues regardless. MA012
routes Classic's **radar contacts, target box and ship side tags** through the same
setting and the same `HudPalette` Modern uses, with the option default OFF =
today's look, pixel-identical.

## The Classic draw paths (found and cited)

| Path | Pre-MA012 (Classic) | Now |
|---|---|---|
| Radar contacts (brackets, edge pips, native-icon pass) | `Game1.GpuBudget.cs:43` delegate `model => _radarRenderer.Draw(model, GraphicsDevice.Viewport)` — the `colorBlindSafe` parameter of `RadarBracketRenderer.Draw` (`Rendering/RadarBracketRenderer.cs:296`) stayed at its `false` default | `Game1.GpuBudget.cs:46` passes `_hudSettings.ColorBlindSafe`; the three inline mappings in `RadarBracketRenderer` (`Draw` :328, `DrawEdgeDot` :365, `DrawNativeIcons` :580) now share one pure function, `RadarBracketRenderer.SideColour` (:407) |
| Ship side tags (in-world chevron, P372) | `Game1.TargetHudDrawing.cs:27` `if (modern && _hudSettings.ColorBlindSafe)` — the `modern` gate kept Classic on native side colours | gate dropped (`Game1.TargetHudDrawing.cs:30`); both styles map through `HudPalette.Side` |
| Target box (P345/P376 selection bracket) | `HudRenderer.DrawTargetSelectionBracket` (`Rendering/HudRenderer.cs:2771` pre-change): `v.SideColor ?? TargetSelectionStyle.ColorFor(...)` — no flag at all | `HudRenderer.ColorBlindSafe` (new per-frame property, :130) feeds `HudPalette.SelectionBracket` (:2771), the same function the Modern bracket now calls (`Rendering/ModernHudRenderer.cs:412`, palette function :836) |
| Flag plumbing | none for Classic | `HudDrawFrame.ColorBlindSafe` (`Rendering/Skins/IHudSkinRenderer.cs:25`, default `false`), set per frame by `Game1.Rendering.cs:2437` from `_hudSettings.ColorBlindSafe`, applied by `HudSkinRenderer.Draw`/`ApplyTargetPresentation` (`Rendering/Skins/HudSkinRenderer.cs:34,47`) — the same P805b live-value pattern as `SelectionBracket` |

Side-colour rule being re-routed (not changed): a side-bearing contact/bracket/tag
is coloured by its real side hue — native `pside->GetColor()`,
`Allegiance/src/.../radarimage.cpp:682-685` as cited by the port's own
`RadarBracketRenderer.ContactColour` docs; side-less targets (station/asteroid/warp)
keep the P376 friend/foe/neutral `TargetSelectionStyle` tone. Native Allegiance has
**no** colour-blind option of any kind (it is a port extension, `HudSettings.cs:70`);
MA012 only extends the existing port extension to the Classic skin. The safe palette
itself (`HudPalette`: safe side hues + friend/foe/neutral relationship tones) is
unchanged — no new palettes, per scope.

Deliberately untouched (scope): the Jet skin (it draws its own radar and never calls
the shared delegate), the browser/VR heads (they never wired `ColorBlindSafe`, in any
style, before or after), the Classic target-pane/console side text (not in the brief's
enumerated list; Modern routes those, Classic keeps native — noted here so the
asymmetry is explicit), and every other Classic pixel.

## Files changed

- `src/Allegiance.ClientCore.Game/Rendering/ModernHudRenderer.cs` — new pure
  `HudPalette.SelectionBracket(colorBlindSafe, sideColor, enemy, unflagged)` (:836);
  Modern's bracket refactored onto it (:412), behaviour identical.
- `src/Allegiance.ClientCore.Game/Rendering/HudRenderer.cs` — new per-frame
  `ColorBlindSafe` property (:130); Classic bracket routed through the shared
  function (:2771).
- `src/Allegiance.ClientCore.Game/Rendering/RadarBracketRenderer.cs` — new pure
  `SideColour(sideColor, colorBlindSafe)` (:407) replacing the three duplicated
  inline mappings (:328, :365, :580).
- `src/Allegiance.ClientCore.Game/Game1.GpuBudget.cs:46` — Classic radar delegate
  passes the flag.
- `src/Allegiance.ClientCore.Game/Game1.TargetHudDrawing.cs:30` — ship-tag safe
  palette no longer gated on `modern`.
- `src/Allegiance.ClientCore.Game/Rendering/Skins/IHudSkinRenderer.cs:25`,
  `.../Skins/HudSkinRenderer.cs:34,47`, `.../Game1.Rendering.cs:2437` — per-frame
  flag plumbing.
- `tests/Allegiance.ClientCore.MonoGame.Tests/ClassicColorBlindMa012Tests.cs` — new
  (5 tests); `tests/Allegiance.ClientCore.MonoGame.Tests/P804ClientLeadTests.cs:455`
  — the source-wiring assertion updated to the new delegate line (it pinned the
  pre-MA012 text verbatim; it failed first, then passed 3× after the update).
- `GLOSSARY.md` — "Colour-blind safe palette (MA012)" entry (`tools/check-glossary-links.py`
  OK, 2019 paths).
- `tools/ma012-classic-colorblind-proof/` — new deterministic proof tool (see below).

## Verification

### Unit tests

`tests/Allegiance.ClientCore.MonoGame.Tests/ClassicColorBlindMa012Tests.cs` (5 tests,
run 3× alone: **5/5 passed ×3**):

- OFF: for all six native side hues the radar contact colour is exactly today's real
  side colour (and the six stay six distinct hues); for the bracket, OFF returns the
  caller's pre-MA012 pick untouched (side colour, else `TargetSelectionStyle.ColorFor`
  friend/foe/neutral), engaged or not.
- ON: every side maps through `HudPalette.Side` to the pinned safe hue
  ((86,180,233), (230,159,0), (0,158,115), (240,228,66), (204,121,167), (0,114,178));
  side-less targets map to the friend/foe/neutral tones (255,179,71) / (86,180,233) /
  (224,231,235) — i.e. exactly Modern's safe palette.
- The skin adapter applies the flag per frame and defaults OFF (the browser head's
  three-arg call and `HudDrawFrame`'s default keep today's colours).

Affected existing tests, 3× alone: `ClassicColorBlindMa012Tests` +
`RadarBracketSideColorTests` + `ModernHudTests` + `P1125TargetTests` +
`P804ClientLeadTests` = **78 passed / 1 skipped (Gpu trait) ×3**.

### Pixel-identity vs master (option OFF)

Live flight scenes are NOT reproducible across runs on this host (two identical-config
live runs differ by ~10k pixels: tick phase moves the own ship and every projected
contact), so a cross-run live diff cannot be 0 by construction. The identity proof is
therefore deterministic: `tools/ma012-classic-colorblind-proof/` renders the REAL
`HudRenderer` (Classic) and `ModernHudRenderer` through the real production draw path
— including the Classic radar-contact pass and the ship-tag pass mapped exactly as
`Game1` maps them — into a real windowed graphics target (software GL), from one fixed
fixture frame (no wall clock, no world tick): friendly/foe/side-less contacts, a
selected enemy target, a target pane.

The same tool was built against clean master in a throwaway `git worktree` at the base
commit (master renders the OFF state only — the option does not exist pre-MA012) and
against this tree; PNGs decoded and diffed pixel-by-pixel:

| pair | changed pixels |
|---|---|
| master `classic-off` vs branch `classic-off` | **0** (sha256 prefixes identical: `412B80F045A002EF`) |
| master `modern-off` vs branch `modern-off` | **0** (`7D7081E0A1851DB4`) |

So with the option OFF both styles are byte-identical to master, Classic included.

### Screenshots (real window, software GL)

This host has no system GL/X stack, so a scratch Debian tree (Xorg 1.21.1.16 + Mesa
25.0.7 + xkbcomp, extracted with `dpkg-deb -x` under `.scratch/ma012/root`, driven by
a small scratch-only `LD_PRELOAD` path-redirect shim — not committed) provides
`DISPLAY=:98` with GLX + `swrast` software rendering. Everything below is a real
presented backbuffer: the fixture renders above, and three real client runs
(`scripts`-free direct launch against a local server on a generated `Brawl` map,
`SDL`/X11 on `:98`, `LIBGL_ALWAYS_SOFTWARE=1`, one enemy `spawn_bot` idle in the
player's sector via the MCP driver, `--auto-launch --auto-target enemy`,
`ALLEGIANCE_HUD_SETTINGS` per config):

- `.scratch/ma012/live/classic-off/proof_t014.0_sResnik_ccockpit.png` — Classic, option OFF.
- `.scratch/ma012/live/classic-on/proof_t014.0_sResnik_ccockpit.png` — Classic, option ON.
- `.scratch/ma012/live/modern-on/proof_t014.0_sResnik_ccockpit.png` — Modern, option ON.
- Fixture pairs `.scratch/ma012/fixture-branch/{classic,modern}-{off,on}.png` and
  `classic-tags-{off,on}.png` — the deterministic before/after evidence.

**What changed with the option ON (Classic; Modern already did all of this):**

- Radar contact brackets / off-screen edge pips / native-icon tint: friendly side-0
  blue (0,120,255) → safe sky blue (86,180,233); enemy side-1 red (255,0,0) → safe
  orange (230,159,0); visible on the `Ship 8097` contact and its bracket in the live
  classic-on frame vs the red bracket in classic-off, and as the blue/orange pips in
  the fixture pairs.
- Target-selection box (with the player's `SelectionBracket` choice on): enemy box
  red → safe orange (230,159,0); a side-less target would take the neutral
  (224,231,235) relationship tone instead of the P376 aqua.
- Ship side-tag chevrons (P372 in-world tags): same side-hue → safe-hue mapping
  (`classic-tags-on.png` shows sky-blue friendly / orange enemy chevrons).
- Unchanged in both states: station/warp/asteroid type hues (no side), radar NAME
  label colours (native side hue in both styles, as in Modern), gauges, panes, chat.

Live frames of the two Classic runs cannot be diffed against each other or against
master (non-reproducible scene, above); the fixture diff is the identity evidence and
the live frames document the ON state in the real client.

### Light gate

- `~/.dotnet/dotnet build -c Release AllegianceCore.slnx` — **0 warnings / 0 errors**.
- `tools/build-tools.sh` — **all 222 tool projects built** (includes the new proof tool).
- New tests 3× alone: 5/5 ×3; affected set 3× alone: 78/1-skip ×3 (above).
- `python3 tools/test-tiers/runner.py --tier fast --no-build` on the final tree:
  **18,090 cases, 0 failed** (7,180 + 2,707 + 7,108 + 1,037 passed; 58 not executed =
  GPU/Live traits). The sweep is still marked FAIL solely because 9 executions
  exceeded the calibrated 10 s limit — every one a ledgered timing family in
  `docs/TEST_FLAKES.md` (P796 varied-loadout civ 25/35, P704 tech-loadout, SC2 nanite
  civ 3/25, P814b turret-carrier, P999 civ-strategy civ 5, PayloadDecode
  TreasureSet, MinerDecisionCycle idle-NPC). An earlier sweep (before the P804
  wiring-string update landed in the Debug binaries) also showed 6 reds: the P804
  wiring assertion (expected — it pins the changed source line; updated and re-run
  3× green) plus five already-ledgered sweep-load flakes
  (`P974SessionOwnershipTests.Reconnect_expiry…`/`Overall_deadline…`,
  `Transport.P974ClientConnectTests.Shutdown_during_connect…`,
  `P994GunfireBatchTests.Record_build_has_no_steady_path_allocations`,
  `MissileBroadcastTests.Directly_fired_missile_broadcasts…`,
  `P877MineDamageLiveTests.Chased_bot_wake_mine_damages_pursuer`), each re-verified
  passing 3× alone. None touches HUD/colour code.
- Publish-guard patterns (home paths, LAN addresses, personal emails, secrets) scanned
  over the working-tree diff and the new files: clean (`scripts/publish-guard.sh`
  itself checks commit ranges; there are no commits here).
- `python3 tools/check-glossary-links.py`: OK.

## Reproducing the visual proof on a GL-less host

1. Extract `xvfb`, `xserver-xorg-core`, `xserver-xorg-video-dummy`, `libgl1-mesa-dri`,
   `libegl1`, `libegl-mesa0`, `x11-xkb-utils`, `xkb-data`, `libx11-6`, `libxkbfile1`,
   `x11-utils` and their deps into a scratch prefix with `apt-get download` +
   `dpkg-deb -x` (no root needed).
2. Run `Xorg :98 -config <scratch conf with dummy driver + ModulePath>` under an
   `LD_PRELOAD` shim that redirects `/usr/share/X11/xkb`, `/usr/lib/xorg/modules` and
   `/usr/lib/x86_64-linux-gnu/dri` (and the `xkbcomp` exec) into that prefix — the
   scratch shim used here lives at `.scratch/ma012/xkbshim.c` (not committed).
3. `DISPLAY=:98 LIBGL_ALWAYS_SOFTWARE=1 ALSOFT_DRIVERS=null` then run either the
   fixture tool (`tools/ma012-classic-colorblind-proof`) or the real client with
   `ALLEGIANCE_HUD_SETTINGS` pointing at a `hud.json` such as
   `{ "Skin": "classic", "ColorBlindSafe": true, "SelectionBracket": true }`.
