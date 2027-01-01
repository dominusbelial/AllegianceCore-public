AllegianceCore 1.0.2: explosions that light the battle, a sky where things happen, and a Host page for your friends.

<img src="https://raw.githubusercontent.com/dominusbelial/AllegianceCore-public/master/docs/images/browser-phone-1.0.2.jpg" width="460" alt="A fighter in front of a planet: the game in a phone's browser">

*Not the desktop: this is the game in the browser of a phone.*

## New

- **Host a game.** A new button in the start window opens a game for friends, with you in it or without. Home network, or over a
  lobby for friends elsewhere. 5 against 5 up to 60 against 60, with bots. On a computer without a screen: `--serve`.
- **Explosions that light everything around them** (Best looking). Fire with dark smoke, glowing torn pieces of hull, and a base that breaks up in
  stages before the big blast. New explosion sounds in Modern.
- **A sky where things happen** (Best looking). Lightning in far clouds, rocks that circle the planet, and eclipses. Everybody in a match sees them
  at the same time.
- **Asteroids break where you hit them** (Best looking): stones of the rock itself, with its colours.
- **Repair scouts and carriers.** Bots repair damaged friends in the battle, and land on carriers for repair, fuel and ammunition.
- **The director camera is yours while the AI pilot flies.** F2, then move it with mouse or keys. A small, quiet display tells what
  the ship is doing.
- **The game in a browser is now the real game**: the same code, ships, sky, cameras and AI pilot as on the desktop.
- **The complete edition**: one download with all new ships and the sharpest textures, nothing to load later.

## Better bots

- Bombers keep pushing to the enemy base, and gunners guard the bomber first.
- Bots fly round their own station to the landing bay, as in the original, and no longer get stuck behind it.
- Bots get through alephs more reliably, and no longer drift away into empty space.
- Bots pick up prizes and say more that matters on the radio.

## Fixed

- **The server's clock keeps real time.** It ran a little slow, so ships were drawn off their place and shots missed. Server owners: please update.
- **A screen with touch crashed the game** when the touch buttons were drawn, and a narrow window could freeze in the director camera.
- Pods find their way home late in a long match.
- A used-up pack no longer comes back into the cargo list, and a picked-up part counts once.
- In the classic sound mix, many equal signals at the same moment are one signal, no longer a very loud one.
- The booster's flame ends with the fuel.
- **Computers that write numbers with a comma** (German, French, Spanish and many more) read the solid shapes of ships and stations wrong, or could not start a match.
- The cargo line no longer shows x32767 for a single part.
- A mouse button that turned the camera no longer fires.
- Your own skirmish in Modern has no damage from crowding. The Classic look keeps the original's rule.

## For people who run a server

- Update for the clock, and for the shapes if your server's language writes numbers with a comma. Give the server **and** your bots the same `.cvh` files. Without them a station is a plain ball and ships miss the landing bay;
  the server now says so when it starts.

## If you come from 1.0.1

Your settings stay. If you had picked Modern, Best looking or Original, you get everything new in that look by itself. A mix of your own stays as you made
it; **Options → Look** gives you the new things.

## Downloads (all self-contained, with native artwork and the new sky and planets):

- Windows x64 installer: `Allegiance-win-x64-setup.exe` (per-user by default).
- Windows x64 portable: `Allegiance-win-x64.zip`.
- Linux x64 AppImage: `Allegiance-linux-x64.AppImage` (chmod +x, then run).
- Linux x64 portable: `Allegiance-linux-x64.tar.xz`.
- macOS Apple silicon, macOS 14+: `Allegiance-osx-arm64.zip` (contains the .app).

**The complete edition**, with all new ships and the sharpest textures inside, nothing to load later (each about 1.8 GiB, graphics card with 6 GB or more advised):

- Windows x64 installer: `Allegiance-win-x64-complete-setup.exe`.
- Linux x64 portable: `Allegiance-linux-x64-complete.tar.xz`.

The complete edition is new. We could not try the Windows one on a computer with a graphics card before the release: if something does not work, please tell us, and
take the normal installer meanwhile.

Extract the entire archive and run `allegiance.sh` (Linux) or `play.bat`
(Windows), or open `AllegianceCore.app` (macOS 14+). .NET, native FreeAllegiance artwork, the new sky and the planets are included.
Read `README-PLAYERS.txt` for server/pilot configuration, system libraries and
troubleshooting. F1 shows help; F6 rebinds controls.

Verify every download against `SHA256SUMS.txt`. Windows and macOS builds are unsigned;
see the player README for SmartScreen (More info -> Run anyway) and Gatekeeper instructions.
Start without arguments for the intro screen. Single Player -> Skirmish works
offline; multiplayer needs a server/lobby address from your operator.
Upgrades and uninstall keep per-user player.json/keymap.json.
