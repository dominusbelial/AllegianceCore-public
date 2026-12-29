# NG4C: engine glow from W and S, a short fade, and a calmer nozzle look

*Since 2026-12-28 `engine.nozzleGlow` no longer exists: the half spheres of `docs/reports/ENGINE_GLOW_EG1.md` took its place.*

Three options control the engine glow, on desktop and in the browser. All are off by default, and with all three off the glow
is native's, in the same frame, whatever thrust buttons are held.

| Option | Key on Options → Visuals | Effect |
| --- | --- | --- |
| `visuals.engine.glowFromThrust` | **O** | W raises the glow, S turns the engines dark, over about half a second |
| `visuals.engine.glowFade` | **I** | Throttle changes fade over 0.3 s instead of jumping |
| `visuals.engine.nozzleGlow` | **Z** | Each nozzle is evenly lit, with a soft halo |

## Decisions for you
1. **Is W clear enough against cruise?** With `nozzleGlow` on, the halo carries almost all of the difference. It is clear on
   all three test hulls, but weakest from straight behind on the four-engine bomber, where the hull surrounds the nozzles.
2. **Should someone look at bloom on hulls?** With bloom on, black gaps appear in the bomber's wing. They are there with
   `nozzleGlow` off too, so this task did not cause them. The capture tool switches bloom on directly, so I cannot say whether
   a player who turns bloom on would see them.

## Glow from the thrust keys
A held thrust button replaces the throttle for movement (`Igc/shipIGC.cpp:2962-2983`), but native's glow keeps following the
throttle (`WinTrek/WinTrek.cpp:8008`). With the option on, the levels are:

| State | Level |
| --- | --- |
| Throttle only | 0.5 × throttle, so 0.5 at 100 % |
| W held | 0.75 |
| S held | 0: decal, halo and disc all gone |
| W and S together | the throttle level; they cancel (`shipIGC.cpp:2973`) |
| Afterburner | 1 |

- **Ramp:** each change takes 0.5 s. A quick tap of W rises a little and falls back as fast as it rose. Going straight from W to
  S continues from the current level.
- **Strafe and up/down** change nothing, as in NG4B.
- **W is on or off:** ship state has no analog forward amount, so time held is the only "how much".
- **Other players:** the rule reads button bits that every ship record already carries. A test sends one ship through the owner's
  record and the sector broadcast, and both draw the same glow in every frame. No message or bit changed.

## Fade
Native applies a new throttle at once (`effect/thinggeo.cpp:440-477`). `glowFade` moves the value that feeds native's size and
colour formula, so both follow it.

- **Timing:** the same curve at 30, 60 and 240 fps. In the client, 100 % to 0 reached half after 0.17 s and dark after 0.32 s,
  counting the frame of the change.
- **With `glowFromThrust` also on,** there is one ramp, and it takes that option's 0.5 s. `glowFade` then adds nothing.
- **No fade** when a ship appears, launches, changes sector or leaves the cockpit view, or for missiles. A ship's state is
  dropped by the second frame after it was last shown, so a reused id starts fresh.

## Afterburner
It is full in the first frame, in every combination of the options, and draws exactly what it draws with all three off. The normal
level is kept up to date underneath, so the glow goes straight to it when the afterburner stops.

## Calmer nozzle look
Each nozzle gets a near-white disc in the nozzle's plane and a halo that faces the camera. The halo has the side's colour, or
blue with `factionTint` off.

- **Disc size:** the `thrust` frames give a position but no size, and openings range from about 0.1 to 0.7 model units. The client
  therefore measures the hull mesh around each frame, once per model (under 10 ms on the slowest hull). Of 422 nozzles, 34 have
  no closed opening and use a default size.
- **Separate nozzles:** discs cannot touch. Halos are blended rather than added, so overlaps never exceed one halo's colour. On
  the two-, four- and eight-engine hulls the light between neighbours stays below 60 % of the nozzle centres, at five levels and
  in all six side colours plus blue.
- **Level:** from cruise to W the halo becomes about 1.8 times as strong and an eighth wider; the disc gets about 8 % brighter.
- **Shaders:** none added or changed. The reference picture is not in the repository.
- **Cost:** 0.87 ms per frame for 400 ships and 200 missiles, against 0.93 ms for the default tinted glow (CPU, software GL).

## Text fix
The throttle up and down descriptions now say 10 % steps: 0.2 on an axis from −1 to +1 (`WinTrek.cpp:10515-10527`). I found no
other player text with the mistake, only one code comment, also fixed. The step itself is unchanged.

## Captures
Taken in the real client window with software rendering. I looked at every sheet.

**`nozzleGlow` off (left) and on (right), black sky:** cruise, W and afterburner, from behind and at 45°. The yellow cloud is the
existing afterburner exhaust; grey smoke is left over from the picture before.

![Look on black](NG4C_assets/look-dark.jpg)

**The same on the HD sky:**

![Look on the HD sky](NG4C_assets/look-hd.jpg)

**From the side, without the side tint, and with bloom:**

![Side, blue and bloom](NG4C_assets/side-blue-bloom.jpg)

**S released and held at 100 % throttle,** `glowFromThrust` off and on. The light left at the far right is painted on the hull.

![Backward key](NG4C_assets/backward-key.jpg)

**Fades:** 100 % to 0 with `glowFade` (rows 1 and 2), and S pressed with `glowFromThrust` (rows 3 and 4).

![Fade strips](NG4C_assets/fade-strips.jpg)

## Gate
| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| Tool projects | All 231 compile. I ran the check of `tools/build-tools.sh` in parallel instead of the script itself; 14 projects needed a second, normal build |
| New and touched tests | 363 passed, three times out of three |
| Fast suite, once | **FAIL**: 18,609 passed, 24 failed, 7 not executed; seven tests exceeded the time limit |
| Glossary, parity and port-addition checks | Pass |
| `scripts/publish-guard.sh` | Not run: it checks commits, and there are none |

The 24 failures:
- **19 were caused by my parallel tool build.** It left `hud2-proof` without its fonts, and one HUD test runs that tool. After a
  normal build of the tool, those 19 cases pass, three times out of three.
- **2 are the known P1091 HUD goldens,** which still fail.
- **3 are server tests listed in `docs/TEST_FLAKES.md`** (a bot's kill credit, a mine explosion, a pod rescue). Each passed three
  times out of three alone.

I did not repeat the whole suite. The run is recorded in `docs/TEST_FLAKES.md`.

## Not verified
- **The browser build in a real browser.** Tests cover the shared code and the browser's gather step, not its drawing.
- **A live two-client session.** The captures set ship state directly.
- **Remodelled (HD) hulls.** Openings are measured on the native mesh. If a remodel moves or resizes a nozzle, the disc may not
  fit it.

## Notes for the reviewer
- **Replaced from NG4B:** W no longer gives full glow. `ThrustsForward` is gone, and the NG4B tests that pinned it now pin the new
  levels.
- **Halo position:** calm halos are drawn slightly nearer the camera, which softens the straight cut NG4B noted where a glow
  meets the hull.
- **SDK:** `global.json` asks for 10.0.405 and `~/.dotnet` has 10.0.404, so I used a copy of 10.0.405, as NG4B did.
- **Parity rows:** `EFX-0031` updated, `EFX-0032` and `EFX-0033` added. Line numbers in `docs/PORT_ADDITIONS.md` refreshed.
- **Capture tool:** `ng4-glow-proof` has new scenes and accepts name prefixes such as `look-dark-*`. Keep a run to about 20
  scenes: the client drops the frozen server after about 90 s.
- Nothing is committed or pushed.
