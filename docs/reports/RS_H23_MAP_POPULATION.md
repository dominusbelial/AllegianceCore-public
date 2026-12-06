# RS-H23 — map population and boot completion

Started: **2026-12-06T12:32:37Z**. Finished: **2026-12-06T13:53:14Z**.
All clock readings come from `date -u`; elapsed 80.6 minutes, within
the four-hour cap. Codex lane; base **ffada073**; frozen C# oracle **85ec8623**.
No commits, pushes or stash. Changes remain in the working tree.

## Brief items

| Item | Status | Start (UTC) | End (UTC) | Evidence |
|---|---|---|---|---|
| 1. Generated population | done | 2026-12-06T12:32:37Z | 2026-12-06T13:07:00Z | All fifteen families, native resource/generic types, He3 budgets, family overrides and home stations; retained H22 RNG. |
| 2. Authored population | done | 2026-12-06T12:32:37Z | 2026-12-06T13:07:00Z | Shared empty-sector fill, preserved imports, goals/treasures and wrapped reserved IDs; 37 present catalog maps match ordinary/debug. |
| 3. Boot completion | done | 2026-12-06T12:32:37Z | 2026-12-06T13:51:37Z | Populated File/Generated worlds; H17 config projection, Enum.TryParse grammar, seed/home swap and post-population debug/unlock/miners. |
| 4. Canonical dump and draws | done | 2026-12-06T12:32:37Z | 2026-12-06T13:07:00Z | Raw complete rows, registry/sector order, counters and independent map/mission transcripts; flipped-field/skipped-draw controls. |
| 5. Equality tests | done | 2026-12-06T12:32:37Z | 2026-12-06T13:51:37Z | 1,144 complete public streams, 39 private catalog entries ×2 modes, 45 private generated cases; six new Rust tests and four new oracle checks ×3 alone. |
| 6. Performance | done | 2026-12-06T12:32:37Z | 2026-12-06T13:51:02Z | Population-only regions for every family and maps.txt entry; seven samples, requested allocations/bytes versus C# managed bytes. |
| 7. Ledger and glossary | done | 2026-12-06T12:32:37Z | 2026-12-06T13:53:14Z | 27 test-only parity rows, glossary, 11 RS-H23 PENDING ledger rows, classifier audit and clean final worktree-content checks. |

## Implementation

The complete `file_map::boot` now returns populated authored or generated
worlds. `population::boot_with` takes caller-owned map and mission RNGs; the
convenience boot resolves rotation/configured/mission seed precedence. H22's
retained graph/RNG can enter `populate_generated` directly. Authored H21
snapshot fixtures have an explicit `assemble_bootstrap` boundary.

Generated population preserves native type tables, home station records,
He3 budgeting, path-dependent specials and all three family overrides. The
same rock builder fills only empty authored sectors. It reserves contiguous
rows, reuses one compact model-obstacle slab per sector and formats inline
ASCII rock names without per-rock heap strings. A file-only 65,536-bit set
preserves wrapped reserved IDs. Core data stays borrowed; generated maps own
their rows and authored cached inputs remain immutable.

Runtime population adds pedestal/flag pairs, neutral artifacts, weighted
sets, cash gates, part amounts, placement retries, normalized treasure records
and initial conquest/territory counts before debug/unlock/miners. The complete
canonical envelope carries global and sector registration order, all raw
float fields, counters and separate map/mission transcripts. No simulation,
listener, client, wire, C# production behavior or new crate is introduced.

## Native provenance and oracle policy

The 27 rows in `docs/parity/rs-h23-map-population.csv` cite the mounted
native source and the unchanged C# methods. Station and He3 population is
`Igc/mapmakerigc.cpp:896-967`; asteroid type/class selection is
`Igc/asteroidigc.cpp:126-255`; naming, placement and count semantics are
`Igc/common.cpp:2786-3109`. File empty-list gates and compatibility are
`Igc/missionigc.cpp:3977-4055`; weighted treasures and placement are
`:4125-4214` plus `Igc/treasuresetigc.h:100-117`; part amounts are
`Igc/treasureIGC.cpp:46-92`. Goal pedestals/flags are
`Igc/common.cpp:2895-3001`; ranking initialization is
`Igc/missionigc.cpp:3859-3896,4074-4101`.

The frozen C# oracle retains existing port policies. These include .NET RNG,
static generation before runtime goals/treasures, radius-before-direction
asteroid draws, the C# cbrt/sphere implementation, lifetime draws after amount
normalization, bare numeric generic names, startup ID counters, home swapping
and debug topology. In particular native Brawl's loop at
`mapmakerigc.cpp:1790-1793` includes zero and creates draw+1 scatter rocks;
C# creates its drawn 3–5 rocks, which Rust preserves. This work
does not change C# to repair historical native discrepancies. Every new
parity row has **test-only** reachability; no production gameplay credit or
running Rust backend is claimed.

