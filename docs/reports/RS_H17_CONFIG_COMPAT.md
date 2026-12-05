# RS-H17 config compatibility

Started: 2026-12-05T14:24:42Z. Codex lane; no commits or pushes. Completed: 2026-12-05T15:34:35Z. Item start includes brief/source review; item end is the implementation acceptance checkpoint, both recorded from `date -u`.

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. C# resolved-config dump | done | Real loader + shared CLI + boot resolver seams; tools/rs-oracle/config-dump/ | 2026-12-05T14:24:32Z | 2026-12-05T15:34:35Z |
| 2. Fixture matrix | done | 109 public fixtures / 31 exact invalid outcomes; SHA256SUMS | 2026-12-05T14:24:32Z | 2026-12-05T15:34:35Z |
| 3. Rust config module | done | Typed schema/defaults, lenient parser, CLI/env precedence and validation | 2026-12-05T14:24:32Z | 2026-12-05T15:34:35Z |
| 4. Supported/refused manifest | done | 353/353 ledger rows: 1 supported, 349 refused, 3 inert; every refusal probed | 2026-12-05T14:24:32Z | 2026-12-05T15:34:35Z |
| 5. Equality and drift tests | done | 109 byte-equal C# goldens; CI drift checker; altered-default fixture names port | 2026-12-05T14:24:32Z | 2026-12-05T15:34:35Z |
| 6. Print-config CLI | done | Binary print-config/redaction/startup-refusal tests | 2026-12-05T14:24:32Z | 2026-12-05T15:34:35Z |
| 7. Ledger and glossary | done | Glossary bullet; nine RS-H17 WIP ledger rows from unchanged classifier + read-only WIP adapter | 2026-12-05T14:24:32Z | 2026-12-05T15:34:35Z |

## Contract and scope

Base working-tree HEAD: `074ce44c` (RS-H07). Frozen oracle: `85ec8623`.
No commit, push, stash or index mutation. The supplied brief is left untouched.

Coverage is **353 / 353 frozen config.csv rows**: 269 properties, 35 CLI labels
(including --config), 49 environment names. The schema exports 31 DTO types and
269 writable properties. Schema property IDs match all 269 frozen property rows exactly.
Runtime support is distinct from resolution: 1 CLI grammar row is supported,
3 client/reference locators are inert, and 349 runtime rows are refused. No Rust
simulation/listener is claimed. Every enabled unimplemented setting is named;
the absent backend always exits unsuccessfully. --print-config exits after dump.

The oracle invokes ServerConfigLoader.Load, extracted shared ServerConfigArguments,
real boot resolvers, native goal/treasure/tech validation and PoolSizing. It injects
CPU and ExternalPaths base-directory context only for the tool. The production
path leaves those seams null. Profiler and protocol resolution were extracted
without changing production side-effect order. The dumper does not open assets,
identity keys, sockets, CSV/capture/journal files or feeds. Asset-dependent checks
belong to H18–H23. Host calibration is intentionally excluded from injected-CPU
fixtures; Rust refuses its unimplemented runtime consumer at startup.

The dump contains sorted resolved DTO leaves, effective boot leaves and all
frozen environment values, with default/file/env/CLI provenance. Sensitive values
are redacted even when null. Secret-bearing errors are redacted. Unknown keys do
not become dump fields. Field order, integral numbers, exponents and final LF are
canonicalized; comments, trailing commas, escaped markers and mixed-case duplicate
keys are covered. Research explicit-set sentinels and CivIds null elements are
covered; UTF-8/UTF-16 BOM file handling is covered as well. See tools/rs-oracle/config/README.md for the complete schema contract.

The matrix includes all four committed app examples; base/public/debug/WS Compose
inputs (public host/enrollment placeholders use documented example.invalid
substitutions; the Linux example artwork placeholder uses /fixture/artwork); 2/8/16 CPU dedicated/shared sizing; aliases in both argument forms;
env before/after CLI, invalid ignored envs, absent/null/empty sections, secrets,
research conflicts, numeric rounding, goals and map/goal rotation. Expected files
come only from real C# execution. The sensitivity proof changes the port default
in a fixture copy and reports exactly the setting `port`.

Native provenance is existing-rule reuse, with no new game/wire parity credit:
Igc/igc.h:1408–1422 and 1484–1503 (goals); Igc/igc.h:507,578 and
FedSrv/fsmission.cpp:225–236 (tech override bounds); Igc/igc.h:1384–1390
(treasure rates). C# sources: ServerConfig.cs, Program.cs/ServerConfigArguments.cs,
PoolSizing.cs, ServerJsonContext.cs and Server.Lifecycle.cs boot resolver methods.
The per-rule record is docs/parity/rs-h17-config.csv. Other config policies are
port-only operator contracts, not native rules.

## Verification

- Solution build: 0 warnings / 0 errors; the final default-audit build passed
  with NuGet audit enabled (SDK 10.0.404). Earlier bootstrap builds used
  -p:NuGetAudit=false while initializing the private worktree package cache;
  the final gate did not need that override.
