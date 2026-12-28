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

## Build and start

`tools/br1-web-content.py` fills `wwwroot/Content` (ignored by git), `dotnet publish` builds the page, and `tools/br1-web-menu.cjs` walks the
menu and saves pictures and the log.

## Open for stage 2

- Content packs and compressed sounds. Sounds are 83 MB and the game goes silent when a single file is missing.
- The page cannot join a server yet: `WebSocketTransportFactory` throws.
- Settings are not kept between visits.
- Briefing pictures use Brotli, which .NET does not have in a browser.
- `ShotLook` and `AlephLook` have no WebGL2 build yet.
- The generated sky needs a second thread, so a page shows a black one.
- MonoGame draws star points as points; their size in WebGL2 is not checked.
- The menu subtitle still offers single player, and below about 540 lines the menu's texts overlap.
- Not checked: mouse, typed text, audible sound, a real graphics card, flight, and the same HUD at picture scale 1, 0.75 and 0.5.
