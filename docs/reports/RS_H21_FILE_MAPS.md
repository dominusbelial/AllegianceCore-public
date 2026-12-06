# RS-H21 — authored file maps and boot bootstrap

Started: **2026-12-05T20:56:12-05:00**. Codex lane, base `3cb4ded7`, frozen
oracle contract `85ec8623`. Clock readings below come from `date -Iseconds`.
All six brief items are complete. No commits, pushes or stash; changes remain
in the working tree. Final report clock: **2026-12-05T21:34:20-05:00**.

## Brief items

| Item | Status | Start | End | Evidence |
| --- | --- | --- | --- | --- |
| 1. File-map load | done | 2026-12-05T20:56:12-05:00 | 2026-12-05T21:28:38-05:00 | Borrowed H19 map/core, ordered dense boot lists, complete records, measured duplicate/orphan/dangling/refusal outcomes. |
| 2. Bootstrap resolution | done | 2026-12-05T20:56:12-05:00 | 2026-12-05T21:28:38-05:00 | Home/civ/tech/station compatibility, debug topology and initial-miner/spawn descriptors; H17 resolved-config projection. |
| 3. Canonical boot dump | done | 2026-12-05T21:02:02-05:00 | 2026-12-05T21:28:38-05:00 | Existing C# IGC oracle extended; exact C# UTF-8 bytes through H18 canonical writer, including runtime station registry. |
| 4. Equality and refusals | done | 2026-12-05T21:08:29-05:00 | 2026-12-05T21:28:38-05:00 | 69 independent C# outcomes; seven new Rust tests ×3 alone, 46 workspace tests ×3; 37 present private maps plus two matching missing-file refusals, ordinary/debug. |
| 5. Performance note | done | 2026-12-05T21:23:27-05:00 | 2026-12-05T21:25:11-05:00 | Seven samples for synthetic and all 37 present catalog maps; time, Rust allocation calls/requested bytes and C# managed bytes. |
| 6. Ledger, glossary and parity | done | 2026-12-05T21:20:26-05:00 | 2026-12-05T21:34:20-05:00 | Nine RS-H21 PENDING rows via frozen-classifier WIP adapter, glossary, fifteen native/C# provenance rows, final hygiene. |

## Implementation and boundaries

`data/file_map.rs` extends H19's decoded data with a cold boot graph. It borrows
the immutable core, map and options; stations alone own fixed-size data copies
because boot can replace their type or swap owners. Sectors contain dense
indices into ordered slabs. A count pass reserves their warp, rock, station,
runtime-station and mixed pickable lists. The sector and warp-owner indices
are used only for lookups; hash iteration never determines output order.
Import ordinals stay inline for unique keys; only duplicate keys allocate a
FIFO queue. There are no per-model boxes, reference-count cycles, unsafe Rust,
process-global state, new crates or per-tick paths. `data.rs` remains sorted.

`data/file_map/options.rs` projects H17's already resolved game settings and
the host's selected rotation entry/seed. It does not schedule rotations or
replace the H17 parser. A selected file entry overrides a game's MapGen entry;
a generated selection returns typed `BootOutcome::GeneratedDeferred` before
reading any map bytes. H17's runtime startup refusals remain in force: this
session does not enable a server backend. Generated topology is RS-H22.

The authored projection includes decoded sectors, directed warps, rocks,
static and runtime stations, mixed membership order, side assignments,
initial/building/development/combined tech, home and join sectors, home stations,
buyable hull IDs, initial docked miners and join-position previews. Runtime
station registry order is dumped separately from sector/static order. Full
original record fields retain H19's raw IEEE floats, ASCII and masks.

