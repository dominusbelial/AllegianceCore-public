# RS1R — Hermes independent review of the Rust server plan

Review of `RUST_SERVER_PLAN.md` (draft 2026-10-26, branch `codex/rs1`, baseline `a4aa0505`) against this
worktree at `c231a20e` (master). Read-only review: no source, test, tool or existing doc was edited; the only
file added is this report. Native citations were re-read from `~/Development/Allegiance/src/` (read-only).

**Status of the plan itself:** the plan, its report and its inventories are **not in master** — there is no
`docs/plans/` directory, no `docs/plans/rust-server/`, and `GLOSSARY.md` has no Rust entry (verified by
`ls docs/`, `grep -i rust GLOSSARY.md`). Only the branch carries them. Any RS1b must land the plan in the
repo or it will keep drifting from the code it cites.

## Verdict

The plan's central question — "is GC the bottleneck?" — has been answered since the draft, and the answer is
no: pauses are 3.37 % of tick-wall at the local clash peak (`docs/reports/P838_GC_PROFILE.md:91`) and the
brief's rig number is 2.2 %. That is below the plan's own algorithm-first threshold of 10 %, so by the plan's
own rules the full port is **not** funded on performance grounds. The C# baseline has also moved past the
draft's problem statement: the rig baseline b55 is median tick 16.2 ms with window p95 ≈ 20 ms and zero
overrun windows at 394 connections (`README.md:249-264`), not the 95 ms / TiDi 0.51 tick the plan reasons from.
Two structural facts invalidate whole passages: `ParallelSectorSim` was deleted in P858
(`src/Allegiance.Server/Server.Lifecycle.cs:197-204`) and the settings the plan treats as experiments are now
the defaults (`src/Allegiance.Server/ServerConfig.cs:804,809,848,875,905`).
Keep P1 (oracle/fixtures) and P2 (wire/data skeleton) as a **learning** track — Domingo already approved them
as such — rewrite P0 into a small "what allocation work is left" measurement that reuses `[gcprof]`, and
**drop P3–P7 as a replacement programme** until a two-week C# allocation-cut round (P838 §4 sites 1–8) is
measured and still fails the gate. A bounded kernel experiment may be kept as an option, not as a phase.
Everything about wire compatibility, determinism, log contracts and the two-implementation maintenance bill in
the plan is still worth reading and mostly still true after re-anchoring.

## Citation check

Method: every anchor in `source-citations.csv` (1,318 rows, each an exact nonblank source line) was re-read in
this worktree; status is **same line**, **moved** (anchor found at another line of the same file), **text
changed** (file exists, anchor gone anywhere — rewording or API change) or **gone**. Native anchors were
resolved under the native checkout; the plan's 6 explicit `native:` citations are **all still correct**.

| Set | Checked | Same line | Moved | Text changed | Gone |
|---|---|---|---|---|---|
| Full CSV anchor receipt | 1,318 | 267 | 956 | 91 | 4 |
| Plan body, sections 1–9 | 240 | 101 | 124 | 11 | 4 |
| Plan body, sections 1–3 only | 193 | 76 | 107 | 9 | 1 |

Movement is large but benign in kind: `ServerConfig.cs` gained ~273 lines ahead of the plan's property citations
(e.g. `:637` → `:781`), `Server.Lifecycle.cs` ~165, `TickProfiler.cs` ~80, `Server.Lobby.cs` 1,200+. Re-anchoring
is mechanical; the **text-changed** set is the interesting one because it marks a contract that moved, not shifted.

### Gone (all 4 in-repo; the 6 `native:` CSV rows are correct)

| Cited | Why gone |
|---|---|
| `src/Allegiance.Core/Sim/ParallelSectorSim.cs:13,26,33` | File deleted in P858 (`e5b6ce99`); `sim.parallelSectorCells` retired after the 2026-10-27 rig A/B showed no gain (`src/Allegiance.Server/Server.Lifecycle.cs:197-204`). |
| `tests/Allegiance.Core.Tests/P667ParallelSectorSimDeterminismTests.cs:247` | Deleted with it; the surviving determinism proof is `tests/Allegiance.Core.Tests/ParallelBroadcastByteIdentityTests.cs:148`. |

### Text changed (91 in the CSV receipt; every one listed)

Grouped by file; each number is a cited line whose anchor text no longer exists anywhere in that file.

