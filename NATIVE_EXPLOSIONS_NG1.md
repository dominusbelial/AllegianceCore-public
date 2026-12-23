# NG1: probe, aleph-bomb and blast-round explosions

Three explosions that native draws were missing from the port. They now appear on Desktop and Browser, always on, with
the existing explosion art and sounds. Damage and blast radius are unchanged, and so are the five existing senders.

| Case | Type | Where | Who sees it |
| --- | --- | --- | --- |
| Probe shot, expired or out of ammo | `SmallShip` (3) | where the probe stood | clients that know the probe |
| Aleph bomb going off | `BigShip` (4) | the far mouth; also the bombed mouth for a dual bomb | sides that have seen the bombed aleph |
| Gun round with blast power, on impact or burnout | `Missile` (2) | where the round ended | clients that were sent that round and are still in its sector |

A client draws and voices a blast only while it is viewing that blast's sector (existing behaviour).

## Native rules
All paths are under `Allegiance/src/`.

| Rule | Native source |
| --- | --- |
| Every queued explosion is drawn once, before its damage is applied | `Igc/clusterIGC.cpp:407` |
| Type numbers; a projectile shares 2 with a missile, a probe shares 3 with a small ship | `Igc/igc.h:37-45` |
| A terminated probe explodes at its position, sized by its radius | `Igc/probeigc.cpp:242` |
| The client terminates the probe only if it is in the game and knows the probe in that sector | `clintlib/appmsg.cpp:1761-1773` |
| The bomb explodes at the far mouth, and at the bombed one if dual, at its deadline | `Igc/warpIGC.h:57-87` |
| The client runs the bomb only if it knows the bombed aleph | `clintlib/appmsg.cpp:850-866` |
| A side that discovers the aleph later is told about a pending bomb | `FedSrv/FedSrv.CPP:10802-10821` |
| A round explodes at burnout, or where it hits; a hit in the burnout tick moves the one explosion | `Igc/projectileIGC.cpp:124-138`, `:200-218` |
| These explosions have no velocity; sound size follows the type | `WinTrek/trekigc.cpp:195-208`, `:90-101` |

## How it works
- **Probe:** entirely on the client. `ClientWorld.Apply(ProbeDestroyed)` creates the explosion. That notice goes to the
  whole mission, so a client that never saw the probe ignores it.
- **Aleph bomb and rounds:** `Sector.RaiseBlastVisual` raises one site event for each resolved blast, and the server sends
  `EXPLOSION_EVENT` (207). There is no new message and no wire change.
- **Round viewers:** the server remembers who was sent each live blast-power round (`Server.FireAudience.cs`). It forgets a
  round when it explodes, when its sector or game ends, or when the viewer disconnects.
- **Sound:** the client used to skip every type 2 explosion because missiles are voiced elsewhere. Blast rounds would have
  been silent, so the client now tells the two apart: a missile's own blast directly follows its `MISSILE_DESTROYED`, at
  the same point.

A blast round that hits a cloaked ship shows its explosion at the real impact point to anyone who had the round. Native
does the same: it sends every ship in the sector to clients without a visibility filter
(`FedSrv/FedSrv.CPP:3745-3818`, `:4148-4169`).

## Tests
| File | Covers |
| --- | --- |
| `tests/Allegiance.Core.Tests/NG1BlastVisualTests.cs` (8 cases) | One explosion per round, on impact and burnout; every viewer gets it once; withheld from players who never had the round or have left the sector; single and dual aleph bombs at the right mouths, only for sides that know the aleph |
| `tests/Allegiance.ClientCore.Tests/NG1ProbeExplosionTests.cs` (7) | Known probe explodes once in place; unknown probe, wrong sector or not in game gives none; live server cases; missile and blast-round sounds told apart |
| `tests/Allegiance.ClientCore.Game.Browser.Tests/NG1ExplosionTests.cs` (1) | Browser draws all three, each in its own sector only |
| `tests/Allegiance.ClientCore.MonoGame.Tests/P574ExplosionSoundAndMineThinningTests.cs` (1 added) | A blast round is voiced |

## Captures
Taken by `tools/ng1-explosions-proof` in a real client window (software GL) against a loopback server. Each scene showed
exactly one explosion, of the right type and in the right sector, 0 units from the expected point. I looked at every image.

| Probe | Blast round | Aleph bomb |
| --- | --- | --- |
| ![Probe](docs/reports/NG1_assets/probe-native.png) | ![Round](docs/reports/NG1_assets/round-native.png) | ![Aleph](docs/reports/NG1_assets/aleph-native.png) |

These use the Native explosion quality. The Volumetric quality also passed all three scenes, but under software GL its
fireballs look like flat overlapping discs ([aleph](docs/reports/NG1_assets/aleph-volumetric.png)). NG1 did not touch that
renderer, and I have not compared it on a real GPU. The aleph scene sets the bomb's damage to 0 so that the camera ship survives.

## Gate
| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 225 tool projects built, 0 warnings |
| New tests, 3 times alone | all passed: Core 8, ClientCore 7, Browser 1, MonoGame P574 class 21, each time |
| One Fast suite | **FAIL**: 17,696 cases with results in 692.2 s; 17,687 passed, 2 failed, 7 not executed; 487 more had no result |
| Glossary links, parity scorecard | OK |

What made the Fast suite fail:
- **2 failures:** `P1091HudOverlapTests` at 1920/default, Classic and Modern. This is the ledgered golden mismatch, with the
  same image hashes that VX1 recorded.
- **487 cases without a result:** the `Allegiance.ClientCore.Tests` host crashed with `not connected` from
  `ConnectionSession.KeepAliveLoop`, the ledgered keep-alive crash. NG1 does not touch that code. I ran exactly those 487
  cases afterwards, split over six processes: **all 487 passed** and the crash did not recur.
- **4 slow cases** over the calibrated 12.845 s limit (13.5 to 18.7 s). None are NG1 tests.

The results are ledgered in `docs/TEST_FLAKES.md`.

**SDK:** `global.json` pins 10.0.405 but `~/.dotnet` has 10.0.404, so I built with a private 10.0.405 copy in the git-ignored
`.scratch/` directory instead of `~/.dotnet/dotnet`. Neither `~/.dotnet` nor `global.json` was changed.

`scripts/publish-guard.sh` checks commits, and there are none. I searched the changed files for its main patterns (home paths,
personal email, LAN addresses, API keys) and found nothing. It will still ask for a review of the four new images before a push.

## Limits
- **No browser capture:** this machine has no browser. The Browser client is covered by its draw-list test only.
- **Round timing:** native clients simulate rounds themselves. Here the server announces the blast, so it arrives one network trip
  after the event.
- **Pending-bomb warning:** the port still does not re-send the `WARP_BOMB` notice to someone who joins or discovers the
  aleph during the countdown. They do get the explosion. This gap is older than NG1.