The real C# `MissionMap.Load` refuses runtime treasure and buoy records. Their
boot tables are therefore empty, with explicit refusal fixtures. No fabricated
imports or population are added. `PopulationDeferred` explicitly names RS-H23:
generated asteroid/treasure/goal-object population and preset resource authoring
are outside this session. Existing authored populations remain intact. The
H23 consumer retains access to the borrowed map/core and ordered boot tables.
This is an isolated fresh-world boot projection, not a full populated server,
ship/loadout simulator, or multiplayer host. C# creates its real miner ships;
Rust records their initial hull/identity/position/docking/autopilot descriptors.
Preferred parts and later ship simulation remain with their owning sessions.

## Exact behavior and provenance

| Rule | Unchanged C# source | Native source or explicit port policy |
| --- | --- | --- |
| Original record/type and mixed pickable order | `Model/MissionMap.cs:83-114`; `Model/Mission.cs:954-1040`; `Model/Sector.Pickables.cs:17-40` | `Igc/missionigc.cpp:3269-3294`; `Igc/clusterIGC.cpp:500-518,539-551` |
| Duplicate cluster refusal; member validation order; duplicate warp last owner | `Model/Mission.cs:935-967` | C# policy, measured rather than inferred from the duplicate-cluster comment |
| Warp partner owner, direct-sector fallback, dangling snapshot | `Model/Mission.cs:964-982`; `Model/ResolvedWarp.cs:104-106` | `Igc/warpIGC.h:129-141`; direct-sector and dangling-list details retain C# policy |
| Starting tech, no-development mask and MSB-first admin overrides | `Model/ResearchSettings.cs:20-32`; `Model/TechBitOverrides.cs:26-49` | `Igc/missionigc.cpp:3869-3898`; `zlib/mask.h:159-181` |
| Station compatibility and reverse replacement order | `Model/Mission.FileMap.cs:12-31`; `Model/Sector.cs:405-418` | `Igc/missionigc.cpp:4011-4049`; `Igc/stationIGC.cpp:229-230,267-271` |
| Restart home before other runtime/static homes | `Server/Server.cs:1208-1232`; `Server/Server.Lobby.cs:4381-4397` | `FedSrv/fsmission.cpp:1433-1447`; remaining fallback order is C# policy |
| Fixed/random civilizations, pool refill and legal IDs | `Server/MatchCivilizations.cs:17-101`; `Server/Server.TeamCiv.cs:58-62` | `FedSrv/fsmission.cpp:175-198`; `Igc/igc.h:1280-1281`; `WinTrek/teamscreen.cpp:897-916`; C# seeded Random retained |
| Initial miners and required-tech buyability | `Server/Server.Lifecycle.cs:725-809`; `Server/Server.Docking.cs:2149-2158` | `FedSrv/fsmission.cpp:2196-2217`; `Igc/stationIGC.h:383-391` |
| Drone hull/name and lowest-hull fallback | `Server/Server.cs:1353-1400` | `FedSrv/FedSrv.CPP:2228,2253-2262`; missing-hull fallback is C# policy |
| Debug ID/name gate, station injection, outbound trimming and spawner counter | `Server/Server.Lifecycle.cs:451-679` | P379/P402 port-only debug policy |
| Home swap and match civilization rotation | `Server/HomeAssignments.cs:12-34`; `Server/MatchCivilizations.cs:47-58` | P924/P929 experiment policy |
| Optional debug required-tech union grant | `Server/Server.Lifecycle.cs:1738-1762`; `Model/StaticCore.cs:185-205` | Grant is port policy using `Igc/sideigc.h:194-210` OR semantics |

Core C# paths in the table are under `src/Allegiance.Core/`; explicit Server
paths are under `src/Allegiance.Server/`. Native citations were checked against
the mounted native source. The fifteen rows in
`docs/parity/rs-h21-file-maps.csv` have **test-only** reachability; no running
backend or gameplay parity credit is claimed.

Several measured details are deliberately preserved:

- A duplicate cluster passes map decoding but throws `ArgumentException` at
  mission assembly. Station, asteroid, then warp sector errors retain C# order.
