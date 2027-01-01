# BR1: the desktop game as a web page (stages 1 to 3)

The old browser client is a second, smaller game screen that has to be kept up by hand. BR1 replaces it with the desktop game itself.
Stage 1 shows that this works: the same `Game1` compiles for the browser and runs its intro menu and Options there.

## What was done

- **One list of shared sources**: `src/Allegiance.ClientCore.Game.Web/SharedGame.props`. Both web projects use it.
- **Two web projects.** `Allegiance.ClientCore.Web` is the page, on MonoGame's own web platform (3.8.7-preview.1).
  `Allegiance.ClientCore.Game.Web` is a library on KNI, which only proves that the shared sources stay free of one framework; it has no page.
  Neither is in the solution. The desktop stays on 3.8.5.1, and the old browser client still builds.
- **Three compile symbols instead of one.** `BROWSER`: one thread, asynchronous session. `KNI`: differences of that framework.
  `SMALLGAME`: what the old browser client leaves out.
- **`HostPlatform`** answers what the machine can do: threads, sockets, desktop libraries, battles with an own server.
- **Small seams**: `ContentFiles.Open`, `TypeCharacter`, `MouseCopy`.

Offline battles, training, the benchmark, direct connect and exit are not offered on a page. Starting an offline battle another way
gives a message, not a pretended success.

## Measured (headless Chromium, software GL, local server, interpreter)

| What | Value |
|---|---|
| Compile errors in the first MonoGame build | 1 (own `#if`); no framework API missing |
| Platform and trimming findings, silenced in this project only | 559 (382 CA1416, 177 IL2xxx) |
| Program, Brotli | 6,569,809 bytes |
| Content, uncompressed, all loaded before the start | 201,447,666 bytes on disk, 180,440,966 sent (fonts, menu artwork, sounds) |
| First frame | 8.1 s |
| Frame interval in the menu | 16.7 ms median, 16.7 ms p95 |

The program fits the old limit of 14,680,064 bytes; the content does not. It has to be split into packs that load when needed.

# Stage 2: join, fly, fight, and the pod home

The page joins a server through the lobby, launches at full throttle, fires, and the pod docks by itself.
It was tested only against a local server started for each run, with guests. It is not published anywhere.

## What was done

- **Join.** Without sockets the client takes the WebSocket address of the server's listing (`Game1.Session.cs`). The page brings its own
  Brotli decoder, because .NET does not offer one there (`BrotliInput`).
- **Pod.** The old browser client fails when the pilot holds fire or steering at the loss: the held keys end the autopilot on its first frame.
  This was reproduced, and the plan's other guess (a missing own position) was not the cause. On the page the lost ship's keys count
  again once all were let go, at least 1 s after the loss (`Flight/PodHands.cs`). The desktop keeps the original's rule and has the same
  weakness; `HostPlatform.PodIgnoresHeldKeys` is the one line that would change it.
