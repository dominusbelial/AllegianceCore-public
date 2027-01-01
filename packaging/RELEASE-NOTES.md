AllegianceCore 1.0.3: the game runs on a Mac again.

**On a Mac, please take this version.** The Mac downloads of 1.0.0, 1.0.1 and 1.0.2 closed at the start. We are sorry: our checks looked at the
files and never opened the window. This version was flown on a Mac with Apple silicon before the release.

## Fixed on the Mac

- **The game starts.** Its window was opened from the wrong place in the program, which macOS does not allow.
- **The start window knows your screen.** It now offers the sizes your Mac really has, for example 3456 x 2234 on a 16-inch MacBook Pro.
  For the sharpest picture take **Full screen** and the largest size.
- **The sharp textures of the new ships and the new planets are there.** The graphics system of a Mac cannot read their format, so the game
  now converts them while it loads.

On a Mac the F keys need **Fn**: Fn + F2 for the sector map.

## On Windows and Linux

Nothing new: 1.0.3 is 1.0.2 with the corrections above. Both versions play together, on the same servers.

What came with 1.0.2, from the lights of the explosions to the Host page, is in [its notes](https://github.com/dominusbelial/AllegianceCore-public/releases/tag/v1.0.2).

## Downloads (all self-contained, with native artwork and the new sky and planets):

- Windows x64 installer: `Allegiance-win-x64-setup.exe` (per-user by default).
- Windows x64 portable: `Allegiance-win-x64.zip`.
- Linux x64 AppImage: `Allegiance-linux-x64.AppImage` (chmod +x, then run).
- Linux x64 portable: `Allegiance-linux-x64.tar.xz`.
- macOS Apple silicon, macOS 14+: `Allegiance-osx-arm64.zip` (contains the .app).

**The complete edition**, with all new ships and the sharpest textures inside, nothing to load later (about 1.8 GiB, graphics card with 6 GB or more advised):

- Windows x64 and Linux x64: they stay at [1.0.2](https://github.com/dominusbelial/AllegianceCore-public/releases/tag/v1.0.2), which plays together with 1.0.3.

Extract the entire archive and run `allegiance.sh` (Linux) or `play.bat`
(Windows), or open `AllegianceCore.app` (macOS 14+). .NET, native FreeAllegiance artwork, the new sky and the planets are included.
Read `README-PLAYERS.txt` for server/pilot configuration, system libraries and
troubleshooting. F1 shows help; F6 rebinds controls.

Verify every download against `SHA256SUMS.txt`. Windows and macOS builds are unsigned;
see the player README for SmartScreen (More info -> Run anyway) and Gatekeeper instructions.
Start without arguments for the intro screen. Single Player -> Skirmish works
offline; multiplayer needs a server/lobby address from your operator.
Upgrades and uninstall keep per-user player.json/keymap.json.
