# Visual options — every optional effect and how to switch it on

AllegianceCore ships about 30 optional visual effects on top of the original
Allegiance look. Most are switches you can flip in the game. This page says
what each one does, whether it is on or off for a fresh install, how heavy it
is on the computer (only where a report in this repository measured it), and
which ones need another setting to do anything.

The effects never change a game rule and never tell your computer more about
the battle than the server sends. They change only how things are drawn.

## How to switch one on or off

### 1. In the game's menus (main menu → Options → Visuals)

1. Start the client. On the **main menu** (the intro screen), choose
   **Options**.
2. Choose **Visuals >** (or press **V**). The Visuals page lists one row per
   effect, each with its current state (`on`/`off`, or the metres for *View
   range*).
3. Move with **Up/Down**. Press **Enter** on a row to flip it, or press the
   row's letter hotkey (shown in brackets, e.g. `R` for Even view distance).
   *View distance* is a number: use its **Raise** (`U`) and **Lower** (`D`) rows,
   which step by 1000 m between 1000 m and 50000 m.
4. **Esc** leaves the page; **Esc** again leaves the Options menu.

Every change is saved to your settings file immediately and the running game
uses it from the next frame — no restart. Two exceptions:

- **Wide light range (HDR)** (`space.hdrPipeline`): the floating-point scene target is built
  when the game starts. Flipping this row saves the choice, but the new scene
  path only appears after you restart the game.
- **Film-like contrast** and **Muted colours** do nothing until Wide light range is
  really active; their rows then say *(inactive: needs Wide light range (HDR))*.

The in-flight menu (Esc while flying) has a separate graphics panel (default
key **Ctrl+F6**) for resolution scaling, HUD size and similar. It does not carry
these switches; come back to the main menu for them.

### 2. The settings file (player.json)

Your preferences live in `player.json` in your per-user AllegianceCore config
directory:

- Linux: `${XDG_CONFIG_HOME:-~/.config}/AllegianceCore/player.json`
- Windows: `%APPDATA%\AllegianceCore\player.json`
- macOS: `~/Library/Application Support/AllegianceCore/player.json`

Set the `ALLEGIANCE_PLAYER_SETTINGS` environment variable to point the game at
a different file (useful for testing; the file name should end in
`player.json`).

Inside the file, the effects live in one flat `visuals` group:

```json
"visuals": {
  "radialVisibility": true,
  "viewRange": 12000,
  "aleph.glimpse": false
}
```

- Keys you leave out keep their built-in default (the table below).
- Unknown keys are ignored.
- The game rewrites the whole group with your current values whenever it saves. `aleph.look`, `shots.look`,
  `laserCannon.look`, `shieldHits.look`, `miningBeam.look`, `damageFlash.look`, `booster.look`, `hullHits.look`, `rockHits.look`, `stationRing.look`, `explosions.light`, `modelLights.look`, `chaff.look`, `heavyWeapons.look`, `factionArt.look`, `sectorMap.look` and `launchView` are written only after you chose a look, so that a later new default does not count as your choice.
- Changes in the file apply the next time the game starts.

### 3. A start option (launch argument)

Start the client with `--visuals` to override the settings file for one
session:

```
Allegiance --visuals radialVisibility=on,viewRange=12000,aleph.glimpse=off
```

- Pairs are comma-separated `key=value`.
- Toggle values: `on`, `off` (also `true`/`false`, `1`/`0`, `yes`/`no`).
  A bare `key` means `on`.
- Numbers are clamped to the effect's range (View distance: 1000–50000 m).
- An unknown key or a malformed value prints a console warning and is ignored.
- The override sits on top of the settings file and applies at startup; the
  resolved set is logged on the console (`visuals: key=on ...`).

One effect has an older standalone start option: `--aleph-glimpse on|off`.
An explicit value there wins over both the file and `--visuals` for that
session.

### 4. Environment variables

**None.** No environment variable switches any of these effects. The only
related one is `ALLEGIANCE_PLAYER_SETTINGS`, which moves the settings file
(above). The related quality tiers below (`--fx`, `--sky`, ...) are start
options only, for the same reason.

### Order of precedence

When the game starts it resolves each effect in this order; the last one that
gives a value wins:

1. the built-in default (the table below),
2. the `visuals` group in `player.json`,
3. the `--visuals` start option,
4. `--aleph-glimpse` — for the Aleph glimpse effect only.

Menu changes write straight into `player.json` and change the running game;
file and start-option changes apply at the next start.

### Which changes need a restart

