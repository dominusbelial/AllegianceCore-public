# NG4B: engine glow at native size, side tint on by default, optional glow from the thrust key

Ship engine glows now use native's size formula, so the glows of four- and eight-engine ships no longer merge into one
patch. The side-colour tint is on by default. A new option, `visuals.engine.glowFromThrust` (default off), lights the
engines while thrust-forward is held. All three work on desktop and in the browser.

## Decisions for you
1. **Is the tint strong enough at low throttle?** At 25 % it reads up close but not at a distance (numbers below). I added
   no rule for this, as the brief asked.
2. **Should the hull scale be corrected?** The port draws hulls at a median 0.93 of native's scale (0.69 to 1.65). The glow
   follows the drawn hull, so it has the same offset. This was there before NG4B and also affects the hulls themselves.
3. **Should saved profiles get the new tint default?** A profile that has saved visual settings since NG4 has the tint stored
   as off, and keeps it off until the player presses **F** on Options → Visuals. I did not change saved profiles.

## Glow size
Native draws each glow with a half-width of `m_scaleGlow * m_scale` (`effect/thinggeo.cpp:1435`), where
`m_scaleGlow = 1 - (1 - thrust)²` (`:459`) and `m_scale = radius / m_radiusMesh` (`:1187`). `engine/context.cpp:211-224`
confirms that this value is the half-width. The port now does the same with the scale the hull is drawn at, because native
uses one `m_scale` for the mesh, the nozzle positions and the glow. Missiles use the same function.

Half-width at full thrust, in world units:

| Hull | Before | Now | Native |
| --- | --- | --- | --- |
| Adv Fighter (`fig30`, 2 engines) | 3.70 | 1.94 | 2.02 |
| Hvy Bomber (`bom05b`, 4) | 5.22 | 2.25 | 2.34 |
| Attack Carrier (`cap503`, 8) | 67.50 | 33.68 | 35.92 |

- **All hulls:** over the 196 hull model and length pairs with engine frames, the old size was a median 2.0 times native's
  (0.6 to 7.3), a wider range than the 1.2 to 2.5 NG4 reported. `ng4-glow-proof sizes` prints the full table.
- **`GlowSizeFactor` is gone.** Hulls drawn as stand-ins have no native mesh to take a scale from, so their single glow uses
  `StandInScale` = 0.225 × radius, the median of native's scale over those hulls.

## Side tint at 25 % throttle
`visuals.engine.factionTint` is now on by default. **F** or `--visuals engine.factionTint=off` gives the native look.

Pixels that change by more than 24 of 255 levels against the same picture with engines off, in a 960×540 window:

| View at 25 % | Before | Now | Strongest change now |
| --- | --- | --- | --- |
| Twin, close (hull about 175 px wide) | 2,594 | 708 | 198 |
| Four, close | 4,028 | 917 | 126 |
| Eight, close | 8,513 | 1,936 | 147 |
| Fighter about 55 px wide, black sky, per ship | 123-177 | 25-48 | 141-181 |
| Same, HD sky | 70-154 | 17-45 | 105-127 |

Up close the glow is as bright as before but covers about a quarter of the area. At 55 px only a few pixels per nozzle
change, and I could not reliably tell the sides apart by eye. At 100 % all six colours are clear on both skies.

## Glow from the thrust key
Native's glow follows the throttle only (`WinTrek/WinTrek.cpp:8008`), and the afterburner forces it to full
(`effect/thinggeo.cpp:449-451`). At zero throttle with thrust-forward held, the engines therefore stay dark. With
`visuals.engine.glowFromThrust` on (**O** on Options → Visuals), they light fully.

- **Forward is always full:** the key gives full engine thrust at any throttle (`Igc/shipIGC.cpp:2965-2982`).
- **Strafe and reverse do nothing:** the glows sit on the main engines, which push the ship forward. Native treats sideways
  and backward thrust separately, with their own multipliers (`:3010-3018`). Forward and back together cancel (`:2973`).
- **Fairness:** the buttons are already in the state bits of every ship record. A test sends one ship through the owner's
  record and the sector broadcast, and both viewers draw identical glows. No message changed.
- **While ripcording:** the key still lights the engines although the ship cannot manoeuvre. Native's throttle glow also
  ignores ripcording.

## Captures
Taken in the real client window with software rendering. I looked at every sheet below.

**Tint off, before and after:** 25, 60 and 100 % and afterburner.

![Tint off](docs/reports/NG4B_assets/throttle-tint-off.jpg)

**Tint on:** the same views.

![Tint on](docs/reports/NG4B_assets/throttle-tint-on.jpg)

**Six sides:** black sky, then the HD sky, at 100 % and 25 %.

![Six sides](docs/reports/NG4B_assets/six-sides.jpg)

**Thrust-forward held at zero throttle:** option off and on, native colours (top) and tint (bottom).

![Thrust key](docs/reports/NG4B_assets/thrust-key.jpg)

The straight edge where a glow cuts through the hull was already there in NG4.

## Gate
| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| Tool projects | All 230 compile. I ran the check of `tools/build-tools.sh` in parallel instead of the script itself; 14 projects needed a second, normal build because the parallel pass skips referenced projects |
| New and touched tests | 142 passed, three times out of three |
| Fast suite, once | **FAIL**: 18,390 passed, 2 failed, 7 not executed. Seven tests also exceeded the time limit |
| Glossary, parity and port-addition checks | Pass |
| `scripts/publish-guard.sh` | Not run: it checks commits, and there are none |

The two failures are the known P1091 HUD goldens, with the same hashes as in NG4. The run is recorded in
`docs/TEST_FLAKES.md`.

## Not verified
- **The browser build in a real browser.** It is covered by tests of the shared code and the browser's gather step.
- **A live two-client session with the thrust key.** The captures set ship state directly, and the owner and viewer test
  encodes and decodes the real broadcast message.

## Notes for the reviewer
- **SDK:** `global.json` asks for 10.0.405 and `~/.dotnet` has 10.0.404, so I used a copy of 10.0.405, as NG4 did.
- **Changed tests:** the NG4 and P1069 tests that pinned the old size formula now pin the new one. `Tint_is_off_by_default` became
  `Tint_is_on_by_default`.
- **Parity rows:** `EFX-0026` and `EFX-0028` updated, `EFX-0031` added.
- **Other docs:** adding a flag moved lines in `VisualFlags.cs`, so I refreshed those line numbers in `docs/PORT_ADDITIONS.md`.
- Nothing is committed or pushed.
