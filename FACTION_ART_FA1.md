# FA1 — each faction's own art behind the loadout and the team lobby

The loadout and the team lobby now show the faction's own art, as the original does. A new option, `visuals.factionArt.look`
(Options, Visuals, "Faction art"), has four choices: `off`, `classic`, `a` (the default until the owner has chosen), `b`.
Panels, buttons and texts are where they were.

## What a player sees

![Lobby](docs/reports/FA1_assets/sheet-lobby.jpg)
![Loadout](docs/reports/FA1_assets/sheet-loadout.jpg)

Rows: Ga'Taraan, Gigacorp, Iron Coalition, Bios. Columns: off, classic, a, b. The colour is the team's, here always yellow.

| Look | What it is |
| --- | --- |
| `off` | The dark screens of before |
| `classic` | The original's picture, still, in its own proportions, in the lobby with half the team's colour as in the original |
| `a` | The faction's emblem, dim, on the lobby's metal wall. The wall drifts slowly; a change of team fades over 0.7 s |
| `b` | The emblem brighter and glowing, a slow light passing over it, and in the lobby the same emblem once more, huge and faint |

- In the lobby the picture follows the marked team ([a change halfway](docs/reports/FA1_assets/team-change.jpg)).
- A team without players, a random faction and the team lobby itself show the bare wall, as in the original.
- [All 15 factions in look `a`](docs/reports/FA1_assets/all-factions-a.jpg) · [5120x2160, Classic HUD](docs/reports/FA1_assets/ultrawide-classic-hud.jpg)

Not in the commit: `.scratch/FA1/final/` has the 3840x2160 pictures of Ga'Taraan, `lobby-3-modern-3840x2160-<look>.png` and
`loadout-3-modern-3840x2160-<look>.png` for classic, a and b. I made no clips.

## Recommendation: `a` for playing, `b` for the trailer

- **`a`** gives each faction a face and stays out of the way. It is the calmest behind a turning ship.
- **`b`** is easy to recognise in a short shot. Behind the ship it draws the eye away from it, so I would not keep it for every match.
- **`classic`** is right for a comparison with the original. Its lobby picture is a bright full-height poster, and on a wide window
  black remains at both sides, softly faded.

## Can the text still be read?

Lowest contrast found over 15 factions and the bare wall, three looks and three window shapes (1920x1080, 3840x2160, 5120x2160): the dimmest
ink against the *lightest pixel* in its area, with white as the team colour, which is lighter than any real team's. 4.5 to 1 is the usual minimum (WCAG AA).

| Text | Lowest | Where | On black |
| --- | --- | --- | --- |
| Lobby panel, dimmest line | 5.3 | Mars, `b` | 5.8 |
| Lobby chat | 6.2 | Dreghklar, `classic` | 7.4 |
| Loadout panels, grey text | 8.0 | Technoflux, `b` | 8.2 |
| Loadout key hints and status line | 7.2 | bare wall, `b` | 8.7 |
| Loadout red status line | 6.6 | bare wall, `b` | 7.9 |
| "CLASSIC" / "REMODELLED" above the ship | 15.0 | Iron Coalition Rookies, `classic` | 17.4 |
| Firing arc line below the ship | 6.3 | bare wall, `a` | 8.7 |

The chat's dark plate was too thin for `classic` (3.6 to 1). It is now denser whenever a picture is behind it; with `off` it is unchanged.

## The art, and what I did with it

- Lobby pictures are 423x305 or 424x335 pixels, loadout pictures 800x600.
- Every lobby picture is the same metal wall with a darker emblem on it. `a` and `b` divide the wall out and so get the emblem alone,
  with clean edges, four times as fine. This happens on the player's machine, from the player's files. Nothing is repainted or generated.
- The lines through "CORP" and "EFFIX" are in the original art.
- `classic` shows only the free middle of the loadout picture. The rest of it is native's own list frames, which would lie under the port's panels.
- I left out `hullinfobmp`: it holds only the painted names of native's gauges, and the port's own bar shows those.

## What the original does

