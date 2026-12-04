# RS1R — Critical review of the RS1 Rust-server plan (against current master)

- Reviewer: Hermes agent. Worktree: `hermes/rs1r` @ `5ca9f37a` (master). Base of the reviewed draft:
  `a4aa0505` on `codex/rs1` (2026-10-26). This is a read-only review; no Rust, no source/doc edits, no builds,
  no remote hosts. The only file created is this report.
- Method: all 246 plan-scope `file:line` citations in `source-citations.csv` were re-checked against the current
  worktree by reading the cited line and requiring the CSV anchor (a full non-blank source line, whitespace-normalised)
  to match exactly there (`correct`), exactly elsewhere in the same file (`moved`, new line recorded), or nowhere
  (`wrong`); missing files are `gone`. This is a superset of the brief's requirement (≥60 spread across sections,
  plus every citation in §§1–3). The full 1,318-row CSV was also swept mechanically. Ambiguous `wrong`/`gone` rows
  were then inspected by hand (`rg`/`sed`).
- Evidence inputs: `/home/domingo/.claude/jobs/82c1509b/tmp/evidence/rs1/` (plan, citation CSV, inventories);
  current repo `docs/reports/P838_GC_PROFILE.md`, `P887_REPORT.md`, `P926_REPORT.md`, `P927_REPORT.md`, README;
  native reference `~/Development/Allegiance/src/` (read-only).

## 1. Verdict

The RS1 plan is technically sound, unusually honest about measurement, and its core recommendation stands — **but
the evidence base it was written against has moved underneath it**. GC pauses are now measured at ~2–4% of tick wall
(P838), far under the plan's own 10% "algorithm-first" gate, and the rig's winning settings are now the code defaults
(P887), with the clash tick budget, map rotation (P926) and N-side showcase (P927) landed since the draft. So the
performance motivation for a full Rust rewrite is materially weaker than the draft supposed: the 95→50 ms gap is CPU
work in the `step:` scopes, not GC, and the top-10 allocation sites (P838 §4) are mechanical C# cuts. The plan's P0
"continuous pause-share" instrumentation the draft thought was missing now exists (`[gcprof]`). The 4 `gone`/11
`wrong` citations centre on one real fact: the deterministic parallel collision mode (`ParallelSectorSim`) the draft
relied on no longer exists on master; the surviving parallelism is `broadcast.parallelBuild`. Recommended scope:
keep P1–P2 as the approved learning/contract track, drop the "port-for-performance" rationale, run the C# allocation
cuts first, and gate P3+ on a whole-tick prototype win that survives a re-measured baseline.

## 2. Citation check

**Method caveat.** The CSV stores anchors without leading indentation, so matching is whitespace-normalised
(`strip()`). A `correct` result means the exact (whitespace-normalised) source line still sits on the cited line.
`moved` means that exact line text exists elsewhere in the same file — overwhelmingly a pure line shift. `wrong`
means the exact line text no longer exists anywhere in the file; for every `wrong` row I manually located whether the
semantic content survived in edited form (table below). `gone` = file absent from master.

**Plan-scope citation results (the checked set, 246 rows):**

| outcome | count | % |
|---|---|---|
| correct (same line, same text) | 104 | 42.3% |
| moved (same text, new line) | 127 | 51.6% |
| wrong (text gone / rewritten) | 11 | 4.5% |
| gone (file missing) | 4 | 1.6% |

Restricted to the 205 plan-scope citations that fall in plan §§1–3 (all of them, as required): correct 85, moved 110,
wrong 9, gone 1. The remaining 41 plan citations are in §§4–9. Mechanical sweep of the whole 1,318-row CSV (plan +
report scopes): correct 267, moved 956, wrong 91, gone 4 — dominated by the same wholesale upward line shifts.