- Duplicate warp IDs resolve destinations through the last owner; direct
  sector IDs are only the fallback. Debug removal leaves the original
  `DanglingWarps` snapshot intact, including removed directed warp objects.
- Missing station types remain static-only. An initial-miner home that names
  one can subsequently fail with the exact C# missing-key exception.
- Compatibility walks runtime stations backwards, uses only development techs
  plus the original station's local/effect masks, and picks the first compatible
  class candidate. Retyping moves sector membership but not the mission registry;
  duplicate static station IDs preserve C#'s remove-all/reappend behavior.
- Home swapping changes station owners without changing geometry. Its use of
  `FromLists` drops cross-type import order, a visible C# boot detail.
- The debug arena requires all three exact IDs **and** names: Omega 1053,
  Plato 1060 and Alderan 1052. It injects type-15 garrisons, removes the eight
  specified outbound warps, and keeps the Scout/Fighter counter cycle. A
  supplied generated graph takes the real generated-arena skip branch; other
  file maps take the exact “neither” skip decision. Actual generation is deferred.
- The initial-miner debug helper chooses Plato for every side above zero,
  including side 2; join-home preference separately matches station SideId.
  The debug spawn closure uses the first owned static station inside its home
  sector, exactly as C# does. Ordinary preview keeps connected-peer count at
  zero while probing each side's home; it does not model future joins.
- Test-unlock preserves generation `InitialTechs`, applies its union later,
  and retains even the C# grant-message behavior when `allTech=false`.

## Independent oracle and equality proof

`tools/rs-igc-oracle/H21.cs` extends the existing oracle executable. It calls
production `Mission.Assemble`, station replacement, home/civ helpers, debug
topology, optional test unlock and initial-miner creation through reflection.
No C# production seam or behavior changes were needed, and no third oracle
tool was added. No listener, host boot or tick runs. The public producer uses
the frozen RS-H06 synthetic core/map plus authored zero/numeric/text records;
it copies no private asset into fixtures.

There are **69 independent C# outcomes: 46 accepted and 23 refused**. Core,
map, options and identical expected byte streams are deduplicated by SHA-256;
`fixtures/file_map/cases.json` names each component. Rust expected values never
come from Rust. Each expected file is the actual production C# UTF-8 output,
including default escaping, sorted properties, two-space indentation, original
array order, lowercase raw-bit float objects, LF and final LF. The envelope
uses `Schema=rs-decoded-tables/1`, `BootVersion=rs-file-map-boot/1` and explicit
outcome/error fields; table rows reuse the H18/H19 canonical contract.

Coverage includes ordinary/debug two- and three-side frozen maps and synthetic
arena maps; explicit seeds 0, 1, 42, -1 and both Int32 limits; fixed exclusions
and pool refill; civilization rotation; home-swap on/off/alternate and invalid
combinations; no-development/path masks and repeated/admin bit 399 overrides;
station retyping; missing hull, miner, home, type or sector; duplicate IDs and mixed
registry order; generated deferral and generated-arena debug policy; exact
name-case gating; and refused treasure/buoy/wrapper/empty inputs. H17 integration
checks selected file versus generated entries, including a file rotation
overriding a configured generator, and the optional debug grant.

The negative control flips a real map byte in the first warp's Position.X,
then decodes and boots again. It identifies
`boot.Outcome.Warps[0].Data.Position[0].f32` (`00000000` → `00000001`) and changes
the canonical SHA-256. It does not merely edit an expected JSON document.

The mounted private check obtains the actual maps catalog and legal civ IDs
from C#, verifies the frozen H01 hashes and compares raw dump bytes in memory.
All **37 present maps boot successfully and match in ordinary and debug modes**.
The two frozen missing catalog files, `m2x3pyritel` and `m2v2lead`, return identical
`InvalidDataException` refusal bytes. They are not counted as successful boots
or timed inputs. All 39 digest receipts are stable across three fresh runs.
Missing-file refusal digests include the configured path because C#'s error
message does; comparison still uses the same path in both implementations.
Without artwork, the check produces a real **private corpus missing** unittest
skip. Both branches ran three times. Private decoded rows stay in captured
memory; retained evidence contains names/status/digests only.

