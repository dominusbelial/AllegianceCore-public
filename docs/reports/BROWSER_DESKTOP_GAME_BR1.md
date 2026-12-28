# BR1 stage 1: the desktop game as a web page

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

## Open

- Joining sends 43 MB after the menu. The old client's whole join was under 14 MB. Rock textures (18 MB) and sounds (15 MB) are the largest parts.
- Passkey sign-in is offered in the menu but was never tried on the page; only guests were tested.
- At 640x360 the main menu, server list, options and credits can be read. Help, the key list and the leaderboard run off the right edge.
- The SYSTEMS panel changes its place in flight and covered the AFTERBURNER lines in one picture. This is shared code, not the page's.
- One run ended with "Page crashed" after 195 s in software GL. It did not happen again.
- Not checked: audible sound, mouse, typed text, other browsers, phones, a large battle, a flight longer than about four minutes.