**The 4 `gone` (all are the same feature):**
- `src/Allegiance.Core/Sim/ParallelSectorSim.cs:13, :26, :33` and
  `tests/Allegiance.Core.Tests/P667ParallelSectorSimDeterminismTests.cs:247` — **file no longer on master.** The
  deterministic parallel sector/collision mode is removed; collision detection now runs serially via
  `detector.Detect(dt, CombatPair)` at `src/Allegiance.Core/Model/Sector.cs:2319` (the surviving parallelism is
  `broadcast.parallelBuild`, `Server.Broadcast.cs:702`). This invalidates plan §1.3's "collision detection has a
  deterministic parallel mode", §5's "following the existing serial-resolution pattern (ParallelSectorSim.cs:13)",
  and §4.1's "crowded-sector digests across 1/2/4/8 workers (P667…)". The byte-identity proof that *does* survive is
  `tests/Allegiance.Core.Tests/ParallelBroadcastByteIdentityTests.cs` (still present; its cited line moved).

**The 11 `wrong` (semantic disposition found by hand):**

| Citation (as drafted) | Draft anchor | Current disposition (verified) |
|---|---|---|
| `Model/Sector.cs:1402` | rescue parallel ordinal sort `qualifying.OrderBy…ThenBy` | Gone; no `qualifying…ThenBy` sort remains in `Sector.cs` — §4.1 "parallel rescue matches are sorted" evidence is stale |
| `Model/Sector.cs:2294` | `detector.Detect(dt, ParallelSectorSim.Enabled, ThreadCount, CombatPair)` | Edited: now `:2319` `detect(dt, CombatPair)` — parallel args removed with `ParallelSectorSim` |
| `Wire/NotSupportedFedMsgs.cs:135` | `[Fmid.SetTeamInfo] = NotApplicableToThisPort` | Edited: now `:110` `Reason.PendingParity` (P853 wired `SetTeamInfo` into Dispatch) — §4.2 ledger example outdated |
| `Lobby/LobbyEndpoints.cs:21` | `MapPost("/api/servers/register", (req, registry, identities, ctx)=>…)` | Edited in place: same line, handler gained `LobbySettings cfg` (P894 mismatch rejection) |
| `Server/Server.Broadcast.cs:1216` | `sameSide = new Dictionary<short,…>()` | Moved + edited: `:1253` key is now `(uint Cookie, short Side)` — §1.3 allocation claim still conceptually true |
| `Server/Server.Dispatch.cs:212` | `validated = VersionMatches && !duplicateName && identityAccepted && !reservedConflict` | Moved + edited: `:249` adds `&& fileListAccepted && clientVersionAccepted` — §2.1 handshake gained fields |
| `Server/Server.Dispatch.cs:258` | `FRetry = !req.VersionMatches` | Moved/edited (handshake retry block expanded) |
| `Server/Server.Lifecycle.cs:1436` | `public void TickSim() => SimPass();` | Moved + edited: `:1602` now guarded `if (!_shutdown) SimPass();` |
| `Server/Server.Lifecycle.cs:2235` | stdin admin loop `while(…Console.ReadLine()…)` | Moved to new file `Server.Console.cs` (usage incl. `skills` at `:16`) — §2.1 citation wrong, behaviour kept |
| `Server/Server.Lifecycle.cs:757` | `(stub) cores.txt / maps.txt NOT loaded` | Edited + behaviour change: `:803` now "cores.txt download list deferred; maps.txt and ranks.txt catalogs loaded" — **maps.txt is now loaded**, contradicting §2.2 "currently stubbed" |
| `Server/Server.Lifecycle.cs:868` | `transport.Host((ushort)_config.Port, …)` | Pure relocation: `:936` — §2.1 TCP-listener citation only needs re-anchoring |

