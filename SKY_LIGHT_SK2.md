# SK2: the sky lights the ships, stations and asteroids (MA-025)

![A view like the target, sky light off and on](docs/reports/SK2_assets/01-view-like-the-target.jpg)

Left off, right on, in every picture of this report. The real client in a real window, on software rendering, with a remodelled fighter, station and rocks.

## What a player sees

- **How to turn it on:** options menu, Visuals page, **Sky light**, or start with `--visuals space.skyLight=on`. It needs the new sky (`--sky procedural`) and HD lighting. **It is off by default.** With it off, nothing changes.
- **The strong blue on shaded sides is gone.** In a red sector the dark side of a station is a dim grey-red, in a green one it is greenish.
- **The side towards the clouds takes a little of their colour.** The key light from the sun is as before.
- **Paint looks more like its own colour.** A red fighter stays red on its shaded side instead of turning violet.
- **Ships, stations and rocks agree with each other,** near and far, with and without HD maps.
- **Bare metal reflects a soft patch of the clouds** instead of the old sheen. It is subtle.
- **In a strongly red sector, ships from about 800 m outward differ less in colour from the sky behind them.** They differ slightly more in brightness. See the table below.

| | |
|---|---|
| The four agreed views, all objects together, new sun | [02](docs/reports/SK2_assets/02-four-views-new-sun.jpg) |
| The same with the old sun | [03](docs/reports/SK2_assets/03-four-views-old-sun.jpg) |
| The cloud to one side of the camera | [04](docs/reports/SK2_assets/04-cloud-from-the-side.jpg) |
| Fighter, bomber, station and rock one by one, red sector and against the sun | [05](docs/reports/SK2_assets/05-close.jpg) |
| Running engines and a cloaked fighter (middle) | [06](docs/reports/SK2_assets/06-engine-glow-and-cloak.jpg) |
| An 800x600 window | [07](docs/reports/SK2_assets/07-small-window.jpg) |
| Without the HDR scene | [08](docs/reports/SK2_assets/08-hdr-off.jpg) |

**One side effect:** the white faces of engines that are *not* running turn from pale blue to pale pink near the golden sun (first picture). They are white paint that shows the light, not a glow. The glow of running engines looks the same.

## Can you still see an enemy?

Five fighters in front of the clouds, new sun on, 1920x1080. Each cell is **off → on**.

| Sector, distance | Brightness contrast, clearest tenth (1 = none) | Brightness contrast, typical (1 = none) | Colour difference, typical (0 = none) | Colour difference, worst ship |
|---|---|---|---|---|
| Bright, 250 m | 1.68 → 1.66 | 1.40 → 1.38 | 0.116 → 0.111 | 0.089 → 0.085 |
| Bright, 800 m | 1.60 → 1.59 | 1.38 → 1.36 | 0.106 → 0.101 | 0.074 → 0.071 |
| Bright, 2000 m | 1.56 → 1.56 | 1.33 → 1.34 | 0.099 → 0.096 | 0.064 → 0.063 |
| Red, 250 m | 1.48 → 1.54 | 1.11 → 1.15 | 0.063 → 0.061 | 0.045 → 0.047 |
| Red, 800 m | 1.31 → 1.34 | 1.09 → 1.11 | **0.057 → 0.045** | **0.044 → 0.035** |
| Red, 2000 m | 1.27 → 1.31 | 1.07 → 1.08 | **0.054 → 0.037** | **0.037 → 0.021** |
| Dark, 250 m | 1.34 → 1.37 | 1.18 → 1.16 | 0.080 → 0.082 | 0.058 → 0.068 |
| Dark, 800 m | 1.32 → 1.34 | 1.16 → 1.15 | 0.075 → 0.074 | 0.047 → 0.059 |
| Dark, 2000 m | 1.30 → 1.33 | 1.16 → 1.15 | 0.074 → 0.076 | 0.042 → 0.055 |

- **Bright and dark sectors:** about the same as before. In the dark one the worst-placed ship is easier to see.
- **Red sector:** brightness contrast is slightly better at all distances. Colour difference falls by a fifth at 800 m and by a third at 2000 m. This follows from the task: the blue was the contrast to the red sky. Making the second light brighter or paler did not bring it back.
- **Lower limit:** in no direction is the light more than 3% darker than native's. A test checks this for every sector of the shipped maps, and an upper limit too.
- **Cloak:** a cloaked ship gets no reflection. It looks about as visible as before; that is judged from the pictures, not measured.
- **Side colours and damage wear:** the lights are kept pale so that paint keeps its colour. A worn hull uses the same new light, and without a sky it matches the present worn shader exactly.

## How it works

1. **The key light** keeps native's direction and colour.
2. **The constant blue second light** keeps its direction and becomes 15% brighter, but takes the colour of the sky. Native sets it to (0, 0.5, 1) in every sector (`Allegiance/src/Igc/clusterIGC.h:321-324`).
3. **The flat ambient** takes a pale tint of the sky's average colour, at the same brightness as before.
4. **One new soft light** comes from the side where the sky is brightest. A dim or even sky gives little of it.
5. **The reflection** is one soft patch in the direction of the clouds, wider on rough metal. It contains no sun. Next to the strongest sun rim, the weakest colour channel is 0.78 with and without it, so the two do not add up to a white edge.

Everything comes from SK1's sector description and its average light. If the sky is still being made, the light fades in over 0.4 s.

**Which path draws what**