H22 already supplied every aleph decoration and warp position the C#
generator creates; `PopulateClusters` adds no subsequent aleph decoration
pass. Full boot bytes verify those existing records alongside population.
The C# file loader still refuses imported runtime treasures/buoys. Boot starts
at time zero in this offline contract; the caller-owned mission RNG surface
allows the future host to retain an already advanced stream.

## Independent equality and verification

`H23.cs` extends the existing IGC oracle and calls unchanged production C#
methods. It records actual .NET RNG results rather than supplying expected
values. Actual source hashes and input identities are in
[sources.json](RS_H23_assets/sources.json). The C# production source is unchanged
from this session's base; no production seam is added.

The public matrix has **1,144 outcomes: 838 accepted and 306 refused**. Eight
seeds are Int32.MinValue, Int32.MinValue+1, -42, -1, 0, 1, 42 and Int32.MaxValue.
All fifteen families run at 2/3 sides, both map sizes and explicit home swap,
including the actual forbidden combinations. Additional cases cover every
research-path key, zero specials/counts, negative counts/He3, weighted/missing/
zero treasure sets, all admitted treasure codes, launcher/pack amounts, invalid
amount bounds, reserved short-ID wrap, malformed geometry, seed precedence,
type-parser grammar and two/three-side ordinary/debug authored maps.

All 1,144 complete public Debug and Release world/transcript streams are byte-equal to C#.
Rust also checks independent envelope/world/stream hashes. No float tolerance
or quantization is used. Negative controls name
`population.Rocks[0].Data.Ore.f32` (42855555 → 42855554), a source skip at the
retained H22 boundary (`Draws[34].Value`), and an omitted record at that boundary
(`Draws[34].Arg0`). Initial boot time is zero; no tick runs.

- `cargo fmt --check` and `cargo clippy --workspace --all-targets --locked -- -D warnings`: pass.
- Six new Rust tests **×3 alone**, then **58 workspace tests ×3**: pass on the final parser/fixtures. [Rust receipt](RS_H23_assets/rust-gates.json).
- Four new H23 oracle checks **×3 alone** with mounted artwork: pass; each repeat compares all complete public bytes and private population boots. [Oracle repeat receipt](RS_H23_assets/h23-oracle-gates.json).
- IGC/H18/H19/H21/H22/H23 checker: **14/14 with artwork**; **8 passed / 6 explicit private-corpus skips** without it. H22's 794 complete streams remain clean. H21's authored snapshots are unchanged; its generated placeholder now reaches a real zero-radius population refusal (one deduplicated expected fixture changes).
- CVH/H20 checker: **4/4 with artwork**, covering 627 CVHs, 447 hull and 143 station geometries; **2 passed / 2 explicit private-corpus skips** without it.
- Release also repeats all **123 private complete streams** (39 catalog entries ×2 modes +45 generated cases), and their digests equal Debug. [Release private receipt](RS_H23_assets/release-private-gates.json).
- H06 bundle: all 19 payload files, manifest and SHA256SUMS match; private inputs verify when mounted and explicitly skip when absent. [Compatibility receipts](RS_H23_assets/oracle-gates.json).
- `dotnet build AllegianceCore.slnx`: **0 warnings / 0 errors**. `tools/build-tools.sh`: **all 169 projects green**, each with zero warnings/errors. Debug/Release oracle and nested bundle exporter builds also pass. `NuGetAudit=false` was supplied; writable scratch NuGet package/HTTP caches use the existing cache as fallback. [Build receipt](RS_H23_assets/build-gates.json).
- `cargo deny --locked check`: **unavailable** (`cargo: no such command deny`). No crate, feature or Cargo.lock change is made; `#![forbid(unsafe_code)]` remains.
- No C# production change or seam is added, so the brief's conditional fast tier was **not required** and was not run. No HUD/training work is included. Every .NET oracle execution takes the shared test lock; checker scripts are never wrapped in `flock`.

## Mounted corpus identities and complete boot digests

Private decoded rows stay in memory. These tables contain only input hashes,
metadata and complete envelope SHA-256 digests. Ordinary/debug equality covers
all **39 maps.txt entries: 37 present maps and two matching missing-file
refusals**. Missing-file digests include the C# host-resolved path. Corpus
absence is separately exercised as **private corpus missing**.

| Shared input | SHA-256 |
|---|---|
| `PCore001.igc` | `f73aa7bbce7414140f6691366f8829ea58829727660a8a86c114b29a83a55de8` |
| `maps.txt` | `9a6bae5c08806d75d872976013274ea11d095421d1524bfc3ce2b28f780c70ce` |
| `ranks.txt` | `0c3d0105b907457229dc25b3d0ba0b8733349efa35bf73dc1448230ad1019322` |

