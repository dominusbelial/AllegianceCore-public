# P1110 browser galaxy atlas

**The galaxy loader is below 6 ms, with zero galaxy readbacks and exact pixels.**
Publishing the prebuilt raw atlas replaces 233 galaxy PNG requests with one
verified asset. The remaining combined scene-paintings stall is still
**1.68–2.11 seconds**, dominated by the six unchanged distant-object images.
This task measures that remaining cost and leaves it outside scope.

Base revision `dbd7dbfd5`. Started **2026-11-29 01:44 UTC**; four-hour deadline **05:44 UTC**. Changes remain
in the working tree. No commits, pushes, stash or hosted deployment.

## Brief items

| Item | Status | Evidence | Time |
|---|---|---|---|
| 1. Shared pure atlas builder and legacy parity | done | 19 tests ×3, frozen original algorithm, fallback discs, 233 real-shaped sprites, tall shelves and LRD wrap cases | ~5 min |
| 2. Raw atlas publisher and real-library DesktopGL byte equality | done | [Actual DesktopGL pixels/UVs](BROWSER_GALAXY_ATLAS_P1110_assets/desktop-atlas.json); unchanged renderer, extracted renderer and CPU tool match every byte; three final GL proofs passed | ~3 min |
| 3. Scene pack, provenance and publish integration | done | Scene tests 3/3 ×3, publish tests 4/4 ×3; [real publication contract](BROWSER_GALAXY_ATLAS_P1110_assets/publication.json); full new flight publish passed | ~4 min |
| 4. Validated browser upload and runtime fallback | done | [Actual browser valid/missing/invalid cases](BROWSER_GALAXY_ATLAS_P1110_assets/browser-fallbacks.json), three sector selections per case; one atlas open, zero PNG opens on success; one failure log per fallback renderer | ~2 min |
| 5. Chromium promotion measurements in both styles | done | Four final timed flights, continuous launch/warp/settled recording, request bytes and promotion calls below; residual distant-object cost identified | ~12 min |
| 6. Fixed-sector captures, UVs and low-alpha fingerprint | done | Four independently captured skies; [Classic](BROWSER_GALAXY_ATLAS_P1110_assets/classic-pixels.json) and [Modern](BROWSER_GALAXY_ATLAS_P1110_assets/modern-pixels.json): zero differing pixels/channels; UV/fingerprint tests pass | ~3 min |

Times are approximate working minutes per item; publication, flights and tests
overlapped. All six brief items and all required isolated qualifications are complete.
The final Fast sweep remains red for the unrelated observations below.

## Implementation and pixel contract

`src/Allegiance.Core/Rendering/GalaxyAtlas.cs` owns the pure shelf packing,
premultiplication, fallback sprites, procedural 24×24 Little Red Dot and UVs.
The renderer and `tools/galaxy-atlas` use this same implementation. The original
single-precision multiply and byte truncation are retained, including low alpha;
tests cover all 65,536 channel/alpha pairs. A frozen copy of the previous packing
algorithm is an independent test oracle.

The publisher uses the existing `RgbPng.Decode(texture: true)` CPU decoder.
The actual **unchanged** DesktopGL renderer first established the reference:
233 sprites, 1024×1820 atlas, LRD index 233, identical UVs, **zero differing
channels**. The extracted desktop renderer and CPU publisher reproduce it.
Pixel SHA256:
`41fdc63fa9c42262904b005fe839a3e602a2ecd99a4cad6117e50c1da286fb4a`.
Source-record SHA256:
`92680148f1400ca6614c49ef4cfdae504579f99883fd8a651cd5212698e3e27f`.
Low-alpha samples (linear pixel → RGBA): 21943 → (1,0,0,4),
22964 → (1,1,0,6), 22965 → (2,2,1,7). These and the full-library fingerprint are
tested. No generated atlas or source artwork is added to the repository.