| File | Count | Lines | What actually happened (sampled and read) |
|---|---|---|---|
| `src/Allegiance.Server/Server.Lobby.cs` | 33 | 1213, 2658, 3485, 3502, 3506, 3633, 3637, 3651, 3655, 3724, 3793, 3884, 3897, 3971, 3996, 4041, 4053, 4074, 4093, 4097, 4130, 4170, 4265, 4399, 4431, 4462, 4486, 4490, 4509, 4510, 4615, 4621, 4622 | All are `Console.WriteLine` log lines (`[career]`, `[randomizeteams]`, `[sideselect]`, `[testharness]`, `[create]`, `[export]`, `[stage]`, `[entergame]`, `SIDE_ROSTER`) whose text was reworded/extended (civ rotation, identity, side-select); the tags themselves all still exist (see §2.3 below). |
| `src/Allegiance.Server/Server.Lifecycle.cs` | 15 | 757, 868, 1095, 1306, 1436, 1519, 1521, 1545, 1559, 1561, 1587, 1675, 1676, 1837, 2235 | `TickSim` signature changed (`:1602`), `transport.Host` moved to `_host.Transport.Host` (`:936`), the cores/maps stub message was rewritten (`:803`), the parallel-cell boot banner/env read was deleted (P858), the stdin loop moved into `Server.Console.cs:47-52`. |
| `src/Allegiance.Server/Server.Dispatch.cs` | 12 | 33, 120, 152, 162, 198, 212, 249, 258, 262, 348, 512, 1177 | Logon validation grew two gates (file-set CRC, minimum client version) and its `validated` expression changed (`:249`); several log lines reworded. |
| `src/Allegiance.Server/Server.Broadcast.cs` | 8 | 1216, 2148, 2164, 2182, 2204, 2613, 2788, 2869 | `sameSide` regrouped to `Dictionary<(Cookie, Side), …>` and the per-pass dictionaries became snapshot/encode-once structures (`:1244-1275`); `[discover]`/`[stations]` logs reworded. |
| `Server.Combat.cs` (4), `Server.Docking.cs` (3), `Server.ShipCommands.cs` (3) | 10 | Combat 679, 1165, 1184, 1760; Docking 1144, 1751, 1791; ShipCommands 148, 390, 715 | Log-line rewording with the tag intact (`[mine]`, `[station]`, `[scoring]`, `[treasure]`, `[dock-restock]`, `[boardship]`, `[promote]`, `[droppart]`). |
| `src/Allegiance.Server/ServerConfig.cs` | 3 | 655, 659, 692 | `ImmutableSnapshot`/`EncodeOnce` now default `true` (`:804,809`), `ParallelBuild` now `bool?` driven by the P889 sizing resolver (`:848`). |
| `src/Allegiance.Server/SimConfig.cs` | 3 | 9, 38, 48 | `NativeGotoPlan` now defaults `true` (`:10`); `ParallelSectorCells`/`ParallelSectorCellThreads` deleted (P858). |
| `src/Allegiance.Core/Model/Sector.cs` | 2 | 1402, 2294 | Parallel rescue sort removed (serial nested loop, `:1390-1404`); `detector.Detect(dt, CombatPair)` no longer takes the parallel arguments (`:2319`). |
| `src/Allegiance.Core/Wire/NotSupportedFedMsgs.cs` | 1 | 135 | `SET_TEAM_INFO` reclassified from `NotApplicableToThisPort` to `PendingParity` (`:110`, P853). |
| `src/Allegiance.Lobby/LobbyEndpoints.cs` | 1 | 21 | Register endpoint signature/behaviour changed: now takes `LobbySettings`, enforces source address, allow-list and lobby protocol version (`:21-46`). |
| `Server.Egress.cs` (55), `Server.Moderation.cs` (43), `Server.ReconnectGrace.cs` (139) | 3 | as listed | `[send-peer]`, `[moderation]`, `[reconnect]` lines reworded. |

Read together: **46 of the 91 are log-text rewording with the tag intact**, so the plan's "logs as contracts"
inventory survives as a tag list but not as a text list; the other 45 are real surface changes (logon gates,
config defaults, transport mode, P858 deletions, lobby register contract, SET_TEAM_INFO classification).

### Representative moved citations (of 956)

| Cited | Now | Note |
|---|---|---|
| `TickProfiler.cs:203` / `:349` / `:357` | `:230` / `:426` / `:434` | pause baseline, pause delta, `[slowtick]` line |
| `ServerConfig.cs:637` | `:781` | `SlowTickMs = 250` unchanged |
| `ServerConfig.cs:1203` (CLI labels) | `:1507` (`ApplyCli`) | all 22 labels still present |
| `ServerConfig.cs:1158` (`Load`) | `:1431` | unchanged contract |
| `Server.Lifecycle.cs:1417` (`Tick`) / `:1436` (`TickSim`) | `:1582` / `:1602` | `TickSim` body changed |
| `Server.Lifecycle.cs:1471`/`:1484` (profiler env) | `:1637`/`:1650` | same env names |
| `Server.Broadcast.cs:93` (`SimPass`) / `:532` ([egress]) / `:3108` (ranking) | `:97` / `:569` / `:3212` | same shapes and order |
| `Core/Model/Sector.cs:5013` (scanner grouping) / `Mission.cs:793` (`Update`) | `:5163` / `:1012` | same loop / contract |