| Map / sides | Input SHA-256 | Ordinary boot SHA-256 | Debug boot SHA-256 |
|---|---|---|---|
| `XXV_simple` / 2 | `84c06bc649682f8fd4a96aa7efa6ba49bcd408b75442e352a49c2922802c7b71` | `680e8b1bf42a6a1d0a7f8002c92b49b0cf9f6556361154636a6988825f23dd29` | `1c8caf308887c8edce7998e80ed1b42d04dc24a82e317a9604696cae35235d42` |
| `xxv_special` / 2 | `e7640e99f13c5c76c2a251b9b01d733e002edfcba93ac20cb4fe681fd77abc7a` | `8c576ed82dd7093c8a6df6d3c349d995023fbde85d39fbd3506493683b6eba96` | `bd8d47b608df55e736e647dfc2888664d25552d1744d685db730df0bbc609af5` |
| `m2waspnova` / 2 | `e347e6211ae61de20143426b0a40b39a3cb59dd20b73ec9b3828f0589ecb278c` | `995bd76dea8d3309d50b161ffa6780c34488318ef48f18f458d72f31ca9fc5e3` | `90800626abde86bbe3f56142ffcfe68d9489cfcc33aaad13af55d3514351f21b` |
| `m2sideways` / 2 | `0422f9a05c41d2cd803cb00cb9375457e638f1a9d13d1d557c78701cd94175ee` | `dc84741e3e01da6a1357d24e57fe318627d70ff13af4da49601c76cd49d93e0d` | `42933149b98bc3bf7dae397a08067dc8ec3d528d75b778fc2ca4f660b169dd3d` |
| `m2slither` / 2 | `81e26378c1a72c16f23ceec148b71318d1211007aa498ff2f52a991c5e54d96d` | `e2333ca8bed7d161eee27a12a1f8810db8d8978909fc3d0adaee0af10f23cc4f` | `bd826fbcfda70a3a42b331ca3bc557f8bc65aec298211a0ba2b719d0ad0abf1b` |
| `m2scatter` / 2 | `4a3b0ba9946b6a9aeeef7cdc3149a701fd2ae6364dcc754cb11ba242608b6ab3` | `c9cbfc5422a7b77eefda70212b01dd0779e639fce9b9c45542470f1dcf340863` | `06fbef582b1f6eab93af47dbff1fa05757092c95317f7d4443b5297836c6cb7b` |
| `m2xspiderw` / 2 | `2e0011f7f23e3a05d6e2e323c80aba8b2eacfaee92aa64c796f631dda740111c` | `424c733b5c9af721ca8eec235637df0c06ef41492a25d355cabbe64386106c62` | `1be2940cc7569289f25edd26c4b7aab4b2a87f77ab43eaf705d4481112d0fa49` |
| `m2xibdestroy` / 2 | `83ced98818f77e7836531479ca6eecda6a1e296eca39beb1fbbfa9d2a4cd9a92` | `6f55bd9d8f4e13502fd42f33a5acedc005853d3a1445673777ff2e082d5a5365` | `8744b03d3ece461d7b8d6527ea3c617cd8c1c064ebd5045ab4b83cd63184382d` |
| `m2xibcrush` / 2 | `3be18071519183b2c6edda1b760510ed2ad65416088d15093731b6a3a17a523b` | `936e4ecb06932cc0871f76d20793141bc268456c63990aca7ec43411b3d30fdd` | `dace72f9fb7e7e6a7249f488639a524933f9b1ffd465c7991b188e6ad1c75100` |
| `m2x3agate` / 2 | `0efae2573d85b25c5fc3bc53f50290af725f41e924e162ffad862c4bb8b5ab44` | `1734e2840a40d8172d12a4c2129c500e8d472be395782d6856510f2c8bb73f13` | `3d7ce4540987b12de24f86bb75816cc9d1413cfc32c7d49e0181198a6736c056` |
| `m2x3amber` / 2 | `41a624d65a228226aeff223f07ba51b400bc194815f779b8379a70987284fb9f` | `bd341311425d518866292e5f3a3528cd0e1ceca9cc29d21f646f1a7eadd6aaa8` | `eb16956088ab482beb618214083f73fc4c0834f74e3377cdd8a62eb273c26c85` |
| `m2x3ammolite` / 2 | `43433e3772bcf529da7cd15e557c799b164ed52823f1f6214bcb80ad9c420389` | `7f1eae5135dec9a8b001a8491f4d48ec3e98d91c6a9040c88c746c7eb5a1dc73` | `30f8a1ee608161e9fd1986a9c98db06bb3e7b16978cfe4dc4f192ade36772b1f` |
| `m2xibblender` / 2 | `37d2d680ee00816f6b68fde0a2442baf8d8d862cb803d0b5143b240b22fd2b67` | `b4991fab4bcbb5f99720a2dbdc76f0bc42274637cf8ab142442f2c553d005453` | `bd1fd6431eb52e0abebb435e1a48ef141da34ad2950d043182c715741342dfed` |
| `m2x3brass` / 2 | `cb5f93807e60935c36b2b3fb7c500dc51983aa3415e2bfd0745e6dcf005fc98e` | `af756625f511967dc849a2400dd617ebfc7530187ea3e2704ca59e3e64fbe58f` | `631470cd63ee2740bcfcbf9b146ca1eaa4718d819ca2d16fdae346b67086a4a9` |
| `m2x3bronze` / 2 | `70282b6ab91adeda6cac3a982625854155418148af4b2c3d02545eeaf27a785f` | `78680a9024c7accfb7d503a6592d69ec4651e40913650d961130a3beb7685154` | `0ff1df7db7b504b81aa55f9da17db7179d7349966438476cd71806a5244df316` |
| `m2x3const` / 2 | `57935c1cb8778519c9bd06ffd54984066ee46a9f331118004e9cc6991710c231` | `74dc5f7fec122f511bc3cb14a735dc9e663c54cd4e315cd36b47ff423f80026a` | `ff2b2fc7a444e6c98af260f588249276bfa6a079c65ef17e1011ba47c8c8425a` |
| `m2x3glass` / 2 | `8441e8ee65883009e2dcf3c3f0c2dad0162eac2745bf45163c9b8897e788beb4` | `84e05f7cfeeceafeb2ab038fd0e1800aade55970df9fc2caad9978a50cd03029` | `f8fedc82cccdd8813e5cf86115514ad42ba58e33c24595e2b00f2c4c24753b20` |
| `m2xibgran` / 2 | `f503721b4bb300aef29c43c2040e35673cc9b3304adff3febcd72ea698437d32` | `c976450c2b61746eacc672e1bb4054b9b84850e44009b5b6cbba42f5391636fa` | `42f084233d42f33fc16b312983b8bfdaed0e4ee14f8896b69e2f26fac723a229` |
| `m2xibiron` / 2 | `330a21ad2b8e5e3cbc9e1aefd54388571a8c151474df17955afc18726be60100` | `b07852fa3a3bc764e1713289a34a48aca3d4bb4156b3ac9a6af359a7aa6c5b76` | `2f92be4b0c877f20309163086df5d8329aad6c3bf8ba384ad3bed06a23ade0b4` |
| `m2xiblead` / 2 | `ccb1ab6022e6a774871ff2b0801bf34658034d5c0d7c102d444e26566ef1e4e2` | `1484a8612b286e72b9719c3cff090abae887f7986f504604eab394dd35ba1363` | `6c1eac33e3f1b79dcd4fd42a90fb9ec37c5c3c319e16be5fb81e09be89d9ae1d` |
| `m2xiblimited` / 2 | `1cec4378d95603ef6d388cf641361f7b48c225c805665ec6a418abb39a0e22ea` | `26c58d436cf349c6b97207fd55b0893b0f96fe2871a2c701a39c779b2e4807c5` | `1b6205c3da0f627b0c2bdbbbfd881bbf052aa0faf2598cee6d0d0b08d745eb77` |
| `m2x3marble` / 2 | `4ec6f8c971e14fde8e6bc828c15f85f5a82e73d2bc173cdf523812b3bdde0560` | `44aa5b4e0e9b1ce22edcd00fb89ebc2f472351144a9b505b3eb706b888d31681` | `b075a1a020046dadc1d440bb9c82bc7604fcf6bb39beaf4b6cffb6dbf324535a` |
| `m2x3nexus` / 2 | `3c63533d6a3be7e716911a5dbe1e098acd14c97d82666c6f21dd7d0e012c60e6` | `9e44f4bc4ba05ce07bc09f08adc620385bfcd589944215d8a07b169d53711555` | `2c892d3f90488292f4ea95daced8ce7030d864194dcf8a07b584840b84ca9aab` |
| `m2x3peridot` / 2 | `f975cfd29066c9b34b7631fc8a63b7b10f2efc3f709c145dfb081252f547f8b9` | `fc665783931f8ce2c46831b3ac492f364771edd7d3eb22f1b5a9a1c3873e7cad` | `992d69da05ea509089e66fa6c27aff8fbf679d6efb6326b81fb3d8b00f37a47d` |
| `m2x3pewter` / 2 | `9f5ad433759d94a34f64d9ef30c6ebe69e9ac82c894cbfd30153f5e52716af9b` | `5eb016e09bc66a20631005865f84066d3d4bfb452bf4f4e23268527a5199e35a` | `ab9668b5b024d694e009fdd8b7f55db4515e26cc7e47c434d24f3a5d78ca4783` |
| `m2xibpolishe` / 2 | `a4ffa4f2e0fc0cb0acb4621a0a89a5bfcfd13d6715939f595b7bf5dd8fa99305` | `5fe9721b8b3e711b20eb1707754b51ed80dbd57aea230ddf7ed1d95b7db39536` | `53291244d38410a6b85a29eb9fbf844b09e32b3d41d2b3345d4faec1601e9f80` |
| `m2x3pyritel` / 2 | missing | `9c88ace565007630fda5000d124fd7c8deb44e20bc18613fb9f8af345efbdccf` | `9c88ace565007630fda5000d124fd7c8deb44e20bc18613fb9f8af345efbdccf` |
| `m2x3pyrite` / 2 | `90ada4f4132afa55b66ed481c95330aeeef35120eb8e9c855123a0265e672f02` | `86d1b3753a7c7ea0c361b0e181dc33bf088dbfd712873e319edade6d33abc4c0` | `1d955b63c66cf77c4dfdc1e3e05432236ada4a3cc37af92d9faf15c9a90f47b4` |
| `m2x3pyritep` / 2 | `7cd1cb0497d1c960f003d7b3b805ac5506401a713d0cce04d754df855f7d241d` | `da343a7b74b4c0c64deed2856eeb097f925630cd0db62c6d36c1c07f847711fd` | `5159a852ce9e9ab729397725d45328b3a801ab793fa5487a8922254487e6ddbd` |
| `m2x3schist` / 2 | `0dd8abbc8dc2c767270cd1fda9a1155944042375b886b400604d38a079e91218` | `cb4a5a1b5a9b5170dc2c8fb901399177d4b30c75e3582525e941f6edf05626c1` | `2b17eafaeeb9c9d44fbf112b5ceb8862f0cc222defb9220a936ad01e67015d44` |
| `m2x3serp` / 2 | `53ab1e09095e63208c5bed6eef9ca856a8f60430386cd6bad77a8da7ed09d927` | `b5210ed914443cae9639d1971446665785cf95808d59f7b8e5ac4b31067e1da5` | `be619d38d4f57d55d070530d8e3ff10e83c6f89ceb27f77d8e9582a981bf9120` |
| `m2split` / 2 | `45f172c6a9965567b8c6829f50f82bd7ac5149dc62f19e957b61fcc4743df5c1` | `dd31fb69c85517476a5b16a21d82c680f7e4c6981165bf6bab8f68a2970e0775` | `9e33635d9a55110bf8fd0266772b12b7d0d678c12c026896fffe8fadcd3201f8` |
| `m2xibsilver` / 2 | `464977f374fec6eb2543aee4eab3cd8795fdbc45c47db260d3f62b5a1142423d` | `fdb93fb416e36d6b07e59f960eeae8a438e53a20ecc70eb90181ee0c9c8d4bd3` | `d214490331cc2158136846258f6b57b7c3ee7566fc0a560e3bb4ccbaa5f4fb0a` |
| `m2x3starfl` / 2 | `eafbc485ced702eadd0a12b511a042da4ecf01350f2b9276044a04b3a30522ad` | `6ac02c6872d5185dc7bdc32c43f4264984e49d4ba4b5df69b0dec211bb277dd6` | `1a29f94b9c5c2d32edc64c0b21ad4d24330302d7229184d1c8009ba15a2268ee` |
| `m2xibtopaz` / 2 | `de90dc574a1b25acdf524ad2dfa46854079d9a8011a065333b61be7d7daf8e3a` | `9f0e516044c35da7f31df916a600176cc87f0fd9353b95b30ac1d5008b95ced1` | `44df0b5472c51fa7df16ac3f3cbdb6d224287a044c13c780b20bfd6b65c45da0` |
| `m2x3veil` / 2 | `8396cfab2bae9731cc0b840b1c360829ce93c9bcf82f9ab625f4fcbca2f688ce` | `e11bebe38000402647568e702f1cbecf3ff9e2f1a3fe195adf6f61ca0530d007` | `70b81e84a08e317bfbd4e9f0af5698fdc0cdd6bf71a9c745f1c88b31cd6c9e30` |
| `m2xhighway` / 2 | `94d75216cb7e8e2c083efa359b8ae16986a59115cafa6c18abf4ee37742457ce` | `3a6c5ff3becb56636319283edf40ebfc6eba8e3200879ee313922f2dbb84b58e` | `88f027fbbaba7735bda45f37507ddb77c6caccb025e1bb5439e914b270b7a5af` |
| `m2v2lead` / 4 | missing | `70a7c968d4b0c5af2c6d5d88cadbf5cf17d8e2362d4b86a7a834ac7af73a9c28` | `70a7c968d4b0c5af2c6d5d88cadbf5cf17d8e2362d4b86a7a834ac7af73a9c28` |
| `m2xbrawlv2` / 2 | `f310c51da3108f90254acdcae751dbec281067d9ba7331e6c9db52e04c368afa` | `004641230ae8216d31322fec99e6b67c2017a7b47f15eb9e6caa188bd0226275` | `4a54e8a929607edabc4e1a471b672f8cabbc026950de3f9111275c1d0cdacced` |

