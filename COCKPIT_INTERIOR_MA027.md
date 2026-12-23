# MA027: a plain cockpit interior that never hides anything

Base: `f15498edf` (integration, after MA030), branch `claude/MA027`. Changes are left uncommitted in the working tree.
No player has flown with this yet, and its cost on a real graphics card is not measured; see the last section.

## What a player gets

A new option, **Options → Visuals → Cockpit interior** (`--visuals cockpit-interior=on`), off by default. With it on, the
cockpit view has a plain cabin: canopy rails, a low console and side frames. It stays with the ship when you look around.

| Off | On |
|---|---|
| ![Off](docs/reports/MA027_assets/window-1920-classic-off.jpg) | ![On](docs/reports/MA027_assets/window-1920-classic-on.jpg) |

**It opens up wherever it would cover something.** Ships, shots, missiles, mines, probes, rocks, stations, brackets,
labels, the reticle, warnings, chat and every HUD panel get a soft-edged hole. The hole opens at once and closes over a
quarter of a second. Here there is a ship behind every part of the cabin and in every corner:

![Contacts behind the cabin, Classic](docs/reports/MA027_assets/1920x1080-classic-ahead-contacts.jpg)

What a player will notice:

- **The cabin is modest.** In a quiet 1920x1080 view it covers about 6% of the screen. It would cover 10% without the
  holes. In a fight, less is left.
- **At 800x480 almost nothing is left** (1 to 2% when quiet), because the HUD fills that window. The option is safe there
  but hardly worth turning on. [Classic](docs/reports/MA027_assets/window-800-classic-on.jpg),
  [Modern](docs/reports/MA027_assets/window-800-modern-on.jpg).
- **It goes away completely** right beside a station or a large rock, inside a minefield and inside a big explosion. It
  fades back in over a third of a second.
- **There is none** in chase, external and command views, turrets, pods, while docked or dead, with a full-screen panel
  open, with the HUD hidden, in VR, in training, while spectating, with touch controls, or with the Jet HUD skin.

Other captures: [Modern](docs/reports/MA027_assets/window-1920-modern-on.jpg),
[looking left with contacts](docs/reports/MA027_assets/1920x1080-modern-left-contacts.jpg),
[looking back](docs/reports/MA027_assets/1920x1080-classic-rear-on.jpg),
[a full HUD with an open chat line](docs/reports/MA027_assets/1920x1080-modern-busy-6.jpg),
[panels sliding up](docs/reports/MA027_assets/1920x1080-classic-panes-half-up.jpg), and contacts at 800x480 in
[Classic](docs/reports/MA027_assets/800x480-classic-ahead-contacts.jpg) and
[Modern](docs/reports/MA027_assets/800x480-modern-ahead-contacts.jpg).

## The protection, and what was shown

The proof tool runs the real game against a local server, stops the world and draws the same frame with the cabin off and
on. What belongs to a contact or the HUD is measured, not assumed: it is the difference between the frame with it and
without it.

**No pixel of a contact or of the HUD changed**, in Classic and Modern, at 800x480 and 1920x1080:

| Case | Checked |
|---|---|
| Contacts behind every part of the cabin, and in the four corners | at 150, 900 and 5,000 m, looking ahead, left, front right and back |
| Fast contacts | 6 ships moving 60 pixels a frame, with the HUD text positions one frame old |
| Things without a bracket | rounds, missiles, mines, probes |
| Full HUD | target pane, lead, inventory, open chat line |
| Panels on their way up | chat line, command bar, target pane, inventory at 20, 50 and 80% |
| Views and states without a cabin | chase, both external views, command, starmap, menu, hidden HUD, docked, dead, ghost, turret, eject, rapid sector changes: identical to the flag being off (run in Classic) |

**Flag off is the base commit's frame.** The same still frame, with six contacts, was drawn by this tree and by
`f15498edf`: 0 different pixels in both skins and at both sizes. To make two runs comparable, the tool removes what is
random in the game: rock positions, smoke, dust and the launch speed.

The proof found three real gaps while I was building this, all fixed: Classic's weapon and cargo lines at the foot of the
screen, panels that cross the console while they slide up, and the "ARMOR" label of the target pane at 800x480.

## Cost