## Verification

- `cargo fmt --check` and `cargo clippy --workspace --all-targets --locked -- -D warnings`: pass.
- Seven new Rust integration tests **×3 alone**, and **46 workspace tests ×3**:
  all pass. The final options/fixture metadata is covered by the final runs.
- The complete IGC/H21 checker: **8/8 ×3 with artwork**; **4 passed and 4 explicit
  private-corpus skips ×3 without artwork**. The final compact public producer
  and CLI byte comparisons also pass **2/2 ×3** after deduplication.
- H18/H19 private input/table drift remains clean: 38 core/map inputs and 162
  tables, plus actual maps/ranks/bundled-plan bytes. H20 passes all four checks
  with artwork (627 CVHs and server type geometry), and two pass/two explicit
  skips without it. RS-H06's 19 payload files, manifest and SHA256SUMS match.
- `cargo deny --locked check`: **advisories, bans, licenses and sources all pass**.
  Installed cargo-deny **0.19.0** into ignored scratch (the RS-H19 pinned version).
  Cargo.lock and the crate dependency set are unchanged; unsafe remains forbidden.
- `dotnet build AllegianceCore.slnx`: **0 warnings / 0 errors**.
  `tools/build-tools.sh`: **all 169 tool projects green**, with zero-warning
  builds. `NuGetAudit=false` was supplied for these builds. Final Debug/Release
  oracle builds also pass. No C# production seam was added, so the brief's
  conditional Fast tier was **not required** and was not run.
- Glossary links, the fifteen-row parity CSV, registered parity matrices,
  whitespace and worktree hygiene checks pass. Every .NET oracle execution
  used `/tmp/allegiance-test-tiers.lock`.

Compact receipts are in [RS_H21_FILE_MAPS_assets](RS_H21_FILE_MAPS_assets/).
Raw build logs, private manifests and private decoded rows are excluded.

## Performance observations

Measured **2026-12-05T21:23:27-05:00–2026-12-05T21:25:11-05:00** after other builds/tests finished,
under the shared test lock. Host: AMD Ryzen 9 9955HX, 16 affinity CPUs, x86-64,
glibc 2.41, GCC 14.2.0. Rust 1.95.0 Release uses opt-level 3, thin
LTO, one codegen unit and the ordinary system allocator. C# SDK 10.0.404 / runtime
10.0.15 uses Release with `DOTNET_TieredCompilation=0`. Binary hashes and all
samples are in [performance.json](RS_H21_FILE_MAPS_assets/performance.json).

Seven fresh-process samples use 100 warmups, then 10,000 synthetic boots or
100 per private map. Core/map are already decoded. IO, decoding, JSON,
join-position preview, generated population and simulation are excluded.
The default ordinary configuration includes compatibility, homes/tech and
initial miners. C# constructs real Mission/Ship objects, buckets and preferred
parts through reflection; Rust constructs the boot descriptors this session
implements. Those richer C# objects and reflection overhead remain included.
**These are scoped startup observations, not a whole-server speedup claim.**

| Input / unit | Rust time | C# time | Rust allocation calls | Rust requested heap bytes | C# managed bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| Synthetic, median µs / boot | 0.809 | 17.189 | 22 | 1,776 | 167,738 |
| All 37 present maps, sum of per-map medians, µs / complete set | 210.392 | 19,866.273 | 2,734 | 431,881 | 77,770,189 |

Synthetic timing ranges: Rust 0.802–0.884 µs;
C# 16.750–17.267 µs. The set row sums separate
per-map measurements; it is not a timed catalog traversal or confidence interval.
Every map's seven samples and individual allocation result are retained in the
receipt. The existing H18 Linux/glibc preload meter counts Rust allocation
requests and requested bytes; subtracting the zero-measured-loop baseline
removes startup/warmup. C# uses `GC.GetAllocatedBytesForCurrentThread`. These
are different allocation measures, not live bytes, RSS or a steady-tick target.
No allocator or performance policy was changed.