## Outdated by events

Section by section, what the plan asserts and what master now supports.

### §1 Decision gate / P0

* **The problem statement is stale.** The plan reasons from ~394 bots, a 95 ms tick and TiDi ≈ 0.51. The
  measured rig baseline is median tick 16.2 ms, window p95 ≈ 20 ms, 0 overrun windows, worst GC pause 36 ms at
  394 connections (`README.md:249-264`, `docs/reports/P887_REPORT.md:77`); P863 moved median 35.8 → 16.3 ms and
  TiDi windows 5.6 % → 0.6 % (`README.md:264`, `docs/reports/P887_REPORT.md:77`). Whatever gap remains is not the one the plan
  models.
* **The pause-share gap is closed, in code.** `[gcprof]` emits per-window pause total, pause share of
  tick-wall, per-generation collection counts, bytes/tick, heap-after-GC, worst single pause and the top-alloc
  steps (`src/Allegiance.Core/Profiling/TickProfiler.cs:141,426,491,495`; format and cost documented in
  `docs/reports/P838_GC_PROFILE.md:44-70`). The plan's assertion that pause measurement "is not a continuous
  per-window pause-share series" (plan §1 bullet 1) is false as of P838. So is P0's main deliverable
  ("extend the profiler with preallocated per-tick numeric samples", plan §1.1) — most of it now exists.
* **The numbers are in.** Local clash peak 3.37 % of tick-wall, whole run 4.03 %
  (`docs/reports/P838_GC_PROFILE.md:91,97`); rig projection 3.9 %, honest range 2–6 %
  (`docs/reports/P838_GC_PROFILE.md:14-15`). The brief's rig figure (b44: 2.2 % at the clash peak, 37 of 1,353
  windows with a pause > 20 ms, worst 54 ms) is **not in the repo** and I could not verify it — but it is
  consistent with the projection.
* **Therefore the plan's own "algorithm-first" rule fires.** Pause share < 10 % ⇒ "Hold a full rewrite;
  optimize measured algorithms first" (plan §1.3). This is the plan's own conclusion and P838's
  recommendation is the same: cut the ten allocation sites first, re-measure, then decide
  (`docs/reports/P838_GC_PROFILE.md:28-33`).
* **The C# "experiments" of §1.3 are now the baseline, not experiments.** `immutableSnapshot` and
  `encodeOnce` default `true` (`src/Allegiance.Server/ServerConfig.cs:804,809`), `parallelBuild` is on for
  large games via the P889 sizing resolver (`:848`), `shipUpdateModel` defaults to native (`:875`),
  `transport.mode` defaults to pool (`:905`), `sim.nativeGotoPlan` defaults `true`
  (`src/Allegiance.Server/SimConfig.cs:10`). The plan's "try these independently" table is now a description
  of production; a Rust prototype must A/B **on top of** them.
* **P0 should shrink** to: one matched rig packet on the baseline settings, plus the allocation-cut round the
  plan omits (P838 §4 ranked list, still unimplemented: `new Dictionary<Geometry,int>()` per
  `Detect` call at `src/Allegiance.Core/Collision/CollisionDetector.cs:75`, per-model `Collider` rebuild,
  weapon LINQ at `src/Allegiance.Core/Sim/Ship.cs:9429,9431`).
* **§1.2 holds.** `PublishAot` and server+concurrent GC are still set
  (`src/Allegiance.Server/Allegiance.Server.csproj:12,23,24`); `EventSourceSupport` is still not set
  (verified: no match in the csproj), so the "measurement unavailable ≠ zero pause cost" caution stands.

### §2 Baseline and interface scopes

* **Sizing drifted.** Server is now 78 C# files / 41,640 physical lines and Core 387 / 77,105 (was 57/34,595 and
  344/65,890). The config graph is ~192 public settable properties across `ServerConfig`/`SimConfig`/
  `ServerIdentityConfig`/`TreasureParameters` (was 167); literal Server env reads are 34 (was 26) — one removed
  (`ALLEGIANCE_SIM_PARALLEL_CELLS`) and nine added (`ALLEGIANCE_TRANSPORT_PROTOCOL`,
  `_UDP_PORT`, `_SIZING_PROFILE`, `GAME_GOALS`, `GAME_ALLOW_FRIENDLY_FIRE`, `GAME_ALLOW_ALLIED_VIZ`,
  `MINIMUM_CLIENT_VERSION`, `ALWAYS_REFUSE_DUPLICATE_LOGONS`, `BROADCAST_MAX_PARALLELISM`). All 22 CLI labels
  still exist in `ApplyCli` (`src/Allegiance.Server/ServerConfig.cs:1507`) and 12 new ones were added
  (`goal`, `goals`, `friendly-fire`×3, `allied-viz`×3, `expected-players`, `host-profile`).
  Project references to `Allegiance.Server.csproj` are now ~66 (was 51).
