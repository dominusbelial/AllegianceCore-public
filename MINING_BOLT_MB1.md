# MB1 — Native mining bolt

A mining ship now draws the original game's additive `lightningbmp` lightning bolt from its nose
toward the rock, for every ship the local ship can see — own hull included. It is on by default in
every effects tier and both HUD styles; there is no flag. The bolt disappears the frame mining
stops, the ship leaves view, or its model is not visible (internal camera).

Two things had to change underneath the renderer:

- the sim did not maintain `miningMaskIGC` on ships, so observers had no mining state to read;
- the port's `MiningMask` constant was `0x4000`, which is `oneWeaponIGC` in the native header.

Both are fixed with native citations below.

## What changed

| Area | File | What |
| --- | --- | --- |
| Geometry (pure) | `src/Allegiance.ClientCore.Game/Rendering/MiningBoltGeometry.cs` | Endpoints, `GetOrthogonalVector`, subdivision levels, midpoint displacement, 4-px screen quads, UVs, `GetImageRadius` |
| Trigger (pure) | `src/Allegiance.ClientCore.Game/Rendering/MiningBoltTrigger.cs` | `stateM & miningMaskIGC` ∧ `CanSee` ∧ model visible |
| Renderer | `src/Allegiance.ClientCore.Game/Rendering/MiningBoltRenderer.cs` | Additive `lightningbmp` strip in backbuffer pixels, per-frame re-randomised |
| Wiring | `src/Allegiance.ClientCore.Game/Game1.MiningBolt.cs` | Per-frame gather under the session gate, `CanSee` evaluation, hull-visible gate, draw call |
| Asset | `src/Allegiance.ClientCore.Game/Rendering/NativeEffectTextures.cs` | `LightningStem = "lightning"` → the corpus' `lightningbmp.mdl` (16×16 RGB565) |
| Sim state | `src/Allegiance.Core/Model/Sector.cs` | `miningMaskIGC` set for the awarded miner, cleared for everyone else, every tick |
| Bit value | `src/Allegiance.Core/Sim/ShipControlState.cs` | `MiningMask` = `2048 · 4` = `0x2000` (native); `OneWeapon` derives from it again |

Draw call: `Game1.Rendering.cs` (after the motion trails, before the explosions), constructor and
disposal in `Game1.Lifecycle.cs` / `Game1.cs`, gather calls in `Game1.FlightInput.cs`.

## Native rules, ported

**Trigger** — `WinTrek/WinTrek.cpp:8008-8013`: every frame, for a visible ship,
`(stateM & miningMaskIGC) && trekClient.GetShip()->CanSee(pship)` calls `ActivateBolt()`, else
`DeactivateBolt()`. `ActivateBolt` itself re-checks `m_pmodel->GetVisibleF()`
(`WinTrek/trekigc.cpp:2269-2272`). The port mirrors all three gates:

| Gate | Native | Port |
| --- | --- | --- |
| mining | `GetStateM() & miningMaskIGC` (`igc.h:822`) | `MiningBoltTrigger.Mining(ServerShipUpdate.StateM)` |
| seen | `client.GetShip()->CanSee(pship)` (`Igc/shipIGC.h:380-389`) | `TargetVisibility.CanSeeShip` (own-scanner leg + SeenBySide scanners, asteroid LOS) |
| model visible | `GetVisibleF()` | the hull is in this frame's drawn set and not the hull the camera hides (`SetVisibleShip`, `trekigc.cpp:1646-1659`) |