**Representative `moved` (identical text, new line)** — the drift is overwhelmingly uniform upward shifts as
P838/P863/P887/P925–P927 added code: `TickProfiler.cs:203→230`, `:349→426`, `:357→434`; `ServerConfig.cs:637→776`,
`:925→1182`, `:1126→1394`, `:1136→1404`, `:1203→1509`; `Server.Lifecycle.cs:1417→1582`, `:1471→1637`, `:1484→1650`,
`:1284→1402`, `:2195→2553`, `:2249→2614`; `Server.Broadcast.cs:93→112`, `:532→569`;
`Model/Mission.cs:871→1055`, `:877→435`; `Server.Dispatch.cs:59→68`. The server `csproj` AOT lines (5/12/23), the
pause API claims (`TickProfiler`), `Weapon.cs:82`, `UpdateCadence.cs:21`, `Program.cs:24`, and
`docs/parity/fedmsg-wiring.csv:1` are all still `correct`. The fedmsg wiring matrix is still 136 rows (137 file
lines), matching the plan's count.

Bottom line: **nothing the plan claims about the wire, config surface, or profiling APIs is factually inverted by the
move; four citations reference removed code (`ParallelSectorSim`), and two behavioural facts changed (maps.txt now
loaded; SetTeamInfo now pending-parity).** All line numbers in the draft need re-anchoring to current master before
RS1b.

## 3. Outdated by events

