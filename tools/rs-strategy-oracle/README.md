# RS-H59 civ strategy and telemetry oracle

Run `python3 tools/rs-strategy-oracle/check.py --write --negative-controls`, then
repeat without `--write`. The checker owns the .NET test lock; do not wrap it in
`flock`. Artwork is read through the existing `ALLEGIANCE_ARTWORK_PATH`.

`Program.cs` links the unchanged production Core and Server. Profiles, choices
and execution plans come from the real `CivProfile.Get`, `CivPortfolio.Choose`
and `CivExecutionPlan.Build`. The receipts and research telemetry come from the
real private `Server.CivStrategy`, `Server.CivCoverage` and
`Server.ResearchTelemetry` handlers, reached by reflection on a booted two-side
world (`m2xspiderw.igc`, `CivSeed 999`, `bots.civStrategy = true`). No policy,
receipt or telemetry line is re-implemented in the driver.

`facts` boots the world once and measures the facts the policy consumed: the
receipts' seed/map/mapSeed/swapped/next flush, the chosen `PortfolioSettings`
(goals, research time scale), homes, match/cookie, research settings, the core
identity and the plan's core name. `run` boots again and re-asserts those facts
against the live state (fail-closed), then emits every row: each civ's profile
(routes, economy, purchases, starting techs), its seeded choice (primary,
counter, alternatives, rejections and **both explicit draw indices with their
close-set sizes**), its selected execution plan, the disabled-research civ and
an invalid profile, plus the exact `[civ-strategy]`/`[civ-coverage]` window rows
and the `[research-done]`/`[research]` attribution lines.

The Rust arm (`main.rs` + `driver.rs`) runs `rules::strategy` over the same tape
and prints the same document. The differential is exact: every f32/f64 value is
compared as IEEE bits and the receipt lines are compared as text. A fresh C#
repeat must equal the first run.

Negative controls compile two actual mutated sources in disposable crates:
`primary-drawn-from-the-wrong-digest-bytes` moves the primary selection to
digest bytes 4..8, and `coverage-receipt-drops-one-event` skips one coverage
event row. Each must report the first scenario, step and field that differs.

`goldens/tape.json` (the frozen input with measured facts) and
`goldens/trace.json.gz` (the C# document the Rust arm must equal) are committed
files; strict mode never regenerates them and never uses a scratch copy as its
baseline. The manifest pins only files this task owns — never a shared
Cargo/module/ledger/glossary file.
