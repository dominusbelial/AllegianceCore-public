# P1170: the infection gauge

2026-12-23. Shows only in zombie games, which are off by default.

## What a player gets

**In a normal game: nothing changes.** No extra packet is sent and nothing new is drawn.

**In a zombie game, the pilot who is hit by a Lance sees:**

- **A gauge left of the hull readout**, for example "INFECTED 30%", with a bar and a line that says what to do:

  | Meter | The gauge says | Outline |
  |---|---|---|
  | Below half | FADES IF NOT HIT | White, single |
  | From half | DOCK TO CURE | Warning colour, single |
  | From 80 % | DOCK NOW TO CURE | Warning colour, double |

  A small mark on the bar shows where it stops fading.
- **Two warnings**, each once per infection and with the usual critical-message sound:
  - At half: "Infected: dock to cure at a friendly station. It no longer fades."
  - At 80 %: "Infection critical: dock now, or you join the hive." This replaces the first one.
- **"Infection cured"** across the screen after docking at a friendly station.
- **"You are now with the hive"** across the screen, once, when the pilot's side becomes the hive.

The gauge disappears after a cure, a death, a new ship, a side change and the end of the match. Nobody else is told: not the
gunner, the attacker or the team.

**With P1168 merged, a full meter converts the pilot, and the hive line appears then.** A test with two real clients covers it.

## Captures

From the real game window, against a local zombie server. Hits, cure and death are real; the side change is faked.

| State | Picture |
|---|---|
| 30 %, Classic, 1920x1080 | [picture](docs/reports/P1170_assets/rising-classic-1920x1080.png) |
| 58 %, Modern (compact), 1920x1080 | [picture](docs/reports/P1170_assets/holding-modern-1920x1080.png) |
| 86 %, Classic, 800x480 | [picture](docs/reports/P1170_assets/critical-classic-800x480.png) |
| 86 %, Modern (compact), 800x480 | [picture](docs/reports/P1170_assets/critical-modern-800x480.png) |
| Cured, in the hangar | [picture](docs/reports/P1170_assets/cured-banner-800x480.png) |
| After a death: no gauge | [picture](docs/reports/P1170_assets/after-death-800x480.png) |
| With the hive | [picture](docs/reports/P1170_assets/hive-banner-800x480.png) |

The dark red background in some pictures is not part of this task; the gauge does not draw it.

## The message

`INFECTION_UPDATE`, id **223**, 12 bytes, server to client. It carries the ship, the level and the hold point in percent, the hive's
side, whether the meter holds, and why it ended. The id is listed in `FedMessageDumper.cs`, `GLOSSARY.md` and `docs/PORT_ADDITIONS.md`.

- It goes out at most five times a second while the reading changes, and once when the infection ends.
- An older client records an unknown id and carries on. With an older server, the new client simply never shows a gauge.

## Seams I rely on

| Seam | From | Used for |
|---|---|---|
| `InfectionOf(ship)` | P1166 | The level and whether it holds. I added the hold point and the hive's side to it |
| `ClearInfection`, `LogInfectionEnd` | P1166 | Why the meter ended |
| `InfectionFilled` | P1166 | The full reading is sent just before it is raised, so the client knows the hive before any side change |
| The pilot's own side changing (`JoinSide`) | P1168 | "You are now with the hive" |

**P1168 should know:** the line depends only on the pilot's side becoming the side that infected them, during a running match. It works
whether the side change arrives before or after the ship is lost. No conversion code was touched.

## Choices I made

1. **The hive and cured lines are a separate banner.** The pilot reads them in a hangar, where there is no flight HUD. They last 8 seconds
   and make no sound, because sound was limited to the two thresholds.
2. **The gauge keeps its place** when a target is selected and as the number changes. Labels, captions and the cockpit interior move around it.
3. **It stays on when the player has turned the centre HUD off**, because it asks them to act.
4. **It is hidden in the command view**, like the other flight instruments.

## Limits

- **Browser client:** gets the gauge and the warnings, not the banner.
- **Jet HUD skin:** gets the warnings, not the gauge.
- **Classic at 800x480:** the warning line crosses the small THRUST and FUEL labels. That is where every critical message already appears
  there. The gauge itself covers nothing.
- **The hive banner at 800x480** covers a few HUD labels if it appears in flight. Normally the pilot is in a hangar by then.

## Plan against code

`docs/plans/MODERN_ALLEGIANCE_PLAN.md` has no P1170 task and no zombie pillar. I followed the task text in the brief.
This feature is port-only, so no native behaviour was ported and there is no native line to cite.

## Gate

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | All 238 built, in two parts: another session stopped the script by mistake at project 206, and I built the rest with the same command |
| New and changed tests, 3 times alone | 65 passed, 0 failed, 1 skipped, each time |
| P928 with its Live goldens, 3 times (gate G) | 10 of 10 each time |
| Gauge covers nothing (drawn HUD, 11 combinations of window, style and text size, up to 2560x1440) | All pass, for Classic, Modern and compact Modern |
| Real game window, 1920x1080 and 800x480 | Pass: gauge gone after cure, death and the faked side change; hive line shown once |
| Flag off | No infection message is sent, and every other packet is identical |
| One fast suite | **FAIL**: 18,969 passed, 6 failed, 7 not executed |

About the fast suite:

- **Two fail every time:** the 1920 HUD picture tests, Classic and Modern. They were in the flake ledger already, with the same hashes.
- **Four passed 3 of 3 alone.** Three were in the ledger. `P974SessionOwnershipTests.Reconnect_expiry_notifies_outside_the_world_lock_so_loss_can_dispose`
  is new there; it timed out, and this task does not touch reconnecting.
- **33 tests were over the time limit.** The machine was busy with other worktrees. None of them is a P1170 test.

`docs/TEST_FLAKES.md` has the details. The skipped test is P1166's real-Lance test, which needs `ALLEGIANCE_CRYSTAL_CORE`; my tests use
a stock gun as the Lance.

## Not done

- **Full (not compact) Modern in the real window:** checked only in the drawn-HUD proof. The real-window Modern pictures are compact,
  which is the default.
- **Two real clients in one match:** the pilot-only rule is tested on the server's outgoing packets, not with a second game window.
- **Old builds:** I did not run an older client or server. The claim rests on how the current code handles unknown ids.
- **Sound:** the capture machine has no audio device, so nobody has heard the warnings.
- **`scripts/publish-guard.sh`:** not run, because it needs push arguments. I searched my changes for home paths, addresses, emails and
  secrets and found none.

## Needs a person

1. Fly a zombie match and judge whether the gauge is noticed in a fight, and whether the two warnings come at the right moment.
2. Listen to the two warnings.
3. After P1168 is merged, check once that a real conversion shows the hive line.