The little-endian format is `GALATLAS`, version, width, height, galaxy count,
LRD index and 32 source-hash bytes (60-byte header), followed by count+1 float32
UV rectangles and raw premultiplied RGBA. Source hashing covers ordinal relative
UTF-8 names and original PNG bytes with explicit length framing. The logical
asset name carries that source commitment; the existing content-addressed pack
SHA256 verifies the entire derived file before rendering. The loader checks the
header's hash against the verified logical name, magic/version, bounded sizes,
count/LRD, exact length and finite UVs. No image decoder touches the final atlas.

The browser uploads it with one `SetData`. Texture allocation and that upload
produce two `texImage2D` calls, with no per-sprite `FromStream` or `GetData`.
Only the GPU texture, sprite count and UVs remain in the renderer. Desktop never
probes the published asset and retains its PNG load path, draw geometry/order,
filtering and bytes. Missing/invalid browser atlases log once and use the same
runtime path. Legacy PNG packs can still supply their original sprites; when
neither atlas nor originals are available, the original four fallback discs are
generated. Actual browser case checks verified this latter fallback and that
three subsequent sector selections do not reopen or relog the invalid asset.

## Publication

The six `p589obj/` originals are unchanged. The before/after real generations
have byte-identical join and sector manifests and 756 unchanged other battle
assets. Scene-builder receipts distinguish originals from derived files and
record the atlas source identity. Rebuilding replaces stale galaxy members and
pack keys. Full-file hashing and gzip sidecars verify the derived member just
like an original. Existing Brotli-sidecar handling is unchanged; this task does
not add Brotli pack generation.

| scene-paintings | Before | After |
|---|---:|---:|
| Requested members | 239 | 7 |
| Encoded gzip bytes | 9,958,228 | 10,117,399 |
| Decoded/raw bytes | 9,952,488 | 16,362,512 |
| Galaxy members | 233 PNGs | 1 raw atlas |

This saves 232 requests and adds **159,171 encoded bytes (1.60%)**. The derived
atlas is 7,458,524 raw / 1,210,674 gzip bytes. Its provenance explicitly names
NASA/ESA Hubble Ultra Deep Field sprites, **CC BY 4.0**, shelf packing and the
procedural LRD, with full credits in `scene-NOTICE.txt`. The flight publish
script builds it under its temporary stage. The preview script does not build
scene packs and requires no change.

## Chromium results

Same P1109 real loopback host and route: authenticated join, launch, warp into
battle, settle; PCore001, XXV_simple and simulation seed 1051, five ordinary MCP
pilots. Fresh browser contexts, 1280×800 / DPR 1, Linux Ryzen 9 9955HX,
.NET SDK 10.0.404, KNI 4.3.9001, Playwright 1.65.1, Chromium 153.0.8010.0,
headless SwiftShader. Web security stays enabled and page requests are restricted
to the owned origin. No synthetic flight load. The Debug proof host owns its
server, proxy and bot children and shuts them down through its stop file.

Fresh before/after flight generations were published locally. Scratch-only
source copies add a stopwatch around the real first galaxy and distant-object
loads; the original renderer is used in the before generation. The same
`REVIEW_ART_TRACE=1` P1109 frame probe counts actual GL calls and captures managed
stacks. Recording is continuous from before join until after settled flight,
including gaps between the original P1109 sample windows. The Classic promotion
was located through its distant-object promotion stack; the other final samples
also carry their loader timing marks in the actual frame. All four runs have
zero JavaScript page errors. All owned proof hosts have ended cleanly.

| Promotion metric | Classic before | Classic after | Modern before | Modern after |
|---|---:|---:|---:|---:|
| Galaxy loader ms | 354.4 | **3.6** | 287.5 | **5.3** |
| Distant-object loader ms | 1,774.1 | 1,638.3 | 1,505.9 | 2,069.2 |
| Whole tick ms | 2,168.0 | 1,675.1 | 1,828.3 | 2,113.2 |
| Following frame interval ms | 2,169.7 | 1,775.6 | 1,829.7 | 2,115.1 |
| `texImage2D` | 489 | **23** | 489 | **23** |
| `texSubImage2D` | 1 | 0 | 1 | 1 |
| `bindFramebuffer` | 242 | **9** | 242 | **9** |
| `readPixels` | 240 | **7** | 240 | **7** |
| Window ticks >50 ms | 1 | 3 | 1 | 2 |
| Window intervals >50 ms | 1 | 11 | 1 | 9 |