## Ledger and public repository hygiene

The existing no-commit adapter delegates to the frozen classifier:
`python3 tools/rs-oracle/config/classify_wip.py --from 3cb4ded7 --to WIP --audit-clean`.
It maps WIP reads to the working tree without staging, Git objects or commits.
The audit finds no watched C# production-path change. The audit row plus eight
explicit data/tooling/documentation rows have owner **RS-H21**, commit
**PENDING**, and outstanding Claude reviewer disposition in `changes.csv`.
No reviewer verification is claimed before integration.

The glossary names the new domain, modules, test, oracle and report. There is
no new crate, service, store, port or environment variable, so no Compose change
is needed. Protected client, determinism, runner, checkpoint, diff, journal,
state and tape paths remain untouched. Public binary fixtures are authored
numeric/zero/text records or the existing synthetic H06 inputs, reviewed by
exact C# regeneration. No media, private game data, secret, personal email,
absolute home path or private address was added. The commit-only publish guard
reports no new commits; the separate worktree-content scan covers actual
unstaged/untracked additions. HEAD and index are unchanged. The user-supplied
brief remains untouched and untracked. Evidence and the complete changed-file
set remain below 2 MB; final counts are in
[hygiene.json](RS_H21_FILE_MAPS_assets/hygiene.json).

## Private catalog boot digests

Only file names, outcome status and SHA-256 are retained. Both modes use the
catalog's team count, C#'s legal civ list in deterministic order, civ seed 42,
six join-position previews and default ordinary research/initial-miner options.
No generated population is included. The two missing entries hash their matching
refusal envelopes; all other entries hash successful authored boot dumps.

