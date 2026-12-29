# CH1 — the Classic look brings the whole classic HUD

With the Classic HUD on, several parts stayed as in Modern: teal lines, translucent teal panels, a typewriter font. Now every part of
the HUD and every pane has the original's art, font and colours, and where the original has a pane of its own, that pane is drawn, with
two exceptions named below: its picture, its columns, its buttons, its place. Parts the original never had stay, small and in its style.

`Alt+L` and Options, "Look" change the HUD with the ships and the sky, `F12` changes the HUD alone. Every row below follows all three, in
the next frame.

## All parts and panes

**A** — the original's own art and layout. **B** — the original has no such part; it is drawn in its style. Nothing is drawn in the modern
colours any more. Two panes of the original are still not used: the information panel beside the small map, and the team screen before a match.

| Part | Kind | What it is made from | Notes |
| --- | --- | --- | --- |
| Gauges, chat, warnings, location, orders, lives, kills, command bar (`F3` view too), lock marks, target pane, pod, death | A | as before | gauge labels now in the own side's colour, the speed on one line |
| Sector map, small | A | dialog.mdl:1690-1732 | bottom left as in the original, with its sector marks |
| Sector map, large (`TAB`), with the sector information in it | B | the original's sector marks on black glass, grey-violet lines | the original has no large map. Its information panel opens beside the small one (dialog.mdl:1723-1742, WinTrek/sectormap.cpp:136-546); that panel is not built, the large map shows its facts |
| Inventory pane (`F4`), hangar | A | as before | "Buy" and "Def" stand on black glass, no longer teal |
| Loadout | A | loadoutpane.mdl, loadout.mdl:38-60, partinfo.mdl, hullinfo.mdl, WinTrek/load.cpp | the port's extras are small: revert, undock, compare, prices, ships the team could still develop |
| Investments | A | WinTrek/loadout.cpp:276-800, dialog.mdl:5365-5371 | name and price on the upper edge of each card as there (:291-361). In flight it covers part of the target pane and the weapon list; that is the original's place (dialog.mdl:5368). "no asteroid asteroid available" is said with one "asteroid" |
| Teleport | A | teleportpane.mdl, WinTrek/teleportpane.cpp:33-140 | |
| Team, small and large | A | teampane.mdl, WinTrek/teampane.cpp:108-500, :1757-1955 | the vote and the keys stand in a line below |
| Game state | A | effect/gamestate.cpp:46-255, WinTrek.cpp:1566-1684, :1986-2098 | the progress of a prosperity game is left out: a client knows only its own team's |
| Players' connections | A | mmlpane.mdl, WinTrek.cpp:6007-6126 | one colour instead of green, yellow and red |
| Escape menu, quick chat menu | A | engine/menu.cpp:60-275, WinTrek.cpp:4119-4229, :1065 | the port's entries stand in the groups they belong to |
| Quit question, connection lost | A | effect/efpopup.cpp:41-135 | |
| Keys (`F6`) | A | inputmappane.mdl, WinTrek/trekinput.cpp:2142-2240 | the joystick page behind it is B: its curves and devices are the port's |
| Mission briefing | A | missionbrief.mdl | |
| Credits | A | creditspane.mdl | |
| End of the match | A | gameoverscreen.mdl, WinTrek/gameoverscreen.cpp:59-361 | performance figures beside it stay (B) |
| SYSTEMS list | B | in the art and place of the inventory pane, until `F4` opens that | the original shows this only in that pane |
| ROLL, AFTERBURNER, PWR, WEAPONS, name of the view, TGT arrow | B | side colour and grey-violet | |
| WEAPONS and CARGO lines, skirmish line, AI lines, first-flight hints | B | small lines beside the map and the chat | |
| Score list, pilot sheet | B | grey-violet and yellow on black | the original has the score only in the team pane, and its pilot sheet (CharInfoScreen.mdl) is a page of the old online service |
| Help | B | same | the original shows one picture of its fixed keys (helppane.mdl); this list shows the player's own |
| Options | B | same | the original has rows in its Escape menu (WinTrek.cpp:4439) and none of the port's settings |
| Detail slider, command window for games, reconnect | B | same | |
| Side choice and ready check before a match | B | same | the original has a whole screen for it, teamscreen.mdl; the port's lobby is built differently, so the original's layout is not used |