- **Files on demand.** Packs `menu`, `flight` and `beds` (the port's large sounds). Everything else is fetched when the game opens it.
  The first join shows a loading screen (`Game1.FlightContent.cs`). The graphics panel needs a flight's files and waits for them too.
- **One missing sound** is one silent sound.
- **Settings** are kept in the browser's storage. Saved game passwords are not.
- **Sky without threads**: some rows a frame, at most about 3 ms. The result equals the threaded sky bit for bit (`SkyInStepsTests`).
- **`ShotLook` and `AlephLook`** need no WebGL2 build: the page takes the desktop's derived GLSL files.
- **HUD** has the same size at picture scale 1, 0.77 and 0.5; only the scene changes. The page's zoom counts like the desktop's display scale.
- **The menu** no longer offers single player on a page.
- **`[frameprof]` counted every frame twice.** Fixed on its own; `docs/PERFORMANCE.md` says which published numbers that affects.

## Measured

Local server with 2 bots, 1280x720, one run each unless noted. Bytes are what the server sends.

| What | Value |
|---|---|
| First load (program, index, menu pack; Brotli) | 7,311,933 bytes, 80 files; first frame after 1.9 s |
| The same with the program in gzip | 9,403,202 bytes of the 14,680,064 allowed |
| Pack `flight`, starts behind the menu | 42,680,972 bytes, 820 files |
| Pack `beds`, starts with the first flight | 13,697,276 bytes, 13 files |
| Quick play to flight | 5.0 s |
| Files still fetched one by one in a flight | 7 to 34 |
| Launch | throttle 1, 94 m/s after 5 s |
| Pod: shot down one sector away, fire and steering held | docked after 51 s and 50 s (2 runs), no key pressed for it |

Frame times in flight:

| Build | Software GL (not a real graphics card) | Intel Arc Pro B50, Chrome headless |
|---|---|---|
| Interpreter | median 33 to 50 ms, p95 67 to 83 ms | median 16.7 ms, p95 16.8 ms; about 13 ms of work a frame |
| AOT | median 33 ms, p95 150 ms, stalls | median 16.7 ms, p95 16.8 ms, but stalls of up to 1 s while the sky is computed |

With the sky off, on the real card: 8.8 ms of work a frame in flight and 6.8 ms while firing with the interpreter, 11.1 ms and 4.4 ms with AOT.
AOT joins in 3.0 s instead of 5.4 s. **AOT is not used**: its program is 27,987,870 bytes in gzip, twice the limit. It also builds only without
SIMD, which makes the sky three times slower. With the interpreter, 13 of 16.7 ms leave little room; a large battle is not measured.

## Build and start

`dotnet publish src/Allegiance.ClientCore.Web -c Release` with the wasm-tools workload, then `tools/br1-web-site.cjs` adds the packs, and
`tools/br1-web-run.cjs` runs steps against `tools/p1051-browser-host --guests 1 --open 1`. After an AOT build, delete `obj` and `bin`: the
interpreter build would use the stripped files again and stop at the start.

# Stage 3: sound, one look, a larger battle, the views

A person flew the stage 2 page for a few minutes in a normal Chrome window. It loaded and joined, and flying was smooth, but the sound cracked,
the picture stood still at times after the launch, old and new sky were mixed, and the SYSTEMS list wandered.

## What was done

- **Sound.** The cracks were clipping, not late callbacks (numbers below). The page used the old mix, which adds all voices without a limiter.
  Now the desktop's own mixer runs in the browser's audio thread (`wwwroot/sound-mixer.js`, an AudioWorklet). The game sends the state of
  its voices once a frame (`Audio/PageMixOutput.cs`). It needs no SharedArrayBuffer, so the server needs no cross-origin headers. The added
  delay is one 10 ms block, as on the desktop. `tools/br1-mix-check.cjs` compares both mixers on a scripted 2 s battle: the largest difference
  is 0.000013 of full scale. The classic mix cannot be chosen on a page.
- **Music** goes through the same mixer. MonoGame's `Song` would play it in the browser's media element, outside the mixer and its limiter,
  so the game's own volume steps under voices would have to be rebuilt there. It was not tried.
- **One look.** The page has no planet pack, so the original's planet picture stood in the new sky. The page now starts in the original's
  look as a whole (`Game1.OneLook.cs`); `?look=new` shows the new one for tests. The look is set at every start, whatever is saved.
- **Sky pictures** are made ready a few rows a frame (`SlicedSkyTexture`). Until nebula and planet are both there, only the stars show. The next
  sector's pictures are fetched ahead.
- **SYSTEMS list**: directly above the sector map in low windows (every client) and in all windows on a page. The desktop wanders in the same
  way in large windows: 24 places in 24 pictures at 5120x2160 and at 2500x2050. It was left as it is there.
- **Views, AI pilot.** Every view works by its key and by a button of the page. In full screen the page also gets the keys that the browser
  keeps for itself, and it asks before it closes in a flight. The AI pilot thinks between two pictures. The AI commander exists only in
  offline battles, on the desktop too, and a page has none yet.
- **One update for each picture** (`IsFixedTimeStep = false`): a slow picture no longer makes the next one slower.
- **Files**: large surfaces are sent for when they are first drawn, plain dark until then. Sounds, large sounds and about 2,400 small files
  follow behind the flight. The port's own effect sounds are not sent while the original's look is on.

| Part | Look on the page |
|---|---|
| Sky, planet, sun, light, dust | original |
| Ships, stations, rocks | original |
| Shots, engines, shields, explosions, alephs | original |
| Effect sounds and backgrounds | original |
| Sound mix | the desktop's new one, always |
| Music | the port's own pieces |
| HUD skin | the player's choice, Modern at first |

## Measured

Intel Arc Pro B50, Chrome headless, 1280x720, local server, interpreter, one run each.

| Sound, 5 a side, 84 s of flight | Before | After |
|---|---|---|
| Highest value of the mix (1.0 is full scale) | 6.41 | 0.89 |
| Samples at or above 1.0 | 289,522 | 0 |
| RMS, quiet / fight | 0.50 / 0.49 | 0.10 / 0.05 |
| Share below 60 Hz, quiet / fight | 44 % / 50 % | 5 % / 20 % |
| Gaps over 1 ms | 1 | 0 |
| Late sound callbacks | 0 of 4,028 (1 in another run) | not used any more |

| First 30 s of the same flight | Before | After |
|---|---|---|
| Longest frame at the launch | 1,550 ms | 283 ms |
| Longest later frame | 350 ms | 117 ms |
| Loading screen before it, longest frame | not compared | 717 ms |

| 25 a side | Before | After |
|---|---|---|
| At home | median 16.7, p95 16.8 ms; 14.6 ms of work | median 16.7, p95 16.8 ms; 9.7 ms of work |
| In the fight, 42 to 46 ships in the sector | median 33.3, p95 33 to 67, worst 550 ms; 26 to 33 ms of work | median 16.7, p95 16.8, worst 83 ms; 13 to 17 ms of work |

Where the time went in the fight, measured with a profiler that makes everything slower, just before the last change: effect billboards 23 %,
the scene pass itself 16 %, draw calls 16 %, ship poses 12 %, HUD 11 %, engine flames 5 %, AI pilot 4 %. The billboards were then rewritten.
What is left is spread over many small parts, so there is no other single cheap win. AOT was measured in stage 2: a program twice the allowed size,
faster while firing and slower in plain flight.

| Join over a throttled 25 Mbit/s line, full compression | Stage 2 | Now |
|---|---|---|
| First load (program, index, menu pack; Brotli) | 7,311,933 bytes | 7,317,018 bytes |
| Everything until the ship flies | about 50 MB | 17,668,929 bytes |
| Behind the flight, first 12 s | 13.7 MB | about 47 MB |
| Files that stopped the game while they came | 7 to 34 | 0 in this run, up to 13 in a large battle |

The 50 MB were mostly sounds (18.2 MB), rock surfaces (17.9), one station surface (5.7), models (3.1) and explosion films (2.6).

The canvas has the window's real pixels: 5120x2050 in a maximized window on a 5120x2160 screen. There a picture takes 33 ms (median, headless).
Headless Chrome needs 231 ms at 2500x2050 and 16.7 ms at 2560x2050; this was not seen in a normal window.

## Open

- The fight of 25 a side holds 60 frames a second with nothing to spare: up to 17 ms of work for 16.7 ms. Larger battles were not measured.
- The first picture after the launch takes 283 ms, and one frame of 117 ms comes about 17 s later; the second is not explained. The loading
  screen before the launch stands still for up to 0.7 s at a time.
- The new look on the page needs a planet pack in a size for the web, then the new ships.
- The new mix was compared by numbers and recordings, not yet by ear on the page.
- Passkey sign-in is offered in the menu but was never tried on the page; only guests were tested.
- At 640x360, help, the key list and the leaderboard run off the right edge.
- Not checked: other browsers, phones, a flight longer than about four minutes.

## 1.0.2 on the page (2026-12-31)

The page compiles the 1.0.2 work. It still starts in the original's look; `?look=new` shows the new one.

| 25 a side, real card, headless | Result |
|---|---|
| At home and on the way | median 16.7, p95 16.8 ms; 7 to 10 ms of work |
| In the fight, 41 to 46 ships in the sector | median 16.7, p95 16.8, worst 83 ms; 13 to 16 ms of work |
| Join, server on the same computer | 3.7 s |
| First load | 7,739,839 bytes |

- The first run stood still for 1.4 s on the way to the front: the new engine glow measures the nozzles of every ship in the
  background, and a page has one thread. A page does not measure them now, so the half spheres are missing in its new look until
  they are measured ahead.
- The original's cloud behind the menu is made ready in small steps, like the skies of the flight.
- Packs: the fonts of the menu and the Classic HUD are in the first one; the new explosion sounds, all weapon sounds and a pack of
  voices come behind the flight. 4 to 5 small files still came late in a battle.
- The explosion sparks stay off on a page; their cost there is not measured.
- Seen in the new look: menu picture, computed sky, shots; one frame of 483 ms after the launch. Not checked there: sky events, the new
  explosions, asteroid hits, planets, new ships.

## Changing over, watching, and the first minute (2026-12-31)

- The page starts in the player's own look (new by default). The original's ships and sky stand in; each ship changes when its remodel has come,
  sky, sun, light and planet change together (`Game1.NewSky.cs`). Over a simulated 50 Mbit/s line the first ship changed 11 s after the take-off, the sky after 19 s.
- `?play=1` starts quick play, `?watch=1` quick play with the AI pilot and the director camera. The watch link opens in the best look (`&look=original` keeps
  the original's); it does not step down on a slow computer yet. Its
  visitor starts in a fighter, the Ga'Taraan one where the side has it. The server has to allow the AI pilot.
- Long pictures in the first minute did not come from the network. The 6,016 faint stars of a sky were placed in one step, 0.13 to 0.32 s for every
  sky that got ready; stars and rows now come in pieces of 64, with the same result. The graphics programs of a recorded match are prepared while the
  page loads (`tools/br1-shaders`, `shaders.json` beside `index.html`; without the file nothing changes).
- The look through an aleph read the skies of two sectors at once, 8 MB files, and a page waits for every one: 6 s in one run, 41 s in another with a busy
  line. It opens now when the sky behind it is ready (`AlephGlimpseRenderer.Here`, `.Shown`). Measured with a simulated 50 Mbit/s line: in the
  battle no picture over 0.1 s, except one of 0.27 s, the first, under the start picture as it fades.
- One start picture stays from the first moment until the director's first picture or a menu, with a line from the game (`Game1.LoadingLine`). The same picture
  is the preview of a shared link; it needs the public address: `tools/br1-web-site.cjs --address https://HOST/play/`.

## Phones, and one code for both (2027-01-01)

- On a phone the game stopped while it loaded: the touch button for less throttle had a sign the fonts do not hold, and on a narrow upright picture the
  director's line was shortened for ever. Both are mended for every version (`Game1.Touch.cs`, `DirectorHudView.Shortened`).
- The touch buttons show up with the first finger on the glass, not because a screen could be touched (`HostPlatform.TouchButtonsWaitForFinger`).
- The watcher's buttons stand above the director's chat line, and each stays on one line (`game.css`).
- Checked at 360x680 with three device pixels to a point, and at 1600x900: each joined a real match and ran 45 s without a stop. The public page was flown on one real
  phone. Texts and buttons are still laid out for a computer there.
- `ContentFiles.Open` names MonoGame only when a file is opened, so that programs without it can use the class.
- Desktop, page and the Host page (HO1) are one code since this day.