The same private core also generates **45 complete streams: 42 boots and three
matching topology refusals**, exercising distinct civilization initial-station
types, 2/3 sides and two-side home swap. All three repeated receipts agree.
The columns below use seed 42 and MapSize 1; † marks matching refusal.

| Family | 2 sides | 2 sides / swap | 3 sides |
|---|---|---|---|
| SingleRing | `481fb5dd1d5571eab7366746fee66295e2b63b32ea0adb329597d10af2d6a825` | `adfcca1ff368105ea5a3a804ba6730774139fde3f79bfac60fc42cf79b2f2aaa` | `7c5e570786fb4c8e4532078bc15630accfee0aa0c13d2226b13d70d624f507a5` |
| DoubleRing | `9a383e140ca2e40737dcf5629de5acb4b3e3e902794d88f368143df569ad8aa7` | `7b10e6fc8ffd301f857623a1f2ec06f7ab11374c996b5525ea58b530b263f867` | `590249db5c7cd963bc3fdea104f88dc17fc0e20a5aa17c070ffc55ed29162d60` |
| PinWheel | `668c0281169ceb4160507463cad438f7d6dd0c41b3221a90015e3a98dddf8a43` | `47bbca32df7be6224e0d701acd20c7d79aadc54e0c710d51d8c91d6040c03df9` | `0f9d96b35abb8ed0d71f3538ea907ccf72396f63f8b189fdc406497cd1a38856` |
| DiamondRing | `b29b8398e7dc198e7993d00833174f682afc9e319ac69089eb71731e8f55ec69` † | `b29b8398e7dc198e7993d00833174f682afc9e319ac69089eb71731e8f55ec69` † | `802ee293bedded9d60dd41f3e465139310991c2401a14284be81f61a5cc8696c` |
| SnowFlake | `b563d6fdf44bccc8b9c11bf1315956d8d9aeb513277360847ff4cdfa230d856a` | `1004d062a08c567773b657869edfcc019646ba1df1635a402ed11d8706106d6d` | `08fba5864a3131377988a664edf0ca63701c02d908be2df70e8738bfda8b90f4` |
| SplitBase | `f8b569a3f3322c8ffaa39bb8518808152618dfde3a61c513b6c1cca34b94f634` | `c567ee29a73752c2f64307c122e0dbd6f6781e7fc59b15b161b1326e94248206` | `4587d67ec43f4589c013a6a35aba60e14e390fe3cd1d42cd360ff81f8e353fad` |
| Brawl | `6ca89c984586ee73501d48ddbbd57c8ec07a58b83c5ecd7088d0d9dfb7aa7519` | `1b2d9f3d45d1a95c1d0e43233df891fcc0554471d7b98ec9fcc7d1809a25d283` | `87a331ed8b249f46819b266ea4a86753a21ba1f25093292c118bbbc3a60fcbcd` |
| BigRing | `dd5796f821f4cffceee36c75a0ae9dcdfb4d2677d559a5ad4c55def967e9f421` | `a137cdf05280633a57769fa9828eea1b3cfc775179ecfafbfd349694bdc26408` | `8d8cf82d6bbb51342de3a07c964796d64a498273b16118564a89f8cbefd059d0` |
| HiLo | `356151d7a9c6256b8d915fac7ef7fde5cbbfdbd2d7aa83e6ee84763b2fca161a` | `3d9f651f6a69646661122868bad6678b8bc7ad0c6f88d79b45ca0863d2891c9b` | `3a6bcafbc36e12a9ab642e722c3e4c42431da9817595cbb84fc5bec214ff98a1` |
| HiHigher | `a79cd8da8c8d28f7720f7741a84804c7496eb0061ea50a4e6d3e3404da4f066f` | `3b2c98fdda6dcde8094c28a1ec57e14578bc838ba9c7a2355cf7f312e42b8683` | `64242f963566e2a820990bdf1fa8b47991c7dfb239e4274297bc5ecb1efcbdaf` |
| Star | `8447c274a15cc6b0e61daa51dc5a050062ec3d3325dc4ab19eb30da0aa2140ec` | `9b36680d68e62b5bd0c12fd7b18c2d2710c62181ef1cfb7f42335f69befedf82` | `c12e6d9683e49129a6974b8cb49ece76318fd669a234d97b572d755a2ab58421` |
| InsideOut | `fd7aeccb8263da93f284a87600ce7c63a148534dfa1f6abedad7e770f8b55cca` | `d6c6780e29be525569bf0c842c15ae9c4bc34f0912c53fc43f427ad73235ba47` | `1c50b6e3b89a799279c7d44d97b6f573297a60d6cb3b62e241d89429dfdf8137` |
| Grid | `7080f6910c2fe856fddf1824e0db8bbfecb3d6a44aa8ef3efa66c18000f1d125` | `829841065070154c7a509be2f19a76b38e36e60b35a78c57c646a82dd26da8c0` | `84d9016a75181f6976ade3a4baa3822523d534d78a743b63fe4c34b656379686` |
| EastWest | `cfc94c11f4ad3d63c702671656935f584bfaad02c11baaed15bec00365cce677` | `492bfde3673336c2144f2c5e7826a0c9eca066068278c5ce486c028aa700283b` | `de88f45b04f500b5c4831b90916528aa81937798957315854214221818373f7e` † |
| LargeSplit | `1c16f348fd65dd9825247cfb115cc1376a5014defadcedf1c0a4c91172d4cee9` | `e6d505b2ca50c45f256b0971da4d1b9c3073cbeda71148c1c3917180614c0720` | `3609976c637d9d6c4806424193f71a0cf74081ab73156fc55c790cd071301822` |

