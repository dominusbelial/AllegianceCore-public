# MA-047: local look packs

## What a player gets
A player can put their own models, textures and sounds in the game, and turn them on and off while they play.

- **Install:** put the pack's folder in `look-packs`, beside `player.json`, and start the game.
- **Switch:** each pack has its own row at the end of the graphics menu (**Ctrl+F6**), in the Classic and the Modern HUD. A new pack
  starts off. The choice is saved.
- **During a match:** the old look stays until the new one is loaded. Off again brings back the look from before.
- **A bad pack is refused whole**, and its row says why in one sentence. The other packs keep working.
- **Two packs that change the same file:** the one turned on last wins. The other pack's row says how many files it lost.
- **Hits do not change.** Size, hardpoints, shields and hit shapes always come from the original art.
- **Without packs nothing changes:** no folder is made, no row is added and nothing is saved.

**A server owner** has nothing to set up. The server is not told about packs, and other players see nothing of them.

How to install and make a pack: [docs/LOOK_PACKS.md](docs/LOOK_PACKS.md).

![Two packs on](docs/reports/MA047_assets/3-blue-and-orange-modern-1920x1080.jpg)

*Two test packs on, Modern HUD. I generated their shapes and colours; they are plain on purpose.*

More pictures:
[no pack](docs/reports/MA047_assets/1-none-modern-1920x1080.jpg),
[off again](docs/reports/MA047_assets/6-off-again-modern-1920x1080.jpg),
[a texture only, Classic HUD](docs/reports/MA047_assets/5-green-paint-classic-1920x1080.jpg),
[one pack at 800x600](docs/reports/MA047_assets/2-blue-classic-800x600.jpg),
the menu with two packs that overlap in [Classic](docs/reports/MA047_assets/4-panel-overlap-classic-1920x1080.jpg) and
[Modern](docs/reports/MA047_assets/4-panel-overlap-modern-800x600.jpg), and
[a refused pack](docs/reports/MA047_assets/4-panel-refused-classic-800x600.jpg).

## Needs a person
1. **Decide if packs may make things easier to see.** A bright enemy ship is allowed today, because a pack only has to keep the
   original's size within 80 % to 125 %.
2. **Try real packs made by an artist.** So far only my generated test packs have been used.
3. **Time it on a real graphics card, and listen to the sounds.** I used software rendering on a busy machine, without a sound card.
4. **Review the pictures before a push.** They show classic game art around the test shapes.
5. **Decide about an older bug in the ship look switch** (MA-020), described under Gate.

## Choices I made
- **Strict file list.** Only `.mdl`, `.png`, `.wav` and `.ogg` beside `pack.json`. A read-me or a hidden file such as `.DS_Store` also
  refuses the pack. That is easy to explain, but authors will run into it.
- **Every file is decoded before use**, in the background and with limits on size. A file that changes after this check is not used.
- **A pack's model wins over both ship looks**, so it stays when the player presses Alt+L. A pack's texture alone is not put on
  remodelled ships, because it does not fit their shape.
- **New packs need a restart.** After a repair, off and on again is enough.
- **Not covered:** HUD, effect, sky and planet pictures, music and training recordings. Pack art gets the native lighting, without HD maps.
- **512 MB of graphics memory** for all packs together. What does not fit is shown as the original.
- **MA-042 is not in the base**, so there are no content hashes. The manifest code is one small file (`LookPacks/LookPack.cs`).

**Native:** it replaces art by folder too, but reads `Mods` only at start, without a manifest or a list
(`Allegiance/src/WinTrek/WinTrek.cpp:2755-2784`). It takes hit shapes (`.cvh`) only from the main artwork folder
(`Allegiance/src/_Utility/HitTest.cpp:671`, `Allegiance/src/_Utility/Utility.cpp:105-128`). Packs follow that rule.

## Proof
| Question | Result |
| --- | --- |
| Do hits stay the same? | One recorded battle, played without packs and with a pack switched 179 times: all 10,792 frame lines identical, including 1,422 hits, 214 targets and 9 shield shapes. The pack's art was ready in 2,709 frames. The tool injected the hit messages; nobody fired live shots. |
| Does off give the previous look? | Yes, the same picture byte for byte in the GL check. No graphics memory was left behind after 48 switches. |
| Also in a running match? | Yes, in the real client on a local server, at 1920x1080 and 800x600, Classic and Modern. |
| Good, partial, broken, forbidden, overlapping packs? | Covered by the new tests. |
| Hostile packs? | Huge pictures, broken and randomly damaged models, pictures and Ogg files, `..` names and links: all refused, no crash. |

**Speed while switching**, software rendering, longest frame against the longest of the 60 frames before it: 84 ms against 44 ms in Classic at
1920x1080, and 17 ms against 17 ms in the other three cases. An earlier run on a busier machine had frames up to 163 ms, without
a figure from before the switch to compare with.

To repeat: `tools/ma047-pack-proof` (`check` and `game`), and the `battle` mode of `tools/ma019-look-proof`.

## Gate
| Check | Result |
| --- | --- |
| Build of `AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 256 projects build |
| New tests, 3 times alone | 41 of 41 each time |
| Fast suite, once | **8 failed**, 19,702 passed, 9 not run |
| Glossary and port-additions checks | pass |

**The 8 failures come from 7 tests**, all already listed in `docs/TEST_FLAKES.md` with the same symptoms. Run alone three times:
- The two `P1091HudOverlapTests` picture cases fail every time, with the same picture hashes as before my change.
- `MissileBroadcastTests.Directly_fired_missile...` passed 2 of 3.
- The other five passed 3 of 3.

The suite also marks 41 cases as over its time limit; none is a new test.

**The older bug in the ship look switch.** Rarely, a remodelled ship appears for a moment in its plain texture, before its HD maps are ready.
`MA020LiveLookTests.The_switch_never_waits_mixes_or_leaks_on_real_gl` caught it once in six runs, and its check failed once in 48 runs under load.
The cause is a race in `HdMaterialRenderer.MapsSettled`, in a line this task did not change. I left it alone because it
is MA-020's code; the fix looks like one line. Details are in `docs/TEST_FLAKES.md`.

Nothing is committed or pushed.