**Endpoints** — `trekigc.cpp:2274-2277`: `r = 0.5f * GetRadius()`,
`f = orientation.GetBackward()`, `p1 = position - f*r` (native's own comment: "Hack till we get an
emit point"), `p2 = p1 - (100 + r)*f`. A ship's `GetRadius()` is `0.5 · hull length`
(`Igc/shipIGC.cpp:1419`), which is exactly the port's ship render radius, so no extra halving
happens in the caller.

**Strip** — `effect/efgeo.cpp:858-980` `BoltGeo::RenderCallback`:

- `length = |p2 - p1|`, `size = 0.125 · length` (`m_size` is `0.125f`, `trekigc.cpp:2291`);
- `vecUp = GetOrthogonalVector(vecForward).Normalize()` (`zlib/vector.cpp:6-35`),
  `vecRight = CrossProduct(vecForward, vecUp).Normalize()`;
- `lengthImage = max(GetImageRadius(p1, size), GetImageRadius(p2, size))` — the horizontal pixel
  span of the amplitude at each end (`engine/context.cpp:1858-1871`);
- `lcount` = 6 / 5 / 4 / 3 for `>128 / >64 / >32 / else` (strict comparisons), and
  `vcount = (1 << lcount) + 1` → **65 / 33 / 17 / 9 vertices**;
- vertex colour `bright = min(1, lengthImage / 128)` (flat, one colour per bolt);
- recursive midpoint displacement: for each level from `lcount` down to 1, every interior vertex at
  its neighbours' midpoint plus `size · (cos(angle)·up + sin(angle)·right)` with
  **`angle = random(0, 2π)` drawn fresh every frame** (`:945-965`), then `size /= 2`;
- UV `u = index / (vcount - 1)`, `v = 0` per vertex (`:895-903`);
- `SetTexture(lightningbmp)`, `SetLineWidth(4)`, `SetBlendMode(BlendModeAdd)`, `DrawLineStrip`
  (`:972-978`).

**Ribbon width.** With a line width other than the default, the engine draws line strips as
screen-space quads (`engine/device3d.cpp:976-994` → `DrawLinesWithPolygons`, `:2494-2545`):
`vecLeft = CrossProduct((0,0,1), segment2D)` normalised × **half the width** (2 px, since
`SetLineWidth` stores `0.5 · width`, `:1177-1180`), `v = 0` on the `+vecLeft` corners and `1` on the
opposite ones, `u` along the strip. The port therefore projects the displaced strip to backbuffer
pixels, builds the same quads there and draws them with an orthographic projection, so the bolt
keeps a constant 4-px on-screen width at any range exactly like native.

**Mining state on the wire.** Native keeps `miningMaskIGC` on the ship itself while it drills:
the awarded miner sets it (`Igc/shipIGC.cpp:2163` `SetStateBits(miningMaskIGC | wantsToMineMaskIGC,
miningMaskIGC)`), the accrual branch keeps it while zeroing the other button bits (`:2237`), and
every losing candidate/enemy-locked miner clears it (`:2145,2203`). Because the bit is in the low
`stateM` word it rides the compact ship-state broadcast. The port previously stamped it only on the
**own** ship's update (P255), so observers of other miners had nothing to read; `Sector.ResolveMining`
now maintains it for every ship, and all three carriers (`ServerShipUpdate`, light and heavy ship
updates) already encode `Ship.StateM`.

## Verification

### Unit tests

`tests/Allegiance.ClientCore.MonoGame.Tests/MiningBoltTests.cs` (31 cases, no graphics device):

- endpoints from position/orientation/radius against the native formula, including a rotated hull and
  a zero-radius hull;
- the trigger table (mining ∧ seen ∧ model-visible → on; any gate closed → off; a non-mining state
  bit is not mining) and `MiningMask == 0x2000`;
- vertex counts and LOD thresholds (`>128 → 65`, `128 → 33`, `65 → 33`, `64 → 17`, `33 → 17`,
  `32 → 9`, `0 → 9`) and `bright = min(1, r/128)`;
- the displacement recursion (each interior vertex is its neighbours' midpoint plus the level's
  amplitude, halving per level) and a fresh random displacement per frame;
- the 4-px wide quads, native winding `(0,1,2),(1,3,2)`, `u` ramp along the strip, `v` across it,
  degenerate segments skipped;
- `GetImageRadius` scale-with-distance and the near-plane rejection;
- the real corpus asset decodes as the 16×16 RGB565 `lightningbmp.mdl` (1 frame).

`tests/Allegiance.Core.Tests/MiningTests.cs` — `MiningMaskIGC_rides_the_ship_state_while_mining_and_clears_on_departure`:
a parked ship mines one tick, its `StateM` (and its `ServerShipUpdate`) carries `0x2000`; after it
leaves the rock both are clear.

All three runs alone, 3 of 3 passing:

| Suite | 3× alone |
| --- | --- |
| `MiningBoltTests` (31 cases) | 31/31, 31/31, 31/31 |
| `MiningMaskIGC_rides_the_ship_state_while_mining_and_clears_on_departure` | 1/1 each time |
| Affected: `MiningTests` + `P708ShipUpdateTests` + `MiningStateWireTests` (live loopback) | 59/59 each time |


### Real-window captures

Software GL (`SDL_VIDEODRIVER=offscreen`), the real `Game1` frame loop, 960×540, both HUD styles,
the corpus artwork. The scene: the local ship at the origin, a teammate "Miner" 203 m away and a
still He3 rock between them; the camera is native's chase view (the benchmark replay path forces
it). `ALLEGIANCE_INSTANT_CAMERA=1` and a long settle remove the chase camera's asymptotic drift, so
consecutive frames of a static scene are byte-identical (noise floor **0 px**) and any pixel change
is attributable to the bolt.