## Population-only performance observations

Measured **2026-12-06T13:45:46Z–2026-12-06T13:51:02Z**, after builds
and Debug regression checks, under the shared test lock. Host:
AMD Ryzen 9 9955HX 16-Core Processor, 16 affinity CPUs,
x86_64, glibc 2.41.
Rust 1.95.0 Release uses opt-level 3, thin LTO, one codegen unit and the system
allocator. C# SDK 10.0.404 uses Release with
`DOTNET_TieredCompilation=0`. Full toolchain/target details are retained in the
source receipt.

Seven fresh-process samples use 100 warmups and 200 measured iterations.
Generated measurements sum static `PopulateClusters` after H22 topology and
runtime goals/treasures after assembly. Authored measurements include file
compatibility, goals, rock fill and treasures. Topology, assembly, initial
miners, IO, JSON and transcript recording are excluded; C# static-region
reflection is included. Rust teardown occurs outside these creation timers;
C# timings include any collection triggered inside the measured calls. Family inputs use the public synthetic core, seed 42,
MapSize 1 and four sides (EastWest: two), with flags/artifacts and initial
set treasures. Private rows use maps.txt side counts, ordinary mode and seed 42.

Rust allocation requests/bytes come from the existing external glibc shim,
restricted to the timed regions by safe IO markers and reset after warmup.
C# uses `GC.GetAllocatedBytesForCurrentThread` across the same regions. These
measure requested allocations, not live memory, RSS or interchangeable GC
metrics. No allocator policy is changed. These are cold population observations,
not whole-server/tick or rig claims. Raw samples, phase breakdowns, host and
binary hashes are in [performance.json](RS_H23_assets/performance.json).

