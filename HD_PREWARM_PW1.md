# PW1 — Pre-warmed and time-sliced HD map uploads

HD maps no longer upload in one go on first sight. At match start the client uploads the maps of every hull and
station type the sides can own. Anything else arrives in small slices under a per-frame time budget, and
objects draw with their low mips until the rest is there.

**Still open: the acceptance measurement on the owner's workstation** (200v200, first 5 minutes). This lane has
no GPU and no HD pack. All numbers below are from software GL with a synthetic pack.

## What changed

**Pre-warm**

- Starts once the match's civilizations are known, on the ready screen or in flight. It plans again if a team
  changes civilization or the player switches HD mode.
- Hull records carry no civilization, so the list comes from each side's reachable tech tree: hulls, stations,
  drone hulls and the escape pod.
- The plan may use 384 of the 512 MiB. Every material first gets the sector warm-up's 512-texel detail; then, largest
  first, each takes the finest detail that still fits. Uploads also run largest first.
- File checks and planning run off the drawing thread.

**Time slicing**

- One slice is at most 256 KiB of block rows, smallest mips first. The object is drawable once its maps are up to
  256 texels.
- Budget: 2 ms per frame flying, 12 ms docked or on the ready screen, shared with the sector warm-up. At least one
  slice always runs, so uploads cannot stall.
- Visible objects go first, then the sector warm-up, then the pre-warm.
- For the first few frames, an object that was never warmed draws its native material.
- When an object needs more detail, the old maps stay on screen until the new ones are complete.
- The SHA-256 check of the native texture (up to 8 MB) also moved off the drawing thread. The old
  `first upload N ms` figure never included it.

**Residency**

- The 512 MiB budget and the eviction rules are unchanged: least recently used first, never a set drawn in the
  last 2 s. Space is reserved before an upload starts.
- **One rule differs for pre-warmed sets:** they keep their detail when drawn small, until something else needs
  the room. Otherwise the first distant view would throw the pre-warm away.

## Results on this machine

Real client and server, 2 teams (civilizations 1 and 3), 640×360, about 32 s each, three clients running at once.
The synthetic pack has 2802 materials, with 4096-texel base maps for stations and large textures.

| Run | Pre-warm | Worst upload frame | Worst while flying | Frames over 20 ms | Peak residency |
| --- | --- | --- | --- | --- | --- |
| Classic HD | 82 of 82 materials, 383 MiB in 0.6 s | 12.0 ms | 6.9 ms | 0 | 506.7 MiB |
| HD lighting (PBR) | 82 of 82 materials, 381 MiB in 0.6 s | 12.0 ms | 6.6 ms | 0 | 511.1 MiB |
| PBR, pre-warm off | – | 8.5 ms | 8.5 ms | 0 | 259.0 MiB |

- **In flight, single slices went over the 2 ms budget**, by up to 6.5 ms. The first write to a 4096-texel map makes
  software GL allocate the whole texture, and that step cannot be split. Check this on the real GPU.
- Earlier runs of the same scenario, before the last small edits, had upload frames of up to 14.0 ms and none over 20 ms.

One 4096-texel PBR set (37 MiB), software GL, from `tools/hd2-proof`:

| | Worst frame |
| --- | --- |
| Whole upload in one draw, as before (includes drawing the object) | 48.4 ms |
| Sliced, 2 ms budget | 4.4 ms, spread over 24 frames |
| Sliced, 12 ms budget | 7.9 ms, spread over 18 frames |

## Checks

| Check | Result |
| --- | --- |
| Solution build (final source) | 0 warnings |
| All 223 tool projects | Build. Done before the last small client edits; `hd2-proof` was rebuilt after them |
| New tests with the existing HD and sector warm-up tests, 87 in total | 3 of 3 runs pass |
| Streamed picture against whole upload, on real GL calls (`tools/hd2-proof`, run by `HdAtlasRendererTests`) | Pixel-identical, also after giving detail back, sharpening again, pre-warm and cancel |
| Fast tier, 18,158 tests | **Red**: 4 failures and 11 tests over the time limit, below |
| Glossary links | Pass |

None of the four failures comes from this change:

- `P1091HudOverlapTests`, 1920 px Classic and Modern: the image hashes differ on software GL. The base commit gives the same
  wrong hashes, and the ledger lists them.
- `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` and
  `SideEliminationLiveTests.Debug_mode_elimination_still_declares_winner_with_zero_players`: both are ledgered flakes in server
  code this change does not touch. Run alternately, 12 times each, this tree had no failures and the base commit had one.
  An earlier block of 10 runs here had six failures against none on base, so both do fail in bursts.
- The 11 slow tests ran while I was building the base commit beside them. Rerun alone they took 1–6 s against a 10 s limit.

`global.json` pins .NET SDK 10.0.405 and this machine only had 10.0.404. I used a temporary copy of 10.0.405 and changed neither
the pin nor the installed SDK.

## To run on the workstation

Play a 200v200 for 5 minutes with the HD pack, then read the last totals line (written every minute and at exit):

```
[hd] uploads: 176 sets, 1259.12 MiB, worst frame 12.0 ms (flying 6.6), 4 over 8 ms, 0 over 20 ms, 3 evictions; total 346.36/512 MiB, peak 511.13
```

It passes with `0 over 20 ms` and a peak of at most 512. `ALLEGIANCE_SECTOR_PREWARM=0` turns off the pre-warm (and the
sector warm-up) but keeps the slicing, for comparison. Per-set lines now end in `streamed` or `prewarm` with
total and worst-slice times, instead of `first upload N ms`.

## Limits and one suggestion

- PNG packs (schemas 1 and 2) still upload whole, as do recorded benchmarks, offscreen captures and the proof tools,
  which need the same picture on every run.
- **Most uploads are repeats.** In a 32 s run without pre-warm one rock texture was uploaded 18 times as its distance changed, because
  sets that were not pre-warmed still give detail back after 2 s. This probably explains why b126 logged 1,593 uploads for
  507 materials. The repeats are now sliced, so they cost bandwidth rather than hitches. Keeping detail until memory
  is needed, as pre-warmed sets do, would remove most of them. I left it alone because the brief says to keep the
  existing rules.