| Frame | Classic | Modern |
| --- | --- | --- |
| Teammate mining | `drawn=1` | `drawn=1` |
| Teammate mining stopped (bit cleared) | `drawn=0` | `drawn=0` |
| Teammate gone (`SHIP_DELETE`, bit still set) | `drawn=0` | `drawn=0` |
| Own hull mining | `drawn=1` | `drawn=1` |
| Own hull idle | `drawn=0` | `drawn=0` |
| Pixels the teammate's bolt changes (static-scene diff) | 1035 of 518 400 | 996 of 518 400 |

Teammate mining, Classic (bolt from the "Miner" ship to the rock):

![](docs/reports/MB1_assets/miner-mining-classic.png)

Teammate idle, Classic — the same framing with the mining bit cleared, no bolt:

![](docs/reports/MB1_assets/miner-idle-classic.png)

Teammate mining, Modern:

![](docs/reports/MB1_assets/miner-mining-modern.png)

Teammate idle, Modern:

![](docs/reports/MB1_assets/miner-idle-modern.png)

The bolt's footprint — red = the only pixels that differ between the mining and idle frames, a
single undulating 4-px band (Classic, Modern):

![](docs/reports/MB1_assets/bolt-diff-classic.png)

![](docs/reports/MB1_assets/bolt-diff-modern.png)

Own hull mining (chase view, Classic, Modern). The bolt points away from the camera, exactly as
native's chase camera sees it (the camera sits on the ship's axis); the HUD's MIN tag lights too:

![](docs/reports/MB1_assets/own-mining-classic.png)

![](docs/reports/MB1_assets/own-mining-modern.png)

What I checked in the images: the Classic mining frame shows a thin bright strip from the ship in
the red target bracket across to the rock; the idle frame of the same framing shows empty space
there. The Modern frames show the same strip with the Modern skin's gauges. The diff images carry a
single undulating 4-px band where the bolt is and nothing else.

All effects tiers: the same capture with the tool's optional tier argument reports the tier active and the
same counters — Enhanced and Volumetric both `drawn=1` while mining, `drawn=0` when idle or gone, with
1037 / 1011 pixels changed on a static scene (noise floor 4 px). The bolt pass is not gated by the
effects tier.

One case could not be captured: the internal (cockpit) camera. The benchmark replay path forces
`CameraMode.Chase` every frame (`Game1.Benchmark.cs:515`), so the own-hull exemption cannot be
photographed from this harness. It shares the draw pass's own skip rule and is covered by the
`drawn` counter path (`_frame.DrawShips` membership), not by a picture.

## Decisions for you

1. **`MiningMask` value change (0x4000 → 0x2000).** The port derived it from its doubled
   `CoastButton` (8 instead of native 4, the P886b movement layout), which made it equal
   `oneWeaponIGC`: a mining ship read as firing one weapon in `ClientWorld`'s weapon-set test, and
   the wire disagreed with the Rust server, which uses `0x2000`. The mining/weapon slice is now
   native-exact while the movement buttons keep the port's layout; `OneWeapon` derives from
   `MiningMask` again. The Rust server and the native header agree with the new value.
2. **Sim-side bit maintenance.** Observers can only show "every visible mining ship" if the state
   word carries the bit, as native does. This adds a `StateM` write per ship per mining pass (no
   wire bytes, no new message) and makes the two existing `MiningMask` reads in the NPC ripcord
   logic live for the first time.