| Family / map | Rust median µs | C# median µs | Rust allocation calls | Rust requested bytes | C# managed bytes |
|---|---|---|---|---|---|
| SingleRing | 30.878 | 740.452 | 70 | 65,048 | 831,296 |
| DoubleRing | 32.834 | 841.629 | 70 | 65,944 | 847,040 |
| PinWheel | 19.981 | 371.762 | 49 | 43,192 | 540,248 |
| DiamondRing | 41.578 | 1212.410 | 83 | 86,136 | 1,115,152 |
| SnowFlake | 51.812 | 1821.335 | 96 | 105,944 | 1,367,432 |
| SplitBase | 41.289 | 1181.169 | 83 | 86,008 | 1,111,192 |
| Brawl | 3.971 | 57.455 | 21 | 10,840 | 140,760 |
| BigRing | 40.710 | 1175.267 | 83 | 86,008 | 1,111,152 |
| HiLo | 53.723 | 1795.954 | 99 | 108,336 | 1,413,448 |
| HiHigher | 73.710 | 3344.006 | 121 | 149,808 | 1,988,872 |
| Star | 70.240 | 3066.534 | 121 | 146,712 | 1,935,600 |
| InsideOut | 61.937 | 2322.611 | 103 | 116,624 | 1,594,448 |
| Grid | 61.149 | 2377.597 | 108 | 119,224 | 1,601,136 |
| EastWest | 64.442 | 2435.856 | 104 | 113,252 | 1,556,504 |
| LargeSplit | 70.821 | 3239.869 | 124 | 149,744 | 1,991,232 |

