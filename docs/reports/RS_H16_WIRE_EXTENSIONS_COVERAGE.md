# RS-H16 — Rust server port: the 21 port-only wire extensions and the 157-ID coverage join

Started: **2026-12-07T02:12:08Z** (`date`; this report file created immediately after the brief
read, and kept current). Finished: **2026-12-07T04:13:30Z** (`date -u`, after the final ledger/
glossary/changes verification; the gate re-runs after the last code edit are quoted below).
Base: master **13225cb4**. Oracle C# SHA: **85ec8623** (`tools/rs-oracle/manifest/manifest.json`).

Runs on **lane-mac** (pi, local Qwen4 model). Time cap 5 h (used ≈ 2 h). In parallel: codex
owns RS-H29 (`src/.../{net,transport}*`), hermes owns RS-H30 (`src/.../net/ws*`) — neither lane's
files were touched. Nothing committed, pushed or stashed — every change is in the working tree of
this worktree. Rust 1.95.0, `CARGO_HOME=<worktree>/.scratch/cargo-home`, workspace tests with
`TMPDIR=/tmp` (the pre-existing `catalog_tables::plans-collation-directory` failure note in the
brief; the test is not edited — it is green with `TMPDIR=/tmp` here).

Sources read: `AGENTS.md`; `GLOSSARY.md` (Rust server port); `docs/plans/RUST_SERVER_PLAN.md`
§4–§6; `docs/plans/rust-server/hermes-task-sequence.md` §B intro and row RS-H16;
`docs/reports/RS_H08_PACKET_SCHEMA.md` … `RS_H15_WIRE_IDS_167_200.md` and their code
(`src/Allegiance.Server.Rust/src/wire/*`, `tools/rs-oracle/schema/`, `tools/rs-oracle/runner/`);
`docs/plans/rust-server/ledger/{wire.csv,wire-accounting.csv}`; the 21 C# codecs in
`src/Allegiance.Core/Wire/` (every field, refusal text and record stride cited below) plus
`GunfireBatch.cs`'s expansion and `Server.GunfireBatch.cs`/`Server.Showcase.cs`/`Server.Dispatch.cs`
(the batch emission and the 994 finale-epoch consumption).

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. Extension declarations (`wire/extensions.rs`) | done | all 21 port-only ids declared: 10 plain `schema!` fixed declarations (206/207/208/213/215/216/217/220/853/991), `schema_record!` records for the three var-item payloads (32 B `MissileStateRecord`, 46 B `SideRosterRecord`, 50 B `LastBaseTargetRecord`), and hand-written yokes where the engine cannot express the shape — 204/214 (own `needs N bytes` refusal texts), 218 (strict length + combined header refusal), 205 (ib-ignored var blob with the exact `WireReader` refusals), 211 (pre-P864b 6-byte-header sniff), 221 (`GunfireBatch` tagged ordered records **with the ordered batch expansion** to the individual 12/213 message fields), 992/996 (Brotli+JSON envelope + borrowed-payload yokes — no dependency, no allocation), 993/994 (combined refusals; 994 carries the 16-byte **finale epoch** byte-exact plus the `Epoch.ToString("N")` view the server compares), 995 (three-distinct-message payload refusals); `wire_alloc_extensions` proves 0 heap allocations over 1,000 iterations of every family decode+encode; `cargo clippy -D warnings` clean | 02:27Z | 02:52Z |
| 2. Per-ID oracle sheet (`Extensions.cs`) | done | `tools/rs-oracle/schema/Extensions.cs` (new section, wired additively into `Program.cs`/csproj) → `corpus/schema-corpus.json` §`extensions`: 21 catalog rows, 21 message rows, **107 decode rows** (29 accept, 77 `System.ArgumentException`, 1 `System.ArgumentOutOfRangeException` — the 205 cb-overrun `WireReader` refusal, mirrored by the new additive `SchemaError::ArgumentOutOfRangeMessage` variant), every row the shipped codec's class+message+values+re-encoded SHA; the **legacy 12 ↔ 213 equivalence**: 4 rows showing a GUNFIRE_BATCH expands to exactly the individual PROJECTILE_INSTANCE (12)/PROJECTILE_HULL_HIT (213) message fields — exact for the identity fields, within the C# `PositionError`/`VelocityError` constants for the quantized vectors, in both the compact (tag 0/1/3) and full-vector (tag 2/4) forms — and `wire_extensions.rs` proves Rust reproduces all four; `python3 tools/rs-oracle/schema/check.py` → `schema corpus clean: 4 file(s) match the shipped C# oracle` | 02:52Z | 03:07Z |
| 3. Real traffic incl. combat | done | new `v1/combat.json` (+ `v1/combat-serial.json`) and the additive `ConfigScript.Combat` (ready-up → undock → admin relocate → AllWeapons sweep-fire; §3 states exactly how combat was produced); two 1,500-tick record runs captured with `--capture-s2c --s2c-range 12-996`; extracted with the new additive `--range` flag into `fixtures/wire-extensions-combat-frames.json` (449,123 B, **2,169 distinct frames**, fmids 12/77/105/206/208/211/213/214/215/216/218/220/221/991/995/996, all s2c — the inbound tape carries fmids 1/23/24/39/45/48 only); `wire_extensions::real_combat_traffic_decodes_and_reencodes_identically` decodes every frame and re-encodes to identical bytes; **every unreached id and why is listed in §3** | 03:07Z | 03:45Z |
| 4. Coverage join | done | plan written into this report **before any code** (§ below); `tools/rs-oracle/schema/coverage.py` generates `docs/plans/rust-server/ledger/wire-coverage.csv` (157 rows: declaration path scanned from the Rust `CATALOG`s, corpus section + row count, real-traffic frames by direction from all recordings, negative-control presence, inactive flag, producers); `wire_coverage.rs` asserts every active id has a declaration + corpus rows, **no inactive id has a producer**, the CSV equals the script regeneration (drift fails), and the coverage-join control (`--remove-declaration 204` → the output names id 204) fires | 03:45Z | 04:06Z |
| 5. Accounting sheet | done | `docs/plans/rust-server/ledger/wire-accounting.csv`: the 21 extension rows `pending H10+` → `schema-proved` with declaration + corpus-row evidence (existing vocabulary only; LF only; 157 rows parse: **149 schema-proved / 8 frame-only / 0 pending** — no `pending H10+` remains) | 03:47Z | 03:58Z |
| 6. Negative controls | done | per extension family one flipped field byte (21, named by `schema::describe_difference` at the exact field/offset — the var-item families through the field-table overlay, the RS-H14/H15 precedent) and one truncated tail (21, refusing with the sheet's C# class+message): `wire_extensions::negative_controls_name_the_flipped_field_and_offset`; plus the coverage-join control (item 4) | 02:52Z | 04:06Z |
| 7. Performance note | done | `cargo run --release --example extensions_bench -- 1000000` and `schema-oracle --bench 200000` (Release): GUNFIRE_BATCH + the four most frequent extensions of the combat recording (206/208/218/220 — the owner-only per-tick channels, 4,488 distinct frames each) in §7; Rust 0 heap allocations (`wire_alloc_extensions`) | 03:48Z | 03:56Z |
| 8. Ledger and glossary | done | `GLOSSARY.md` RS-H16 bullet (`python3 tools/check-glossary-links.py` → `GLOSSARY.md link check OK (1566 distinct paths checked)`); 8 `changes.csv` rows with **`PENDING` in the commit column** (the classifier audit row with task owner **RS-H16** + 7 owner-RS-H16 contract rows); every row parses to the header's 11 columns; `classify_changes.py --check` → `outstanding=181 older-than=0` | 04:00Z | 04:05Z |

No C# production file changed (`src/Allegiance.Server/`, `src/Allegiance.Core/`, clients untouched
— only `tools/rs-oracle/{schema,runner}` tooling, Rust/tests/docs), so no C# class tests or
fast-tier run were owed (the RS-H12/RS-H14/RS-H15 precedent); the light gate still ran (below).
`src/.../{net,transport,data,world,tick}*`, `tools/rs-igc-oracle/` and the other lanes' ownership
were not touched. Shared files edited additively only: `wire.rs` (one module line + doc sentence),
`schema.rs` (one new `SchemaError` variant + its two match arms — the `WireReader` custom-message
refusals), `Cargo.toml` (three own `[[test]]` blocks), `tools/rs-oracle/schema/Program.cs` (new
section/sources/bench call), `schema-oracle.csproj` (one `Compile`), `extract_server_frames.py`
(additive `--range` flag), `runner/ConfigBoot.cs` (enum member + switch case + new methods + one
new `Pilot` property), `runner/Program.cs` (one new script-map entry), `wire-accounting.csv` (the
21 extension rows only), `GLOSSARY.md` (new bullet), `changes.csv` (appended rows). `Cargo.lock`
unchanged (no new dependency).

