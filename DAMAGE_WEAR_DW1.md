# DW1 — damage wear on the remodels

Remodelled ships and stations now show their damage: panel seams appear, the edges wear, and just
before death the deepest wear glows as molten cracks. Repair removes it. It is visual only, and both
flags are **off** by default: `visuals.ships.damageWear` and `visuals.stations.damageWear`.

## Needs attention in review

1. **`NativePbr.fx` has not been through `mgfxc`.** The worn techniques in `NativePbr.ogl.mgfxo` were
   translated from the `.fx` by `tools/dw1-worn-shader/derive.py`. They link and draw on OpenGL, but a
   real compile could still reject the HLSL. Rebuild with `scripts/build-shaders.sh`, then rerun the
   captures.
2. **The seams in the captures are a stand-in.** The bakes on this machine have the edge-wear mask but
   no seam mask, and there is no HD pack with `damageAlpha`. `tools/dw1-wear-proof/make_pack.py` built a
   test pack from the real `fig05` and `ss24a` bakes and drew a plain grid as the seams.
3. **The reference images were not available here** (`fx-reference-2026-12-22*.png`). The molten look
   follows the brief's text and needs a look against them.
4. **The browser shows no wear.** Its `NativePbr.xnb` was not rebuilt; it keeps drawing the stock look.

## How it works

The driver is the smoke's own vent count (`DamageDebrisTracker.DamageFrameCount`; native
`effect/thinggeo.cpp:1358-1395`), taken where the smoke emitters are gathered.

| Vents | Hull | Look |
| --- | --- | --- |
| 0 | above 90 % | The stock technique, so nothing can differ |
| 1–5 | 90–41 % | Seams fade in, first scuffs on the sharpest edges |
| 6–8 | 40–11 % | Seams full, wear spreads to every edge, toward `base*0.85+0.06` |
| 9 | 10 % and below | Whole wear mask, `base*0.5+0.30`, rougher, a little more metallic, molten cracks |

- **Fades:** each vent fades in over 0.3 s, so wear never runs ahead of the smoke. After a vent closes,
  its wear takes 0.3 s to go, within the 0.35 s its last puffs live.
- **Final stage at 9 vents:** the brief says 9–10, but ten vents need a hull of exactly 0, which counts
  as destroyed. The final stage is therefore complete at 9.
- **No memory:** the look depends only on the current hull. A respawn, a launch, an escape pod or a new
  mission starts from its own hull value.
- **Stations** start from the wear already in their colour map, and damage only adds. A captured station
  opens no vents (SS1), so it gets no wear either.
- **Own lights** (windows, strips) are never darkened or covered.
- **Cloak:** wear fades out as a ship cloaks and is gone by half opacity. My first version did not do
  this, and the molten glow outlined a cloaked ship. That would have broken the fairness rule.

Wear needs the HD lighting (PBR) mode and a schema 3 pack entry with `damageAlpha: true`. The target
preview, the hangar and the model inspector stay pristine.

## Alpha safety

The masks sit in texture alpha, which Classic HD stations and cloaked ships blend with. For
`damageAlpha` materials, the colour map used by those paths now always reads alpha 1 (a GL texture
swizzle in `HdCompressedUpload.cs`). Without swizzle support, the hull falls back to its native texture.

The danger is real: the base code with a masked pack draws the Classic station nearly invisible.

![Classic HD station at 10 %: base code (left), DW1 (right), same masked pack](docs/reports/DW1_assets/classic-hd-station-base-vs-dw1.jpg)

![Cloaked ship at 10 %: Classic HD base code, Classic HD DW1, PBR DW1 with the flag on](docs/reports/DW1_assets/cloaked-ship-classic-hd-base-vs-dw1-and-pbr.jpg)

## Captures

Real `Game1` frames on a virtual display with software GL, hull at 100, 60, 30 and 10 %, read left to
right and top to bottom. I looked at all of them.

**Fighter**, Classic HUD, then Modern HUD:

![](docs/reports/DW1_assets/ship-pbr-classic-100-60-30-10.jpg)
![](docs/reports/DW1_assets/ship-pbr-modern-100-60-30-10.jpg)

**Station**, Classic HUD, then Modern HUD:

![](docs/reports/DW1_assets/station-pbr-classic-100-60-30-10.jpg)
![](docs/reports/DW1_assets/station-pbr-modern-100-60-30-10.jpg)

**Repair**: 10 %, then 0.15 s after a full repair, then pristine:

![](docs/reports/DW1_assets/ship-repair-10-to-100.jpg)

At 60 % the change is subtle, especially at range: the brief's `base*0.85+0.06` barely moves mid-grey
paint. The molten stage is clear. Its thresholds are the `MOLTEN_*` defines in `NativePbr.fx`.

## Checks

**Pixel comparisons** (SHA-256 of 1280×720 frames, fighter and station, hull 100 % and 10 %). A repeat
run gave the same hashes.

| Comparison | Result |
| --- | --- |
| Flags off vs. base code, PBR and Classic HD | identical |
| HD textures off vs. base code (fighter at 100 %) | identical |
| Masked pack vs. the same pack with alpha 1: Classic HD station, Classic HD fighter, cloaked fighter in Classic HD and PBR | identical |
| Flags on, pack without `damageAlpha` | identical to flags off |

**GL check** (`dw1-wear-proof check`, also run by a unit test): all four worn techniques link, differ from
stock by at most 1/255 at zero wear, and never write a mask as opacity. In `NativePbr.ogl.mgfxo`, the
stock shaders and techniques are byte-identical to the previous file.

**Gate**

- Solution build: 0 warnings, 0 errors. `tools/build-tools.sh`: all 227 projects build.
- New tests, 3× alone: all pass. They cover the brief's list, except that
  flag-off frame identity is proven by the pixel comparisons above, not by a unit test.
- One Fast suite: **4 failures and one test-host crash, all already in `docs/TEST_FLAKES.md`.**
  - Two are the known HUD golden mismatch on this machine.
  - `P1047` hits the SDK pin; it passes in a copy without `global.json`.
  - `SideElimination…zero_players` passes 3/3 alone.
  - The `ClientCore.Tests` host crash left 119 cases without a result; all pass when rerun.
- Glossary links, port additions and parity scorecard: OK.
- `scripts/publish-guard.sh` checks commits, so it has not run. I searched the new files for home paths,
  emails and addresses and found none.

SDK 10.0.404 was used, because the pinned 10.0.405 is not installed here.

## Files

- **New:** `Rendering/HullWear.cs` (levels and fades), `tools/dw1-worn-shader/derive.py`,
  `tools/dw1-wear-proof/` (captures, GL check, test pack), `DW1HullWearTests.cs`.
- **Changed:** `HdPack.cs` (`damageAlpha`), `HdCompressedUpload.cs`, `HdMaterialRenderer*.cs`, the native
  ship and station renderers, `Game1*.cs` (wiring), `VisualFlags.cs`, `NativePbr.fx` and its compiled file.
- **Docs:** glossary, guide, README, shader notes, port additions, flake ledger, and parity row `EFX-0024`.

To repeat the captures, see the header of `tools/dw1-wear-proof/Program.cs`.
