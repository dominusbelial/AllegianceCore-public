# P1164 — The Crystal Lance beam

## What a player gets

With `visuals.crystalLance` on (Options → Visuals → "Crystal Lance beam", or `--visuals crystalLance=on`):

- The Crystal Lance fires a **red beam with a white-hot core**. It runs from the gun to the shot, stays attached to the
  ship while the trigger is held, and ends in a small flash.
- **One press fires one volley**, however long the key is held. A quick click is enough.
- Letting go while the beam is out cuts it loose. It flies on as a short dart.
- Every beam on screen is a real shot from the server. It leaves about half a second after the press; that is the
  weapon's own delay.

The flag is **off by default**. Stock guns look and fire the same with it on or off. With the flag off, a Lance shot is
drawn as the plain amber box, as before, and holding the key keeps firing.

## Pictures

Each strip shows **the November prototype | this version | this version in the HDR scene**, with the same camera and
frame time.

| 150 units | 600 units | 1500 units |
| --- | --- | --- |
| ![](docs/reports/P1164_assets/compare-volley-150-0083ms-800x600.png) | ![](docs/reports/P1164_assets/compare-volley-600-0317ms-800x600.png) | ![](docs/reports/P1164_assets/compare-volley-1500-0800ms-800x600.png) |

From a fighter, trigger held, then released:

![](docs/reports/P1164_assets/compare-fighter-held-0400ms-800x600.png)
![](docs/reports/P1164_assets/compare-fighter-released-0400ms-800x600.png)

In the real game window, from the cockpit:

| Modern HUD | Classic HUD |
| --- | --- |
| ![](docs/reports/P1164_assets/modern-cockpit-early-1024x640.png) | ![](docs/reports/P1164_assets/classic-cockpit-early-1920x1080.png) |

The chase view was captured too, but those pictures show the prototype hull, so they are not in the repository.

## Measured

`tools/p1164-lance-proof`, software GL, on the final code:

| Check | 1920x1080 | Small window |
| --- | --- | --- |
| Largest pixel difference from the prototype's own code (150, 600 and 1500 units, trigger held, trigger released) | **0/255** | **0/255** (800x600) |
| The same in the HDR scene, which the prototype did not have | 15/255 | 15/255 |
| Key held 2.2 s with two Lances, both HUDs, chase and cockpit | 2 shots every time, 2 runs | 2 shots every time, 2 runs (1024x640) |
| Four 50 ms clicks | 8 shots, 2 runs | 8 shots, 2 runs |
| Flag off, key held 2.2 s | 10 shots | 10 shots |
| Stock gun held 3 s, flag off and on | 30 and 30 shots | 30 and 30 shots |
| Pixels that follow the flag while about 30 stock shots are drawn | 0 | 0 |

- The 15/255 comes from the HDR scene's output curve. It was measured on the saved frames only.
- In the stock check, 7 to 46 pixels per run change by themselves, whatever the flag says. The first ones I located were
  beside the HUD gauges.
- The stock check used one gun, PE Gat Gun 3. A unit test covers the rest: no projectile in the stock core selects the beam.

## Choices

**Kept from the prototype:** colour, core, width 1.5, 5 px minimum, flash, dart and speeds. The volumetric shader change,
the short streaks on all guns and the rule for slow stock guns stayed behind.

**The one-shot press is new.** The prototype let go of the trigger when its first shot arrived, on the idea that the weapon
then disarms. Native does not work that way: an armed weapon fires when due even if the trigger is up, and only then
disarms (`Allegiance/src/Igc/weaponIGC.h:103-115`, `Allegiance/src/Igc/weaponIGC.cpp:149`, `:326-327`). A long press
therefore gave two or three volleys. Now the press is sent for 0.2 s of the weapon's 0.5 s delay, or up to 0.35 s after
slow frames.

**Extra ship updates around a press.** The server keeps one update per tick and drops the others whole, fire button
included (`src/Allegiance.Server/Server.Dispatch.cs:2600`). One lost update could lose the shot. While a Lance press is
sent, and for 0.2 s after it, updates go out every 0.05 s instead of every 0.15 s. No other gun does this.

**Other differences from the prototype**

- The dart on release works for server shots. In the prototype's last commit it no longer did.
- Our own beams start exactly at the gun; other ships' beams follow the ship as it is drawn.
- In the HDR scene the beam is capped at white, otherwise the core turned pink. The cap also dims a background brighter
  than white behind the beam.
- The prototype's tuning variables are gone. `ALLEGIANCE_LASER_PROOF` stays as a test hook.

**Side effects to know about**

- If a Lance is fired together with another gun, the other gun also stops after the press.
- A Lance without enough energy when its delay ends does not fire, and the press is used up.

**Added at merge:** the cockpit cabin (MA027) makes room for other ships' beams, as it does for every other shot, but not for
our own.

## Seams

- **Core data (P1158):** the projectile's texture must be named `laserstreak`; its colour tints the beam. The tests used
  weapon and projectile 1010: speed 625, life 1 s, delay 0.5 s, 24 energy.
- **Delay:** the press timing scales with the weapon's delay. I tested only 0.5 s. A much shorter delay leaves too little
  time between press and release.
- **Hull (P1181a):** beams start at the hull's gun mounts, so the playtest hull needs correct mounts.
- **P1162** (own-shot prediction): the prototype's fix is not included here.
- **P1164b** (sounds): the Lance plays its weapon's own single-shot sound when the server's shot arrives.
- **Browser client:** unchanged. It shares `Game1.Prediction.cs`, so the extra updates are requested from desktop code.

## Gate

- Solution build: 0 warnings, 0 errors. `tools/build-tools.sh`: all 234 tools build.
- New and related tests, 3 times alone: 44 of 44 each time, none skipped.
- One fast suite: **FAIL, with 7 failures and one test-host crash.** None points at this change.
  - Six failures are known in `docs/TEST_FLAKES.md`. Two of them, the `P1091` HUD goldens, fail every time on this
    machine with the same hashes as before.
  - One is new to the ledger: `P1096…reuse_placement_storage`, a memory count. It passes 3 of 3 alone.
  - The crash is the known `P1104c` one, which still crashes alone. It left 505 cases without a result. I ran them
    again: the other 504 pass.
- Glossary links and port additions: OK. `scripts/publish-guard.sh` checks commits, so it has not run; I searched the new
  files for home paths, addresses and emails instead.

## Still needs a person

1. **Look at it in motion on a real graphics card.** All captures use software rendering.
2. **The cockpit view.** The beams get very broad at the screen edges, because the guns sit beside the camera and the
   width is in world units. The width rule is the prototype's,
   so I left it, but I did not compare this view with the prototype. Is it what was approved?
3. **Final check with P1158's core**, and over a real network. I tested on one machine only.

## Repeat the checks

Set `ALLEGIANCE_ARTWORK_PATH` to an artwork folder that also holds the prototype core and hull, and
`ALLEGIANCE_PLAYER_SETTINGS` to a temporary `player.json`. Then run `p1164-lance-proof fire|stock|compare <out> [WxH]`.
`compare` needs the prototype source; see `tools/p1164-lance-proof/p1164-lance-proof.csproj`.