## What changed

New production module:

- `src/Allegiance.Server.Rust/src/wire/extensions.rs` — every declaration of the 21 extension
  ids, the `CATALOG` row table (id / name / direction / inactive / size / C# citation) and the
  hand-written yokes listed in §1. `#![forbid(unsafe_code)]` unchanged.

Tests, oracle, benchmark, tooling, docs:

- `tests/Allegiance.Server.Rust.Tests/wire_extensions.rs` (5 tests: sheet/catalog/layout, every
  row, negative controls, gunfire expansion/equivalence, real-combat replay),
  `wire_alloc_extensions.rs` (1 test, own counting-allocator binary),
  `wire_coverage.rs` (3 tests: invariants, drift, coverage-join control),
  `src/Allegiance.Server.Rust/Cargo.toml` (three `[[test]]` targets, only mine),
  `src/Allegiance.Server.Rust/examples/extensions_bench.rs` (offline benchmark; never starts a
  backend).
- `tests/Allegiance.Server.Rust.Tests/fixtures/wire-extensions-combat-frames.json` (449,123 B,
  real server-outbound frames + tape/sidecar provenance; SHA-256
  `d761447a081ce5de2902acc6e8e4cf815457160b04830bfe3e59c71ac4cb8167`).
- `tools/rs-oracle/schema/` — `Extensions.cs` (new, sheet + five-message bench), `Program.cs`
  (section wiring + 21 more hashed C# inputs + bench call), `schema-oracle.csproj` (one
  `Compile`), `coverage.py` (new, the coverage join), `extract_server_frames.py` (additive
  `--range`), `corpus/` regenerated (schema-corpus.json SHA-256
  `83d6aa719f536784de1f69bca74cbf49daa02f602ff37023cd88b3140d1037a6`).
- `tools/rs-oracle/runner/` — `ConfigBoot.cs` (`ConfigScript.Combat` + the situation),
  `Program.cs` (`--script combat`), `v1/combat.json`, `v1/combat-serial.json`.
- `docs/plans/rust-server/ledger/{wire-accounting.csv,wire-coverage.csv,changes.csv}`,
  `GLOSSARY.md`, this report.

## 1. Declarations

All 21 ids are `wire.csv` `origin = port-only` rows (`owning_rs_h = RS-H16`); none has a native
`DEFINE_FEDMSG` counterpart, so the C# codec in `src/Allegiance.Core/Wire/` is the only spec and
each declaration reproduces its codec's exact refusal texts (they differ per codec — some say
`needs >= N bytes`, some `needs N bytes`, some combine fmid+cbmsg into one message).