* **Wire inventory still exact.** `docs/parity/fedmsg-wiring.csv` is still 136 rows with C=25, CS=29, S=82
  (`:1`), 122 done / 12 na / 1 partial (`OBJECT_SPOTTED`, id 6) / 1 fixed; the 20 implemented-but-unmatrixed
  IDs are unchanged (204–208, 211, 213–218, 220, 853, 991–996). Implemented `Fmid` constants are now 147
  (was 146) because `src/Allegiance.Core/Wire/StaticMapInfo.cs:12` (id 11) gained a constant.
* **TCP contract holds; the transport surface grew.** Frame type bytes, 4 KiB greet, 64 KiB server inbound,
  16 MiB sanity cap and `NoDelay` are unchanged (`src/Allegiance.Core/Transport/TcpTransport.cs:142,150,161,208`).
  But there is now a UDP game transport option (`transport.protocol: udp`, `src/Allegiance.Server/ServerConfig.cs:905`
  area, P895), TCP batched writes (P898) and a pooled send path — the plan's "TCP game listener" boundary is
  no longer the only one, and `docker-compose.yml:73` now publishes UDP too (the plan says base compose does
  not).
* **Logon gained server-side gates the plan does not mention:** file-set CRC refusal and minimum-client-version
  refusal at the logon the client actually performs (`src/Allegiance.Server/Server.Dispatch.cs:195,203`), plus
  reserved-callsign and duplicate-account rules folded into `validated` (`:249`). A Rust codec port would pass
  bytes and still be refused by policy.
* **No admin/metrics HTTP listener in Server — still true** (verified: no `WebApplication`/`MapGet`/
  `HttpListener` in `src/Allegiance.Server/`). `/healthz` remains Lobby-only.
* **§2.2 deployment mostly holds, with three changes:** base compose still has `artwork`/`lobby`/`server` and
  four named volumes (`docker-compose.yml:5,13,63,111-114`), but it now publishes UDP (`:73`), the lobby
  register endpoint enforces source address, an allow-list and a lobby protocol version
  (`src/Allegiance.Lobby/LobbyEndpoints.cs:21-46`, `LobbyProtocolVersion`), and the plan's "`cores.txt`/`maps.txt`
  currently stubbed" is outdated: maps and ranks catalogs are loaded, only the cores download list is deferred
  (`src/Allegiance.Server/Server.Lifecycle.cs:803`).
* **§2.3 log contracts:** each of the 195 literal tag names is still present in Server/Core source (verified
  by scanning every tag name), but 46 cited log *texts* changed (table above) and two tags are new
  (`[gcprof]` and the `[logon]` refusal variants). The tag checklist stands; the text checklist must be
  regenerated.

### §3 Shared Core

* The reference paths still resolve (moved). The layout argument is unchanged: ClientCore, Bot, ClientCore.Game
  and `tools/allegiance-mcp` all reference Core (`tools/allegiance-mcp/allegiance-mcp.csproj:41-43`), and the
  MCP tool is a **pure client** (Core + Bot + ClientCore, no Server reference) — good news for a wire-compatible
  Rust server.