**§1 (decision gate) — the biggest change.** The draft's central open question — "is the 95 ms gap GC?" — is
answered. P838 measured GC pause share at the local clash peak = **3.4%** of tick wall (whole-run 4.0%) and projected
the rig at ≈4% (honest range 2–6%); the brief records the rig b44 measurement at **2.2%** at the clash peak (37 of
1,353 windows with a single pause >20 ms, worst 54 ms). Both are far under the plan's own 10% "algorithm-first" gate,
so by the plan's rule the rewrite should be **held and the algorithms optimised first**. P838 further concluded the
95 vs 50 ms gap is CPU work inside the `step:` scopes (coverage gap ≈0), not pause time: eliminating pauses would
save only ~3–4 ms/tick. The plan's §1 "Pause instrumentation already exists… it is not a continuous per-window
pause-share series" is now stale: P838 added the `[gcprof]` continuous per-window pause-share/allocation line
(`TickProfiler.cs`, pause share computed against each window's tick-wall sum; see P838_REPORT.md §1). A large part of
what P0 §1.1 asks to build **already exists**; the residual P0 work is the A/B re-measurement, not instrumentation.

**§1.3 / §5 (parallel modes).** The draft leans on "collision detection has a deterministic parallel mode
(`ParallelSectorSim`)" as evidence C# already has usable parallelism and as the pattern Rust should follow. That mode
is deleted on master; collision runs serial (`Sector.cs:2319`). The surviving, byte-identity-proven parallelism is
`broadcast.parallelBuild` (P603), now a **default** (P887). Rust parallelism planning (§5 "parallelize pure candidate
detection … following the existing serial-resolution pattern") should reference the broadcast build path, not the
removed sector-sim path.

**§1.3 / §2 / §6 (the rig baseline is now the code default — P887).** Since the draft, three settings flipped to
defaults: `broadcast.parallelBuild` (default on), `broadcast.shipUpdateModel = "native"`, `transport.mode = "pool"`
(P887; resolved at `Server.Lifecycle.cs:1889`, `:1866`); `immutableSnapshot`/`encodeOnce` were already defaults
(`ServerConfig.cs:799`, `:804`), as were `sim.nativeGotoPlan` (`SimConfig.cs:10`) and server GC
(`Allegiance.Server.csproj:23`). On the rig these give median tick 16.2 ms, window p95 ≈20 ms, **0 overrun windows**
(README "Performance settings"). That means the C# port under the winning settings already beats the plan's own
stop-threshold (p95 ≤40 ms, p99 ≤50 ms, scale ≥0.95) on median/p95 of the sustained clash — the open question is only
the worst clash-peak windows, where P838 says the binding constraint is allocation-driven CPU, not pauses. The draft's
recommended README config (which it says should be A/B'd) is now the shipped default.

**§2.2 (data files).** "cores.txt/maps.txt currently stubbed" is wrong: maps.txt and ranks.txt catalogs are now
loaded (`Server.Lifecycle.cs:803`); only the cores.txt download list remains deferred. Any Rust data-skeleton (P2)
must treat maps.txt as a real input.

**§2.3 / §4.2 (logs and coverage ledger).** The SetTeamInfo example is stale (see §2). Log groups `[matchup]`,
`[gameover]`, `[finale]`, `[battle-sector]` gained fields since the draft: P926 appended `map=/mapSeed=/rotation=…`
to receipts and added `byMap` to `matchups.py`; P927 extended receipts to `side2=…s5` and arbitrary side ids. Any Rust
log contract must reproduce these newer fields, not the draft's captured set.

**§6 (phases / rig workload).** The draft's performance target is "the actual one-sector 200v200 load." The rig
workload has since diversified: showcase is 105v105 with per-match map rotation (P926) and optional N-side games
(P927, recommendation 128/128/128 = 384 fleet clients within a **512-player** ceiling). P4's "two consecutive MCP
showcase rotations" and P6's "3× 200v200" acceptance should be restated against the rotated, possibly N-side,
105v105/N workload, not a single pinned 200v200 one-sector clash. The P863 clash tick budget (referenced in §1.1's
instrumentation and the brief) is part of the baseline and should be captured in the P0 packet.

**§7 (risk 1 "wrong bottleneck").** Partially retired: P838 narrowed the bottleneck to allocation-driven CPU with
named top-10 sites, so the "we don't know if it's GC" risk is largely resolved. It is replaced by a sharper risk: the
top-10 allocation sites are mechanical C# cuts, so Rust's advantage shrinks to GC/allocator *throughput* cost and
layout, not the original pause story.

**Parity progress.** The brief puts the C# port at ~97% native parity (up from the draft's framing); nothing launches
until ~100% (brief). The plan's stance that C# remains the feature reference is unchanged, but the "two behaviour
implementations" cost in §3/§6 is now measured against a ~97%-parity, feature-moving C# lane with 115 tool projects.

## 4. Top risks (ranked, with mitigations)

1. **The real gain evaporates under a re-measured baseline.** P838/P887 show the binding cost is allocation-driven
   CPU (≈19 MB/tick at rig peak, ~80% in three `step:` scopes), not GC pauses (~4%). If the C# allocation cuts (P838
   §4 ranked list: reuse the `CollisionDetector`/collider pool, hoist the weapon LINQ, pre-size buffers) collapse the
   clash peak below the gate, a full Rust port has little measured performance left to claim.
   *Mitigation:* make P0 explicitly "optimised-C#-vs-Rust" and run the C# cuts *first*; re-measure the rig clash peak
   on the P887 baseline before funding P1 porting; stop if the peak clears the 40/50 ms gate or time scale ≥0.95.
2. **Two behaviour implementations drifting apart while C# is the moving ~97%-parity reference.** Every P-series
   merge since the draft (P853, P894, P901, P923–P927…) changes wire/config/log/behaviour that Rust must mirror; the
   plan's §6.1 ledger is the right tool but the delta closure is a standing tax on 20–30% capacity.
   *Mitigation:* keep P1–P2 scope tight (data/wire/transport/logon only), freeze a named oracle revision per phase,
   automate the changed-path report in CI with human disposition (already proposed), and refuse to expand P3+ until
   the ledger closes across two review cycles.
3. **Determinism/numerics defeat the differential oracle.** The draft's §4 is correct and admirably pessimistic
   (ambient RNG in `Weapon.cs:82`, `Ship.cs:3006`; wall clocks in `UpdateCadence`, ping/identity/timescale). The first
   milestone must be C#↔C# replay (identical offers over ≥10,000 ticks) before any Rust comparison; float tolerance
   must stay field-specific and never mask discrete-event divergence.
   *Mitigation:* land the oracle adapter and RNG/draw-tape injection as P1's hard exit, exactly as the draft demands;
   do not begin Rust codecs until C#↔C# replay is green.
4. **Wire/operational coupling beyond the message matrix.** The plan correctly widens the surface to config
   (167 props), 26 env reads, 195 log tags, 51 in-process consumers, `tools/allegiance-mcp`, and the
   `p819-side-bias-proof` Python parsers (whose receipt fields P926/P927 just changed). A Rust server that nails
   `FedPacket` but drifts on a `[matchup]` field silently corrupts downstream bias/transit audits.
   *Mitigation:* treat §2.2/§2.3 as exhaustive contracts, add additive-only log fields, and give each of the 51
   consumers an explicit disposition (external adapter / C# offline retained / migrated) before P5.
5. **Measurement methodology hides the real comparison.** Comparing Rust to the *old* port model (thread-per-peer /
   serial / `"port"` ship model) inflates any speedup. The lane rule is explicit: every perf number must run on the
   P887 baseline (immutableSnapshot/encodeOnce, parallelBuild, pool transport, native ship updates, nativeGotoPlan,
   server GC, P863 budget) or pin and justify an old path.
   *Mitigation:* bake the baseline into the P0 packet and the P3/P6 acceptance, and require "equal work" (auto
   dilation disabled, pinned clocks/eligibility) for causal A/Bs — the draft already says this; make it non-negotiable
   and applied symmetrically to C#.
6. **Security/identity/update parity (P5/P7 canary).** Enrollment tickets, reserved-callsign/career HTTP, and the
   self-update feed are outside the game wire; a Rust server must not accidentally accept credentials it can't
   verify, or install a C# artifact under a Rust identity. Separate Rust artifact identity is mandatory.
   *Mitigation:* synthetic-only public fixtures, independent signature checks, and a decided policy for
   `updates.enabled` during canary (draft open question 9) before P5.
7. **Toolchain/deployment unknowns** (no Rust on PATH at draft time; runner/rig tooling unverified; CPU/dependency/
   license surface). Lower now because P1–P2 stays a local learning track, but it gates P2's CI/compose work.
   *Mitigation:* P1 host audit, pinned toolchain, portable linux-x64 target (never `target-cpu=native` in release),
   SBOM/license review, and `docker compose config` validation including overlays.

## 5. Scope recommendation

Keep the plan's shape but **re-weight the motivation and re-sequence the gate**.

- **P0 (evidence/perf gate): reshape, not drop.** Much of the instrumentation already exists (`[gcprof]`, P838).
  Replace the "is it GC?" question with the one that now matters: after the P838-ranked C# allocation cuts on the
  P887 baseline, does the rig clash peak clear p95 ≤40 ms / p99 ≤50 ms / scale ≥0.95? This is a bounded C# change task
  (days, per P838 §4) and should run before any Rust porting funding. Keep the effective-config packet (§1.1) as the
  P0 deliverable.
- **P1–P2 (oracle/journal + Rust wire/data skeleton): approve as the learning track**, as Domingo already has. This
  is where the project's stated learning goal is best met, and it produces durable contracts (schema, fixture
  bundles, replay journal, wire/data parsers) with no production risk. Do not blur it with a performance promise.
- **P3+ (flight/collision port + full sim + integration): hold**, gated on a *whole-tick* Rust prototype that shows
  ≥1.5× throughput or ≥30% p99 reduction at equal work on the P887 baseline **after** the C# cuts are tried. The
  draft's own prototype-funding gate is sound; keep it, but make the comparator the optimised C# baseline, and drop
  the "full rewrite" framing in favour of "bounded kernel or stop".
- **Do not commit to option B (Rust core through C ABI) or a live-split proxy**; option A (Rust server/core subset,
  C# Core retained for clients/offline) is the only one that fits the wire/ownership reality — as the draft concludes.

**Evidence that would reopen the full port:** the rig clash peak staying above the 40/50 ms / scale <0.95 gate after
the C# allocation cuts **and** a demonstrated CPU/allocator bottleneck that C# idioms cannot remove (not pauses);
or Domingo explicitly funding the full port as a learning outcome (then treat it as a learning budget, not a perf
fix). Absent those, recommend P1–P2 only, with P3 as a stay-ahead experiment evaluated at most twice.

## 6. Missing pieces (things the plan omits that a two-server project needs)

- **Wire/feature versioning.** The plan tracks fixtures and a change ledger but never names a *versioned wire
  negotiation* for coexistence (client speaks one protocol; how does a Rust backend advertise/accept a version, and
  how do clients pin it?). The draft's §2.1 correctly says "do not add a new protocol" — add an explicit
  version-compat matrix row so the two backends provably speak the same bytes at a pinned revision.
- **Rig A/B methodology as an executable contract.** §6/P6 says Claude runs rig acceptance but not the exact
  procedure (which parser/inventory, how a Rust image is selected per whole-server backend, how the C# baseline
  image is frozen). Add a concrete "A/B recipe" mirroring P838's §5 (matched runs, alternating order, ≥60 s sustained
  contact, per-match p50/p95/p99/max) and require publication of per-host numbers, not workstation substitutes.
- **CI/corpus sharing.** §8 covers a Rust CI job but not how the *private* native/artwork corpus is gated, who
  maintains the shared fixture bundle, or how a Rust failure in Fast interacts with the .NET Fast gate and the
  `tools/run-tests.sh` lock. Specify the shared result adapter and skip-labelling explicitly.
- **Ownership of rule changes.** The plan mentions arbitration of C#-vs-native discrepancies (open question 5) but
  not *who owns the parity CSVs, the fixture bundle, and the feature ledger* day to day, nor the review SLA for a
  changed path. Assign an owner (Claude/Domingo per area) and a two-review-cycle rule for closing deltas.
- **Numerical policy across CPU/OS.** §4.2 floats a field-specific tolerance but leaves libm/FP differences
  unresolved (open question 7). Pin linux-x64 as the initial target, forbid fast-math/implicit FMA, and pre-define
  which subsystems require bit-exactness vs a reviewed bounded tolerance — before P3 physics.
- **Credential/identity migration and rollback drill.** §6.2 says "back up enrollment state" but no concrete runbook
  for reverting a Rust canary to the C# image at a match boundary without double-publishing an enrolled identity.
  Add the operator runbook to P7's exit criteria (draft open question 9 partly covers update parity).
- **Updater parity decision.** Whether self-update must be Rust-native or the canary explicitly requires
  `updates.enabled=false` with compose image updates. Pick one before P5 so the plan stops hedging.
- **The learning-budget separation.** The brief lists learning as a main goal, but the plan only treats it as a
  "separate budget decision" (§1). Since P1–P2 are already approved for learning, the plan should state learning
  deliverables/outputs explicitly (a reusable oracle, goldens, schema) so the track is assessable on its own merits,
  not quietly riding on a perf argument.

## 7. Specific edits for an RS1b revision (each names the plan section)

- **§1 opening:** replace the "~95 ms vs 50 ms, is it GC?" framing with the P838 result (pause share ~2–4%, rig 2.2%;
  the gap is `step:` CPU). State that the plan's own 10% algorithm-first gate is met, so §1's prose no longer argues
  "pauses would have to be ~47%" — that hypothetical is superseded by measurement.
- **§1.1 (P0 packet):** fold in the existing `[gcprof]` continuous pause-share/allocation line; change P0's first
  deliverable from "build instrumentation" to "re-measure on the P887 baseline after the P838-ranked C# allocation
  cuts"; add the P863 clash tick budget and the rotated/105v105/N-side workload to the scenario list.
- **§1.3 table:** replace the `ParallelSectorSim.cs` "data layout / parallel modes" row with `broadcast.parallelBuild`
  (`ServerConfig.cs:843`, default on) and the P838 §4 allocation sites; re-anchor `Server.Broadcast.cs:1216→1253`.
- **§1.3 gate thresholds:** keep the 40/50 ms / scale ≥0.95 stop and ≥1.5×/≥30% prototype gate, but state the
  comparator is the *optimised-C#* baseline on the P887 defaults, and that pause share <10% now triggers
  algorithm-first by measurement, not hypothesis.
- **§2.1 runtime boundaries:** re-anchor `Server.Lifecycle.cs:868→936` (TCP bind), `:2235→Server.Console.cs:16`
  (admin stdin), `Server.Dispatch.cs:212→249` and `:258` (handshake now includes fileListAccepted/clientVersionAccepted);
  note Server is byte-compatible but the LOGON-handshake accepted-fields list changed.
- **§2.2 files/deployment:** correct "cores.txt/maps.txt currently stubbed" → maps.txt and ranks.txt catalogs are
  loaded (`Server.Lifecycle.cs:803`); re-anchor all `ServerConfig.cs` config rows (e.g. `:925→1182`); add the
  P887-defaulted settings (`ServerConfig.cs:799/804/843`, `SimConfig.cs:10`) to the resolved-config inventory.
- **§2.3 logs:** extend the `[matchup]`/`[gameover]`/`[finale]` contracts with P926's `map/mapSeed/rotation…` fields
  and P927's N-side `side2…s5` fields; note `[battle-sector]` as a new tag; extend the `p819-side-bias-proof`
  consumer rows accordingly.
- **§3 Shared Core (option A):** keep option A, but state that the shared-core cost is measured against a ~97%
  (moving) parity lane with 115 tool projects; note the surviving byte-identity proof is parallel broadcast, not the
  removed P667 sector-sim digest.
- **§4.1 determinism:** replace the P667 "1/2/4/8-worker crowded-sector digest" evidence with the current parallel
  broadcast byte-identity proof, and drop "parallel rescue matches are sorted (Sector.cs:1402)" (gone).
- **§4.2 coverage ledger:** update the SetTeamInfo example (now `PendingParity`, `NotSupportedFedMsgs.cs:110`) and
  record that P853/P894/P901 changed the handshake/register surfaces the ledger must track.
- **§5 architecture/parallelism:** re-point the parallelism pattern at `broadcast.parallelBuild`/`Server.Broadcast.cs:702`
  instead of the removed `ParallelSectorSim.cs`; keep "no shared async mutex behind entities" and the serial-first
  tick-order advice.
- **§6 phases:** restate P6's acceptance workload as the rotated/105v105 (or N-side) rig config within the 512-player
  ceiling, not a single pinned 200v200 one-sector clash; add the operator rollback/credential runbook to P7.
- **§7 risks:** retire risk 1's "we don't know if it's GC" framing; promote the new risk (allocation-cut C# likely
  erases the Rust perf margin) to #1; keep drift (#2) and determinism (#3).
- **§8 toolchain/CI:** add the shared-result-adapter and private-corpus gating specifics; note the `tools/run-tests.sh`
  .NET-tier lock must not silently absorb Cargo results.
- **§9 open questions:** mark 1–2 largely resolved by P838/P887 (targets now measured); resolve 5 (owner of C#-vs-native
  arbitration) and 9 (updater parity) before P1; add the new question "after C# allocation cuts, does a Rust prototype
  still beat the optimised baseline?"

## 8. Not verified (flagged honestly)

- Rig-specific numbers (b44 2.2% pause share, 105v105/200v200 mix, 512-player utilisation, worst 54 ms pause) are as
  reported in the brief/P838/P887/P927; I did not run or contact the rig (`192.168.0.221`).
- Rust/mini toolchain state, mini UM690, and the runner's installed tools were not inspected (unchanged from the
  draft's own "not verified" list).
- The native checkout revision underpinning parity fixtures and the 1,318-row CSV's native citations were re-matched
  only for the plan-scope rows verified here; I did not re-pin every `native:` file.
- Inventory *totals* (167 config props, 22 CLI labels, 26 env reads, 195 log tags, 51 project refs) are taken from the
  draft's `surface-inventory.json` and were not re-enumerated; the feature changes since the draft (P887 defaults,
  P901 LAN, P926/P927 showcase) will have shifted a handful of these and should be refreshed in P1.