| Way you change it | When it takes effect |
| --- | --- |
| Visuals page (menu) | next frame, except **Wide light range (HDR)** (restart; see above) |
| `player.json` | next start |
| `--visuals` / `--aleph-glimpse` | next start |
| `--fx`, `--sky`, `--bloom`, `--soft`, `--debris`, `--ships`, `--asteroids`, `--sky-intensity` (below) | start only; Debris and Effects detail also have live rows in the Ctrl+F6 in-flight panel |

## The effects

Defaults are for a fresh install. "Heavy?" lists a measured cost only where a
report in this repository measured one — those numbers are from software
rendering on a machine without a GPU, so read them as relative, not absolute.
"Needs" names another setting the effect waits for.

### Light and colour

| Effect (key) | What you see | Default | Heavy? | Needs |
| --- | --- | --- | --- | --- |
| Soft sun glare (`simGlare`) | The sun as a small disc with a soft flare instead of the original's big bright lens flare; hulls near the sun stay easier to read. | on | not measured | — |
| Wide light range (HDR) (`space.hdrPipeline`) | The scene drawn in high-dynamic-range float and tone-mapped once before the HUD; richer highlights. Off restores the original 8-bit path. | on | not measured | restart to change |
| Film-like contrast (`space.hdrAces`) | Swaps the tone curve to the filmic ACES approximation — a comparison switch, nothing more. | off | not measured | Wide light range (HDR) |
| Muted colours (`space.simPalette`) | A slightly darker, less colourful grade with a restrained bloom. | off | not measured | Wide light range (HDR) (really active) |

### Sky and space backdrop

| Effect (key) | What you see | Default | Heavy? | Needs |
| --- | --- | --- | --- | --- |
| Realistic stars (`simStars`) | Sparse, neutral stars at infinity behind everything. | on | not measured | — |
| New sun (`space.sun`) | A bright sun with a wide glow, different in each sector. Ships, stations and rocks in front of it hide it, and with Detailed lighting their edges light up. **Sun glare** on the same page sets the glow: off (disc only), low or normal. | on | software rendering: +2 to +9 ms at 1920x1080, +31 to +45 ms at 3840x2160 | `--sky procedural` or `black`; Effects detail Low draws a cheaper form |
| Light from the sky (`space.skyLight`) | Ships, stations and rocks take on a little of the colour of their sector's sky. The strong blue on their shaded sides is gone. | on | software rendering: see `docs/reports/SKY_LIGHT_SK2.md` | `--sky procedural` and Detailed lighting |
| Planets (`space.planets`) | The sector's planet is a real globe: lit by the sector's sun, with clouds, a dark night side, city lights, lava or lightning. It covers the sun. Half-size planets come with the game, full-size ones with the remodel pack. Without either you see the map's own planet picture. The planet of the sector you will probably see next is loaded ahead (about 30 MB more), so it is there in the first picture after a launch or a jump; not with low effects. | on | the shader costs most where the planet fills the view: see `docs/reports/PLANETS_SK3B.md` and `docs/reports/PLANETS_SK3D.md` | `--sky procedural`; Effects detail Low draws a cheaper form |
| Lightning in the sky (`space.lightning`) | In some sectors far-off storms light up a small, medium or large part of the clouds every few seconds. Now and then you see a small bolt, or red sprites above the storm: jellyfish, columns and carrots, alone or mixed. There are never more than three flashes in a second. | off; on in Best looking | Arc Pro B50, 5120x2160: +0.1 ms, up to +0.4 ms during a flash | `--sky procedural` |
| Eclipses (`space.eclipses`) | Two huge rocks of different shapes circle in each sector's sky and take turns to pass the sun, about every five minutes, the first within three. Mostly they cover a part of it, sometimes all, with a ring of light around the rock. Ships and stations get darker meanwhile. Two groups of rocks also circle the sector's planet (`space.planets`): they cross its face, throw shadows on it and go dark in its own. | off; on in Best looking | Arc Pro B50, 5120x2160: +0.2 ms while a rock is in view | `--sky procedural` and `space.sun` |
| Picture behind the menu (`menu.picture`) | A painted picture stands behind the main menu, its pages and the server list: a Ga'Taraan fighter on its way to an aleph. Darker under pages of text. On in the new look and in Best looking, off in the original's. Off, you see the sky of the next row. Your own `menu.jpg` comes first. | on | one picture of 33 MB on the graphics card, in the menu only | desktop, not in a headset |
| Sky behind the menu (`menu.sky`) | The main menu and its pages stand before a sky that turns very slowly, not before black, when the picture of the row above is off. It is the sky you chose for the flight: the computed one, or the original game's cloud with the original look. Your own `menu.jpg` comes first. | on | 0.34 ms at 5120x2160 on an Intel Arc Pro B50, in the menu only | desktop, not in a headset |
| Star streaks (`starStreaks`) | Short tails on the stars while you turn the view. | on | not measured | — |
| Faint dust (`subtleDust`) | Faint dust grains drifting ahead of the eye; density follows the Debris setting. | on | not measured | — |

