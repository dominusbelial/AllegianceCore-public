# NG4: engine glow at every nozzle, and on missiles

Every engine nozzle on a ship now glows, and a missile glows once its motor lights, on desktop and in the browser. This is
native behaviour and is always on. A new option, `visuals.engine.factionTint` (default off), adds a halo in the ship's side
colour.

## Decisions for you
1. **Should `engine.factionTint` become the default?** I recommend yes: all six side colours read clearly on black and on the
   brightest nebula, and throttle still shows. The weak spot is low throttle: at 25 % the halo is faint.
2. **Should the ship glow shrink to native size?** The brief said to keep today's size, so I did. It is about 1.2 to 2.5
   times native's, and on ships with four or more engines the glows now overlap into one bright patch at full thrust.
3. **Should the other effects get the billboard fix below?** Smoke, sparks, debris and explosions still have the fault.

## What changed
| | Before | Now |
| --- | --- | --- |
| Ship | One glow, at the first `rocket`, `thrust` or `smoke` frame | One at every frame whose name contains `thrust` |
| Native model with no `thrust` frame | One glow | None, as native |
| Stand-in model | One glow at the aft centre | Unchanged |
| Missile | None | Full-power glow at its `thrust` frame once its ready time has passed |

- **Ships:** all of a ship's glows share one size and colour, which follow the throttle through the existing
  `EngineNozzleGlow.Compute` (native `effect/thinggeo.cpp:440-460`, `:1419-1443`).
- **Missiles:** native lights the motor after the ready time and never turns it off (`Igc/missileigc.cpp:104`, `:363`,
  `:416`). The glow has native's exact size, as there was no earlier port size to keep. Missiles drawn as flat decals have no
  glow, as native.
- **Browser cockpit:** your own ship's glows are not drawn when the camera is in its cockpit, because some nozzles sit ahead
  of the ship's centre and would show in the view.
- **Hull counts:** of 179 hull models in `PCore001`, 129 have more than one `thrust` frame and 21 have none. NE1 counted
  59 of 79, using a different set.
- **Missile counts:** 18 of the 20 missile models have one `thrust` frame. `mis404` and `artifact` have none, so they get no
  glow. NE1 said all 13 have one.

## The billboard fault
Glow quads did not always face the camera. At a heading of about 45° or 225° they turned edge-on and nearly vanished. The
shared `ParticleBillboardBatcher` reads the camera axes from the rows of the view matrix, but they are in its columns. The
same fault was fixed earlier for projectiles (`ProjectileBillboardBasisTests`).

I fixed it for the engine glow only. The fault was there before NG4, and correcting it everywhere would change the look of
effects that were tuned with it. The same row-based read is also in `MineRenderer`, `ExplosionRenderer`,
`EnhancedExplosionRenderer`, `EnhancedSmokeSizing`, `AmbientDustRenderer`, `ChaffRenderer`, `NativeScene.cs:56` and the
sound listener (`SoundManager.cs:1329`). I found those by search and have not tested them.

## The side tint
- **Colour source:** the `SideRoster` message, read through `ClientWorld.TryGetSideColor` (native `pside->GetColor()`).
  The default palette is `src/Allegiance.Core/Model/SidePalette.cs`.
- **Halo:** 1.35 times the parity glow's size, blended rather than added so a bright nebula does not wash it out. Its size
  and opacity follow the throttle. Dark side colours are brightened, keeping their hue.
- **Core:** 0.62 times the parity glow's size, on the native red-to-yellow ramp, moving towards white near full thrust.
- **Off:** the code takes the parity path and draws no halo. Missiles are never tinted.
- **Switch:** **F** on Options → Visuals, or `--visuals engine.factionTint=on`.

## Captures
Taken in the real client window with the HUD hidden. I looked at all of them.

**Before (left) and after (right), full thrust:** twin-engine, four-engine and eight-engine ships, and a missile in flight.
Glow counts went 1→2, 1→4, 1→8 and 0→1. A hull with only smoke frames went 1→0 (not pictured).

![Before and after](docs/reports/NG4_assets/before-after.jpg)

**Two sides at 25, 60 and 100 % and afterburner:** tint off (left) and on (right). The glow is the same at 100 % and on
afterburner, as in native, where both mean full thrust.

![Throttle](docs/reports/NG4_assets/throttle.jpg)

**All six sides with the tint on:** black sky, then the brightest nebula in the artwork (`globe10`) with the native and HD
skies.

![Six sides](docs/reports/NG4_assets/six-sides.jpg)

**Hull inspector, twin-engine Adv Fighter (id 588):** tint off (left) and on (right).

![Inspector](docs/reports/NG4_assets/inspector.jpg)

Where a glow quad cuts through the hull it leaves a straight edge, visible on the round nozzles. The old single glow did the
same.

## Performance
400 thrusting ships (every hull in turn) and 200 missiles. This is CPU time to gather and submit the glows, over two rounds of
1,500 frames. GPU fill was not measured, and a browser was not timed.

| Case | Glows | Halos | Median | 95th percentile |
| --- | --- | --- | --- | --- |
| Old count (one per ship) | 400 | 0 | 0.17-0.20 ms | 0.18-0.21 ms |
| Now | 1,172 | 0 | 0.53 ms | 0.60-0.62 ms |
| Now, tint on | 1,172 | 972 | 0.87 ms | 1.03-1.06 ms |

All glows go out in one draw call, and all halos in one more. Allocation is 21 bytes a frame in every case.

## Gate
| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | 226 of 227 built. `tools/glow-proof` failed on the changed `EngineNozzleGlowRenderer.Draw` call; I fixed it and it builds 0/0 on its own. The full script was not repeated |
| New and touched tests | 168 passed, three times out of three |
| Fast suite, once | **FAIL**: 18,274 passed, 7 failed, 7 not executed; a test host crash left 12 more without a result |
| Glossary, parity and port-addition checks | Pass |
| `scripts/publish-guard.sh` | Not run: it checks commits, and there are none. I searched the changes for home paths, emails, private addresses and keys, and found none |

None of the fast-suite failures points at this change. Two are the known P1091 HUD goldens. The other five and the 12 missing
cases passed three times out of three alone. All but one were already in `docs/TEST_FLAKES.md`, including the crash. The new
one is an `FO1` flare test that fails when a call takes over 20 ms on a busy machine. All are recorded in the ledger.

## Not verified
- **Remodelled ships.** Glows use the frames in the `.mdl` that is drawn, so they should land on a remodel's nozzles, but the
  repo and artwork here hold no remodelled `.mdl` to check.
- **The browser build in a real browser.** It is covered by tests of the shared glow code and the browser's gather step only.

## Notes for the reviewer
- **SDK:** `global.json` asks for 10.0.405 and `~/.dotnet` has 10.0.404, so I used a copy of 10.0.405.
- **Removed tests:** four tests went with the single-nozzle helpers they covered: two `AftNozzleLocalOffset_*` tests,
  `Aft_nozzle_offset_reproduces…` and `Native_aft_frame_offset_uses…`. The new tests cover placement per frame.
- **Parity rows:** `EFX-0026` to `EFX-0028` in `docs/parity/effect-matrix.csv`.
- **Capture and timing tool:** `tools/ng4-glow-proof` (`<dir> [scene,…]`, or `perf`).
- Nothing is committed or pushed.