Modern, Jet and a player's own skins draw exactly what they drew before. In VR the parts keep the port's places and panes, because the
headset's zones cut them out there; they take the classic colours.

## How it works

- `Rendering/HudInk.cs`: a colour with two sides. One switch says which is drawn, set with the skin (`CommitHudSkinChange`) and at the
  start of each frame. It also chooses the font. Without a hand-made classic side, greens to blues become black glass, grey-violet or
  dialog yellow; warm colours, white and red stay.
- `Rendering/NativePane.cs`: a pane as a list of marks in its own pixels and the places to click. `NativePanePainter` draws it with the
  original's files; `Game1.NativePanes.cs` and `Game1.NativeLoadout.cs` fill it. Keys, models and messages are those of the port's panes.
  Without the artwork the port's pane shows in classic colours.
- `sectorMap.look` does not count in Classic: it always shows the original's marks.

## The torn planet

The ragged edge was ours. The original makes only exact black transparent (`engine/VRAMManager.cpp:432`, `engine/modeler.cpp:726-734`).
The port made everything darker than 10 of 255 transparent: the night side of a planet and the thin parts of a nebula. Now only exact
black is. This is so in every skin that shows the original's sky, also in the browser. The drawn globes of the new sky never had it.

The rocks do switch, in the next frame. What still looks new on them is their surface, the option "Detailed textures", which "Look" does
not change.

## The lines at the top of an offline battle

The skirmish line lay across the whole window: over the top of the loadout and the other pages, and in Modern over the first line of the
chat. Now, in both HUDs:

- Over the view and the hangar it stands left of the chat and breaks into rows there. Over a page that fills the window it is one line across.
- Every page and pane begins below it, and is clicked where it is drawn.
- The lines of the AI pilot and the AI commander belong to the view: the large map, the quick chat and the panes lie over them, and on a
  page that fills the window they are not drawn.
- In windows higher than about 1100 pixels the SYSTEMS list of Modern lay over the ROLL gauge. It begins below it now.

Without a skirmish nothing moves. A spectator keeps the high strip with the numbers of both sides; the pages begin below that too.

## Tests

- `SkirmishBarTests` fails when the line, the AI lines, SYSTEMS or ROLL lie over each other, the chat or a page, in the real client at four
  window sizes and in both HUDs.
- `ClassicHudColourTests` fails, with file and line, when a HUD part has a green, teal or blue that is not a `HudInk`, or when a set of
  colours is made once and kept.
- `ClassicNativePanesTests`: places, columns and buttons, and that each picture is in the artwork.
- `MdlTextureDecoderTests`: a planet's night side stays.
- `tools/ch1-classic-hud-proof` draws every part and pane in the real client.
  - Modern, against the code before CH1, at 1280x720 and 1920x1080: 28 of 32 scenes are the same in every pixel. The other four (briefing, command
    view, pod, death) differ in things that also differ between two runs of the old code: the random tip, turning alephs, a blinking mark.
  - Modern at 5120x2160: 15 of 32 the same. In the others the 3D view was caught a part of a pixel apart (the slow software drawing);
    seven of them differ nowhere outside the pixels which that step moves, the rest in a few hundred at most. The command view differs
    over the whole sky and proves nothing at this size.
  - The switch, at 1280x720: 23 scenes, six times there and back, 0 pixels off in the first frame.

## Limits

- The browser client has its own frame loop and does not set the switch: its Classic looks as before.
- Not tried on a graphics card, in a headset or on Android.
