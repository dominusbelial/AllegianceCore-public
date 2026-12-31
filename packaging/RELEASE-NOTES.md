AllegianceCore 1.0.1: a start window, better engines and explosions, and a complete classic HUD.

![A fighter in the middle of a battle, in the Best looking look](https://raw.githubusercontent.com/dominusbelial/AllegianceCore-public/v1.0.1/docs/images/battle-1.0.1.jpg)

## New

- **A start window.** Choose Modern or Classic and press Play, or open the settings first: quality, window, sound, keys
  and VR. It shows the version you have, and tells you when there is a newer one.
- **Engines that show what you do.** Every exhaust has a glowing core. In the Best looking look it follows your thrust: brighter with
  W, darker with S.
- **New explosions for everybody.** Fire, smoke, sparks and debris, as long as in the original and much lighter for the
  graphics card. At Low quality you get the fire alone.
- **A new picture in the main menu.** The original look keeps its sky, and your own `menu.jpg` still comes first.
- **The final shot is on for everybody.** Esc or Enter skips it, for you alone.
- **A sign when a missile would already reach**, now part of the Best looking look.
- **Light around the asteroids.** In the Best looking look, the flash of a ship coming out of an aleph behind a rock
  glows around the rock's outline.
- **The AI pilot helps in the battle beside you** instead of leaving for a far bomb run.
- **Bots shoot enemy rescue probes**, and an enemy probe now says so in its label.
- **One match only, if you like.** A server can stop after a single match. The result screen then has "Play another match".

## The classic HUD is complete

- In the classic HUD every panel now looks like the original's: loadout, investments, team, teleport, keys, menus,
  chat and the result of the match. Before, many stayed modern.
- Alt+L and Shift+F12 change all of them at once.
- The original look no longer shows detailed textures. Your setting stays for the new look.
- Planets in the original look have smooth edges again.

## Fixed

- **The booster no longer runs forever.** The server always reported a full tank. With an empty one your ship kept
  jumping between boosting and not boosting, and seemed to slide. Now the fuel gauge goes down, the booster stops
  when the fuel and the spares are gone, and the original's low-fuel warnings work.
- **The end of a big match arrives at once.** With 400 players it could take almost half a minute.
- **Distant ships keep their shape.** Far away they used to turn into small squares.
- **Orders about a base reach your teammates.** "Repair" for your own base and "capture" for an enemy one, sent to another
  player, were silently dropped, and "attack" was accepted for your own base.
- The server browser has a way back to the main menu: Back or Esc.
- A right click takes a station anywhere on it, not only near its middle.
- No black screen before the final shot, and the result window grows with your screen.
- Nobody can launch into a match that is already over. Such a ship stayed as a ghost for the whole next match, and
  others followed it.
- VR on Windows: the file that finds the headset was missing from the download.
- The star of an aleph no longer shines through asteroids, and an aleph flashes only for ships that come in.
- The Back button on the result screen can be clicked.
- Panels no longer cover each other in the loadout and beside the weapon list.
- Borderless now covers the whole screen.
- Changing the look while no sound device was connected switched the new sound mix off for good.
- Long names on the keys page no longer run into their keys.

## If you come from 1.0.0

Your settings stay. If you had picked New, Best looking or Original, you get everything new in that look by itself. A mix of
your own stays as you made it; **Options → Look** gives you the new things.

If you run a server, update it too: the fuel, the match end, the ghost ships and the orders are fixed on the
server's side.

## Downloads (all self-contained, with native artwork and the new sky and planets):

- Windows x64 installer: `Allegiance-win-x64-setup.exe` (per-user by default).
- Windows x64 portable: `Allegiance-win-x64.zip`.
- Linux x64 AppImage: `Allegiance-linux-x64.AppImage` (chmod +x, then run).
- Linux x64 portable: `Allegiance-linux-x64.tar.xz`.
- macOS Apple silicon, macOS 14+: `Allegiance-osx-arm64.zip` (contains the .app).

Extract the entire archive and run `allegiance.sh` (Linux) or `play.bat`
(Windows), or open `AllegianceCore.app` (macOS 14+). .NET, native FreeAllegiance artwork, the new sky and the planets are included.
Read `README-PLAYERS.txt` for server/pilot configuration, system libraries and
troubleshooting. F1 shows help; F6 rebinds controls.

Verify every download against `SHA256SUMS.txt`. Windows and macOS builds are unsigned;
see the player README for SmartScreen (More info -> Run anyway) and Gatekeeper instructions.
Start without arguments for the intro screen. Single Player -> Skirmish works
offline; multiplayer needs a server/lobby address from your operator.
Upgrades and uninstall keep per-user player.json/keymap.json.