| id | message | declaration | shape / note |
| --- | --- | --- | --- |
| 204 | MISSILE_LOCK_UPDATE | `MissileLockUpdate` (yoke) | 35 B fixed: owner, target (`NA` = -1 when absent), div-240 lock percent, packed target-type/ready byte, target position, 13-byte NUL-padded name; own `needs 35 bytes` text; the no-target legacy form is a sheet row |
| 205 | MISSILE_UPDATE | `MissileUpdate` + `MissileStateRecord` (32 B) | **hand-written**: 8 B fixed + var blob of 32-byte records; C# **ignores `ib`** (`MissileUpdate.cs:159-171`) — reproduced (a shifted `ib` still decodes; the sheet pins it); the stride refusal and the exact `WireReader` `reader past end`/`reader advanced past end` refusals are mirrored by the new additive `SchemaError::ArgumentOutOfRangeMessage` variant |
| 206 | OWN_SHIP_MINING_UPDATE | `schema!` | 8 B (`cluster_id`, `asteroid_id`; `NA`/`NA` when not mining) |
| 207 | EXPLOSION_EVENT | `schema!` | 40 B (type, sector+pad, scale, two Vectors — natural-4 alignment) |
| 208 | MISSILE_TRACK_WARNING_UPDATE | `schema!` | 6 B (armed byte + div-240 best lock) |
| 211 | SIDE_ROSTER | `SideRoster` + `SideRosterRecord` (46 B) | **hand-written**: 8-byte P864b header + 46-byte records; the decoder sniffs the pre-P864b 6-byte-header format by exact length (`SideRoster.cs:96-131`); an old capture re-encodes in the new format (the sheet records the round-trip flag) |
| 213 | PROJECTILE_HULL_HIT | `schema!` | 44 B (target/cluster, shield flag + 3 pads, radius, impact point, normal, P539b source id + pad) |
| 214 | CLUSTER_WARNING_UPDATE | `ClusterWarningUpdate` (yoke) | 10 B; own `needs 10 bytes` text |
| 215 | QUEUED_COMMAND_UPDATE | `schema!` | 12 B (command/target type/id/sender) |
| 216 | COLLISION_EVENT | `schema!` | 32 B (two party ids — `NA` for a rock/station — sector+pad, two jiggles, impact point) |
| 217 | VICTIM_DAMAGED | `schema!` | 12 B (attacker id + pad + damage; victim-only unicast) |
| 218 | SHIP_WARNING_UPDATE | `ShipWarningUpdate` (yoke) | 8 B; strict exact-length refusal (`needs 8 bytes`, firing for short **and** long buffers) + one combined header message |
| 220 | OWN_SHIP_CLOAK_UPDATE | `schema!` | 8 B (the `GetCloaking()` visible fraction) |
| 221 | GUNFIRE_BATCH | `GunfireBatch` (yoke) | 16 B header + tagged records (sizes 33/36/47/25/36 by tag); header/version/count/tag/trailing/shield refusals verbatim; **the ordered batch expansion**: `records()` yields exactly the individual PROJECTILE_INSTANCE (12)/PROJECTILE_HULL_HIT (213) message fields in wire order — the octahedral direction fold/unfold, the 24-bit sign-extended fixed point and the `Normalize` zero/one-length branches all mirror `GunfireBatch.cs:141-186` |
| 853 | MINE_STRENGTH | `schema!` | 12 B (sector, mine id, strength fraction) |
| 991 | TIMESCALE_UPDATE | `schema!` | 8 B (scale × 1000 as uint) |
| 992 | RESEARCH_BRIEFING | `ResearchBriefing` (yoke) | 4 B header + one Brotli+JSON blob. The engine cannot express "decompress and parse JSON" allocation-free without a new dependency (forbidden: `Cargo.toml` takes only my `[[test]]` blocks), so the yoke proves the envelope refusals and re-emits the identical bytes, handing the compressed payload back **borrowed**; the C# decode values stay C#-only (documented boundary, §2) |
| 993 | RESEARCH_PRODUCTION | `ResearchProduction` (yoke) | 12 B; header read first, then one combined refusal (`ResearchProduction.cs:28-31`) |
| 994 | SHOWCASE_FINALE_REQUEST | `ShowcaseFinaleRequest` (yoke) | 22 B; the **finale epoch**: the 16-byte `Guid` carried byte-exact (`Guid.TryWriteBytes` order) plus `epoch_n()` — the `Epoch.ToString("N")` spelling `ArmResearchFinale` compares against the mission's research epoch (`Server.Showcase.cs:34`) |
| 995 | LAST_BASE_NOTICE | `LastBaseNotice` + `LastBaseTargetRecord` (50 B) | **hand-written**: 10-byte header + ≤6 50-byte records; the three distinct refusals (`Invalid last base notice` / `…payload` / `…coordinates`) verbatim; the name reservation is 32 bytes (the encoder writes 31 — the layout proof caught the difference) |
| 996 | MISSION_BRIEFING_INFO | `MissionBriefingInfo` (yoke) | as 992, own combined header message |

