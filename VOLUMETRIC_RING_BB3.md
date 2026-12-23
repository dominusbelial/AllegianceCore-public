# BB3: the Volumetric explosions now have the original's ring

When a ship, station or mine blows up, a glowing ring now spreads out from it with the default desktop effects too. Until now
only `--fx native` and `--fx enhanced` drew it, so most desktop players never saw it. It is the same ring in size, colour,
brightness and timing: it lies flat with what exploded, grows for one second and fades. Missiles and asteroids still have
none, as in the original. The fireballs themselves are unchanged.

It works with both kinds of Volumetric fireball (`--fx volumetric` and `--fx displaced`), with HD lighting and bloom, with the
optional sparks and smoke, and in the browser when Volumetric is switched on there.

## Decision for you
**Is the ring clear enough around fighters with `--fx displaced`?** Those fireballs are solid and nearly as wide as a fighter's
ring, so they hide most of it from above. I left it so, because a ring shining through a solid ball would look wrong. The
default, `--fx volumetric`, is see-through and shows the whole ring.

## Captures
Real game window with software rendering, 0.7 seconds into the blast. Columns: from above, at 45 degrees, from the side. From
the side the camera is exactly in the ring's plane, so the ring vanishes, as in the original.

**Fighter, 1920x1080.** Rows: Native, Enhanced, Volumetric before, Volumetric after, displaced before, displaced after.

![Fighter blast](docs/reports/BB3_assets/fighter.png)

**Station, 1920x1080.** Same rows.

![Station blast](docs/reports/BB3_assets/station.png)

**HD lighting and bloom.** Rows: Enhanced, Volumetric before, Volumetric after, displaced after. Columns: fighter from above and
at 45 degrees, station from above and at 45 degrees. The ring stays orange and thin.

![HD lighting and bloom](docs/reports/BB3_assets/hd.png)

**From behind, and with the camera inside the ring.** Columns: Native, Volumetric, displaced. Rows: from below, from inside.
Inside a displaced fireball the solid surface fills the view and hides the ring.

![Behind and inside](docs/reports/BB3_assets/views.png)

**With sparks and smoke on** (`explosions.ejecta`, off by default). Rows: Volumetric before, Volumetric after, displaced after.
Columns: at 45 degrees, from below, from inside.

![Sparks and smoke](docs/reports/BB3_assets/ejecta.png)

**Small window, 640x480.** Rows: Volumetric after, displaced after.

![Small window](docs/reports/BB3_assets/small.png)

**Browser with Volumetric switched on**, 0.7 seconds into a fighter-sized blast.

![Browser](docs/reports/BB3_assets/browser.jpg)

## Frame time with ten blasts at once
Eight fighters and two big ships at 1920x1080, held at 0.5 seconds. **This is software rendering on a machine busy with other
work, so only the difference means anything.** The ring was switched off and on every ten frames within one run, so both columns
had the same load.

| Fireball | Without ring, median | With ring, median | Difference |
| --- | --- | --- | --- |
| Volumetric (default) | 49.5 ms | 56.2 ms | +6.7 ms |
| Displaced | 18.7 ms | 19.2 ms | +0.5 ms |
| Volumetric with sparks and smoke | 40.0 ms | 46.2 ms | +6.3 ms |

The build from before BB3 measured 62.0, 34.6 and 49.8 ms. Those were separate runs under a different load, so they do not show
that anything got faster. The ring adds one draw call per frame, or two per blast with sparks and smoke on.

## Choices I made
- **One ring.** Place, shape, colour and fade come from `ShockRing`, which Native and Enhanced now also use for the colour. The
  new `ShockRingRenderer` only decides when to draw it.
- **Order.** The default fireball only adds light, as the original's sprites do, so the order does not change the picture.
  Displaced fireballs hide the part of the ring behind them.
- **With sparks and smoke** the fire and smoke also hide things behind them. The ring is then drawn in two shares that add up to
  exactly one: the part behind the blast before the fire, the part in front after it, with a gradual change between them. A hard
  cut would show as a line across the ring from above.
- **On by default, without a flag.** The plan wants new visuals off at first (`docs/plans/MODERN_ALLEGIANCE_PLAN.md:65`), but this
  is the original's own effect and was approved on 2026-12-23.
- **Cockpit interior.** The protected area still fits: a test confirms it is never smaller than the ring drawn. Only a comment
  changed there.

In the original: sizes and colours `WinTrek/trekigc.cpp:114-162`, drawing and fade `effect/explosion.cpp:143-176`, both under
`Allegiance/src/`.

## Gate
| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 245 tool projects built, 32 minutes |
| New tests and the BB2 ring tests, 3 times alone | 117 of 117 each time |
| One Fast suite | **Failed**: 19,251 tests, 5 failed, 40 over the time limit, 1283 s on a heavily loaded machine. No BB3 test failed |

The five failures, each rerun three times alone on this tree:

| Test | Alone | Known in `docs/TEST_FLAKES.md`? |
| --- | --- | --- |
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct`, 1920, Classic and Modern (2) | fails 3 of 3 | Yes, with the same picture hashes |
| `DeadLatchRespawnLiveTests.Remote_client_sees_victim_again_after_death_and_respawn` | passes 3 of 3 | Yes |
| `P1048IngressAndLatencyTests.Loopback_WS_and_TCP_round_trip_and_actual_framing_overhead_are_measured` | passes 3 of 3 | Yes, with the same value |
| `P1065BotIdentityTests.Fixture_uses_the_brokers_canonical_identity_version_and_password_and_cleans_messages` | passes 3 of 3 | **No, new.** Its helper process did not answer within 15 s. BB3 does not touch that code, so load is the likely cause |

Two of the 40 slow cases were BB3's own: tests that start the real game took 25.4 and 19.9 s. After the suite I moved that group of
four to the Live tier, where long tests belong, and corrected a line reference in a test comment. I then rebuilt and repeated the
three runs alone, which are the ones in the table. The Fast suite was not run again, as the brief allows one. I did not look into the
other 38 slow cases.

## What still needs a person
- **A look on a real graphics card**, and a frame time there. All my captures and timings use software rendering.
- **A look in a real match**, including the cockpit interior, which I checked with numbers and not with a capture.

## Limits
- **Two blasts behind each other, with sparks and smoke on:** the front of the farther ring is drawn over the nearer blast's
  smoke. Without sparks and smoke this cannot happen.
- **The browser run** used this client with asset packs copied from an older local build, plus two sounds they lacked. I also used
  a shortened scratch copy of `tools/p1083a-browser-volumetric.cjs`, because typing into its sign-in form did not work here. It
  ran in the Classic style only. The client reported one ring in each frame up to 0.88 seconds and none from 1.17 seconds. The
  script then stopped at its own frame-count check, which needs the timing part I had cut.

## Where it is
- **Drawing:** `src/Allegiance.ClientCore.Game/Rendering/ShockRingRenderer.cs`, called from `Game1.Rendering.cs`, and from
  `Game1.Volumetric.cs` in the browser.
- **Tests:** `tests/Allegiance.ClientCore.MonoGame.Tests/BB3VolumetricRingTests.cs`. Four of them, in the Live tier,
  start the real game and compare the picture with the ring off and on.
- **Captures and timing:** `tools/bb3-volumetric-ring-proof`; its header lists the options. `sheet.py` there makes the image sheets.
- **Documents corrected:** the comment in `Game1.Rendering.cs`, the BB2 and NE1 reports, parity row EFX-0036 and the glossary. New:
  a row in `docs/PORT_ADDITIONS.md`.
