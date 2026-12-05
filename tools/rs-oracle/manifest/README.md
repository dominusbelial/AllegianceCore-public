# Oracle manifest — schema and invariants

`manifest.json` is the frozen, machine-readable definition of "what the C#
server is" at one oracle commit. Every later Rust session reads it to prove it
works from the same source and the same inputs; `classify_changes.py` reads it
as the watched path set.

Pinned oracle: **85ec8623** (`oracle_sha`, full commit id). The RS2 inventories
were authored one docs-only commit later (`f88420d6`, `base_plan_commit`), so
they are read at `--inventory-ref` while every source digest is read at
`--sha`. `inputs[].ref` records which ref was used.

Regenerate (deterministic; two runs on the same tree are byte-identical):

    python3 tools/rs-oracle/build_manifest.py --sha 85ec8623
    python3 tools/rs-oracle/build_manifest.py --sha 85ec8623 --scan-private   # refresh private-inputs.json

## Top-level fields

| Field | Meaning |
|---|---|
| `schema` | `rs-oracle-manifest/1`. Bump on an incompatible field change. |
| `oracle_sha` | Full commit the source digests were taken from. |
| `oracle_commit_date` / `_short` | Committer timestamps of `oracle_sha` (the only clock values in the file). |
| `base_plan_commit` | `f88420d6`, the RS2 plan commit that added the inventories. |
| `watched.areas` | One entry per watched area: pathspecs, file count, bytes, `tree_digest`. |
| `watched.files` | Sorted per-file records: `path`, `area`, `git_blob`, `sha256`, `bytes`, `lines`. |
| `watched.digest` | SHA-256 over every `path<TAB>git_blob` line, sorted by path. |
| `shipped_assets` | Every shipped file the server reads at boot: `path`, `sha256`, `bytes`, and — for the 16 inventory files — `inventory_sha256` + `inventory_match`. |
| `counts` | RS2 inventory counts recomputed from the tree: `inventory`, `recomputed`, `status`, `method`, `delta`. |
| `inputs` | The four RS2 inventory/parity input files with their `sha256` and read `ref`. |
| `private_inputs` | Mirrors `private-inputs.json`: locator + expected hash only. |
| `private_inputs_sha256` | Hash of the committed `private-inputs.json`. |
| `schema_doc`, `classifier` | Paths to this document and the changed-path classifier. |

`tree_digest` is SHA-256 of the newline-joined `path<TAB>git_blob` records in
path order — a git-object identity for the area that changes on any tracked
content, mode-independent and reproducible without checking files out.

## Watched areas (plan §1, §7)

| Area | Specs |
|---|---|
| `server` | `src/Allegiance.Server` |
| `core` | `src/Allegiance.Core` |
| `update` | `src/Allegiance.Update` |
| `lobby` | `src/Allegiance.Lobby` |
| `client_protocol_readers` | the seven `src/Allegiance.ClientCore` wire/state paths the RS2 inventory names (Flight `OwnShipSimulator.cs`, `ShipDeadReckoner.cs`; `Replay/WireRecording.cs`; `Session/ConnectionSession.cs`; State `ClientMissionCoreCache.cs`, `ClientWorld.cs`, `ClientWorld.Lobby.cs`) |
| `mcp` | `tools/allegiance-mcp` |
| `parsers` | `tools/p819-side-bias-proof/{matchups,test_matchups,summarize}.py`, `tools/ws-load-report.py`, `scripts/p605-ab.sh`, `scripts/p619c-ab.sh` |
| `deployment` | `docker-compose.yml`, `docker/`, both Dockerfiles (`src/Allegiance.Server`, `src/Allegiance.Lobby`) |
| `config_examples` | `src/Allegiance.Server/server.example*.json`, `server.lobby-example.json` |
| `data_assets` | `data/` |
| `parity` | `docs/parity/*.csv` |

A path belongs to the **first** area whose spec matches it, so the digests are
disjoint and their union is exactly the watched set.

## Shipped assets

Every tracked file under `data/`, `docker/`, the root `docker-compose.yml` and
the four `server*.example*.json` documents. The 16 files the RS2 inventory
hashes carry `inventory_sha256` and `inventory_match`; a `false` there is a
contract break, not a warning.

## Counts

`counts[]` recomputes the RS2 headline numbers from the tree:

* file/line counts of `src/Allegiance.Server` and `src/Allegiance.Core`;
* the 157-id wire union (fedmsg-wiring ids + port-only gap ids) and the 149 ids
  that have a codec;
* the 156 `public const ushort Fmid` declarations;
* the 266 writable config properties (public properties with a set accessor,
  custom setters included, in the 11 RS2 owner files);
* 35 CLI override labels / 36 sites (labels + the bootstrap `--config`);
* 48 environment names (GetEnvironmentVariable literals, `*EnvVar` constants,
  the PoolSizing `environment()` helper);
* 987 log call sites and the distinct bracketed tag literals in their windows;
* 84 inventory project-reference sites;
* 40 compose interpolation names;
* 16/16 deployment file hashes.

A `mismatch` is **reported, never fixed**: `delta` explains the difference. As
of the freeze: `environment_names` 48→50 (`ALLEGIANCE_MESHY_PACK_PATH`,
`ALLEGIANCE_SCRATCH_PATH` are read outside the inventory scan scope),
`log_tag_literals` 241→224 (different tag-literal definition), and
`server_project_reference_sites` 84→86 (`Allegiance.Bot` and the MCP project
reference the server outside the scan scope).

## Private inputs

`private-inputs.json` records the artwork corpus **by locator and expected
hash only** — no artwork bytes are copied into the repository:

* `corpus_locator.env` — `ALLEGIANCE_ARTWORK_PATH`;
* `files[]` — `ALLEGIANCE_ARTWORK_PATH/PCore001.igc`, `maps.txt`, `ranks.txt`
  with `sha256` and `bytes`;
* `maps.files[]` — every map named in `maps.txt`, resolved to `<name>.igc`;
* `cvh_corpus` — count and an aggregate SHA-256 over the sorted
  `name<TAB>sha256` records of the `.cvh` corpus.

`--scan-private` rewrites it from the corpus; the manifest then embeds it and
records its own hash. Without `--scan-private` the committed file is reused, so
manifest generation stays deterministic and offline.

## Invariants

* Sorted paths, sorted keys, LF endings, ASCII output; the only clock values
  are the oracle commit timestamps.
* No network, no absolute home paths, no private bytes.
* `git_blob` ids come from `git ls-tree`; `sha256`/`bytes`/`lines` come from
  `git cat-file --batch`, so the manifest describes the commit, not the working
  tree.
* `tools/rs-oracle/tests/test_manifest.py` re-runs the generator twice and
  compares bytes, then re-checks the area digests against git.