Each window includes two seconds before promotion, the full promotion tick and
two seconds after it. Its worst tick and interval equal the values above.
Whole-route maxima and >50 ms counts are also retained in each receipt:
[Classic before](BROWSER_GALAXY_ATLAS_P1110_assets/before-classic.json),
[Classic after](BROWSER_GALAXY_ATLAS_P1110_assets/after-classic.json),
[Modern before](BROWSER_GALAXY_ATLAS_P1110_assets/before-modern.json),
[Modern after](BROWSER_GALAXY_ATLAS_P1110_assets/after-modern.json).

Exactly **233 framebuffer binds and readbacks disappear**, along with 466
texture-storage calls. The successful galaxy path has zero readbacks; the seven
remaining frame readbacks are the six `p589obj` textures and one moon preparation.
The measured galaxy operation is below 50 ms in both styles. The whole frame
still exceeds 50 ms: `DistantObjectRenderer.EnsureListed` / `LoadPremultipliedPng`
accounts for **1.64–2.07 s** after the change. That renderer is unchanged.
P1109's texture-ordinal stacks identified galaxy work but did not time the
large distant-object decodes before it. The new per-loader timers show why
removing the galaxy work cannot remove the entire two-second frame. These
measurements establish the galaxy fix; combined paintings promotion still
stalls. Modern's combined maximum increased because the unchanged
distant-object load took longer. The machine was shared and some proof hosts
and build preparation overlapped; small timing differences and between-run
live-battle changes are not a hardware speed ranking. The maxima include
instrumentation/managed CPU/driver submission, without a GPU completion fence.

## Visual parity

The real resident `BlackSkyRenderer`, galaxies on, renders sector **1058** with
a fixed camera (origin, forward -Z, up +Y, 65-degree vertical FOV), fixed default
visual frame and a 1280×670 target. Both selected HUD styles are recorded; this
is a sky-only capture, so HUD text and live ships cannot obscure the comparison.
Capture readback happens after the timing window closes.

| Style | Before | After | Pixel comparison |
|---|---|---|---|
| Classic | [Sky](BROWSER_GALAXY_ATLAS_P1110_assets/sky-before-classic.png) | [Sky](BROWSER_GALAXY_ATLAS_P1110_assets/sky-after-classic.png) | 0 differing pixels, max channel difference 0 |
| Modern | [Sky](BROWSER_GALAXY_ATLAS_P1110_assets/sky-before-modern.png) | [Sky](BROWSER_GALAXY_ATLAS_P1110_assets/sky-after-modern.png) | 0 differing pixels, max channel difference 0 |

All four independently captured PNGs are byte-identical (26,373 bytes each),
SHA256 `70aedbfeb39a77c69932c203090b0154c3837f891ef5d57d29975cdff0306003`.
Decoded RGBA SHA256:
`440c71c7ff5eafc876ae3fb4e344d01d5f64c16d4f05525a69bd68719537e902`.
All four images were individually opened and reviewed. They show the existing
starfield and dim galaxy paintings; no image was edited or resized. Astronomical
image credits are retained in the scene notice and the
[existing HUDF source record](P589_assets/galaxy-library.json) and
[CC BY 4.0 notice](P589_assets/licenses/esa_hubble_CC_BY_4.0.txt).

## Validation

| Check | Result |
|---|---|
| Debug solution build | passed, 0 warnings / 0 errors, 20.68 s |
| Release solution build | passed, 0 warnings / 0 errors, 36.10 s |
| All tools | passed, 161 projects, up from 160; full rerun exit 0 |
| New atlas tests | 19 passed ×3 |
| Browser atlas allowlist + affected P1066 tests | 20 passed ×3 |
| Existing SpaceObjectMath tests | passed ×3 |
| Desktop copy of affected P1066 scene tests | 11 passed ×3 |
| Real DesktopGL equality | passed ×3 after extraction, plus unchanged-renderer reference |
| Without artwork | passed; only `Real_library_matches_legacy_layout_and_the_verified_DesktopGL_fingerprint` skips |
| Scene pack / publish Python tests | 3/3 and 4/4, each ×3 |
| P1073 pack coverage | passed |
| Glossary links | passed, 1,229 distinct paths |
| Fast tier | red: 16,371 passed / 12 failed / 7 skipped, 668.3 s; all failed/timing methods isolated ×3 |
| Whitespace / JS syntax | passed |

