# Make your own HUD skin

A HUD skin is one small text file. It takes the Classic or the Modern HUD and gives it your colours and your name.

## Try the example

1. Find the folder with your player settings (`player.json`):
   - Windows: `%APPDATA%\AllegianceCore`
   - Linux: `~/.config/AllegianceCore`
   - macOS: `~/Library/Application Support/AllegianceCore`
2. Make a folder called `skins` in it.
3. Copy [`docs/skins/ember.skin.json`](skins/ember.skin.json) into that folder.
4. Start the game. Press **Ctrl+F6**, go to **HUD style** and press Right until it says **Ember**. In flight, **Shift+F12** also
   steps through the skins.

Files are read once, when the game starts. Restart the game after you change one.

## The fields

| Field | Needed | What to write |
| --- | --- | --- |
| `Schema` | yes | `"hud-skin-1"` |
| `Id` | yes | 1 to 32 characters: `a-z`, `0-9`, `-`. The game saves your choice under this. |
| `Name` | yes | 1 to 32 plain characters. The options screen shows this. |
| `Version` | yes | Your own version, such as `"1.0.0"` |
| `Base` | yes | `"classic"` or `"modern"`: the HUD that your skin colours |
| `Palette` | no | All five colours below, each written `"#RRGGBB"` |
| `Defaults.RadarDeclutter` | no | Modern only. `true` (the default) shows fewer radar labels in a crowd; `false` shows them all. |
| `Defaults.SelectionBracket` | no | Only `false` is accepted; see below. |

| Colour | What it colours |
| --- | --- |
| `Primary` | The main colour: sight, speed, autopilot, main labels |
| `Dim` | Quiet text and marks |
| `Hot` | Warnings, and marks for a target out of line |
| `Plate` | The background of panels |
| `Keyline` | The outlines of panels |

Classic is mostly pictures from the original game, and pictures keep their colours. A Classic skin therefore changes much less
than a Modern one. These never change: team colours, gauge colours, radar marks, chat, the screens outside flight, and the size and
place of anything.

## What a skin cannot turn on

A skin must not give its owner an advantage. So a skin cannot turn on the box around your target in the 3-D view, which also
prints its hull, shield and closing speed. A skin shows everything else that the HUD it is based on shows. Your own settings still
work with every skin.

## When a skin does not appear

The game skips a bad file, loads the others, and tells you why: press **Ctrl+F6** and select **HUD style**. The same text is in
the game's log, in lines that start with `[hud.skin]`.

- At most 32 `.json` files are read, in name order, each at most 16 KB. Sub-folders are not read and links are not followed.
- An `Id` or a `Name` can be used once. Those of the built-in skins (Classic, Modern, Jet) are taken.
- A field the game does not know is an error, so check the spelling. Capital letters matter.
- If the skin you used last time is gone, the game uses Modern and tells you. Put the file back, restart, and choose it again.
