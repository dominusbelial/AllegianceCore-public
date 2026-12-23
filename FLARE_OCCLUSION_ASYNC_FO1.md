# FO1 — Flare occlusion without a GPU readback

The transit-flare occlusion test no longer reads pixels back to the CPU. The GPU does the depth comparison and
the client polls for a yes/no answer in later frames. This is now the default.

**Existing bug that affects the result:** the depth target the test compares against holds the wrong values on
desktop, so some verdicts are wrong in every mode. See [the last section](#separate-bug-found-not-fixed-the-depth-target-does-not-hold-depth).

**Not yet proven: the stall is gone on the B50.** This machine has only a software renderer, so the 5120x2160
MSAA8 measurement in the brief still has to be run on the owner's workstation ([steps below](#still-to-run-on-the-workstation)).

## What changed

- **New default mode, `async`.** At the start of a frame, before the depth target is redrawn, each queued sample
  is submitted as a GPU occlusion query. Later frames ask "is it ready?" and carry on if it is not.
- **Same rule and pixel as before.** The flare is hidden when the scene is nearer than the aleph by more than
  0.005 (normalized depth).
- **Verdicts.** The flare is visible until the first answer arrives, and when there is no depth, no GPU tester, or
  only an answer more than 30 frames old. During a refresh the previous verdict stands.
- **Slow GPUs.** Each aleph has at most one test outstanding, so tests cannot pile up. All flares on screen can be
  tested in the same frame, up to 16; before, widely spread flares were limited to one per frame.
- **Watchdog, all modes.** If one readback, submit or poll takes over 20 ms, the client logs one line and turns
  the test off for the session. Flares then always draw.
- **Old modes kept for comparison:** `ALLEGIANCE_FLARE_OCCLUSION=async|deferred|blocking|off`.
- **Log line.** `[flare-occlusion]` now also shows how many frames the answers took and how many are in flight.

If the GPU tester cannot be created, the client uses `off`, never a synchronous read. That includes Android:
OpenGL ES has no sample-count queries, so **Android loses flare occlusion**.

## Why occlusion queries

| Option | Decision |
| --- | --- |
| Occlusion query | **Chosen.** Checking whether a result is available does not wait, and MonoGame exposes it directly |
| Pixel buffer + fence | Rejected. `glReadPixels` into a buffer can still take a synchronous path inside the driver, and I could not check that on the B50. It also needs raw GL calls |
| Default to `off` | Not needed; it is the fallback |

`Rendering/FlareDepthQueries.cs` uses two tiny passes and no new shader. The existing `SoftParticle.fx` writes the
comparison result to one pixel, then MonoGame's `AlphaTestEffect` draws one pixel inside the query only if that
result says "scene nearer". A failed draw therefore reads as visible. One test is drawn at load so the driver
compiles its shaders before any pulse.

## Verification

| Check | Result |
| --- | --- |
| GPU verdict against `GetData` on the same pixel | 3,200 tests, 0 mismatches, at both 1280x720 and 5120x2160; half were within 0.0001 of the threshold |
| New and existing flare tests + disposal guard, 3× alone | 27 of 27 each time |
| Solution build, Debug and Release | 0 warnings |
| Tool projects | 223 of 223 build, 0 warnings (see note) |
| Real client, software GL, 960x540 | About 7 queries/s, answered within 1 frame, no exceptions |
| Screenshots, async against off | World, ship and aleph look the same |
| Fast suite, once | **FAIL**: 18,019 passed, 4 failed, 7 not executed, and one crash that skipped 119 cases; see below |
| **B50 at 5120x2160 MSAA8** | **Not run** |

- **Real client runs:** scripted flights never faced an aleph during a pulse. For these runs only, I set the pulse
  threshold to 0 so that every visible aleph was tested, then reverted it. A real pulse has not been observed in
  async mode.
- **Tool projects:** built in one parallel MSBuild run over the same project list. I stopped `tools/build-tools.sh`
  after 26 projects because it was too slow on this loaded machine.
- **SDK:** the pinned 10.0.405 was missing, so I installed it in this worktree's ignored `.scratch/dotnet`.

### Fast suite failures

None is in code this task touches; all are in families already listed in `docs/TEST_FLAKES.md`, which has the details.

- Two `P1091HudOverlapTests` image mismatches, known on this machine. Not re-run.
- `P1075PackSchedulingTests` and `NpcPilotTypeGateLiveTests` (one case each) passed 3 of 3 alone.
- `BotFixRegressionTests.P1104c_Collection_cost…` crashes the test host with "not connected" from the session
  keep-alive. It crashed 5 of 5 times here, so it needs fixing. I ran the other skipped cases separately and they passed.
- Four tests, none of them new, exceeded the time limit.

### What software GL says about timing

Polling took 0.008 ms at the median and under 0.8 ms at worst. Submitting **does** wait on this renderer: with
more work queued at 5120x2160 it went from 8 to 42 to 129 ms, about the same as `GetData`.

All of that wait is in the draw that samples the depth target. An ordinary one-pixel sprite sampling the same
target waits equally long (9, 42, 134 ms), and one sampling an unrelated texture takes 0.1 ms. So it is how this
renderer handles any read of a busy render target. The game already does such reads every frame for smoke and
bloom, so I expect no wait on the B50, but that is an inference until measured.

## Still to run on the workstation

1. GPU check, about a minute. It fails if any submit or poll takes over 5 ms:

   ```bash
   dotnet run --project tools/fo1-flare-occlusion-proof -c Release -- --size 5120x2160
   ```

2. The b126 200v200 scenario at 5120x2160, MSAA 8x, once with the default and once with
   `ALLEGIANCE_FLARE_OCCLUSION=off`. Pass when:
   - `[frameprof]` 5 s windows with `[flare-occlusion]` lines are within ±2 % of those without;
   - every `[flare-occlusion]` line shows `worst` at 5 ms or less, and no "OFF for this session" line appears;
   - the server shows no `SHIP_RESET` cluster for the human client after pulses.

The watchdog measures wall time, so an unrelated pause over 20 ms (garbage collection, a busy CPU) inside the
call would also turn the test off. The cost is only cosmetic.

## Separate bug found, not fixed: the depth target does not hold depth

On desktop, the linear-depth target stores **sideways position instead of distance**. Flare occlusion compares
against it, so its verdicts are unreliable in every mode, both before and after FO1. The async test faithfully
reproduces what is in the target.

- **Evidence.** I drew a flat wall at depth 1000 with the shipped `LinearDepth.ogl.mgfxo`. Every pixel should read
  0.100. Left to right they read 0.382, 0.273, 0.164, 0.055, 0, 0, 0, 0. Zero means "right in front of the camera",
  which hides a flare.
- **Cause.** The shader is meant to use the Z column of `WorldView`, but only the X column reaches it.
  `SoftParticle.ogl.mgfxo` has the same fault, confirmed by setting one column at a time, so soft smoke also fades
  by the wrong value. `SoftParticle.fx` describes this fault for the browser build and works around it there only.
- **Likely fix.** Copy the Z column into all three columns of `WorldView` in C# wherever these two effects are set.
  That needs no shader compiler. The new flare code already does this, so it works before and after such a fix.
- **Why it is not in FO1.** It changes how smoke looks wherever it meets ships, rocks and stations, so it needs its
  own task and captures. Until then, expect some flares to be hidden or shown wrongly.
