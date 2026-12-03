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

## P1110c glimpse preparation

The browser now prepares resident planet posters through the existing eight-row
pump and reuses bounded moon-disc sets when restoring the shared sky. The final
Classic/Modern P1110b windows have **zero ticks over 50 ms** and **zero restore
readbacks**. All four fixed-camera captures are pixel-identical.

Work began 2026-11-29 and resumed 2026-12-03 UTC after a usage pause. The report
was created before implementation and updated during work. The resumed checkout
already contained a WIP checkpoint; this continuation creates no commits or
pushes and leaves its remaining changes in the working tree. Approximate item
times below are active working minutes and overlap; they exclude the usage pause.

### Brief items

| Item | Status | Evidence | Time |
|---|---|---|---|
| 1. Attribute first, both styles | done | [Initial attribution](BROWSER_GALAXY_ATLAS_P1110c_assets/attribution.json), recorded before renderer edits; 74.6 / 75.8 ms glimpse ticks | ~15 min |
| 2. Incremental browser planets and bounded residency | done | 66 focused browser cases ×3; [real neighbour residency](BROWSER_GALAXY_ATLAS_P1110c_assets/moon-and-residency.json): 257 pump frames in each style; eight-poster interest bound | ~12 min |
| 3. Reuse moons on restore | done | [GPU switches](BROWSER_GALAXY_ATLAS_P1110c_assets/moon-and-residency.json): populated Ceto restore has zero readbacks/uploads; changed light builds once; twenty cluster selections retain eight sets | ~4 min |
| 4. Pixel parity and four captures | done | Fixture + all 30 binary native planets pass ×3; [Classic](BROWSER_GALAXY_ATLAS_P1110c_assets/classic-pixels.json) / [Modern](BROWSER_GALAXY_ATLAS_P1110c_assets/modern-pixels.json): zero differing pixels/channels | ~8 min |
| 5. Fresh generations and both-style measurements | done | [Classic](BROWSER_GALAXY_ATLAS_P1110c_assets/after-classic.json) / [Modern](BROWSER_GALAXY_ATLAS_P1110c_assets/after-modern.json): no window ticks >50 ms; every glimpse frame and GL count retained | ~20 min |
| Light gate | not done | All required checks executed; Debug/Release/tools/focused/Python checks pass. Fast remains red: seven ledgered failures and five timing offenders, all qualified ×3 | ~23 min |

### Attribution and corrections to the premise

The shared-sky switches described in the brief are real. An actual target
preparation selects its destination, renders the postcard, then restores the
current cluster. Cached targets skip preparation until invalidation or a newly
eligible approach. The browser resident lookup could fall through to a full
native decode; each moon selection rebuilt its discs.

The reproduced long tick, however, decodes the **restored current planet**:
current **Ixion (1058), `nebplnt19bmp`, zero moons**; destination **Ceto (1053),
`nebplnt45bmp`, one moon**. The destination poster was already cached. Thus this
particular restore does no moon work; Ceto's populated restore is separately
proved below. Both initial ticks have five `texImage2D`, three
`bindFramebuffer`, and one `readPixels`.

| Initial split, ms | Modern | Classic |
|---|---:|---:|
| Planet decode, on restore | 17.0 | 11.6 |
| Planet colour-key/premultiply, on restore | 26.2 | 24.0 |
| Planet upload, on restore | 5.4 | 2.5 |
| Complete restore switch | 49.6 | 39.8 |
| Destination moon readback | 3.3 | 3.7 |
| Destination moon disc generation | 14.1 | 14.8 |
| Destination moon upload | 0.4 | 0.6 |
| Complete destination switch | 18.5 | 20.5 |
| Glimpse sky draw | 0.2 | 0.3 |
| Destination preparation, including target work | 19.0 | 21.3 |
| Other tick work, outside destination + restore | 6.0 | 14.7 |
| Whole tick | 74.6 | 75.8 |

Nested totals are not additive. The first initial Modern long tick falls 3.5 s
before painting promotion, outside its narrow window. The fresh comparison
baseline also retains the cold tick across the complete route, so the window
boundary cannot hide it. Planet and moon work dominate; implementation proceeded
only after both-style attribution established that.

A destination's first moon build alone exceeds **10 ms**. The proposed next
step is cooperative CPU generation of lit-disc rows followed by upload; it is
**not implemented** here. Publishing native planets pre-premultiplied is another
future option if their remaining decode/latency cost matters; planet publication
and formats remain unchanged.

### Implementation, ownership and desktop parity

