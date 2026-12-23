# NG2: shield flares on every shield hit

Every hit on a ship's working shield now raises a flare, on Desktop and Browser, always on. Before, only gun hits that the
shield absorbed completely did.

**Needs a decision: on Desktop the flare is still much smaller than native's, and on the wrong side of the ship.** Both
faults are in the older flare shape code, which the brief puts out of scope, so I left them alone. See
[Flare shape is not native](#flare-shape-is-not-native).

| Hit | Flare | Spark |
| --- | --- | --- |
| Missile, blast splash or mine on a working shield | yes (new) | no |
| Gun, fully absorbed | yes | no |
| Gun, breaks through the shield | yes (new) | yes |
| Anything on a downed shield, or a ship without one | no | guns only |
| Collision | no | no |
| Shielded station | no (was yes) | as before |

A missile that also has blast power raises two flares, one for the direct hit and one for the splash. Damage and hit sounds
are unchanged.

## Native rules
All paths are under `Allegiance/src/`.

| Rule | Native source |
| --- | --- |
| A flare is raised for damage to a shield above its down threshold, before leakage is worked out | `Igc/shieldIGC.cpp:140-195` |
| Types with `c_dmgidNoFlare` raise none; collisions carry it | `Igc/igc.h:561-564` |
| Direction is from the ship to the hit | `Igc/shipIGC.cpp:1284` |
| Missile, blast, mine and gun damage all arrive through the same call | `Igc/missileigc.cpp:473`, `Igc/clusterIGC.cpp:431-435`, `Igc/shipIGC.h:2017-2035`, `Igc/projectileIGC.cpp:181-226` |
| A ship with four flares refuses a fifth | `WinTrek/trekigc.cpp:1624-1643` |
| A flare lasts 0.75 s | `effect/thinggeo.cpp:1243-1311` |
| Flares are part of the ship: they move, turn and hide with it | `effect/thinggeo.cpp:1482-1495`, `:1596-1609` |
| A new hull is a new model, with no flares | `Igc/shipIGC.cpp:1412` |
| A ship is drawn only if the viewer can see it | `WinTrek/WinTrek.cpp:7966-8047` |
| Station damage never raises a flare | `Igc/stationIGC.cpp:116-205` |

## How it works
- **Server:** `Ship.ReceiveDamage` raises `ShieldFlareEvent`. The server sends it as a new port-only message,
  `SHIELD_FLARE` (222, 20 bytes): ship, sector and hit offset.
- **Viewers:** everyone who may see the *struck* ship. The existing hit message (213) goes to those who may see the
  *shooter* and covers guns only, so it could not carry this. It is unchanged and now drives only sparks and sounds.
- **Client:** a flare is added only to a hull drawn in that frame. It then follows the ship, hides with it, and is dropped
  if the ship changes hull. Before, flares stayed behind at the point of impact.
- **From your own cockpit** you do not see flares on your own ship, because its hull is not drawn. Chase view shows them.

## Tests
| File | Covers |
| --- | --- |
| `tests/Allegiance.Core.Tests/NG2ShieldFlareTests.cs` (17 cases) | Each damage source; downed shield; no shield; collision; leaking hit; shielded station; repair and friendly fire. On a live server: each viewer gets it once, and it is withheld from another sector and from an enemy who cannot see the ship |
| `tests/Allegiance.ClientCore.Tests/NG2ShieldFlareWorldTests.cs` (4) | The client keeps and clears flares correctly |
| `tests/Allegiance.ClientCore.MonoGame.Tests/ShieldFlareParticlesTests.cs` (21) | Fifth flare refused; flares follow, hide and drop with the ship |
| `tests/Allegiance.ClientCore.Game.Browser.Tests/P1079CombatTests.cs` (30) | Browser: flare and spark together, sector limit, hidden hull |

## Captures
Taken by `tools/ng2-shield-flares-proof` in a real client window (software GL) against a loopback server that flew real
missiles and rounds at a moving Adv Fighter. For the station it applied the damage directly. All five scenes passed, and I
looked at an image of each. The first two images below are the middle of the window, enlarged 4 times.

| Just before the missile hits | Missile hit |
| --- | --- |
| ![Before](docs/reports/NG2_assets/missile-before-zoom.png) | ![Missile](docs/reports/NG2_assets/missile-zoom.png) |

| Scene | Flares drawn | Sparks | Image |
| --- | --- | --- | --- |
| Missile on another ship | 1 | none | [full window](docs/reports/NG2_assets/missile.png) |
| Gun hit that breaks through | 1 | yes | [enlarged](docs/reports/NG2_assets/leak-zoom.png) (the sparks are hard to make out) |
| Missile on own ship, chase view | 1 | none | [full window](docs/reports/NG2_assets/own-chase.png) |
| Missile on own ship, cockpit view | 0 | none | not kept |
| Shielded station | 0 | none | [full window](docs/reports/NG2_assets/station.png) |

The flare stayed exactly on the ship while the ship flew about 100 units.

## Flare shape is not native
The NE1 sweep lists the shape as already ported. It is not:

1. **Wrong side (Desktop and Browser).** Native mirrors the lens mesh when it imports it (`engine/xfile.cpp:448`,
   `vertex.z = -z`), and the vertices in the shipped `lens.mdl` confirm it. The port reads `lens30.x` without mirroring, so
   the flare sits on the far side of the ship from the hit. `ShieldFlareParticlesTests` currently asserts that.
2. **Wrong size (Desktop only).** Native also scales the flare with the ship model (`effect/thinggeo.cpp:1187`, `:1484`).
   Desktop leaves that out. On the Adv Fighter the flare comes out at about 43% of native's width, some 15 pixels on a ship
   270 pixels wide. Browser already includes the scale.

| Now | With both corrected (preview) |
| --- | --- |
| ![Now](docs/reports/NG2_assets/missile-zoom.png) | ![Preview](docs/reports/NG2_assets/missile-native-shape-preview.png) |

The preview comes from the capture tool, which overrides the values in its own process; no client code does this. It uses
the ship model's extents, because the client does not have native's collision ellipsoid.

**Recommendation:** approve a small follow-up that mirrors the mesh, applies the scale on Desktop and corrects the test.
Until then, `docs/parity/effect-matrix.csv` row EFX-0023 stays `partial`.

## Gate
| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 227 tool projects built, 0 warnings |
| New tests, 3 times alone | all passed each time: Core 17, ClientCore 7, MonoGame 21, Browser 30 |
| One Fast suite | **FAIL**: 18,273 cases in 727.5 s; 18,261 passed, 5 failed, 7 not executed |
| Glossary links, parity scorecard | OK |

All five failures were already in `docs/TEST_FLAKES.md`, and I found no link to NG2:
- **`P1091HudOverlapTests`, 2 cases:** the known golden-image mismatch, with the same image hashes as before.
- **`CommandedDroneBuildKeyLiveTests`:** a known timing failure. It passed 3 of 3 alone.
- **`LiveCombatScoringTests`:** a known timeout. NG2 touches combat, so I ran it 8 times alone; all passed.
- **`MissionRotationLiveTests`:** a known intermittent. It passed 14 of 15 alone; earlier work saw it fail about 12% of the time.

The suite also fails on six slow cases over its 13.151 s limit (13.6 to 24.3 s). None are NG2 tests.

**SDK:** `global.json` pins 10.0.405 but `~/.dotnet` has 10.0.404, so I built with a private 10.0.405 copy in the git-ignored
`.scratch/` directory instead of `~/.dotnet/dotnet`. Neither `~/.dotnet` nor `global.json` was changed.

I searched the changed files for home paths, emails and LAN addresses and found none. `scripts/publish-guard.sh` checks
commits, and there are none; it will ask for a review of the seven new images before a push.

## Limits
- **Mixed versions:** an old client ignores message 222 and still draws flares its own way. A new client on an old server
  shows no flares.
- **Rust server:** `src/Allegiance.Server.Rust` does not know message 222, so it gives no flares until that is ported.
- **Traffic:** one extra 20-byte message per shield hit for each viewer. I did not measure the total in a large fight.
- **No browser capture:** this machine has no browser. Browser is covered by its draw-list tests only.
