AllegianceCore: portable bundles plus Windows setup and Linux AppImage.

## New since v0.1.8

This release brings a large round of behaviour fixes against the original game (combat, ripcord,
economy, drone orders, scoring, autopilot and loadouts), a faster server for big battles, the
browser client's HUD and commander screens at parity with the desktop, and a .NET security update.

**Hangar and loadouts**
- Buying a loadout re-uses the parts you already have, launches only when everything was bought, and
  arms the re-used parts, as in the original.
- **Default** fills the cargo hold; your custom loadout slots are saved per core, and the same hull
  restores your last loadout.
- In the browser hangar, **Ctrl+digit** saves and **digit** restores a custom loadout slot.

**Gameplay closer to the original**
- **Combat:** blast damage, gunners, missile spread and retargeting, warp bombs, pod position, loot,
  kill credit, and ejecting clears missiles locked on you.
- **Ripcord:** the anchor is the nearest friendly station (or the right ship), and autopilot can
  ripcord you to a friendly station in another sector.
- **Ships:** carrier launches, probes, cloak swaps, launch slots and collision hulls behave as in the
  original; crowding and out-of-bounds damage are credited like the original's collision damage.
- **Economy:** start-of-game donations, resupply and cargo restock, drone launch rules, and asteroid
  mining and regrowth follow the original; players who join mid-game donate automatically.
- **Drone orders** and **match rules and scoring** match the original.
- **Autopilot** disengages on any throttle input and on the same keys as the original, in both the
  desktop and browser clients; starmap goto and order buoys work as in the original.
- NPC constructors accept a build order at an asteroid in another sector and travel there.
- Training **Mission 4** no longer stalls at its third goal.

**Visuals and sound**
- A compact **Modern HUD** (on by default): smaller labels, tidier gauges, and bar-style target
  hull and shield. Weapon rows and target text no longer overlap.
- The motion trail starts at the ship's original trail point. Optional per-engine trails:
  `--visuals trail.perEngine=on`.
- Every engine nozzle glows, not just one per ship, and missiles glow once their motor lights.
  Each glow has a halo in the side's colour; for the original look use `--visuals engine.factionTint=off`.
- Ship engine glows are now the original size, about half as wide as before. Optional:
  `--visuals engine.glowFromThrust=on` brightens the engines while you thrust forward and darkens them
  while you thrust backward; `engine.glowFade=on` fades throttle changes; `engine.nozzleGlow=on` gives
  calmer, evenly lit nozzles.
- Optional cabin in the cockpit view: `--visuals cockpit-interior=on`. It opens up wherever it would cover a
  contact or part of the HUD. `cockpit-displays=on` adds a small display with a copy of your gauges and weapon,
  readable at 1920x1080 and most larger windows.
- Optional detailed asteroids, for players who have a remodel pack: `--visuals asteroids.remodel=on`, or
  Options → Visuals. Only the looks change.
- The controls list now gives the right size for a throttle step: 10%, not 20%.
- Optional **voice captions** (Options → Sound, off by default): the text of a pilot's voice line while it
  plays, when the chat does not already show it. The computer's own lines have no text yet.
- Alephs look as in the original by default; the newer glimpse, transit swell and bomb pulse effects
  are optional visuals settings.
- Bots no longer flood sectors with probes, and probe ambient sounds are limited to the nearest ones.
- A missing or damaged smoke texture falls back to the original smoke instead of crashing.

**Skirmish and bots**
- Stopping a skirmish no longer freezes the game.
- A new **bot deathmatch** mode: no economy, fight to the kill goal.
- New optional bot tactics for raids, finale strikes and leaving home (off by default).

**Performance**
- The server does much less work per tick in large battles (about 60 % fewer allocations), with
  faster pickups and discovery late in a match. Big battles stay at full speed for longer.
- The client streams sector textures off the game thread and draws with less garbage, so there are
  fewer hitches when you enter a sector.

**Browser client (preview)**
- The HUD, radar, chat, targeting and commander screens (orders, command camera, drag-select,
  command bar) now match the desktop.
- **Quick play**: open `/play/?play=1` on a lobby to go straight into flight: guest callsign, the
  first open game, default ship.
- Faster first load (prebuilt galaxy and distant-object art).

**Security**
- Updated to .NET 10.0.16 for a security fix (GHSA-rqwp-67g9-2w53) in all downloads, the browser
  client and the server images.

**Experimental (off by default)**
- **VR:** a Meta Quest build (flat panel and immersive OpenXR) with Touch-controller flight and
  offline skirmish. Not part of the downloads yet.

**Known limits**: the Android and Quest clients are experimental and have no download. The browser
client is a preview for Chromium-based browsers. Behaviour parity with native Allegiance is about
99.6 % of the tracked rules; the per-area scorecard is in `docs/parity/`.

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