- Focused C# Config/PoolSizing slice: 166/166, three fresh test processes under
  /tmp/allegiance-test-tiers.lock. The seven new RSH17ConfigTests also pass
  three additional fresh processes alone (7/7 each).
- Rust fmt --check, clippy --workspace --all-targets --locked -- -D warnings,
  three fresh workspace test processes, cargo deny --locked check and the portable
  release build: pass. Final non-writing C# drift check: 109 fixtures, schema,
  manifest and SHA-256 receipts match. Sensitivity identifies exactly port.
- One complete .NET fast-tier run: **red**, 1019.7 seconds. Five ledgered assertion
  failures (two HUD goldens plus warp/position/reconnect receipt cases), the known
  client KeepAliveLoop "not connected" abort (477 missing cases), and ten passing
  executions over the calibrated 15.612-second limit. Nine infrastructure checks
  pass. No assertion, golden, timeout, tier, quarantine or flake ledger was changed.
- All **166** standalone tools: pass. The first full pass caught generated config
  tool sources entering the parent journal project's recursive glob. The config
  tool now places its intermediates outside that tree; the unchanged parent
  journal project builds cleanly, and the second full tools pass is green.
- SPDX generator: 7 active locked packages, exact target feature graph and
  registry license notices verified. serde_json default features are off; std
  is the only direct selected feature. Dependency review is in DEPENDENCIES.md.
- Glossary links and parity scorecard: pass.

## Ledger

The unchanged classify_changes.py does not accept a worktree revision directly.
The checked-in read-only classify_wip.py adapter maps WIP queries to git diff HEAD
and untracked-file reads, then runs that classifier with --from 074ce44c --to WIP.
It produces six watched-path draft rows. Those plus three explicit Rust/tooling/
dependency rows are appended with owner RS-H17 and commit WIP. Watched rows remain
unclassified/outstanding for independent review, as required by the ledger's
workflow. No WIP Git commit/object or staging was needed. Integrating review must
replace WIP with its eventual commit and record reviewer classification.

## Broad-gate isolation

The five assertion failures match existing docs/TEST_FLAKES.md entries. The warp
case and the position/reconnect cases pass 3/3 alone. The P1091 method has
19 passed / 2 failed in each of three runs, with the exact existing software-GL
hashes C100F69A43C7A4E8… (Classic) and 1093B39B5B9BA161… (Modern).
The ten timing offenders' method groups pass three fresh runs; their individual
maximum timings are retained in the compact receipts. The client cost fixture associated with the existing keepalive crash passes
3/3 separately. The interrupted client subset then ran three times without an
abort: **477 passed / 1 failed each run**. The failures were, respectively, the
already-ledgered remote-death latch, gunner missile warning, and seeded join-order
receipt cases. Each of those methods subsequently passes **3/3 alone** (the
missile method has two theory cases per run). With the separately passing cost
case, all 479 selected interrupted/quarantine cases have three executions: this
includes the 477 originally missing plus two already-run quarantine cases.
The recovery does not turn the original broad gate green. The keepalive stack,
HUD hashes and all receipt signatures match docs/TEST_FLAKES.md; no game/client
or test policy was changed to mask them.

## Receipts and reproduction

Compact, sanitized receipts are in [RS_H17_CONFIG_COMPAT_assets](RS_H17_CONFIG_COMPAT_assets/):
build-checks.txt, rust-checks.txt, versions-sensitivity.txt, focused-results.json,
fast-summary.json, recovery-results.json, dependency-features.txt, sbom.spdx.json,
sbom-features.json and hygiene.json. Fixture/input/output hashes are in
[SHA256SUMS](../../tests/Allegiance.Server.Rust.Tests/fixtures/config/SHA256SUMS).
The report assets also carry their own checksum list. Raw local test logs and
license notices remain in ignored worktree scratch; no artwork/media is added.

Re-run the contract with `python3 tools/rs-oracle/config/check.py`, then
`cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --workspace --locked`.
Run the CLI with `cargo run --manifest-path src/Allegiance.Server.Rust/Cargo.toml
--locked -- --print-config --config <operator-config>`. The versioned manifest
and README document the intentional runtime refusals and asset/identity-key/
calibration boundaries for later consumers. Non-ASCII public WebSocket hosts
are refused by setting name until the transport owner ports exact IDNA behavior.

The worktree package caches and all build output stayed local. Final builds use
normal NuGet audit; no audit/source/advisory/license exception was introduced.
The public hygiene scan checks the actual changed/untracked candidate text,
including fixture copies, against secret/personal-email/home-path/private-IP
patterns. The Linux example's home placeholder is intentionally sanitized and
recorded in cases.json. `publish-guard.sh 074ce44c HEAD` reports no new commits;
the separate worktree scan is the meaningful content check in this lane.
HEAD and the index are unchanged. All changes are left in the working tree.

Curated evidence, including the fixtures/contract/scripts/report, is under **1.8 MB**. Final hygiene: no secret, personal-email, absolute-home or private-IP hits; no protected oracle/journal/tape/state file changed.