The [validation receipt](BROWSER_GALAXY_ATLAS_P1110_assets/validation.json)
records the repeated checks and log hashes. [Fast totals](BROWSER_GALAXY_ATLAS_P1110_assets/fast.json)
and [all new/failed Fast cases](BROWSER_GALAXY_ATLAS_P1110_assets/fast-cases.json)
are retained. Nine infrastructure checks passed. The calibrated case limit was
12.632 s; no tier or limit changed.

Every failing or timing method was rerun in three fresh hosts: **36 hosts,
183 test executions, 162 passed / 21 failed / 0 skipped**. The 21 repeated
failures are exactly the five path-fixture cases and two HUD golden cases in
three hosts each. All other selected cases passed. Theory selections retained
their companion cases. [Detailed isolations/TRX hashes](BROWSER_GALAXY_ATLAS_P1110_assets/isolations.json),
[per-selection counts and durations](BROWSER_GALAXY_ATLAS_P1110_assets/isolation-summary.json).

| Fast failure family | Sweep | Isolated outcome / disposition |
|---|---|---|
| `PlayerBundlePathsTests` | Five failed cases | Five failures repeat ×3, four companion cases pass each time. The mandated checkout-local temporary directory exposes ancestor `local.env` to a simulated outside-repository install; existing ledgered fixture obstruction. |
| P1091 HUD goldens | Classic/Modern 1920/default fail | Both failures repeat ×3; 19 other theory cases pass in each host. Existing digest prefixes `C100F69A43C7A4E8` / `1093B39B5B9BA161`. |
| Jet target-lock allocation | 7,328 B against zero over 128 draws | Passes ×3; existing P1108 family. |
| Warp destination-status receipt | Only initial miner statuses collected | Passes ×3; existing receipt family. |
| Miner-capacity ore receipt | One extra `AsteroidMined` after capacity | Passes ×3; existing receipt family. |
| P817 native miner | Ore remained zero; 31.145 s, also over time limit | Passes ×3 in 1.154–1.174 s; existing family. |
| NPC autopilot settling | Distance 206.1 failed the arrival assertion | Passes ×3 in 5.246–5.303 s. New exact observation recorded in the flake ledger; root cause remains unestablished. |

