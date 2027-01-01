# AllegianceCore

![A fighter opens fire in front of a planet, in the middle of a battle](docs/images/battle-1.0.1.jpg)

**AllegianceCore** is a from-scratch C#/.NET 10 port of **Microsoft's
_Allegiance_** — the 2000 space-combat RTS/team shooter Microsoft released as
open source (MIT, July 2017). It reproduces the game's simulation, wire
protocol and data formats in modern C#, with no Windows/DirectX/COM machinery
to lean on.

Today it ships a **playable MonoGame client** (Windows, Linux and macOS Apple
silicon; an **experimental** Android build is not complete and has no release
download), a **browser client** (WebAssembly + WebGL, served by the lobby at
`/play/`), **offline single player** (Skirmish, the native training
missions, spectating), a **dedicated TCP server**, a **lobby**, **autonomous
bots** and an **MCP bot driver**. Everything is cross-checked against the
445k-line native C++ source (`src/`), with wire messages byte-exact.

## See it in action

- [**200 vs 200 Space Battle**](https://www.youtube.com/watch?v=vcMQk9N3xCw): the trailer, recorded in the game
- [**No One Said It Was Going to Be Easy**](https://www.youtube.com/watch?v=11mko1k4nJY): one fighter in a battle of about 120 pilots, in 5K
- [**Press F2 – The Game Films Itself**](https://www.youtube.com/watch?v=AbAvuj8sF58): the automatic camera
- [**Watch Yourself Fly**](https://www.youtube.com/watch?v=iEG8ekVaTrg): V, Shift+V and F11, three ways to see your own ship

The new look and the original one are one key apart (Alt+L, with a remodel pack):

![The same flight in the new look and, one key later, in the original look](docs/images/look-switch-1.0.0.jpg)

## What works today

**Playing**

- **Single player, offline**: Skirmish against bot teams (both races, size,
  technology, difficulty, game speed Normal/Fast/Showcase), with an AI
  commander or **you** as commander. A match starts with you **flying a scout**
  outside your base, on a side drawn for each match; **Quick Skirmish** on the main
  menu does that with one key. **Start: Watching** shows the whole
  battle (free camera, ship/station orbit, "hottest fight" follow) and lets you
  drop in, or travel between sectors. Pause with Ctrl+P.
- **Training**: the native training set runs offline on an embedded host:
  Basic Flight, Basic Weaponry, Enemy Engagement, Command View, Practice Arena,
  Nanite and the Free Flight dev mission, with the Introduction and its slideshows.
- **Multiplayer**: lobby server discovery (sort/find), ready check and
  briefing, scoreboard and pilot info. After game over a scoreboard
  intermission runs, then the next match starts automatically. A lobby web
  page lists live games with a **Join** link (`allegiance://`) that opens the
  installed client and asks before joining; password-protected games ask for
  the game password in the client, never in the link.
- **In the browser (preview)**: the same game client runs as WebAssembly in
  Chromium-based browsers. **Play now** on the lobby page joins as a guest
  (an optional account keeps your name): pick a side, fit a ship in the hangar
  and fly, with the full keyboard table, mouse flight and both HUD styles.
  Art streams per sector, on-screen first, so flight starts before every
  texture has arrived.
- **Perpetual battle**: a public server preset runs one never-ending 5v5 on a
  map rotation with random civilizations. Bots on a separate host fill empty
  seats and step aside when a human joins, browser or desktop
  ([`docs/PUBLIC_PERPETUAL_BATTLE.md`](docs/PUBLIC_PERPETUAL_BATTLE.md)).
- **Showcase**: the intro's Showcase entry launches big AI battles (Small
  5v5 up to Grand 200v200 at Showcase pacing) plus the fixed-seed settings
  tune (seed 729, 5v5, 150 s ×3) that suggests and applies graphics settings.
  Every match ends with a performance panel beside the game-over tables —
  fps/1 % low, frame-ms percentiles, time dilation, ships in view and the
  one-number Showcase score (ranked only for the fixed tune) — with an
  optional settings Apply. Sharing results is opt-in and anonymous.

**Client**

- Flies, fights, docks, mines, warps and ripcords against a real server.
  Cameras: cockpit, chase, turret, missile and external.
- **Native HUD**: the original's radar contacts and icons, brackets, target
  pane with a live 3-D model preview, own-ship gauges, equipment pane, flight
  indicators, console text, chat, warnings and damage flash. Fonts and anchors
  follow the native layout. A **Modern HUD** skin offers scaling (75–150 %) and
  a colour-blind safe palette; Shift+F12 switches skins in flight.
- **Loadout screen**: hulls, slots and parts side by side with native stats and
  better/worse arrows, the mount highlighted on the rotating ship, mouse, keyboard
  and controller; the original screen stays one option away.
- Command view, minimap and starmap, order/command icons, investment,
  loadout and teleport panes, quick chat, and native UI and simulation sounds.
- **Two looks, one game**: the new look is the default, with a computed sky, a sun and a planet that turns in each
  sector, and new shots, shields, engines, alephs, explosions and sounds. **Options → Look** goes through New, Best looking and
  Original, which has the ships, sky, effects, sounds and HUD of 2000. Rules, sizes and collisions are the original's in both.
- **A start window** comes first, light or dark like your desktop: Play starts at once, Modern or Classic is one click, and Settings holds quality, window,
  resolution, monitor, VR headset, sound and mouse, with a Controls tab for every key, an Advanced tab for every other switch and a way back to the defaults. The game fills your monitor
  without a border unless you choose otherwise. `--start-window` brings a switched-off start window back; `--safe-settings` helps when a
  picture does not work.
- **Remodelled ships, stations, missiles, probes and asteroids** come as a free pack that the game downloads itself
  (main menu, Options): a standard pack for 4 GB graphics cards and a full pack for 6 GB and more. With a pack, **Alt+L**
  changes the whole look at any moment, also in a battle.
- **Every effect has its own switch** in Options → Visuals: volumetric explosions, damage that shows on remodelled hulls,
  engine glow, a cockpit cabin and many more, with their defaults in [`docs/VISUAL_OPTIONS.md`](docs/VISUAL_OPTIONS.md).
  The in-flight panel (Ctrl+F6) has effects detail, antialiasing (Off/2×/4×/8×), upscaling and texture memory.
- **AI pilot and AI commander**: Alt+P lets a bot fly your ship while you watch, Alt+E hands over your side's command in a
  skirmish. A weekly challenge, match recordings, and your own HUD skins, models and sounds from folders.
- Keyboard, mouse, joystick and gamepad, all rebindable (F6, or Controls in the start window). F1 shows every key.
- Crash-safe: a rolling log plus a crash log on every run, and missing
  optional art never takes the game down.

**Server and simulation**

- Boots a real core, runs missions and ticks the full simulation: economy and
  research, mining, construction (constructors build on real rock sizes),
  docking, shields, combat, missiles, chaff, mines, probes, cloak, friendly
  fire, ejection, lifepods and rescue probes. Also aleph warps with the native
  trigger cone, ripcord, and the finale/last-base endgame.
- Scales to **200v200**: the native prioritised ship-update budget, a pooled
  transport, parallel per-player update builds, and EVE-style **time
  dilation** under load. See *Recommended settings* below.
- **Wire protocol**: the FEDMSG framing and game messages are reproduced
  round-trip and byte-exact against the native reference. Port-only messages
  are being retired in favour of native ones.

**Bots**

- Headless bots fly real missions through `tools/allegiance-mcp`, an MCP
  server that spawns scenarios and full showcase matches.
- A research commander picks tech and issues attack and repair orders. An experimental, default-off
  mode (`ALLEGIANCE_BOTS_CIV_STRATEGY=1`) plans research and fleets from each
  civilization's own strengths; the 200v200 rig decides whether it becomes the
  default. Bots
  run strike waves on the softest enemy station with defend escorts, plus
  cloak, nanite repair support, chaff/probes/mines, ammo trips and
  medevac/rescue-probe drops. Skirmish uses the same bots.
- **How a bot match plays**: like chess, a match has three phases.
  - **Opening**: under native fog of war, scouts sweep the map sector by
    sector until they find the enemy base. Miners start the economy and the
    commander starts research.
  - **Middlegame**: the fleets stage and meet in the contested sector. Pilots
    eject, get rescued and relaunch in better ships as research unlocks them.
    Strike waves hit the softest enemy station.
  - **Endgame**: once research matures, the finale arms. Bombers refit, mass
    and strike the enemy home. If no base falls, the side with more kills at
    the deadline wins.

**Verified against native**

- Every ported rule cites the original C++ `file:line`. The corpus-backed
  suite parses 210 real `.igc` maps exactly. The fast test tier alone runs
  about 14,000 tests, and CI builds every tool project and the player bundles.

See **[`docs/GUIDE.md`](docs/GUIDE.md)** for the full guide: prerequisites,
getting the original art, building/running everything, client flags, testing,
architecture, and troubleshooting.

## Parity status

How much of the original game's behaviour the port reproduces, as of 2026-11-22: **98.20 %
weighted, 1,802 of 1,839 tracked rules** across all matrices. Each row of the
[matrices](docs/parity/) cites the native source, and a row only earns credit with production code and
a test. [`scripts/parity-scorecard.py`](scripts/parity-scorecard.py) validates them and produces these
numbers, weighting rows by importance.

| Area | Weighted | Rows complete |
|---|---:|---:|
| Core game systems (`parity-matrix.csv`) | 99.61 % | 685 / 691 |
| Lobby | 98.75 % | 30 / 31 |
| Simulation rules | 99.03 % | 800 / 808 |
| Effects | 100.00 % | 8 / 8 |
| Sound engine | 100.00 % | 22 / 22 |
| Bots | 100.00 % | 21 / 21 |
| AllSrv admin UI | 100.00 % | 16 / 16 |
| Training missions | 92.79 % | 213 / 235 |
| Model tools | 100.00 % | 7 / 7 |
| **All matrices** | **98.20 %** | **1,802 / 1,839** |

Work is ongoing, so these are not final. The core matrix gained 20 rows since the last count; its six
open rows are loadout features (saved custom loadouts, filling the cargo hold on Default, restoring the
last loadout, turret gunner seats, and two server buy rules). Eight simulation rows are partial: three (tick order,
collision order and broadcast order) are implemented behind default-off flags and stay partial until a
200v200 comparison decides them, and five failed the P904 certification (the cluster-site callbacks
and the IGC dump/export paths are not reached the way native reaches them). Model tools earn offline-tool credit: their export/import and optimize commands
write native assets the game loads. Text-MDL compilation and the native test viewer use approved
glTF design replacements; the broken native animation compressor is excluded as a bug.
See the [modding workflow](docs/GUIDE.md#model-modding) for commands and format limitations.
Task reports are in [`docs/reports/`](docs/reports/).

## Download and play

**Which download?**

| | Normal edition (about 0.5 GiB) | Complete edition (about 1.8 GiB) |
| --- | --- | --- |
| Windows x64 | [Installer](https://github.com/dominusbelial/AllegianceCore-public/releases/latest/download/Allegiance-win-x64-setup.exe) | [Installer](https://github.com/dominusbelial/AllegianceCore-public/releases/download/v1.0.2/Allegiance-win-x64-complete-setup.exe) (1.0.2) |
| Linux x64 | [AppImage](https://github.com/dominusbelial/AllegianceCore-public/releases/latest/download/Allegiance-linux-x64.AppImage) | [Portable `.tar.xz`](https://github.com/dominusbelial/AllegianceCore-public/releases/download/v1.0.2/Allegiance-linux-x64-complete.tar.xz) (1.0.2) |
| macOS Apple silicon | [Portable `.zip`](https://github.com/dominusbelial/AllegianceCore-public/releases/latest/download/Allegiance-osx-arm64.zip) | [Disk image `.dmg`](https://github.com/dominusbelial/AllegianceCore-public/releases/download/v1.0.3/Allegiance-osx-arm64-complete.dmg) (1.0.3) |

It is the same game. The **normal edition** is the one to take if you are not sure; it fetches the remodelled
ships later, in the game. The **complete edition** has all new ships and the sharpest textures inside, loads
nothing later, and is best with a graphics card of 6 GB or more.

Download the Windows x64 setup `.exe`, Linux x64 AppImage, or a portable bundle from
[GitHub Releases](https://github.com/dominusbelial/AllegianceCore-public/releases).
Windows setup installs per-user by default; Linux users can make the AppImage
executable and run it. Portable `.tar.xz` (Linux) and `.zip` (Windows) downloads
remain available: extract the whole folder and run `allegiance.sh` or `play.bat`.
On macOS Apple silicon (macOS 14+), open the ZIP and drag the `.app` to Applications.
For the complete edition, open the `.dmg` and drag the app to Applications before you start it;
the copy can take about five minutes.
Every format includes .NET, native artwork and sky; no SDK, git or `local.env`
is needed. Start without arguments for the intro screen; Single Player → Skirmish
works offline. See the included `README-PLAYERS.txt` for installation, unsigned
SmartScreen/Gatekeeper steps and multiplayer configuration. F1 shows help; F6
rebinds keys. Verify downloads against the release's `SHA256SUMS.txt`.

The latest release is **v1.0.3** (2027-01-01); each release's notes list what changed. To join a
web-listed game, install the client first, then use the lobby page's **Join** link. For local
packaging and the release checklist, see
[`packaging/README.md`](packaging/README.md).

The browser client is not part of the release downloads: a lobby serves it from a published
browser generation. How to build, publish and host one (cache headers, TLS proxy, guest admission,
rollback) is in [`docs/BROWSER_HOSTING.md`](docs/BROWSER_HOSTING.md).

## Quick start

> P811 — the fastest way to stand up the whole ecosystem (server + lobby +
> optional bots + optional client) is `scripts/dev-stack.sh up|down|status`;
> see **[QUICKSTART.md](QUICKSTART.md)**. `GLOSSARY.md` is the kept-current
> per-domain index of the codebase.

Prerequisites: the **.NET SDK 10.0.405** (CI pins this exact version) and a
clone of the **original game art**.

```bash
# 1. Set up the .NET SDK (adjust to your install)
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$PATH"
dotnet --version        # must print 10.0.405

# 2. Get the original art (not included in this repo), plus the optional old sky pack
git clone https://github.com/FreeAllegiance/Artwork ../Artwork
git clone https://github.com/dominusbelial/AllegianceCore-sky ../AllegianceCore-sky   # only for --sky hd and the galaxies of the black sky

# 3. Copy the local config template and point it at both (absolute paths;
#    UNCOMMENT the lines — remove the leading '#')
cp local.env.example local.env
#    ALLEGIANCE_ARTWORK_PATH=/absolute/path/to/Artwork
#    ALLEGIANCE_SKY_PACK_PATH=/absolute/path/to/AllegianceCore-sky

# 4. Build
dotnet build AllegianceCore.slnx

# 5. Create a server config and point artPath at your Artwork checkout
cp src/Allegiance.Server/server.example.json src/Allegiance.Server/server.json
#    edit server.json: "artPath" -> your Artwork path (and pick a games[] map)

# 6. Run the server
dotnet run --project src/Allegiance.Server -- --config src/Allegiance.Server/server.json

# 7. Run the client, pointing at the server
dotnet run --project src/Allegiance.ClientCore.MonoGame -- 127.0.0.1 6073 "My Pilot"
```

For **offline single player**, after the whole-solution build and artwork setup,
run the client without host/port arguments and choose **Single Player → Skirmish**.
The client owns the local server and bot driver. Select both races, size,
technology and difficulty; **Ctrl+P** pauses/resumes and **Ctrl+F10** ends the game.
A downloaded player bundle includes everything needed for this mode.

**What you should see:** the client logs on and opens the **READY CHECK** screen. Pick a
team, press **Y** to ready up — a game starts once every team with a player in it is ready,
so alone you start right away — and after a 15 s countdown you launch into space.
After game over, connected players enter the next match automatically: a default
30-second scoreboard intermission, then the normal 15-second briefing. See
[automatic next-match configuration](docs/NEXT_MATCH.md) to change or disable it.
Both timers follow simulation time under dilation.
**F1** shows every key; **F6** rebinds them.

The client and server need the art to render/run; `local.env` keys mirror the
`ALLEGIANCE_ARTWORK_PATH` / `ALLEGIANCE_SKY_PACK_PATH` / `ALLEGIANCE_NATIVE_SRC_PATH`
environment variables (`local.env` is gitignored — never commit machine paths). The sky
pack is optional and not part of the downloads: the normal sky is computed and needs no pictures.

## Recommended settings (what we run for 200v200 tests)

This is the configuration we use for our 195v195 "march" battles (two full fleets
travelling the map and meeting at Alderan, with the economy running). It's tuned for
big battles on a LAN; a small game runs fine on the defaults.

Since P887 the performance baseline below **is the server default** — a fresh server
already runs it, so the 200v200 config only needs the per-IP connection limit and the
map (the ~390 bots all originate from ONE Mac bot host, and the default per-IP
ceiling of 64 would refuse them):

**Server** — add these to your `server.json` (use the `m2xspiderw.igc` map for the
showcase battles below):

```json
"transport":    { "maxConnections": 2048, "maxConnectionsPerIp": 1024 },
"liveSettings": { "timeDilation": "auto" }
```

…or set them per run with environment variables (same effect, no file edits):

```bash
ALLEGIANCE_TRANSPORT_MAX_CONNECTIONS=2048 \
ALLEGIANCE_TRANSPORT_MAX_PER_IP=1024 \
dotnet run -c Release --project src/Allegiance.Server -- --config src/Allegiance.Server/server.json
```

- `maxConnectionsPerIp` (default 64) is raised to 1024 for the big battles — the
  default is a sane limit for a public server but would refuse the rig. Leave it at
  64 for anything internet-facing.
- Server GC is on by default.
- `timeDilation: auto` (the default) is EVE-style slow motion under load: when one crowded
  sector makes ticks run long, the game slows slightly instead of stuttering. In our 200v200
  tests it kept every tick under 150 ms with no disconnects, at about 0.92× speed on
  average (0.73× at the heaviest moment). Set `"off"` to disable.

### Optional UDP transport

TCP pool remains the default. For the experimental UDP listener, mixed clients,
and client fallback, see [UDP transport configuration](docs/UDP_TRANSPORT.md).

### Performance settings (the P887 baseline)

These are the server defaults that make up the measured performance baseline. Every
future change is A/B'd on the 200v200 rig **on top of this baseline**.

| Setting (default) | What it does | Rig evidence (batch → result) |
|---|---|---|
| `broadcast.immutableSnapshot` + `broadcast.encodeOnce` (on) | Capture owned wire data on the sim thread, encode each ship once per snapshot, publish off-thread. Payloads byte-identical. | b42 vs b39: clash-peak tick 44 ms vs 71–80 ms; tick overruns ~1k vs 22–40k |
| `broadcast.parallelBuild` (on for large games) | Builds each player's updates in parallel (byte-identical output). The P889 sizing resolver keeps a **small** game serial and uses up to cores−1 builders at the rig's player counts. | P603: byte-identical payloads; clamps to cores−1 |
| `broadcast.shipUpdateModel: "native"` (native) | Uses the original game's prioritised ship-update budget (native parity). | P604: native parity, ~1/5 the bandwidth of `port` at 400 players |
| `sim.nativeGotoPlan` (on) | Native NPC GotoPlan steering (native parity). | b52/b55: perf neutral (16.2 ms median tick), more station kills |
| `transport.mode: "pool"` (pool for large games) | Serves all connections from a send-worker pool (≈ core count at the rig's scale; the P889 resolver keeps small games on thread-per-peer) instead of one writer thread per peer. | P605: workers default ≈ core count |
| Server GC (`ServerGarbageCollection`) | Server-grade garbage collector for the dedicated server. | baseline b55: worst GC pause 36 ms at 394 connections |

P863 (b50 vs b49) — median tick 35.8 → 16.3 ms, TiDi windows 5.6 % → 0.6 %. Current
baseline (b55, 200v200): median tick 16.2 ms, window p95 ≈ 20 ms, 0 overrun
windows, worst GC pause 36 ms at 394 connections.

**Not running the rig?** Since P889 the server sizes its pools from cores ×
expected players × a `hostProfile` (`dedicated` or `shared`), so a 20-player
server no longer starts a 200v200 pool, and single-player skirmish/training
declare themselves `shared` (cores reserved for the renderer and the bot
driver). The client can measure your own machine (`--calibrate` / the Showcase
menu's "Calibrate this machine") and save the winning sizes. See
[Running on your own hardware](docs/PERFORMANCE.md#running-on-your-own-hardware-p889).

**Options that stay off, and why:**

- `broadcast.interestTiers` — per-viewer interest rates. Halves update age (0.22 s)
  for +40 % bandwidth and +6–18 ms peak tick (b39–b43); not worth it at the baseline.
- `sim.nativeBroadcastOrder` (SIM-0141, native parity) — +7 ms/tick median on b51;
  re-test after P863b; adopt if < ~2 ms.
- `receive.decouple` — off; local A/B only (P673), never A/B'd on the rig.

Inbound decoding can also run on the existing receive workers with
`"receive": { "decouple": true }` or `ALLEGIANCE_RECEIVE_DECOUPLE=1` (default off;
the environment overrides config). Commands still apply at tick boundaries in
peer-id/arrival order, with bounded fair carry-over. For diagnosis, add
`"measure": true` to that section: `[inbound]` reports each tick's message
counts/bytes by fmid and peer, and `[inbound-window]` retains a 100-tick histogram
including drain time. These detailed logs are opt-in. See the
[P673 report](docs/reports/P673_RECEIVE_DECOUPLE.md) for local A/B evidence.

**Private games (by invitation, P854)** — a host can restrict a game to an
invitation list by adding per-side lists to that game's entry in `server.json`:

```json
"games": [
  { "name": "Members Only", "map": "XXV_simple.igc", "teams": 2, "civIds": [1, 3],
    "sideNames": ["Alpha", "Bravo"],
    "sideInvitations": { "0": ["PilotA", "PilotB"], "1": ["PilotC"] } }
]
```

`sideInvitations` maps a side index to the list of players allowed to join it
(matches native `MissionParams::nInvitationListID` + the per-row
`(iTeam, szSubject)` SQL invitation lists; the port loads them from config at
mission assembly instead of SQL). In a **squad game** (`"squadGame": true`) each
entry is a **squad name** matched against the player's active squads; otherwise
each entry is a player **callsign**, matched case-insensitively — exactly native
`CFSSide::IsInvited` (fsside.cpp:34-64). A player invited to no side is refused
at mission entry (`DPR_PrivateGame`); a player invited to one side cannot join
another. Empty/absent = a fully public game (the default).

**Client** — always a Release build; join *before* bots spawn so you see the whole battle:

```bash
dotnet run -c Release --project src/Allegiance.ClientCore.MonoGame -- <server-ip> 6073 "My Pilot" --window 2560x1440
```

In game: **F1** shows the live key bindings, **F6** opens Controls to rebind keys.

**Bots (optional)** — `tools/allegiance-mcp` is an MCP server that drives real bot
clients. A 200v200 is one tool call:

```json
{ "tool": "spawn_scenario",
  "args": { "preset": "showcase", "target_sector": "Alderan", "size_scale": 13, "mode": "march" } }
```

`size_scale` 13 ≈ 195 per side; `mode: "march"` (the only battle start since P795
removed the arena mode) launches each side at home and sends wings through different
alephs to converge on Alderan. ~390 bots are a heavy load: run the bot tool on its own wired machine,
not on the server or the machine you play on.

## Performance: the 200v200 baseline

Compare session scores with the [Allegiance Index (AIX)](docs/PERFORMANCE.md#allegiance-index).

**Target.** Two full teams of ~195 players each (≈ 394 connections) playing complete matches unattended: economy,
research, scouting, strike waves, finale, game over, then the next match. The server ticks at 20 Hz, a 50 ms budget per
tick; a busy window passes at p95 ≤ 40 ms and p99 ≤ 50 ms.

**How we measure.** A mini PC (Ryzen 9 6900HX, Native AOT server in Docker) runs the server. 390 bots run on a separate
machine over wired Ethernet. Each change is an A/B batch of 2–3 full matches, never cut mid-match. The server's 5-second
`[tickprof]`/`[gcprof]` windows give tick time, GC pauses, heap and time dilation. We also check that the battle stayed
real (kills, station kills, research, strikes, disconnects). New ideas ship behind a default-off flag and are kept only
if the A/B improves without changing native behaviour.

**How it started vs. now:**

| | Start (Oct 9–12, 2026) | Now (rig batch b55) |
|---|---|---|
| Load | ~94 players already used 93 % of one core; 301 players ran at 60 % speed | 394 connections at full speed, 0 windows behind |
| Tick time | p95 1.2–1.8 s at 392 players (GC storms) | median 16.2 ms, window p95 ≈ 20 ms |
| Worst GC pause | multi-second stalls | 36 ms |

The steps in between: parallel per-player updates, a send-worker pool, the original game's ship-update budget, server
GC, time dilation, an immutable encode-once broadcast snapshot, and the big-fight tick budget. These settings are now the
**baseline**: every later change is measured against them. The full story, numbers per step, and the options we tested
and left off are in [docs/PERFORMANCE.md](docs/PERFORMANCE.md).

## More

- **[Sky pack](https://github.com/dominusbelial/AllegianceCore-sky)** — the older sky, a separate download (star field,
  nebulae, deep-field galaxies, distant and giant sky objects; NASA/ESA/Hubble/Webb imagery,
  credited). Clone it and set `ALLEGIANCE_SKY_PACK_PATH` (see Quick start).
- **Remodel pack (optional, for testing)** — a second look for ships. Set `ALLEGIANCE_REMODEL_PACK_PATH` and press
  **Alt+L** in a match or the hangar to switch the whole look, new or original; **M** in the [Hull Inspector](docs/HULL_INSPECTOR.md) swaps one.
  Classic stays the default. Once packs are published, the game gets them itself: **Options → Remodelled Ships**.
- **[Editing a core](docs/EDIT_A_CORE.md)** — change one value (a gun's damage) in the game's
  core file and play the result: `tools/core2txt` and `tools/corecheck`, step by step.
- **[Full guide](docs/GUIDE.md)** — everything: art paths, Docker, the experimental
  Android head, client flags, testing, architecture, troubleshooting.
- **[Browser hosting](docs/BROWSER_HOSTING.md)** and the
  **[public perpetual battle](docs/PUBLIC_PERPETUAL_BATTLE.md)** — serving the browser client
  and running the always-on public game.
- **[Modern Allegiance: the plan](docs/plans/MODERN_ALLEGIANCE_PLAN.md)** — where the project goes next: phases, tasks and good first issues.
- **[Sound design: vision, roadmap and pipeline](docs/SOUND_PIPELINE.md)** — new sounds are next. How they get made and chosen, and how to
  try your own in the game today.
- **[Contributing](CONTRIBUTING.md)** — build/test steps, the native-reference
  rule, coding conventions, PR checklist.
- **[Security](SECURITY.md)** — reporting and the server's known non-hardened
  areas (it is a LAN/demo-grade server).
- **[Licence](LICENSE)** — MIT. Original-game logic derived from Microsoft's
  Allegiance (MIT, relicensed by Microsoft in 2017). The original game art comes from the
  [FreeAllegiance Artwork](https://github.com/FreeAllegiance/Artwork) repository, also MIT
  (Copyright (c) 2017 FreeAllegiance); release downloads and the browser build redistribute it
  under that licence. See **[`NOTICE`](NOTICE)** for both required notices, which ship with
  every download. The optional Meshy HD texture pack is not covered by MIT (Meshy's own terms)
  and is never bundled; it stays a separate optional download.
- **[Credits](CREDITS.md)** — third-party imagery and effect art attributions.

Optional art packs (e.g. alternative ship models) are **not** included in this
repository; see the full guide for how to add one.