3. **`CanSee` cost.** Only mining ships are evaluated, the same-side leg short-circuits, and the
   occluder/scanner lists are built at most once per frame. In a normal sector that is a handful of
   ships; it is not on the path of any non-mining frame.
4. **Spectator/director frames.** With no own ship to evaluate `CanSee` from (a port-only path
   native has no equivalent of), the bolt follows the hull-visibility gate alone.

## Reproduce

From the repository root, after a solution build:

```
SDL_VIDEODRIVER=offscreen ALSOFT_DRIVERS=null \
  dotnet tools/mining-bolt-proof/bin/Debug/net10.0/mining-bolt-proof.dll capture classic <outdir>
SDL_VIDEODRIVER=offscreen ALSOFT_DRIVERS=null \
  dotnet tools/mining-bolt-proof/bin/Debug/net10.0/mining-bolt-proof.dll capture modern  <outdir>
# optional 4th argument: EffectsQuality (Native default, Enhanced, Volumetric)
```

It prints `MB1_SCENE`, one `MB1_FRAME` per capture (with the renderer's own drawn-bolt count, its
gathered ids, the bright-pixel count and a SHA-256 of the frame), `MB1_NOISE` (the static-scene
noise floor) and `MB1_PASS`.

Tests alone:

```
dotnet test tests/Allegiance.ClientCore.MonoGame.Tests --filter FullyQualifiedName~MiningBoltTests
dotnet test tests/Allegiance.Core.Tests --filter FullyQualifiedName~MiningMaskIGC_rides
```

Raw logs, TRX files and the full capture set: `~/allegiance-evidence/MB1/`.

## Gate

| Check | Result |
| --- | --- |
| Solution build (`dotnet build AllegianceCore.slnx`, isolated build servers) | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 225 tool projects built |
| New tests, 3× alone | pass (table above) |
| AOT publish (`src/Allegiance.Server`, `linux-x64`, `PublishAot=true`) | exit 0, native `Allegiance.Server` produced, **0** IL2026 / IL3050 warnings |
| Glossary links (`tools/check-glossary-links.py`) | OK, 2033 paths |
| Parity scorecard (`scripts/parity-scorecard.py`) | validates; effect matrix 100 % |
| Fast suite, once (`python3 tools/test-tiers/runner.py --tier fast --no-build`) | **FAIL**: 18 198 cases, 7 failed, 7 not executed (environment skips), 11 over the time limit |

The seven fast-suite failures — every one of them outside this change's files:

| Test | Cause | Status |
| --- | --- | --- |
| `RendererDisposalGuardTests.Every_disposable_renderer_field_is_disposed_in_UnloadContent` | **Mine**: `_miningBoltRenderer` was missing from the guard's registry list | Added to the registry; 3/3 pass alone afterwards |
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` 1920/default Classic and Modern | RGBA goldens `C100F69A43C7A4E8` / `1093B39B5B9BA161` — the ledgered golden mismatch | Ledgered (`docs/TEST_FLAKES.md:15`) |
| `BS1BenchmarkSharingTests.Timeout_retains_payload_and_retries_without_waiting_forever` | 5.65 s against the 1.5–5 s range | Ledgered timing flake (`:12585`); 3/3 pass alone |
| `P1129PodNavigationTests.Warm_routes_allocate_zero_even_when_the_pod_moves(destination: False)` | Allocation count under load | Ledgered load flake (`:211`); pass / pass / pass alone |
| `P864dTeamLobbyClientListLiveTests.A_lobby_player_requests_a_side_and_the_join_side_relay_moves_it_out_of_the_pool` | Relay list timing | Ledgered lobby-relay family (`:176, :3330`); 3/3 pass alone |
| `ChaffTests.Live_firing_mounted_mine_launcher_creates_mine_decrements_ammo_and_broadcasts` | Empty receipt collection | Ledgered one-off (`:9980`); pass / pass / pass alone |

The machine was busy throughout (load average 27.5 on 16 cores while the suite ran), which is what the
ledgered timing rows describe. Eleven Fast executions exceeded the limit (longest
`P1000CivProfileTests` 26.7 s), none of them a file this change touches.

Raw logs and TRX files for every run: `~/allegiance-evidence/MB1/` (`fast-results/`, `trx/`,
`build-tools.log`, `aot-publish.log`).