| Family / map | Rust median µs | C# median µs | Rust allocation calls | Rust requested bytes | C# managed bytes |
|---|---|---|---|---|---|
| `XXV_simple` | 128.251 | 1443.737 | 162 | 351,816 | 1,684,104 |
| `xxv_special` | 127.989 | 1444.679 | 162 | 351,816 | 1,684,104 |
| `m2waspnova` | 129.057 | 1453.757 | 159 | 351,180 | 1,673,728 |
| `m2sideways` | 125.168 | 1286.688 | 143 | 347,404 | 1,537,048 |
| `m2slither` | 142.318 | 1636.748 | 173 | 354,936 | 1,823,408 |
| `m2scatter` | 126.105 | 1319.622 | 149 | 353,296 | 1,583,704 |
| `m2xspiderw` | 128.877 | 1851.392 | 138 | 334,000 | 1,595,544 |
| `m2xibdestroy` | 148.542 | 1658.718 | 171 | 356,212 | 1,831,408 |
| `m2xibcrush` | 140.952 | 1487.228 | 159 | 353,988 | 1,723,664 |
| `m2x3agate` | 119.575 | 1271.979 | 152 | 349,276 | 1,567,552 |
| `m2x3amber` | 135.480 | 1484.382 | 158 | 356,220 | 1,699,880 |
| `m2x3ammolite` | 126.013 | 1293.669 | 152 | 349,276 | 1,591,544 |
| `m2xibblender` | 145.539 | 1542.474 | 156 | 354,412 | 1,735,288 |
| `m2x3brass` | 155.262 | 1702.017 | 170 | 361,696 | 1,843,408 |
| `m2x3bronze` | 83.920 | 721.677 | 111 | 186,908 | 1,025,816 |
| `m2x3const` | 156.350 | 1698.907 | 172 | 358,572 | 1,862,160 |
| `m2x3glass` | 149.663 | 1685.072 | 166 | 354,728 | 1,843,368 |
| `m2xibgran` | 128.940 | 1341.069 | 144 | 352,392 | 1,580,880 |
| `m2xibiron` | 150.444 | 1725.388 | 171 | 360,288 | 1,860,032 |
| `m2xiblead` | 149.007 | 1692.619 | 168 | 357,732 | 1,834,384 |
| `m2xiblimited` | 123.981 | 1306.600 | 154 | 354,132 | 1,585,992 |
| `m2x3marble` | 105.491 | 987.984 | 128 | 193,468 | 1,288,952 |
| `m2x3nexus` | 121.565 | 1179.741 | 143 | 351,388 | 1,488,576 |
| `m2x3peridot` | 133.223 | 1369.071 | 150 | 352,708 | 1,620,880 |
| `m2x3pewter` | 86.446 | 721.493 | 111 | 189,272 | 1,034,288 |
| `m2xibpolishe` | 131.093 | 1358.668 | 148 | 354,432 | 1,599,712 |
| `m2x3pyritel` | missing file | — | — | — | — |
| `m2x3pyrite` | 123.738 | 1301.856 | 149 | 349,460 | 1,582,560 |
| `m2x3pyritep` | 129.899 | 1347.605 | 148 | 352,580 | 1,592,560 |
| `m2x3schist` | 115.462 | 1135.743 | 143 | 350,052 | 1,466,096 |
| `m2x3serp` | 125.321 | 1313.657 | 151 | 352,020 | 1,589,536 |
| `m2split` | 149.908 | 1711.469 | 167 | 360,032 | 1,830,536 |
| `m2xibsilver` | 150.487 | 1713.159 | 168 | 359,204 | 1,839,280 |
| `m2x3starfl` | 114.642 | 1133.266 | 143 | 351,012 | 1,461,344 |
| `m2xibtopaz` | 150.442 | 1707.230 | 169 | 360,672 | 1,842,400 |
| `m2x3veil` | 129.821 | 1339.083 | 149 | 350,796 | 1,603,584 |
| `m2xhighway` | 163.268 | 1936.229 | 216 | 358,600 | 1,976,256 |
| `m2v2lead` | missing file | — | — | — | — |
| `m2xbrawlv2` | 1.172 | 26.337 | 8 | 3,684 | 52,896 |

## Ledger and public repository hygiene

The no-commit adapter delegates to the frozen classifier:
`python3 tools/rs-oracle/config/classify_wip.py --from ffada073 --to WIP --audit-clean`.
It translates WIP queries into read-only worktree reads without staging,
commits, stash or new Git objects. No watched C# contract path changes.
`changes.csv` contains **11 RS-H23 rows with commit PENDING**; reviewer
status remains outstanding. No Claude verification or committed SHA is claimed.
The glossary and 27 test-only native/port-policy rows are current.

No service, external store, port or runtime environment variable is added;
Compose needs no change. Protected wire/server/client/determinism and
runner/checkpoint/diff/journal/state/tape paths remain untouched. No private
game bytes, media, secret, personal email, absolute home path or private IP
is added. Public binaries are authored synthetic fixtures, regenerated by C#.
HEAD, index and Cargo.lock are unchanged; the supplied brief remains untouched
and untracked. The commit guard reports no new commits; the separate worktree
scan covers unstaged and untracked content. Evidence is below 2 MB; exact
counts and checks are in [hygiene.json](RS_H23_assets/hygiene.json).