Release build, 300 frames each. CPU time only: the graphics driver was replaced by one that does nothing
(Mesa's `GALLIUM_NOOP=true`; it crashes when the tool exits, after all results are printed).

| Interior step | Off, median / 95th | On, median / 95th | Footprints alone, median / 95th |
|---|---|---|---|
| 1920x1080, quiet | 0.00 / 0.00 ms | 0.20 / 0.24 ms | 0.02 / 0.02 ms |
| 1920x1080, 100 contacts | 0.00 / 0.00 ms | 0.32 / 0.36 ms | 0.08 / 0.10 ms |
| 800x480, quiet | 0.00 / 0.00 ms | 0.17 / 0.19 ms | 0.02 / 0.02 ms |
| 800x480, 100 contacts | 0.00 / 0.00 ms | 0.26 / 0.37 ms | 0.06 / 0.07 ms |

- **Allocation:** 0 bytes in all 300 frames of every row.
- **Spread:** the machine was shared. Earlier runs of the same step, some beside other work, gave medians up to 0.48 ms
  and 95th percentiles up to 1.55 ms. The plan's budget is 0.5 ms.
- **Whole frame, quiet, 1920x1080:** 1.33 ms off, 1.57 ms on (median). With 100 contacts the whole frame varies more
  between runs than the cabin costs, so those numbers say nothing about it.
- **Size:** 930 triangles (the plan allows 8,000) in 5 draw calls: one for the cabin, four for the holes and for putting
  the result on the screen. The plan asked for 4 at most, so this is one over.
- **Software rendering is slow with it:** at 800x480, a frame went from about 2 to 8 ms in a debug build.

## Choices made

- **Holes, not a transparent cabin.** Each object and HUD mark has a *footprint*: a core where the cabin is exactly zero,
  and a ring where it fades back in. Cores are padded for movement (8 pixels at 1080 rows plus 12% of the radius).
- **Built from what the game already draws.** The footprints read the frame's own draw lists, with the same view and
  projection, so there is no second list of contacts to keep up to date.
- **No hole for what you could not see.** Objects behind you, past the far plane, too small to be drawn or wholly behind a
  rock get none.
- **Some places are always free:** the centre, chat, target pane, minimap, location and orders. Otherwise the cabin would
  flicker with every chat line.
- **HUD text positions are last frame's,** with a wider margin, because the HUD is laid out after the cabin is drawn. The
  HUD still draws on top, so a new label can have cabin behind it for one frame but is never covered.
- **No protection, no cabin.** An overflow, a bad number, a change of ship, hull, sector or window size, or an unknown HUD
  layout gives a frame without one.
- **Same eye, field of view, zoom and aiming.** The cabin has clip planes of its own (0.05 to 6 m), because the scene's
  near plane of 1 m would cut it away. The scene's are untouched.
- **Native:** it hides your own hull in the internal view and draws nothing instead
  (`Allegiance/src/WinTrek/WinTrek.cpp:7297-7300`), which is what "off" does. The eye stays where the port has it; the
  per-hull `cockpt` point (`Allegiance/src/Igc/hullTypeIGC.cpp:80`) is MA-029.
- **The plan** (pillar P4) matched the code. I found nothing to correct.

**Added at the merge:** voice captions (MA-016) are newer than this branch and are not in the text layout, so the cabin now gives
way to them too. `tools/hud2-proof --voice-captions` checks it in every HUD scene. The First Flight prompt and the quick play notice
never share a frame with the cabin: training has none, and that notice goes away at launch.

For developers: **a new scene object or HUD element must be added to `ProtectScene` or `ProtectHud`** in
`Game1.CockpitInterior.cs`, unless it is in a list they already read or placed through `HudTextLayout`. `GLOSSARY.md` says
so too.

## Gate

| Step | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 233 tools build |
| New fast tests, 3 times alone | 17 of 17 each time |
| New Live tests (the proof, 4 cases), 3 times alone | 4 of 4 each time |
| Fast suite, once | 18,172 passed, 7 failed, 7 not run: see below |
| Glossary links, port additions, parity scorecard | pass |

The seven failures:

- **One was mine, fixed.** `BB1CameraFacingTests.No_source_reads_camera_axes_from_view_rows`: my check for bad numbers read
  the view matrix in a way the repo bans. It is a one-line change. Afterwards I ran that test class and the new fast tests
  3 times, the Live cases once, the comparison with the base commit and the solution build again; all pass. I did not
  repeat the whole suite or `build-tools.sh`.
- **Two are the known picture mismatch** `P1091HudOverlapTests` (1920, Classic and Modern), with exactly the hashes in
  `docs/TEST_FLAKES.md`.
- **Four are known timing flakes** in the server tests, all in `docs/TEST_FLAKES.md`. Rerun 3 times alone:
  `SideEliminationLiveTests.Debug_mode_elimination...`, `NpcAsteroidContentionLiveTests.Two_same_side_idle_miners...` and
  `NpcAutopilotLiveTests.Damaged_npc_take_cover...` passed 3 of 3;
  `BallotVotingLiveTests.Draw_end_to_end_offer...` passed 2 of 3, and the ledger already lists it as failing alone too.

`scripts/publish-guard.sh` reads commits, so it could not run on uncommitted work. I searched the changed files for its main
patterns (home paths, email, keys, private addresses) and found nothing new. The new pictures still need its media review.

To repeat the proof, from the repository root with the artwork path set:
`dotnet tools/ma027-cockpit-proof/bin/Debug/net10.0/ma027-cockpit-proof.dll <output dir>` with `--shots`, `--only-cost`,
`--frame` or `--window`.

## What still needs a person

1. **Fly with it.** Is it pleasant, or do the holes distract in a real fight? I only saw still pictures.
2. **Fairness.** Holes can draw the eye: a faint, half-cloaked ship you can already see gets a hole like any other. A
   veteran should judge whether that is acceptable before this is ever on by default.
3. **Measure on a real graphics card,** at 1920x1080 and higher, with and without MSAA. The cabin uses its own 4x MSAA
   image.
4. **Decide about small windows.** At 800x480 so little is left that hiding the option there may be better.
5. **The browser client** shows the option in its list, but it does nothing there.
