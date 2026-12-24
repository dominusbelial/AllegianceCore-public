# WN1 — triangle winding in the model converter

**In short (measured at review):** the old rule could turn a triangle the wrong way, but it hardly ever did. In 15 of our finished source models (535,638 triangles) **one** triangle changes (`fig16-rebuild`).
Nine other triangles in three of them face against their own normals under both rules: that is in the models, not in this converter. **Finished packs don't need to be made again for this.**

**Changed at review:** a triangle without a clear normal is now turned like the rest. The brief asked to keep its order, but glTF's front is counter-clockwise and native's is clockwise, so that would have left a hole. None of the 15 models has one.

## The fault

`tools/dw1-wear-proof/make_pack.py`, `write_mdl` (old line 71, before this change):

```python
flip = (cross * normal[tris[:, 0]]).sum(1) > 0
```

The flip decision used the normal of the triangle's **first corner only**. Native models want
triangles clockwise seen from outside; the input glb is counter-clockwise-front (glTF), so a
correctly wound triangle has its geometric normal (`cross`) agreeing with its outward normal and
must be flipped. On sharp edges and thin parts the first corner's normal can belong to another
face or point the wrong way, so the sign of `cross · normal[corner 0]` can be wrong: the triangle
is then left as a hole or flipped into one.

## What the input order means (checked first, as the brief asks)

- The meshes come from `read_glb` (`make_pack.py:37`), which reads glTF accessors as they are.
  glTF defines the front as counter-clockwise; nothing in the script re-winds or mirrors
  positions on the way in.
- Nothing in the script mirrors geometry: `write_mdl` only ever reverses a triangle's corner
  order, and `main` (`make_pack.py:228`) passes the `read_glb` output straight through. The
  `[::-1]` row flips in `main` and `write_dds` are image rows for DDS, not geometry.
- So a triangle that has to go by the input alone must be turned, like every other one.

## The fix

`tools/dw1-wear-proof/make_pack.py:59-77` — new `orient_winding(position, normal, tris)`:

- decides with the **sum of the three corner normals** (`make_pack.py:72-73`), not the first one;
- flips when `cross · sum > 0` (the input agrees with the outward side, so it must become
  clockwise for native);
- when the sum is close to zero, or the triangle is degenerate, the input's own front decides: it is turned and counted (cosine gate `1e-6` of `|cross|·|sum|`);
- `write_mdl` calls it per mesh (`make_pack.py:90`) and prints the counts
  at the end: `"<stem>: N triangles, flipped F to clockwise, U of them on the input's word (no clear normal)"`.

Vertex positions, texture coordinates, chunking (21000 triangles), 16-bit indices and the whole
file layout are untouched; only the per-triangle corner order can change.

## Test

`tools/dw1-wear-proof/test_make_pack_winding.py`, beside the script. One command from the repo
root (numpy from `.scratch/venv`, no OpenImageIO, no game data):

```
.scratch/venv/bin/python tools/dw1-wear-proof/test_make_pack_winding.py
```

Shapes, all made up in the test:

- hard-edged cube (per-face split normals), smoothed cube (shared corners, averaged normals),
  thin plate (2 × 2 × 0.01 box), icosphere (subdivided once);
- a triangle whose first corner's normal points the wrong way while the other two are right.

The test keeps a verbatim copy of the old `write_mdl` (`write_mdl_old`) and shows:

- the old rule leaves the misleading triangle counter-clockwise seen from outside (the hole);
  the new rule flips it correctly;
- the old rule judges the four ordinary shapes right (so the fix only changes misjudged output);
- for those shapes old and new output are **byte-identical**, with the same vertex positions,
  texture coordinates and normals — the no-misjudge case gives the same bytes as before;
- a triangle whose normals sum to zero is turned on the input's word, and counted;
- the counts are printed.

Run 3× alone: OK each time (6 tests).

## Other converters with the same rule (reported, not changed)

- `tools/ma019-look-proof/make_pack.py:46` and `tools/as2-rock-proof/make_pack.py:51` call
  `dw1.write_mdl` — the same function, so they inherit this fix; no separate copy of the rule.
- No other first-corner rule found. The C# side keeps raw winding and never re-judges it:
  `tools/mdl-to-glb/GlbWriter.cs:9` ("raw — native winding (DirectX clockwise-front)"),
  `tools/mdl-to-glb/SidecarDocument.cs:49-50`, `tools/mdl-to-glb/Program.cs:594`, and
  `tools/mdl-to-glb/MdlWriter.cs:196-206` writes `mesh.Indices` in order.
  `tools/mdl-to-glb/GlbImporter.cs:49-56` only validates indices.
- `tools/as2-rock-proof/RockCheck.cs:243-246` and `tools/ma019-look-proof/LookCheck.cs:173-175`
  hand-build clockwise windings directly (no normal test at all).
- `tools/sky-study/decode_sky.py:272-279` samples only the first triangle's winding as a
  diagnostic print; it never rewrites anything.
- `tools/meshy-repair/common.py:172-186` (`estimate_flipped`) compares each face against the
  mesh's dominant normal lobe — a different, diagnostic heuristic, not the converter rule.

## Not done / not checked

- The venv has numpy only, not OpenImageIO, so the full `make_pack.py` pipeline (textures, DDS,
  manifests) was not run end to end; only `write_mdl`/`orient_winding` and the test shapes were.
- No C# project was touched or built; no game window, no bots, no fast suite.
- The `1e-6` cosine gate is a judgement call, not derived from native code; the 15 models measured at review have no triangle near it.
- GLOSSARY.md not updated: no new system or term, only a rule fix inside an existing tool.