Browser `PlanetPoster.PlanetTextureFor` always uses the resident-texture seam;
it cannot enter the desktop decoder. `SectorTexturePool` handles base/mapgen
bytes and streamed sector bytes with the same `IncrementalSurface` RGB565
implementation. Its two queues share **one eight-row budget per RAF**. For RGB565, texture
allocation occupies a separate pump frame. RGB565 decode and colour-key 10 are
fused into the row buffer, without a full managed RGBA allocation. Pending
posters render empty; successful completion advances the existing texture
revision and re-prepares the main sky and eligible glimpse targets.

Resident bytes are queued when current/prefetch/glimpse interest changes or a
verified byte promotion supplies them, and on a lookup that finds them still
unprepared. Names are deduplicated. Dropped ready textures are disposed and
unfinished poster jobs are cancelled/disposed. Interest contains at most **eight
posters**: current, prefetch, and six nearest eligible glimpse destinations.
Eligibility uses the existing size/fade/inside-disc gates. Eight 2048² GPU
posters occupy 128 MiB; an active upload uses a 64 KiB eight-row staging buffer.
The existing byte-store lifetime is unchanged. ASCII image namespaces and sibling
PNG fallbacks preserve their previous decode/pixels, executed from the pump;
those legacy fallbacks do not use the RGB565 row decoder. A disposed borrowed
poster is skipped while replacement sky bytes arrive.

Browser moons cache **eight LRU sets**, keyed by cluster, planet placement and
normalized light direction: at most sixteen cached discs, alongside the original
three source textures. A hit returns before readback, generation or upload.
Changing light creates another set; partial source-library promotion invalidates
the sets. The post-flight proof selects populated Ceto → empty Ixion → Ceto,
changes/restores light, and cycles twenty cluster IDs. Both populated restores
have **0 `texImage2D`, 0 `bindFramebuffer`, 0 `readPixels`**; a changed light has
one readback and two texture-storage calls. The twenty-cluster cycle leaves
eight sets. A revisit after eviction legitimately rebuilds once.

[Desktop preprocessing](BROWSER_GALAXY_ATLAS_P1110c_assets/desktop-source.json)
matches all four original renderer fingerprints byte-for-byte after excluding
browser branches. `tools/p1110c-desktop-source-tests.py` freezes those hashes;
draws, decode/premultiply, loading order and fallback pixels remain unchanged
on desktop. Existing placement and UV rules remain native
`Igc/clusterIGC.cpp:44-57`, `WinTrek/trekigc.cpp:243-248`,
`effect/efimage.cpp:515-563`, `engine/modeler.cpp:723-733`, and
`engine/device3d.cpp:2245-2246`. No new native game/wire rule, user option,
service, port, deployment, atlas/distant format or giants-layer change is introduced.

### Browser measurements

Fresh Release generations use the same authenticated P1110b/P1109 loopback route:
PCore001 / XXV_simple, seed 1051, five ordinary MCP pilots, Chromium
153.0.8010.0 / Playwright 1.65.1, SwiftShader, 1280×800, DPR 1. Final after
flights resumed from the saved publication after restoring cached browser shared
libraries locally. [Starter/join/sector/battle manifests](BROWSER_GALAXY_ATLAS_P1110c_assets/publication.json)
are byte-identical. Split timers are scratch-source hooks; production builds
contain no timers or capture callbacks. Counts include submission without a GPU
fence. The broad gate starts after flight measurements finish.

Before receipts: [Classic](BROWSER_GALAXY_ATLAS_P1110c_assets/before-classic.json),
[Modern](BROWSER_GALAXY_ATLAS_P1110c_assets/before-modern.json).
After receipts: [Classic](BROWSER_GALAXY_ATLAS_P1110c_assets/after-classic.json),
[Modern](BROWSER_GALAXY_ATLAS_P1110c_assets/after-modern.json).
The unchanged window starts two seconds before first painting upload and ends
two seconds after the final promotion tick. Preparation includes destination
selection/target/draw and restoration.

| Metric | Classic before | Classic after | Modern before | Modern after |
|---|---:|---:|---:|---:|
| Window maximum glimpse preparation, ms | 66.1 | 5.2 | 24.5 | 4.1 |
| Window worst tick, ms | 74.4 | **31.5** | 46.3 | **23.9** |
| Window worst interval, ms | 126.5 | 129.8 | 112.4 | 111.2 |
| Window ticks >50 ms | 1 | **0** | 0 | **0** |
| Window intervals >50 ms | 16 | 7 | 6 | 8 |
| Window glimpse frames | 6 | 4 | 8 | 7 |
| `texImage2D`, summed window glimpse frames | 27 | 9 | 39 | 18 |
| `bindFramebuffer`, summed window glimpse frames | 18 | 8 | 24 | 14 |
| `readPixels`, summed window glimpse frames | 6 | **0** | 8 | **0** |
| Whole-route maximum glimpse preparation, ms | 66.1 | 10.7 | 71.0 | 6.5 |
| Whole-route worst glimpse tick, ms | 74.4 | 41.6 | 76.6 | 28.2 |
| Whole-route glimpse restore readbacks | 5 | **0** | 5 | **0** |