* Option A (Rust server + C# Core retained) is still the right default, and the case against Option B got
  stronger: the desktop client now *owns* an embedded server for LAN/skirmish
  (`src/Allegiance.Server/Server.LanHost.cs:9`, `src/Allegiance.SinglePlayer/SkirmishHost.cs`), so the C# server
  assembly has a client-side lifetime that cannot simply disappear.

### §4 Correctness oracle and determinism

* **`ParallelSectorSim` is gone** (P858), so §4.1's "collision detection has a deterministic parallel mode",
  §4.2 item 4 ("run serial then existing parallel modes") and §6 P6 ("serial vs 1/2/4/8-worker bytes") all
  describe code that no longer exists. The 4-arg `Detect` overload survives but production call sites use the
  2-arg one (`src/Allegiance.Core/Collision/CollisionDetector.cs:35,53`; `src/Allegiance.Core/Model/Sector.cs:2319`),
  and rescue resolution is a serial nested loop with an insertion-order `_shipRescueDone` set
  (`src/Allegiance.Core/Model/Sector.cs:1390-1404`).
* **Ambient RNG is still real.** Weapon dispersion defaults to `Random.Shared`
  (`src/Allegiance.Core/Sim/Weapon.cs:82`), treasure and ship chatter likewise
  (`src/Allegiance.Core/Model/Mission.Treasure.cs:32`; `src/Allegiance.Core/Sim/Ship.cs:4591,8510,8528`). The
  plan's "same config + map seed is not enough" conclusion stands unchanged.
* **A replay corpus already exists that the plan does not know about.** `data/benchmarks/battle.alr` is a real
  180 s wire capture (complete server→client deliveries with CRC, packet boundaries and microsecond arrival
  timestamps) replayed at 60 logical frames/s with ordered frame-state hashes, and CI already runs it three
  times as a determinism gate (`.github/workflows/ci.yml:63-70`, `data/benchmarks/README.md`,
  `src/Allegiance.ClientCore/Replay/WireRecording.cs:47`). It is client-side only (no inputs), so it cannot be
  the server oracle — but it is a ready-made decode/consumer fixture and should replace part of P1's
  greenfield work.
* `--capture` still has no peer/tick/time (`src/Allegiance.Core/Wire/CaptureStream.cs:37,50` for the S/R
  markers), so "capture cannot serve as the journal" remains true.

### §5 Proposed architecture

* Tick order: `SimPass` still exists (`src/Allegiance.Server/Server.Broadcast.cs:97`), but the port now has a
  native stage order behind flags (`src/Allegiance.Core/Model/Sector.TickOrder.cs:9`,
  `sim.nativeShipPhases`/`sim.nativeCollisionQueue` in `src/Allegiance.Server/SimConfig.cs:24,27`). Porting
  "the exact serial stage sequence in SimPass" alone would miss the native phase model that the C# port is
  actively converging on.
* Parallelism advice ("follow the existing serial-resolution pattern in ParallelSectorSim") points at deleted
  code; the surviving deterministic-parallel precedent is the broadcast build
  (`tests/Allegiance.Core.Tests/ParallelBroadcastByteIdentityTests.cs:148,158`).
* Memory/no-allocation targets stand, but the measured allocation profile it must beat is now documented:
  ~19 MB/tick at rig scale with eight named sites (`docs/reports/P838_GC_PROFILE.md:140-159`).
* Everything else in §5 (single wire schema, arena/ownership, bounded IO, refusal of unsupported flags,
  reproducible AOT image) is still sound and unaffected by events.

### §6 Phases and §7 risks

* P0 → shrink as above. P1 → keep, but seed fixtures from `battle.alr` + the existing byte tests
  (`tests/Allegiance.Core.Tests/Wire/ByteLevelTests.cs`, `FedMsgCrcTests.cs`, `FedPacketGoldenBytesTests.cs`)
  and drop the "prove C#↔C# replay" step's parallel-mode dimension. P2 → keep as written (re-anchored). P3–P7 →
  not fundable now; if kept, P3's kernel experiment is the only defensible piece, and P6's worker-count
  acceptance must be replaced by serial-vs-parallel **broadcast** byte identity.
* The risk table needs two new ranks (below): a permanent second server in the embedded client host, and the
  growing config/log/CLI surface (167 → 192 properties, 26 → 34 env names, +12 CLI labels in nine days).

### §8 Toolchain / CI / §9

* `dotnet` is 10.0.403 here; `rustc`/`cargo`/`rustup` are still absent from PATH (verified today) — the plan's
  local observation still holds.
* CI now also runs `tools/build-tools.sh --drop-bins`, the training lessons and the replay determinism job
  (`README.md`/`.github/workflows/ci.yml:47-70`); the plan's CI section should start from that, not from the
  four steps it cites.
## Top risks (ranked, each with the mitigation that would make it acceptable)

1. **A second server is a permanent second codebase, not a port.** Server grew 57→78 files and 34,595→41,640
   lines, Core 344→387 files and 65,890→77,105 lines in the nine days since the draft, ~66 projects reference
   `Allegiance.Server.csproj`, and the desktop client owns an embedded server for LAN/skirmish
   (`src/Allegiance.Server/Server.LanHost.cs:9`, `src/Allegiance.SinglePlayer/SkirmishHost.cs`) — so the C#
   server cannot be retired even if the dedicated one is replaced. *Mitigation:* one versioned contract/feature
   ledger keyed to the C# commit (the plan's §6.1, made a hard gate), a named owner for C#-vs-native-vs-Rust
   rule arbitration, and a rule that no Rust phase opens while ledger closure lags two cycles. Do not start P3
   without it.
2. **Wire compatibility is no longer only bytes.** Logon now refuses on file-set CRC and minimum client version
   (`src/Allegiance.Server/Server.Dispatch.cs:195,203`), names can be refused as reserved callsigns and
   duplicate accounts (`:249`), the lobby refuses registration on protocol version and source address
   (`src/Allegiance.Lobby/LobbyEndpoints.cs:21-46`), and the transport grew UDP and batched/pooled writes. A
   byte-perfect codec could still fail admission. *Mitigation:* policy fixtures next to codec fixtures (a
   "refusal matrix" per logon gate), the `LobbyProtocol` version reused verbatim, and a P2 exit criterion
   "real client + MCP bots connect **and** are admitted/refused identically".
3. **Determinism.** Ambient `Random.Shared` in weapons, treasure and chatter
   (`src/Allegiance.Core/Sim/Weapon.cs:82`; `src/Allegiance.Core/Model/Mission.Treasure.cs:32`;
   `src/Allegiance.Core/Sim/Ship.cs:4591,8510,8528`), wall-clock cadence/time-scale paths, and iteration order
   make "same seed" insufficient; native float order is a second axis. *Mitigation:* oracle-only RNG injection
   or draw tape, injected monotonic/UTC clocks, pinned linux-x64 with no fast-math/FMA change, exact equality
   for discrete state and wire bytes, ULP tolerances only for physics and only when bounded over a long run —
   the plan already says this; it needs an owner and a fixture per reached random site.
4. **Oracle false confidence.** "Golden" tests that compare two C# overloads prove nothing about the format;
   `battle.alr` proves the client decoder, not the server. *Mitigation:* literal expected bytes with provenance
   (native or captured live traffic), independent native-derived fixtures (the 6 `native:` anchors in the plan's
   CSV all still resolve), and a minimized failing replay per mismatch before any tolerance is discussed.
5. **The performance case is structurally weak.** Pauses are 2–4 % of the tick; the C# lane already halved the
   median tick (35.8 → 16.3 ms, `README.md:264`) and sits at p95 ≈ 20 ms on the rig baseline;
   the remaining allocation (~19 MB/tick) is concentrated in eight named sites that C# can cut in days
   (`docs/reports/P838_GC_PROFILE.md:28-33,140-159`). A rewrite must beat *that*, end to end, with marshaling and
   projection included. *Mitigation:* fund the allocation-cut round first, measure on the baseline settings,
   and require a whole-tick (not kernel) result; keep `≥1.5×`/`≥30 % p99` as the only re-entry gate.
6. **Log/receipt coupling is a moving contract.** 195 tags exist, but 46 cited log texts changed in nine days
   (Server.Lobby.cs alone: 33 lines), and consumers are real scripts
   (`scripts/p605-ab.sh`, `scripts/p619c-ab.sh`, `tools/p819-side-bias-proof/matchups.py`, `audit.py`,
   `transits.py`). *Mitigation:* a golden log corpus per release with parser fixtures; additive fields only;
   regenerate the inventory mechanically in CI rather than trusting a hand-written list.
7. **Data/asset parity.** IGC tables, CVH hulls, maps and research plans must match byte-for-byte, and the port
   now generates maps with logged seeds plus per-match map *and* civ rotation
   (`src/Allegiance.Server/ServerConfig.cs:22-23,225`). *Mitigation:* fixture hashes for core/map/CVH/plan,
   table-dump comparisons at load, and pinned seeds in every oracle replay.
8. **Ordering/lifetime mistakes in the Rust world.** Single mutable mission on one thread, callbacks that
   mutate other sectors, transfer/economy/visibility dependencies — the reasons the C# port resolved serially
   first. *Mitigation:* serial reference implementation first, generational arena handles, no entity behind an
   async mutex, pure jobs only with deterministic merge, fuzz + sanitizers, audited `unsafe` only.
9. **Deployment and identity state.** AOT image, compose service/ports (now including UDP,
   `docker-compose.yml:73`), updater namespaces, enrollment credential and lobby listing identity: two servers
   must never publish one enrolled identity or share one enrollment file. *Mitigation:* separate image and
   service, `updates` explicitly disabled for the Rust backend, rollback at a match boundary, equal cgroup
   limits, `docker compose config` gate with the overlays.

## Scope recommendation

**Both sides, honestly.** What Rust could still buy: (a) the allocator/GC CPU and cache cost of ~19 MB/tick
(the plan's strongest argument, and P838 agrees a pause-free allocator would remove it), (b) explicit memory
layout and SIMD in the collision/weapon loops that dominate `step:update`, (c) *predictability* — the rig's
worst single pause is 36 ms at 394 connections (`README.md:261`), and the brief reports 54 ms bursts; a
no-pause runtime removes exactly that p99 tail, which C# can only shrink by allocating less, and (d) learning,
which Domingo lists as a main goal and which is a legitimate separate budget.

**What the measurements say against it:** pauses are not the bottleneck (2–4 %), the tick that motivated the
draft no longer exists (16.2 ms median, 0 overrun windows), and the largest remaining costs are algorithmic
and allocation-shaped — precisely what P838's eight cut sites address in C# with byte-identity proofs. A Rust
rewrite that reproduces ~100 k lines of native-parity behaviour would have to beat a moving target that is
already inside the gate; the plan's own stop rule ("stop large rewrites if optimized C# meets the target")
now fires.

**Recommended scope**
* **Keep P1–P2 as a learning track**, as Domingo approved: oracle/fixtures and the wire/data skeleton, on
  synthetic public fixtures, with no gameplay ported and no claim of parity.
* **Change P0** into a two-week allocation/footprint round owned by the C# lane, measured with `[gcprof]` on
  the P887/P863 baseline, reporting pause share, worst-pause histogram, allocation per tick and p95/p99 — this
  is the evidence the decision gate was supposed to produce and it is now cheap.
* **Drop P3–P7 as a replacement programme.** Optionally keep a single bounded kernel experiment (collision
  `Detect` or the weapon/sector update loops) behind C#, A/B'd on the rig baseline, with a stop after two
  iterations.
* **Do not promise a second server before parity is 100 %** — it is 97.4 % weighted today (parity-matrix
  100 %, sim-rules 98.51 %, training 88.46 %, from `scripts/parity-scorecard.py`), and a Rust port that starts
  at 97 % inherits the same gap plus a new one.

**Evidence that would change this recommendation:** (1) after the allocation cuts, rig clash-peak p95 > 40 ms
or p99 > 50 ms or TiDi < 0.95 in the one-sector 200v200 workload; (2) a worst-pause distribution that still
dominates p99 after allocation work; (3) a kernel prototype showing ≥ 30 % whole-tick p99 reduction at equal
bytes; (4) an explicit product decision to fund a second implementation for learning, in which case the
phases are re-planned as a bounded teaching project with P1–P2 only.

## Missing pieces a two-server project needs

* **Rule-change ownership.** Who arbitrates native-vs-C# disagreements, who writes the Rust parity row, and
  whether Rust rows live in the same CSVs (recommended: a `backend` column, one row per rule, one owner) —
  the plan asks the question (§9 Q5) but proposes no mechanism beyond a ledger.
* **CI and corpus sharing.** No Rust job and no corpus rule: the replay-determinism job
  (`.github/workflows/ci.yml:63-70`) is the template and a Rust server must run on the same `battle.alr`;
  the plan must also say how Rust CI obtains `PCore001.igc`, CVH hulls and artwork (hashes, not bytes) and how
  a private-corpus pass is distinguished from a public one.
* **Wire versioning.** The lobby has a versioned protocol (`LobbyProtocol`, `LobbyProtocolVersion`), the game
  protocol has only `MsgVer = 216` (`src/Allegiance.Core/Wire/LogonRequest.cs:39`) plus a client-version gate.
  A Rust server needs a declared `MsgVer`/compat matrix and a rule for mixed-version clients, or "wire
  compatible" is unfalsifiable.
* **Rig A/B protocol for a second server.** Nothing defines how a Rust backend would be compared against C#:
  same map/seed/civ tuple, same bot driver, same cgroup limits, receipts compared field by field, log tags
  compared, and a paired schedule (A/B/B/A) — the plan's §1.1 has the measurement packet but no acceptance
  harness for the comparison itself.
* **Feature-flag refusals as data.** The config surface grew 167 → ~192 properties and 26 → 34 env names in
  nine days; an incomplete Rust server needs a machine-readable "supported/refused" list the rig runner can
  check, not prose.
* **Deployment and DoS parity.** Compose service + UDP port + healthcheck (Server has none today), updater
  disabled, identity/enrollment file ownership and lobby listing single-owner rule; and per-IP caps, frame
  caps, chat token buckets and panic/abort behaviour, which are wire-observable but outside the plan's oracle.

## Specific edits for an RS1b revision

* **Header/§9:** state that the plan now lives in the repo (`docs/plans/rust-server/`) with a `GLOSSARY.md`
  entry; today neither exists, so the plan is unversioned relative to the code it cites.
* **§1 opening:** replace the 95 ms / TiDi 0.51 premise with the measured baseline (median 16.2 ms, window
  p95 ≈ 20 ms, 0 overrun windows, `README.md:249-264`) and the P863 before/after
  (`README.md:264`, `docs/reports/P887_REPORT.md:77`).
* **§1 bullet 1:** delete "not a continuous per-window pause-share series"; cite `TickProfiler.cs:491` and
  `docs/reports/P838_GC_PROFILE.md:44-70`, and note the rig's 2.2 % figure is brief-supplied, not repo-verified.
* **§1.1/§1.2:** cut the profiler-extension worklist (items 1–4) to "already implemented except per-ship-tick
  and per-viewer-update allocation"; keep the matched-run and overhead-bias requirements; require a worst-pause
  histogram; and make the diagnostic-image recipe conditional on an `EventSourceSupport=true` smoke test (still
  not set in `src/Allegiance.Server/Allegiance.Server.csproj`), noting P838 already exercised NativeAOT pauses.
* **§1.3 experiment table/gates:** relabel the three rows "already baseline" (`ServerConfig.cs:804,809,848,875,905`,
  `SimConfig.cs:10`); make the P838 §4 cut list (collision-detector dictionary, collider rebuild, weapon LINQ,
  `RemoveAll` predicate, models snapshot) the experiment set; keep the p95/p99/TiDi thresholds and add "no
  single pause > 20 ms in the clash window", i.e. pause-tail evidence, not only share.
* **§2 baseline paragraph:** update counts (78 files/41,640 lines Server; 387/77,105 Core; ~192 properties;
  34 env names; ~66 Server references; 147 `Fmid`s) and re-anchor to the current master commit.
* **§2.1 TCP row:** add the UDP transport (P895), TCP batched writes (P898) and the pool default as separate
  boundary families; add a **logon policy** row (file-set CRC, minimum client version, reserved callsigns,
  duplicate accounts; `Server.Dispatch.cs:195,203,249`).
* **§2.2/§2.3:** correct "base compose does not publish UDP discovery" (`docker-compose.yml:73` does), add the
  lobby protocol version/allow-list/rate-limit gates (`LobbyEndpoints.cs:21-46`), fix "cores.txt/maps.txt
  stubbed" (`Server.Lifecycle.cs:803`), regenerate the log **text** inventory (46 cited texts changed), add
  `[gcprof]`, and record that all 195 tags survive as tags.
* **§3 table:** add the client-owned embedded server (`Server.LanHost.cs:9`, `SkirmishHost.cs`) to the
  Option-B-closed argument.
* **§4.1:** delete the `ParallelSectorSim` rows; cite the serial rescue loop (`Sector.cs:1390-1404`) and the
  broadcast byte-identity tests (`ParallelBroadcastByteIdentityTests.cs:148,158`); add the `battle.alr` replay
  corpus as an existing client-side oracle.
* **§4.2 items 4/7:** replace "run serial then existing parallel modes" with "serial only, plus serial-vs-parallel
  broadcast byte identity"; seed fixtures from `battle.alr` and the wire byte tests; and verify the MCP bot
  driver as a pure wire client (`tools/allegiance-mcp/allegiance-mcp.csproj:41-43`).
* **§5:** replace the `ParallelSectorSim` precedent with the broadcast build precedent and say the intra-sector
  parallel sim was tried and dropped (P858); add the native phase model (`Sector.TickOrder.cs:9`,
  `sim.nativeShipPhases`, `sim.nativeCollisionQueue`) instead of "port the SimPass sequence".
* **§6:** re-scope P0 (allocation round), keep P1–P2 as learning, drop P3–P7, and replace P6's worker-count
  acceptance with broadcast serial/parallel byte identity.
* **§7:** add the two new risks above (permanent second codebase incl. the embedded host; config/log/CLI
  surface growth) and rank them 1 and 2.
* **§8:** start the CI section from the current workflow (build solution, all tools, glossary links, Fast tier,
  training lessons, replay determinism, `.github/workflows/ci.yml:41-70`); note `dotnet` 10.0.403 and no Rust
  toolchain on this host (verified 2026-11-04).
* **§9/open questions:** answer Q2 (learning is separately funded, performance gate not met), Q3 (the P887/P863
  baseline packet is the definition, `README.md:249-264`), and add a question the plan never asks: does
  Domingo want a second server as a product, or only as a learning vehicle?

## Not verified in this review

* The brief's rig GC numbers (b44: 2.2 % at clash peak, 37/1,353 windows > 20 ms, worst 54 ms) — not present in
  the repo; P838 only projects 3.9 % (range 2–6 %) for the rig.
* Rig p99 tick and one-sector-specific p95/p99; the repo states window p95 ≈ 20 ms and 0 overrun windows.
* Native parity of the specific rules a Rust port would copy (the matrices say 97.4 % overall; I did not
  re-audit rows).
* The rig/mini Rust toolchain and container diagnostic availability (no remote host contacted, per lane rules).
* Whether `a4aa0505`'s exact inventory counts still describe the *native* checkout the team treats as oracle.