The other five timing offenders passed their assertions in the sweep: P796
varied purchases (civ 35, 13.743 s), SC2 Nanite support (civ 25, 20.180 s),
P814 turret-carrier preference (20.559 s), P1000 profiles (civ 3, 15.343 s),
and P999 buy gates (civ 5, 23.561 s). Each method and its theory companions
passed ×3 alone. The slowest isolated case across all six timing selections was
6.102 s. Their signatures match the existing ledger. The new NPC arrival
observation and this qualification are recorded in
[TEST_FLAKES](../TEST_FLAKES.md#p1110--fast-qualification-and-npc-arrival-observation-2026-11-29).
No affected assertion was weakened and no unrelated simulation/HUD/path fix was
made. **Fast is red, not a passing-gate claim.**

The first tool sweep lacked three pre-existing KNI shader-pipeline packages.
They were restored from a local cache; the shader project and then the full
161-project tool sweep passed without source or dependency-version changes.

No training behavior, service, persistent store, port, application environment
setting, native game rule or wire rule changes. Compose and new native-parity
rows are not applicable. All generated atlases, publication outputs, full
samples and proof credentials stay in ignored scratch. The supplied brief is
left untouched and untracked.

Setup deviation: dependency setup initially retained default registry
configuration, including an npm registry attempt that failed on a read-only
cache. Existing archived packages were then reused and dependency resolution
switched to local caches and offline sources. All
game/proof traffic stayed on owned loopback; no rig, VPS or deployment host was
contacted.

## Reproduction

[The proof recipe](../../tools/p1110-browser-atlas/README.md) extends
[the P1109 setup](../../tools/p1109-browser-review/README.md) with the atlas tool,
scratch-only loader timers, continuous frame collection, both-style captures
and pixel comparison. `compare.py` checks the decoded capture bytes;
`summarize.py` selects the traced promotion and sums requests for exactly the
manifest's painting members. Public receipts retain hashes of the full private
samples for audit without publishing credentials or full request logs.

## Disposition

All six brief items are implemented and proved. Debug, Release, all 161 tools,
the repeated new/affected tests, Python publication checks, real-library GPU
comparison, both-style Chromium measurements and exact sky comparisons passed.
The single broad Fast sweep remains red as documented; all required isolated
repetitions and ledger work are complete. No within-brief implementation remains
unfinished. The measured six-image distant-object stall remains outside scope.

No commits or pushes. All owned proof hosts ended cleanly. The four reviewed sky
captures total 105,492 bytes; generated atlases and original artwork remain in
scratch/external storage. [Final hygiene and link checks](BROWSER_GALAXY_ATLAS_P1110_assets/hygiene.json)
passed; `git diff --check` is clean. Completed **2026-11-29 02:35 UTC**,
within the four-hour limit.

## P1110b distant objects

Started 2026-11-29 04:39 UTC; deadline 08:39 UTC. Completed within the four-hour limit; no commits or pushes.

### Brief items

| Item | Status | Evidence | Time |
|---|---|---|---|
| 1. Shared premultiplied texture format | done | 12 new format/pixel cases pass ×3 within 51 directly affected Core cases; all existing P1110 tests unchanged | ~3 min |
| 2. Publisher and DesktopGL equality | done | [Six actual DesktopGL textures](BROWSER_GALAXY_ATLAS_P1110b_assets/desktop-distant.json): zero differing channels in every painting; original galaxy fingerprint unchanged | ~3 min |
| 3. Pack/provenance integration | done | Python scene 3/3 and publish 4/4; [real pack contract](BROWSER_GALAXY_ATLAS_P1110b_assets/publication.json): seven members before/after, 10,117,399 → 8,904,277 gzip bytes, unchanged join/sector manifests | ~4 min |
| 4. Browser loader and fallback | done | [Actual browser cases](BROWSER_GALAXY_ATLAS_P1110b_assets/browser-fallbacks.json): valid/missing/invalid/PNG-only, fixed GPU pixel, three sector selections; six-step atomic batch proof | ~4 min |
| 5. Both-style promotion measurements | done | Fresh Classic/Modern before+after flights; worst promotion tick 1,524.5/1,435.2 → 39.3/37.2 ms, no promotion ticks >50 ms; remaining glimpse tick and intervals identified below | ~12 min |
| 6. Visual and low-alpha parity | done | Four reviewed fixed-sector captures; [Classic](BROWSER_GALAXY_ATLAS_P1110b_assets/classic-pixels.json) and [Modern](BROWSER_GALAXY_ATLAS_P1110b_assets/modern-pixels.json) both zero differing pixels/channels; fixed low-alpha tests pass | ~3 min |

The first all-six upload trial reduced the distant loader from 1,511.3 ms to
15.1 ms but left a 51.8 ms whole promotion tick (52.5 ms following interval).
As required, the final browser branch uploads at most one painting per promotion
frame and reveals the layer only after all six finish. Final measurements pass
in both styles; the broad gate continues below. The PNG path and desktop-active renderer source remain
unchanged. Times in the table are approximate working minutes; publications,
flights, visual comparisons and tests overlap.

### P1110b implementation and publication

`PremultipliedTexture` uses a 52-byte little-endian header: `PMULRGBA`, version
1, width, height and 32 source-hash bytes, followed by exact raw RGBA. Each
dimension is bounded at 1024. Readers reject wrong magic/version, dimensions,
source commitments, truncation and trailing data, including non-seekable streams.
Logical names are `p589obj/<original-slug>-<source-hash>.rgba`; source records and
premultiplication reuse the unchanged `GalaxyAtlas` helpers. The galaxy format,
logical name and pixel SHA256 remain unchanged.

`tools/galaxy-atlas` now produces both types of derived asset through
`RgbPng.Decode(texture: true)`, with a 1024 limit only for these paintings (the
galaxy decode limit stays 1020). Its optional DesktopGL proof reads every pixel
from the actual unchanged desktop `DistantObjectRenderer`. All six match exactly.
The helix fingerprint is
`6ab7687323ebbb155c476de82a5d88827b6aad77dab819683b6aee8a0c9b4f51`;
fixed low-alpha pixels 1830 → (2,1,1,3), 4730 → (1,0,0,9), and
4971 → (1,0,1,10) are tested after format roundtrip.

The normal flight publish invokes this same tool and stage automatically.
The scene builder validates each derived header against its original source,
removes stale/original members from rebuilt indexes, and preserves each painting's
credit/licence from `P589_assets/sky-objects.json`, explicitly marking derived
premultiplied pixels. Full pack hashing, deterministic gzip sidecars and the
existing verified staging contract remain in use.

| scene-paintings | Before | After |
|---|---:|---:|
| Requested members | 7 | 7 |
| Encoded gzip bytes | 10,117,399 | 8,904,277 |
| Decoded/raw bytes | 16,362,512 | 29,052,916 |
| Members | unchanged galaxy atlas + six PNGs | same atlas + six raw textures |

The encoded pack shrinks **1,213,122 bytes (11.99%)**. The six paintings alone
shrink from 8,906,725 to 7,693,603 gzip bytes. The 25% growth condition is not
triggered. Existing Brotli-sidecar handling is unchanged; no new Brotli generation
was added. Join/sector manifests are byte-identical across the two publications.

The browser validates and uploads each painting with one `SetData`, without
`FromStream`, `GetData` or premultiplication on success. Its promoter uploads
one painting per frame in original ordinal PNG order, retaining completed GPU
textures and exposing no partial library. It reveals the layer and initializes
the unchanged galaxy atlas on completion. Missing/invalid files log once per
painting and use the original PNG routine. The desktop-active source, loading
order, pixels and draw path are unchanged; see the
[desktop source check](BROWSER_GALAXY_ATLAS_P1110b_assets/desktop-source.json).
No native game/wire rule, user option, service, port or persistent setting changed.

### P1110b Chromium and visual results

Same P1110/P1109 authenticated loopback route, PCore001 / XXV_simple, seed 1051,
five ordinary MCP pilots, fresh before/after Release flight generations and
fresh contexts. Chromium 153.0.8010.0 / Playwright 1.65.1, SwiftShader, 1280×800,
DPR 1 and SDK 10.0.404. The actual first `EnsureListed` and each subsequent
painting upload are instrumented only in scratch sources. `REVIEW_ART_TRACE=1`
uses the existing P1109 GL/frame probe; the production publish has no timers or
capture hooks. Measurements include driver submission, without a GPU fence.
The broad gate began after these flights ended.

| Metric | Classic before | Classic after | Modern before | Modern after |
|---|---:|---:|---:|---:|
| Distant loader total ms | 1,487.8 | **11.9** | 1,393.9 | **15.7** |
| Slowest individual derived upload ms | — | 2.6 | — | 5.3 |
| Worst promotion tick ms | 1,524.5 | **39.3** | 1,435.2 | **37.2** |
| Following interval for that tick ms | 1,525.8 | **39.9** | 1,534.3 | **37.7** |
| Promotion ticks >50 ms | 1 | **0** | 1 | **0** |
| `texImage2D`, summed promotion | 23 | 19 | 23 | 19 |
| `bindFramebuffer`, summed promotion | 9 | 6 | 9 | 6 |
| `readPixels`, summed promotion | 7 | 2 | 7 | 2 |
| Window worst tick ms | 1,524.5 | 39.3 | 1,435.2 | 72.6 |
| Window worst interval ms | 1,525.8 | 119.8 | 1,534.3 | 123.4 |
| Window ticks >50 ms | 3 | 0 | 1 | 1 |
| Window intervals >50 ms | 11 | 9 | 4 | 15 |

The baseline has one promotion frame; after has six. Each
[Classic receipt](BROWSER_GALAXY_ATLAS_P1110b_assets/after-classic.json) /
[Modern receipt](BROWSER_GALAXY_ATLAS_P1110b_assets/after-modern.json) lists every
frame, its GL calls, upload time and following interval. The first-frame
enumeration timer includes its first upload; the reported total excludes double
counting. The window begins two seconds before the first painting upload and
ends two seconds after the last. Before receipts:
[Classic](BROWSER_GALAXY_ATLAS_P1110b_assets/before-classic.json),
[Modern](BROWSER_GALAXY_ATLAS_P1110b_assets/before-modern.json). All four flights
have zero JavaScript page errors, seven painting-pack requests, and the encoded
bytes listed above.

The six painting readbacks disappear completely. The two remaining readbacks
are other sky preparation across the first and last batch frames, which now
have separate glimpse preparation; middle upload frames have zero framebuffer
binds/readbacks and exactly two `texImage2D` calls (allocation plus `SetData`).
The moon's unchanged `MakeLitDisc` readback remains. No native moon or giant
layer code changed.

One **unrelated 72.6 ms tick** remains 1,420.7 ms after the first upload in
Modern's window: the traced path is `AlephGlimpseRenderer.EnsureTarget` /
`PlanetPoster.PlanetTextureFor` / `NativeStationTexture.Upload` while preparing a
neighboring sky, with five texture-storage calls, three framebuffer binds and
one readback. It has no distant/galaxy loader mark. The receipt names those
methods. Remaining >50 ms intervals largely accompany short ticks with no GL
upload/readback; the probe does not attribute that between-tick scheduling time.
Those intervals, the glimpse work and moon preparation are reported without
changing them. The paintings promotion itself meets the **no tick >50 ms** target
in both styles.

The initial [all-six trial](BROWSER_GALAXY_ATLAS_P1110b_assets/all-six-trial-classic.json)
was 15.1 ms distant loading but 51.8 ms whole tick / 52.5 ms following interval;
that failed the target and triggered the required one-per-frame implementation.

The real resident sky is captured in sector **1058**, facing the first
`SpaceObjectMath.PlaceDistant` object (so the painting is in view), at the same
65-degree vertical FOV, origin/up vector and 1280×670 target. Capture readbacks
and synthetic fallback checks occur after timing stops. Both styles'
before/after PNGs and decoded RGBA are byte-identical: **zero differing pixels,
maximum channel difference 0**. All four captures were opened and reviewed:

| Style | Before | After |
|---|---|---|
| Classic | [Sky](BROWSER_GALAXY_ATLAS_P1110b_assets/sky-before-classic.png) | [Sky](BROWSER_GALAXY_ATLAS_P1110b_assets/sky-after-classic.png) |
| Modern | [Sky](BROWSER_GALAXY_ATLAS_P1110b_assets/sky-before-modern.png) | [Sky](BROWSER_GALAXY_ATLAS_P1110b_assets/sky-after-modern.png) |

Each capture is 28,987 bytes; SHA256
`7c20a8b7120a35cf92cd83f3f3fb68fe67e58b545c43ccb3dd7f5244b88d346d`;
decoded RGBA SHA256
`8642dfafdf8a2fa5f50a3557d2e8b4b594e0ac9696efd0e978b2486b721c2a3e`.
The four new comparison captures are the only new image files. Original painting
credits/licences remain in the existing P589 records and derived scene notice.

Both selected styles also passed the real browser valid/missing/invalid/PNG-only
fixtures, each selecting three sectors and checking the low-alpha GPU pixel
(3,1,0,7). Failure logs occur once per missing/invalid/legacy fixture, with no
PNG open on the valid path. The six-painting fixture verifies one upload per
step, zero objects through step five, atomic visibility at six, and no reload
on a subsequent sector change.

### P1110b gate

Debug (30.3 s) and Release (56.6 s) solution builds passed with **zero warnings
and zero errors**. All **161 tool projects** passed (435.4 s). Final-source
qualification passed three times alone: **51 Core + 2 browser + 9 desktop cases**
per repetition, 186 passing executions. Python scene tests 3/3, publish tests 4/4,
and glossary-link validation (1,231 distinct paths) pass. The one Fast sweep
completed in **596.1 s: 16,388 passed / 8 failed / 7 skipped**, plus nine passing
infrastructure checks. Its calibrated limit was 12.029 s; five assertion-passing
executions exceeded it. **Fast is red.** Every failing/timing method was qualified three times alone,
including its theory companions, against the existing ledger. All P1110/P1110b cases passed in the
broad sweep as well.

The [no-artwork run](BROWSER_GALAXY_ATLAS_P1110b_assets/no-artwork.json) passed
29 tests and cleanly skipped two: the existing P1110 real galaxy fingerprint and
the new P1110b real helix fingerprint. All other new format, low-alpha, corruption,
manifest and publication tests use synthetic data. The [DesktopGL proof](BROWSER_GALAXY_ATLAS_P1110b_assets/desktop-repetitions.json)
passed three times on all six actual paintings and the unchanged galaxy atlas.

The [final validation receipt](BROWSER_GALAXY_ATLAS_P1110b_assets/validation.json)
retains every build/test result and the full Fast project/count/timing summary.
The [isolated qualifications](BROWSER_GALAXY_ATLAS_P1110b_assets/isolation.json)
cover **11 exact methods in 33 fresh hosts**, 138 executions: 117 passed and 21
reproduced the already-known persistent HUD/path failures. No selected method
was omitted; theory companions ran with each method.

| Broad observation | Three isolated runs | Existing ledger match |
|---|---|---|
| P1091 Classic/Modern 1920/default HUD goldens | 19 passed / 2 failed each run | Same `C100F69A43C7A4E8` / `1093B39B5B9BA161` digest prefixes; no overlap/layout error |
| Five PlayerBundlePaths cases across four methods | Same five fail each run; two selected companions pass | Mandated in-worktree temporary directory discovers ancestor `local.env`; resolver/fixtures unchanged |
| BotFlight independent rollout | pass / pass / pass; max case 1.035 s | Existing independent-rollout intermittent; broad drift 9.148235 units at tick 26 |
| P796 varied purchases, civ 35: 15.391 s | 3 cases per run pass; maxima 6.000 / 5.794 / 5.730 s | Existing varied-purchase timing family |
| P814 turret carrier preference: 17.189 s | pass / pass / pass; maxima 3.412 / 3.515 / 3.411 s | Existing gunner timing family |
| SC2 Nanite support, civ 25: 20.133 s | 2 cases per run pass; maxima 4.454 / 4.498 / 4.497 s | Existing support-selection timing family |
| P750 research showcase rocks: 13.000 s | pass / pass / pass; maxima 1.711 / 1.598 / 1.762 s | Existing native-rock showcase timing family |
| P999 civ buy gates, civ 5: 20.972 s | 10 cases per run pass; maxima 4.975 / 4.965 / 5.034 s | Existing portfolio/buy-gate timing family |

All these signatures already occur in [TEST_FLAKES](../TEST_FLAKES.md); no new
failure family was found. No unrelated source, assertion, timeout, tier,
calibration or quarantine changed. The broad Fast gate remains **red**, despite
the passing focused tests and successful isolated timing qualifications.

### P1110b disposition

All six requested items are implemented and proved. Painting promotion meets
the no-tick-over-50-ms target in both styles, with exact desktop/source pixels
and exact browser captures. The remaining 72.6 ms glimpse preparation and long
frame intervals are outside scope and unchanged. No within-brief implementation
or proof remains unfinished. The only non-green required check is the broad
Fast sweep, with every failure/timing offender qualified above.

[All seven owned proof hosts](BROWSER_GALAXY_ATLAS_P1110b_assets/owned-hosts.json)
shut down cleanly. [Hygiene checks](BROWSER_GALAXY_ATLAS_P1110b_assets/hygiene.json)
cover changed source/report files, the four reviewed captures and absence of
derived pixel files. `git diff --check` and glossary links pass. Generated
textures, publication generations, full samples and proof credentials stay
under ignored scratch. The supplied brief remains untouched and untracked.
No commits, pushes, stash or hosted deployment.

Completed **2026-11-29 05:24 UTC**.