These are whole-frame GL counts, including unrelated row uploads/layer work.
Different promotion timing and texture completion change the number of glimpse
frames; every frame is listed in the receipts. Across the complete route,
glimpse-frame `texImage2D` / `bindFramebuffer` / `readPixels` totals are
78/60/22 → 35/40/0 in Classic and 90/66/24 → 32/38/0 in Modern. Neither final
after route has a glimpse tick over 50 ms. The Modern baseline's 76.6 ms cold
tick sits outside this narrow promotion window; its complete-route comparison
is included above explicitly.

After timing stops, ordinary starmap prefetch selects neighbouring **Ceto**.
Its already-resident `nebplnt45bmp` bytes become GPU-ready in **257 pump frames**
in both styles: one allocation plus 256 eight-row frames. The UI polling
observes the remaining 247 / 249 flight frames over 4,488.9 / 4,548.1 ms;
queueing begins during the selection interaction. Pump-owned queue-to-ready
counters record the full 257 frames. No manual pumping enters this measurement.
The current Ixion poster also needs 257 actual preparation steps; its complete
queue latency is 483 / 509 frames while earlier poster work runs. Maximum pump
submission is 16.1 / 5.8 ms. Both final flights have zero page errors.

### Pixel comparison

All 30 binary native planet surfaces, including route planets 19/45, match
`MdlTextureDecoder.Decode(flipVertical: false)` plus
`ToPremultipliedRgba(..., 10)` byte-for-byte. The synthetic pitched fixture
includes RGB565 values around the colour-key threshold and partial final rows.
The thirteen small ASCII planet namespaces use the preserved PNG fallback.

Each fixed 1280×670 browser capture uses real Ixion/Ceto cluster and warp data,
looks at Ixion's resident planet, and places the real funnel/glimpse 15 degrees
away at 1,200 units. The funnel clock and sky time are fixed. Both posters are
resident before capture. Capture-only warm-up and all readbacks happen after
timing stops. All four PNGs were opened and reviewed:

| Style | Before | After | Pixel comparison |
|---|---|---|---|
| Classic | [Capture](BROWSER_GALAXY_ATLAS_P1110c_assets/sky-before-classic.png) | [Capture](BROWSER_GALAXY_ATLAS_P1110c_assets/sky-after-classic.png) | 0 differing pixels/channels |
| Modern | [Capture](BROWSER_GALAXY_ATLAS_P1110c_assets/sky-before-modern.png) | [Capture](BROWSER_GALAXY_ATLAS_P1110c_assets/sky-after-modern.png) | 0 differing pixels/channels |

All four PNGs are byte-identical, 62,600 bytes, SHA256
`37250fb9d31acff820e3b5fa3fbd984b7bb7eaef2894cb369eea95077222bf24`;
RGBA SHA256 `db9c82a5b0da3b9b49e483b447ff986ef4fb1a75beba310ce641db9f97b5796c`.
These four captures are the only new image files. Raw samples, decoded pixels,
publication generations and credentials remain under ignored scratch.

### Remaining slow work outside scope

The long between-tick intervals remain unattributed and unchanged in scope.
These additional whole-route ticks exceed 50 ms before the painting window;
listed methods are work present in the sampled call stacks, not separate CPU
attribution for every component:

| Traced work in the tick | Classic, ms | Modern, ms |
|---|---:|---:|
| Initial flight renderers/gauges/effects | 369.0 | 328.3 |
| Hangar launch/background art | — | 113.9 |
| Station textures / first scene setup | 110.3 | 144.0 |
| HUD glyph/text work | — | 73.0 |
| Funnel texture upload | — | 54.8 |
| Combat explosion-strip loading | 793.1 | 505.4 |
| First native moon library / scene promotion | 105.0 | 58.5 |
| Unattributed, no texture-storage calls/readbacks | 58.1 | — |

Complete-route totals are five / seven ticks >50 ms and 42 / 37 intervals >50
ms; worst intervals are 804.1 / 509.6 ms. The receipts retain every slow tick
and available stack. No changes were made to those loaders, Brotli packs, menu
work, culling, AOT, other cache scans, offline skirmish or hosting.

### Gate and failure qualification

