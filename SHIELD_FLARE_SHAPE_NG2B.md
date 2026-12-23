# NG2B: shield flare on the native side, at the native size

A shield flare now appears on the side of the ship that was hit, on Desktop and Browser. On Desktop it also has the right
size. Both are always on.

The size error was worse than NG2 reported. NG2 measured one fighter, at 43% of the correct width. Across the 447 hulls
whose model I could read, the median was 14%, and a few flares were too large. On the Destroyer captured here it was 0.3%,
so its flare could not be seen at all.

**Needs a decision:** two native drawing rules are still not matched. See [Still not native](#still-not-native).

## Captures
Before is on the left, after on the right. Each picture is the middle of the window, enlarged 2 times. The missile comes
from the side of the screen named in the first column.

| Hit | Before / after |
| --- | --- |
| Fighter, from the left | ![Fighter left](docs/reports/NG2B_assets/fighter-left-before-after.png) |
| Fighter, from the right | ![Fighter right](docs/reports/NG2B_assets/fighter-right-before-after.png) |
| Destroyer, from the left | ![Destroyer left](docs/reports/NG2B_assets/capital-left-before-after.png) |
| Destroyer, from the right | ![Destroyer right](docs/reports/NG2B_assets/capital-right-before-after.png) |

I looked at all four pairs. For the fighter I also compared each picture with the one taken just before the hit:

| Fighter, hit from | Before: flare position | After: flare position |
| --- | --- | --- |
| Left | 44 to 48 px right of the ship's centre | 90 to 106 px left |
| Right | 44 to 48 px left | 102 to 111 px right |

After the fix, the flare floats clear of the fighter's right side, because it sits on the shield ellipsoid, not on the hull.

They come from `tools/ng2-shield-flares-proof`, in a real client window (software GL) against a loopback server that fires
real missiles. I removed NG2's preview override from the tool and added two modes, `shape-fighter` and `shape-capital`.
The five original NG2 scenes also still pass.

## Native rules
All paths are under `Allegiance/src/`.

| Rule | Native source |
| --- | --- |
| The mesh importer negates z of every vertex and normal | `engine/xfile.cpp:448`, `:638` |
| It leaves the order of the face indices alone | `engine/xfile.cpp:482-484` |
| Model scale is ship radius / mesh radius | `effect/thinggeo.cpp:1185-1187` |
| Flares are drawn inside that scale | `effect/thinggeo.cpp:1482-1495` |
| The cap is turned towards the hit and stretched to the shield ellipsoid | `effect/thinggeo.cpp:1252-1289` |
| Ship radius is half the hull length | `Igc/shipIGC.cpp:1419` |

## Changes
- **Side:** `DirectXMeshFile.Parse` mirrors z like native's importer. Both clients load the cap through it, and nothing else
  uses it. The result matches the shipped `lens.mdl`: same vertices, normals and index order. Each triangle is stored
  facing both ways, so the mirror cannot make any of it disappear.
- **Size:** the Browser's scale rule moved to `ShieldFlareCapMath.WorldShape`, and both clients now call it.
- **Ellipsoid:** native uses the ship's collision ellipsoid, which the client does not have. As in NG2's preview, I use the
  extents and radius of the ship model. That is the radius the hull is drawn with, so the flare fits the hull on screen, but
  its exact proportions can differ from native's.
- **Tools:** `tools/shieldflare-proof` asserted the wrong side. It now asserts the native side, and passes.
- **Docs:** `GLOSSARY.md` is updated. EFX-0023 is now `implemented`, because the scorecard rejects the brief's `ported`.

No shader changes were needed.

## Tests
| File | Covers |
| --- | --- |
| `tests/_shared/NG2BFlareShapeTests.cs` (14 cases, new) | Cap equals `lens.mdl`; hits from +x, −x and +z (−z too on the fighter) light the near side, also on a turned ship; width scales with ship radius; fixed sizes for Adv Fighter and Destroyer |
| `ShieldFlareParticlesTests.cs`, `DirectXMeshFileTests.cs` | Corrected to the native side |
| `P1079CombatTests.cs` (Browser) | Corrected to the native side; uses the shared scale rule |

The new file runs in both the Desktop and the Browser test project, each through its own `Game1` code. Both must give the
same fixed sizes, which is how the tests show that the two clients agree.

## Still not native
Both were there before and are outside this brief, so I left them alone. The EFX-0023 note lists them.

1. **Flares show through the hull.** Native leaves the depth test on (`engine/context.cpp:1026-1027`;
   `engine/geometry.cpp:2018-2023` turns off only depth writes). The port turned it off in P569 because the flare was on the
   far side and would have been hidden. That reason is now gone.
2. **Flares are probably too bright.** The port draws both facings of every triangle. Native's default culling
   (`engine/context.cpp:345`) should draw only one, so the port adds the light twice. I read this from the code and did not
   compare it with a running native client.

**Recommendation:** approve a small follow-up for both, with captures on Desktop and Browser, because it changes how every
flare looks.

## Gate
| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| All 229 tool projects | all built, 0 warnings |
| Changed and new test files, 3 times alone | all passed each time: Desktop 41, Browser 44 |
| One Fast suite | **FAIL**: 18,379 cases in 1,135.7 s; 18,365 passed, 7 failed, 7 not executed |
| Glossary links, parity scorecard | OK |

None of the seven failures is in flare-shape code, and all but the golden-image pair passed when rerun alone:

| Failure | In the ledger before? | Alone |
| --- | --- | --- |
| `P1091HudOverlapTests`, 2 cases | yes, golden images; same hashes as before | not rerun |
| `ShopLauncherMountNumberingLiveTests` | yes | 3 of 3 passed |
| `JetStoresCautionTests` | yes | 3 of 3 passed |
| `BallotVotingLiveTests` draw offer | yes | 3 of 3 passed |
| `FO1FlareOcclusionAsyncTests.Refresh_rate_is_kept_when_the_gpu_is_fast` | **no** | 10 of 10 passed |
| `P1142MatchRulesLiveTests.Leader_succession_puts_the_successor_on_wing_zero` | **no** | 10 of 10 passed |

The two new ones look like load problems. The first uses the real clock, and its code has a time-based watchdog (it covers
aleph flares, not shield flares). The second checks for a network message without waiting for it. I added both to
`docs/TEST_FLAKES.md`.

The suite also fails on 22 slow cases over its 13.754 s limit (14.1 to 32.0 s). None are NG2B tests. The machine is shared,
and this sweep took 1,136 s where NG2's took 728 s.

**Two differences from the brief's commands:**
- I ran the build command from `tools/build-tools.sh` in six parallel parts to save time, not the script itself.
- `global.json` pins SDK 10.0.405 but `~/.dotnet` has 10.0.404. Like NG2, I used a private copy of 10.0.405 in the
  git-ignored `.scratch/` directory.

## Limits
- **No Browser capture:** this machine has no browser. Browser is covered by the tests above.
- **Images:** `scripts/publish-guard.sh` will ask for a review of the four new images (about 210 KB) before a push.