| Catalog file | Ordinary SHA-256 | Debug SHA-256 |
| --- | --- | --- |
| XXV_simple | `92b85d43fa78172b5570efc33c6c2daea2df8c2d2aa502ba0e324573001aa3b2` | `85d40c869f807f00f2508fc86b1744be254906574bfc5ac6d9afd44763929abe` |
| xxv_special | `9b5a319b1b0260163e7a794923822563916ffaa33b7a71a3498f4167464cf9d1` | `9d64773ea55e044f17ad55df8e34f51948c0aedf9dcf366182a4cecdf5427b1b` |
| m2waspnova | `6e1eccdc419b213a728faa816a6729788d56e5201e5ebd8036293f9842fbe0a1` | `9263592ead7899ec723b47a789b1ee7156993ae2b654a861149ed2600777ecca` |
| m2sideways | `29573932e7a4012362a0b920ce73b1de14822e46adbb0a75d90c5fe802ddb03a` | `9a76034494da569b2bb7e1b92ee1f8c0d25de2fc17b3edc21db15d998351657d` |
| m2slither | `7b1a1c0e988fd8b1e5101d502f8c01307cfc93071d6ff6408aff773783deec3e` | `c175d331f4f3d03267161f6eef6903a55cc579b1727d3e44191481720c94ddcc` |
| m2scatter | `17595715b372a3744bb221625f3574f54974dc57ccd63075bd11aa94d493f317` | `f73f3d7ae9658a15a7d65d5d96a9c7c4545d1f855efbb9a1dc890943f573d463` |
| m2xspiderw | `1babc95832eeb232e02409bfc8adca34373eccd2833777e4826756348fa76898` | `7b5b7a82d463998274ee74a74efd588d429f5a0683bd4a664494aeae155d9031` |
| m2xibdestroy | `6bdf68828e4958ff7641b29d5977e315a8cd2340e2569df0beb5b0660cb5d1e0` | `91c2799a19a7d57e6ec8d6c6cd467a1bdc182aa1783ccf5f573e57615728c523` |
| m2xibcrush | `03e1b8dbed00472111d5033f0d03a61b554e544d79fd30455c421fb4ce256417` | `fe83ce579d6b8fe1420d7291046aa994ef76a862c64b78c0c11fbde5d84cab79` |
| m2x3agate | `f6c0c020e077cfdd6edf4e9f180a22f9d805a7fd1003e646238a7a597273ef49` | `63a9bfba9edc1f58ca7d90a127237754aaa0e8e7adc521e050c123f86b4d2f44` |
| m2x3amber | `4cf9032ae1f1a4383d033cf062d3335cf759a6f97e717c1e3059c1b600e2d0fb` | `e266e54e74f02629e57807dcf6aa7d4d3d16eb36efb82b384c6d9c46766fc180` |
| m2x3ammolite | `65d462241eaf529803814523d2970cdedc13131df7c9b627cfea8349c3e19d2e` | `c6e043f0b540ad137fc765489f925a4f1b1ba6c85f685190adc92ed8f5069f7c` |
| m2xibblender | `7acd075416a6a9367bf8422c63250a875484482fd9ad9305dd32f2ea78f1ae63` | `f2c1a59b986878ab89116f718cb863b4ed331cb545ae1e410fd5943dcd4e1f1e` |
| m2x3brass | `db84d0006a9e44ccbc49494e4ec2681f8f889eeae03c0db43dc5667ba6499f54` | `87a28cd42d78de21737372ef986177542a979b1a20f226a5df28aff3209cf6e5` |
| m2x3bronze | `f114e4d33ba187c1e65e41b2b14ef2aa3209ff33c1ebc414c6727ac4bbe741ee` | `c5b2cbd1c50add1e68506fffba6705cee9b59e1e2b5c7b99ae6c627b7a045ea4` |
| m2x3const | `545a07385a8fc8036d85bc63b3a24c9acd4efcd5090943d665498da14c3de11f` | `298dd5a11fdd9fe3f671ee49b6848e17ee800ce6ed59b0e660f60e13cfc6ee3c` |
| m2x3glass | `31454843df1fb4d36be25b6a32940c21c0d0be9e32f2c6233a066a8d59e8bc7f` | `09205e46b67fbd937b02f7ac60a71c3a38139881e06ae759013310742f30b7a2` |
| m2xibgran | `dcc0e491e8c1c783da848df0e473a7803001d18051a6fb65d7b5544d7ddbd2c0` | `157868a43cfb0d988263a9860c1486a9715ae69374102b8935d5742561286cff` |
| m2xibiron | `4dfef2b367dedb493acb03e4331063f2e8afff13fb08024aff008f5d9d9b0447` | `95908fdfc195fc466dfbe7d72ce30ef5a7dc59c205ab540e2d03d2c573248919` |
| m2xiblead | `633f7ebe78a4076744b4385a780376462137a98ad355519d6870b29cbc1450c7` | `f0cc45378c12e1672bd413d957c89a5f629cad36048ebf9857ba6c2f66d5e3b6` |
| m2xiblimited | `adff3854d084f351cfe8967ac3b821acb2fceefa0a56760f5e16fd45c8b81674` | `053fb6b59d0c820012edcdf869b3b6a0d63e7331cdd2fc4f2790c870dc44b5c3` |
| m2x3marble | `07ccda3a59a1c464e4d917405545d70404dbfd65ded8bd2c598c349e707558b6` | `7434478970b368fe5e091f1df8e7000c2ac50a5c14e9cbaf339b45aae7bcc64e` |
| m2x3nexus | `7d7fb2f883e66b45c0582c58467d2cb4342ae6560d3ef7e5d0278e27b52f75c5` | `b4d7d986f9360be9bde26656bdddfe6dc464af18267e911e352367d4b7777a24` |
| m2x3peridot | `aac46153d9f210fb59a5fe1ed9a5f12f4f107b0a8ba400190833c077fe7beb08` | `b0c6065be3ece45a2f699427f6682f6471b4e171adbe782f29277ea908e5e4b5` |
| m2x3pewter | `7610408e1dfe656d9ce341dc5eaf02265a8f9be07429cec2c1f9f0ef20e3a3e3` | `696f6a842045ba3a8b71cc7940df25aec86c4be216edc7976e12557867c1f596` |
| m2xibpolishe | `d8c6c7fcb22c732217857742225982bfb03ed61523f3197b4e961dd74fa0536c` | `2989016bce5dd66d7474a4814f443271ad9a39207bba3e8ff57d1bec5c23fd42` |
| m2x3pyritel (missing; refusal) | `4fa6a4323bb5ba3f8bd109ece231fcda9295703aee4f290f51d3bc318df92f92` | `4fa6a4323bb5ba3f8bd109ece231fcda9295703aee4f290f51d3bc318df92f92` |
| m2x3pyrite | `4ab32780745d755ff5d582390c64f7b39953d197b9813ae6d25b550671a2aa16` | `a661eec243e19e150e25498c65aaa456c4f411f48fc560f4e95c15ab665024b4` |
| m2x3pyritep | `09b75073510aea6e61473237dc9e84468a6dafa3e6378fee828a624e83424900` | `4e7a952c98a20fd8a361d2f09df6d606c75563390009dbb811f1bafb6fb92051` |
| m2x3schist | `375f396bae1e6ccd3d1a8f4f58e28ea65cf7314fb1aa0912251a5874f77f6835` | `8b7401b587169204424717d815bfda34f7bec2d735d9ca18dd7f7b24f5081446` |
| m2x3serp | `cac21ff6cb8653bbd8beb386d7078bbd0a20f956091ad23f73d7112a3029ad5e` | `c40fbbcf2a8e2bb479ad3fd19be6a2f3e27d0b61d77843e5d71a204355b250f9` |
| m2split | `e6ecab6005d0a406493896ecf7f4a2d19e2e9bb8ffb2222562133f42a463f273` | `943bc1ed79b1cd844ae7b8a646a83dd7d4f9332de3550181f3a5d46343945289` |
| m2xibsilver | `e9d614381d51fcd788f6ec8d208048154430fa8563fd2f7a52d840ed9429e10e` | `cbe7ab98ee68feffea505bb4ed8a505ff1faffb093766489ed0af6b3507c24e6` |
| m2x3starfl | `13850bcc2d6b4faab415128004f0e488f35f27481a88ce7ef52e31d32201417b` | `7dc2e7d807a50d763c4f32d10fe2c4bdd9e949b40edd2eec155e56bb2893d754` |
| m2xibtopaz | `99b381c030934d09641f9baa5c451168c239ccc2ed828a483b902a3bafa2b60e` | `60bc0495e24ea1524909ca8723c6896319c8b8f17b5cc521194ea48e717d1b57` |
| m2x3veil | `c93e0a635ee07d40e12760b4eebddf1f89db65933c511f15547fb62ebe175383` | `a1b75364a9b966d4b924995d3de85905dc9fbcc12ea94c3fb9705d8b6fcb7938` |
| m2xhighway | `448bb23e3787be24805b975dd2c943bdc3f846bb13ba0aade3ac3cb0f2198d46` | `b6cb3453f2c38d76306a9206fc7853b16417a9b1af39dfb785072d01aa650e97` |
| m2v2lead (missing; refusal) | `d32215c1fb985e258750b94430c57e9308fe433ec75a58f8d327b8c943166473` | `d32215c1fb985e258750b94430c57e9308fe433ec75a58f8d327b8c943166473` |
| m2xbrawlv2 | `0a6871f6a3ce66cd4adf1347c8a5ba230d69a89a08692b7dd4e481f3e3b10115` | `d61c38838adb53a1993c4cd7f52daa04f9ca6bf7494b659730aafbd04996b7db` |