[Validation receipt](BROWSER_GALAXY_ATLAS_P1110c_assets/validation.json) records
commands, timings, outcomes, case names and log/TRX hashes. Debug **58.8 s** and
Release **57.5 s** solution builds pass with **zero warnings and zero errors**.
All **161 tool projects** pass in **448.5 s**. Production assemblies contain no
proof/capture hooks. The NuGet HTTP/package caches and XDG configuration remain
under scratch.

Final-source focused qualification passes **three times alone**: 43 Core +
68 desktop + 66 browser cases per repetition, **531 passing executions**.
These include all P1110 cases, planet, moon, glimpse, native station texture,
P1054 sector pool and P1075 presentation coverage. Python scene tests **3/3 ×3**,
publish tests **4/4 ×3**, and desktop source checks **×3** pass. Glossary links
pass, **1,234 distinct paths**.

The no-artwork selections pass **37 cases and cleanly skip 32**: the existing
Core real-galaxy fingerprint and real-helix fingerprint, plus the 30 rows of
`P1110cGlimpsePreparationTests.Real_planets_match_native_premultiplied_pixels`.
Every synthetic fixture, queue, cancellation, interest-bound, late-byte and
manifest case still runs. Real artwork is optional for Fast.

The one [Fast sweep](BROWSER_GALAXY_ATLAS_P1110c_assets/fast.json) finishes in
**624.5 s**, **16,425 passed / 7 failed / 7 skipped**, with nine passing
infrastructure checks. All **69 P1110/P1110c cases**, including all 36 new cases,
pass in that sweep. The calibrated limit is **11.568 s**; five assertion-passing
executions exceed it. **Fast remains red.**

Every failing/timing method was rerun three times in fresh isolated hosts,
including all its theory companions: **10 exact methods, 30 hosts, 162
executions**, **141 passed / 21 failed**. The 21 failures repeat the same seven
known assertions; every timing case passes below the calibrated limit.
[Full isolated qualification](BROWSER_GALAXY_ATLAS_P1110c_assets/isolations.json).

| Broad observation | Three isolated runs | Existing ledger match |
|---|---|---|
| P1091 Classic/Modern 1920/default HUD goldens | 19 pass / 2 fail each run | Same `C100F69A43C7A4E8` / `1093B39B5B9BA161` prefixes already recorded in [TEST_FLAKES](../TEST_FLAKES.md) |
| Five bundle-path failures across four methods | Same five fail ×3; two selected theory companions pass each repetition | Scratch-local temporary directories discover ancestor `local.env`; existing `PlayerBundlePathsTests` signature |
| P796 varied purchases, civ 35: 13.146 s | 3 cases pass each run; maxima 6.249 / 6.311 / 6.172 s | Existing varied-purchase timing family |
| P814 turret carrier preference: 16.423 s | pass / pass / pass; 3.506 / 3.573 / 3.545 s | Existing gunner timing family |
| SC2 Nanite support, civ 25: 17.925 s | 2 cases pass each run; maxima 4.450 / 4.471 / 4.395 s | Existing support-selection timing family |
| P1000 immutable profiles, civ 3: 14.062 s | 10 cases pass each run; maxima 1.820 / 1.911 / 1.840 s | Existing immutable-profile timing family |
| P999 actual-side buy gates, civ 5: 16.426 s | 10 cases pass each run; maxima 5.279 / 5.971 / 5.955 s | Existing portfolio/buy-gate timing family |

All these signatures already occur in [TEST_FLAKES](../TEST_FLAKES.md); no new
failure family was found, so the ledger is unchanged. No unrelated source,
assertion, quarantine, timeout or calibration was changed to make the gate pass.

### Disposition and artifact hygiene

All five requested implementation/proof items are complete, including both-style
performance targets, populated-moon restores, real-frame neighbour residency,
exact real-art pixels and four exact browser captures. All required checks and
failure qualifications ran. The only non-green required check is the broad Fast
sweep described above.

[Owned-host receipts](BROWSER_GALAXY_ATLAS_P1110c_assets/owned-hosts.json) retain
ten runs: eight completed samples, one usage-interrupted execution, and one
resumed launch that stopped after discovering missing cached browser libraries.
Both successful final resumed hosts stopped through their owned stop-file/wait
lifecycle. The usage-interrupted execution session no longer exists; stale PIDs
were never signalled. Only self-started loopback proof hosts were used.

[Hygiene checks](BROWSER_GALAXY_ATLAS_P1110c_assets/hygiene.json) cover the changed
source/report files, four reviewed captures, LF endings, report links and
`git diff --check`. No new secrets, personal emails, home paths, machine
addresses, artwork bundles or decoded pixel files were added to the deliverable.
The supplied brief and pre-existing WIP checkpoint were left intact. Temporary
files, generated textures, raw samples, credentials and publication outputs stay
under ignored scratch. No new commits, pushes, stash or deployment.