### Engines and explosions

| Effect (key) | What you see | Default | Heavy? | Needs |
| --- | --- | --- | --- | --- |
| Trail for each engine (`trail.perEngine`) | One motion trail per engine instead of a single trail for the whole ship (never wider than the original's trail). | off | not measured | — |
| Soft trail end (`trail.softEnd`) | A trail younger than eight seconds, for example after an aleph, fades out at its end instead of stopping in a bright line, and trails fade where they pass close to the camera. | on | not measured | — |
| Engine glow in side colour (`engine.factionTint`) | Engine glows carry a halo in your side's colour. | on | yes: about +0.3 ms per frame with ~1,200 engine glows on screen (software rendering) | — |
| Engine glow follows thrust (`engine.glowFromThrust`) | Engine glow follows the thrust keys: forward brightens, backward darkens. | off; on in the Best looking look | not measured | — |
| Engine glow fades (`engine.glowFade`) | Throttle changes fade the glow over about 0.3 s instead of jumping. | off; on in the Best looking look | not measured | — |
| Engine half spheres (`engine.halfSphere`) | A half sphere of light comes out of every engine, seated in the opening of the model that is drawn. It grows and gets hotter with the engine's power, and lights the rim in your side's colour. The browser has no such row. | on; off in the Original look | 400 ships: about 0.2 ms, 1.1 ms with all of them close by (Arc Pro B50) | — |
| Explosion sparks and debris (`explosions.ejecta`) | Sparks, smoke and debris thrown out by blasts. Its smoke can hide other ships behind a blast. It ends when the original's explosion ends. Low effects detail has the same fire without sparks, smoke and debris. The browser keeps the simple explosions. | on; off in the Original look | less than the plain new explosions in a large battle; one blast that fills the picture up to 1.1 ms more, inside the smoke of a large ship up to 4.3 ms (Arc Pro B50, 3840x2160, Medium) | Volumetric effects tier (`--fx volumetric`), effects detail Medium or High |

### Damage

| Effect (key) | What you see | Default | Heavy? | Needs |
| --- | --- | --- | --- | --- |
| Visible ship damage (`ships.damageWear`) | Damaged remodelled ships grow panel seams, then edge wear, then molten cracks as the hull drops. | off | not measured | Detailed lighting |
| Visible station damage (`stations.damageWear`) | The same wear on remodelled stations. | off | not measured | Detailed lighting |

### Cockpit and view

| Effect (key) | What you see | Default | Heavy? | Needs |
| --- | --- | --- | --- | --- |
| View distance (`viewRange`) | How far the draw rule reaches, in metres (1000–50000). The original stops drawing at 10000 m. Above that only distant scenery — stations, rocks, alephs — grows; ships stay under a pixel. | 10000 m | not measured | — |
| Even view distance (`radialVisibility`) | Objects are drawn by true distance from the camera instead of a flat far plane, so nothing pops in at the edge. | on | measured as negligible (~0.01% of a 16.7 ms frame) | — |
| Smoother ship movement (`remoteTimeline`) | Other ships are smoothed on a server-timestamped timeline; they are drawn slightly behind real time, never ahead. Experimental. | off | not measured | — |
| Full detail far away (`ships.fullDetail`) | Distant ships keep their full model instead of simpler shapes of it. | on | not measured | — |
| Nova Bomb warning (`hud.bombWarning`) | An enemy Nova Bomb your side has seen in your sector: the text `NOVA BOMB` with its distance, a flashing red marker and one red alert call. The browser client has no voice. | on | not measured | — |
| Missile pre-lock (`hud.preLock`) | The target flower in white with `IN RANGE` when a missile fired now would already reach your target from beyond the lock range, because it keeps your ship's speed. A quiet tone when it begins on a base. It changes nothing about the lock. The Jet HUD shows it in grey as `MSL IN RANGE`; the browser client has no tone. | off; on in the Best looking look | up to 0.06 ms, 20 times a second, only with an enemy targeted and a missile loaded | — |
| Cockpit interior (`cockpit-interior`) | A plain cabin around you in cockpit view that gives way to everything in the scene and on the HUD. | off | not measured | — |
| Cockpit display (`cockpit-displays`) | A copy of your gauges and active weapon on the cabin console; only while the cabin is drawn. | off | not measured | Cockpit interior |
| Compact HUD (`compactHud`) | Smaller Modern-HUD labels, neater gauge rings, bar-style target hull. The Classic HUD never reads it. | on | not measured | Modern HUD |

### Other

| Effect (key) | What you see | Default | Heavy? | Needs |
| --- | --- | --- | --- | --- |
| Quick construction finish (`constructionHandoff`) | The shrinking build shell disappears as soon as the finished station exists. | off | not measured | — |
| New loadout screen (`hangar.loadoutV2`) | A three-column hangar loadout screen; off restores the original layout. | on | not measured | — |
| What is this for? (`hangar.itemPurpose`) | One sentence at the bottom of the New loadout screen: when to pick the ship or part you point at (Iron Coalition). Shows nothing while that screen is off. | off | not measured | — |
| Jet HUD (`hud.jetSkin`) | Puts the in-development military-vector "Jet" HUD skin into the skin cycle (Shift+F12). | off | not measured | — |
| Aleph look (`aleph.look`) | The shape of the alephs: `a` is a deep funnel, `classic` the original, `b` a spiral of gas and dust, `c` a black hole that bends the sky. Alt+Y changes it in flight. A ship behind an aleph is harder to see with `a`, `b` and `c` than with `classic`. The Low effects setting draws a simpler form. | `a` | not measured on a graphics card | — |
| Weapon shots (`shots.look`) | How gun shots are drawn: `classic` the original pictures, `a` electric (white cores with small lightning), `b` plasma (flowing, boiling matter). Each weapon keeps its colour and size, and a short flash shows at the gun. Alt+O changes it in flight. Lasers are thicker and easier to see than with `classic`. The Low effects setting draws a simpler form. The browser has no such row, and Android always draws `classic`. | `a` | no more than `classic`: about 0.5 ms for 400 shots (Arc Pro B50) | — |
| Laser cannon (`laserCannon.look`) | How the bolts of the big ships' laser cannons (Lsr Can and Mini-LC) are drawn: `standard` follows Weapon shots, `a` is a white-hot spear with lightning around it, `b` a heavy tongue of boiling plasma. Same length, place and colour as `standard`, with a larger muzzle flash. Stronger than `standard` up to about 1,000 units, not brighter far away. The Low effects setting draws a simpler form without lightning or boiling. No key; the browser has no such row, and Android always draws the original. | `a` | 200 bolts: 0.3 to 0.5 ms (Arc Pro B50), about as `standard` | — |
| Shield hits (`shieldHits.look`) | What a hit on a shield looks like: `classic` is the original flash, `a` a net of glowing cells with a ring running over it, `b` ripples and threads of energy. When, where and how long hits show is the same for all. Alt+H changes it in flight. The Low effects setting always draws `classic`. | `a` | 40 hits: about 0.1 ms (Arc Pro B50) | — |
| Mining beam (`miningBeam.look`) | What a mining ship's beam looks like: `classic` is the original lightning, `a` a blue arc with writhing threads, `b` a golden beam with two winding threads. `a` and `b` end on the rock with a glow, sparks and dust, and can be seen from further away. Alt+D changes it in flight. The Low effects setting draws them without sparks, dust and most threads. | `a` | a miner: about 0.2 ms (Arc Pro B50) | — |
| Damage flash (`damageFlash.look`) | What the screen does when your own ship is hit: `edge` lights the edges red and fades smoothly, brighter for harder hits, and the middle stays clear; `full` turns the whole view red, on and off for two seconds; `off` does nothing, like the original. The hull and shield gauges blink with every choice. The browser always uses `full`. | `edge` | one stretched picture | — |
| Booster exhaust (`booster.look`) | How a ship's booster looks: `standard` is one plume behind the middle of the ship; `classic` is the original's, from the hull's own exhaust points — **about one ship in three has none there and shows nothing**, as in the original; `a` is a clean, white-hot jet in every engine nozzle with thin smoke; `b` is torn, orange flame with a thicker trail of smoke. With `a` and `b` every ship has an exhaust. Thrust, fuel and sound do not change, and in the cockpit you never see your own. The browser always uses `standard`. | `a` | `a` costs little, `b` more in large battles; Low effects draw a simple form of both | — |
| Ship lights (`modelLights.look`) | How the blinking lights on ships, probes and stations are drawn: `classic` is the original's round spot, `a` a small bright lamp that glows out softly and lights the hull around it, `b` the same with a wider glow and a thin sideways glint up close. Which lights there are, their place, colour and rhythm is the original's in every choice. The Low effects setting draws a simple form without the light on the hull. The browser has no such row, and Android always draws `classic`. | `a` | `a` and `b` cost little: about 1 ms at 1,500 lights | light on the hull: Volumetric effects |
| Chaff (`chaff.look`) | How chaff is drawn: `classic` is the original's round picture at the original's size, `a` a small cloud of bright foil glints that tumble and fade. `a` is easier to see from 500 units on. How long chaff lives and what it does to a missile is the same. No key; the browser has no such row, and Android always draws `classic`. | `classic` | not measured on a graphics card | — |
| Base blast ring (`stationRing.look`) | The shock ring of a destroyed base: `classic` is the original's thin ring; `a` is thicker, brighter at its front, goes farther and lasts 1.6 seconds. Only with volumetric effects. The browser has no such row. | `classic` | not measured | — |
| Explosion light (`explosions.light`) | How explosions light the ships, bases and rocks around them: `standard` is a brief glow close by; `a` (New) starts with a white flash, then flickers as long as the fire burns, and reaches farther the larger the blast: a falling base lights a whole fleet. The browser has no such row. | `standard`; Best looking: `a` | none measured at 5120x2160 | Detailed lighting; Effects detail Medium or High |
| Explosion fire (`explosions.fire`) | The fire of an explosion: `standard` is the hybrid's; `a` (New) has burning folds that stay fine however large the blast is, and turns into dark smoke that shades itself. The browser has no such row. | `standard`; Best looking: `a` | 3.5 ms while a base blows up at 5120x2160 on an Arc Pro B50 | New explosions; Effects detail Medium or High |
| Base breaking up (`explosions.base`) | How a base ends: `standard` is one blast; `a` (New) adds small blasts on its hull while it is nearly gone and being hit, and more in the wreck until the big blast is over. For looks only. The browser has no such row. | `standard`; Best looking: `a` | 0.8 ms on average while a base falls at 5120x2160 on an Arc Pro B50; the peak stays the same | New explosion fire |
| Explosion debris (`explosions.debris`) | The pieces an explosion throws out: `standard` is flat dark plates; `a` (New) is solid pieces of hull, lit by the fire and the sun, whose torn edges glow and cool down. They hit nothing. The browser has no such row. | `standard`; Best looking: `a` | about 0.5 ms of processor time in a big battle, no measurable graphics time at 5120x2160 on an Arc Pro B50 | New explosions; Effects detail Medium or High |
| Explosion sounds (`explosions.sound`) | What a blast sounds like: `standard` is the original's three sounds; `a` (New) are own ones, a deep boom under a sharp crack, for missiles and mines, ships, large ships, rocks and bases, several of each, as long as the picture. With them the small blasts of a base that breaks up are heard too. The Original look has `standard`. The browser has no such row. | `a` | none for the picture | none |
| Hull hits (`hullHits.look`) | What a hit looks like once the shield is down: `classic` is the original's short flash and two bits of debris; `a` throws a spray of white-hot sparks that cool to orange, lights the plating, and sends small electric arcs crawling over the hull for up to a second. A hit that the shield takes looks the same with both. In the cockpit the middle of the view stays clear, and a cloaked ship shows sparks only. The Low effects setting draws the sparks alone. The browser has no such row, and Android always keeps `classic`. | `classic` | with 100 hits a second near you: 3 draw calls instead of about 250; about 2 ms a frame on a computer that draws without a graphics card, not measured on one with | — |
| Asteroid hits (`rockHits.look`) | What a bullet or missile throws off an asteroid: `classic` is the original's short flash and two bits of debris; `a` (New) breaks off stones that carry the asteroid's own texture and stand in the light of the sector, with a little dust in its colour and a short spray of sparks. They fade within two seconds and hit nothing; a stronger shot throws more and larger ones. The Low effects setting leaves out dust and grit. The browser has no such row, and Android always keeps `classic`. | `classic`; `a` with Best looking | not measured in a battle yet | — |
| Big weapons (`heavyWeapons.look`) | Aleph Resonators, missiles with a power of 300 and more (anti-base, torpedo, nuke, cruise) and the Nova Bomb: `classic` is the original's; `a` gives a Resonator an electric head and a wound track visible from more than a kilometre away, the other missiles a burning head and embers, and the bomb a red heart that beats faster until it goes off. | `classic` | about 1 ms a frame at 3840x2160 on an Arc Pro B50 with 40 missiles, 2 Resonators and a Nova Bomb at once | — |
| Faction art (`factionArt.look`) | Your faction's own art behind the loadout, and that of the marked team behind the team lobby: `off` keeps both dark; `classic` shows the original's picture, still, in its own proportions; `a` shows the faction's emblem dim on the lobby's metal wall, drifting slowly; `b` shows it larger and brighter, with a slow light passing over it. As in the original, a team without players or with a random faction shows the bare wall. The panels, buttons and texts do not change. The browser has no such row, and Android always keeps `off`. | `a` | very little; about 12 MB of graphics memory for each faction in the match | — |
| Sector map (`sectorMap.look`) | How the small and the expanded sector map show ships, ripcord targets, orders and build sites. Both looks say the same: `classic` draws the original's coloured dots, at most seven ships a team, and its small arrows; `a` draws a plate in each team's colour with the number of ships, which lights up shortly when it changes, and rings with a slow light around the sectors you can ripcord to. Where the small map has no room for numbers (large maps, many teams) `a` shows bars that grow up to 40 ships. The Classic HUD always shows the original's marks. | `a` | none you can measure | — |
| Launch view (`launchView`) | What you see when your ship leaves a station or a carrier. `classic` is the original: three seconds from in front of your ship, looking back at the station; then the camera glides into the cockpit in one second. In those three seconds the keyboard does not steer, but mouse, stick, guns, booster and thrusters work, and no key ends it. `a` lasts as long: the camera swings slowly round your ship and slides into the cockpit from behind. `b` waits ahead, lets you fly past and follows you in. With `a` and `b` you steer all the time: steer, fire or press a view key and you are in the cockpit in 0.4 seconds. `off` shows the cockpit at once and leaves the throttle where you had it; every other choice sets full throttle when you leave a station, like the original. Not shown in VR, to turret gunners and observers, or in lessons. The browser has no such row; on Android it is not tried yet. | `a` | less than 0.1 ms a frame; about 3 ms once at the launch | — |
| Final shot (`finalShot`) | When something that can be seen ends the match, its last eight seconds are shown again from outside before the result, in slow motion around the moment itself: a base that is destroyed (the ship that fired, its missile, the base), captured or built, the last kill of a deathmatch or the last life of a side (the ship and its explosion), a flag or an artifact that is brought home. A line under the title says who did it, for example "Ann captures the Garrison". After a clock that runs out, a vote, an empty side or a technology the result comes at once. `Esc` or `Enter` skips it, for you alone, and a line at the bottom says so; `Ctrl+F1` hides the text. In a skirmish you see it wherever you are, because the server runs in your own game. On other servers also, if they keep the last seconds for it (`finalTape` in the server's settings); without that only if you were in the same sector, in space or in your pod: a client is not told what happens elsewhere. The original goes straight to the result. While it is on, the game keeps a recording of the running match in the temporary folder and deletes it when it closes, also with "Record my matches" off. Not in VR and not in the browser. | on, in every look | the result comes about 15 to 20 seconds later; up to 512 MB of disk during the match | — |
| View through alephs (`aleph.glimpse`) | The destination sector's sky — stars, planet, nebula — shows inside an aleph's funnel, so you can see where a warp leads before entering. Sky only, never ships. A ship that comes out makes it flash; one that leaves does not. With the flash behind a rock, its light stands round the rock's outline (new aleph looks only). | off | not measured | — |
| Aleph swells on passage (`aleph.transitSwell`) | The aleph's star swells as a ship comes out of it. Ships that leave do not cause it. The flash stays small: at most 0.8 of the rim radius and about 20 degrees of the view. (The large swell is native's sign of a bombed aleph and is always drawn.) | off | not measured | — |
| Aleph bomb warning (`aleph.bombPulse`) | A red pulse in the funnel alongside the bombing countdown. | off | not measured | — |
| Remodelled asteroids (`asteroids.remodel`) | Detailed rocks from the remodel pack wherever it has one; position, size, collision and spin stay as the original. The menu row only appears when a rock pack is installed. | on (with a pack) | not measured | rock remodel pack |
| Crystal Lance beam (`crystalLance`) | Crystal-race laser projectiles draw as a red beam with a white-hot core; no stock weapon uses that look, so a normal game never shows it. | off | not measured | — |

The looks with several choices have names in the start window and on the options page. The keys in brackets are what `player.json` and `--visuals` use:

| Setting | Choices |
| --- | --- |
| Aleph look | Original (`classic`), New (`a`), Gas spiral (`b`), Bent space (`c`) |
| Weapon shots | Original (`classic`), New (`a`), Flowing plasma (`b`) |
| Laser cannon | Like weapon shots (`standard`), New (`a`), Boiling plasma (`b`) |
| Shield hits | Original (`classic`), New (`a`), Ripples (`b`) |
| Mining beam | Original (`classic`), New (`a`), Golden drill (`b`) |
| Damage flash | Whole view red (`full`), Red edges (`edge`), Off (`off`) |
| Booster exhaust | One plume (`standard`), Original (`classic`), New (`a`), Wild flames (`b`) |
| Hull hits | Original (`classic`), New (`a`) |
| Base blast ring | Original (`classic`), New (`a`) |
| Big weapons | Original (`classic`), New (`a`) |
| Ship lights | Original (`classic`), New (`a`), New, stronger (`b`) |
| Faction art | Off (`off`), Original (`classic`), New (`a`), New, brighter (`b`) |
| Launch view | Off (`off`), Original (`classic`), New (`a`), Fly-by (`b`) |
| Sector map | Original (`classic`), New (`a`) |
| Chaff | Original (`classic`), New (`a`) |

## Related start options (not in the Visuals page)

These are client-only start options; they are not `visuals.*` switches and the
Visuals page does not carry them. Debris and Effects detail also have live rows
in the in-flight Ctrl+F6 panel.

| Option | Values | Default | What it does |
| --- | --- | --- | --- |
| `--fx` | `native`, `enhanced`, `volumetric`, `displaced` | Volumetric on desktop, Enhanced on Android | Explosion and smoke budget. Damaged ships, stations and missiles smoke as much as in the original on every tier (DS1); the tiers differ in how the puffs look. The heavier tiers put more smoke on screen; a player with smoke on can see less of a fight than one with it off. Measured: the raymarched tier costs about +1.5 ms scene time over native on software rendering. |
| `--sky` | `black`, `native`, `hd`, `procedural` | the saved choice; `procedural` for new players | Backdrop only: point stars and the planet poster, plus per-sector or telescope-data domes. `procedural` replaces all of that with one computed cloud, stars and a sun per sector; it can also be chosen in the menu (Visuals → Sky, key Y) and is then saved. The look of the whole game (Options → Look, Alt+L) changes `native` and `procedural`; `black` stays. `hd` needs the separate sky pack; without it the game uses `procedural`. |
| `--sky-intensity` | 0–2 | 1.0 | Brightness of the whole HD backdrop. |
| `--bloom` | `on`, `off` | `off` | Thresholded glow over bright areas; never adds detail. |
| `--soft` | `on`, `off` | `on` | Smoke fades where it meets opaque geometry instead of hard edges; Enhanced tiers only. |
| `--debris` | 0–… | saved Debris preference (0 = off) | Density of the space-dust field. |
| `--ships` | `native`, `meshy` | `native` | Art source only: same hulls, positions, sizes. |
| `--asteroids` | `native`, `imported` | `native` | Art source only: same rocks, positions, sizes. |
| Effects detail (Ctrl+F6 panel) | Low / Medium / High | platform default | Low drops soft particles and bloom. |

## The start window

The first page has Play, Settings and Modern or Classic, which is the look switch below. **Settings** shows the same values as the options menu and the
Ctrl+F6 panel, under the same names: Normal holds the common ones, Controls the keys of the F6 page, Advanced all of them by subject. **Back to default settings** resets both pages.
**Quality** sets eight graphics settings at once and never touches the look:

| Quality | What differs from Best |
| --- | --- |
| Best | nothing: the defaults of this page |
| High | distant ships in simpler shapes (`ships.fullDetail` off) |
| Medium | as High, with effects detail Low and at most 512 MB for detailed textures |
| Low | as Medium, without detailed textures |

The original look shows no detailed textures at any quality. The setting itself stays, and the new look uses it again.

Best keeps antialiasing and Detailed lighting off, as they are for a new player. Any other mix is shown as "Your own" and is kept while you try the presets.
Measured costs: [`docs/reports/START_WINDOW_LA1.md`](reports/START_WINDOW_LA1.md).

## Three ready sets

In the game: **Options → Look** goes through New (the default), Best looking and Original, sounds and HUD included. With a remodel pack
**Alt+L** changes between new and original at any moment, also in a battle. The sets below are for start options.

Copy a set into one `--visuals ...` start option, or flip the same rows on the
Visuals page. Only effects whose behaviour is proven from the code or a report
are listed.

### Like the original

Everything back to the 2000 look, plus the original's effect and sky tiers:

```
--visuals radialVisibility=off,remoteTimeline=off,viewRange=10000,subtleDust=off,simStars=off,simGlare=off,starStreaks=off,space.hdrPipeline=off,space.hdrAces=off,space.simPalette=off,space.sun=off,space.skyLight=off,space.planets=off,menu.picture=off,menu.sky=on,constructionHandoff=off,hangar.loadoutV2=off,hangar.itemPurpose=off,hud.jetSkin=off,ships.fullDetail=off,hud.preLock=off,aleph.glimpse=off,aleph.transitSwell=off,aleph.bombPulse=off,shieldHits.look=classic,miningBeam.look=classic,damageFlash.look=off,booster.look=classic,hullHits.look=classic,rockHits.look=classic,modelLights.look=classic,factionArt.look=classic,sectorMap.look=classic,launchView=classic,finalShot=off,chaff.look=classic,trail.perEngine=off,trail.softEnd=off,engine.factionTint=off,engine.glowFromThrust=off,engine.glowFade=off,engine.halfSphere=off,explosions.ejecta=off,ships.damageWear=off,stations.damageWear=off,asteroids.remodel=off,cockpit-interior=off,cockpit-displays=off,crystalLance=off,compactHud=off --fx native --sky black
```

Restart needed: yes, if Wide light range (HDR) was on (the float scene target is built at
startup).

### Best looking

Better light, engines, explosions and damage. It leaves out the switches that are a matter of taste rather than of beauty
(the Jet HUD, the cockpit cabin, the darker Muted colours):

```
--visuals space.hdrPipeline=on,space.hdrAces=on,space.sun=on,space.skyLight=on,space.planets=on,simStars=on,simGlare=on,starStreaks=on,subtleDust=on,aleph.glimpse=on,aleph.transitSwell=on,aleph.bombPulse=on,shieldHits.look=a,miningBeam.look=a,hullHits.look=a,rockHits.look=a,damageFlash.look=edge,modelLights.look=b,factionArt.look=b,sectorMap.look=a,launchView=a,finalShot=on,chaff.look=a,hud.preLock=on,trail.perEngine=on,trail.softEnd=on,engine.factionTint=on,engine.glowFromThrust=on,engine.glowFade=on,engine.halfSphere=on,explosions.ejecta=on,ships.damageWear=on,stations.damageWear=on,asteroids.remodel=on,ships.fullDetail=on --fx volumetric --bloom on
```

Notes:

- `asteroids.remodel` needs a rock remodel pack; `ships.damageWear` and
  `stations.damageWear` need the Detailed lighting. Without them nothing breaks.
- Ejecta smoke can cover other ships behind a blast; use
  `explosions.ejecta=off` if that bothers you.
- In very large battles, `ships.fullDetail=off` draws distant ships in a
  simpler way.
- `space.skyLight` acts only with `--sky procedural` and Detailed lighting.
- `space.planets` acts only with `--sky procedural`.
- The computed sky is the default. Add `--sky procedural` if you chose another one, or `--sky hd` if you have the separate sky pack.

### Slower computer

Turn off the effects a report measured as costly, and the ones that only add
drawing on top of the original:

```
--visuals explosions.ejecta=off,space.sun=off,space.skyLight=off,space.planets=off,menu.picture=on,menu.sky=off,engine.factionTint=off,subtleDust=off,starStreaks=off,ships.fullDetail=off,cockpit-interior=off,cockpit-displays=off,asteroids.remodel=off,space.simPalette=off,viewRange=10000,radialVisibility=on --fx native --sky black --bloom off
```

Also set **Effects detail** to **Low** in the in-flight Ctrl+F6 panel (drops soft
particles, bloom, and the sparks, smoke and debris of explosions), and keep Debris at 0 if you want the dust field gone.

What is proven: faction engine glow costs about +0.3 ms (software rendering); ejecta costs time only when a blast
fills the picture (`docs/reports/HYBRID_EXPLOSIONS_HX1.md`); the
native effects tier and black sky are the original's own path;
`ships.fullDetail=off` draws distant ships with their own simpler shapes, as the original
does, which costs less (from the code, not measured). The rest are off
because they only add drawing; no report measured them.

## Where the details live

- The effect table the game reads: `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs`
- A fairness review of every effect, and the reports that measured the costs
  quoted above, live in the repository root and in `docs/reports/`; the report
  written alongside this page lists them by name.
