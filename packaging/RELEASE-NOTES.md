AllegianceCore 1.0.0: the space battles of the year 2000, with the original's rules and a new look.

## The game has a new look, and the old one is one key away

![The same flight in the new look and, one key later, in the original look](https://raw.githubusercontent.com/dominusbelial/AllegianceCore-public/v1.0.0/docs/images/look-switch-1.0.0.jpg)

- **New sky, sun and planets** for everybody. Each sector has its own computed sky with a glowing sun that ships and
  stations can hide, and a planet that turns. The sky colours the ships, stations and rocks in it.
- **New effects:** weapon shots, shield hits, mining beams, booster exhaust, ship lights, alephs and explosions.
- **Remodelled ships, stations, missiles, probes and asteroids** of all factions, in their original paint, as a free
  extra download from the game's own menu (see below).
- **Options → Look** changes everything at once: **New**, **Best looking** (every effect, for a strong graphics card) or
  **Original** (ships, sky, effects, sounds and HUD as in 2000). With a remodel pack, **Alt+L** does it at any moment,
  also in the middle of a battle.
- The look never changes the rules: sizes, weapon mounts, docking places and collisions are the original's in both.
- If you played an earlier version, your own settings stay. Choose **Options → Look → New** to get the new look.

## Remodelled ships: which pack for which card

| Your graphics card | What to get |
| --- | --- |
| 2 GB | the game as it is: original ships with the new sky, planets and effects |
| 4 GB | the **standard pack**, about 2 GB to download |
| 6 GB, or 8 GB for a 4K screen | the **full pack** with the largest textures, about 8 GB to download |

Get it from the main menu, **Options**. The game shows the exact size, checks every file, and goes on where it stopped
when a download is interrupted. The packs unpack to more than twice their download size.

## Single player

- **Quick Skirmish** on the main menu puts you straight into a scout in a small battle.
- **First Flight**, a short first lesson that leads into an easy skirmish.
- **AI pilot (Alt+P):** a bot flies your ship and leads bomb runs or escorts bombers while you watch. Any flight key gives
  you the ship back. **AI commander (Alt+E)** hands over your side's command and takes it back.
- **Your team works with you.** Bots man the turrets of your bomber, escort it, talk in the chat and answer. They have
  pilot names that end in `_bot`.
- The bots leave the bases alone for the first eight minutes of a skirmish.
- **A weekly challenge** against bots: three come with the game, and you can add your own as files.
- **The final shot:** the moment that decides a match is shown again from outside before the result.

## Battles

- Stations and big rocks are solid where you see them, and your ship bounces off them at once.
- Other ships are drawn where the server has them, and appear when they enter your scanner range, as in the original.
- Alephs move at the start of every game, as in the original, and no longer end up inside asteroids.
- Ships, probes, shots, missiles and asteroids are drawn at the original's size.
- A marker shows when a missile fired now would reach your target, and a warning when your side sees an enemy Nova Bomb.
- The sector map shows ships, ripcord targets, orders and build sites.
- When you are hit, the edges of the screen turn red and the middle stays clear.

## Sound

- **Music** in the menu, the hangar and in skirmishes (Options → Sound turns it off). In online matches it is off until you
  switch it on.
- A new sound mix for large battles, and separate volumes for effects, your own ship, voices and music.
- New sounds for the Nova Bomb and the aleph blast. The original's sounds are one switch away.

## Your own setup

- Joysticks are set up on screen instead of in a file.
- Record your matches and watch them again (off until you switch it on).
- Your own HUD skins, models, textures and sounds from folders. Only you see and hear them.
- Long lists scroll, and pages with many options fit into small windows.

## For people who run servers

All of these are off until you switch them on: humans against AI in three levels, zombie games with infection and cure,
holding the ship of a player whose connection drops, a battle log, a report of unusual movement, and messages to a chat
channel. The settings are in `docs/GUIDE.md` and `docs/PORT_ADDITIONS.md`.

## Good to know

- **Skirmishes are still easy.** The bots fight and bomb bases, but good pilots will beat them. Better bots are the next step.
- Epic (60 against 60) needs a strong computer; Grand (200 against 200) runs in slow motion on most.
- If the game is slow, turn off **Planets**, **New sun** and **Sky light** under Options, Visuals, or set **Effects detail**
  to Low (Ctrl+F6).
- One rare crash at the start comes from .NET itself. The game avoids it with a setting; if you still see it, start the
  game again.
- This game has its own servers. Playing on servers of the original Allegiance is not tested.
- The browser client is a preview, and Android and Quest have no download yet.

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