| Path | Used by | Sky light |
|---|---|---|
| HD shader | Models with HD maps, which includes the pack models and their far rock versions | Yes, with reflection |
| MonoGame's fixed effect | Models without HD maps, or while the maps load; missiles, probes and other solid objects | The same light, no reflection |
| Far ship sprites | Very distant ships | No. They were never lit |
| Target pane, hangar, inspector, menus, cockpit interior, smoke and trails | | No, unchanged on purpose |

The fixed effect can do three lights and an ambient, so the sky light was built from exactly that. This is why both paths agree and there is no jump when a model or its maps change. A picture check compares them in 40 directions: at most 0.2 of 255 levels apart.

The sky light has its own shader file, `NativePbrSky.fx`; the present shaders are used unchanged when it is off. With HD lighting off, the classic models look as before.

## Rejected on the way

| Tried or considered | Why not |
|---|---|
| A full light-per-direction lookup in the HD shader only | The fixed effect cannot do it, so models would differ and jump. In every shipped sector the one soft light points within 15° of the cloud |
| Stronger colours | Pink engine faces, and one red over the whole fighter |
| Nearly neutral light | No longer visible that the sky does anything |
| A paler or brighter second light, for the red sector | Did not recover the lost colour difference |

## Cost

200 ships in view, 1920x1080, bright sector, new sun on. **Software rendering on a busy machine, so the numbers only compare.** Eight measurements each, taken in turn.

| | Sky light off | Sky light on |
|---|---|---|
| Fastest median frame time | 743 ms | 757 ms |
| Range of median frame times | 743 to 1130 ms | 757 to 1269 ms |
| Memory allocated per frame | 2.03 to 2.20 MB | 2.02 to 2.05 MB |

The difference is smaller than the noise. The sky light itself allocates nothing per frame (tested); the 2 MB are there without it.

## Checks

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| All 265 tool projects | 0 warnings, 0 errors. Built as **one generated solution** instead of with `tools/build-tools.sh`, which builds the same projects one after the other |
| New tests (`HullLightTests`), three times alone | 10 of 10 each time |
| Fast suite, once | 20,340 tests; **the runner reports FAIL**: 8 failed tests, listed below, and 48 slower than its 10 s limit (load 20 to 80 on 16 cores, other work) |
| OpenGL check, software renderer (`light check`) | pass |
| Glossary links, port additions, parity table, derived sun and sky shaders | pass |
| `publish-guard.sh` | not run: it reads commits and there are none. The changed files were searched for home paths, emails, IP addresses and secrets: nothing found |

The failed tests:

| Test | Alone | |
|---|---|---|
| `BB1CameraFacingTests.No_source_reads_camera_axes_from_view_rows` | passes 3 of 3 after the fix | **Caused by this task**, fixed: a variable in the proof tool had a name the guard reserves for cameras. The suite was not run a second time |
| `P1091HudOverlapTests`, 1920 Classic and Modern | not rerun | Known: same picture hashes as in `docs/TEST_FLAKES.md` |
| `P1017BuyFlowLiveTests.Money_change_while_docked...` | passes 3 of 3 | Known under load |
| `P975ReceiveContainmentTests.MalformedLogonAck...` | passes 3 of 3 | Known under load |
| `P1065BotIdentityTests.Fixture_uses_the_brokers...` | passes 3 of 3 | Known under load, same message |
| `P1051ResumeAuthenticationTests.Valid_WS_resume...` | passes 3 of 3 | Known, same values |
| `GameOverPlayersWireTests.Rejoined_player...` | passes 3 of 3 | Known test, but a **new message** ("Sequence contains no matching element"). Added to the ledger |

**One new test is slow:** the check of all shipped sectors took 90 s in the full run and about 15 to 25 s alone, over the 10 s limit. SU1's check of the same kind is slow too (59 s). It makes 38 or more real skies; smaller ones were not faster. Someone may want to move both out of the fast tier.

## Is "off" really identical?

The four views were compared with a build of the unchanged base, with the old and the procedural sky.

- **Procedural sky:** up to 435 pixels differ per view. The larger patches are **blinking navigation lights** caught at another moment, the rest single stars. The base differs from itself in the same way.
- **Old sky:** thousands of pixels differ, nearly all by at most 2 levels of 255. The base differs from itself by more (up to 20,782 pixels).
- **Shaders:** without a sky, the new shader gives the same picture as the present ones, 0 levels apart.

So no difference on hulls was found, but the pictures cannot be compared bit by bit while lights blink.

## Differences from the brief and notes for the reviewer

- **The plan's MA-025** asks for the HD path only. The brief also wants all models to agree, so the fixed effect got the light too. The plan text is updated.
- **`NativePbr.fx` has two new blocks** that only the sky shader compiles. The compiled stock file is therefore unchanged, and its recorded source hash was updated by hand. `mgfxc` is not on this machine; the sky shader is derived by `tools/sk2-sky-shader/derive.py`, as SU1 did.
- `tools/dw1-worn-shader/derive.py` stops with "NativePbr was built by mgfxc; there is nothing to derive". It does the same on the unchanged base.
- The browser version has only the black sky, so it never uses this light.

## What still needs a person

1. **Judge the look and decide about the default.** It stays off until then.
2. **The red sector at 800 m and beyond:** play a few fights and decide whether the smaller colour difference is acceptable.
3. **Frame times on a real graphics card.** The shader was never run on one.
4. **Android and a VR headset** were not looked at.