Every fixed region is declared byte-explicitly (padding included) and `layout_covers` proves it in
the module unit test and the integration test (992/996 excepted: their field table names the
envelope **plus** the borrowed blob for diagnostics, so the fixed region is only the 4-byte header
— the payload identity is proved by the row test instead). Allocation-free: `wire_alloc_extensions`
(0 heap allocations over 1,000 iterations of every family decode+encode, counter sensitised with a
plain `Vec` probe first; the var-item record views are lazy iterators).

Run output (item 1):

```
$ cargo build --locked                                   # after the declarations
    Finished `dev` profile [unoptimized + debuginfo] target(s) in 3.47s
$ cargo test --locked --lib                              # the module's own layout/catalog tests
test wire::extensions::tests::catalog_covers_the_wire_csv_rows_for_the_extensions ... ok
test wire::extensions::tests::every_declared_fixed_region_covers_itself_exactly_once ... ok
test result: ok. 18 passed; 0 failed
```

## 2. Per-ID oracle sheet

`schema-corpus.json` §`extensions` (generated only by the shipped C# codecs; corpus SHA-256
`83d6aa719f536784de1f69bca74cbf49daa02f602ff37023cd88b3140d1037a6`):

- `catalog` — 21 rows (id, message, direction, inactive; none inactive — every extension has a
  live C# producer/consumer).
- `messages` — 21 typical literal bytes + SHA-256 per id.
- `decode` — **107 rows**: per id `typical`, `truncated`, `wrong-fmid`, `wrong-cbmsg` (84), plus
  the family extras — 204 no-target legacy; 205 empty / bad-stride / **bad-var-ib-ignored** (the
  C# decoder ignores `ib`; the row pins that) / **bad-var-cb-overrun** (the one
  `ArgumentOutOfRangeException` row — `reader past end: need 52, have 48 (Parameter 'n')`, the
  exact `WireReader` message Rust mirrors) / max (2047 records); 211 old-format / bad-count /
  negative-count / max (1424 records); 218 too-long (the strict check fires both ways); 221
  bad-version / bad-reserved / zero-count / unknown-tag / trailing / truncated-record / bad-shield /
  max (1394 records); 995 bad-count / bad-remaining / bad-coordinates / max (6 targets).
- Outcomes: **29 accept, 77 `System.ArgumentException`, 1
  `System.ArgumentOutOfRangeException`** — every class+message the shipped decoder raises,
  compared literally by the Rust test.
- `equivalence` — the **legacy 12 ↔ 213 equivalence**, as C# defines it: a GUNFIRE_BATCH expands
  to exactly the individual PROJECTILE_INSTANCE (12)/PROJECTILE_HULL_HIT (213) message fields
  (`GunfireBatch.cs:141-186`; the P994 live comparison
  `P994GunfireBatchLiveTests.Off_seeded_wire_is_pinned_and_serial_equals_parallel_and_batch_expansion`):
  exact for `TimeCreate`/`LauncherId`/`ProjectileTypeId`/`LauncherType`/`Lifespan` and the hit's
  `(SourceId, TargetId, ClusterId, AbsorbedByShield, Radius)`, within the C# error constants
  (`VelocityError = 1/512`, `PositionError = 1/128`) for the quantized vectors — in both the
  compact (tag 0/1/3) and full-vector (tag 2/4) forms. Four rows; all four `equivalent: true`;
  `wire_extensions::gunfire_batch_expansion_matches_the_csharp_equivalence` re-runs the same
  comparisons against the Rust decoders (Rust equals C# outcome and value for value).

Documented boundaries (also in the test module doc): 992/996 rows compare the envelope outcome and
the Rust payload identity re-emission — the C# decode values (JSON fields) stay C#-only because the
Rust yoke carries the Brotli payload borrowed (no dependency); 221's C# *batch encoder* re-quantizes
on re-encode, so the row records the C# re-encoded SHA for the record while the Rust side proves the
outcome + ordered expansion (every accepted 221 row's decode→encode is byte-identical in C# — the
quantization is idempotent — so the identity re-encode still matches the recorded SHA).

Run output (item 2):

```
$ python3 tools/rs-oracle/schema/check.py --write   # 03:06Z, after the sheet wiring
schema corpus: 3 messages, 14 decode rows, 11 packet rows, 103 EXPORT(26) rows, ...
wrote 4 file(s) to tools/rs-oracle/schema/corpus
$ python3 tools/rs-oracle/schema/check.py            # verify, after the last C# edit
schema corpus clean: 4 file(s) match the shipped C# oracle
$ cargo test --locked --test wire_extensions
test every_sheet_row_matches_the_csharp_outcome ... ok   (107 rows: 29 accept + 78 refusals)
test gunfire_batch_expansion_matches_the_csharp_equivalence ... ok   (4 rows, all equivalent)
```

## 3. Real traffic, including combat

**How combat was produced** (the brief requires the exact recipe): a new `ConfigScript.Combat` in
the RS-H05b recorder drives **genuine wire inputs only** — nothing is written into the world by the
harness:

1. every seated pilot sends `FM_C_PLAYER_READY` (the debugMode=false mission waits for ready-up
   auto-start);
2. at `STAGE_STARTED` each pilot sends the pure-undock announce `FM_C_DOCKED(48)` (StationID NA) —
   a spawned ship sits docked at its home station and the control path drops a docked ship's
   `FM_C_SHIP_UPDATE(24)` (P518, `FedSrv.CPP:4857`);
3. 10 ticks later pilot 1 admin-relocates into pilot 0's sector (the same genuine admin chat line
   the CrossSector script uses, aimed 25 units off pilot 0's live position);
4. every tick each pilot sends `FM_C_SHIP_UPDATE(24)` with `AllWeapons | SelectedWeaponOne` held
   and a slow alternating yaw sweep (the server resolves the fire from the real control/state path —
   `Weapon.cs:429-434` reads the `AllWeapons` bit — and the spawn's own `MountCombatWeapon` arms
   each ship with the cheapest core weapon, `PE Gat Gun 3`); the cloak bit toggles on a 40-tick
   cadence;
5. every 80 ticks pilot 0 sends a legal same-side **command chat** (`FM_CS_CHATMESSAGE(23)` with
   `CommandID = CidAttack`, target = pilot 2's ship) — the server's P457 relay queues it on the
   same-side real-player recipient and unicasts `QUEUED_COMMAND_UPDATE(215)` (the 15 s auto-reject
   then unicasts the `CidNone` clear).

The spawn path matters: `liveSettings.debugMode = true` (the earlier V1 configs) wires the debug
arena's hull-mix `ShipSpawner`, which leaves ships **unarmed**; `combat.json`/`combat-serial.json`
therefore run `debugMode = false`, so spawns go through the normal `SpawnDefaultShip` →
`MountCombatWeapon` path (`Server.cs:1300`). `combat-serial.json` additionally sets
`broadcast.gunfireBatch = false`, so the same combat emits the **individual**
`PROJECTILE_INSTANCE`(12)/`PROJECTILE_HULL_HIT`(213) frames instead of only the batched form.

Two record runs (same seed/script, batched + serial):

```
$ ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork dotnet exec bin/Debug/net10.0/rs-oracle-runner.dll \
      record --config v1/combat.json --seed 74004 --script combat \
      --tape .scratch/tapes/combat-batch.alj --ticks 1500 \
      --capture-s2c --s2c-range 12-996
RECORDED 1500 9254265 {"ticks":1500,"tapeBytes":9254265,"arrivals":3616,"joins":3,"leaves":3,
 "drainedReceives":3610,...,"sectorTransfers":0,"rotations":0}
$ ... record --config v1/combat-serial.json ... --tape .scratch/tapes/combat-serial.alj ...
RECORDED 1500 9254265 {...}
```

The capture side's `CaptureSendFrame` hook sits on the **existing P603 `_testSendCapture` seam**
(`Server.cs:364`; the runner already holds the `Allegiance.Server` `InternalsVisibleTo` — no
production code changed). Extraction with the new additive `--range` flag (repeatable; the single
`--lo`/`--hi` pair stays the default), merging both tapes:

```
$ python3 tools/rs-oracle/schema/extract_server_frames.py .scratch/tapes/combat-batch.alj \
      tests/Allegiance.Server.Rust.Tests/fixtures/wire-extensions-combat-frames.json \
      --config tools/rs-oracle/runner/v1/combat.json --seed 74004 --script combat \
      --fixture-schema rs-h16-server-frames/1 \
      --range 12-12 --range 77-77 --range 105-105 --range 204-221 --range 853-853 --range 991-996 \
      --also .scratch/tapes/combat-serial.alj
2169 distinct frames: [('s2c', 12), ('s2c', 77), ('s2c', 105), ('s2c', 206), ('s2c', 208),
 ('s2c', 211), ('s2c', 213), ('s2c', 214), ('s2c', 215), ('s2c', 216), ('s2c', 218),
 ('s2c', 220), ('s2c', 221), ('s2c', 991), ('s2c', 995), ('s2c', 996)]
```

The fixture carries provenance (both tapes' journal headers, config digests, tape SHA-256s, seed/
script, ranges) — the 9.2 MB tapes stay outside the repo (`.scratch/`). The inbound tape carries
fmids {1:3, 23:16, 24:3582, 39:3, 45:3, 48:3} — **no fmid in the captured ranges** (the bots' wire
inputs are LOGONREQ/POSITIONREQ/SHIP_UPDATE/CHATMESSAGE/DOCKED), so the fixture is server→client
only; the client→server extensions (994) are proved by the oracle sheet instead.

Test: `wire_extensions::real_combat_traffic_decodes_and_reencodes_identically` decodes all 2,169
frames with their Rust declarations (12 via the RS-H10 `ProjectileInstance`, 77/105 via the RS-H13
`Eject`/`KillShip`, the rest via `extensions.rs`; 221/992/996 verbatim) and re-encodes each to the
identical bytes.

**Ids the recordings cannot reach** (with the reason):

| id | reason |
| --- | --- |
| 204 MISSILE_LOCK_UPDATE, 205 MISSILE_UPDATE, 208's tracked=true state | need a mounted `ET_Magazine` launcher: the spawn's `MountCombatWeapon` arms guns only, `Ship.TryFireMissile` refuses an unmounted launcher, and the bots never buy a loadout (a purchase needs a docked station, funds and the station's stock — not scripted); with no missile in flight there is no lock, no 205 stream and no tracking missile (208 fires, but only the `tracked=false` disarm form) |
| 207 EXPLOSION_EVENT | no explosion event fired in the recording: the kills that occurred were ship×asteroid **collision** pod-deaths (`[kill] … podded by none via collision`), which by design do not emit 207/217 (the death-blast seam is the damage-kill path, `Server.Combat.cs:2062`); the 207 call sites (missile/mine/station/ship destruction) never occurred |
| 217 VICTIM_DAMAGED | needs hull/shield damage to a ship from a ship-launched round: in the recording **no round ever connected with a ship** — all 55 batched hull-hit records (and the 55 serial 213 frames) struck rocks/stations (`target_id = NA`); the ships' own wingman-combat leg holds the standoff throttle whatever the wire commands say, so the sweep-fire never intersected an enemy hull in 1,500 ticks |
| 853 MINE_STRENGTH | no mine was laid or struck (no mine launcher on the spawn hull) |
| 992 RESEARCH_BRIEFING, 993 RESEARCH_PRODUCTION | research-showcase mode only: the fixed V1 configs are not research showcases (`TechMode != "research"`), so neither emission site runs (`Server.TeamCiv.cs:265`, `Server.Research.cs:114`) |
| 994 SHOWCASE_FINALE_REQUEST | client→server: the in-repo bot has no send method for it and `Bot.Send` is private — `src/Allegiance.Bot/` is client code this session must not edit; proved by the oracle sheet (4 rows incl. the epoch) |
| 70–112 (except 77/105) | 70/82/87 FIRE_MISSILE/FIRE_EXPENDABLE: no magazine/dispenser mounted (same reason as 204); 83/84/85/86 MISSILE/MINE/PROBE/ASTEROID_DESTROYED: none of those object kinds was destroyed; 109 CREATE_CHAFF: no chaff; 110/111 MISSILE_SPOOFED/END_SPOOFING: no missiles; the rest of the range is not combat-driven |
| 12 in the batched run | by design: with `broadcast.gunfireBatch` on (the default) the individual 12/213 frames are substituted by batch tokens — the serial run carries them (2,044 × 12, 55 × 213) |

Run output (item 3):

```
$ cargo test --locked --test wire_extensions real_combat
test real_combat_traffic_decodes_and_reencodes_identically ... ok   (2169 frames)
```

## 4. Coverage join

The plan was written into this report **before any code**: this file was created at 02:12:08Z with
the plan section in place (first update 02:15Z, before `extensions.rs` existed), and the plan is
preserved here: one row
per `wire.csv` id (157 rows — the 21 extensions are the `owning_rs_h = RS-H16` rows inside the same
crosswalk), columns `id, message, direction, inactive, rust_declaration, corpus_section,
corpus_rows, frames_s2c, frames_c2s, negative_control, producers`.

- `rust_declaration` is **scanned** from the Rust `CATALOG` rows (`CatalogEntry { id: N, … }` in
  `src/Allegiance.Server.Rust/src/wire/*.rs`); 176 resolves to the RS-H09 `compact.rs` declaration
  its catalog row names, 26 (EXPORT) to `export.rs` (declared outside any CATALOG).
- `corpus_section`/`corpus_rows`: decode rows per id across the six sections, the 103 EXPORT(26)
  subtype rows for 26, the compact message rows for 78/176 and the RS-H08 proof rows for 9/35/76.
- `frames_s2c`/`frames_c2s`: distinct captured frames per `(direction, fmid)` from **every**
  `fixtures/wire-*-frames*.json` (the five earlier recordings + the new combat fixture).
- `negative_control`: `flipped-byte` is scanned from the per-sheet negative-control tests' `flips`
  tables (all six `wire_ids_*.rs` + `wire_extensions.rs`), `truncated` from the sheets'
  `-truncated` rows.
- `producers`: `wire.csv` `server_sites` (C# server send sites) merged with Rust encoder callers
  outside tests (scanned; none at the baseline — the Rust server has no handlers yet).

Invariants asserted by `wire_coverage.rs` (and enforced by the script itself):

1. every **active** id has a `rust_declaration` (the file exists) and ≥1 corpus row;
2. **no inactive id has a producer** — the 9 `baseline_status = inactive` rows (27/31/36/107/117/
   122/131/180/193) all carry `producers = none` (no C# server send site in `wire.csv`, no Rust
   encoder caller);
3. the committed CSV equals the script's regeneration byte for byte (drift ⇒ the `--check` test
   fails);
4. **coverage-join negative control**: `coverage.py --remove-declaration 204` simulates a deleted
   catalog row and the output must **name id 204** and fail — `wire_coverage.rs` shells it.

Run output (item 4):

```
$ python3 tools/rs-oracle/schema/coverage.py
wrote docs/plans/rust-server/ledger/wire-coverage.csv (157 rows)
$ python3 tools/rs-oracle/schema/coverage.py --check
wire-coverage.csv clean (157 rows)
$ python3 tools/rs-oracle/schema/coverage.py --remove-declaration 204
coverage problems:
  id 204: active without a Rust declaration
  id 204: declaration removed (control)
$ cargo test --locked --test wire_coverage
test result: ok. 3 passed; 0 failed
```

## 5. Accounting sheet

`docs/plans/rust-server/ledger/wire-accounting.csv` (157 rows, LF only):

```
$ python3 - <<'PY'
import csv, collections
rows = list(csv.DictReader(open("docs/plans/rust-server/ledger/wire-accounting.csv")))
print(len(rows), collections.Counter(r["rs_h08_status"] for r in rows))
print("pending left:", sum(1 for r in rows if r["rs_h08_status"] == "pending H10+"))
PY
157 Counter({'schema-proved': 149, 'frame-only': 8})
pending left: 0
```

- The 21 extension rows `pending H10+` → `schema-proved` with the declaration path + corpus row
  count + family-extra evidence (existing status vocabulary only; 213's evidence names the 12↔213
  equivalence rows and the combat recording; 221's names the recording).
- The 8 `frame-only` rows (27/36/107/117/122/131/180/193) are untouched — declared shapes without
  a C# codec, dead in native (the RS-H14/H15 rule).
- `git diff --stat`: 21 insertions / 21 deletions — exactly the 21 extension rows.

## 6. Negative controls

Twenty-one flipped field bytes, one per extension family, each named by the production diagnostic
(`describe_difference` on the declared field table; the var-item families name their record fields
through the field-table overlay — the RS-H14/H15 precedent):

```
id 204  MISSILE_LOCK_UPDATE       ship_id             @4    bit0
id 205  MISSILE_UPDATE            missile_id          @8    bit0   (first record, overlay)
id 206  OWN_SHIP_MINING_UPDATE    cluster_id          @4    bit0
id 207  EXPLOSION_EVENT           blast_type          @4    bit0
id 208  MISSILE_TRACK_WARNING     tracked             @4    bit0
id 211  SIDE_ROSTER               side_id             @8    bit0   (first record, overlay)
id 213  PROJECTILE_HULL_HIT       target_id           @4    bit0
id 214  CLUSTER_WARNING_UPDATE    sector_id           @4    bit0
id 215  QUEUED_COMMAND_UPDATE     command_id          @4    bit0
id 216  COLLISION_EVENT           party1_id           @4    bit0
id 217  VICTIM_DAMAGED            attacker_id         @4    bit0
id 218  SHIP_WARNING_UPDATE       ship_id             @4    bit0
id 220  OWN_SHIP_CLOAK_UPDATE     cloaking            @4    bit0
id 221  GUNFIRE_BATCH             projectile_type_id  @17   bit0   (first record, overlay)
id 853  MINE_STRENGTH             cluster_id          @4    bit0
id 991  TIMESCALE_UPDATE          scale_x1000         @4    bit0
id 992  RESEARCH_BRIEFING         payload_brotli      @4    bit0
id 993  RESEARCH_PRODUCTION       side_id             @4    bit0
id 994  SHOWCASE_FINALE_REQUEST   epoch               @4    bit0
id 995  LAST_BASE_NOTICE          side_id             @10   bit0   (first record, overlay)
id 996  MISSION_BRIEFING_INFO     payload_brotli      @4    bit0
```

Each flip still decodes, differs at exactly that (field, offset) by `describe_difference`, and the
decode→encode of the altered bytes names the same field again. Twenty-one truncated tails (every
family) refuse with the sheet's C# class+message. The coverage-join control (item 4) completes the
set: delete one declaration in a scratch view → the coverage test names the id.

Run output (item 6):

```
$ cargo test --locked --test wire_extensions negative_controls
test negative_controls_name_the_flipped_field_and_offset ... ok
```

## 7. Performance note

Rust: `cargo run --release --example extensions_bench -- 1000000` (thin LTO, 1 CGU). C#:
`schema-oracle --bench 200000`, Release build. Same host, one run each. The measured extensions are
GUNFIRE_BATCH plus the four most frequent of the combat recording — the owner-only per-tick
channels at 4,488 distinct frames each (206/208/218/220, tied; all four make the cut on id order);
221 follows at 1,513 (batched run) / the serial run's 2,044 × 12 + 55 × 213 individual frames.

| message | size | Rust encode | Rust decode | Rust alloc | C# encode | C# decode | C# alloc (enc/dec) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| GUNFIRE_BATCH (221) | 74 B | 3.6 ns | 46.8 ns | 0 | 295.7 ns | 335.4 ns | 440 / 200 B |
| OWN_SHIP_MINING_UPDATE (206) | 8 B | 2.8 ns | 5.3 ns | 0 | 17.8 ns | 17.2 ns | 56 / 24 B |
| MISSILE_TRACK_WARNING (208) | 6 B | 1.4 ns | 1.5 ns | 0 | 21.5 ns | 16.8 ns | 56 / 24 B |
| SHIP_WARNING_UPDATE (218) | 8 B | 0.3 ns | 0.4 ns | 0 | 16.9 ns | 16.9 ns | 56 / 24 B |
| OWN_SHIP_CLOAK_UPDATE (220) | 8 B | 3.0 ns | 3.0 ns | 0 | 17.8 ns | 15.1 ns | 56 / 24 B |

The Rust decode borrows the input (the var-item families' record views are lazy iterators; the
gunfire decode's 46.8 ns includes walking every record in the batch with `black_box`), so no path
allocates; `wire_alloc_extensions` proves it with a sensitised counting allocator over 1,000
iterations of every family. The C# encoders allocate their result and the C# decoders allocate the
message object graph (the record arrays, the batch's `IFedMessage[]`), as the production paths do.

## 8. Ledger and glossary

- `GLOSSARY.md` — one RS-H16 bullet naming the module, the oracle sheet, the combat fixture and
  its extractor, the tests, the coverage join and this report;
  `python3 tools/check-glossary-links.py` → `GLOSSARY.md link check OK (1566 distinct paths
  checked)`.
- `docs/plans/rust-server/ledger/changes.csv` — 8 rows with **`PENDING` in the commit column**: the
  classifier audit row (task owner **RS-H16**, per the brief — the raw classifier output below
  carries its default `RS-H01 catch-up`) plus seven owner-RS-H16 contract rows (declarations, the
  oracle sheet, the runner combat script, the fixture, the tests/measurement, the coverage join,
  the accounting close). Existing rows were not rewritten (append-only); every row parses to the
  header's 11 columns (verified with Python's `csv` module).

```
$ python3 tools/rs-oracle/classify_changes.py --from 13225cb4 --to WORKTREE --audit-clean
PENDING,no watched path changed (26 file(s) outside the watched set),none,n/a (the diff intersects
no contract path),n/a,none,RS-H01 catch-up,next review (<=2 working days),,,outstanding
$ python3 tools/rs-oracle/classify_changes.py --from 13225cb4 --to WORKTREE --audit-clean --check
outstanding=181 older-than=0 threshold_days=7
```

## Verification

All Rust commands run in `src/Allegiance.Server.Rust` with `CARGO_HOME=<worktree>/.scratch/cargo-home`
and, for the workspace runs, `TMPDIR=/tmp`.

```
$ cargo fmt --check --all                              # exit 0 (clean after `cargo fmt --all`)
$ cargo clippy --workspace --all-targets --locked -- -D warnings
    (exit 0; the new files' findings — unused helpers, needless borrows, type complexity — were
     fixed in-session)
$ TMPDIR=/tmp cargo test --workspace --locked --no-fail-fast   # 3 runs: 03:52:53 / 03:54:27 /
    # 03:56:02Z — every run: exit 0, 42 targets `test result: ok`, 186 passed / 0 failed
    # (catalog_tables green with TMPDIR=/tmp, the pre-existing ext4-plancollation note in the
    # brief; the test is not edited); wire_extensions 5 passed, wire_alloc_extensions 1 passed,
    # wire_coverage 3 passed
$ cargo test --locked --test wire_extensions           # 3× alone: 5 passed each (04:07Z)
$ cargo test --locked --test wire_alloc_extensions     # 3× alone: 1 passed each
$ cargo test --locked --test wire_coverage             # 3× alone: 3 passed each
$ cargo deny --locked check                             # cargo-deny not installed on this host
                                                       # ("error: no such command: `deny`")
```

C# / tools gate:

```
$ dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false
Build succeeded.  0 Warning(s)  0 Error(s)                        # 00:58.20
$ MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 bash tools/build-tools.sh
build-tools: all 174 tool projects built                          # includes runner + schema-oracle
$ python3 tools/rs-oracle/bundles/check.py                        # RS-H06 bundle
bundle oracle: 19 hashed payload files match; manifest and SHA256SUMS match
$ python3 tools/rs-oracle/schema/check.py                         # RS-H08…H16 corpus drift
schema corpus clean: 4 file(s) match the shipped C# oracle
$ python3 tools/check-glossary-links.py
GLOSSARY.md link check OK (1566 distinct paths checked).
```

No C# production file changed, so no C# class tests or fast-tier run were owed (the changed C#
files are oracle/runner tooling). `docker compose config` was not run: no service, store, port,
volume, env var or healthcheck changed (this session adds no app and touches no `docker/` file).

Public-repo hygiene: no secrets, personal emails, absolute home paths (checked with a
`/home/…`-prefix grep plus email/private-IP/secret patterns over every changed/added file — the
only match is a pre-existing `changes.csv` row's `v10.0.0` version string tripping the private-IP
pattern, not a row this session added), private IPs or private game data; the fixture is 449,123 B
(≤ 2 MB) and carries only in-repo relative config paths and digests. The 9.2 MB tapes and their
sidecars stay outside the repo in `.scratch/`. `scripts/publish-guard.sh` checks commits in a base..
head range; with no commits this session it has nothing to scan (its content patterns were applied
to the working-tree diff manually instead).

## Remaining deltas / notes

- Handlers/semantics/networking for the extensions are later phases; this session declares and
  proves the wire only.
- The Rust side has **no producers yet** (no handlers): the coverage join's `producers` column is
  C#-sites-only at the baseline, and the `rust_encoder_callers` scan exists so a future Rust
  producer shows up and trips the inactive-id invariant.
- 992/996 stay envelope+yoke in Rust until a session is allowed a Brotli/JSON dependency (the
  brief's `Cargo.toml` rule forbids adding one here); the C# sheet carries the decoded fields.
- The combat recording's unreached ids (204/205/207/217/853/992/993/994 and most of 70–112) are
  listed with their reasons in §3; reaching 217/207 needs a ship-vs-ship gunfire kill, which this
  seed/script did not produce (the ships' wingman-combat leg holds the standoff throttle whatever
  the wire commands say) — a later session can script it deliberately.
- `SchemaError::ArgumentOutOfRangeMessage` is the one shared-file change beyond pure additions: a
  new variant + its two match arms in `schema.rs` (additive in kind — no existing line rewritten;
  every existing construction site is untouched and compiles unchanged).
- No commits, pushes or stash; every change is in the working tree.