| Rule | Where |
| --- | --- |
| Loadout: `<icon>loadoutpanebmp` and `<icon>hullinfobmp` | `WinTrek/load.cpp:845-858` |
| Without a side it asks for "loadoutpanemp", a file that does not exist, so nothing shows | `WinTrek/load.cpp:855`; `engine/modeler.cpp:2463-2510` |
| Lobby: `<icon>lobbybmp`; `defaultwatermarkbmp` for the team lobby, a side without ships, a random faction | `WinTrek/teamscreen.cpp:2479-2491` |
| It changes with the selected team | `WinTrek/teamscreen.cpp:2522-2557` |
| Half picture, half of the team's colour | `Artwork/teamscreen.mdl:43`, `:63-64`; `effect/efimage.cpp:236-250` |

The last row is read from code and script, not compared with the running original.

**Other native screens with faction art, listed only:** the character info screen (`WinTrek/CharInfoScreen.cpp:633-643`), the leaderboard
(`WinTrek/leaderboardscreen.cpp:486`) and the small icons in the team lists (`WinTrek/teamscreen.cpp:586-591`, `WinTrek/teampane.cpp:494`).

## Factions, missing files, browser

- The cores in the artwork use 15 icon names; each has both pictures. Ten of them are in `PCore001`.
- A missing or broken file is told once in the log, and nothing is drawn there. Pictures named `custom1` to `custom6` are script aliases, which the
  port does not follow; no core uses them.
- Artwork list: ten files added, all of Mars, Draconium and Valkyrie. The generator also wanted three files that have nothing to do with
  this (`giant-objects.json` and two star skies); I left them out.
- **Browser: not built.** Its loadout screen exists, but its art packs hold no faction picture; it has no team lobby of this kind.
  It would need the `loadoutpanebmp` and `lobbybmp` files in a pack. Android keeps `off`.

## Cost

| | classic | a | b |
| --- | --- | --- | --- |
| Drawing both screens, processor | 0.06 ms | 0.17 ms | 0.23 ms |
| Two teams ready after | 0.04 s | 0.3 s | 0.3 s |
| Most handed to the graphics card in one frame | 2 MB, 0.8 ms | 2 MB, 3.6 ms | 2 MB, 4.0 ms |
| Allocated in 240 frames with changes of team | 0 bytes | 0 bytes | 0 bytes |

Files are read and prepared beside the game; until a picture is ready the screen keeps what it had. `a` and `b` take about 12 MB of graphics memory
for each faction (calculated from the texture sizes). These times come from a busy machine with software drawing: **the graphics card's own time was not measured.**

## Checks

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| Tools touched: `fa1-faction-art-proof`, `ma010-shop-text-proof`, `ma019-look-proof` | build, 0 warnings. The other tools were not built one by one |
| 14 new tests, alone | passed 3 times |
| One fast suite | 21,365 cases, **5 failed**, 44 over the time limit |
| `fa1-faction-art-proof check` | passed: 288 pictures, 15 factions, three looks, three window shapes |
| `off` against the build before this change | same pixels: loadout, side selection and lobby, Classic and Modern HUD, 1920x1080 |
| Clicks, wheel, turning ship, Back button in the loadout | work, Classic and Modern HUD |
| Glossary, port-additions and parity checks | passed |

- The five failures are in `docs/TEST_FLAKES.md`, with the same picture hashes: three cases of `P1098SkyTests.Sky_and_both_HUDs_match_through_glimpse_warp_and_resize`
  and two of `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct`. I did not run them again.
- One of the 44 slow cases was mine: my test that draws took 27 s in the suite (limit 18.6 s). It now checks the four hardest factions instead of all 15 and
  takes 2 s alone. I ran it three more times, but **not the suite again**. The tool's full check still covers all factions.
- The lobby was also looked at with the Jet HUD. That HUD writes without a plate, so it gets a dark one when a picture is behind it.
- `scripts/publish-guard.sh` checks commits, and there is none yet. I searched the changes for home paths, addresses and emails instead: none.

## What needs a person at a real screen

1. Choose the default: `a`, `b`, `classic` or `off`.
2. Watch the drift, the fade between teams and the passing light of `b`. I judged them from still pictures only.
3. Look at the dark areas of `a` on your monitor. They carry a fine grain against visible steps of colour; a bright or badly set screen may still show some.
4. Open the lobby and change teams once on a real graphics card, and see that nothing stutters.
5. The lobby panel stays small on 4K and ultrawide screens. It was so before, but it is easier to notice in front of a picture.
