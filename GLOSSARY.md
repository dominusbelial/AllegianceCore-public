# GLOSSARY.md — AllegianceCore domain index

A per-domain, kept-current index of the terms, concepts and **key files** behind
the AllegianceCore port. Use it (and keep it current) instead of re-discovering
the tree on every task.

Maintenance rule (see `AGENTS.md` / lane rules): **update this glossary when you
add a system or rename/move a key file.** When a task introduces a new domain
or a new headline concept, add a one-line entry under the matching section (or
a new section) with its key files. The CI glossary-link-check script
(`tools/check-glossary-links.py`, wired into `ci.yml`) fails the build if any
relative path referenced here does not exist, so keep every cited path real.

Native reference (read-only, outside this repo): `~/Development/Allegiance/src/`.
Terms marked *native* cite the C++ they port. HUD conventions: native 2-D images
are **y-up**; a StringImage hangs **below** its point; GroupImage paints its mdl
list in **reverse**.

---

## Top-level layout

- **Rust defend/retreat jobs and launcher reload receipts (RS-H69N)** —
  `src/Allegiance.Server.Rust/src/sim/jobs_support/defend.rs` owns the protected-ship
  threat scan, strict switching/return bounds and 200-pass cooldown;
  `src/Allegiance.Server.Rust/src/sim/jobs_support/retreat.rs` owns damage retreat,
  ordered repair-destination BFS and saved task restoration/cancellation. Economy
  and model/wire accepted orders retain their distinct C# lifetimes.
  `src/Allegiance.Server.Rust/src/sim/launcher.rs` exposes ordered reload entries
  and depleted equipment/mount receipts while preserving existing callers.
  C# `Sim/Ship.cs:8314-8425,9167-9307`, `Server.Combat.cs:626-684`; native
  `Igc/shipIGC.cpp:1709-1943,2370-2407,2680-2705`, `clintlib/clintlib.cpp:3564-3695`.
  Proofs: `tools/rs-jobs-support-oracle/check.py`,
  `tests/Allegiance.Server.Rust.Tests/process_defend_retreat.rs`,
  `tests/Allegiance.Server.Rust.Tests/process_launcher_receipts.rs`; provenance:
  `docs/parity/rs-h69n-defend-retreat-receipts.csv`; receipt:
  `docs/reports/RS_H69N_DEFEND_RETREAT_AND_LAUNCHER_RECEIPTS.md`.
  Host composition remains RS-H69M; these rule proofs claim test-only reachability.

- **Rust live victory and successor commit (RS-H69L)** —
  `src/Allegiance.Server.Rust/src/server/matchplay.rs` projects real kill and
  secured flag/artifact facts into H52;
  `src/Allegiance.Server.Rust/src/server/live/victory.rs` freezes callback order
  and score inputs before another same-tick victory can overwrite them; `src/Allegiance.Server.Rust/src/server/process/rotation.rs`
  prepares H52B/H53 successor state before frozen result publication, installs
  it once and then permits H67. Failures latch Over without repeating results.
  The additive `src/Allegiance.Server.Rust/src/session/resume/engine.rs`
  `migrate_seat` replaces a connection's record and retains its verified account;
  parked seats retire before successor synchronization. Configured lives and
  the seeded server RNG survive rotation; H55's absolute start target reaches
  the match and live countdown models. C# `Server.Lobby.cs:602-618,713-800,1030-1234,2237-2241`,
  `Server.Combat.cs:1718-1749,3123-3170`; native
  `FedSrv/fsmission.cpp:3427-3454,3490-3527`, `FedSrv/FedSrv.CPP:13111-13158`.
  Proofs: `tools/rs-process-oracle/finale_world.py`,
  `tools/rs-process-oracle/finale_network.py`,
  `tests/Allegiance.Server.Rust.Tests/process_finale.rs`; receipt:
  `docs/reports/RS_H69L_LIVE_FINALE_AND_ROTATION.md`; provenance:
  `docs/parity/rs-h69l-finale-rotation.csv`. Research/preset finale and varying
  map/civilization rotation retain their admission gates.


- **Rust wire-order dispatch and retained replay (RS-F11)** —
  `src/Allegiance.Server.Rust/src/server/process.rs` routes each inbound message
  once, interleaving host and live handlers in wire order; the drain has no
  second session pass. `src/Allegiance.Server.Rust/src/server/live/session.rs`
  retains frame-local scripted flight context and projects only a dedicated
  newly constructed resume list for the selected mission. H57 expiry output is delivered once while
  H53/H54 membership and publication state are retired.
  `src/Allegiance.Server.Rust/src/server/output.rs` uses H63's published teammate identity
  receipts for the purchase batch callback's final owner/known-teammate loadout
  notification, before the next message. Native
  `FedSrv/FedSrv.CPP:4830-4864,4549-4566` and
  `FedSrv/fsmission.cpp:3943-3974,4122-4250`; C# `Server.Dispatch.cs:26-55`,
  `Server.ShipCommands.cs:3150-3158`, `Server.ReconnectGrace.cs:327-353,370-392`, `Server.ShipStatusGate.cs:407-472`.
  Proofs: `tools/rs-process-oracle/dispatch.py`,
  `tools/rs-process-oracle/dispatch_order.py`,
  `tests/Allegiance.Server.Rust.Tests/process_order.rs`;
  receipt: `docs/reports/RS_F11_DISPATCH_ORDER.md`;
  provenance: `docs/parity/rs-f11-dispatch-order.csv`.


- **Rust process dispatch parity (RS-F07)** — `src/Allegiance.Server.Rust/src/server/output.rs`
  preserves the repeated own join status and native raw status/pose order;
  `src/Allegiance.Server.Rust/src/server/process.rs` composes H55 for fixture
  admissions, live SC1 queries and publication timing. `src/Allegiance.Server.Rust/src/server/live/ingress.rs`
  routes dock/launch, ripcord and player donations through H43/H44/H48;
  `src/Allegiance.Server.Rust/src/server/live/objectives.rs` supplies H58's real
  pre-update last-base notices. The fixed-map successor draw uses `Random.Next()`
  semantics in both world builders. C# `Server.Lobby.cs:5403-5418`,
  `Server.Dispatch.cs:609,916-958,1925`, `Server.Economy.cs:312-407` and
  `Server.Skills.cs:11-15`; native `FedSrv/FedSrv.CPP:3691-3719,7031-7135,7213-7262`.
  Proofs: `tests/Allegiance.Server.Rust.Tests/process_dispatch.rs`,
  `tools/rs-process-oracle/dispatch.py`; the integration recorder closes at
  PING 69001, and `tools/rs-integration-oracle/contract.py` follows announced
  replacement own ships for its adjacent status/pose rule, also reused by
  `tools/rs-process-oracle/normal_game.py` for migration comparisons. Receipt:
  `docs/reports/RS_F07_DISPATCH_PARITY.md`; provenance:
  `docs/parity/rs-f07-dispatch.csv`. The existing update activation refusal stays.


- **Rust claimed creation and ordinary smoke (RS-H69K)** —
  `src/Allegiance.Server.Rust/src/server/claimed.rs` decodes lobby requests,
  resolves catalog-only maps and reuses H69J's cold world and admission path.
  `src/Allegiance.Server.Rust/src/server/process.rs` stages creation before
  publishing the real H24 cookie; H53/H34 projections preserve connections.
  Empty player-created missions retire after ten simulation seconds, preserving
  the next real cookie. C# `Server.Provisioning.cs:44-152`, `Server.Periodic.cs:80-124`; native `lobby/client.cpp:390-465`,
  `FedSrv/FedSrv.CPP:234-245`. Proofs:
  `tools/rs-process-oracle/claimed_games.py`,
  `tools/rs-process-oracle/ordinary_smoke.py`; focused tests:
  `tests/Allegiance.Server.Rust.Tests/process_claimed.rs`; receipt:
  `docs/reports/RS_H69K_CLAIMED_GAMES_AND_ORDINARY_SMOKE.md`; provenance:
  `docs/parity/rs-h69k-claimed-smoke.csv`. One canonical live mission;
  optional operator-goal and general finale gates remain separate.


- **Rust ordinary configured admission (RS-H69J)** —
  `src/Allegiance.Server.Rust/src/server/configured.rs` builds H53 admission
  catalogs and params from H19/H23 assets on `Bootstrap::resolved`.
  `src/Allegiance.Server.Rust/src/server/configured/gate.rs` separates dormant
  subsystem defaults from active unsupported modes; reviewed consumer citations
  live in `tools/rs-oracle/config/supported.json`.
  `src/Allegiance.Server.Rust/src/server/configured/social.rs` supplies H55's
  pregame/budget inputs and H36's actual countdown-clock phase;
  `src/Allegiance.Server.Rust/src/server/configured/dilation.rs` supplies H36
  TiDi observations to the existing controller. C# `Server.Lifecycle.cs:1317-1340,1696`,
  `Server.Lobby.cs:5080-5083,5760-5762` and `Server.Timescale.cs:96-159,239-269`;
  native `Igc/missionigc.cpp:3269-3294`, `FedSrv/fsmission.cpp:3958-3968`.
  Public boot and real TCP/WS proofs: `tools/rs-process-oracle/configured.py`;
  policy snapshots/controls: `tools/rs-process-oracle/configured_policy.py`;
  tests: `tests/Allegiance.Server.Rust.Tests/process_configured.rs`;
  report: `docs/reports/RS_H69J_ORDINARY_CONFIGURED_GAMES.md`;
  provenance: `docs/parity/rs-h69j-configured.csv`. One bounded file-map mission
  starts NotStarted. Active unqualified settings, claims and general finale
  continuation keep their separate gates; no production backend switch.

- **Rust responsibility coverage and family replay (RS-H69B)** —
  `tools/rs-oracle/coverage/check.py` joins a Roslyn inventory of tracked Server
  and Core declarations with explicit module/session assignments in
  `tools/rs-oracle/coverage/manifest.v1.json.gz`; Core is a conservative superset
  of reached rules. Settings, CLI/environment inputs, console verbs, H66
  parsers, consumers and wire directions have independent inventory checks.
  `tools/rs-oracle/coverage/show.py` prints readable ownership/exclusion rows.
  `tools/rs-integration-oracle/check.py` drives short public family tapes through
  main and production C#, retaining complete ordered frames, fake-lobby calls,
  console responses and per-stream seeded draw counts; the observation copy
  and extra-draw control never edit production sources. Contracts:
  `tests/Allegiance.Server.Rust.Tests/integration_contracts.rs`; inputs:
  `tests/Allegiance.Server.Rust.Tests/fixtures/integration/families.json`;
  receipt: `docs/reports/RS_H69B_COVERAGE_INTEGRATION.md`. Ownership is separate
  from process reachability and full-server parity acceptance.

- **Integration replay reproducibility (RS-F05)** — `tools/rs-integration-oracle/contract.py`
  canonicalises only the adjacent own-ship `SHIP_STATUS(90)`/`SINGLE_SHIP_UPDATE(78)`
  pair produced in the same tick (the fixture also pins
  `broadcast.immutableSnapshot=false` and `broadcast.minUpdateHz=0` so the
  received order is the producer order and the cadence is tick-based, and the C# reference is the server's captured produced stream,
  `src/Allegiance.Core/Wire/CaptureStream.cs`, compared in send order). The C# per-peer transport keeps an ordered lane and a coalesced
  stream lane (`src/Allegiance.Core/Transport/TcpTransport.cs`, lanes at lines
  1801-1806, drained in that order at 2277-2279), so the join-burst status
  (`src/Allegiance.Server/Server.Lobby.cs` at 5403-5408, repeated by the change
  gate at `src/Allegiance.Server/Server.Broadcast.cs` 903-912) and the own pose
  (`:881`) have no defined cross-lane order; native queues status before the
  per-frame update (`FedSrv/FedSrv.CPP:3691-3719`, `:4187`). Every other
  message, order and byte stays exact; controls in
  `tools/rs-integration-oracle/test_contract.py`; receipt:
  `docs/reports/RS_F05_INTEGRATION_REPRODUCIBILITY.md`.


- **Rust live periodic output and countdown process scenario (RS-H69E)** —
  `src/Allegiance.Server.Rust/src/server/output.rs` composes H61/H62/H63 by
  default; `src/Allegiance.Server.Rust/src/server/live/projection.rs` and
  `src/Allegiance.Server.Rust/src/server/live/periodic.rs` project committed
  ship/static/armament/pickup state. Parked own-pose history survives physical
  reconnects; mine discovery orders H63 source identity/status/pose before H61.
  `src/Allegiance.Server.Rust/src/server/matchplay.rs` drives H52 countdown and
  H52B fixed-map/civ/home rotation in the explicit `normalGameScenario` fixture,
  with H60 publication before the real H67 permission. Retained connections
  advance the H56 cookie across rotation; socket resumes restart it. The public
  fixture's `freezeAfterRotation` bounds a complete final-tick transport drain. C# `Server.Broadcast.cs`
  405–550, `Server.Periodic.cs` 33–69, `Server.Lobby.cs` 650–785 and 1030–1234;
  native `FedSrv/FedSrv.CPP:4237-4254,11051-11062`,
  `FedSrv/fsmission.cpp:3066-3454,3490-3527`. Proofs:
  `tools/rs-process-oracle/periodic_world.py`,
  `tools/rs-process-oracle/normal_game.py`; UDP variance/accounting:
  `tools/rs-process-oracle/periodic_compare.py` and
  `tools/rs-process-oracle/udp_join.py`; focused tests:
  `tests/Allegiance.Server.Rust.Tests/process_periodic.rs`; receipt:
  `docs/reports/RS_H69E_PERIODIC_SCENARIO.md`; provenance:
  `docs/parity/rs-h69e-periodic-scenario.csv`. Ordinary Games activation,
  varying-config rotation, general finale/AI and full-server certification
  retain their gates.


- **Rust launcher inventory and live armament (RS-H42B)** —
  `src/Allegiance.Server.Rust/src/sim/launcher.rs` extends H40 equipment with
  decoded launcher subtypes, mount/load deadlines, capacity and cargo reload;
  `src/Allegiance.Server.Rust/src/server/live/launchers.rs` composes the existing
  H42 missile/probe/chaff laws in the shared H36/H43 graph. Held dispenser,
  magazine lock/fire, early-request duds, probe sight/emission, chaff retargeting,
  global combat order, queued secondary blasts and paired warp bombs share
  canonical identities and H24 wire allocation. Dead armament and visibility
  slots are recycled; referenced retired wire identities cannot rebind.
  Independent production C# snapshots and compiled controls:
  `tools/rs-process-oracle/launcher_world.py`; focused tests:
  `tests/Allegiance.Server.Rust.Tests/process_launchers.rs`; native/C# provenance:
  `docs/parity/rs-h42b-launchers.csv`; continuation receipt:
  `docs/reports/RS_H69G_LIVE_RULES_FAMILIES.md`. Ordinary Games and H56 launcher
  packet dispatch remain gated; no client, dependency or backend switch.


- **Rust capture, counters and parsers (RS-H66)** — C# port telemetry policy in
  `src/Allegiance.Server.Rust/src/service/metrics.rs` and
  `src/Allegiance.Server.Rust/src/service/metrics/`: outside-CRC S/R capture,
  injected clocks/runtime observations, lazy bounded console output, P600/P619/P838
  profiler and GC windows, P907 scheduling, P983/P990 broadcast rings/CSV,
  H62 age and H60/H63 publication/fire counters, P942 research, SC1 skills,
  P699b/P699c pod receipts, P745/P825 finale/matchup formatting and P1071 monthly
  receipt rotation (H64 entry bytes; full 100ns UTC tokens). CLR peer-enumeration
  ties are preserved by
  `src/Allegiance.Server.Rust/src/service/metrics/broadcast/registry.rs`;
  raw Stopwatch samples retain TimeSpan quantization. Disabled ticks allocate
  nothing and invoke
  no external sampler. Strict original-C#/Rust artifact comparison, unchanged
  consumer parsers and compiled column/suppression controls:
  `tools/rs-metrics-oracle/README.md`; tests
  `tests/Allegiance.Server.Rust.Tests/metrics.rs` and
  `tests/Allegiance.Server.Rust.Tests/metrics_alloc.rs`; parity
  `docs/parity/rs-h66-metrics.csv`; report
  `docs/reports/RS_H66_CAPTURE_COUNTERS_PARSERS.md`. Native had no CSV/JSONL
  telemetry; counter names cite `FedSrv/counters.h:10-21`, trap output
  `FedSrv/FedSrv.CPP:2749-2798`. Main wiring stays H69 and budget instrumentation
  stays H71; no production backend is enabled.


- **Rust live world graph (RS-H69D, partial)** — `src/Allegiance.Server.Rust/src/server/live.rs` and its
  adapters under `src/Allegiance.Server.Rust/src/server/live/` drive H35–H41,
  H42 mines and H43–H50 synchronously from H36. H43 holds ship equipment and ordered
  membership; world identities are distinct from reusable wire IDs. Retired
  launcher metadata preserves old projectile references after constructor
  consumption and wire-ID reuse. Consecutive projectile registration groups
  preserve expiry order around late ships; H42 supplies global contact sorting.
  The mission RNG continues after H23 population. H47 treasure drift, expiry,
  scans, regeneration and deferred awards live in
  `src/Allegiance.Server.Rust/src/server/live/treasure.rs`; H24 WireIds reserves
  shared object IDs across ships, rounds, mines and treasures within the live graph.
  `src/Allegiance.Server.Rust/src/server/live/mines.rs` composes H42 expiry,
  dwell attrition, worst-hit application, blast destruction and H50 mine sight;
  wire-only spark seeds preserve opaque launcher identities across ID reuse.
  `src/Allegiance.Server.Rust/src/server/live/support.rs` composes H46B nanite
  repair over H45 steering and H41 damage, including clipped/doubled credit;
  native warp routing includes personal scanner knowledge before a side sweep. C#
  `src/Allegiance.Server/Server.Lifecycle.cs` (lines 953–1008),
  `src/Allegiance.Server/Server.Broadcast.cs` (lines 161–215) and
  `src/Allegiance.Core/Model/Sector.cs` (lines 1027–1282) own call placement.
  Public C# raw-bit world comparisons: `tools/rs-process-oracle/live_world.py`;
  focused tests: `tests/Allegiance.Server.Rust.Tests/process_live_world.rs`;
  parity: `docs/parity/rs-h69d-live-world.csv`; receipt:
  `docs/reports/RS_H69D_LIVE_WORLD.md`. Ordinary Games, claimed-game creation,
  session flight ingress and automatic match completion remain gated.

- **Rust live loot and flag secure (RS-H69G, partial)** —
  `src/Allegiance.Server.Rust/src/server/live/loot.rs` rolls the root-ship
  dead-drop loot block inside the live kill callback (H47 part/ammo/fuel/flag
  drops, native `FedSrv/FedSrv.CPP:11686-11762`, C#
  `src/Allegiance.Server/Server.Combat.cs` 2228–2351): one 1-in-5 roll per
  mounted part, per remaining ammo and fuel pool, then the carried-flag
  jettison, with the drops placed through the shared H24 `WireIds` allocator.
  `src/Allegiance.Server.Rust/src/server/live/docking.rs` secures a carried flag
  at the carrier's own-side station through the dock callback (`secure_flag_at`,
  native `FedSrv.CPP:13111-13159`, C# `Server.Combat.cs` 3087–3121), with the
  per-side flag/artifact counters held beside the graph in
  `src/Allegiance.Server.Rust/src/server/live.rs`. Public C# raw-bit scenarios:
  `tools/rs-process-oracle/live_world.py` (`live-loot-*`, `live-flag-secure*`);
  parity: `docs/parity/rs-h69g-live-rules.csv`; receipt:
  `docs/reports/RS_H69G_LIVE_RULES_FAMILIES.md`. The host death/eject/scoring
  path, peer wallets, treasure acknowledges, launcher magazines and the remaining
  H42–H50 families stay with RS-H69F/H69G follow-ups and are still gated.
- **Rust loss engine capacity and the death host (RS-F10)** —
  `src/Allegiance.Server.Rust/src/rules/loss.rs` sizes every aftermath store from
  the mission (sides, peers, actors + referenced retired launchers, the map's
  sectors, stations, the core hull catalog, each ship's mounted parts, the
  per-step packet pool) and logs a named failure instead of asserting on a
  game-reachable path; `src/Allegiance.Server.Rust/src/server/live/death.rs`
  restores the H51 host on every exit path, so one failed or panicking death
  cannot disable later deaths. `src/Allegiance.Server.Rust/src/server/process.rs`
  keeps only the C#/native MISSIONDEF per-team cap (1..=200). C#
  `Server.Combat.cs:1788-2185`, `Server.Lobby.cs:330-405`, `MissionParamsMsg.cs:548`;
  native `FedSrv/FedSrv.CPP:11637-12085`, `fsmission.cpp:5318-5427`, `Igc/igc.h:1452-1456`.
  Proof: `tools/rs-loss-oracle` (scale50/scale100/bigmap/parts goldens);
  receipt: `docs/reports/RS_F10_LOSS_CAPACITY.md`.
- **Eject-direction bit parity (RS-F12)** — the eject heading/velocity must be the native
  `Vector::operator/(float)` normalise, i.e. a multiply by `1/sqrt(l)`, not a per-component
  division (`zlib/vector.h:158-162`; C# `src/Allegiance.Core/Collision/Vector3.cs` (`operator /`, 44-48)). Division and
  reciprocal differ by one f32 ULP for ~20 % of draws, so an eject that follows a loot roll could
  ship a forward/velocity one ULP off the C# server (`src/Allegiance.Server.Rust/src/rules/loss.rs` (`eject_survivor`));
  `src/Allegiance.Server.Rust/src/sim/dock.rs` (`eject`) already normalises through `sim::motion::vector::Div`, which is reciprocal.
  The exhaustive trig comparison (`.NET MathF.Sin/Cos` vs Rust `f32::sin/cos` over every f32 yaw in
  `[0, 2π]`) shows zero mismatches, so `MathF` is not a source of divergence here. Proof:
  `tools/rs-trig-probe` (per-intermediate differential probe, 10⁶ RNG-derived cases) and the
  `ejectloot` loss-oracle tape (ejects at the RS-F10 and probe-found draw positions, plus the
  compiled `eject-normalise-divided` mutant); receipt: `docs/reports/RS_F12_EJECT_TRIG_PARITY.md`.
  Known follow-up of the same class: `src/Allegiance.Server.Rust/src/wire/extensions.rs` (`normalize3`) still divides per component
  while C# `Vector3.Normalize` multiplies by the reciprocal.
- **Rust session flight path (RS-H69F, fixture only)** —
  `src/Allegiance.Server.Rust/src/server/live/registry.rs` gives H24 a
  generation-safe projection of the canonical H43 entities and object allocator;
  H53 retains the separate native server ship-ID sequence.
  `src/Allegiance.Server.Rust/src/server/live/session.rs` composes H56 flight
  ingress, H57 retained-seat state and live inventory; `projection.rs` feeds
  H61/H62/H63. `weapons.rs` supplies H20 muzzles and H41 gunner/target inputs.
  `death.rs` invokes H51 at real H41 lethal callbacks; `teams.rs` projects
  H54 membership and ownership. C# `Server.Dispatch.cs:420-537`,
  `Server.Lobby.cs:4970-5108,5269-5278`, `Server.Combat.cs:1788-2185` and
  native `FedSrv/FedSrv.CPP:4851-4864,11637-12085` are the wiring authority.
  Public paired proofs: `tools/rs-process-oracle/session_world.py` and
  `tools/rs-process-oracle/session_process.py`; focused tests:
  `tests/Allegiance.Server.Rust.Tests/process_session_world.rs`; receipt:
  `docs/reports/RS_H69F_SESSION_FLIGHT_PATH.md`; parity:
  `docs/parity/rs-h69f-session-flight.csv`. The explicit `sessionFlight`
  fixture launches admitted ships once through the existing launch owner.
  Started defections requiring side reset, H69G families, ordinary Games
  and match completion remain gated; this is not full-server certification.

- **Rust live host-rule remainder (RS-H69G2)** — `src/Allegiance.Server.Rust/src/server/live/docking.rs`
  adds the H43 host callbacks the dock kernel raises: `RefundHardware` and the
  `RestockOnDock`/`RefillAndRestock` core (successor upgrade, pool resets and the
  wallet differential, C# `src/Allegiance.Server/Server.Docking.cs` 1789–2037),
  the capture side counter (C# `Server.Combat.cs` 1516–1560) and `PerformRelaunch`
  (carrier landing: restock, native fallback launch pose, autopilot re-task).
  `server/live/support.rs` owns the alliance-aware repair gate, the resupply
  latch (`TryStartAmmoResupply`, C# `Core/Sim/Ship.cs` 8594–8698) and the plan
  goto the shared H45 steer law flies. `server/live/navigation.rs` enables the
  automatic ripcord request (native `Igc/shipIGC.cpp` 2064–2078). The graph
  publishes per-ship wallets, base-capture counters and the host discovery latch
  (`src/Allegiance.Server.Rust/src/server/live/sight.rs`, C#
  `Server/DiscoveryLatch.cs`); alliance groups/pairs feed the sweep, damage and
  repair friendly gates. Public C# raw-bit scenarios:
  `tools/rs-process-oracle/live_world.py` (`live-dock-restock`, `live-board-refund`,
  `live-capture`, `live-carrier-relaunch`, `live-wingman-resupply`,
  `live-repair-allied`, `live-alliance-visibility`, `live-auto-ripcord`); parity:
  `docs/parity/rs-h69g2-live-rules.csv`; receipt:
  `docs/reports/RS_H69G2_LIVE_RULES_FAMILIES.md`. H49 purchase/loadout, session
  peers, launchers/missiles/probes/chaff and ordinary Games activation stay with
  RS-H69F/H69H/RS-H42B.

- **Rust host purchases and peer economy (RS-H69H, partial)** —
  `src/Allegiance.Server.Rust/src/server/live/purchases.rs` composes H49
  selection with real hulls, wallets, free hardware and passenger/dock state.
  `src/Allegiance.Server.Rust/src/server/live/peer_economy.rs` keeps H47 rewards,
  H48 payouts and reconnect-retained wallets on the same session identity;
  `src/Allegiance.Server.Rust/src/server/live/production.rs` consumes H49
  completions into canonical NPCs, shared server ship IDs, announcements and
  H53 join projections. `src/Allegiance.Server.Rust/src/server/live/npc_upgrades.rs`
  reuses H49 successor selectors at dock, development and construction callbacks.
  Native anchors: `FedSrv/FedSrv.CPP:6153-6256,11234-11639,13589-13641`,
  `Igc/common.cpp:2462-2484`; C# owners: `src/Allegiance.Server/Server.ShipCommands.cs`,
  `src/Allegiance.Server/Server.Docking.cs`, `src/Allegiance.Server/Server.Economy.cs`.
  Public proofs: `tools/rs-process-oracle/economy_world.py` and
  `tools/rs-process-oracle/production_world.py`; focused tests:
  `tests/Allegiance.Server.Rust.Tests/process_economy.rs`; parity:
  `docs/parity/rs-h69h-host-economy.csv`; report:
  `docs/reports/RS_H69H_ORDINARY_GAMES.md`. The live census crosses H48's tape
  bound through unchanged payout calls. `src/Allegiance.Server.Rust/src/server/live/ai.rs`
  supplies local wingman facts to H45/H46; `tools/rs-process-oracle/automation_world.py`
  proves that path plus NPC auto-launch and docked stay/launch dispatch. Native
  `Igc/shipIGC.h:2436-2459`, `Igc/shipIGC.cpp:2463-2678` and
  `FedSrv/FedSrv.CPP:7288-7305`; terminal referenced targets follow C#
  `src/Allegiance.Core/Model/Sector.cs` lines 605–611. General AI, strategy, finale
  and ordinary Games activation remain incomplete.

- **Rust Started side reset and travel continuation (RS-H69I, partial)** —
  `src/Allegiance.Server.Rust/src/server/live/side_change.rs` composes H43 reset,
  H48 refund, H54 approval and H56 fresh-cookie dock snapshots on one identity.
  `src/Allegiance.Server.Rust/src/server/live/docking.rs` detects public CVH
  carrier bays and relaunches synchronously. `src/Allegiance.Server.Rust/src/server/live/ai.rs`
  supplies H55 cross-cluster ship chase, reacquisition and ship priority facts;
  `src/Allegiance.Server.Rust/src/server/live/commands.rs` resolves H56 view
  targets from canonical visibility. Pickup uses H56 admission, H46 interception,
  H51 rescue score/packet receipts and H43 placement, with physical dodge views
  excluding logical docked/boarded actors. Native: `FedSrv/fsmission.cpp:720-921`,
  `Igc/shipIGC.cpp:2707-2790,4386-4436`, `FedSrv/FedSrv.CPP:6420-6457,13107`.
  C# owners: `src/Allegiance.Server/Server.Lobby.cs`,
  `src/Allegiance.Server/Server.Docking.cs`, `src/Allegiance.Core/Sim/Ship.NpcUpdates.cs`.
  Proofs: `tools/rs-process-oracle/side_world.py`,
  `tools/rs-process-oracle/continuation_world.py`, `tools/rs-process-oracle/commands_world.py`
  and `tools/rs-process-oracle/travel_world.py`, plus
  `tools/rs-process-oracle/pickup_world.py`; tests:
  `tests/Allegiance.Server.Rust.Tests/process_continuation.rs`; parity:
  `docs/parity/rs-h69i-continuation.csv`; report:
  `docs/reports/RS_H69I_ORDINARY_GAMES_2.md`. Defend/retreat, remaining command
  jobs, live strategy/finale and ordinary configured Games remain incomplete.

- **Rust process continuation (RS-H69C, partial)** — dynamic mission/research
  Brotli producers in `src/Allegiance.Server.Rust/src/server/briefing.rs`,
  an opt-in fixture H61/H62/H63 projection in
  `src/Allegiance.Server.Rust/src/server/output.rs`, and the H64 HTTP/H33
  enrollment worker in `src/Allegiance.Server.Rust/src/server/lobby.rs`.
  C# `src/Allegiance.Core/Wire/MissionBriefingInfo.cs` (lines 60–69),
  `src/Allegiance.Core/Wire/ResearchBriefing.cs` (lines 26–35),
  `src/Allegiance.Server/Server.Identity.cs` (lines 78–119) and
  `src/Allegiance.Server/LobbyHeartbeat.cs` (lines 202–224 and 348–446) own these
  port policies; native briefing inputs are `WinTrek/teamscreen.cpp:636-793`
  and mission provisioning is `lobby/client.cpp:390-465`. Exact JSON/client
  decode and fake-lobby proofs: `tools/rs-process-oracle/briefings.py`,
  `tools/rs-process-oracle/provisioning.py`; selected-plan facts through the
  actual process and both HUD styles: `tools/rs-process-oracle/research.py`.
  Current refusal inventory:
  `tools/rs-process-oracle/refused-settings.csv`. Normal games, valid claimed
  world creation and private-world UDP output parity remain incomplete.
  Receipt: `docs/reports/RS_H69C_PROCESS_COMPLETION.md`; no backend switch.

- **Rust process composition (RS-H69A, partial)** — explicit `main` process fixtures,
  H19/H23 cold load, H24/H36 tick ownership, H26 ingress, TCP/WS/ADU2/LAN socket
  owner, H53/H57 same-seat reconnect, H60 publication and H65 signal drain in
  `src/Allegiance.Server.Rust/src/server.rs` and
  `src/Allegiance.Server.Rust/src/server/`. Logical seat IDs survive replacement
  physical sockets; one additive H53 accessor replays the retained seat. C#
  `Server.Lifecycle.cs`, `Server.Console.cs:58-72` and `Server.ReconnectGrace.cs`
  are the wiring authority. Native serial loop: `FedSrv/FedSrv.CPP:4237-4254,8245-8278`;
  grace/WS/ADU2/POSIX signals are C# port design. Public synthetic process proof:
  `tools/rs-process-oracle/README.md`; opt-in consumer launcher:
  `tools/rs-clients/process_launch.py`; tests
  `tests/Allegiance.Server.Rust.Tests/process.rs`; parity
  `docs/parity/rs-h69-process.csv`; receipt
  `docs/reports/RS_H69A_PROCESS_COMPOSITION.md`. Live world/rule/visibility/event
  adapters are incomplete and normal configured games are refused; no production
  backend or Docker service switch is enabled.

- **Rust external consumer harness (RS-H70)** — opt-in URI endpoint selection for browser transport companion, WS proof, dual-style HUD snapshots and same-seat reconnect faults; bounded real-process Rust/C# launcher, capability gaps and generated V3/V4 wrappers in `tools/rs-clients/README.md`. The fixed `join_serve` endpoint currently serves TCP join/logon only; no production source or client assembly change. Receipt: `docs/reports/RS_H70_EXTERNAL_CONSUMERS.md`; parity: `docs/parity/rs-h70-external-consumers.csv`.

- **Rust budget instrumentation (RS-H71)** — tick scope matching C# `TickWork`
  (pass cost, no cadence sleep), per-stage exclusive/inclusive wall with nested
  scopes charged once, work counters, queue depths and pose ages in
  `src/Allegiance.Server.Rust/src/perf.rs` and
  `src/Allegiance.Server.Rust/src/perf/`. Whole-window process and cgroup v2 CPU,
  RSS and throttling, player-seconds, and the C# 10 s samples CSV come from Linux
  files (`perf/linux.rs`, `perf/samples.rs`); a missing file is reported as
  `absent`. C#-shaped `[tickprof]`/`[gcprof]` lines and the P600 CSV reuse
  `service::metrics` types/formats (C# `TickProfiler.cs:224-347,451-548`,
  `Server.Lifecycle.cs:1796`); the managed-GC fields Rust
  cannot produce are named in `perf::window::FIELD_MAP`. Per-thread allocation
  counts need the opt-in `perf-count-alloc` cargo feature
  (`perf/alloc.rs`); the default build keeps `forbid(unsafe_code)` and adds no
  dependency. Independent parser, V0 b123/b124 equality and a double-count
  negative control: `tools/rs-perf-oracle/check.py`; tests
  `tests/Allegiance.Server.Rust.Tests/perf.rs` and
  `tests/Allegiance.Server.Rust.Tests/perf_alloc.rs`; parity
  `docs/parity/rs-h71-perf.csv`; receipt
  `docs/reports/RS_H71_BUDGET_INSTRUMENTATION.md`. Wiring into the process stays
  a later session; no production backend or client change.

- **Rust oracle mutant copiers (RS-F02)** — every `mutant_crate()` in the
  `tools/rs-*-oracle/check.py` family builds its disposable copy's manifest
  through `tools/rs-oracle/mutant_manifest.py`: each `[[test]]`/`[[example]]`
  block is dropped from its header to the next table header (blank and comment
  lines kept, any number of keys), `[dev-dependencies]` is dropped by table, and
  an oracle's own example target is re-emitted with `path = "main.rs"`.
  Regression test `tools/rs-oracle/tests/test_mutant_manifest.py` runs without
  cargo. Receipt: `docs/reports/RS_F02_MUTANT_COPIERS.md`.


- **Rust showcase and skirmish policy (RS-H58)** — C# preset scope/caps,
  research briefing and loop views, income pacing, harness/unlock grants,
  authenticated finale epochs, last-base peak/peer snapshots, debug arena
  preparation, skirmish speed/lives/visibility presets, injected pause clock and
  ordered LAN-end packets in `src/Allegiance.Server.Rust/src/rules/showcase.rs`
  and `src/Allegiance.Server.Rust/src/rules/showcase/`. These are C# port
  policies (P473/P509/P655/P703/P727/P745B/P930/P953/P1093/P1116); underlying
  native money/countdown/loss rules remain H48/H49/H51/H52. H16/H53 retain the
  embedded-host Brotli codec boundary. Independent production C#/Rust proof,
  H52 match/rotation composition and compiled controls:
  `tools/rs-showcase-oracle/README.md`; tests
  `tests/Allegiance.Server.Rust.Tests/showcase.rs` and
  `tests/Allegiance.Server.Rust.Tests/showcase_alloc.rs`. Receipt:
  `docs/reports/RS_H58_SHOWCASE_SKIRMISH.md`; parity:
  `docs/parity/rs-h58-showcase.csv`. No production backend is enabled.

- **Rust civ strategy and research telemetry (RS-H59)** — C# civ profile and
  portfolio loading/validation (profile identity fingerprint, routes, economy),
  the seeded plan selection (two `u32` indices of the canonical portfolio
  input's SHA-256, no RNG), the execution plan (income/builds/research order),
  bounded coverage receipts and `[research-done]`/`[research]` attribution in
  `src/Allegiance.Server.Rust/src/rules/strategy.rs` and
  `src/Allegiance.Server.Rust/src/rules/strategy/`. These are C# port policies
  (P942 research attribution, P999/P1000 profiles and portfolios, P1001
  execution plans); native supplies only the decoded civ/tech parameters
  (`Igc/igc.h` civ/tech fields) through the research graph, and the native AI
  (`Wopr`/drones) and the MCP commander stay out of this module. Independent
  production C#/Rust proof with compiled controls:
  `tools/rs-strategy-oracle/README.md`; tests
  `tests/Allegiance.Server.Rust.Tests/strategy.rs` and
  `tests/Allegiance.Server.Rust.Tests/strategy_alloc.rs`. Receipt:
  `docs/reports/RS_H59_CIV_STRATEGY.md`; parity:
  `docs/parity/rs-h59-strategy.csv`. No production backend is enabled.


- **Rust victory and game over (RS-H52A)** — native/C# conquest and territory,
  prosperity/artifacts and flags/kills, inactive-side/alliance selection, countdown
  ranking and strict start/timeout boundaries, H51 restart/side-out facts,
  station-instance exclusions safe against wire-ID reuse, final
  f32 player scores and career/commander balancing, and frozen GAME_OVER + roster
  frames in `src/Allegiance.Server.Rust/src/rules/matchplay.rs` and
  `src/Allegiance.Server.Rust/src/rules/matchplay/`. Publication precedes one
  ordered H67 update-check permission; H52B owns rotation and H69 host wiring.
  Native `FedSrv/fsmission.cpp:2339-2504,3066-3454,3558-3894,5381-5426`,
  `Igc/common.cpp:2667-2695`; C# policies in `docs/parity/rs-h52a-match.csv`.
  Independent production C#/Rust raw-bit and packet proof with the fresh H51
  event-driven 1,200-tick composition: `tools/rs-match-oracle/README.md`;
  tests `tests/Allegiance.Server.Rust.Tests/matchplay.rs` and
  `tests/Allegiance.Server.Rust.Tests/matchplay_alloc.rs`. Receipt:
  `docs/reports/RS_H52A_VICTORY_GAME_OVER.md`. No production backend is enabled.

- **Rust NPC economy jobs (RS-H46A)** — miner target selection, ready-contender
  arbitration, ore pools and sale accounting, builder drill/start/interruption,
  absolute construction envelopes and station replacement, and mine/probe layers
  in `src/Allegiance.Server.Rust/src/sim/jobs_econ.rs` and
  `src/Allegiance.Server.Rust/src/sim/jobs_econ/`. H43 owns equipment/membership,
  H45 navigation, H41 damage, H42 expendable construction and H48 treasury seams.
  Native `Igc/shipIGC.cpp:1950-1997,2092-2303,2810-2829`,
  `Igc/asteroidigc.h:47-56,221-253`, `FedSrv/FedSrv.CPP:11373-11462,13733-13860`;
  C# policies are classified in `docs/parity/rs-h46a-jobs-econ.csv`.
  Original/scratch/pristine C# differential, the 1,200-tick combat extension,
  private class counts/hashes and compiled controls: `tools/rs-jobs-econ-oracle/`;
  tests `tests/Allegiance.Server.Rust.Tests/jobs_econ.rs` and
  `tests/Allegiance.Server.Rust.Tests/jobs_econ_alloc.rs`. Receipt:
  `docs/reports/RS_H46A_NPC_ECONOMY_JOBS.md`. Support jobs/chatter stay with H46b,
  research with H49 and scoring with H51; no production backend is enabled.

- **Rust NPC support jobs (RS-H46B)** — the wingman accepted-attack lifecycle
  (accepted memory, visibility, cluster chase, station recovery, periodic scan,
  0x40/0x80 priority interruption with chatter), carrier relaunch re-task and
  the land-on-carrier recovery gate, resupply/pickup trips, nanite repair of
  ships and stations with the P299 doubled credit, and the drone chatter cues
  in `src/Allegiance.Server.Rust/src/sim/jobs_support.rs` and
  `src/Allegiance.Server.Rust/src/sim/jobs_support/`. Native
  `Igc/shipIGC.cpp:2463-2790`, `Igc/shipIGC.h:380-389,731-782,1882-1884`,
  `Igc/common.cpp:269-321,541-578,1257-1266`, `FedSrv/FedSrv.CPP:13020-13028`;
  C# port policies are explicit in `docs/parity/rs-h46b-support.csv`. The slice
  is allocation- and draw-free; mining, building and layers belong to RS-H46a
  and packet dispatch to RS-H56. Pristine-C# raw-bit differential over scripted
  tapes plus the live 1,200-tick cadence: `tools/rs-jobs-support-oracle/`;
  tests `tests/Allegiance.Server.Rust.Tests/jobs_support.rs`. Receipt:
  `docs/reports/RS_H46B_NPC_SUPPORT_JOBS.md`.

- **Rust orders and flight AI (RS-H45)** — command slots and buoy ownership,
  player queue acceptance/rejection/expiry, typed and dispatch legality/defaults,
  native waypoint/approach/dodge/diversion and legacy travel controls, target
  visibility, H44 route/ripcord intent and wingman flight controls in
  `src/Allegiance.Server.Rust/src/sim/orders.rs` and
  `src/Allegiance.Server.Rust/src/sim/orders/`. Native
  `Igc/shipIGC.h:721-790,1604-1721,2071-2160`,
  `Igc/common.cpp:894-1011,1157-2333`, `Igc/shipIGC.cpp:2350-2833,3974-4390`;
  C# travel/slot policies are explicit in `docs/parity/rs-h45-orders.csv`.
  Independent original/scratch/pristine differential and proof drivers:
  `tools/rs-orders-oracle/`; tests
  `tests/Allegiance.Server.Rust.Tests/orders.rs` and
  `tests/Allegiance.Server.Rust.Tests/orders_alloc.rs`. Receipt:
  `docs/reports/RS_H45_ORDERS_FLIGHT_AI.md`. H46 owns NPC jobs and H56 owns
  command dispatch; no production backend is enabled.

- **Rust warp and ripcord (RS-H44)** — route/view-cache resolution, cone approach
  contacts, exact aleph exit draws, player re-arm and opt-in re-entry guards,
  ripcord request/selection/countdown/teleport/abort in
  `src/Allegiance.Server.Rust/src/sim/transit.rs` and
  `src/Allegiance.Server.Rust/src/sim/transit/`. H43 owns the same ship/equipment
  and ordered sector registries; H36/H39 supply phase/contact boundaries and H50
  supplies scanner/discovery eligibility. Active wire-ID target values rebind to
  current generation-qualified handles at countdown resolution. Native
  `FedSrv/fsship.cpp:71-137,1185-1191`,
  `FedSrv/FedSrv.CPP:13319-13504`, `Igc/shipIGC.cpp:3775-3930`; C# policies in
  `docs/parity/rs-h44-transit.csv`. Scratch/pristine Core/Server differential,
  live-sourced H35–H44 chain, private class/map hashes, compiled mutants and
  allocation/performance proof: `tools/rs-transit-oracle/README.md`; tests
  `tests/Allegiance.Server.Rust.Tests/transit.rs` and
  `tests/Allegiance.Server.Rust.Tests/transit_alloc.rs`. Receipt:
  `docs/reports/RS_H44_WARP_RIPCORD.md`. Orders, client flight dispatch and wire
  projection remain with H45/H56/H61; no production backend is enabled.


- **Rust dock, board and rescue (RS-H43)** — ordered station/carrier bays and
  approach planning, dock debounce, turret/observer seats, promote/leave,
  ejection, oxygen and ship/station/probe rescue in
  `src/Allegiance.Server.Rust/src/sim/dock.rs` and
  `src/Allegiance.Server.Rust/src/sim/dock/`. H20/H38 provide immutable bay and
  support geometry; H40 supplies the same equipment state, H36 the phase boundary,
  and H39 the contact rescue seam. A compact sorted identity index resolves
  recycled slots while separate sector lists retain registration order; nested
  snapshot epochs defer slot reuse through synchronous callbacks. Native `Igc/shipIGC.cpp:1023-1058,3509-3689`,
  `Igc/stationIGC.cpp:277-439`, `FedSrv/FedSrv.CPP:11935-12008,12814-13310`;
  C# policies are explicit in `docs/parity/rs-h43-dock.csv`. Original scratch and
  pristine Core/Server differential, live-sourced H35–H43 chain, private bay-class
  counts/hashes, compiled mutants and allocation/timing proof:
  `tools/rs-dock-oracle/README.md`; tests
  `tests/Allegiance.Server.Rust.Tests/dock.rs` and
  `tests/Allegiance.Server.Rust.Tests/dock_alloc.rs`. Receipt:
  `docs/reports/RS_H43_DOCK_RESCUE.md`. Transit, AI, scoring and client command
  dispatch remain with H44/H46/H51/H56; no production backend is enabled.


- **Rust missiles and expendables (RS-H42)** — guided missiles and lock, exact chaff
  spoof draws, stationary mine dwell/strength/wear, probe scan/attack/lifetime and
  per-peer teleport notices in `src/Allegiance.Server.Rust/src/sim/expendable.rs`
  and `src/Allegiance.Server.Rust/src/sim/expendable/`. Native
  `Igc/missileigc.cpp:171-531`, `Igc/mineigc.h:75-181`,
  `Igc/chaffigc.cpp:50-86`, `Igc/probeigc.cpp:333-532`; C# policies are classified
  in `docs/parity/rs-h42-expendables.csv`. H41 owns shared damage/credit,
  projectiles and chained blasts. Independent original/scratch/pristine C# proof:
  `tools/rs-expendable-oracle/check.py`; tests
  `tests/Allegiance.Server.Rust.Tests/expendable.rs` and
  `tests/Allegiance.Server.Rust.Tests/expendable_alloc.rs`. Receipt:
  `docs/reports/RS_H42_MISSILES_EXPENDABLES.md`. No production backend enabled.


- **Rust weapons, projectiles and damage (RS-H41)** — H40-backed weapon cycles,
  exact seeded dispersion draws, carrier muzzle/gunner aim, projectile slot reuse,
  H37/H38 combat dispatch, shield/hull and station/asteroid damage, eight-slot
  credit tracks, kill/assist shares, environmental damage and synchronous callbacks
  in `src/Allegiance.Server.Rust/src/sim/fire.rs` and
  `src/Allegiance.Server.Rust/src/sim/fire/`. Native `Igc/weaponIGC.cpp:142-348`,
  `Igc/projectileIGC.cpp:120-230`, `Igc/shipIGC.cpp:1211-1334`;
  exact C# policies in `docs/parity/rs-h41-fire.csv`. Independent scratch/pristine
  Core differential, 1,200 live-sourced combat ticks, private weapon-class hashes,
  compiled mutants and allocation/performance proof: `tools/rs-fire-oracle/README.md`;
  tests `tests/Allegiance.Server.Rust.Tests/fire.rs` and
  `tests/Allegiance.Server.Rust.Tests/fire_alloc.rs`. Receipt:
  `docs/reports/RS_H41_WEAPONS_DAMAGE.md`. H42 expendables and H43 ejection/docking
  own their bodies through synchronous seams; no production backend is enabled.


- **Rust contact resolution (RS-H39)** — ordered body contacts and legacy/native
  queue modes in `src/Allegiance.Server.Rust/src/collision/contacts.rs`, with
  local-frame support separation in `src/Allegiance.Server.Rust/src/collision/contacts/separate.rs`.
  Native `Igc/shipIGC.cpp:479-616,935-1195` and `Igc/clusterIGC.cpp:255-357,592-706`;
  C# queue ties, projection debounce and newborn lifetime retests are classified
  in `docs/parity/rs-h39-contacts.csv`. Independent scratch/pristine Core proof,
  live-sourced stage/motion/contact chain and compiled controls:
  `tools/rs-contacts-oracle/README.md`; tests
  `tests/Allegiance.Server.Rust.Tests/contacts.rs` and
  `tests/Allegiance.Server.Rust.Tests/contacts_alloc.rs`. Receipt:
  `docs/reports/RS_H39_CONTACTS.md`. Damage requests use a synchronous owner seam;
  H41–H44 own damage, expendables, docking/rescue and transit; no backend enabled.

- **Rust scalar narrowphase (RS-H38)** — mixed-precision swept spheres, ordered CVH
  intervals/support, Gilbert/Johnson simplex and impact/sub-shape results in
  `src/Allegiance.Server.Rust/src/collision/narrowphase.rs` and
  `src/Allegiance.Server.Rust/src/collision/narrowphase/`; H20 support is prepared
  once, H37 candidate results reuse ordered bitwise geometry only within each call.
  Native `_Utility/HitTest.cpp:114-206,304-549,921-1136,1226-1948`; exact C# policies
  and diagnostic support witnesses are classified in `docs/parity/rs-h38-narrowphase.csv`.
  Scratch/pristine Core differential, live-sourced candidates, compiled mutants
  and allocation/performance proof: `tools/rs-narrowphase-oracle/README.md`;
  tests `tests/Allegiance.Server.Rust.Tests/narrowphase.rs` and
  `tests/Allegiance.Server.Rust.Tests/narrowphase_alloc.rs`. Receipt:
  `docs/reports/RS_H38_NARROWPHASE.md`. Contact resolution remains H39; no backend enabled.
- **Rust ship parts and resources (RS-H40)** — mount slots and legality, per-part state,
  ship mass, shield/energy/fuel/ammo accounting, cloak, cooldown and reload timers and
  first-fire eligibility in `src/Allegiance.Server.Rust/src/sim/equipment.rs`. The tick runs
  the C# `OnUpdate` leg order (energy → mounts → cloak → weapons → shield → afterburner fuel
  pass; `Igc/shipIGC.cpp:295-359`) through the H36 stage kernel with the H35 motion boundary
  consuming the equipment mass and afterburner fuel; the C# oracle keeps hull-only mass and
  the `nShots-- > 0` burst order (native part-mass accumulation `Igc/shipIGC.cpp:1468,1496`
  is deliberately not ported). Independent Core driver (production entrypoints only), raw-bit
  goldens, the RS-H36 1,200-tick live control stream, the 447-hull static slot-layout grid,
  compiled reload-order/mass mutants and zero-allocation proof:
  `tools/rs-equipment-oracle/README.md`; tests
  `tests/Allegiance.Server.Rust.Tests/equipment.rs` and
  `tests/Allegiance.Server.Rust.Tests/equipment_alloc.rs`. Receipt:
  `docs/reports/RS_H40_SHIP_PARTS_RESOURCES.md`. Projectile creation/damage is RS-H41;
  launcher subtypes await their decoded rows; no production backend is enabled.

- **Rust research, production and loadouts (RS-H49)** — bucket/development progress and
  completion (the tech-change reconcile with obsolete-development no-op completion and
  station-funding migration, `Igc/sideigc.h:611-675`), the development completion flow (new-bits-only
  tech masks, `DEV_COMPLETED(8)`, the attribute delta and the P845 station successor upgrade,
  `FedSrv.CPP:11259-11318`), drone and station production from completed buckets (the spawned-NPC
  registry and the RS-H46A builder hand-off record, `FedSrv.CPP:11343-11372,11518-11546`) and
  the ship loadout buy/swap/drop handlers with the hardpoint and successor gates
  (`Server.ShipCommands.cs`, `Igc/hullTypeIGC.h:163-213`) in
  `src/Allegiance.Server.Rust/src/rules/production.rs` (declared by the one added line in
  `src/Allegiance.Server.Rust/src/rules.rs`). Independent differential against the booted
  production C# (unchanged `Allegiance.Server` completion/loadout handlers + the real
  `Mission.Update` tick, frozen world facts re-asserted every run, per-side bucket-state SHA-256
  aggregates), a 2,400-tick live-sourced run on the RS-H36 recording cadence and compiled
  tech-mask-early/incompatible-part-accepted mutants: `tools/rs-production-oracle/README.md`.
  Receipt: `docs/reports/RS_H49_RESEARCH_PRODUCTION_LOADOUTS.md`. The spawned drones' flight
  behavior (ore sales, collisions, idle chatter) and the drop treasure legs stay with the sim
  sessions (RS-H46A/H45/H47); loss scoring/victory stay with RS-H51/RS-H52; no production
  backend is enabled.

- **Rust economy and paydays (RS-H48)** — player wallets and side treasuries, donate and
  request, payroll/payday timing and amounts (side-attribute and civilization multipliers),
  bucket purchases/debits and refunds in `src/Allegiance.Server.Rust/src/rules/economy.rs`
  (declared by the new `src/Allegiance.Server.Rust/src/rules.rs`). The payday cadence keeps
  phase (`FedSrv/fsmission.cpp:2253,2514-2519`), the payout splits the treasury by the side's
  player count with the `PAYDAY(114)` side broadcast and the auto-donate-target wallet credit
  (`fsmission.cpp:2294-2326`), bucket donations gate on the donating player's wallet and the
  side's `CanBuy` with the cap-at-owed refund (`FedSrv.CPP:7137-7211`,
  `Igc/bucketigc.h:281-293`), and auto-donate carries the chain resolution, the one-time gift
  and the donation-confidence leadership pass (`FedSrv.CPP:5516-5658`,
  `FedSrv/fsship.cpp:1293-1352`). Independent differential against the booted production
  C# (unchanged `Allegiance.Server` handlers + the real `Mission.Update` tick, frozen world
  facts re-asserted every run), a 2,400-tick live-sourced run on the RS-H36 recording
  cadence, compiled payday-interval/insufficient-funds mutants and a zero-allocation proof:
  `tools/rs-economy-oracle/README.md`; tests
  `tests/Allegiance.Server.Rust.Tests/economy.rs` and
  `tests/Allegiance.Server.Rust.Tests/economy_alloc.rs`. Receipt:
  `docs/reports/RS_H48_ECONOMY_PAYDAYS.md`. Completion effects beyond the money debit,
  combat and network projection stay out of scope; no production backend is enabled.

- **Rust treasure and goal objects (RS-H47)** — treasure spawn/respawn (weighted set choice,
  native placement/`TooClose` rejection, amount normalization, the fractional regeneration
  accumulator and the neutral artifact respawn), the analytical 10 units/s² drift and expiry,
  the swept pickup pass with its 128-unit indexed grid (domain bound, 512-cell cap, sorted
  candidates), ordered pickup candidates and winners, the award tree (cash wallet clamp for
  RS-H48, the one-shot part offer gate, the powerup pools through RS-H40, flag attribution),
  death drops and the flag/artifact secure counters in
  `src/Allegiance.Server.Rust/src/sim/treasure.rs` (declared by the new
  `src/Allegiance.Server.Rust/src/sim.rs` line). Native rules: `Igc/treasureIGC.cpp:18,46-92,193,215-277`,
  `Igc/missionigc.cpp:4125-4214`, `FedSrv.CPP:13111-13159,13562-13641,13847-13868`.
  Independent C#/Rust raw-bit differential over scripted tapes (simultaneous pickup, boundary
  sweep, artifact carry + death drop, flag capture, respawn timer edges, every kind) and a
  1,200-tick live-sourced run on the RS-H36 recording cadence, with a scalar brute-force grid
  reference, compiled swapped-candidate-order/skipped-boundary-check mutants and a
  zero-allocation proof: `tools/rs-treasure-oracle/README.md`; tests
  `tests/Allegiance.Server.Rust.Tests/treasure.rs` and
  `tests/Allegiance.Server.Rust.Tests/treasure_alloc.rs`. Receipt:
  `docs/reports/RS_H47_TREASURE_GOALS.md`. The native-order contact-queue consumer of the
  pickup rule ships as a pure gate function; weapons, AI and network projection stay out of
  scope; no production backend is enabled.

- **Rust combat aftermath (RS-H51)** — ship death with killer/assist credit and ejection to a
  lifepod, lives decrement and out-of-lives, partial-kill shares, station destruction and capture
  (ownership change, docked ships, ghost-pod relocation), rescue credit by ship and by station,
  scoring counters and the side departure / side-out facts in
  `src/Allegiance.Server.Rust/src/rules/loss.rs`. Native
  `FedSrv/FedSrv.CPP:11637-12085,12252-12273,13033-13076`, `FedSrv/fsmission.cpp:4783-4850,5318-5427`,
  `Igc/stationIGC.cpp`; C# policies are classified in `docs/parity/rs-h51-loss.csv`. Victory, ties
  and rotation stay with RS-H52; periodic/combat event fan-out beyond the ordered alerts stays with
  RS-H63. Strict C#/Rust raw-bit differential over the scripted and the live-sourced 1,200-tick
  tapes, compiled mutants and an allocation/timing proof (the module hot path is zero steady-state
  allocation): `tools/rs-loss-oracle/`. Receipt: `docs/reports/RS_H51_COMBAT_AFTERMATH.md`. No
  production backend is enabled.

- **Rust restart and rotation (RS-H52B)** — the game-over restart slice: the map / goal /
  civilization / home selection for every rotation mode (cycle and seeded random, with the
  C# draw order and one seed draw per match), the P598 auto-restart timer (warning,
  force-ready, cancel, start-countdown target), the successor world through the existing
  RS-H23 population path with the persistent mission RNG, the P884b per-world retirement
  rule, and the P480/P765/P807 peer migration with its rotation-plane packets, in
  `src/Allegiance.Server.Rust/src/rules/rotation.rs` and `rules/rotation/` (`select`,
  `restart`, `world`, `migrate`, `retire`). Native intent
  `FedSrv/fsmission.cpp:2604-2622,3490-3527,3539-3546`, `Igc/missionigc.cpp:3804-3828`,
  `FedSrv.CPP:8212-8241`; the rotations and the bounded migration are C#-port designs
  (P660/P811/P924/P929/P765/P884b), classified in `docs/parity/rs-h52b-rotation.csv`.
  Victory, ties and the GAME_OVER sequence stay with RS-H52A; the join burst body with
  RS-H53. Strict C#/Rust differential (selection receipts, successor seed and digest,
  migrated roster, retirement keys, ordered packets as raw hex, timeout-free clocks) and
  two compiled negative controls: `tools/rs-rotation-oracle/`. Receipt:
  `docs/reports/RS_H52B_RESTART_ROTATION.md`. No production backend is enabled.

- **Rotation seed draws (RS-F06)** — both rotation seed draws (the civ-seed stream,
  `Server.Lifecycle.cs:1427-1439`, and the rotation successor seed, `MapRotationConfig.cs:120`)
  are `Random.Next()` — one raw subtractive sample — not `Next(Int32.MaxValue)` through a
  double; the `seed-draw-divergence` rotation-oracle scenario pins a seed where the two differ.
  Receipt: `docs/reports/RS_F06_ROTATION_SEED_DRAWS.md`.

- **Rust visibility and discovery (RS-H50)** — the cross-side visibility sweep: per-model
  per-viewer-side `SeenBySide`/`GetCurrentEye` flags with the predictable (static) latch and
  the per-side last-spotter record, the own-side rule, the P856 allied instance and
  scan-sharing legs, the docked/boarded ship's flag loss, aleph-pair discovery, the P324
  every-tenth-pass cadence and the P1103 discovery latch in
  `src/Allegiance.Server.Rust/src/visibility/` (`state.rs`, `math.rs`, `sweep.rs`,
  `latch.rs`, declared by the existing `src/Allegiance.Server.Rust/src/visibility.rs`
  module lines). Native rules: `Igc/clusterIGC.cpp:347-357`, `FedSrv/FedSrv.CPP:10876-10945,
  11124-11126,10786-10800`, `Igc/stationIGC.h:308-328`, `Igc/shipIGC.h:341-369`,
  `Igc/probeigc.h:163-186`, `Igc/common.cpp:2324-2398`. Independent C#/Rust raw-bit
  differential over scripted tapes (cloak at the range edge, warp out/in, destroyed-ID reuse,
  ally sharing on/off, losing the last scanner, cadence boundaries, occlusion), a 1,200-tick
  live-sourced run on the RS-H36 clock/control cadence, compiled skipped-occlusion and
  early-latch-clear mutants, the private all-hull/all-station class sweep and a
  zero-allocation proof: `tools/rs-visibility-oracle/README.md`; tests
  `tests/Allegiance.Server.Rust.Tests/visibility.rs` and
  `tests/Allegiance.Server.Rust.Tests/visibility_alloc.rs`; parity ledger
  `docs/parity/rs-h50-visibility.csv`. Receipt: `docs/reports/RS_H50_VISIBILITY_DISCOVERY.md`.
  The training two-slot visibility slice (`Sector.TrainingVisibility.cs`) and the wire
  exports/refresh (RS-H61) stay out of scope; no production backend is enabled.

- **Rust broadphase and collider formation (RS-H37)** — exact scalar swept bounds,
  widest-axis sparse sweep and dense crossover, category predicates and registration-ordered
  candidates in `src/Allegiance.Server.Rust/src/collision/broadphase.rs`, with H20-borrowed
  hull state and five Sector formation modes in
  `src/Allegiance.Server.Rust/src/collision/broadphase/`. Native bounds/spatial intent:
  `_Utility/HitTest.cpp:14-110`, `_Utility/KDnode.cpp:238-331`; sweep/dense algorithms,
  category encoding, separate passes and ordinal order are C# port policies. Original-Core
  differential, pristine control, seeded quadratic checks, H36 live inputs, compiled mutants
  and zero-allocation measurements: `tools/rs-broadphase-oracle/README.md`; tests
  `tests/Allegiance.Server.Rust.Tests/broadphase.rs` and
  `tests/Allegiance.Server.Rust.Tests/broadphase_alloc.rs`. Receipt:
  `docs/reports/RS_H37_BROADPHASE.md`. H38/H39 own narrowphase/contacts; no backend enabled.

- **Rust sector stage order (RS-H36)** — serial mission/sector phases in
  `src/Allegiance.Server.Rust/src/sim/stages.rs`, with load-driven clock control in
  `src/Allegiance.Server.Rust/src/sim/stages/tidi.rs`: both ship-phase and collision-queue
  switches, live ship-sector references, sector plot decisions and model creation clocks, fresh
  phase snapshots and live membership rechecks, synchronous mutation
  callbacks, stable equal-deadline timers, oxygen/countdown/payday clocks and deferred position
  integration through H35 motion. Native order is `Igc/missionigc.cpp:3127-3185` and
  `Igc/clusterIGC.cpp:97-357`; legacy placement, f64 chunk math and TiDi are explicit
  C# port policies. Scratch-instrumented Core plus pristine-Core control, 1,200-tick
  live-sourced transcript, compiled mutants and allocation/performance proof:
  `tools/rs-stage-oracle/README.md`; tests `tests/Allegiance.Server.Rust.Tests/stages.rs`
  and `tests/Allegiance.Server.Rust.Tests/stages_alloc.rs`. Receipt:
  `docs/reports/RS_H36_SECTOR_STAGE_ORDER.md`. H37+ supply collision/damage/AI bodies
  through stage hooks; no production backend is enabled.

- **Rust ship motion (RS-H35)** — allocation-free scalar `Ship.ExecuteMove` /
  `ShipKinematics.Step` and turret movement in
  `src/Allegiance.Server.Rust/src/sim/motion.rs`, with row-basis/vector math in
  `src/Allegiance.Server.Rust/src/sim/motion/vector.rs`. H19 hull/part/side values resolve
  effective thrust/speed/turn limits; afterburner prediction preserves mount/fuel
  gates without consuming fuel. Scalar expression widths/order and raw NaN signs
  follow the C# oracle (native `Igc/shipIGC.cpp:2852-3054,1618-1702`). Independent
  Core driver, gzip goldens, selected real-recording controls, compiled math mutants,
  allocation/performance proof and V3 100k recipe: `tools/rs-motion-oracle/README.md`;
  tests `tests/Allegiance.Server.Rust.Tests/motion.rs` and
  `tests/Allegiance.Server.Rust.Tests/motion_alloc.rs`. Receipt:
  `docs/reports/RS_H35_SHIP_MOTION.md`. Position integration and stage order remain
  RS-H36; no production backend is enabled.

- **Rust UDP handshake and records (RS-H28)** — stateless endpoint-bound HMAC challenge/confirm,
  MTU/varint record packing and bounded reusable fragment assembly in
  `src/Allegiance.Server.Rust/src/net/udp_frame.rs` and
  `src/Allegiance.Server.Rust/src/net/udp_frame/records.rs`, with fixed-stack cookies in
  `src/Allegiance.Server.Rust/src/net/udp_frame/cookie.rs`; explicit clocks and OS/proof entropy,
  C# receive/refusal limits and exact expiry. Independent instrumented C# scripts, unchanged
  C# UDP loopback, real source mutations and allocation/timing recipes:
  `tools/rs-udp-oracle/README.md`; fixtures and tests:
  `tests/Allegiance.Server.Rust.Tests/udp_frame.rs` and
  `tests/Allegiance.Server.Rust.Tests/udp_alloc.rs`. Receipt:
  `docs/reports/RS_H28_UDP_HANDSHAKE_RECORDS.md`. ACK/retry clocks, traversal and workers remain
  RS-H29; no production backend or operator setting is enabled.

- **Rust UDP scheduling and traversal (RS-H29)** — selective ACKs, Karn RTT/RTO,
  bounded backoff, congestion/pacing and reusable retransmission storage in
  `src/Allegiance.Server.Rust/src/net/udp_schedule.rs`; bounded deadline heap,
  receive telemetry, STUN/observations/probes and direct-path/fallback policy in
  `src/Allegiance.Server.Rust/src/net/udp_schedule/`. H28 admission publication and
  retirement synchronize through an additive handoff API; H27 mux preserves opaque
  full-width source IDs. Independent live-C# copies, mirrored loss/reorder scripts,
  compiled source mutants and unchanged lossy-UDP/TCP-fallback peers:
  `tools/rs-udp-oracle/schedule/README.md`; readable packet/ACK trace:
  `tests/Allegiance.Server.Rust.Tests/fixtures/udp-schedule/loss-reorder.trace.md`.
  Receipt: `docs/reports/RS_H29_UDP_SCHEDULING_TRAVERSAL.md`. No production backend,
  service, dependency or operator setting is enabled.

- **`AllegianceCore.slnx`** — the .NET solution (all of `src/` plus the
  tested `tools/`).
- **`src/Allegiance.Core`** — the engine: simulation, wire protocol, data
  formats, static core, map generation. Referenced by everything.
- **`src/Allegiance.Server`** — the dedicated game server (world sim, players,
  bots, broadcast).
- **Dedicated Rust server port (RS2)** — C# behavior oracle, paired rig acceptance and whole-server fallback in
  [the port plan](docs/plans/RUST_SERVER_PLAN.md). The [Hermes sequence](docs/plans/rust-server/hermes-task-sequence.md)
  assigns the implementation sessions and Claude verification gates. The frozen oracle (RS-H01) is
  `tools/rs-oracle/manifest/manifest.json` (schema in `tools/rs-oracle/manifest/README.md`, private corpus as
  locators + hashes in `tools/rs-oracle/manifest/private-inputs.json`); the rule/wire/config/consumer crosswalk and
  the change ledger live in `docs/plans/rust-server/ledger/` (workflow: `docs/plans/rust-server/ledger/README.md`,
  rows: `docs/plans/rust-server/ledger/changes.csv`); drift is detected by `tools/rs-oracle/classify_changes.py`
  (generators `tools/rs-oracle/build_manifest.py` and `tools/rs-oracle/build_crosswalk.py`, tests under
  `tools/rs-oracle/tests`).
- **Rust server workspace (RS-H07)** — edition 2024, pinned Rust 1.95.0 and portable thin-LTO release
  profile in `src/Allegiance.Server.Rust/Cargo.toml` + `rust-toolchain.toml` in that directory;
  documented empty architecture boundaries in `src/Allegiance.Server.Rust/src/lib.rs`.
  `src/Allegiance.Server.Rust/Allegiance.Server.Rust.csproj` exposes explicit `CargoBuild` / `CargoTest`
  targets; ordinary solution builds skip Cargo. Dependency/license policy:
  `docs/plans/rust-server/DEPENDENCIES.md`, enforced by `src/Allegiance.Server.Rust/deny.toml`
  and `.github/workflows/rust.yml`. The dependency-free ALJ1 header/framing tool lives in
  `tools/rs-journal/` (usage: `tools/rs-journal/README.md`), with integration tests and sanitized
  synthetic fixtures under `tests/Allegiance.Server.Rust.Tests/`. Receipt:
  `docs/reports/RS_H07_WORKSPACE_CI.md`. No game logic or deployable Rust backend yet.
- **Rust flight command receipts (RS-H56)** — connection authority, timed pilot/turret poses,
  corrections, board/view/reload/order/wing/treasure commands and TrapHack handling in
  `src/Allegiance.Server.Rust/src/session/flight.rs` and its `flight/` submodules. Calls the
  existing motion, equipment, dock, transit, order and treasure owners; buy/swap/drop converge
  on `route_to_rules_production` for RS-H49. Native dispatch: `FedSrv/FedSrv.CPP:4851-4895,6385-6653,7264-7339`;
  C# policy differences: `docs/parity/rs-h56-flight.csv`. Pristine C# cross-check, literal
  tapes, 1,200-tick combat chain and compiled controls: `tools/rs-flight-oracle/README.md`;
  tests: `tests/Allegiance.Server.Rust.Tests/flight.rs`; receipt:
  `docs/reports/RS_H56_FLIGHT_COMMANDS.md`. RS-H56B routes authenticated buy/swap/drop
  into the public H49 owner through `src/Allegiance.Server.Rust/src/session/flight/production.rs`:
  docked buy refusals (buy remains available before start), started/flying swap/drop,
  H55 swap budget, ordered owner reply bytes with side/sector audiences, and the H47
  drop-amount/treasure hook after the echo. The Site hook returns the existing owner;
  its arguments remain unchanged. Full-outcome dispatcher tapes and dock-gate/missing-echo
  controls live in the same flight oracle; receipt `docs/reports/RS_H56B_PRODUCTION_ROUTING.md`.
  No production backend is enabled.
- **Rust reconnect grace and side departure (RS-H57)** — the session resume plane in
  `src/Allegiance.Server.Rust/src/session/resume.rs` and its `resume/` submodules (`model.rs`,
  `wire.rs`, `engine.rs`, declared by one line in `src/Allegiance.Server.Rust/src/session.rs`): grace leases on a drop,
  the park/resume decision (mission cookie, name key, P883 resume token, the parked verified
  account, the one-seat-per-name rule and the stale-match epoch guard), the same ship and its
  seat on a timely rejoin plus a WebSocket peer's P1023 pre-logon deadline, the per-tick
  expiry sweep (zero steady-state allocation), LOGOFF's immediate retirement, and the
  voluntary side departure (`MoveToTeamLobby` → `LeaveSideForSwitch`). Rotation's parked-seat
  drop calls RS-H52B's `rules::rotation::Retirement`; the victory plane stays RS-H51. Native
  has no reconnect grace (`FedSrv/FedSrv.CPP:4549-4566,5801`, `FedSrv/fsship.cpp:58-68`,
  `FedSrv/fsmission.cpp:848-1160`): the window, leases and token are port policy P813c/P966/
  P883/P1026, classified per row in `docs/parity/rs-h57-resume.csv`. Differential (committed
  scripts, world probe and goldens): `tools/rs-resume-oracle/`; tests:
  `tests/Allegiance.Server.Rust.Tests/resume.rs` and `resume_alloc.rs`; receipt:
  `docs/reports/RS_H57_RECONNECT_RETIREMENT.md`.
- **Rust packet framing and schema engine (RS-H08)** — packet framing and the FedMsg CRC in
  `src/Allegiance.Server.Rust/src/wire/frame.rs` (header `cbmsg`/`fmid`, multi-message walk, the
  256-message cap, the C# zero-id mapping, and every C# `FedCrcException` class/message), the
  declarative checked-field engine `schema!` in `src/Allegiance.Server.Rust/src/wire/schema.rs`
  (explicit offsets, declared padding, fixed arrays, `IB`/`CB` var tails, allocation-free decode
  and encode) and the three proofs (PING 35, SIDE_ATTRIBUTE_CHANGE 76, SET_BRIEFING_TEXT 9) in
  `src/Allegiance.Server.Rust/src/wire/messages.rs`. Independent C# corpus, drift check and
  benchmark recipe: `tools/rs-oracle/schema/README.md`; byte/outcome/negative-control tests
  `tests/Allegiance.Server.Rust.Tests/wire_schema.rs`; allocation proof
  `tests/Allegiance.Server.Rust.Tests/wire_alloc.rs`; offline benchmark
  `src/Allegiance.Server.Rust/examples/wire_bench.rs`; 157-row accounting sheet
  `docs/plans/rust-server/ledger/wire-accounting.csv`. Receipt:
  `docs/reports/RS_H08_PACKET_SCHEMA.md`. Per-ID schemas remain RS-H10+.
- **Rust compact ship primitives (RS-H09)** — the quantized ship-update field kinds of
  `src/Allegiance.Core/Wire/Compact/Quant.cs` as Rust types and `schema!` kinds in
  `src/Allegiance.Server.Rust/src/wire/compact.rs`: div-240 `Percent`, `ControlAxis`, `TurnRate`,
  the 5-byte `Velocity`, the packed-quaternion `OrientationQ`, the viewer-relative `TimeDelta` and
  `PositionDelta` (the `CompactPosition` signed-sqrt mapping), and the six-slot `Fractions`, plus
  the headerless `schema_record!` declarations of `ServerHeavyShipUpdate` (39 B) and
  `ServerActiveTurretUpdate` (16 B) and the composite `FM_S_HEAVY_SHIPS_UPDATE` (176) built from a
  per-viewer `ShipWireSnapshot`. `SINGLE_SHIP_UPDATE` (78) with its 47-byte absolute body and
  `bIsRipcording` is declared in `src/Allegiance.Server.Rust/src/wire/messages.rs`; the field-kind
  and record engine extensions live in `src/Allegiance.Server.Rust/src/wire/schema.rs`. Boundary /
  tie / sentinel / NaN corpus, the scalar bit/byte table and the composite rows:
  `tools/rs-oracle/schema/README.md` and `tools/rs-oracle/schema/corpus/compact-scalars.csv`;
  equality and negative controls `tests/Allegiance.Server.Rust.Tests/wire_compact.rs`, allocation
  proof `tests/Allegiance.Server.Rust.Tests/compact_alloc.rs`, offline timing
  `src/Allegiance.Server.Rust/examples/compact_bench.rs`. Receipt:
  `docs/reports/RS_H09_COMPACT_PRIMITIVES.md`; wire ids 78 and 176 are closed in
  `docs/plans/rust-server/ledger/wire-accounting.csv`. Other per-ID schemas remain RS-H10+.
- **Compact orientation f32 evaluation order (RS-F04)** — the non-trace
  radicand in `src/Allegiance.Server.Rust/src/wire/compact.rs` preserves
  `((1 + mii) - mjj) - mkk` from `Quant.cs:238-239` and native
  `zlib/quaternion.cpp:64-65`. C# generated travel regression and optional
  112,288-basis encode/decode sweep use
  `tests/Allegiance.Server.Rust.Tests/wire_compact.rs`; audit and reproduction:
  `docs/reports/RS_F04_COMPACT_ORIENTATION.md`; parity:
  `docs/parity/rs-f04-compact-orientation.csv`.
- **Rust wire ids 1–35 (RS-H10)** — every message of ids 1–35 except 26 (`EXPORT`, RS-H11), both
  directions where C# has both, as `schema!`/`schema_record!` declarations in
  `src/Allegiance.Server.Rust/src/wire/messages_001_035.rs`: the optional `LOGONREQ` tails
  (`P883` resume token, `P894` client version), the nullable `CHATMESSAGE` tail (`cb = 0`), the
  embedded `ServerSingleShipUpdate`/`ClientShipUpdate`/`DataShipIGC`/`DataTreasureIGC` records, the
  raw `loadout`/persist/rank/map/ship blobs and the format-only inactive rows (`POSTER`, no codec;
  `NEW_SHIP_INSTANCE`, legacy codec). The absent-var forms (`ztsn` `(0,0)`, `zts0` fixed-boundary,
  `blob`/`blobn`) live in `src/Allegiance.Server.Rust/src/wire/schema.rs`. Per-ID oracle sheet:
  `tools/rs-oracle/schema/corpus/schema-corpus.json` §`ids1_35` (literal bytes, decode values,
  refusal class+message, maximum strings/arrays); unchanged-client replay fixture
  `tests/Allegiance.Server.Rust.Tests/fixtures/wire-1-35-client-frames.json` extracted with
  `tools/rs-oracle/schema/extract_client_frames.py`; equality `tests/Allegiance.Server.Rust.Tests/wire_ids_1_35.rs`,
  allocation proof `tests/Allegiance.Server.Rust.Tests/wire_alloc.rs`, timing
  `src/Allegiance.Server.Rust/examples/ids_bench.rs`. Receipt:
  `docs/reports/RS_H10_WIRE_IDS_1_35.md`; the rows are closed in
  `docs/plans/rust-server/ledger/wire-accounting.csv`.
- **Rust EXPORT (wire id 26) (RS-H11)** — `FM_S_EXPORT` and its eight object subtypes in
  `src/Allegiance.Server.Rust/src/wire/export.rs`: the `schema!` envelope (`cbmsg`, `fmid = 26`,
  the `exportData` var item, the 4-byte `objecttype`) and the `schema_record!` payload structs of
  `OT_ship` (52-byte `DataShipIgc` + `PartData[]`), `OT_station`, `OT_mine`, `OT_probe`,
  `OT_asteroid`, `OT_warp`, `OT_buildingEffect` and `OT_cluster`, discriminated exactly as the C#
  clients discriminate them (offset-8 `objecttype`, then the codec's payload-shape checks;
  unknown types and messages under 12 bytes are skipped, not refused). Byte-exact C# writers are
  reproduced (zero-padded fixed names, `DataClusterIGC.activeF` forced false, `DataShipIGC`'s
  constant body fields). Per-subtype oracle sheet:
  `tools/rs-oracle/schema/corpus/schema-corpus.json` §`export26` (typical/minimal/maximal,
  refusals, dispatch outcomes); real server-outbound fixtures
  `tests/Allegiance.Server.Rust.Tests/fixtures/wire-26-export-frames.json` produced by
  `tools/rs-oracle/runner capture` on `tools/rs-oracle/runner/v1/exports.json`; equality
  `tests/Allegiance.Server.Rust.Tests/wire_export_26.rs`, allocation proof
  `tests/Allegiance.Server.Rust.Tests/wire_alloc.rs`, timing
  `src/Allegiance.Server.Rust/examples/export_bench.rs`. Receipt:
  `docs/reports/RS_H11_EXPORT_26.md`; the row is closed in
- **Rust wire ids 36–69 (RS-H12)** — every message of ids 36–69, both directions where C# has
  both, as `schema!`/`schema_record!` declarations in
  `src/Allegiance.Server.Rust/src/wire/messages_036_069.rs`: the lobby-control family
  (`LOCK_LOBBY`/`LOCK_SIDES`/`FORCE_TEAM_READY`/`SIDE_INACTIVE`), the side-join pair
  (`POSITIONREQ` 39/40 with their mismatched refusal texts, `POSITIONACK`, `DELPOSITIONREQ`), the
  ready family, the dock pair, `CHANGE_TEAM_CIV`/`AUTO_ACCEPT`, the station messages, the economy
  messages (`MONEY_CHANGE`/`BUCKET_DONATE`/`BUCKET_STATUS`/`PLAYER_DONATE`), the 864-byte
  `MISSIONDEF` (embedded 252-byte `MissionParams` block, per-side rosters, leaders and bitfield
  cells), `STATIONS_UPDATE`/`GAME_OVER_PLAYERS` (implicit-count record blobs) and `GAME_OVER`
  (six 60-byte `SideEndgameInfo` records + the NUL-terminated reason blob); `URLROOT` (36) is the
  shape-only inactive row (dead in native, no C# codec). Per-ID oracle sheet:
  `tools/rs-oracle/schema/corpus/schema-corpus.json` §`ids36_69` (`tools/rs-oracle/schema/Ids36To69.cs`);
  both-direction real-traffic replay fixture
  `tests/Allegiance.Server.Rust.Tests/fixtures/wire-36-69-server-frames.json` (RS-H05b rotation
  recording: inbound journal + the P603 `_testSendCapture` seam via
  `tools/rs-oracle/runner record --capture-s2c`, extracted with
  `tools/rs-oracle/schema/extract_server_frames.py`); equality
  `tests/Allegiance.Server.Rust.Tests/wire_ids_36_69.rs`, allocation proof
  `tests/Allegiance.Server.Rust.Tests/wire_alloc_36_69.rs`, timing
  `src/Allegiance.Server.Rust/examples/ids_36_69_bench.rs`. Receipt:
  `docs/reports/RS_H12_WIRE_IDS_36_69.md`; the rows are closed in
  `docs/plans/rust-server/ledger/wire-accounting.csv`.
- **Rust wire ids 70–112 (RS-H13)** — every message of ids 70–112, both directions where C# has
  both, as `schema!`/`schema_record!` declarations in
  `src/Allegiance.Server.Rust/src/wire/messages_070_112.rs`: variable/fixed armament
  (`FIRE_MISSILE` 70 with its 40-byte `MissileLaunchData[]` array, `FIRE_EXPENDABLE` 82/87,
  `TREASURE_SETS` 89 with its 32-byte `TreasureSet` records, `LOADOUT_CHANGE` 96 with the
  `ExpandedPartData`/`PassengerData` tails, `CREATE_CHAFF` 109), the warning/position/control records
  (`EJECT` 77, `SINGLE_SHIP_UPDATE` 78, `MISSILE_DESTROYED` 83, `SHIP_STATUS` 90 with its packed
  `ShipState` bitfield, `PROBES_UPDATE` 92 with the pack(1) 3-byte `ProbeState` stride, `ORDER_CHANGE`
  93, `ACTIVE_TURRET_UPDATE` 99 with the 16-byte `ClientActiveTurretUpdate`, `VIEW_CLUSTER` 104,
  `KILL_SHIP` 105), the join/economy/chat families (`SIDE_TECH_CHANGE` 75, `SIDE_ATTRIBUTE_CHANGE`
  76 (RS-H08), `JOINED_MISSION` 95, `TELEPORT_ACK` 102, `AUTODONATE` 112, `CHATBUOY` 108 with its
  `ChatData`+`DataBuoyIGC` block and absent-kept-absent `CB_ZTS` item); `ICQ_CHAT_ACK` (107) is the
  shape-only inactive row (dead in native, no C# codec). Per-ID oracle sheet:
  `tools/rs-oracle/schema/corpus/schema-corpus.json` §`ids70_112` (`tools/rs-oracle/schema/Ids70To112.cs`);
  real-traffic replay fixture
  `tests/Allegiance.Server.Rust.Tests/fixtures/wire-70-112-server-frames.json` (RS-H05b rotation +
  tie recordings: inbound journal + the P603 `_testSendCapture` seam via
  `tools/rs-oracle/runner record --capture-s2c`, extracted with
  `tools/rs-oracle/schema/extract_server_frames.py`); equality
  `tests/Allegiance.Server.Rust.Tests/wire_ids_70_112.rs`, allocation proof
  `tests/Allegiance.Server.Rust.Tests/wire_alloc_70_112.rs`, timing
  `src/Allegiance.Server.Rust/examples/ids_70_112_bench.rs`. Receipt:
  `docs/reports/RS_H13_WIRE_IDS_70_112.md`; the rows are closed in
- **Rust wire ids 113–166 (RS-H14)** — every message of ids 113–166, both directions where C# has
  both, as `schema!`/`schema_record!` declarations in
  `src/Allegiance.Server.Rust/src/wire/messages_113_166.rs`: the 256-byte `MISSIONPARAMS` (113 —
  every `MissionParams` bitfield, sentinel/money value and per-side array, with `decode_params`
  decoding the bare 252-byte block MISSIONDEF embeds at its offset 4, closing the RS-H12
  deferral), the economy messages (`PAYDAY`/`SET_MONEY`/`AUTODONATE`), the leadership pair
  (`SET_TEAM_LEADER`/`SET_MISSION_OWNER`) and `JOIN_SIDE`, the quit pair (`QUIT_MISSION`/`QUIT_SIDE`
  with their CB_ZTS tails), the header-only `ENTER_GAME`/`START_GAME`, `RELOAD` (the maximal
  `ReloadData` arrays with the C# stride/span refusals), `GAME_STATE`/`GAIN_FLAG`, the treasure
  round trip (`ACQUIRE_TREASURE`/`TREASURE_ACK`/`ADD_PART`) and `ENTER_LIFEPOD`; `MUTE` (117),
  `SET_TEAM_INVESTOR` (122) and `THREAT` (131) are the shape-only inactive rows (dead in native,
  no C# codec; 122 carries its native `sideID`/`shipID` shape, 131 only header framing because
  native comments it out). Per-ID oracle sheet: `tools/rs-oracle/schema/corpus/schema-corpus.json` §`ids113_166`
  (`tools/rs-oracle/schema/Ids113To166.cs`); real-traffic replay fixture
  `tests/Allegiance.Server.Rust.Tests/fixtures/wire-113-166-server-frames.json` (RS-H05b rotation
  recording, outbound frames through the P603 `_testSendCapture` seam via
  `tools/rs-oracle/runner record --capture-s2c --s2c-range 113-166`, extracted with
  `tools/rs-oracle/schema/extract_server_frames.py --lo 113 --hi 166`; the inbound tape carries no
  113–166 fmid, so the client→server direction is proven by the sheet alone); equality
  `tests/Allegiance.Server.Rust.Tests/wire_ids_113_166.rs`, allocation proof
  `tests/Allegiance.Server.Rust.Tests/wire_alloc_113_166.rs`, timing
  `src/Allegiance.Server.Rust/examples/ids_113_166_bench.rs`. Receipt:
  `docs/reports/RS_H14_WIRE_IDS_113_166.md`; the rows are closed in
  `docs/plans/rust-server/ledger/wire-accounting.csv`.
- **Rust wire ids 167–200 (RS-H15)** — every message of ids 167–200, both directions where C# has
  both, as `schema!`/`schema_record!` declarations in
  `src/Allegiance.Server.Rust/src/wire/messages_167_200.rs`: the ship-update pair
  (`LIGHT_SHIPS_UPDATE` 175 with its inactive-turret/light-ship blob pair and the RS-H09
  `HEAVY_SHIPS_UPDATE` 176 composite reused, not re-declared), `ASTEROIDS_UPDATE` (179, the 13-byte
  pack(1) `AsteroidState` records), the map/spectator handshake (`VIEW_CLUSTER` 177), boarding
  (`BOARD_NACK` 178), the interrupted-build notice (`BUILDINGEFFECT_DESTROYED` 181), the economy
  request (`REQUEST_MONEY` 182), the rejected-pose reply (`SHIP_RESET` 183 with the 47-byte absolute
  `ServerShipUpdate` record + cookie), the ripcord family (`RIPCORD_REQUEST`/`ACTIVATE`/`DENIED`/
  `ABORTED` 184–187 incl. the legacy `NA` cancel form), `WARP_BOMB` (188), the promote pair (189/190),
  `CREATE_BUCKETS` (191, the two 50-byte tech masks), `RELAUNCH_SHIP` (192, the loadout blob reusing
  the RS-H10 `ExpandedPartData`), the player-pings pair (`PINGDATA`/`REQPINGDATA` 194/195), the
  alliance pair (`CHANGE_ALLIANCE`/`CHANGE_ALLIANCES` 196/197), `ASTEROID_MINED` (198),
  `HIGHLIGHT_CLUSTER` (199) and the `-1`-terminated `CLUSTERINFO` (200) graph; `ASTEROID_DRAINED`
  (180) and `BANDWIDTH` (193) are the shape-only inactive rows (no C# codec; 180 keeps the live
  native declaration, 193 only header framing because native comments it out). Per-ID oracle sheet:
  `tools/rs-oracle/schema/corpus/schema-corpus.json` §`ids167_200`
  (`tools/rs-oracle/schema/Ids167To200.cs`); real-traffic replay fixture
  `tests/Allegiance.Server.Rust.Tests/fixtures/wire-167-200-server-frames.json` (RS-H05b rotation
  recording, outbound frames through the P603 `_testSendCapture` seam via
  `tools/rs-oracle/runner record --capture-s2c --s2c-range 167-200`, extracted with
  `tools/rs-oracle/schema/extract_server_frames.py --lo 167 --hi 200`; the inbound tape carries no
  167–200 fmid, so the client→server direction is proven by the sheet alone); equality
  `tests/Allegiance.Server.Rust.Tests/wire_ids_167_200.rs`, allocation proof
  `tests/Allegiance.Server.Rust.Tests/wire_alloc_167_200.rs`, timing
  `src/Allegiance.Server.Rust/examples/ids_167_200_bench.rs`. Receipt:
  `docs/reports/RS_H15_WIRE_IDS_167_200.md`; the rows are closed in
  `docs/plans/rust-server/ledger/wire-accounting.csv`.
- **Rust wire extensions and the coverage join (RS-H16)** — the 21 port-only extension ids above
  native's real FMID range (204–208, 211, 213–218, 220, 221, 853, 991–996), both directions where
  C# has both, as `schema!`/`schema_record!` declarations and hand-written yokes in
  `src/Allegiance.Server.Rust/src/wire/extensions.rs`: the owner-only per-tick channels
  (`MISSILE_LOCK_UPDATE` 204, `OWN_SHIP_MINING_UPDATE` 206, `MISSILE_TRACK_WARNING_UPDATE` 208,
  `SHIP_WARNING_UPDATE` 218, `OWN_SHIP_CLOAK_UPDATE` 220), the missile-state stream
  (`MISSILE_UPDATE` 205, the ib-ignored var-item blob of 32-byte `MissileStateRecord`s), the combat
  VFX/attribution set (`EXPLOSION_EVENT` 207, `PROJECTILE_HULL_HIT` 213, `COLLISION_EVENT` 216,
  `VICTIM_DAMAGED` 217), `GUNFIRE_BATCH` (221, the tagged ordered record batch whose expansion is
  exactly the individual 12/213 messages — the legacy 12 ↔ 213 equivalence rows),
  `SIDE_ROSTER` (211, the pre-P864b 6-byte-header sniff), `CLUSTER_WARNING_UPDATE` (214),
  `QUEUED_COMMAND_UPDATE` (215), `MINE_STRENGTH` (853), `TIMESCALE_UPDATE` (991), the
  research-showcase trio (`RESEARCH_BRIEFING` 992 / `RESEARCH_PRODUCTION` 993 /
  `SHOWCASE_FINALE_REQUEST` 994 with the client→server finale epoch), `LAST_BASE_NOTICE` (995) and
  `MISSION_BRIEFING_INFO` (996); 992/996 are Brotli+JSON yokes over the envelope + the borrowed
  payload (no dependency, no allocation). Per-ID oracle sheet:
  `tools/rs-oracle/schema/corpus/schema-corpus.json` §`extensions`
  (`tools/rs-oracle/schema/Extensions.cs`); combat-traffic fixture
  `tests/Allegiance.Server.Rust.Tests/fixtures/wire-extensions-combat-frames.json` (two RS-H05b
  config-boot record runs on `tools/rs-oracle/runner/v1/combat.json` / `combat-serial.json`,
  `--script combat`, outbound frames through the P603 `_testSendCapture` seam, extracted with the
  additive `--range` flag of `tools/rs-oracle/schema/extract_server_frames.py`; the inbound tape
  carries no fmid in the captured ranges, so the client→server extensions are proven by the sheet
  alone); equality `tests/Allegiance.Server.Rust.Tests/wire_extensions.rs`, allocation proof
  `tests/Allegiance.Server.Rust.Tests/wire_alloc_extensions.rs`, timing
  `src/Allegiance.Server.Rust/examples/extensions_bench.rs`. The coverage join — one row per
  crosswalk id (declaration path, corpus section/rows, real-traffic frames by direction,
  negative-control presence, inactive flag, producers) — is generated by
  `tools/rs-oracle/schema/coverage.py` into
  `docs/plans/rust-server/ledger/wire-coverage.csv` and pinned by
  `tests/Allegiance.Server.Rust.Tests/wire_coverage.rs`. Receipt:
  `docs/reports/RS_H16_WIRE_EXTENSIONS_COVERAGE.md`; the 21 rows are closed in
  `docs/plans/rust-server/ledger/wire-accounting.csv` (no `pending H10+` remains).
- **Rust config compatibility (RS-H17)** — the real C# config-only oracle in
  `tools/rs-oracle/config-dump/` exports DTO defaults and canonical resolved settings;
  `tools/rs-oracle/config/` holds the versioned schema, 353-row runtime supported/refused
  manifest, drift checker and SPDX generator. Rust parsing, CLI aliases, per-setting
  env precedence, validation and startup refusal live in
  `src/Allegiance.Server.Rust/src/config.rs` and its `config/` modules.
  `tests/Allegiance.Server.Rust.Tests/config_compat.rs` compares the public config fixtures
  byte for byte. The normal server's grammar is shared through
  `src/Allegiance.Server/ServerConfigArguments.cs`; CPU/path/boot seams are default-inactive.
  Report: `docs/reports/RS_H17_CONFIG_COMPAT.md`. Runtime consumers remain refused until
  implemented; `--print-config` is available without starting a backend.
- **Rust IGC framing and static tables I (RS-H18)** — borrowed plain framing and explicit
  rolling-XOR body decryption in `src/Allegiance.Server.Rust/src/data/igc.rs`;
  fixed-width constants, hulls/hardpoints, all five part tails and compact launchers in
  `src/Allegiance.Server.Rust/src/data/core_parts.rs`. Cold records use contiguous rows
  plus ID-to-index maps; raw IEEE bits and typed masks survive decoding. Canonical
  RS-H06 row bytes/hashes live in `src/Allegiance.Server.Rust/src/data/canonical.rs`;
  the offline dump/benchmark example is `src/Allegiance.Server.Rust/examples/igc_tables.rs`.
  Public equality/refusal tests: `tests/Allegiance.Server.Rust.Tests/igc_tables.rs`;
  public/private oracle drift and explicit missing-corpus skips:
  `tests/Allegiance.Server.Rust.Tests/test_igc_oracle.py`, driven by
  `tools/rs-igc-oracle/check.py`. Recipe and allocation methodology:
  `tools/rs-igc-oracle/README.md`; receipt: `docs/reports/RS_H18_IGC_TABLES_I.md`.
  Other catalogs/geometry remain RS-H19/20; no runtime backend is enabled.
- **Rust CVH hull geometry (RS-H20)** — borrowed text/frame names, raw-float decode and flat
  vertex/adjacency slabs in `src/Allegiance.Server.Rust/src/data/cvh.rs`; immutable model/type
  geometry and C# bay/muzzle cache semantics in `src/Allegiance.Server.Rust/src/data/cvh/geometry.rs`.
  Canonical dumps: `src/Allegiance.Server.Rust/src/data/cvh/dump.rs`; offline dump/benchmark:
  `src/Allegiance.Server.Rust/examples/cvh_geometry.rs`. Independent C# fixtures, drift/private
  digest checker and allocation recipe: `tools/rs-cvh-oracle/README.md`; equality/refusal tests:
  `tests/Allegiance.Server.Rust.Tests/cvh_geometry.rs`. Receipt and V2 digest list:
  `docs/reports/RS_H20_HULL_GEOMETRY.md`. No collision simulation or runtime backend is enabled.
- **Rust static tables II and catalogs (RS-H19)** — complete fourteen-table cores and ordered
  map records in `src/Allegiance.Server.Rust/src/data/catalog.rs`, with remaining native
  field layouts in `src/Allegiance.Server.Rust/src/data/records.rs`; reuses H18 dense
  tables, raw float/ASCII/mask fields and canonical bytes. Maps/ranks parsing and selection:
  `src/Allegiance.Server.Rust/src/data/catalog_files.rs`; strict authored research plans,
  prerequisite validation and fallback generation: `src/Allegiance.Server.Rust/src/data/research.rs`.
  Explicit named cache leases and version probes: `src/Allegiance.Server.Rust/src/data/core_cache.rs`.
  Independent equality/refusal and ownership tests:
  `tests/Allegiance.Server.Rust.Tests/catalog_tables.rs`; the existing
  `tools/rs-igc-oracle/` checker and benchmark also cover all H19 tables/catalogs.
  Receipt: `docs/reports/RS_H19_TABLES_II_CATALOGS.md`; no map bootstrap or runtime backend.
- **Rust authored-map bootstrap (RS-H21)** — borrowed decoded map/core data, ordered boot
  lists, warp destinations, exact refusals, home/civ/tech resolution, station compatibility,
  debug topology and docked initial-miner descriptors in
  `src/Allegiance.Server.Rust/src/data/file_map.rs`. H17 config projection:
  `src/Allegiance.Server.Rust/src/data/file_map/options.rs`; canonical boot tables:
  `src/Allegiance.Server.Rust/src/data/file_map/dump.rs`; offline dump/benchmark:
  `src/Allegiance.Server.Rust/examples/file_map.rs`. The existing C# IGC oracle is extended
  by `tools/rs-igc-oracle/H21.cs`, with independent fixtures and tests in
  `tests/Allegiance.Server.Rust.Tests/file_map.rs`; drift/private checks and performance
  recipes remain in `tools/rs-igc-oracle/README.md`. Receipt and per-map digests:
  `docs/reports/RS_H21_FILE_MAPS.md`. Generated topology is provided by H22; population is completed by H23;
  no sim tick, client, listener or running backend is added.
- **Rust generated topologies and seeded RNG (RS-H22)** — all fifteen native map families,
  ordered sectors/side IDs/warp pairs and C# decoration draws in
  `src/Allegiance.Server.Rust/src/data/topology.rs` and `src/Allegiance.Server.Rust/src/data/topology/links.rs`.
  Allocation-free explicit-seed .NET compatibility (also reused by H21 civ draws):
  `src/Allegiance.Server.Rust/src/data/net_random.rs`. Raw-bit graph/transcript dumps:
  `src/Allegiance.Server.Rust/src/data/topology/dump.rs`; offline tool:
  `src/Allegiance.Server.Rust/examples/topology.rs`. Independent C# oracle and performance recipe:
  `tools/rs-igc-oracle/H22.cs`, `tools/rs-igc-oracle/topology_bench.py`; tests:
  `tests/Allegiance.Server.Rust.Tests/net_random.rs`, `tests/Allegiance.Server.Rust.Tests/topology.rs`.
  Receipt: `docs/reports/RS_H22_GENERATED_TOPOLOGIES.md`. The caller retains its RNG at the
  pre-population boundary consumed by H23; no running backend.
- **Rust complete map population (RS-H23)** — generated starbases/garrisons and native resource/generic
  rocks in `src/Allegiance.Server.Rust/src/data/population.rs`, continuing H22's retained RNG;
  shared authored empty-sector fill, goals, artifacts and weighted treasures in
  `src/Allegiance.Server.Rust/src/data/population/treasures.rs`. Resolved config projection:
  `src/Allegiance.Server.Rust/src/data/population/options.rs`; complete boot/raw rows and separate
  map/mission draw streams: `src/Allegiance.Server.Rust/src/data/population/dump.rs`.
  `src/Allegiance.Server.Rust/src/data/file_map.rs` now returns populated authored or generated
  worlds; its explicit bootstrap snapshot preserves the historical H21 fixture boundary.
  Independent oracle/phase benchmark: `tools/rs-igc-oracle/H23.cs`,
  `tools/rs-igc-oracle/H23Benchmark.cs`, `tools/rs-igc-oracle/population_bench.py`; equality and
  negative controls: `tests/Allegiance.Server.Rust.Tests/population.rs`. Receipt and private
  digests: `docs/reports/RS_H23_MAP_POPULATION.md`. No sim tick or runtime backend is enabled.
- **Rust fixed-time owner and arenas (RS-H24)** — contiguous generation handles and explicit
  registration order in `src/Allegiance.Server.Rust/src/world/arena.rs`, C# short-ID wrap,
  collision skip and exhaustion in `src/Allegiance.Server.Rust/src/world/ids.rs`, H23 boot
  ownership and cookie/incarnation-scoped lookup in `src/Allegiance.Server.Rust/src/world.rs`.
  `src/Allegiance.Server.Rust/src/tick.rs` owns the fixed clock, ordered phase/control callbacks,
  publication reuse barriers, empty-world rotation and shutdown. Independent production C#
  oracle and recipes: `tools/rs-igc-oracle/H24.cs`, `tools/rs-igc-oracle/check_h24.py`,
  `tools/rs-igc-oracle/tick_owner_bench.py`; equality/epoch/negative controls:
  `tests/Allegiance.Server.Rust.Tests/tick_owner.rs`. Receipt:
  `docs/reports/RS_H24_TICK_OWNER_ARENA.md`. No simulation content, connected-player migration,
  journal integration or runtime backend is enabled. The change classifier accepts `--to WORKTREE`
  to classify uncommitted work as `PENDING` without touching the Git index.
- **Rust TCP admission and read path (RS-H25)** — test/oracle-only nonblocking listener,
  exact-IP pending/live caps, UTF-8 greeting, strict idle/first-byte/frame deadlines and
  reusable checked body scratch in `src/Allegiance.Server.Rust/src/transport/tcp_read.rs`.
  Borrowed packet callbacks feed H08 `Frame`; H26 owns retained ingress bytes and H27 egress.
  Independent production C# loopback timeline, unchanged Bot logon and mutation checks:
  `tools/rs-tcp-oracle/README.md`; Rust tests `tests/Allegiance.Server.Rust.Tests/tcp_read.rs`;
  proof/benchmark endpoint `src/Allegiance.Server.Rust/examples/tcp_read.rs`.
  Receipt: `docs/reports/RS_H25_TCP_ADMISSION.md`. No production listener/backend or IO runtime is enabled.
- **Rust TCP output and transport mux (RS-H27)** — cloneable IO-free producers, shared immutable
  frame slabs, ordered/keyed/park lanes, pooled and legacy socket completion, gather batches,
  partial offsets, queue high-water counts and bounded close-after-flush in
  `src/Allegiance.Server.Rust/src/net/writer.rs`; full-width listener routing and never-reused
  outer IDs in `src/Allegiance.Server.Rust/src/net/mux.rs`. Independent production C# scripts,
  real loopbacks, unchanged Bot receive proof and compiled mutants:
  `tools/rs-output-oracle/README.md`; Rust behavior/retention and allocation tests:
  `tests/Allegiance.Server.Rust.Tests/writer.rs`, `tests/Allegiance.Server.Rust.Tests/writer_alloc.rs`.
  Receipt: `docs/reports/RS_H27_TCP_OUTPUT_MUX.md`. No production listener, IO runtime,
  game handlers, journal integration or backend is enabled.
- **Rust ordered ingress (RS-H26)** — per-peer byte/event reservations, owned/borrowed pooled bodies,
  worker predecode publication, frozen arrival/readiness cutoffs, rotating fair selection and peer/FIFO
  delivery in `src/Allegiance.Server.Rust/src/net/ingress.rs`. Cloneable IO producers feed one tick owner;
  nested drains own independent batches and isolate handler failures. Independent production C# action
  tapes and unchanged Bot/H25 loopback: `tools/rs-ingress-oracle/README.md`; equality/concurrency/retention
  tests `tests/Allegiance.Server.Rust.Tests/ingress.rs`, allocation proof
  `tests/Allegiance.Server.Rust.Tests/ingress_alloc.rs`; proof endpoint and Release benchmark
  `src/Allegiance.Server.Rust/examples/ingress.rs`. Receipt:
  `docs/reports/RS_H26_ORDERED_INGRESS.md`. Native message ownership/serialization is
  `_Utility/Messages.cpp:278-329,916-935,1012-1022`; budgets/fairness are C# port policies.
  Handler-specific semantics remain H34+; no production backend or Rust journal integration.
- **Wire and decoded-table fixture bundle (RS-H06)** — the versioned public corpus in
  `tools/rs-oracle/bundles/v1/` carries source-extracted independent Wire goldens,
  production examples for all codecs, numeric-only captured bytes, CRC/boundary/error
  and offline dispatcher outcomes, canonical synthetic core/map table manifests and
  legacy ALR replay. Contract: `tools/rs-oracle/bundles/README.md` + `tools/rs-oracle/bundles/schema.v1.json`;
  generator: `tools/rs-oracle/bundle-export/bundle-export.csproj`; CI drift checker:
  `tools/rs-oracle/bundles/check.py`. Private inputs use the RS-H01 locator, produce
  local counts/IDs/hashes only, and explicitly skip when missing. Rust integrity/CRC
  smoke: `tests/Allegiance.Server.Rust.Tests/bundle_reader.rs`; report:
  `docs/reports/RS_H06_FIXTURE_EXPORT.md`. No Rust packet/data codec or game rule added.
- **Tick-input journal (RS-H02)** — the opt-in, default-off recorder of what the C# host admitted and selected each
  drain, and the replay that proves a second C# process reproduces the selected stream byte for byte (plan §4 "Tick
  journal"). Writer: `src/Allegiance.Server/InboundJournal.cs` attached to `ServerHost.Journal` (one null test per
  event when off); switch `journal.enabled` / `journal.path` in `src/Allegiance.Server/ServerConfig.cs` or
  `ALLEGIANCE_INBOUND_JOURNAL`. Format (binary, length-delimited, little-endian, versioned) and field-level C#/native
  provenance: `tools/rs-oracle/journal/README.md` + `schema.v1.json`; reader/replay/CLI (`verify`, `dump`, `record`,
  `bench`): `tools/rs-oracle/journal-replay.csproj` (`tools/rs-oracle/journal-replay/`). Typed extension records for
  RS-H03 (time/RNG) and RS-H04 (state/offer hashes) are already in the schema. Tests:
  `tests/Allegiance.Core.Tests/Transport/RSH02JournalTests.cs`. Report: `docs/reports/RS_H02_INPUT_JOURNAL.md`.
- **Time/RNG tape (RS-H03)** — the typed clock and random-draw half of the RS-H02 journal: every
  sim-affecting RNG draw and clock read the server process makes is written as an `RngDraw` (0x0101,
  stream/site/ordinal/operation/arguments/result bits) or `TimeSample` (0x0100, source/site/raw bits)
  record under the same opt-in switch, so a replay feeds the same entropy back. Seam:
  `src/Allegiance.Core/Determinism/` (`RecordingRandom`/`PlaybackRandom`, `TapeClock`, `Rng`,
  `TapeSites`, `TapeStreams`); the wrappers draw from the same `System.Random` instance, so a
  recorder-off run is byte-identical to master and pays one type/null test per draw. Site inventory
  with stream, operation/bounds, seeding, disposition (`taped`/`diagnostic`/`security`) and native
  cite: `tools/rs-oracle/tapes/SITES.md` + `sites.csv` (regenerated by `gen_sites.py`). Format v2
  fields: `tools/rs-oracle/journal/README.md` + `schema.v2.json`. Tests:
  `tests/Allegiance.Core.Tests/Determinism/RSH03TapeTests.cs`. Report:
  `docs/reports/RS_H03_TIME_RNG_TAPES.md`.
- **State and output hashes (RS-H04)** — the output half of the differential proof: a canonical,
  versioned, little-endian, length-delimited serialization of mission state hashed **per phase**
  (drain, model, resolution, rules, visibility, encode) and **per component family** (ships,
  stations, rocks, ordnance, treasures, warps, sides, mission; family 0 = whole world), a rolling
  **per-recipient offer** digest of every packet a tick offered (lane, guarantee, key, bytes
  including padding and CRC, flush/close order), and an **ordered callback-sequence** digest.
  They are the reserved journal records `StateHash` 0x0200 / `OfferHash` 0x0201 under the same
  opt-in switch (`ALLEGIANCE_INBOUND_JOURNAL`; no second switch, no format bump — `stage` is
  `(phase << 4) | family`). Writer: `src/Allegiance.Core/Determinism/StateCanon.cs` (serializer +
  digest, raw IEEE bits, ids as the only ordering key) and
  `src/Allegiance.Server/Server.TickHashes.cs` (recorder, phase hooks, offers, callbacks). Phase
  boundaries: `Server.Broadcast.cs` SimPass, `Mission.Update`, `Sector.Update` (`clusterIGC.cpp`
  :243/:255-357, `missionigc.cpp:3127-3185`). Spec: `tools/rs-oracle/state/README.md` +
  `schema.json`. Proof runner (two fresh OS processes):
  `tools/rs-oracle/state-hash-runner` (`Scenario.cs` shared with the test). Tests:
  `tests/Allegiance.Core.Tests/Determinism/RSH04StateHashTests.cs`. Report:
  `docs/reports/RS_H04_STATE_OUTPUT_HASHES.md`.
- **Differential replay driver (RS-H05)** — the machine that drives two fresh processes from one tape, one
  logical tick at a time, and stops at the first divergence. Record side: `tools/rs-oracle/runner/` (`record`
  writes the tape; `host` is the stdin/stdout child: `step`/`checkpoint`/`dump`/`quit`). Driver:
  `tools/rs-oracle/runner/Driver.cs` (admission → RS-H04 phase hashes in stage order → offers → callbacks,
  last common checkpoint, bisect by replay from boot, field/byte drill-down, prefix reduction). Checkpoints:
  `tools/rs-oracle/checkpoint/Checkpoint.cs`; diff and field/offer drill-down: `tools/rs-oracle/diff/`
  (`FirstDiff.cs`, `AljRecords.cs`). Inputs beyond the wire are journal format v3 records written by
  `src/Allegiance.Server/InboundJournal.Externals.cs` (console, HTTP, writer progress/barrier, timer,
  cancellation, late predecode-ready) and served on replay; test-only seams live in
  `src/Allegiance.Server/Server.Replay.cs`. Both drain sides: the default pre-selection replay re-runs the
  scheduler, `--selected-only` applies the recorded selection directly. Commands/manifests for Claude's V1
  gate: `tools/rs-oracle/runner/V1.md`. Tests:
  `tests/Allegiance.Core.Tests/Determinism/RSH05ReplayTests.cs`. Report:
  `docs/reports/RS_H05_REPLAY_DRIVER.md`.
- **Config-boot differential replay (RS-H05b)** — the V1 rows are recorded from a **real server boot**, not
  a synthetic world: `tools/rs-oracle/runner/ConfigBoot.cs` loads the fixed `server.json` (configs under
  `tools/rs-oracle/runner/v1/`), imposes the seed, connects in-repo `Allegiance.Bot` clients on the real TCP
  transport, and writes the tape plus a sidecar (`<tape>.json`: config SHA-256, seed, ticks, build) that a
  replay must match or refuses (exit 3, `CONFIG-MISMATCH`). The replay boots the same config with
  `Server.TestReplayNoListener` (no socket, `TcpTransport.BeginHostWithoutListener`) and injects only the taped
  arrivals/externals; every mission-stream draw comes from the config + seed (`SimulationRandom = new
  Random(seed)`, `Server.Lifecycle.cs:78,928,1515,1642`). Situations: tie drains, cross-sector transfers, queue
  refusal/carry, rotation. Recorder seams: `src/Allegiance.Server/Server.Replay.cs`. Hand-off:
  `tools/rs-oracle/runner/V1.md`. Tests:
  `tests/Allegiance.Core.Tests/Determinism/RSH05bConfigBootTests.cs`. Report:
  `docs/reports/RS_H05B_CONFIG_BOOT_REPLAY.md`.
- **`src/Allegiance.Lobby`** — the server-directory web app.
- **`src/Allegiance.ClientCore`** — headless client world-state (session,
  flight prediction, replay).
- **Browser preview (P1046)** — separate single-threaded KNI/Blazor viewer in
  `src/Allegiance.ClientCore.Browser/Allegiance.ClientCore.Browser.csproj`; no desktop
  Game assembly dependency. The async verified artwork contract/loader is
  `src/Allegiance.ClientCore.Browser/Assets/PreviewAssets.cs`, with the versioned
  allow-list in `src/Allegiance.ClientCore.Browser/wwwroot/asset-manifest.json`.
  Default-off `BrowserPreview:Enabled` and bundle/artwork settings live in
  `src/Allegiance.Lobby/BrowserPreview/BrowserPreviewSettings.cs`; scoped hosting
  in `src/Allegiance.Lobby/BrowserPreview/BrowserPreviewHosting.cs` serves only
  the configured prefix (`/play/preview/` by default; `/play` on the public host) before the API limiter. Publish with
  `scripts/publish-browser-preview.sh`; optional compose exporter and setup in
  `docker/README.md`. Report: `docs/reports/BROWSER_PREVIEW_P1046.md`.
- **Direct browser server transport (P1048)** — default-off `webSocket` JSON
  settings in `src/Allegiance.Server/Transport/WebSocketConfig.cs`; Kestrel-based
  `src/Allegiance.Server/Transport/WebSocketServerTransport.cs` accepts binary
  `allegiance-fed-v1` FedPackets through the existing tick-owned ingress and
  identity dispatcher. Bounded admission and send queues live beside it;
  `src/Allegiance.Core/Transport/ServerTransportMux.cs` maps full-width listener
  IDs without reserved bits. WS sources use the lobby's explicit one-hop
  `KnownProxies` policy and never receive loopback privileges. No browser client
  join is enabled. Operator setup: `docker/README.md`; evidence:
  `docs/reports/BROWSER_WS_TRANSPORT_P1048.md`. Reproduce native-binary and
  embedded-runtime proofs with `tools/p1048-ws-proof/Program.cs`.
- **Browser WebSocket join (P1048B)** — shared asynchronous client
  `src/Allegiance.Core/Transport/WebSocketTransport.cs`, bounded keyed queue in
  `src/Allegiance.Core/Transport/WebSocketClientSendQueue.cs`, and validated
  listing/config route in `src/Allegiance.Core/Transport/WebSocketEndpoint.cs`.
  `src/Allegiance.ClientCore/Session/ConnectionSession.Ownership.cs` drains async
  transports and freezes route/Origin for resume. Optional `webSocket.publicUrl`
  advertises `webSocketUrl` through the heartbeat and lobby. The source-compiled
  browser session uses an event loop; `src/Allegiance.ClientCore.Browser/Pages/Menu.Online.cs`
  provides loopback identity/list/side/launch with the resident starter core.
  Proof: `tools/p1048b-browser-join.cjs`, `tools/p1048b-browser-host/Program.cs`;
  report: `docs/reports/BROWSER_WS_JOIN_P1048B.md`. No new native game rule.
- **Sustainable ordinary raid (P1104)** — the research commander's opt-in
  `sustainable_raid` searches side-visible stations for a small reachable
  wing with a mounted kill volley and an available home defender. Each side gets
  12 replay candidates, 768 replayed rounds and 4,096 cheap exact-set checks per tick,
  including a greedy fallback over all compatible travel windows. Active/completed raids
  skip owner fit/route reconstruction. Raid order expiry retains the acceptance captured
  before policy release; policy removal detaches its game-over observer. Other pilots keep
  their legacy wave and support assignments.
  `tools/allegiance-mcp/SustainableRaid.cs` replays the mixed grants.
  `tools/allegiance-mcp/BotManager.SustainableRaid.cs` supplies the client
  observations. `tools/p1104b-raid-report.py` rebuilds the paired tables from the
  receipts in `docs/reports/FIRST_SUSTAINABLE_ATTACK_P1104_assets/`. Operator
  settings and results are in `docs/reports/FIRST_SUSTAINABLE_ATTACK_P1104.md`.
- **WebSocket bot load tests (P1072)** — `tools/allegiance-mcp/BotTransportOptions.cs`
  validates explicit CLI/environment routes and optional single-CA trust;
  `tools/allegiance-mcp/BotManager.Transport.cs` assigns stable bot/control indices
  and preserves each route through reconnect/backfill/worker recovery. Owned
  ConnectionSession lifecycle supplies the existing watchdog's receive observations.
  `src/Allegiance.Core/Transport/EgressAccounting.Transports.cs` adds benchmark-gated
  per-transport frame/byte/drop, queue high-water and disconnect records; tick
  histograms share the existing profiler. `tools/ws-load-report.py` combines
  server and bot logs. Operator recipe and measurement limits:
  `docs/WEBSOCKET_LOAD_TEST.md`; experiment-only proxy/config:
  `docker/rig/compose.websocket-experiment.yml`; report:
  `docs/reports/WEBSOCKET_BOTS_P1072.md`. Native DirectPlay connection intent only;
  no new simulation rule.
- **WebSocket route trust / source budgets (P1052)** — listing input accepts public
  WSS only in `src/Allegiance.Core/Transport/WebSocketEndpoint.cs`; trusted
  configuration retains loopback WS. Converted IDN/DNS labels are validated and
  malformed optional routes are dropped. Browser discovery DTO/JSON ingestion lives in
  `src/Allegiance.ClientCore.Browser/Pages/BrowserServer.cs`; desktop ingestion is
  in `src/Allegiance.ClientCore.Game/ServerListing.cs`. `src/Allegiance.Lobby/ServerRegistry.cs`
  publishes routes only for verified registrants (local WSS hosts only from a
  loopback registrant). `src/Allegiance.Core/Transport/SourceAddressBudget.cs`
  keys IPv6 admission and credential guesses by /64 without changing peer addresses
  or exact proxy trust. Known proxies bypass only physical per-IP caps; all global
  and pending caps remain. Desktop handshakes and reconnects refuse redirects.
  Report: `docs/reports/WS_SECURITY_FIXES_P1052.md`.

- **Browser flight (P1051, loopback Chromium)** — source-shared Game1 manual controls,
  own/remote prediction, eject targeting and native station bay approach are selected
  by `src/Allegiance.ClientCore.Game.Browser/Allegiance.ClientCore.Game.Browser.csproj`;
  the resident LDR scene/input adapter is
  `src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs`. Gesture/focus/context-loss
  handling lives in `src/Allegiance.ClientCore.Browser/wwwroot/flight-input.js`.
  `tools/p1051-browser-packs.py` derives the verified join closure from actual
  desktop flight opens, with receipted rock-surface caps; publish locally through
  `scripts/publish-browser-flight.sh`. The installed runtime's MIT Google Brotli
  objects are reproducibly adapted by `tools/p1051-brotli-runtime.py` and invoked
  by `src/Allegiance.ClientCore.Browser/wwwroot/brotli.js` after verified staging.
  `tools/p1051-browser-flight.cjs` drives identity, cache, controls, two-client
  visibility, docking and reconnect evidence; `tools/p1051-browser-security.cjs`
  checks failed admission/retry and actual persistent storage. Detachment releases
  the world's renderer callbacks before draining LOGOFF. Accepted resume restores
  normal authenticated transport state in `src/Allegiance.Server/Server.ReconnectGrace.cs`;
  parity tracking: `docs/parity/p1051-browser-flight.csv`. Report:
  `docs/reports/BROWSER_FLIGHT_P1051.md`. No new simulation or wire rule.
- **Browser presentation polish (P1053)** — RAF audio/scale hysteresis in
  `src/Allegiance.ClientCore.Browser/wwwroot/frame-pacing.js`; standard Gamepad API
  sampling and lifecycle release in `src/Allegiance.ClientCore.Browser/wwwroot/flight-input.js`
  reuse `src/Allegiance.ClientCore.Game/Game1.GamePadFlight.cs` and the desktop
  joystick controller. Browser chrome reserves the canvas viewport through
  `src/Allegiance.ClientCore.Browser/wwwroot/menu.js`; shared desktop HUDs stay
  unchanged. Content-addressed publish/preload finalization:
  `tools/p1053-browser-publish.py`; full join staging and decoder preparation
  are deferred until Join, with generation-owned cancellation in
  `src/Allegiance.ClientCore.Browser/Pages/Menu.Online.cs`. Chromium timing/control/layout proof:
  `tools/p1053-browser-polish.cjs`. Static-file cache contract:
  `docs/BROWSER_HOSTING.md`. Report: `docs/reports/BROWSER_POLISH_P1053.md`.
- **AFK activity and seats (P1078)** — shared native 90-second NOAT / 180-second
  inactivity and manual suppression in `src/Allegiance.ClientCore/State/PlayerActivity.cs`;
  desktop `src/Allegiance.ClientCore.Game/Game1.PlayerActivity.cs` and page input/timer
  `src/Allegiance.ClientCore.Browser/Pages/Menu.PlayerActivity.cs` feed it without
  resetting AFK at rotation. `src/Allegiance.ClientCore/State/ClientWorld.PlayerActivity.cs`
  captures outgoing leader game-over before the old roster is retired.
  `src/Allegiance.Server/Server.PlayerActivity.cs` accepts
  pending-player readiness and relays it mission-wide. Opt-in timed seating skips
  AFK; its match boundary returns AFK never-launched players to the lobby, preserving
  launched players. These seating rules and active-human counting in
  `tools/allegiance-mcp/BackfillSeats.cs` are port adaptations. Real five-seat loopback:
  `tests/Allegiance.ClientCore.Tests/P1078AfkSeatsLiveTests.cs`; both-style captures:
  `tools/p1078-afk-proof/Program.cs`; actual page timer/input proof without npm:
  `tools/p1078-browser-afk.cjs`. Browser NOAT/hangar transitions are in
  `src/Allegiance.ClientCore.Browser/Pages/BrowserSeatNavigation.cs`.
  Report: `docs/reports/AFK_SEATS_P1078.md`.
- **Browser launch gate and console levels (P1058)** — the hangar's ready/launch
  affordance is one shared decision, `src/Allegiance.ClientCore/State/HangarLaunch.cs`
  (`MyShipId ?? JoinedShipId`, blocked while the session is between sockets), consumed
  by `src/Allegiance.ClientCore.Browser/Pages/Menu.Online.cs` + `Menu.razor` so the
  button is disabled with a visible reason and a click is never dropped silently;
  Classic and Modern share it. `src/Allegiance.ClientCore.Browser/wwwroot/console-log.js`
  gives the shared diagnostics a level (info → `console.debug`, warnings/errors always
  shown) with the documented `?log=verbose` / `localStorage['allegiance.log']` switch;
  `wwwroot/favicon.png` derives from `packaging/allegiance.svg` through
  `packaging/generate-favicon.py` and is content-hashed with the other application files.
  Proof: `tools/p1058-browser-launch.cjs` (human-pace launch cases) and
  `tools/p1058-console-log-tests.cjs`; parity: `docs/parity/p1058-browser-launch.csv`.
  Report: `docs/reports/BROWSER_LAUNCH_P1058.md`. No server, wire or game-rule change.
- **Browser developer/proof switch (P1059)** — the flight toolbar's proof-only
  controls (`#flight-rock`, the typed-coordinate waypoint form `#flight-waypoint` /
  `#waypoint-*`, the authoritative `#online-pose` readout) are hidden from players
  and never deleted. One switch, `?dev=1` / `localStorage['allegiance.dev']='1'`
  (a `?dev=0` turns it off again), resolved by
  `src/Allegiance.ClientCore.Browser/wwwroot/dev-switch.js` before the .NET runtime
  and read once by `src/Allegiance.ClientCore.Browser/Pages/Menu.razor.cs`; the
  Flight panel renders those controls only with the switch on (`Pages/Menu.razor`).
  Off by default; it changes no game rule, wire message, server check or limit, and
  every game method behind the controls stays. Player controls (starmap, dock,
  external/chase camera and its rotation, warp autopilot, mission briefing,
  fullscreen, join/side/launch/disconnect/style/sound) stay visible in both HUD
  styles. Proof: `tools/p1059-browser-devcases.cjs` (off/on, Classic + Modern,
  1920×1080 and 800×480) and `tools/p1059-dev-switch-tests.cjs`; parity:
  `docs/parity/p1059-browser-dev-controls.csv`; hosting note: `docs/BROWSER_HOSTING.md`.

- **Classic ink (CH1)** — `src/Allegiance.ClientCore.Game/Rendering/HudInk.cs`: a HUD colour with a modern and a classic side, one switch
  per frame (`HudInk.Classic`, and `NativePlaces` outside VR), and the classic partner of a port font. A new HUD part writes its colours as
  `HudInk`; `ClassicHudColourTests` finds those that do not. Proof: `tools/ch1-classic-hud-proof`. Report: `docs/reports/CLASSIC_HUD_CH1.md`.
- **Native panes (CH1)** — `src/Allegiance.ClientCore.Game/Rendering/NativePane.cs`: one pane of the original as marks and click places in its
  own pixels; `NativePanePainter.cs` draws it with the original's files, `Native*Pane.cs` hold the layouts (loadout, investments, teleport,
  team, game state, message box, menus, keys, credits, briefing, end of a match), `Game1.NativePanes.cs` and `Game1.NativeLoadout.cs` fill
  them. Classic HUD only, not in VR. Tests: `ClassicNativePanesTests`.
- **Skirmish line and the pages' window (CH1)** — `src/Allegiance.ClientCore.Game/Game1.SkirmishBar.cs`, places in
  `Rendering/SkirmishBarLayout.cs`: over the view the line keeps to the column left of the chat, over a page that fills the window it is
  one line across. Every page and pane is laid out, drawn and clicked in the window below it (`PagesWindow`, `BelowBar`, `PageMouse`).
  A new page is drawn between `BeginPagesBelowBar` and `EndPagesBelowBar`. Tests: `SkirmishBarTests`, `tools/ch1-classic-hud-proof --overlaps`.
- **Command bar buttons (CB1)** — `src/Allegiance.ClientCore.Game/Rendering/CommandBarButtons.cs` picks
  the one row of a button sheet that shows (native `ImageButtonFacePane::Paint`,
  `engine/button.cpp:244-300`) and the verbs a pilot type accepts (`IshipIGC::LegalCommand`,
  `Igc/shipIGC.h:1559-1602`). `CommandBarLayout.HitTest` in
  `src/Allegiance.ClientCore.Game/Rendering/Hud10Layouts.cs` is the one answer to "which button is
  here" for drawing, hover and clicks; `HandleCommandBarMouse` in `Game1.Commanding.cs` holds the press.
  The art is `CortUI/common/*.png` (`HudNativeTextures.CommandBarArt`), not the older `*bmp.mdl` files.
  Tests: `tests/_shared/CB1CommandBarTests.cs`; proof: `tools/cb1-command-bar-proof/Program.cs`.
- **Command bar pill, sounds and wing menu (CB2)** — `src/Allegiance.ClientCore.Game/Rendering/CommandBarHover.cs` holds the order
  name in the blue pill (native `HoverPaneColumns`, `effect/efpane.cpp:692-880`);
  `src/Allegiance.ClientCore.Game/Rendering/CommandBarWingMenu.cs` is the popup of ten wings (native `engine/menu.cpp`,
  `engine/popup.cpp`): size, placement, rows, keys, and which mouse presses it keeps from the map.
  `src/Allegiance.ClientCore.Game/Game1.CommandBarMenu.cs` joins them to the frame in both heads and plays the native
  mouse-over and click sounds (`WinTrek/trekmdl.cpp:662-663,708-709`). `HudContext.FootLinesVisible` hides the port's
  WEAPONS/CARGO lines while the bar is out.
  Tests: `tests/_shared/CB2CommandBarTests.cs`; same proof tool.
- **Browser command camera (P1131)** — both heads compile the tactical camera transitions/framing,
  drag/group selection, native command bar and waypoint/build pick path in
  `src/Allegiance.ClientCore.Game/Game1.Commanding.cs`, `Game1.CommandPicking.cs` and
  `src/Allegiance.ClientCore.Game/Game1.CommandDrawing.cs`. Per-head `Game1.CommandState.cs`
  supplies pointer ownership and lifecycle; desktop-only scene collection is in
  `src/Allegiance.ClientCore.Game/Game1.CommandViewState.cs`. The browser uses the confirmed
  docked preview cluster. `src/Allegiance.ClientCore.Game/Rendering/CommandPointerProjection.cs`
  retains desktop scalar unprojection at the waypoint wire boundary; buffered
  `CommandGridRenderer` and cached HUD lines avoid warm command-view allocations.
  Cross-head fixtures: `tests/_shared/P1131CommandViewFixture.cs`; live proof extends
  `tools/p1124-hud-proof/` Commands. Report: `docs/reports/BROWSER_COMMANDS_B_P1131.md`.
  Docked/ghost model updates and command-range asteroid collection (P1131B) live in
  `src/Allegiance.ClientCore.Game.Browser/Game1.Scene.cs`; the matched desktop/browser
  scene fixture is `tests/_shared/P1131BSceneFixture.cs`. Report:
  `docs/reports/BROWSER_DOCKED_COMMAND_MODELS_P1131B.md`.
- **Public browser host (P1061)** — production `/play/` generation served by the lobby with the host cache contract, a scoped CSP whose `connect-src` adds exactly the same-origin `wss` route, and extensionless `packs/<sha256>` files (`src/Allegiance.Lobby/BrowserPreview/BrowserPreviewSettings.cs`, `BrowserPreviewHosting.cs`). The browser join decision (`src/Allegiance.ClientCore.Browser/Pages/BrowserJoinPolicy.cs`) requires the page's own HTTPS origin, a verified identity server and a reported build identity when the server enforces `minimumClientVersion`; the game password is typed and sent in `MissionPassword`, and the server's existing gates stay authoritative. Publication adds `client-version.json` and a per-pack `artwork-provenance.json` (`tools/p1053-browser-publish.py`, `tools/p1061-browser-provenance.py`). The public stack is `docker/public/docker-compose.yml` with `docker/public/Caddyfile`, `docker/public/server.example.json` and `docker/public/lobby.env.example`; deploy/rollback checks are in `docs/BROWSER_HOSTING.md`, and `tools/p1061-deploy-check.py` statically validates the compose shape, Caddy routes, server JSON and Dockerfile COPY sources. Report: `docs/reports/BROWSER_PUBLIC_HOST_P1061.md`.
  Report: `docs/reports/BROWSER_DEV_CONTROLS_P1059.md`.
- **Browser battle ships (P1065)** — `src/Allegiance.ClientCore.Game.Browser/BattleShipScene.cs`
  gathers the browser-only wire-maintained sector index through the existing
  `ShipEntity.CanDrawInSector` visibility rule. `Game1.Flight.cs` in that project
  creates contacts before geometry, reuses HUD buffers, culls rock spheres and
  draws a half-hull-length cube stand-in until original meshes arrive.
  `src/Allegiance.ClientCore.Game.Browser/BrowserRockSpins.cs` preserves culled
  rock phase from one advancing sector clock.
  `src/Allegiance.ClientCore.Game.Browser/Assets/BattleManifest.cs` and
  `Assets/BattlePackStreamer.cs` in that project verify and atomically promote
  per-hull/missile/effect closures from `tools/p1065-battle-packs.py`, keeping the
  P1054 join unchanged. `tools/p1051-browser-host/BattleBots.cs` drives capped
  MCP battles in Ixion, with lobby-account tickets through the local fixture
  in `tools/allegiance-mcp/BotLogonIdentity.cs`; anonymous admission stays off.
  Proof: `tools/p1065-battle-proof/Program.cs`, `tools/p1065-browser-battle.cjs`;
  parity: `docs/parity/p1065-browser-battle-ships.csv`; report:
  `docs/reports/BROWSER_BATTLE_SHIPS_P1065.md`. No desktop scene or native game-rule change.
- **Late browser art and promotion frames (P1075)** — optional
  `src/Allegiance.ClientCore.Game/Assets/AssetContentRevision.cs` supplies one
  revision boundary for missing-resource caches and case-folded file indexes;
  the browser's `Assets/StagedAssetSource.cs` in
  `src/Allegiance.ClientCore.Game.Browser` advances it only on verified promotion.
  Native renderers retain successful resources and retry misses once per revision.
  `Game1.Scene.cs` in that browser project prepares aleph glimpse targets before
  the main scene; its `Game1.SectorArt.cs` schedules in-view/distance-ordered art
  before offscreen/prefetch closures. Shared HUD activity reads actual burner power;
  supplemental hangar cells use interior artwork coordinates. Graphics proof:
  `src/Allegiance.ClientCore.Game.Browser/Game1.ArtProof.cs` (dev-only),
  `tools/p1075-browser-followups.cjs`, `tools/p1075-frame-probe.cjs`;
  mid-session construction fixture: `tools/p1051-browser-host/LateStationProof.cs`.
  Desktop captures: `tools/p1075-presentation-proof/Program.cs`; local-only native
  graphics fixture closure: `tools/p1075-proof-pack.py`.
  Report: `docs/reports/BROWSER_LIVE_FOLLOWUPS_P1075.md`.
- **Browser native combat effects (P1079)** — browser pass orchestration in
  `src/Allegiance.ClientCore.Game.Browser/Game1.Combat.cs` reuses the desktop
  native missile, explosion, hit, mine, chaff, probe and treasure renderers;
  `src/Allegiance.ClientCore.Game.Browser/BrowserCombatEffects.cs` owns view-reset particle pools and
  bounded native smoke. `tools/p1066-scene-packs.py` adds the verified priority-1
  `scene-combat` closure; `tools/p1065-battle-packs.py` covers core-selected probes
  and treasure models. The radius-scaled chase view uses the desktop near plane
  so small own lifepods remain visible; shield-cap inputs include native parent
  scale before world-space drawing and hit cues use the mesh render pose. The existing KILL_SHIP event sequence supplies
  the native eject-hull blast without a new server event. Live/event proof:
  `tools/p1079-browser-combat.cjs`, `tools/p1051-browser-host/CombatProof.cs`;
  pack coverage: `tools/p1079-combat-pack-tests.py`; parity:
  `docs/parity/p1079-browser-combat.csv`; report:
  `docs/reports/BROWSER_COMBAT_VFX_P1079.md`. No desktop rendering or server rule change.
- **Shared ejection hull blast (P1084)** — render-free previous-frame visible-hull
  snapshots and KILL_SHIP cue sequencing in
  `src/Allegiance.ClientCore.Game/Rendering/EjectBlastCues.cs` serve browser
  `BrowserCombatEffects` and desktop `src/Allegiance.ClientCore.Game/Game1.EjectBlasts.cs`.
  Desktop explosions share one snapshot for rendering, effect lights and director
  subjects; sound requests drain once through the existing 207 sound router using
  the old hull diameter. Native: `clintlib/appmsg.cpp:2846-2857`,
  `WinTrek/trekigc.cpp:90-101,180-192`. Headless cases:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1084EjectBlastTests.cs`; real TCP
  Classic/Modern proof: `tools/p1084-eject-proof/Program.cs`; parity:
  `docs/parity/p1084-desktop-eject-blast.csv`; report:
  `docs/reports/DESKTOP_EJECT_BLAST_P1084.md`.
- **Browser shader spike (P1083A)** — default-off `?dev=1&volumetric=1`
  selects the unchanged shared VolumetricRenderer through
  `src/Allegiance.ClientCore.Game.Browser/Game1.Volumetric.cs`; missing/unusable
  verified effects fall back to P1079 native explosions. Pinned KNI tool and
  source-matched MGFX11→MGFX10 container bridge:
  `tools/p1083-kni-shaders/Program.cs`, `tools/p1083-kni-shaders/LegacyVolumetric.cs`.
  Exact deferred XNB delivery: `tools/p1083-shader-pack.py` and
  `src/Allegiance.ClientCore.Game.Browser/Content/Shaders/Volumetric.xnb`.
  Actual-context capabilities are exposed in browser metrics by
  `src/Allegiance.ClientCore.Browser/wwwroot/webgl-capabilities.js`.
  Proof/cost: `tools/p1083a-browser-volumetric.cjs`; parity:
  `docs/parity/p1083-browser-shaders.csv`; report:
  `docs/reports/BROWSER_SHADERS_SPIKE_P1083A.md`. Port-only presentation;
  no desktop shader or native game-rule change.
- **KNI shader compilation (P1083B)** — GLES-only shader profile and input
  fixes in `src/Allegiance.ClientCore.Game/Shaders/DisplacedSphere.fx`,
  `src/Allegiance.ClientCore.Game/Shaders/SoftParticle.fx` and
  `src/Allegiance.ClientCore.Game/Shaders/Volumetric.fx` compile all nine through
  the pinned runner. Fixed-path desktop rebuilds stay byte-identical; the
  preprocessing guard is `tools/p1083b-desktop-preprocess-tests.py`. Evidence:
  `docs/reports/BROWSER_SHADERS_KNI_P1083B.md`. Only the existing opt-in volume
  pack uses an effect; other browser integration is deferred.
- **Browser shader loading (P1083C)** — unchanged HiDef with GLES-only SM3
  displacement/screen-position adaptations; eight direct KNIFX12 effects plus
  the legacy Volumetric bridge. Exact deferred packs in
  `tools/p1083-shader-pack.py` load through the game content path. Dev-only
  `src/Allegiance.ClientCore.Game.Browser/Game1.ShaderProof.cs` and
  `tools/p1083c-browser-shaders.cjs` exercise every technique/pass with real
  headless WebGL draws and a perspective SoftParticle depth mask. Report:
  `docs/reports/BROWSER_SHADERS_LOAD_P1083C.md`. Other effects remain unintegrated;
  no native game rule or desktop shader bytecode changes.
- **Home station artwork before launch (P1076)** — browser-only
  `src/Allegiance.ClientCore.Game.Browser/Game1.SectorArt.cs` prioritizes own-side
  current-sector stations even offscreen, and its throttled dock prefetch requests
  the actual dock station and sector sky without consuming the flight grace.
  Classic/Modern real-input look-back and separate hangar/flight byte receipts:
  `tools/p1076-home-station.cjs`; GPU-free scheduling tests:
  `tests/Allegiance.ClientCore.Game.Browser.Tests/P1076HomeStationArtTests.cs`.
  Delivery policy only; report: `docs/reports/BROWSER_HOME_STATION_ART_P1076.md`.
- **Generated-map browser parity and live gaps (P1073)** — the generated-map art
  namespace is enumerated once in `src/Allegiance.Core/MapGen/GeneratedMapArt.cs`
  (planet posters, `globeN`/`environmentNbmp` domes, `plnt19`/`plnt42`/`aleph` warp
  funnels and the native asteroid rows). `tools/p1066-scene-packs.py` adds the
  per-family `mapgen-*` and `scene-hangar` verified closures; `tools/p1065-battle-packs.py`
  now also reads native `OT_stationType` (31) records so every station type has a
  `station-<id>` closure. The browser requests the current/prefetched sector's
  station/rock/warp/sky packs through the existing P1065 streamer
  (`src/Allegiance.ClientCore.Game.Browser/Game1.SectorArt.cs`,
  `src/Allegiance.ClientCore.Browser/Pages/Menu.Sectors.cs`). The port-only
  `ResearchBriefing` (fmid 992) is decoded in the browser by the same staged
  resident runtime Brotli decoder as `MissionBriefingInfo`
  (`src/Allegiance.ClientCore.Browser/Pages/Menu.Online.cs`). Coverage tests:
  `tools/p1073-pack-coverage-tests.py`, `tests/Allegiance.ClientCore.Game.Browser.Tests/P1073*.cs`;
  proof: `tools/p1073-browser-generated.cjs`; report:
  `docs/reports/BROWSER_LIVE_GAPS_P1073.md`.
- **Shared browser scene (P1066, B1)** — desktop orchestration is extracted to
  `src/Allegiance.ClientCore.Game/Game1.Scene.cs`; both clients compile and call
  `src/Allegiance.ClientCore.Game/Rendering/NativeScene.cs` for light, default sky,
  dust, strobes, cloak, construction and aleph primitives. Browser lifecycle and
  reused effect state live in `src/Allegiance.ClientCore.Game.Browser/Game1.Scene.cs`
  and `src/Allegiance.ClientCore.Game.Browser/BrowserSceneEffects.cs`.
  `tools/p1066-scene-packs.py` adds verified original desktop sky/effect artwork
  after launch without expanding the join. `wwwroot/frame-pacing.js` in the browser
  head reduces effect load before resolution; B2 can gate exhaust with the same
  `FullEffectLoad` decision. Proof: `tools/p1066-scene-proof/Program.cs`,
  `tools/p1066-browser-scene.cjs`; parity: `docs/parity/p1066-browser-scene.csv`;
  report: `docs/reports/BROWSER_SCENE_LIGHT_SKY_P1066.md`. No new game/wire rule.
- **Browser galaxy atlas (P1110)** — the pure P589 shelf layout, procedural LRD,
  premultiplication and bounded raw atlas format live in
  `src/Allegiance.Core/Rendering/GalaxyAtlas.cs`. `tools/galaxy-atlas/Program.cs`
  decodes original sprites offline and can compare the result with DesktopGL.
  `tools/p1066-scene-packs.py` replaces the galaxy PNG members with one derived,
  source-hashed RGBA asset; the browser branch of
  `src/Allegiance.ClientCore.Game/Rendering/GalaxyFieldRenderer.cs` validates and
  uploads it once, retaining the runtime fallback and desktop loading path.
  P1110b adds `src/Allegiance.Core/Rendering/PremultipliedTexture.cs` for six
  source-hashed distant paintings, produced by the same tool and uploaded by the
  browser branch of `src/Allegiance.ClientCore.Game/Rendering/DistantObjectRenderer.cs`,
  one per promotion frame with an atomic library reveal; each invalid/missing
  painting retains its PNG fallback.
  Proof: `tools/p1110-browser-atlas/sample.cjs`; report:
  `docs/reports/BROWSER_GALAXY_ATLAS_P1110.md`. No new game or wire rule.
- **Browser engine effects (P1069, B2)** — `Rendering/NativeScene.cs` now also
  owns the GPU-free engine preparation both clients call: `ThrustPower` (P358
  ramp), `NozzleGlow`/`GlowView` (P365 HSB tint), the per-nozzle glows (NG4 below)
  and `AppendMotionTrail` (P363 ribbon anchor/right/colour).
  `src/Allegiance.ClientCore.Game.Browser/BrowserSceneEffects.cs` gathers them for
  the drawn scanner-visible current-sector roster (stand-ins included) and owns
  the exhaust/ribbon pools; `Game1.Scene.cs` draws exhaust → glow → strobes →
  ribbons with the unchanged desktop renderers, and reduced `FullEffectLoad`
  clears exhaust first while glow/ribbons stay. `BrowserHullUploads.cs` decodes and
  uploads a newly promoted hull at most one per frame off the draw path, keeping
  the radius-sized stand-in until then, and exposes `firstDrawMs`/`maxShipPassMs`.
  `tools/p1066-scene-packs.py` adds the `scene-engines` closure (e_fire/e_smoke
  originals). Proof: `tools/p1069-scene-proof/Program.cs`,
  `tools/p1069-browser-engines.cjs`; parity: `docs/parity/p1069-browser-engines.csv`;
  report: `docs/reports/BROWSER_SCENE_ENGINES_P1069.md`. No new game/wire rule.
- **Motion-trail anchor and per-engine ribbons (P1154)** — the trail ribbon head is
  native's `m_vecTrailOffset`: the model's first frame named exactly `"trail"`
  (`effect/thinggeo.cpp:929-950`), transformed by the one `TransformOffset` port in
  `src/Allegiance.ClientCore.Game/Rendering/NativeFrameAnchors.cs` (RY(π) flip →
  native scale → ship orientation, `thinggeo.cpp:1064-1076`), which the P566 nozzle
  anchor also uses. `src/Allegiance.ClientCore.Game/Rendering/ShipMotionTrailRibbons.cs`
  keeps the native single ribbon for the default path (a model with no `"trail"`
  frame draws none at all, as native builds no `TrailGeo`, `thinggeo.cpp:1601`) and
  the opt-in `visuals.trail.perEngine` flag draws one ribbon per distinct `"thrust"`
  frame (the frames native's `RenderGlow` keys on, `thinggeo.cpp:1426-1443`) with
  half-width `min(0.25·R/n, 0.45·d_min)`, falling back to the single native ribbon
  outside 2..4 engines. `visuals.trail.softEnd` (on) fades a young ribbon to zero at its
  real end and fades ribbons close to the camera. Both client builds call it through
  `Rendering/NativeScene.cs`'s `AppendMotionTrail`. Census of the shipped core:
  `tools/p1154-trail-buckets/Program.cs`; tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1154TrailAnchorTests.cs`,
  `tests/Allegiance.ClientCore.Game.Browser.Tests/P1154TrailBrowserTests.cs`.
  Visual only — no game or wire rule.
- **Ship size (SZ1)** — native scales a ship so that its farthest vertex from the model's origin, levels of detail
  included, lies at half the hull's length (`effect/thinggeo.cpp:1053,1187`, `Igc/shipIGC.cpp:1419`). Both clients take that
  scale from `ScaleForLength` in `src/Allegiance.ClientCore.Game/Rendering/NativeShipRenderer.cs`, for hull, glow, trail and
  shield flare; a remodel uses its classic model's. Probes work the same way
  (`src/Allegiance.ClientCore.Game/Rendering/ProbeRenderer.cs`). Guns and collision use the `.cvh` radius instead
  (`Igc/hullTypeIGC.cpp:62`), as in native. Tests: `tests/_shared/SZ1ShipSizeTests.cs`; table and captures:
  `tools/sz1-ship-size-proof/Program.cs`; report: `docs/reports/SHIP_SIZE_SZ1.md`. One exception, on purpose: the miner `utl19` is drawn at
  the size of its hit shape (`LevelsForRadius` in `src/Allegiance.ClientCore.Game/Rendering/NativeShipResolver.cs`).
- **Rock size (RZ1)** — the same rule for asteroids: the farthest vertex, levels of detail included, lies at the rock's radius
  (`effect/thinggeo.cpp:1053,1187`, `Igc/asteroidigc.cpp:39`). Both clients and both passes take it from `ScaleForRadius` in
  `src/Allegiance.ClientCore.Game/Rendering/NativeShipRenderer.cs`; a remodelled rock uses its classic model's. Tests:
  `tests/_shared/RZ1RockSizeTests.cs`; table, map count and captures: `tools/rz1-rock-size-proof/Program.cs`; report:
  `docs/reports/ROCK_SIZE_RZ1.md`.
- **Engine glow per nozzle (NG4)** — always on. Native `RenderGlow` draws one decal at every
  frame whose name contains `"thrust"` (`effect/thinggeo.cpp:1419-1443`).
  `src/Allegiance.ClientCore.Game/Rendering/NativeScene.cs` does the same for both clients:
  `AppendShipGlows` (none without such a frame; aft centre for stand-ins) and
  `AppendMissileGlows` (full power once the ready time has passed,
  `Igc/missileigc.cpp:104,363,416`). A glow's half-extent is `m_scaleGlow` × the drawn model scale
  (`thinggeo.cpp:1187,1435`, NG4B). The *side tint* `visuals.engine.factionTint` (default on,
  no native equivalent) adds a halo in the side's colour:
  `src/Allegiance.ClientCore.Game/Rendering/EngineFactionGlow.cs`. *Glow from thrust keys*
  `visuals.engine.glowFromThrust` (default off, no native equivalent) raises the glow while
  thrust-forward is held and darkens it for backward:
  `src/Allegiance.ClientCore.Game/Rendering/ShipEffectRules.cs` (`ThrustGlow`). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/NG4EngineGlowTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/NG4BEngineGlowSizeTests.cs`,
  `tests/Allegiance.ClientCore.Game.Browser.Tests/NG4EngineGlowBrowserTests.cs`; captures and
  timing: `tools/ng4-glow-proof/Program.cs`; reports: `docs/reports/ENGINE_GLOW_NG4.md`,
  `docs/reports/ENGINE_GLOW_SIZE_NG4B.md`.
- **Engine glow ramp and nozzle openings (NG4C)** — no native equivalent. The *glow ramp*
  `src/Allegiance.ClientCore.Game/Rendering/EngineGlowRamp.cs` holds the glow level each visible ship shows, for
  `visuals.engine.glowFromThrust` (0.5 s) and `visuals.engine.glowFade` (0.3 s); the afterburner bypasses it. A
  *nozzle opening*, where a booster flame burns, is measured from the hull mesh
  around each `"thrust"` frame, once per model: `src/Allegiance.ClientCore.Game/Rendering/EngineNozzles.cs`. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/NG4CEngineGlowTests.cs`,
  `tests/Allegiance.ClientCore.Game.Browser.Tests/NG4CEngineGlowBrowserTests.cs`; report:
  `docs/reports/ENGINE_GLOW_OPTIONS_NG4C.md`.
- **Engine half sphere (EG1)** — `visuals.engine.halfSphere`, no native equivalent, desktop only: a lit half sphere in every engine
  opening with native's star and the side's halo on it, and the side's colour on the rim around it,
  `src/Allegiance.ClientCore.Game/Rendering/EngineBulb.cs` (levels and colours) and `EngineBulbMesh.cs` (triangles, one draw call). It
  took the place of NG4C's calm look (`visuals.engine.nozzleGlow`). An *engine seat* (`EngineSocket.cs`) is the opening of the model
  that is drawn, classic or remodelled: middle, two half-axes that follow a slanted rim, measured from behind as a map of depths, in
  the background when the model is loaded. Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/EG1EngineBulbTests.cs`; pictures, table
  and cost: `tools/eg1-engine-proof/Program.cs`; report: `docs/reports/ENGINE_GLOW_EG1.md`.
- **Saved looks (EG1)** — `src/Allegiance.ClientCore.Game/Rendering/SavedLooks.cs`: a profile holds switches, not the name of the whole
  look. The table has the looks as 1.0.0 saved them; a profile that is exactly one of them gets that look as it is today, once, when it
  is loaded. An option that joins a look belongs in the table. Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/SavedLooksTests.cs`.
- **Camera axes (BB1)** — `src/Allegiance.ClientCore.Game/Rendering/CameraAxes.cs`: the one way to read the camera's
  right, up and forward from a view matrix. `Matrix.CreateLookAt` keeps them in the COLUMNS; the rows (and the matrix's
  `Right`/`Up`/`Forward` properties) mix them, so quads turned edge-on at 45° and sounds panned to the wrong ear. Used by
  every camera-facing quad, the 3D sound listener and the native dust spawn. Native builds decal corners in eye space
  (`engine/context.cpp:211-224`). `tests/Allegiance.ClientCore.MonoGame.Tests/BB1CameraFacingTests.cs` includes a guard
  against new row reads; captures and size sweep: `tools/bb1-facing-proof/Program.cs`; report: `docs/reports/CAMERA_FACING_BB1.md`.
- **Shock ring axes (BB2)** — `src/Allegiance.ClientCore/State/ShockRingAxes.cs`: the forward and right an explosion's
  ring lies along, as native (`WinTrek/trekigc.cpp:180-210`, `effect/explosion.cpp:149-202`). EXPLOSION_EVENT(207) names
  no object, so `src/Allegiance.ClientCore/State/ClientWorld.ShockRing.cs` finds it from the messages around the blast;
  `src/Allegiance.ClientCore.Game/Rendering/EjectBlastCues.cs` then puts in the orientation the ship was last drawn
  with. The *ring source* says which was used (point blast, last known, last drawn, unknown).
  `src/Allegiance.ClientCore.Game/Rendering/ShockRing.cs` builds the quad for every tier and the cockpit protection.
  **Ring shares (BB3)** — `src/Allegiance.ClientCore.Game/Rendering/ShockRingRenderer.cs` draws it around the Volumetric
  fireballs. With the ejecta look it is drawn as two shares that add up to one ring, one before and one after the fire
  and smoke (`tools/bb3-volumetric-ring-proof/Program.cs`; report `docs/reports/VOLUMETRIC_RING_BB3.md`). Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/BB2ShockRingTests.cs`; captures and
  match count: `tools/bb2-shock-ring-proof/Program.cs`; report: `docs/reports/SHOCK_RING_BB2.md`.
- **Browser Watch camera (P1067)** — `src/Allegiance.ClientCore.Game.Browser/DirectorWatch.cs`
  builds the browser `DirectorSnapshot` from the P1065 sector index
  (`ClientWorld.ShipsInSector`, `ShipEntity.CanDrawInSector`) and feeds the
  shared pure desktop b-roll planner `src/Allegiance.ClientCore.Game/Rendering/Director.cs`
  (P580: shot kinds, subject weights, dwell, smoothing). `Game1.Flight.cs` in
  that project owns the `#flight-watch` toolbar toggle (`Pages/Menu.razor`),
  the desktop `Director` F2 action, cancel-on-flight-input, the `WATCH` HUD
  camera tag (Classic and Modern), and the docked/pod/dead/no-subject rules;
  the dev-only `?dev=1&director-seed=N` query is the browser equivalent of
  `ALLEGIANCE_DIRECTOR_SEED`. Proof: `tools/p1067-browser-watch.cjs`; parity:
  `docs/parity/p1067-browser-director-watch.csv`; report:
  `docs/reports/BROWSER_DIRECTOR_WATCH_P1067.md`. No desktop source changed.
- **Browser guest play (P1068)** — `AcceptsGuests` in
  `src/Allegiance.Server/LobbyHeartbeat.cs` mirrors standalone / `identity.allowAnonymous`
  admission, defaults closed when absent in `src/Allegiance.Lobby/ServerListing.cs` and
  `src/Allegiance.ClientCore.Browser/Pages/BrowserServer.cs`. Guest joins relax only the
  identity prerequisite in `Pages/BrowserJoinPolicy.cs` in that browser project;
  `Pages/Menu.Online.cs` supplies no ticket. `wwwroot/guest-identity.js` owns crypto-random,
  editable browser-local callsigns and blocked-storage fallback. `Pages/Menu.razor`
  discloses account limits and keeps the Guest / Sign in label in both HUD styles;
  `wwwroot/flight-input.js` keeps that page chrome in fullscreen;
  `src/Allegiance.ClientCore.Game.Browser/BrowserIdentityModel.cs` supplies the shared
  canvas intro/hangar identity without changing desktop code. Existing registered-name,
  duplicate, password and version gates remain authoritative. Proof:
  `tools/p1068-browser-guest.cjs`; report: `docs/reports/BROWSER_GUEST_PLAY_P1068.md`;
  parity: `docs/parity/p1068-browser-guest.csv`.
- **Browser quick play (P1132)** — `/?play=1[&server=<id>]` opens the browser head
  through `src/Allegiance.ClientCore.Browser/Pages/BrowserEntry.cs` and the lobby's
  `src/Allegiance.Lobby/BrowserPreview/BrowserPreviewHosting.cs`. First running open
  listing/mission selection lives in `src/Allegiance.ClientCore.Browser/Pages/BrowserQuickPlay.cs`;
  `src/Allegiance.ClientCore.Browser/Pages/Menu.QuickPlay.cs` drives NA seat, acknowledged
  default purchase, then manual undock. Head-neutral `AutoLaunchLoadout` and bounded
  `QuickPlayFlow` are in `src/Allegiance.ClientCore.Game/Rendering/AutoLaunchLoadout.cs`
  and `src/Allegiance.ClientCore.Game/Rendering/QuickPlayFlow.cs`; AutoProof uses the same
  requested-hull selector. Default-off `ServerConfig.QuickPlayBalance` orders eligible
  sides by humans, total ships, then id in `src/Allegiance.Server/Server.QuickPlay.cs`;
  bot classification reuses `playLog.botNames`. The VPS preset enables it in
  `docker/public/server.perpetual.example.json`; additive config manifest:
  `docs/config/server-options.v2.json`. Native default hull is first affordable offered
  hull in core order (`clintlib/clintlib.h:1850-1868`); native rank selection remains
  the option-off path (`FedSrv/fsmission.cpp:4473-4516`). Proof:
  `tools/p1132-browser-quick-play.cjs`; report `docs/reports/BROWSER_QUICK_PLAY_P1132.md`.
- **Desktop quick play (MA007)** — the "Quick play" button beside the desktop main menu
  (RIGHT + ENTER, or a click). `src/Allegiance.ClientCore.Game/Game1.QuickPlay.cs` is the
  entry, the progress / failure screen (`IntroView.QuickPlay`) and the hand-over to flight or
  hangar; `src/Allegiance.ClientCore.Game/QuickPlayRun.cs` is one attempt, polled per frame
  over the shared `QuickPlayFlow`. Which game: the pure `QuickPlayChoice.Choose`
  (`src/Allegiance.ClientCore.Game/QuickPlayChoice.cs`). Words:
  `src/Allegiance.ClientCore.Game/QuickPlayText.cs`; geometry:
  `src/Allegiance.ClientCore.Game/QuickPlayScreenModel.cs`. Shared with the browser page:
  `src/Allegiance.ClientCore.Game/Rendering/QuickPlaySteps.cs` (what each step sends and
  waits for), `src/Allegiance.ClientCore.Game/Rendering/JoinRefusalText.cs`, and
  `ConnectionSession.LeaveAsync` in
  `src/Allegiance.ClientCore/Session/ConnectionSession.Leave.cs` (native LOGOFF, then close,
  so no seat is parked; `FedSrv/FedSrv.CPP:5787-5802`). Proof: `tools/ma007-quick-play-proof`;
  report: `docs/reports/DESKTOP_QUICK_PLAY_MA007.md`; parity: `docs/parity/ma007-desktop-quick-play.csv`.

- **Browser hangar and ship loadout (P1070)** — the native docked screens inside the
  browser game window. `src/Allegiance.ClientCore.Game.Browser/HangarLoadout.cs`
  (`BrowserHangarModel`) is the browser copy of the desktop glue: it builds the shared
  `ShopModel` from the server's tech-filtered catalogue (`ShopCatalog.FilteredFor`),
  reconciles it with `LoadoutBuyFlow.Sync`, and dispatches Buy / Launch / Undock / Quit
  through the shared wire calls (`SendBuyLoadout`, `SendMoneyRequest`, `SendBoardShip`,
  `SendDocked`, `SendQuitMission`). `Game1.Hangar.cs` in that project draws
  `HangarScreenRenderer` (Classic and Modern, 800×600 art scaled to the window) and
  `LoadoutV2Renderer` — hull column, every hardpoint slot, the part picker, cargo and
  the live hull preview streamed through the P1065 battle packs — and feeds the shared
  `LoadoutV2Input` router from the canvas pointer (`wwwroot/flight-input.js` forwards it
  while the panel is in the Hangar state). Launch uses `HangarLaunch` readiness and its
  blocker texts (`HangarLaunchText`), which the page's HTML control also uses. The HTML
  Launch/status/reason controls are `?dev=1`-only (`Pages/BrowserHangarChrome.cs`); the
  JS hooks `gameMenu.hangar()`, `gameMenu.pointer()` and `gameMenu.launch()` drive the
  screens without them. Proof: `tools/p1070-browser-hangar.cjs`; parity:
  `docs/parity/p1070-browser-hangar-loadout.csv`; report:
  `docs/reports/BROWSER_HANGAR_LOADOUT_P1070.md`. No desktop source changed.
- **Client loadout parity (P1149)** — `src/Allegiance.ClientCore.Game/Rendering/ShopModel.cs`
  holds the pending cargo hold at native negative wire mounts (-5..-1), ports
  `BuyDefaultLoadout`'s cargo fill, the same-hull `RestoreLoadout` branch (successor
  hull/parts, cached cargo and empty-slot refill within budget), and the per-core
  `loadouts_<core>.json` slot store through `src/Allegiance.ClientCore.Game/Platform/ProfileStorage.cs`
  / `src/Allegiance.ClientCore.Game/Platform/ResidentProfileStorage.cs`. The V2 turret
  gunner seat is rendered from `src/Allegiance.ClientCore.Game/Rendering/LoadoutV2Presentation.cs`
  + `LoadoutV2Model.cs` with live seating from `src/Allegiance.ClientCore.Game/Rendering/HudInventoryPane.cs`
  (`SourceShipOccupants`); `src/Allegiance.ClientCore.Game.Browser/HangarLoadout.cs` shares
  the same model/store per core. Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/P1149LoadoutClientParityTests.cs`
  and `P1149DefaultLoadoutCargoLiveTests.cs`; report: `docs/reports/P1149_REPORT.md`.
- **Custom-loadout digit keys (P1150)** — native `LoadoutImpl::OnKey`'s digit half
  (`WinTrek/load.cpp:2219-2250`) is one pure rule,
  `src/Allegiance.ClientCore.Game/Rendering/CustomLoadoutDigits.cs`: top-row digits only,
  Ctrl+digit saves (a successful per-core file save cues `positiveButtonClickSound`),
  a plain digit with no Shift/Alt restores (always `mountSound`), and a digit the screen
  binds to a Loadout V2 focus verb is that verb (P1015). The desktop docked block
  (`Game1.Panes.cs` `HandleCustomLoadoutKeys`) and the browser hangar
  (`BrowserHangarModel.HandleDigitKeys`, called from `Game1.Hangar.cs` with the chat
  composer/help and berth guards) step the same helper; browser cues are
  `src/Allegiance.ClientCore.Game.Browser/Platform/HangarCues.cs` (`Sounds/accept`,
  `Sounds/mount`). Browser-reserved chord: Ctrl+digit is not reserved by Chromium or
  Firefox and the page's `preventDefault()` wins, so the native chord is kept
  (`BrowserHangarChords`). Tests:
  `tests/Allegiance.ClientCore.Game.Browser.Tests/P1150HangarLoadoutKeysTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1150CustomLoadoutDigitsTests.cs`;
  report: `docs/reports/P1150_REPORT.md`.
- **Browser keyboard parity (P1074)** — physical DOM codes in
  `src/Allegiance.ClientCore.Game.Browser/BrowserKeyboard.cs` cover the shared action
  catalog (OEM punctuation, numpad, both modifier sides and backslashes). Browser-only
  defaults avoid reserved browser/OS chords and appear with `(browser)` in the live
  reference. `src/Allegiance.ClientCore.Game.Browser/BrowserFlightSteering.cs` applies native per-axis key
  precedence over mouse input; `wwwroot/flight-input.js` in the browser head captures
  only on canvas click or the live mouse-toggle chord and returns toolbar focus to
  the canvas (Shift+Tab visits the toolbar, Escape returns). Browser input dispatch
  and the shared Controls reference are in
  `src/Allegiance.ClientCore.Game.Browser/Game1.KeyboardActions.cs`,
  `src/Allegiance.ClientCore.Game.Browser/Game1.KeyboardUtility.cs` and
  `src/Allegiance.ClientCore.Game.Browser/Game1.KeyboardHelp.cs`; its visible target
  camera/lifecycle adapter is `src/Allegiance.ClientCore.Game.Browser/Game1.TargetingState.cs`;
  P1125 source-shares desktop targeting instead of keeping browser selection rules.
  Proof: `tools/p1074-browser-keyboard.cjs`, `tools/p1074-keyboard-input-tests.cjs`;
  parity: `docs/parity/p1074-browser-keyboard.csv`; report:
  `docs/reports/BROWSER_KEYBOARD_PARITY_P1074.md`. Desktop input/defaults unchanged.
- **Browser sign-in offer (P1062)** — the lobby's own pages now tell a signed-in player
  about the browser client. `GET /api/browser` (`src/Allegiance.Lobby/LobbyEndpoints.cs`,
  `BrowserPreview/BrowserOffer.cs`) answers `enabled`, the served `prefix` and, for the
  browser client's round trip, a `returnTarget` only after
  `BrowserReturnTarget.Normalize` (same-origin, path-only, under `prefix + "/"`;
  absolute URLs, `//host`, schemes, backslashes, percent-encoded variants, fragments
  and dot segments are refused, never repaired). `wwwroot/identity.html` +
  `identity.js` show "Play in browser" only when signed in **and** enabled, and return
  to the client in the same tab (`location.replace`); the external-provider callback
  keeps a validated target in the data-protected authentication state
  (`Identity/ExternalProviders.cs`). The lobby server list (`wwwroot/index.html`,
  `app.js`) adds one "Play in browser" link per listed game that advertises a
  `webSocketUrl`, naming the same listing id as the desktop Join link. The client
  (`src/Allegiance.ClientCore.Browser/Pages/BrowserEntry.cs`, `Menu.razor`,
  `Menu.Online.cs`) reads `?online=1` (open the signed-in server list by itself) and
  `?server=` (show and mark that listing entry first). Proof:
  `tools/p1062-browser-signin.cjs` (lobby home → sign in → play → join → flight; the
  reverse from the client; the server-list link); parity:
  `docs/parity/p1062-browser-signin-offer.csv`. Report:
  `docs/reports/BROWSER_SIGNIN_OFFER_P1062.md`.
- **Browser sector visuals (P1054)** — `tools/p1051-flight-opens/Program.cs`
  records ordinary waypoint/aleph travel through all sectors in both HUDs;
  `tools/p1054-sector-analysis.py` attributes verified desktop opens. The
  successor `tools/p1054-browser-packs.py` keeps gameplay resident and only four
  capped entry rock surfaces in base; `src/Allegiance.ClientCore.Game.Browser/Assets/SectorManifest.cs`
  maps recorded sectors to original visual files. `Assets/SectorPackStreamer.cs`
  in that browser project owns upgrade/entry/prefetch priority and retry;
  `Assets/IncrementalSurface.cs` and `Assets/SectorTexturePool.cs` prepare original
  textures in bounded rows per RAF. Shared renderers optionally look up already
  prepared textures through `src/Allegiance.ClientCore.Game/Assets/IResidentTextureSource.cs`;
  desktop sources keep their synchronous native loader. P1110c also queues resident
  base/mapgen planet MDLs through that same eight-row pump, retaining at most
  eight posters (current, prefetch and six eligible glimpse destinations).
  The browser branch of `src/Allegiance.ClientCore.Game/Rendering/MoonRenderer.cs`
  retains eight sector/light disc sets so a glimpse restore reuses its moons;
  desktop-active renderer sources are locked by `tools/p1110c-desktop-source-tests.py`.
  Scratch-only split timings and resident planet/funnel/glimpse captures use
  `tools/p1110-browser-atlas/GlimpseProof.cs`; results are in
  `docs/reports/BROWSER_GALAXY_ATLAS_P1110.md`. Browser starmap/aleph
  selection lives in `src/Allegiance.ClientCore.Game.Browser/Game1.Sectors.cs`.
  Independent original-byte/budget audit: `tools/p1054-sector-audit.py`.
  Proof: `tools/p1054-browser-sectors.cjs`; report:
  `docs/reports/BROWSER_SECTOR_PACKS_P1054.md`. The baseline audio race fix in
  `src/Allegiance.ClientCore.Browser/wwwroot/flight-input.js` serializes async
  resume/suspend and reapplies lifecycle intent; regressions:
  `tools/p1051-input-tests.cjs`.
- **Browser game seams (P1047)** — the KNI source-compiled intro/Options variant
  in `src/Allegiance.ClientCore.Game.Browser/Allegiance.ClientCore.Game.Browser.csproj`
  selects the shared `src/Allegiance.ClientCore.Game/Game1.IntroMenu.cs` and
  `src/Allegiance.ClientCore.Game/Game1.OptionsMenu.cs`, with a browser lifecycle.
  `src/Allegiance.ClientCore.Game.Browser/Game1.Browser.cs` owns that intro-only
  lifecycle; `src/Allegiance.ClientCore.Browser/wwwroot/menu.js` bridges text and
  keyboard focus between the native menu and the browser toolbar.
  `src/Allegiance.Core.Browser/Allegiance.Core.Browser.csproj` reuses Core sources
  while excluding OS transports, NAT/process ownership and console worker threads;
  session/offline/native platform orchestration is excluded from the game variant.
  Resident staging and version-2 provenance/dependency manifests live in
  `src/Allegiance.ClientCore.Game.Browser/Assets/AssetStager.cs` and
  `src/Allegiance.ClientCore.Game.Browser/Assets/StagedManifest.cs`, reusing the
  preview integrity contract. Bounded Cache API/IndexedDB storage and async settings
  flush live in `src/Allegiance.ClientCore.Browser/wwwroot/game-platform.js`.
  Shared profile/keymap persistence uses
  `src/Allegiance.ClientCore.Game/Platform/ProfileStorage.cs` and
  `src/Allegiance.ClientCore.Game/Platform/ResidentProfileStorage.cs`.
  The separate `menu.html` entry stages recorded desktop opens via
  `tools/p1047-menu-opens/Program.cs` and `tools/p1047-browser-packs.py`;
  publish locally with `scripts/publish-browser-menu.sh`. The slice-1 page stays
  independent; P1047 was intro-only, with loopback login/session added by P1048B
  and flight rendering still excluded. Report:
  `docs/reports/BROWSER_SEAMS_P1047.md`.
- **`src/Allegiance.ClientCore.Game`** — the MonoGame presentation layer
  (rendering, HUD, input, screens).
- **`src/Allegiance.ClientCore.Vr`** — the optional OpenXR presenter (the VR
  client), referenced only by the desktop head; see section 16.
- **`src/Allegiance.Bot`** — the minimal BotClass client used by the MCP driver
  and multi-player bots.
- **`src/Allegiance.SinglePlayer`** — offline skirmish/training host embedded
  in the client.
- **`tools/`** — one-off proof harnesses and dev tools, mostly outside the
  solution (built by `tools/build-tools.sh`).
- **`scripts/`** — operational shell/Python scripts (dev-stack, live-proof,
  run-tests).
- **`docs/parity/`** — the CSV parity/sim-rule matrices that track native
  equivalence row by row.
- **`docs/reports/`** — one report per task (P####), the primary history of
  why things are the way they are.

---

## 1. Simulation (`src/Allegiance.Core/Sim`, `Model`)

- **World / mission** — the assembled playable game state. Key files:
  `src/Allegiance.Core/Model/Mission.cs` (`Mission.Assemble`),
  `src/Allegiance.Core/Model/Sector.cs`, `src/Allegiance.Core/Model/Side.cs`,
  `src/Allegiance.Core/Sim/Ship.cs`. *Native:* `igc.h`, `missionigc.cpp`.
- **Mission goals (P832a)** — native numeric MissionParams goal fields and
  predicates in `src/Allegiance.Core/Model/MissionGoals.cs`; per-game
  `games[].goals` resolves in `src/Allegiance.Server/ServerConfig.cs` and flows
  through assembly, `src/Allegiance.Core/Wire/MissionDef.cs`, lobby metadata and
  shared briefing text. `src/Allegiance.Core/Model/Mission.GoalObjects.cs`
  creates native initial flag pedestals/flags and neutral artifacts. Absent goals
  preserve the port's countdown/finale policy; `NativeDefaults()` explicitly
  selects native Reset's 100% conquest. Report: `docs/reports/P832A_GAME_GOALS.md`.
- **Mission registries and core ownership (P869)** — live insertion-ordered,
  identity-preserving object registries with O(1) membership/deletion, lazy
  model-owned site wrappers, and the separate team-lobby side in
  `src/Allegiance.Core/Model/Mission.Registry.cs`; shutdown/end-of-tick migration retirement
  in `src/Allegiance.Core/Model/Mission.Lifetime.cs`; shared named binary-core
  leases in `src/Allegiance.Core/Model/StaticCoreCache.cs`, also owned by
  `src/Allegiance.ClientCore/State/ClientWorld.MissionEntry.cs` and released on
  reset/session disposal. Client file revisions include mtime in the cache key.
  Tests editing shared constants use
  `tests/Allegiance.Core.Tests/CoreConstantOverride.cs` to clone them. Native:
  `Igc/missionigc.cpp:3033-3053,3506-3732`, `Igc/igc.h:5130-5197`.
  Waypoint command ownership lazily materializes `src/Allegiance.Core/Sim/Buoy.cs`
  when the registry is read; allocation/lifetime proofs: `tests/Allegiance.Core.Tests/P869bReviewTests.cs`.
  Evidence: `tests/Allegiance.Core.Tests/P869OwnershipTests.cs` and
  `docs/parity/p869-ownership.csv`; report `docs/reports/P869_REPORT.md`.
- **Static-core text fallback (P908)** — binary-first server/client core loading
  falls back to `<core>/Constants.csv` and native text version 1337 through
  `src/Allegiance.Core/Model/StaticCoreCache.cs`. The shared AOT-safe codecs in
  `src/Allegiance.Core/StaticCoreText/StaticCoreRoundtrip.cs` also serve
  `tools/core2txt/`; runtime validates complete tables before publishing a core.
  `src/Allegiance.ClientCore.Game/Assets/TextCoreAssets.cs` gives the game client's
  asset-source resolver the same fallback.
  `src/Allegiance.ClientCore/State/ClientMissionCoreCache.cs` tracks text revisions
  independently; `src/Allegiance.ClientCore/State/ClientWorld.MissionEntry.cs`
  refuses mismatched text/binary versions at join. Native:
  `Igc/missionigc.cpp:2390-2431,2637-2675`, `clintlib/clintlib.cpp:4212-4221`.
  Proof: `tests/Allegiance.Core.Tests/P908TextCoreTests.cs`,
  `tools/p908-text-core-proof/`; report: `docs/reports/P908_REPORT.md`.
- **File-map generation top-up (P864c / SIM-0748)** —
  `src/Allegiance.Core/Model/Mission.FileMap.cs` replaces unavailable station
  types from original local/effect plus side development techs, then fills only
  empty asteroid/treasure lists. Shared asteroid placement/He3 budgeting lives
  in `src/Allegiance.Core/MapGen/MissionMapGenerator.cs`; file-map resource
  defaults come from native Reset. Native: `Igc/missionigc.cpp:3977-4055`.
  Report: `docs/reports/P864c_REPORT.md`.
- **N-side showcase fleets (P927, opt-in bot policy)** — `spawn_scenario.sides`
  validates 2–6 actual mission sides in `tools/allegiance-mcp/ScenarioSideSpec.cs`;
  `tools/allegiance-mcp/MultiSideEnemy.cs` ranks reachable living observed enemies
  for waves, finale and aleph duties. Scout intel keeps all living threats;
  targetless fogged finales can arm a deadline. Worker plans/results and recovery
  retain every side; legacy two-side shapes stay pinned. Native server victory
  and deadline loops were already N-side. Operator reference: `docs/GUIDE.md`;
  report: `docs/reports/P927_REPORT.md`.
- **Per-match showcase map rotation (P926, preset policy)** — default-off
  `showcase.mapRotation` chooses file or generated entries before every configured
  world's assembly. `src/Allegiance.Server/MapRotationConfig.cs` preflights all
  entries and owns independent seeded streams; file-map asteroid top-ups also use
  the receipt's seed. `tools/allegiance-mcp/ShowcaseBattleSector.cs` derives a
  shared neutral rendezvous from public topology and re-resolves it each match;
  `tools/allegiance-mcp/BotManager.Exploration.cs` resets adapted fleets' scout intel on client mission generations.
  `tools/p819-side-bias-proof/matchups.py` groups results by map. Operator reference:
  `docs/GUIDE.md`; report: `docs/reports/P926_REPORT.md`. No new native rule.
- **Showcase match cap (P930, preset policy)** — `showcase.matchCapSeconds`
  defaults to 3600 simulation seconds (`0` off), applied after goal selection in
  `src/Allegiance.Server/Server.Lifecycle.cs` on boot and every fresh rebuild.
  A shorter authored countdown wins; research finales clamp to its end in
  `src/Allegiance.Server/Server.Showcase.cs`. Native `dtGameLength`
  (`Igc/igc.h:1162,1526-1528`) drives the ordinary clock and timeout ranking
  (`FedSrv/fsmission.cpp:2337-2504`), with the P914 station-kill preset option.
  Cap receipts come from `src/Allegiance.Server/Server.Periodic.cs`; tests:
  `tests/Allegiance.ClientCore.Tests/P930MatchCapTests.cs`,
  `tests/Allegiance.ClientCore.Tests/P930MatchCapLiveTests.cs`.
  Report: `MATCH_CAP_P930.md`.
- **Per-match goal rotation (P832g, preset policy)** — opt-in
  `showcase.goalRotation` (`cycle`/seeded `random`, no consecutive repeats),
  `src/Allegiance.Server/GoalRotationConfig.cs`; selects creator parameters before
  each fresh world/map in `src/Allegiance.Server/Server.Lifecycle.cs`, logs exact
  values on `[matchup]`, and uses ordinary MISSIONDEF/briefing for bots/clients.
  `SkirmishOptions.GoalRotation` forwards the same preset; absent preserves fixed
  goals. Example `tools/p832g-goal-rotation.json`; skill coverage joins goals by
  match in `scripts/showcase-skills.py`. Report: `docs/reports/P832G_GOAL_ROTATION.md`.
- **Collision damage flags (P1108)** — `src/Allegiance.Core/Sim/BlastDamage.cs`
  shares native `c_dmgidCollision` (NoWarn | NoDebris | NoFlare = 0xe0,
  `Igc/igc.h:558-564`) across physical collisions in
  `src/Allegiance.Core/Model/Sector.cs` and crowding/out-of-bounds in
  `src/Allegiance.Core/Sim/Ship.cs` (`Igc/shipIGC.cpp:398,423`). Matrix row 0,
  damage amounts and explicit loss causes stay unchanged. Consumer trace and
  regression evidence: `docs/reports/CROWDING_DAMAGE_TYPE_P1108.md`.
- **Friendly fire / allied visualization options (P856)** — the two native
  create-game `MissionParams` booleans, default off: `bAllowFriendlyFire`
  (`Igc/igc.h:1149`) and `bAllowAlliedViz` (`Igc/igc.h:1127`). Per-game
  `games[].allowFriendlyFire` / `games[].allowAlliedViz` resolve in
  `src/Allegiance.Server/ServerConfig.cs` (env
  `ALLEGIANCE_GAME_ALLOW_FRIENDLY_FIRE` / `ALLEGIANCE_GAME_ALLOW_ALLIED_VIZ`,
  CLI `--friendly-fire` / `--allied-viz`) and land on
  `Mission.AllowFriendlyFire` / `Mission.AllowAlliedViz` at assembly. Consumers:
  `src/Allegiance.Core/Sim/BlastDamage.cs` (ship/station/missile/probe damage),
  `src/Allegiance.Core/Sim/Probe.cs` (native armed-probe immunity + firing
  reveal), `src/Allegiance.Core/Model/Sector.cs` (allied visibility/scans) and
  `src/Allegiance.Core/Model/Mission.cs` (`RevealAlliedClusters`,
  `AreSidesFriendly` over live `Side.AllyGroup`). Advertised in
  `src/Allegiance.Core/Wire/MissionDef.cs` bits 28/6 and in the lobby directory
  game settings (client GAME DETAILS panel). Report:
  `docs/reports/P856_GAME_OPTIONS_FF_ALLIEDVIZ.md`.
- **Static core** — the parsed `PCore001.igc` asset: civilizations, hulls,
  parts, stations, asteroids, float constants. Key:
  `src/Allegiance.Core/Model/StaticCore.cs`,
  `src/Allegiance.Core/IgcReader.cs`, `src/Allegiance.Core/IgcFile.cs`.
- **Encrypted native core (P868)** — `src/Allegiance.Core/IgcReader.cs`
  decodes the cumulative DWORD XOR before walking body records. File loading
  uses explicit format selection (`ServerConfig.StaticCoreEncrypted` /
  JSON `staticCoreEncrypted`, default false); decrypted files can retain the
  native `zone_core.igc` name. Version/size prefixes stay plain. Native:
  `FedSrv/FedSrv.CPP:31-56,9304,9763`; tests:
  `tests/Allegiance.Core.Tests/P868EncryptedCoreTests.cs`.
- **Boarding and crew sector ownership (P1034)** — authenticated admin-only
  observer fallback, station-consistent remote boarding/launch, recursive crew
  membership and peer routing in `src/Allegiance.Server/Server.Docking.cs`
  (`MoveShipToSector`, `SendBoardedCluster`); warp forwarding in
  `src/Allegiance.Server/Server.Combat.cs` and immediate boarding status in
  `src/Allegiance.Server/Server.ShipCommands.cs`. Native:
  `Igc/shipIGC.h:245-254`, `Igc/stationIGC.cpp:379`,
  `FedSrv/FedSrv.CPP:2312-2316,2405-2406,2456-2457`,
  `FedSrv/fsship.cpp:745-769,918-929`. Proof:
  `tests/Allegiance.Core.Tests/P1034BoardingParityTests.cs`,
  `docs/parity/p1034-boarding.csv`; report:
  `docs/reports/R1B_BOARDING_PARITY_P1034.md`.
- **Ship** — player/bot vessel: flight, weapons, shields, cargo. Key:
  `src/Allegiance.Core/Sim/Ship.cs`. *Native:* `shipigc.cpp`, `fsship.cpp`.
- **Wingman defend acquisition (P952 audit)** — a guard needs a damaging
  primary weapon before acquiring threats near its protectee (native
  `Igc/shipIGC.cpp:2680-2695`); the return-to-defend rule is at `:2373-2406`.
  `src/Allegiance.Core/Sim/Ship.cs` implements it; armed/unarmed coverage lives
  in `tests/Allegiance.Core.Tests/P872NativeBehaviourTests.cs` and the armed
  movement proof in `tests/Allegiance.Core.Tests/NpcWingmanDefendLiveTests.cs`.
  P872 bisect and fixture correction: `docs/reports/NPC_DEFEND_BISECT_P952.md`.
- **Drone stock loadout (P956)** — every spawned drone carries its hull's
  preferred parts: `Ship.MountPreferredParts` (`src/Allegiance.Core/Sim/Ship.Equipment.cs`)
  is native `CreateDrone`'s fill (`Igc/common.cpp:2462-2480`), called by
  `src/Allegiance.Server/Server.cs` `SpawnNpcShip` for every production spawn
  (constructors, completed drone types/purchased drones, boot/rotation miners).
  Parts reach clients through the same-side NPC `EXPORT` (P366), the cross-side
  identity `EXPORT` (P349) and the spawn-time `LOADOUT_CHANGE` to same-side
  in-sector peers (`src/Allegiance.Server/Server.Combat.cs`,
  `FedSrv/fsship.cpp:511-542`). Proof:
  `tests/Allegiance.Core.Tests/DroneSpawnLoadoutTests.cs`;
  report `docs/reports/DRONE_LOADOUT_P956.md`.
- **Flight model / physics** — acceleration, drag, turn rates, afterburner.
  Key: `src/Allegiance.Core/Sim/` (`Acceleration`, `Physics`, `TurnRate`…).
  *Native:* `shipIGC.cpp`, `rotvel.cpp`.
- **Native NPC GotoPlan (P817/P875, production default)** — pure waypoint masks, reverse-drag
  stopping distance, warp route search, directional dodge/diversion, angular
  stopping drift, boost handling and builder/layer completion: `src/Allegiance.Core/Sim/NativeGotoPlan.cs`,
  `src/Allegiance.Core/Sim/Ship.NativeGotoPlan.cs`. Per-mission flag
  `sim.nativeGotoPlan` / `ALLEGIANCE_SIM_NATIVE_GOTOPLAN` defaults on in
  `src/Allegiance.Server/SimConfig.cs`; the environment overrides configuration.
  `src/Allegiance.Server/Server.Lifecycle.cs` binds it to each assembled mission.
  `docker-compose.yml` still explicitly defaults the environment override to `0`;
  see the deployment caveat in `docs/reports/P903_REPORT.md`.
  Native: `Igc/common.cpp:1157-2333`, `Igc/shipIGC.cpp:2795-2833`.
  Local A/B and independent C++ formula trace: `tools/p817-gotoplan-proof/`;
  report `docs/reports/P817_NATIVE_GOTOPLAN.md`.
- **Experimental native tick order (P906)** — independent, default-off server JSON
  `sim.nativeShipPhases` and `sim.nativeCollisionQueue` bind to each mission in
  `src/Allegiance.Server/Server.Lifecycle.cs`. Ship-wide preplot/plot/execute
  helpers live in `src/Allegiance.Core/Sim/Ship.TickOrder.cs`; the common swept
  contact timeline, bounce recalculation and final movement live in
  `src/Allegiance.Core/Model/Sector.TickOrder.cs`; zero-duration boundary tests
  use `src/Allegiance.Core/Collision/NarrowPhase.cs`. Native:
  `Igc/clusterIGC.cpp:170-345,592-706`, `_Utility/HitTest.cpp:187-202`. Existing `sim.nativeBroadcastOrder`
  remains separate and default off (`FedSrv/FedSrv.CPP:4237-4254`). All three
  rows remain partial pending the rig decision; limitations and the local
  200-client proof (`tools/p906-tick-order-proof/`) are recorded in
  `docs/reports/P906_REPORT.md`.
- **Discovery-aware server routing (P923)** — default-off server JSON
  `liveSettings.seenWarpRouting` binds `Mission.SeenWarpRoutingEnabled`.
  `src/Allegiance.Core/Model/Sector.cs` gates every legacy BFS edge through the
  ship's native personal/side visibility. `src/Allegiance.Core/Sim/Ship.WarpNavigation.cs`
  refreshes legacy and native NPC route caches on per-side warp discovery
  revisions or changed local scanner eligibility. Revisions include partner
  reveal and retain predictable visibility. Native GotoPlan already gates
  visibility with this flag off; only its cache refresh changes when enabled.
  Native: `Igc/common.cpp:920,987`, `Igc/shipIGC.h:341-389`,
  `FedSrv/FedSrv.CPP:10783-10799,11124-11126`. Tests:
  `tests/Allegiance.Core.Tests/P923SeenWarpRoutingTests.cs`,
  `tests/Allegiance.Core.Tests/P923SeenWarpRoutingLiveTests.cs`; measurements:
  `tools/p923-routing-proof/Program.cs`; report: `docs/reports/P923_REPORT.md`.
- **Mission replay identity (P903)** — first generation and rotation bookkeeping
  in `src/Allegiance.Server/Server.Lifecycle.cs` and
  `src/Allegiance.Server/Server.Lobby.cs` feeds `Mission.ReplayCount` and cached
  `GetContextName` in `src/Allegiance.Core/Model/Mission.cs`; the native context
  travels as `LobbyGameResult.GameId` on career reports. Native:
  `Igc/missionigc.cpp:3846-3857,4211-4238`, `FedSrv/fsmission.cpp:2766`.
  Production regression: `tests/Allegiance.Core.Tests/P903ProductionReachabilityTests.cs`.
- **Live generic model lookup / economic tick order (P904)** —
  `src/Allegiance.Core/Model/Mission.Lookup.cs` resolves the eight native
  command-target kinds from live registries; the server's chat/drone order
  resolver uses it so static records cannot override registry deletions.
  `src/Allegiance.Core/Model/Mission.cs` samples payday income after movement;
  `src/Allegiance.Server/Server.Broadcast.cs` resolves timeout before the
  Started-only ballot tail. Native: `Igc/missionigc.cpp:3386-3416`,
  `FedSrv/FedSrv.CPP:8245-8278`, `FedSrv/fsmission.cpp:2508-2592`.
  Certification (including independent old/new static-core consumer retirement):
  `tests/Allegiance.Core.Tests/P904CertificationTests.cs`,
  `docs/parity/p904-certification.csv`, `docs/reports/P904_REPORT.md`.
- **Cross-side visibility sweep (P131/P797/P835)** — the every-10th-pass
  scanner×target sweep behind `SeenBySide` (`Sector.ResolveCrossSideVisibility`,
  `Sim/VisibilityMath.cs`, `Sim/SideVisibilityState.cs`). P835 adds the sweep's
  sub-step timers (`vis.enumerate`/`vis.scan`/`vis.write`), a conservative
  exact-result occlusion pre-filter in `LineOfSightExist`, and the native
  last-spotter short-circuit (`FedSrv.CPP:10896-10903`, sticky spotter identity
  `FedSrv.CPP:11026`) — unconditional since P858 (the rig A/B rejected the
  `sim.visibilitySpotterCache` on/off flag; the identity rule is native
  behaviour and is wire-observable in OBJECT_SPOTTED). Clash-peak cost
  analysis + bench: `tools/P835Bench/`, report
  `docs/reports/P835_CLASH_PEAK_COST.md`; P1086 living-fleet guard, first-contact
  and sustained timings: `docs/reports/P835_LIVING_FLEET_P1086.md`; P858 flag removal:
  `docs/reports/P858_DROP_REJECTED_FLAGS.md`.
- **Ship sight / own scanner (SI1)** — a ship as a scanner reaches a quarter as far astern
  (`VisibilityMath.InDetectRange`, `shipBackward`; `Igc/shipIGC.h:341-378`); stations and probes are round.
  The client asks native `CanSee` (`Igc/shipIGC.h:380-389`) itself, every frame, in
  `src/Allegiance.ClientCore/State/ClientWorld.OwnSight.cs`; model, marker, radar, targeting, target pane
  and new-contact sound all read `ShipEntity.Seen`/`Visible`, not `Unknown`. Optional marker fade
  (`visuals.contacts.markerFade`): `src/Allegiance.ClientCore.Game/Rendering/ContactMarkerFade.cs`.
  Tools: `tools/si1-sight-delay/Program.cs` (delay from "in range" to "drawn"),
  `tools/si1-sight-proof/Program.cs` (real client frames). Tests:
  `tests/Allegiance.Core.Tests/SI1ShipScannerRuleTests.cs`,
  `tests/Allegiance.ClientCore.Tests/SI1OwnSightTests.cs`. Report: `docs/reports/SHIP_SIGHT_SI1.md`.
- **Spotting side effects (P851)** — what native books on the false→true edge of
  a side's own scanner: the first-sight score credits (`AddTargetSpot` for a
  high-value hull with its 50 s `RecentlySpotted` latch, `SpotWarp` /
  `SpotSpecialAsteroid`), the station `HandleNewEnemyCluster` miner re-command,
  and the rule that docked/boarded ships are neither scanners nor targets.
  Raised from `Sector.ResolveCrossSideVisibility`'s `FirstSightEffects` through
  `IIgcSite.SpotterCreditEvent` (credited in `Server.Combat.cs OnSpotterCredit`),
  with `Ship.MarkPreviouslySpotted`/`RecentlySpotted`. Report:
  `docs/reports/P851_CERTIFY.md`.
- **Treasure pickup broad phase and discovery latch (P1103)** — sector pickup
  candidates in `src/Allegiance.Core/Model/TreasurePickupGrid.cs` retain treasure
  registration order for the relative segment test and synchronous site callback.
  `src/Allegiance.Server/DiscoveryLatch.cs` stores the existing discovery
  membership in per-object bitmaps of reusable peer slots. Measurements and proofs are in
  `docs/reports/TREASURE_PICKUP_BROADPHASE_P1103.md`.
- **Treasure visibility export (P797/P1031)** — every treasure is
  `c_mtSeenBySide | c_mtPredictable` (`Igc/treasureIGC.cpp:167-177`), so a side
  learns about it only through its scanner net (`ShowObject`,
  `FedSrv/FedSrv.CPP:10750-10778`) or a seen-only join export
  (`FedSrv/fsmission.cpp:4224-4231`). The port's instant creation broadcast
  (`Server.Treasure.cs BroadcastGeneratedTreasure` / `SendTreasureSnapshot`,
  `Server.Docking.cs SendTreasureSpawnSectorWide`) is gated on
  `Sector.RefreshTreasureVisibility` (creation-time per-side scan) plus
  `SeenBySide`; the every-tick discovery sweep delivers later sighting edges.
  Report: `docs/reports/R1B_TREASURE_VISIBILITY_P1031.md`.
- **Mounted part** — an equipped part instance (weapon/shield/etc.) with its
  mount and state. `src/Allegiance.Core/Sim/MountedPart.cs`. *Native:*
  `mountc.cpp`.
- **Projectile / weapon** — guns and their rounds. `src/Allegiance.Core/Sim/Weapon.cs`,
  `Projectile.cs`, `BlastDamage.cs`. *Native:* `weaponigc.cpp`, `projectileigc.cpp`.
- **Own-shot echo** — the client draws its own gun rounds without waiting for the server, on native's weapon clock
  (first shot one burst after the press, one owed shot after a release, no catching up), and drops the server's copies.
  `src/Allegiance.ClientCore.Game/Flight/OwnShotEcho.cs`, fed every flight frame by `EmitOwnShots` in
  `Game1.FlightInput.cs`. *Native:* `Igc/weaponIGC.h:103-115`, `Igc/weaponIGC.cpp:142-348`. Timing proof:
  `tools/p1162-own-shot-proof/Program.cs`; ledger `docs/parity/p1162-own-shot.csv`; report `docs/reports/OWN_SHOT_PREDICTION_P1162.md`.
- **Lead solve** — the shared ballistic lead/intercept solve
  (`solveForLead` → `solveForImpact`), used by the AI *and* the client HUD.
  `src/Allegiance.Core/Sim/LeadSolver.cs` (pure), `ShipDodgeLaw.cs`
  (`SolveForImpact`). *Native:* `Igc/common.cpp:59-149`,
  `Igc/shipIGC.cpp:2464,2617`. Report P804.
- **Missile** — homing ordnance. `src/Allegiance.Core/Sim/Missile.cs`,
  `MissileIntercept.cs`. *Native:* `missileigc.cpp`.
- **Mine / probe / chaff** — deployable equipment.
  `src/Allegiance.Core/Sim/Mine.cs`, `Probe.cs`, `Chaff.cs`. *Native:*
  `mineigc.cpp`, `probeigc.cpp`, `chaffigc.cpp`. Native mine model radius is
  `DataMineTypeIGC.MineRadius` (derived tail field); the shadowed inherited
  `Radius` can contain uninitialized data and must not drive artifact clearance
  (`src/Allegiance.Core/Model/Mission.Treasure.cs`, P832d).
- **Asteroid** — ore-bearing rocks, mined for He3. `src/Allegiance.Core/Sim/Asteroid.cs`,
  `src/Allegiance.Core/Data/NativeAsteroidTypes.cs` (type table).
  *Native:* `asteroidigc.cpp`.
- **Asteroid spin (P252/P1005)** — `DataAsteroidIGC.Rotation` is **axis (3 floats) +
  an angular rate in radians/second** (native `Rotation`, `_Utility/Utility.h:515-562`;
  ports decode it raw at byte offset 40, `src/Allegiance.Core/Data/DataAsteroidIGC.cs`).
  The sim model turns by `angle·dt` each tick (`Igc/modelIGC.cpp:76-99`,
  `src/Allegiance.Core/Sim/Asteroid.cs` `Turn`) and the client draws it with
  `src/Allegiance.ClientCore.Game/Rendering/AsteroidSpin.cs` from the rock clock below. Only a recorded
  replay still steps it per frame, with `src/Allegiance.ClientCore.Game/Rendering/AsteroidSpinClock.cs`.
  Report `docs/reports/ASTEROID_SPIN_RATE_P1005.md`.
- **Turned hit shapes and the rock clock (HS1)** — stations and rocks collide in the attitude they are drawn in
  (`Igc/stationIGC.cpp:58-62`, `asteroidigc.cpp:41-45`). A spinning rock turns **before** the contacts of the
  tick (`Sector.TurnRocks` in `src/Allegiance.Core/Model/Sector.cs`; native `clusterIGC.cpp:233-321`). Its
  export carries the attitude of that moment, as native's does (`asteroidigc.cpp:91-97`;
  `src/Allegiance.Core/Wire/ExportAsteroid.cs`), and the client counts on from there on the server's clock
  (`src/Allegiance.ClientCore/State/ClientWorld.RockSpin.cs`). Anything new that builds a collider for a station
  or a rock must pass `Orientation`. Tests: `tests/Allegiance.Core.Tests/HS1TurnedHitShapeTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/HS1RockAttitudeTests.cs`; speed: `tools/hs1-turn-perf/Program.cs`.
  Report: `docs/reports/TURNED_HIT_SHAPES_HS1.md`.
- **Station / construction** — bases and their build queue.
  `src/Allegiance.Core/Sim/Station.cs`, `ConstructionPhase.cs`,
  `BuildingEffect.cs`. *Native:* `stationigc.cpp`, `construction.cpp`.
- **Construction shells and visual hand-off (P997)** —
  `src/Allegiance.ClientCore.Game/Rendering/BuildingEffectRenderer.cs` draws
  native `build.mdl` as two rotating textured spheres (violet additive outer,
  complementary source-alpha inner), sampled by
  `src/Allegiance.Core/Sim/ConstructionPhase.cs`.
  `src/Allegiance.ClientCore/State/ClientWorld.cs` keeps per-view
  `ConstructionVisuals` separate from MCP's shared `BuildingEffects`
  reservations. By default the client draws `BuildingEffects`, so the shell keeps
  native's shrink tail around the new station (`clintlib/appmsg.cpp:1706-1712`);
  the opt-in `visuals.constructionHandoff` flag draws `ConstructionVisuals`,
  which retire on station/asteroid hand-off. Missing station models produce a one-shot
  local notice through `src/Allegiance.ClientCore.Game/Rendering/StationFallbackWarnings.cs`.
  `src/Allegiance.ClientCore.Game/Rendering/NativeStationRenderer.cs` exposes
  its production `DecodeModel` for artwork-only Fast CI; the GPU audit and
  headless check live in `tests/Allegiance.ClientCore.MonoGame.Tests/P997ConstructionRenderTests.cs`.
  Proof: `tools/p997-construction-proof/`; report:
  `docs/reports/CONSTRUCTION_EFFECT_P997.md`.
- **Docking / landing bays** — the native InGarage geometric tests.
  `src/Allegiance.Core/Sim/DockApproach.cs`,
  `src/Allegiance.Core/Collision/HullLandingBayCache.cs`. *Native:* `dock.cpp`.
- **Station contact order (OS1)** — what happens when a ship touches a station: dock or board in front of the
  bay, station rescue, otherwise bounce; friends are not hurt while friendly fire is off
  (`Igc/shipIGC.cpp:719-1012`). One method for both collision paths: `ResolveShipStationContact` in
  `src/Allegiance.Core/Model/Sector.cs`. The per-tick dock and rescue passes only stand in for stations without a
  loaded shape or bay planes. Tests: `tests/Allegiance.Core.Tests/OS1StationContactTests.cs`. Report: `docs/reports/OWN_STATION_OS1.md`.
- **Own-ship bounce (OS2)** — the client bounces its own ship off stations and rocks at the contact, as native's client
  does (`Igc/shipIGC.cpp:719-1012`), with the server's shapes and code: `src/Allegiance.ClientCore/Flight/OwnShipContacts.cs`
  (what is solid, one step), `src/Allegiance.ClientCore/State/ClientWorld.Contacts.cs` (what the client knows is there),
  `src/Allegiance.ClientCore/Flight/CollisionShapes.cs` (the shapes) and `src/Allegiance.ClientCore/Flight/BounceFeedback.cs`
  (one noise for each bounce). The server leaves out a pose sent before the bounce: `Ship.PredatesBounce` in
  `src/Allegiance.Core/Sim/Ship.cs`. Measuring: `tools/os2-bounce-lab/`, real window `tools/os2-window-proof/`.
  Tests: `tests/Allegiance.Core.Tests/OS2OwnShipBounceTests.cs`. Report: `docs/reports/CLIENT_BOUNCE_OS2.md`.
- **Rounds that start a step inside a station (OS3)** — the ordinary combat pass sweeps the next step at today's speed, so an
  accelerating missile can start a step just inside a station it flew into; that is a hit. Only a round launched inside the
  station and never outside it since passes (P125): `InsideSinceLaunch` in `src/Allegiance.Core/Model/Sector.cs`. Native
  sweeps the stretch it then flies (`Igc/clusterIGC.cpp:239-346`). Measuring: `tools/os3-missile-lab/`, real window
  `tools/os3-window-proof/`. Tests: `tests/Allegiance.Core.Tests/OS3MissileThroughStationTests.cs`. Report:
  `docs/reports/MISSILE_THROUGH_STATION_OS3.md`.
- **Bounce glide (OS4)** — the push out of a rock or station (`Igc/shipIGC.cpp:514-616`) moves the ship tens of metres at
  once; the picture follows in 0.2 s. `src/Allegiance.ClientCore/Flight/BounceGlide.cs` (the fade), `DrawnBehind` in
  `src/Allegiance.ClientCore/Flight/OwnShipContacts.cs` (never into a wall). `_poses[me]` is the drawn ship, `_ownSim` and
  `OwnRealPose` (`src/Allegiance.ClientCore.Game/Game1.Prediction.cs`) the real one: shots, aim and sight use that.
  Measuring: `os2-bounce-lab glide`. Tests: `tests/Allegiance.Core.Tests/OS4BounceGlideTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/OS4DrawnShipTests.cs`. Report: `docs/reports/BOUNCE_PICTURE_OS4.md`.
- **Treasure / loot** — dropped items and pod rescue.
  `src/Allegiance.Core/Sim/Treasure.cs`,
  `src/Allegiance.Core/TreasureMountPicker.cs`. *Native:* `treasureigc.cpp`.
- **Economy** — money, payday, donation, refunds.
  `src/Allegiance.Core/Sim/` (`Money`, `Payday`…), server side
  `src/Allegiance.Server/Server.Economy.cs`.
- **Time / ticking** — fixed-rate simulation loop and time dilation.
  `src/Allegiance.Server/Server.Periodic.cs`,
  `src/Allegiance.Core/Sim/TimeDilationController.cs`. *Native:* the
  20/60 updates-per-second heartbeat.
- **Tick profiler** — the feature-flagged per-window profiler for the server
  tick: `[tickprof]` per-bucket mean/p95/max lines, P619 `[slowtick]` capture,
  P838 `[gcprof]` per-window GC pause/collection/allocation line with per-step
  allocation attribution, P1135 per-window `[counters]` (teammate pairs/status
  packets, `pose.rank`/`pose.cadence` buckets, scanner misses vs line-of-sight
  tests, station broad-phase visits vs narrow tests, `broadphase.*`).
  `src/Allegiance.Core/Profiling/TickProfiler.cs`;
  env `ALLEGIANCE_TICK_PROFILER`, `ALLEGIANCE_TICK_PROFILER_INTERVAL`,
  `ALLEGIANCE_SLOW_TICK_MS`. Report: `docs/reports/P838_GC_PROFILE.md`.
- **Broadcast byte / update-age telemetry (P983)** — the default-off `profiler.broadcastBudget`
  diagnostic: per-peer + server-wide rolling 5 × 1 s byte/frame counters by category (heavy
  ship update, light/ranked pose, reliable/keyed, chat/lobby, other) and the newest pose age
  (sim ms) per peer per visible ship, reported on the P600 profiler window/CSV.
  `src/Allegiance.Server/BroadcastTelemetry.cs`, `src/Allegiance.Server/Server.BroadcastTelemetry.cs`;
  the categories are tagged at the send sites in `src/Allegiance.Server/Server.BroadcastSnapshot.cs`,
  `src/Allegiance.Server/Server.RankedPose.cs`, `src/Allegiance.Server/Server.Broadcast.cs`,
  `src/Allegiance.Server/Server.InterestTiers.cs`, `src/Allegiance.Server/Server.Callbacks.cs`;
  env `ALLEGIANCE_BROADCAST_TELEMETRY`. Report: `docs/reports/BROADCAST_TELEMETRY_P983.md`.
- **Broadcast lane breakdown + stale-age reasons (P990)** — the same flag, opened up: `[bb-lane]` /
  `[bb-other]` (ordered one-shot lane per wire *fmid*, read off each frame's own headers at the sink) /
  `[bb-keyed]` (coalescing lane per coalesce-key family) / `[bb-age-why]` (why each pair older than 3 s or
  never posed is stale: docked, dead, lifepod, parented, otherSector, viewerNotSwept, stationary,
  starved, subjectUnknown, newPair, unserved), plus the `PoseStampTable` dense per-peer stamp table that
  replaced P983's `Dictionary<short,double>`.
  `src/Allegiance.Server/BroadcastTelemetry.cs` (`PoseStampTable`, lane rings, `RecordSendFrame`),
  `src/Allegiance.Server/Server.BroadcastTelemetry.cs` (`StaleReason`, `ClassifyStale`, `AddLaneReport`,
  `AddAgeReport`), `src/Allegiance.Server/Server.UpdateCadence.cs` (`TrackedShipIds`).
  Report: `docs/reports/BROADCAST_SLICE_D_P990.md`.
  P1009's steady-state performance guard compares against frozen original P990
  accounting in `tests/Allegiance.Core.Tests/Fixtures/P990BroadcastTelemetryBaseline.cs`;
  same-host evidence and budget derivation: `docs/reports/P990_OVERHEAD_P1009.md`.
- **SHIP_STATUS change gate (P991)** — `broadcast.shipStatusChangeGate` (default on since 2026-11-10, rig A/B b105/b106) that makes every
  `FM_S_SHIP_STATUS(90)` send edge-triggered on the wire content, native's per-frame rule
  (`FedSrv/FedSrv.CPP:3665-3719`: per side, per ship, `if (*pss != *pssOld)`), replacing the port's three
  periodic refreshes (own ship 40 ticks, same-side teammates 100 ticks per recipient phase, cross-side seen
  enemies 100 ticks per pair phase) and adding native's join-time per-ship dump
  (`FedSrv/fsmission.cpp:4303-4323`). State is one content value per (side, subject) — native's
  `m_rgShipStatus` shape — dropped at departure, park, migration, rotation and id reuse.
  `src/Allegiance.Server/Server.ShipStatusGate.cs` (`ShipStatusContent`, `StatusGateCrossSide`,
  `SendStatusDumpToJoiner`), the decision sites in `src/Allegiance.Server/Server.Broadcast.cs`
  (`SweepShipDetection`, `BroadcastShipStates*`, `SweepCrossSideShipStatuses`) and the pooled encoders in
  `src/Allegiance.Server/Server.BroadcastBuffers.cs`; env `ALLEGIANCE_BROADCAST_SHIP_STATUS_CHANGE_GATE`.
  Flag off is byte-identical to the pre-P991 wire (pinned).
  Report: `docs/reports/SHIP_STATUS_CHANGE_GATE_P991.md`.
- **Compact gunfire batches (P994, default ON since rig A/B b108–b111, 2026-11-11)** — `broadcast.gunfireBatch` /
  `ALLEGIANCE_BROADCAST_GUNFIRE_BATCH` replaces selected 12/213 deliveries with
  ordered `GUNFIRE_BATCH(221)` records. Codec: `src/Allegiance.Core/Wire/GunfireBatch.cs`;
  reusable recipient builders and shared encoding: `src/Allegiance.Server/Server.GunfireBatch.cs`.
  Source pose dependencies and audiences remain in `src/Allegiance.Server/Server.FireAudience.cs`.
  Both client paths expand to legacy message objects; exact IDs, spawn position
  and lifespan preserve own-echo and bot attribution. Native array/compact-value
  inspiration: `Inc/Messages.h:890-900`, `Igc/igc.h:2198-2255`.
  Report: `docs/reports/GUNFIRE_BATCH_P994.md`.
- **Gunfire traffic study (P992)** — why the port relays every shot and hit and what a change would save:
  `PROJECTILE_INSTANCE(12)` is one 58-byte frame per shot per peer in the shooter's sector (native has no such
  server→client message: its clients fire from the `stateM` fire bits their ship updates carry), `PROJECTILE_HULL_HIT(213)`
  is one 48-byte frame per landed round to the same audience, and the fire relay also drags a
  `SINGLE_SHIP_UPDATE(78)` 0.5 s pose refresh plus a first-sight `EXPORT(26)`/`SHIP_STATUS(90)` — 112 B per shot per
  recipient, 33 % of egress on a rig-shaped fixture. Send sites `src/Allegiance.Server/Server.Combat.cs`
  (`BroadcastProjectileInstance`, `BroadcastProjectileHullHit`), audience `src/Allegiance.Server/Server.FireAudience.cs`
  (`BroadcastShipEmission`, `EnsureEmissionPose`), consumers `src/Allegiance.ClientCore/State/ClientWorld.cs` +
  `src/Allegiance.ClientCore.Game/Game1.Rendering.cs` / `Rendering/HullHitSparkParticles.cs` (the 5 900 u
  `ProjectileVisibility` radius) and `tools/allegiance-mcp/BotManager.cs` (own-hit credit from 213). Offline
  calculator + loopback fixture: `tests/Allegiance.Core.Tests/P992GunfireTrafficTests.cs`.
  Report: `docs/reports/GUNFIRE_TRAFFIC_P992.md`. P1002 measures delivered records
  separately from legacy frames / compact batches, with simulation inside the
  recorded tick; original stock calculator and audience bounds remain pinned.
  Investigation and OFF-control exception for P990:
  `docs/reports/GUNFIRE_FIXTURE_REBASELINE_P1002.md`.
- **Fire-audience distance cull (P993)** — default-off `broadcast.fireAudienceCull` that relays a
  `PROJECTILE_INSTANCE(12)` (ship or probe round) only to viewers that can DRAW it: today's
  `EmissionVisible` audience **and** the recipient's own ship within the client's own 5 900 u projectile
  draw radius (`ProjectileDrawRadius.WorldUnits`, the one constant
  `Allegiance.ClientCore.State.ProjectileVisibility.VisibilityRadius` also reads) plus a travel margin
  `(|v_round| + ship.MovementSpeedLimit()) × projectileType.Lifespan` (a NECESSARY condition for a drawn
  round, so no drawn pixel is lost; 0 % of the 12 lane culled in a packed fight, 31 % in a spread one).
  The shooter's own peer (own-echo de-dup, bot own-round counter) and admin free-camera views are never
  culled; `PROJECTILE_HULL_HIT(213)`'s audience is untouched (bots consume it). A culled (viewer, shooter)
  pair skips the `EnsureEmissionPose` dependency for that round. `src/Allegiance.Server/Server.FireAudience.cs`
  (`ResolveFireAudienceCull`, `EmissionCullOrigin`, `ProjectileDrawRangeKeeps`, `FireAudienceCullKeeps`,
  `[fire-audience] … culled=`), `src/Allegiance.Core/Sim/ProjectileDrawRadius.cs`; env
  `ALLEGIANCE_BROADCAST_FIRE_AUDIENCE_CULL`. Flag off is byte-identical to the pre-P993 wire (pinned).
  Report: `docs/reports/FIRE_AUDIENCE_CULL_P993.md`.
- **Pool scheduling / UDP handoff metrics (P907)** — profiler-gated, process-wide
  `[thread-pool]` counters and a reusable once-per-second queue-delay probe in
  `src/Allegiance.Core/Profiling/ThreadPoolTelemetry.cs`; host UDP callback-entry
  to dedicated-worker delays in `src/Allegiance.Core/Transport/UdpTransport.ReceiveDelay.cs`.
  `src/Allegiance.Server/Server.SchedulingMetrics.cs` emits both on profiler windows,
  including embedded hosts via the existing client log tee. Kernel arrival time
  is unavailable; the probe is a scheduling proxy. `profiler.schedulingMetrics`
  disables these additions for cost A/B only. Proof: `tools/p907-scheduling-proof/`;
  independent sampled GCAllocationTick totals (proof only) in
  `tools/p895-transport-proof/AllocationEventMeter.cs` cross-check decreasing
  runtime cumulative allocation counters without changing GC settings;
  meaning and rig plan: `docs/reports/P907_REPORT.md`, `docs/UDP_TRANSPORT.md`.
- **Sector collision and model scratch (P928)** — each sector owns a leased
  `src/Allegiance.Core/Collision/CollisionDetector.cs` with resettable collider
  slots (`src/Allegiance.Core/Collision/Collider.cs`) and reusable geometry/result
  buffers. `src/Allegiance.Core/Model/Sector.Scratch.cs` captures fresh ordered
  model membership for each pass; disposal clears references and nested callbacks
  use independent storage. Weapon updates retain a stable per-ship turret snapshot.
  No simulation rule or flag changes. Pre-refactor 500-tick byte-identity fixture:
  `tests/Allegiance.Core.Tests/Fixtures/P928Golden.csv`; replay and allocation
  reporter: `tools/p928-allocation-proof/`; report `docs/reports/P928_REPORT.md`.
- **Random / determinism (P958)** — `Mission.Random` in
  `src/Allegiance.Core/Model/Mission.cs` defaults to the ambient generator;
  `Server.SimulationRandom` in `src/Allegiance.Server/Server.cs` optionally shares
  a seeded stream across assembly, ejection, warp exits, separation, launches,
  drops, chaff, complaints, weapons, probes and treasures. Existing map-seed
  precedence stays in `src/Allegiance.Core/MapGen/MapRandom.cs`; an explicitly
  seeded server also seeds otherwise-unseeded map resource generation.
  `tests/Allegiance.Core.Tests/P958SimulationRandomTests.cs` compares complete
  200-pod telemetry; `tools/p958-pod-load.py` sweeps seeds and records traces.
  Native shared `rand`/`srand`: `zlib/zmath.h:114-129`,
  `FedSrv/FedSrv.CPP:10245`. Report: `docs/reports/POD_LOAD_P958.md`.

## 2. Wire / FEDMSG (`src/Allegiance.Core/Wire`)

- **FEDMSG** — the fixed-function message-format id numbers that tag every
  packet. `src/Allegiance.Core/Wire/FedMsgCrc.cs`,
 `src/Allegiance.Core/Wire/NotSupportedFedMsgs.cs`. *Native:*
 `~/Development/Allegiance/src/ObjEdit/FedMsgs.h`. Audit:
 `docs/parity/fedmsg-wiring.csv`,
 `docs/reports/P627_FEDMSG_WIRING_AUDIT.md`.
- **Codec (message)** — one file per wire message, e.g. `AsteroidsUpdate.cs`,
  `ShipUpdate.cs`, `ChatMessage.cs`, `MissionDef.cs`, `ClusterInfo.cs`,
  `MineWire.cs`, `ProjectileBroadcast.cs`. Under `src/Allegiance.Core/Wire/`.
  *Native:* each ports a `Msg*.cpp` handler.
- **CaptureStream** — the binary session capture/encrypt framing.
  `src/Allegiance.Core/Wire/CaptureStream.cs`.
- **Message CRC** — crc32 of the plaintext message, the modern integrity
  mechanism. `src/Allegiance.Core/Wire/FedMsgCrc.cs`.
- **The wire-data HUD source** — the native values the HUD needs, read the
  native way (P786). `src/Allegiance.ClientCore.Game/Rendering/HudWireValues.cs`,
  report `docs/reports/P786_HUD_WIRE_DATA.md`.
- **Per-thread render cache** — a value/formatted-string cache in the HUD draw
  path that is `[ThreadStatic]` instead of a shared static `Dictionary`, so parallel
  client windows (and parallel xUnit collections) cannot corrupt each other while a
  steady frame still returns the same instance and allocates nothing. Sites:
  `src/Allegiance.ClientCore.Game/Rendering/RadarLabelModel.cs`,
  `Rendering/HudStringCache.cs`, `Rendering/RadarLabelDeclutter.cs`,
  `Rendering/ShipRenderScale.cs`, `Rendering/MissileModelSource.cs`,
  `Rendering/TargetPaneModel.cs`. Report `docs/reports/CI_FAST_TIMING_P1049.md`.

## 3. Server (`src/Allegiance.Server`)

- **Collision event audience (P1094)** — `src/Allegiance.Server/Server.CollisionRoster.cs` groups seated peers in wire order for the open snapshot. `src/Allegiance.Server/Server.Combat.cs` checks live ownership, exports and visibility at each contact. Attribution and the 400-seat reproduction are in `docs/reports/LATE_MATCH_UPDATE_SPIKES_P1094.md`.

- **Own pose and verbose log allocation (P1102)** — `src/Allegiance.Server/Server.BroadcastSnapshot.cs`
  packs the native ripcord byte into each owner’s update. Parallel builders stage a packet lease and a
  last-broadcast pose for ordered application. `src/Allegiance.Core/ConsoleLog.cs` gates interpolated
  diagnostic formatting while counting each attempt. Measurements and audit in
  `docs/reports/BUILDER_LOG_ALLOCATION_P1102.md`.

- **Teammate broadcast scratch (P1089)** — the parallel builder in
  `src/Allegiance.Server/Server.Broadcast.cs` owns one reusable result per
  snapshot index. `src/Allegiance.Server/Server.TeammateScratch.cs` clears
  its packets and pending effects after ordered application or failure.
  Measurement and retention bounds are in `docs/reports/TEAMMATE_SCRATCH_REUSE_P1089.md`.

- **Hit-location log (MA043)** — developer log, off unless `hitLocationLog` in server.json names a file:
  one JSON line per hit on a ship, with the convex collision part ("part index", file order in the
  `.cvh`), the contact point in the ship's own frame, and whether shield or hull took it. Observation
  only: `src/Allegiance.Core/Sim/HitLocation.cs` (recorder, null when off),
  `src/Allegiance.Core/Collision/HitContactPoint.cs` (contact point), and
  `src/Allegiance.Server/HitLocationLog.cs` (background writer). `tools/hit-location-table.py` makes
  the table per hull; `tools/ma043-hit-location-proof/Program.cs` runs a local match and draws the
  coloured parts. Report: `docs/reports/HIT_LOCATION_LOG_MA043.md`.

- **Battle log (SB1)** — a server option, off by default (`battleLog` in server.json or `ALLEGIANCE_BATTLE_LOG`): one
  `.albl` file per match with every ship, shot, missile, mine, probe, explosion, station, rock and aleph of every sector,
  each tick, and no names. `src/Allegiance.Server/BattleRecorder.cs` copies after the tick
  (`src/Allegiance.Server/Server.BattleLog.cs` opens and closes the files), `src/Allegiance.Core/Recording/` holds the
  format, the writer thread and the reader. `tools/battle-export` reads it
  (`src/Allegiance.ClientCore/Replay/BattleLogExport.cs`). Format: `docs/BATTLE_LOG.md`; report: `docs/reports/BATTLE_LOG_SB1.md`;
  cost and proof: `tools/sb1-battle-log-proof/Program.cs`. Tests: `tests/Allegiance.Core.Tests/SB1BattleLogTests.cs`,
  `tests/Allegiance.ClientCore.Tests/SB1BattleLogExportTests.cs`.

- **Hull part names (MA044)** — engine, weapon, body or unknown for a convex collision part. "Engine point" is a
  model frame with `thrust` in its name, "weapon mount" a core hardpoint with a frame in the `.cvh`. The rule is
  `tools/hull-parts/HullPartRule.cs`, the agreed list for three ships `data/hull-parts/ma044-parts.json`; nothing in
  the game reads either. `tools/hull-parts/Program.cs` names any hull or surveys all of them. Report:
  `docs/reports/HULL_PARTS_MA044B.md`.

- **Movement report (MA041)** — operator log, off unless `movementReport` is true in server.json: position
  corrections (`SHIP_RESET`) per player and match, and one `[movement]` line at the end of the match for each player
  whose pattern is unusual, with cause (launch, warp, collision, bad connection, none known), bursts, delay and loss.
  Observation only: `src/Allegiance.Server/MovementReport.cs` (counting and the rule),
  `src/Allegiance.Server/Server.MovementReport.cs` (hooks). It watches the port of native
  `Igc/shipIGC.cpp:3139-3213` and `FedSrv/fsship.cpp:1173-1202` in `src/Allegiance.Server/Server.Dispatch.cs`.
  `tools/ma041-movement-proof/MovementLab.cs` flies simulated pilots, honest and not, against the real server.
  Report: `docs/reports/MOVEMENT_REPORT_MA041.md`.

- **File space and model space of a `.cvh` (P1171)** — native negates x of every hull centre and vertex as it
  loads the file (`_Utility/HitTest.cpp:715,735-737`). `src/Allegiance.Core/Collision/CvhReader.cs` keeps the
  raw file values ("file space", for tools and the Rust fixtures);
  `src/Allegiance.Core/Collision/Collider.cs` flips once, for everything the simulation collides ("model
  space"). Named frames flip in `src/Allegiance.Core/Collision/HullLandingBay.cs`. Do not flip again in a
  caller. Tests: `tests/Allegiance.Core.Tests/P1171CollisionMirrorTests.cs`; measurement:
  `tools/ma043-hit-location-proof/PartsPicture.cs` (`mirror`). Report: `docs/reports/COLLISION_MIRROR_P1171.md`.

- **Perpetual public battle and play log (P1071)** — default-off bounded asynchronous
  monthly JSONL logging in `src/Allegiance.Server/PlayLog.cs`, wired to accepted joins,
  native score deltas, disconnects and match boundaries by
  `src/Allegiance.Server/Server.PlayLog.cs`. Shared telemetry-only bot name patterns
  live in `src/Allegiance.Core/Identity/BotNameRules.cs`. The two-side random-civ
  example is `docker/public/server.perpetual.example.json`; external MCP backfill
  (`--backfill-seats`) lives in `tools/allegiance-mcp/BackfillDriver.cs`,
  `BackfillSeats.cs` and `BotManager.Backfill.cs` in that project. Protected commander
  and economy clients count as seats. `tools/play-report.py` aggregates completed
  sessions and match participation. Operator guide: `docs/PUBLIC_PERPETUAL_BATTLE.md`;
  parity: `docs/parity/p1071-perpetual-battle.csv`; report:
  `docs/reports/PERPETUAL_BATTLE_P1071.md`. Analytics/backfill are port orchestration;
  native imbalance exceptions and admission stay unchanged.

- **Backfill recovery (P1085)** — private fresh-probe seating and commander registration in
  `tools/allegiance-mcp/BotManager.Backfill.cs`; the tracked recovery task and
  per-side combat admission pacing live in `tools/allegiance-mcp/BackfillDriver.cs`.
  `tools/allegiance-mcp/BackfillRetry.cs` supplies bounded exponential delays with
  jitter and a once-per-episode ten-minute not-ready signal. Probe replacement
  respects owned reconnects and reuses native ready-up. Real loopback outage,
  exhausted resume, initial validation failure and disposal proof:
  `tests/Allegiance.ClientCore.Tests/P1085BackfillRecoveryLiveTests.cs`; schedule and
  liveness checks: `tests/Allegiance.ClientCore.Tests/P1085BackfillRecoveryTests.cs`.
  Report: `docs/reports/BACKFILL_PROBE_RECOVERY_P1085.md`. Port orchestration only.

- **Rust config coverage and runtime status (RS-F03)** —
  `tools/rs-oracle/config/check.py` compares writable DTO schema properties and
  append-only `docs/plans/rust-server/ledger/config.csv` in both directions before
  .NET runs; `tools/rs-oracle/config/build_manifest.py` shares the nested paths
  and generates the complete manifest. Reviewed consumer IDs and citations live
  in `tools/rs-oracle/config/supported.json`; bootstrap uses that manifest status.
  Receipt: `docs/reports/RS_F03_CONFIG_LEDGER.md`.
- **Boot / config** — arg parsing and config load/override (`--config`,
  `--key value`, `--map-seed`). `src/Allegiance.Server/Program.cs`,
  `src/Allegiance.Server/ServerConfig.cs` (`ServerConfigLoader.ApplyCli`).
- **Lifecycle / mission assembly** — `Server.Lifecycle.cs` builds missions from
  `GameConfig` (map load **or** `mapGen`), `Server.Periodic.cs` ticks the world.
- **Lobby heartbeat** — announces the server to the lobby directory.
  `src/Allegiance.Server/LobbyHeartbeat.cs`. Publication is driven by native's
  dirty flag: `Server.MarkLobbyDirty`/`LobbyDirtyVersion` bumps on every native
  `SetLobbyIsDirty` call site and the heartbeat republishes on the first tick
  after the 10 s coalesce (`FedSrv/fsmission.cpp:5606-5628`).
- **Lobby mission info (P866)** — the full `pfmLobbyMissionInfo` payload
  (player/noat counts, per-team caps, slot-availability scan, armed countdown
  offset, squad game, eject pods, invulnerable stations, playing squads) on the
  register payload: `src/Allegiance.Server/Server.MissionParams.cs`
  (`SnapshotLobbyGameParams`, `LobbyMissionLive`), `LobbyHeartbeat.cs`
  (`LobbyGameParams`), `src/Allegiance.Lobby/ServerListing.cs`
  (`GameParamsDto`/`GameParamsRequest`). Native:
  `FedSrv/fsmission.cpp:3983-4096`.
- **Mission cookies / chosen-game joins (P883)** — server-lifetime unique
  `Mission.Cookie` addresses each configured or provisioned game; resets retain
  the cookie. `src/Allegiance.Server/Server.MissionCookies.cs` resolves native
  LOGONREQ `dwCookie` (NA → first), and pending peers retain their selected
  mission. Registry `missions[]` and `/api/games` ready acknowledgements carry
  the cookie through both client join flows. Reconnect uses the optional tagged
  `LogonRequest.ResumeToken` extension; side choice remains POSITIONREQ.
  `src/Allegiance.Server/Server.Broadcast.cs` and
  `src/Allegiance.Server/CrossSideSweepCache.cs` scope audiences and topology
  caches by mission so local side/cluster ids cannot cross game boundaries.
  Native: `FedSrv/FedSrv.CPP:489-515`, `FedSrv/fsmission.h:229-235`.
  Proof: `tests/Allegiance.Core.Tests/P883MissionCookieTests.cs`,
  `tools/p883-join-proof/`; report: `docs/reports/P883_REPORT.md`.
- **Native server counters (P866)** — `cTimeouts`/`cPacketsOut`/`cBytesOut` and
  their per-second twins as named, thread-safe counters fed where the port
  hands guaranteed frames to the per-peer send queue and where an unrequested
  connection loss retires a player; reported on a `[server-counters]` window
  line. `src/Allegiance.Core/Transport/ServerCounters.cs`,
  `src/Allegiance.Server/Server.Egress.cs`. Native:
  `FedSrv/counters.h:10-21`, `FedSrv/FedSrv.CPP:4558-4562,4613-4652`.
- **Event audiences** — every KILL/MINE broadcast's recipient set is named after
  the native group it ports: `Server.RealSideAudience` (native
  `GetGroupRealSides()`, `FedSrv/fsmission.h:361`, seated players only —
  `fsship.cpp:1073-1078`) for whole-mission KILL notices, and the per-side eye
  gate (`Asteroid.GetCurrentEye`) for `ASTEROID_MINED`. `Server.FireAudience.cs`,
  `Server.Combat.cs`, `Server.Research.cs`. Native: `FedSrv/FedSrv.CPP:11429-11457,
  12454-12483,12512-12540`.
- **Combat fire gates (P1030)** — the untrusted `FM_C_FIRE_EXPENDABLE(82)` /
  `FM_CS_FIRE_MISSILE(70)` handlers and the local/NPC held-input leg share one
  readiness gate per launcher instead of trusting the client: alive, real side,
  `MountedFraction >= 1`, deadline passed with the 0.5 s
  `Ship.FireLoadToleranceSeconds` wire window, ripcord only tolerated for chaff,
  and a player lock bounded by the server's per-tick `Ship.MissileLock`. Arming
  the deadline *before* the deployment (never shortening a pending one) is what
  stops a single UDP packet from dumping a load; a salvage pickup mounts at
  fraction 0 and a negative mount reads the cargo hold.
  `src/Allegiance.Core/Sim/Ship.Equipment.cs` (`FireDispenser`, `UpdateDispenser`),
  `src/Allegiance.Core/Sim/Ship.cs` (`TryFireMissile`, `UpdateMountedMissileLock`),
  `src/Allegiance.Server/Server.ShipCommands.cs` (`HandleTreasureAck`). Native:
  `Igc/dispenserigc.cpp:88-119`, `Igc/magazineigc.cpp:85-176`,
  `FedSrv/FedSrv.CPP:5408-5510,5615-5780,6094-6152`.
- **Discovery responder** — the P731 UDP "Find Server" responder.
  `src/Allegiance.Server/Discovery/`.
- **Broadcast** — sending ship/asteroid/station updates to peers, coalesced and
  interest-tiered. `Server.Broadcast.cs`, `BroadcastSnapshot.cs`,
  `Server.InterestTiers.cs`.
- **Ship arrivals (GH1)** — which remote ships are in the viewer's sector, native's `GetCluster() != NULL`. The server
  announces each ship that enters a viewer's sector with one guaranteed SINGLE_SHIP_UPDATE
  (`SingleShipUpdate.ArrivalTarget`), before its first position: `src/Allegiance.Server/Server.Arrivals.cs`
  (`AnnounceArrivals`; `ForgetArrivals` where SET_CLUSTER is sent, `ForgetArrival` where a kill or departure is sent).
  The client keeps the set in `src/Allegiance.ClientCore/State/ClientWorld.SectorShips.cs`: a position update may only
  move a ship in it, because a kill in the ordered lane can overtake an older position in the stream lane. Without
  arrivals (older servers and recordings) a position still shows a ship, but never a dead one. Native:
  `clintlib/appmsg.cpp:727,813,1160-1170`, `FedSrv/fsship.cpp:511-545,747-808`. The test proxy that holds back only the
  position streams is `GH1LagProxy` in `tests/Allegiance.ClientCore.Tests/GH1GhostShipSupport.cs`.
- **Lock-stepped pump (P1020)** — live-test pattern for a coalesced, latest-wins per-tick stream: tick the server
  once, wait until the client world holds that tick's value, then tick again, so every edge the server crosses is
  one the client observes (a free-running pump may deliver fewer frames than it ticks). Start the behaviour under
  test only after the client is seated and in sync. `LockstepPumpUntil` in
  `tests/Allegiance.ClientCore.Tests/MissileLockLiveTests.cs`; missile-lock tips are
  `src/Allegiance.ClientCore/State/MissileLockFeedback.cs` (native `WinTrek/console.cpp:935-950`).
- **Server-clock deadline check (P1021)** — live-test pattern for a server timer: step `TickSim` alone and judge the
  deadline from server state on the server's sim clock (last tick still short of it, next tick at or past it);
  check the client's receipt separately as delivery. Never read the sim clock when a client receive thread
  surfaces the result — a fast pump runs ~40 sim-seconds per wall-second. Side-select auto-seat (P763):
  `tests/Allegiance.Core.Tests/LiveSideSelectTests.cs`, seam `TestPendingSideSelectConnectSimTime` in
  `src/Allegiance.Server/Server.cs`.
- **Boarded source pose (P891)** — launch copies the parent's guaranteed
  `SET_CLUSTER` to its passengers (`src/Allegiance.Server/Server.Docking.cs`);
  `src/Allegiance.ClientCore/State/ClientWorld.cs` keeps child identity/cookie
  while leaving the hangar. Airborne children receive a separate parent slot
  in the existing HEAVY packet outside the remote quota, shared by
  `src/Allegiance.Server/Server.RankedPose.cs`,
  `src/Allegiance.Server/Server.Broadcast.cs` and
  `src/Allegiance.Server/Server.InterestTiers.cs`. This cadence is an explicit
  renderer adaptation: native ranks the parent and locally simulates it.
  Native phases/classification: `docs/parity/p891-boarded-pose.csv`;
  report: `docs/reports/P891_REPORT.md`.
- **Server-authorized reposition cookie (P1029)** — every server-initiated move of a player's own ship rotates
  its per-peer pose cookie and tells the client the new cluster, or the client echoes a stale cookie and every
  later `SHIP_UPDATE` is dropped whole (native `FedSrv.CPP:4851-4864`). One helper does the per-peer half of
  native `CFSPlayer::SetCluster` (`fsship.cpp:742-767`): `Server.SendOwnerSetCluster`
  (`Server.Combat.cs`) updates `LiveShip.Sector`, sends `SET_CLUSTER(7)` with `NextCookie(EnsurePeerUpdate(conn))`
  plus the destination treasure snapshot — used by an aleph warp (`OnShipWarped`) and the ripcord teleport
  (`Server.Docking.cs PerformRipcordTeleport`, native `UseRipcord` → `SetCluster`, `FedSrv.CPP:13482`; also sent
  for a same-sector move, `Igc/shipIGC.h:233-240`). `PerformRelaunch` stamps the lander's fresh cookie on
  `RELAUNCH_SHIP` for a player (`FedSrv.CPP:13015-13016`); child-ship propagation stays with P1034.
  Proof: `tests/Allegiance.Core.Tests/P1029RepositionSyncTests.cs`; `docs/parity/p1029-reposition-sync.csv`.
- **Turret relay (one-shot "last update kind")** — a boarded gunner's accepted
  `ACTIVE_TURRET_UPDATE(99)` is stored (`Server._lastTurretUpdates`, native
  `m_atu`) and relayed to every other cluster player by exactly ONE
  ship-update pass (`Server._pendingTurretRelays`, native `m_ucLastUpdate` +
  `ResetLastUpdate`), then consumed; active/inactive selection uses that kind,
  not the weapons state. `Server.ShipCommands.cs`
  (`RecordAcceptedActiveTurretUpdate`), `Server.Broadcast.cs`
  (`CollectActiveTurretRelay`), `Server.NativeBroadcastOrder.cs`
  (`CollectInactiveTurretRelay`, `ConsumePendingTurretRelays`). Native:
  `FedSrv/FedSrv.CPP:3774-3796,4049-4071`, `FedSrv/fsship.h:290-293`. Report:
  `docs/reports/P822_TURRET_RELAY_ONESHOT.md`.
- **Native broadcast order (P788c, EXPERIMENTAL, default off)** —
  `sim.nativeBroadcastOrder` / `ALLEGIANCE_SIM_NATIVE_BROADCAST_ORDER` moves
  started-mission ship/status projection before `Mission.Update`, retaining
  the per-viewer pose floor and detached encode caches; the ship phase publishes
  before simulation and complementary same-tick streams merge in
  `src/Allegiance.Server/BroadcastSnapshot.cs`:
  `src/Allegiance.Server/Server.NativeBroadcastOrder.cs`. Native:
  `FedSrv/FedSrv.CPP:4237-4254`. Report:
  `docs/reports/P788C_NATIVE_TICK_ORDER_2.md`.
- **Warp re-entry handshake** — players leave `NoUpdate` and then `Waiting`
  only on accepted ship updates (`FedSrv/fsship.cpp:1173-1190`), handled by
  `src/Allegiance.Server/Server.Dispatch.cs`. Controls-only scripted pilots
  echo their latest pose with a fresh PING clock through the same validation:
  `src/Allegiance.Core/Wire/ScriptedWarpHandshake.cs`, used by Bot and
  `src/Allegiance.ClientCore/Session/ConnectionSession.cs`.
- **Native bot ownership / standalone IDs / map catalog (P869)** —
  `src/Allegiance.Server/Server.NativeOwnership.cs` admits owner transfer only
  for a validated `BotAuthenticationSecret` role (admin/harness are separate);
  `src/Allegiance.Server/StandaloneCharacterIds.cs` retains process-lifetime,
  case-sensitive standalone IDs separately from verified account subjects.
  `src/Allegiance.Server/Server.StaticMaps.cs` loads native `maps.txt` and
  sends `src/Allegiance.Core/Wire/StaticMapInfo.cs` after validated logon;
  `src/Allegiance.ClientCore/State/ClientWorld.StaticMaps.cs` replaces and
  selects the catalog by exact file/team pair. P966: a player-CLAIMED map
  (`Server.Provisioning.cs`) is only ever a catalog KEY — an exact
  file+team match (native `VerifyUserMap`, `FedSrv.CPP:234-245`) whose
  canonical path stays under `artPath`; `..`/rooted/non-catalog claims are
  refused without path echoes. Native:
  `FedSrv/FedSrv.CPP:74-82,211-244,990-998,7690-7715`.
- **Inbound native-message certification (P867)** — the 49 active cases of
  `FedSrvSiteBase::OnAppMessage`, with sender/stage/ownership/trap guards,
  effects, handler cites and equal/classified results:
  `docs/parity/p867-onappmessage.csv`; inventory/citation check
  `tools/p867-dispatch-audit.py`. Dispatch stays in
  `src/Allegiance.Server/Server.Dispatch.cs`; native chat lobby controls and
  the balance-mode team flush use `src/Allegiance.Server/Server.DispatchParity.cs`.
  Report: `docs/reports/P867_REPORT.md`.
- **Logon re-send bound / cached side roster (P966)** — a peer still pending
  side selection gets the idempotent re-LOGONREQ re-ack (same ship id, no new
  allocation; P646 keeps one logon per connection) but bounded: duplicates
  inside `PendingSideSelect.ReackRetrySeconds` are dropped with rate-limited
  diagnostics, and the SIDE_ROSTER bytes come from a per-mission cache
  invalidated by every roster-affecting event (the lobby-dirty choke point,
  seat registration, side-civ changes). Native has no pending-side-select
  retry flow — it asserts an existing player never resends LOGONREQ
  (`FedSrv.CPP:4830-4832`). `src/Allegiance.Server/Server.Dispatch.cs`,
  `src/Allegiance.Server/Server.Lobby.cs` (`SideRosterPacket`),
  `src/Allegiance.Server/Server.cs` (`PendingSideSelect`).
- **Constructor build orders / fog-of-war (P1032, cross-sector travel P1151)** — a `CidBuild` order resolves the target asteroid only when the
  constructor's side has `SeenBySide` it; every refusal is server-log only (native sends no refusal text); a rock an
  enemy station replaced gets native's decoy `"Affirmative."` plus a targetless travel objective at the station's
  position; and every same-side teammate may command a constructor on both the port-added order path and the native
  drone-chat path. An **NPC constructor may be ordered at a rock in ANY sector** (native's `c_cidBuild` case has no
  cluster test, `Igc/shipIGC.h:1695-1707`): it flies the port's existing cross-cluster leg
  (`Ship.ApplyNpcAutopilot` → `CrossClusterWarpGoal` → `Sector.FindPathToward`, or `NativeGotoPlan.FindPath`) and
  registers the effect in the rock's sector on arrival. A **player-flown Builder hull** keeps the same-sector rule
  (its immediate `StartBuildingEffect` path). H-18 reads the commitment from the ROCK's sector and allows a rival
  that is only travelling. `src/Allegiance.Server/Server.ShipCommands.cs` (`StartBuildIfLegal`, `CommitmentOf`,
  `RockSector`, `CommandToDrone`, `ArmDecoyBuildAtReplacedRock`, `EchoDroneCommandToWings`),
  `src/Allegiance.Core/Sim/Ship.cs` (`SetBuilderBuild`, `ValidateBuilderTarget`, `IsLiveBuildRock`),
  `src/Allegiance.ClientCore.Game/CommanderBuildOrders.cs`. Native:
  `FedSrv/FedSrv.CPP:3190-3191,3211-3235,3286-3291,3252-3257,3563-3570`, `Igc/shipIGC.h:1695-1707`,
  `Igc/shipIGC.cpp:2795-2822`, `Igc/common.cpp:1844-1922`. Tests:
  `tests/Allegiance.Core.Tests/P1032BuildOrderOracleTests.cs`,
  `tests/Allegiance.Core.Tests/P1151CrossSectorConstructorBuildTests.cs`; parity `docs/parity/p1032-build-order-oracle.csv`;
  reports `docs/reports/R1B_BUILD_ORDER_ORACLE_P1032.md`, `docs/reports/P1151_REPORT.md`.
- **Ship commands** — client intent handlers (flight, firing, docking, buying).
  `Server.ShipCommands.cs`, `Server.Docking.cs`, `Server.Combat.cs`.
- **Running side departure / last side (P1026)** — `LeaveSideForSwitch` in
  `src/Allegiance.Server/Server.Lobby.cs` promotes passengers, surrenders wallet
  plus full hardware value, then calls `src/Allegiance.Core/Sim/Ship.SideDeparture.cs`
  for native `Reset(false)`. `src/Allegiance.Server/Server.SideDeparture.cs`
  docks the joiner at the new side's restart base and resends side-visible world
  state. `LiveShip.LastSideId` survives lobby quits and old-player reconnects;
  `src/Allegiance.Server/Server.SideIntegrity.cs` enforces no-defections against it.
  Native: `FedSrv/fsmission.cpp:566,904-921,1120-1145,791-831,4583-4590`;
  proofs: `tests/Allegiance.Core.Tests/P1026SideDepartureTests.cs`,
  `docs/parity/p1026-side-departure.csv`.
- **Initial squad side identity (P1033)** — initial selection carries its
  verified joining peer into `src/Allegiance.Server/Server.Lobby.cs`
  (`TryJoinSideCore`) and `src/Allegiance.Server/Server.Squads.cs`
  (`EstablishSideSquadFromLeader`) before ship registration;
  `src/Allegiance.Server/Server.SideIntegrity.cs` checks membership on explicit
  and auto-picks. Squad-change boots include verified null/empty membership
  lists, retaining the existing anonymous/bot exemption. Native:
  `FedSrv/fsmission.cpp:684-686,1617-1641,4708-4721`;
  proof: `tests/Allegiance.Core.Tests/P1033SquadSideTests.cs`,
  report: `docs/reports/R1B_SQUAD_SIDES_P1033.md`.
- **Egress / send path** — the P605/P645 send-worker transport hardening.
  `Server.Egress.cs`, `Server.Dispatch.cs`.
- **TCP frame ownership and worker rosters (P1101)** — each send worker in
  `src/Allegiance.Core/Transport/TcpTransport.cs` publishes its ordered roster
  on membership changes. Host TCP transfers its completed body through
  `src/Allegiance.Core/Transport/ITransport.cs` and the optional
  `src/Allegiance.Core/Transport/ServerTransportMux.cs` to the bounded drain in
  `src/Allegiance.Server/ServerHost.cs`. Retention bounds and measurements:
  `docs/reports/TRANSPORT_ALLOCATION_P1101.md`.
- **Late TCP client send (P1064)** — `src/Allegiance.Core/Transport/TcpTransport.cs`
  distinguishes never successfully joined (throws) from a sender cleared after
  connection (drop, log once). Receive callbacks and keep-alive sends racing
  shutdown or sender failure share this policy. Real-bot regression:
  `tests/Allegiance.Core.Tests/Transport/P1064DisconnectedSendTests.cs`.
  Native: `_Utility/TcpTransport.cpp:282-287`, `_Utility/Messages.cpp:594-605`;
  parity: `docs/parity/p1064-help-bot-send.csv`; report:
  `docs/reports/HELP_PAGES_BOT_SEND_P1064.md`.
- **TCP small-write pressure (P898)** — fixed 8 KiB send buffers can exhaust
  kernel packet memory at WAN RTTs even with zero loss. Default-off
  `transport.tcpBatchWrites` gathers up to 32 pending frames (16 KiB gathering
  budget) per nonblocking pool send, retaining framing, partial progress and
  existing liveness deadlines: `src/Allegiance.Core/Transport/TcpTransport.cs`.
  Counters: `src/Allegiance.Core/Transport/SendDiagnostics.cs`; regression tests:
  `tests/Allegiance.Core.Tests/Transport/P898TcpWriteTests.cs`; private-container
  kernel-netem sweep: `tools/p895-transport-proof/run-tcp-delay-matrix.py`.
  Report: `docs/reports/P898_REPORT.md`.
- **Connection lifecycle / shutdown ownership (P967)** — one owner per connection
  phase. A greeting socket and its thread are adopted by the accept path and are
  closed and joined by `Shutdown` before the sender pool goes away; a greeting that
  completes after the shutdown generation bump fails closed (no `OnPeerJoined`, no
  workers). Departed-peer bookkeeping is bounded: the `IsPeerClosed` tombstone keeps
  a recent window of *receive-drained* departures (`MaxEndedRetention`) instead of
  one entry per historical connection, and the exactly-once `OnPeerLeft` flag lives
  on the peer object. Connection-scoped server state (the chat budget) is retired by
  `ReleasePeerWithReason`, and the bucket-completion diagnostic is a bounded ring
  retired with its mission. `src/Allegiance.Core/Transport/TcpTransport.cs`,
  `src/Allegiance.Server/Server.Lifecycle.cs`; proof `tools/p967-shutdown-proof/`,
  tests `tests/Allegiance.Core.Tests/Transport/P967ShutdownOwnershipTests.cs`;
  report `docs/reports/TRANSPORT_SHUTDOWN_LEAKS_P967.md`.
- **Inbound queue event accounting + connection-phase deadlines (P1023)** — the
  per-peer receive budget charges every queued event a fixed per-event overhead on
  top of its payload (`PerEventOverheadBytes`) and caps un-handled events per peer
  (`MaxQueuedEventsPerPeer`), so CRC-only and zero-length frames cost budget
  instead of queueing for free; a data frame shorter than the 4-byte packet CRC is
  rejected at the framing layer and the peer dropped as `BadCrc` (native deletes
  the connection on the underflowed CRC compare, `FedSrv.CPP:4591-4603`). The TCP
  greeting read carries one absolute deadline instead of a per-read socket
  timeout, and a greeted peer that never validates a logon is dropped after
  `transport.preLogonTimeoutSeconds` (default 60, 0 disables) — port hardening,
  since native keeps such a connection (`FedSrv.CPP:4536-4544`).
  `src/Allegiance.Server/ServerHost.cs`, `src/Allegiance.Core/Transport/TcpTransport.cs`,
  `src/Allegiance.Server/Server.Lifecycle.cs` (`SweepPreLogonConnections`),
  `src/Allegiance.Server/ServerConfig.cs`; tests
  `tests/Allegiance.Core.Tests/Transport/P1023InboundQueueAndDeadlinesTests.cs`;
  parity rows `docs/parity/p1023-transport-limits.csv`; report
  `docs/reports/R1_TRANSPORT_LIMITS_P1023.md`.
- **Worker-pool sizing / host profile (P889)** — one resolver turns logical
  cores × expected players × `hostProfile` (`dedicated` | `shared`) into the
  parallel-build and transport-pool sizes, replacing the independent
  "cores−1 / cores" rules; explicit `broadcast.*`/`transport.*` config and env
  still win. `src/Allegiance.Server/PoolSizing.cs` (resolver, per-machine
  calibration profile), `Server.Lifecycle.cs` (`ResolvePoolSizing`), a
  `hostProfile`/`expectedPlayers` pair in `src/Allegiance.Server/ServerConfig.cs`.
  Skirmish/training declare `shared` in
  `src/Allegiance.SinglePlayer/SkirmishOptions.cs` and
  `src/Allegiance.SinglePlayer/Training/TrainingHost.cs`; the bot driver is
  sized by `SkirmishBudget.ForOptions`. The bounded calibration is
  `src/Allegiance.SinglePlayer/Benchmark/SizingCalibrationCommand.cs` +
  `src/Allegiance.ClientCore.Game/Game1.SizingCalibration.cs`, and the AIX2
  client frame log (`[frameprof]`) is emitted from
  `src/Allegiance.ClientCore.Game/Diagnostics/FrameProfileWindow.cs`. Docs:
  `docs/PERFORMANCE.md` ("Running on your own hardware"), report:
  `docs/reports/P889_REPORT.md`.
- **Automatic game-client transport (P897)** — pure Auto/TCP/UDP policy in
  `src/Allegiance.ClientCore.Game/Discovery/ClientTransportPolicy.cs`, route-selected
  adapter classification in `src/Allegiance.Core/Transport/NetworkLink.cs`, optional
  UDP port/host link on `src/Allegiance.Core/Discovery/DiscoveryProtocol.cs` replies.
  Shared Settings persist the preference in `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs`; join
  selects once and `ConnectionSession` freezes the choice for reconnect. Bots/MCP
  retain their TCP default. Proof: `tools/p897-transport-proof/`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P897ClientTransportTests.cs`;
  report `docs/reports/P897_REPORT.md`, operator guide `docs/UDP_TRANSPORT.md`.
- **Transport peer facts (P1048, partial)** — `src/Allegiance.Core/Transport/IServerTransport.cs` exposes transport-observed source addresses, UDP listener information and optional diagnostic interfaces; `src/Allegiance.Core/Transport/ITransport.cs` supplies an honest protocol label. Work remaining: `docs/reports/BROWSER_WS_TRANSPORT_P1048.md`.
- **Optional UDP transport (P895, default off)** — `transport.protocol=udp`
  adds UDP alongside TCP pool: `src/Allegiance.Core/Transport/UdpTransport.cs`
  (cookie handshake, ordered/independent latest-wins channels, fragmentation,
  paced congestion control), `src/Allegiance.Core/Transport/DualTransport.cs`
  (distinct mixed-peer ids), `src/Allegiance.Core/Transport/IServerTransport.cs`
  (host lifecycle/accounting), `src/Allegiance.Core/Transport/TransportFactory.cs`
  (client preference + TCP fallback). Lobby `udpPort` reaches the shared client
  session. Native delivery intent: `_Utility/Messages.cpp:558-563`;
  configuration: `docs/UDP_TRANSPORT.md`; proofs:
  `tests/Allegiance.Core.Tests/Transport/P895UdpTransportTests.cs`,
  `tools/p895-transport-proof/`; report: `docs/reports/P895_REPORT.md`.
  P895b ADU2 batching/compact records, selective delayed/piggyback ACKs and
  blocking client receives with deadline timers (server readiness set/bounded
  deadline heap) live in
  `src/Allegiance.Core/Transport/UdpTransport.Records.cs`,
  `src/Allegiance.Core/Transport/UdpTransport.Scheduling.cs`; counters in
  `src/Allegiance.Core/Transport/UdpTransport.Statistics.cs` attribute overhead.
  Proofs: `tests/Allegiance.Core.Tests/Transport/P895bUdpOverheadTests.cs`;
  before/after and gate: `docs/reports/P895B_REPORT.md`.
- **Game-flow ordering proof (P888)** — stage/result/roster/rotation frames use
  the ordered send lane; the accelerated P660 test observes its short intermission
  at production tick speed. Both writer modes and the optional reliable park lane
  are covered by `tests/Allegiance.Core.Tests/Transport/TcpTransportPriorityLaneTests.cs`
  and `tests/Allegiance.ClientCore.Tests/P660NextMatchLiveTests.cs`.
  Native: `FedSrv/fsmission.cpp:1750-1762,3435-3438`;
  report: `docs/reports/P888_REPORT.md`.
- **Clash projection scheduling (P863)** — `src/Allegiance.Server/CrossSideSweepCache.cs`
  retains completed per-object/side/audience work for identity, discovery and
  status sweeps, invalidated by audience changes and authoritative latch removal;
  `src/Allegiance.Server/ShipUpdateRanking.cs` selects only the stable served
  prefix while preserving per-peer deviation. Sector model/blast membership is
  indexed without changing insertion order in `src/Allegiance.Core/Model/Sector.cs`;
  `sim.prepare` / `sim.models` complete the sector timing breakdown. Proof and
  400-peer projection measurements: `tests/Allegiance.Core.Tests/P863ClashBudgetTests.cs`;
  report `docs/reports/P863_REPORT.md`.
- **Surge projection allocation (P863b)** — native-mode ranked poses use the
  existing single-delivery packet leases in `src/Allegiance.Server/Server.RankedPose.cs`;
  selection/deviation remains sequential within each sector. Encoded events
  share a wrapper within a snapshot, and missile fan-outs share detached source
  poses/statuses in `src/Allegiance.Server/Server.FireAudience.cs`. The 400-peer
  death/eject/missile/relaunch transcript and per-step measurements live in
  `tests/Allegiance.Core.Tests/P863bSurgeBudgetTests.cs`; report
  `docs/reports/P863b_REPORT.md`.
- **Pending publisher stream index (P968, experiment)** — default-off
  `broadcast.pendingStreamIndex` / `ALLEGIANCE_BROADCAST_PENDING_STREAM_INDEX`
  indexes the coalesced pending snapshot by `(ConnectionId, Key)` in
  `src/Allegiance.Server/BroadcastSnapshot.cs`, skipping key-zero freshness checks
  while preserving per-delivery decisions and reliable order. Configuration:
  `src/Allegiance.Server/ServerConfig.cs`,
  `src/Allegiance.Server/Server.BroadcastSnapshot.cs`. Proofs:
  `tests/Allegiance.Core.Tests/P968PublisherStreamIndexTests.cs`; report:
  `docs/reports/PUBLISHER_STREAM_INDEX_P968.md`. Modern scheduling optimization;
  no new native rule.
- **Broadcast reuse and failure containment (P899)** — cross-thread snapshot
  and single-delivery packet reuse uses explicitly locked stacks in
  `src/Allegiance.Server/BroadcastPool.cs`, consumed by
  `src/Allegiance.Server/BroadcastSnapshot.cs` and
  `src/Allegiance.Server/PooledPosePacket.cs`. Cleanup reports failures without
  skipping remaining packet releases or stranding publication waiters. Proofs:
  `tests/Allegiance.Core.Tests/P899PublisherTests.cs`,
  `tests/Allegiance.Core.Tests/P899LoopbackMeasurements.cs`,
  `tools/p899-runtime-proof/Program.cs`; report `docs/reports/P899_REPORT.md`.
- **Per-world cache retention across rotation (P884)** — every per-ship /
  per-peer latch on the server is scoped to ONE world: native resets the same
  `CfsMission` and nukes every cluster (`Igc/missionigc.cpp:3804-3828`, called at
  `FedSrv/fsmission.cpp:3527`), so a retired world must become unreachable and no
  cache may accumulate one entry per (peer, ship) per match. `ReleasePeer`
  (`src/Allegiance.Server/Server.Lifecycle.cs`) frees the connection dimension,
  `RunMigrationLatchSweep` (`src/Allegiance.Server/Server.Lobby.cs`) frees the
  retired-ship dimension, and `RotateMissionAfterGameOver` clears the per-world
  leftovers (`_teammatePositionSent`, `_teammateLoadoutCache`,
  `_crossSideShipStatusSeen`, `_shipDetected`). Proof (retired `Mission`/`Ship`
  collected by a forced GC + no per-world cache grows with match count):
  `tests/Allegiance.ClientCore.Tests/P884RotationRetentionTests.cs`; report
  `docs/reports/P884_REPORT.md`.
- **Per-world retirement under the rig's settings (P884b)** — the P884 caches are
  now retired **per mission** (a server can host several worlds, P883b) by
  `RetirePerWorldShipState` (`src/Allegiance.Server/Server.WorldRetirement.cs`),
  which drops every ship-keyed entry that is not a live ship of ANOTHER mission:
  the P332/P317/P493 latches, HUD-17's `_shipDetected`, native per-ship `m_atu`
  (`_lastTurretUpdates`, `FedSrv/fsship.h:541`) and the allied-dock pending sets.
  The same file's `TrimRetiredLatchCapacity` releases the **peak backing arrays**
  of every `(recipient, subject)` latch after the migration sweep, so a match's
  widest moment is not retained by the next match (the rig's per-match floor
  step at 394 peers is the `_crossSideDiscoverySent` entry array: 10 MB → 44 MB
  over three matches). Ballot lookups are read-only (`_ballots` is created only
  when a ballot is), so an inbound VOTE from a peer still seated in the retiring
  world cannot keep that world's `Mission` reachable. Proof:
  `tests/Allegiance.ClientCore.Tests/P884bWorldRetirementTests.cs`
  (rig settings, `shipUpdateModel=native` + a two-world scoping case); report
  `docs/reports/P884B_REPORT.md`.
- **Game-over world boundary (P860)** — a rotation rebuilds the same static map,
  so both worlds' stations carry the SAME `StationId`s and a received
  `EXPORT(26)` is attributable to a world only by its position in the byte
  stream. `GAME_OVER(62)` is that boundary (native queues it before the reset:
  `FedSrv/fsmission.cpp:3437` then `:3490`); the harness's world-export
  accumulators clear inside the receive loop at that message
  (`Bot.ResetWorldExportsOnGameOver`, `src/Allegiance.Bot/Bot.cs`) instead of on
  a test thread. Per-side export gate: `src/Allegiance.Server/Server.Lobby.cs`
  (join burst) / `Server.Research.cs` (`ExportDiscoveredStations`), native
  `FedSrv/fsmission.cpp:4215-4222` and `FedSrv.CPP:10750-10778`. Report:
  `docs/reports/P860_REPORT.md`.
- **Verified duplicate logons (P864c / SIM-0496)** — the same verified lobby
  AccountId may replace its old mission seat through `RemovePlayerByName` in
  `src/Allegiance.Server/Server.Identity.cs`, called after `BindIdentity` by
  `src/Allegiance.Server/Server.Dispatch.cs`. Different/unverified identities
  and pending names refuse duplicates. Server config `alwaysRefuseDuplicateLogons`
  / env `ALLEGIANCE_ALWAYS_REFUSE_DUPLICATE_LOGONS` opts into always refusing
  (default off). Native: `FedSrv/fsmission.cpp:1248-1273`, `FedSrv/FedSrv.CPP:629`.
  Report: `docs/reports/P864c_REPORT.md`.
- **Session time conversion / admin starting tech (P935)** —
  `src/Allegiance.ClientCore/Flight/OwnShipServerClock.cs` implements the IGC
  add/subtract offset seam in simulation seconds, shared by native client ship
  and turret exporters; `src/Allegiance.Core/Sim/IgcTime.cs` encodes native
  millisecond rounding (`zlib/ztime.h:144-159`). Object imports live in
  `src/Allegiance.ClientCore/State/ClientWorld.cs`. Construction/chaff use original
  creation times; server pose tick indices stay unchanged. Since SC1 this is the one server clock of a session
  (`ClientWorld.ServerClock`), see *Server clock*. Native:
  `clintlib/clintlib.h:860-869`, `Igc/buildingeffectigc.h:50,142`.
  `src/Allegiance.Core/Model/TechBitOverrides.cs` holds lazy per-side altered/value
  masks; `src/Allegiance.Core/Model/Mission.TechOverrides.cs` applies them before
  initial techs/buckets at countdown. Production: console `override-tech` and
  `games[].techBitOverrides` in `src/Allegiance.Server/ServerConfig.cs`.
  Native: `FedSrv/fsmission.cpp:228-236,2718-2733`,
  `FedSrv/AdminGame.cpp:312-328`, `Igc/missionigc.cpp:3885-3898`.
  Report: `docs/reports/P935_REPORT.md`.
- **Local admin console (P913)** — existing stdin enqueues bounded commands for
  the tick thread in `src/Allegiance.Server/Server.Console.cs`: live player
  roster, moderator-path boot, all-games system chat/private whisper, status,
  200-entry chat history and independent ADMIN-chat alerts. No listener or new
  credentials. Native: `AllSrvUI/PagePlayers.cpp:77-120,354-418,776-829`,
  `AllSrvUI/PageChat.cpp:91-183,485-528`, `FedSrv/FedSrv.CPP:3129-3130`.
  Operator/Docker usage: `docs/GUIDE.md`; proof:
  `tests/Allegiance.ClientCore.Tests/P913ServerConsoleTests.cs`; report:
  `docs/reports/P913_REPORT.md`.
- **Console sink / verbosity gate (P318, P619c, P964)** — all routed
  diagnostic lines, and after `Install` every plain `Console.WriteLine`, go
  through one bounded queue drained by one background thread
  (`src/Allegiance.Core/ConsoleLog.cs`); a full queue drops instead of blocking
  the sim thread. The gate (`ConsoleLog.Verbose`, from
  `serverConfig.consoleVerbose`) silences the high-frequency per-tick lines but
  still counts the attempts. Test seams: `Install`/`Uninstall`,
  `PointSinkForTest`, `Flush` (waits until the drain has **written** everything
  enqueued, not merely dequeued it), `ResetForTest` (installs a fresh queue
  *generation*, so a left-over drain cannot count against it) and
  `OpenProbeForTest` (per-thread attribution of `Write` attempts/emissions — use
  it instead of asserting deltas of the process-global counters). Report:
  `docs/reports/VERBOSE_GATE_FLAKE_P964.md`.
- **Credential guess limits (P1022, default ON) + the extended relay budget** — every server (password-protected
  or not) bounds guessing of the game password and the admin/harness bearer secrets: `server.json`
  `credentialGuessLimits` is resolved and bannered at boot by
  `src/Allegiance.Server/Server.CredentialLimits.cs` (`ResolveCredentialGuessLimits`,
  `CredentialGuessBlocked`, `RecordCredentialGuessFailure`), with the counter itself (per connection, per source
  address, doubling back-off, bounded/expiring address table, caller-supplied clock) in
  `src/Allegiance.Server/CredentialGuessGuard.cs`. Counted at the logon gate and the join refusal
  (`src/Allegiance.Server/Server.Dispatch.cs`, `src/Allegiance.Server/Server.MissionCookies.cs`), at the bearer
  comparisons (`src/Allegiance.Server/Server.Privileges.cs`) and for a wrong bearer in front of a known cheat
  command (`src/Allegiance.Server/Server.AdminCheats.cs`). Native has no throttle
  (`FedSrv/FedSrv.CPP:648-661`, `:664`) — deliberate port hardening, logged as `[lockout]`. The same work charges
  the relays R1 found uncharged (POSITIONREQ, SET_WINGID, SWAP_PART, PLAYER_DONATE, BUCKET_DONATE, the leader's
  `#autoaccept`/`#autobalance` MISSIONDEF and SIDE_INACTIVE) to the existing P654 per-peer budget
  (`TryChargeChatBudget`, `src/Allegiance.Server/Server.Dispatch.cs`). Tests
  `tests/Allegiance.Core.Tests/P1022CredentialGuessTests.cs`,
  `tests/Allegiance.Core.Tests/P1022RelayBudgetTests.cs`; report `docs/reports/R1_DISPATCH_LIMITS_P1022.md`.
- **Cheats / debug** — `Server.AdminCheats.cs`, `Server.Privileges.cs`;
  debug mode `docs/reports/P378_DEBUG_MODE.md`.
- **Showcase / scenario hosting** — `Server.Showcase.cs`,
  `Server.SideIntegrity.cs`.
- **Preset station-kill deadlines (P914)** — default-off
  `showcase.stationKillsDecideDeadline` adds hostile station destructions after
  native goal criteria and before ship kills. Research/rotating showcase and
  offline `GameConfig.SkirmishPreset` missions opt into preset scope at assembly;
  player-created and LAN worlds retain native ranking. Mission-owned counts and
  uncredited destruction accounting live in
  `src/Allegiance.Core/Model/Mission.StationKills.cs`, populated once per lethal
  station instance in `src/Allegiance.Core/Sim/Station.cs`. Presets always publish
  the tally through existing chat and game-over fields, shared by both HUD styles.
  Proof: `tests/Allegiance.Core.Tests/P914StationDeadlineTests.cs`,
  `tests/Allegiance.ClientCore.Tests/P914PresetPresentationTests.cs`,
  `tools/p914-ui-proof/`; report: `docs/reports/P914_REPORT.md`.
- **Seed pinning** — `ServerConfig.BenchmarkSeed` (sim RNG) vs the P811
  `MapGenConfig.Seed` / `--map-seed` (reproducible generated maps) and
  `GameConfig.MapSeed` / `--map-seed` (warp places and added asteroids of a map file, WP1).
- **Reconnect Grace** (EXPERIMENTAL, `reconnect.enabled`, default **off**) —
  an unrequested drop parks the player's ship for `reconnect.graceSeconds`
  (default 5 s) instead of deleting it at once; the same pilot resumes the same
  ship/seat with a session token in the port-only `LOGONREQ.ResumeToken`
  extension (P883), and the existing native join burst re-syncs the client
  world. Expiry runs the native removal (`FedSrv.CPP:4549-4566`,
  `fsship.cpp:58-68`); a voluntary `LOGOFF` is immediate. P966 trust rules: a
  wrong token refuses only the claimant (the parked seat is untouched and
  resumable); a name collision refuses the resume without retiring the seat
  (port refusal-as-flag, LOB-0033); one held seat per (mission, name) — a
  same-name drop never overwrites a parked entry; the token is never logged
  (a short non-reversible tag only). `src/Allegiance.Server/Server.ReconnectGrace.cs`,
  `src/Allegiance.ClientCore/Session/ConnectionSession.cs`
  (`EnableAutoReconnect`), `tools/reconnect-fault/`,
  `docs/reports/P813C_RECONNECT_GRACE.md`. Client opt-in:
  `$ALLEGIANCE_RECONNECT_GRACE_SECONDS`. Only a dead link is held; a kick
  removes the ship at once (MA-018).
- **Lost connection message (MA-018)** — while a player's client tries to come
  back, the world stays as it was, nothing but the logon is sent, and a panel
  shows the time left; one of the `ReconnectEnding` values then says how it
  ended and what to do. Words: `src/Allegiance.ClientCore/State/ReconnectNotice.cs`;
  tries and endings: `src/Allegiance.ClientCore/Session/ConnectionSession.Reconnect.cs`
  (`ReconnectForPlayer`; bots leave it off); desktop panel for every HUD style:
  `src/Allegiance.ClientCore.Game/Game1.Reconnect.cs` and
  `src/Allegiance.ClientCore.Game/Rendering/Screens/ReconnectScreenFrames.cs`;
  browser page: `src/Allegiance.ClientCore.Browser/Pages/Menu.Reconnect.cs`.
  Pictures: `tools/ma018-reconnect-proof/`; report: `docs/reports/RECONNECT_MA018.md`.
- **Reconnect offer (MA-018B)** — with `reconnect.enabled` the logon answer ends
  with the milliseconds the server holds a lost ship (`LogonAck.ReconnectGraceMs`,
  block `MA18`, `src/Allegiance.Core/Wire/LogonAck.cs`; who gets it:
  `ReconnectOffer` in `src/Allegiance.Server/Server.ReconnectGrace.cs`). Online
  joins always send the resume token and follow the answer
  (`ConnectionSession.ReconnectWhenOffered`); without an offer a loss is final at
  once. The seconds left count from the drop (`LineDroppedTick`,
  `src/Allegiance.ClientCore/Session/ConnectionSession.Reconnect.cs`). Tests:
  `tests/Allegiance.Core.Tests/MA018BReconnectOfferTests.cs`; report:
  `docs/reports/RECONNECT_OFFER_MA018B.md`. The Rust server does not send it.

- **Client connection ownership (P974)** — explicit connect, initial join and
  reconnect share a cancellable owner in
  `src/Allegiance.ClientCore/Session/ConnectionSession.Ownership.cs`. A successor
  drains the previous operation and socket before resetting the world; transport
  callbacks check their owner and individual dial. Terminal disposal rejects new
  connections; receive-initiated departure returns before teardown joins the read
  thread and notifies loss. `src/Allegiance.ClientCore.Game/Game1.Session.cs` polls one
  asynchronous join with a 15-second overall deadline and Escape cancellation in
  both HUD styles. TCP establishment has a cancellable ten-second ceiling in
  `src/Allegiance.Core/Transport/TcpTransport.cs`; UDP/fallback/traversal propagate
  cancellation too. Native retry clears the preceding connection
  (`clintlib/clintlib.cpp:1298-1306`); task ownership is a modern safeguard.
  Proof: `tests/Allegiance.ClientCore.Tests/P974SessionOwnershipTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P974ConnectingUiTests.cs`,
  `tools/p974-session-proof/`; report:
  `docs/reports/CLIENT_SESSION_OWNERSHIP_P974.md`.

- **Trap-hack operator events (P855/SIM-0809)** — every message-validation
  failure that stands in for a native `TrapHack*` check emits one structured
  operator-log line (kind log/boot/boot-no-player, failed check text, native
  source site, player/ship/connection), rate-limited per connection. The port
  keeps log-and-ignore (native boots, `FedSrv.CPP:2749-2798`); the event
  records what native would have done. Key: `src/Allegiance.Server/TrapHack.cs`.
  Report `docs/reports/P855_REPORT.md`.

- **Humans vs AI (P1156)** — port-only mode, off by default (`games[].humansVsAi`,
  `src/Allegiance.Server/HumansVsAiConfig.cs`). `BotsOnlySide` in `src/Allegiance.Server/Server.HumansVsAi.cs` refuses a
  human's request for any side but the human one with native's `DPR_BotsOnTeam0Only` (`FedSrv.CPP:6676-6688`); auto-pick,
  quick play and randomized teams skip that side, and the sides are not balanced against each other. Moves the server
  makes itself are not judged. A **bot** is a connection that logged in with `botAuthenticationSecret`
  (`_botAuthenticated`), never a name; the driver sends it from `ALLEGIANCE_BOT_SECRET`
  (`tools/allegiance-mcp/BotLogonSecret.cs`). Tests: `tests/Allegiance.Core.Tests/P1156HumansVsAiTests.cs`,
  `tests/Allegiance.ClientCore.Tests/P1156BotLogonTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1156FirstPickRefusalTests.cs` (a player without a seat reads the reason
  too: `ClientWorld.OwnRequestShipId`); report: `docs/reports/HUMANS_VS_AI_P1156.md`.
- **Humans vs AI, bot side (P1156b)** — driver mode `--humans-vs-ai H:A` (`tools/allegiance-mcp/HumansVsAiMode.cs`,
  `tools/allegiance-mcp/BackfillDriver.cs`): the AI side has `max(minAi, ceil(humans x ratio))` seats up to
  `maxPlayersPerTeam`, the human side a **filler** of bots up to `minHumanSide`. `SteadyHumanCount` delays rises by 5 s and
  falls by the 30 s grace. Humans are told from bots by **`BOT_LOGINS(224)`** (`src/Allegiance.Core/Wire/BotLogins.cs`), the
  ships of logged-in bots, which `src/Allegiance.Server/Server.HumansVsAi.cs` sends only to such bots, before SIDE_ROSTER at
  logon and on every change. The finale is one-sided (`ShowcaseFinale.Settings.OneSided`). Tests:
  `tests/Allegiance.Core.Tests/P1156BBotLoginsTests.cs`, `tests/Allegiance.ClientCore.Tests/P1156BHumansVsAiDriverTests.cs`;
  scripted human for an unattended match: `tools/p1156b-human-pilot/Program.cs`; report: `docs/reports/HUMANS_VS_AI_BOTS_P1156B1.md`.
- **Humans vs AI, levels and commander (P1156b2)** — `BotLevel` in `tools/allegiance-mcp/BotDifficulty.cs` is the one table of
  easy, normal and hard for the driver (`--difficulty`) and the skirmish (`src/Allegiance.SinglePlayer/SkirmishOptions.cs`);
  only the AI side gets the level. The server's `games[].humansVsAi.difficulty` is a **label** in `GameConfig.ListedName`.
  **`HumanSideCommand`** (`tools/allegiance-mcp/HumanSideCommand.cs`, `tools/allegiance-mcp/BotManager.HumanSide.cs`) decides
  whether the bot commander may spend beside the humans (`--ai-commander auto|on|off`; log lines `[ai-commander]`). A small AI
  side strikes in **repeated runs** (`ShowcaseFinale.Settings.RepeatedRuns`) on top of MA-034's early strikes. Tests:
  `tests/Allegiance.ClientCore.Tests/P1156B2LevelsTests.cs`; report: `docs/reports/HUMANS_VS_AI_LEVELS_P1156B2.md`.
- **Infection meter / zombie mode (P1166)** — port-only ruleset, off by default
  (`games[].zombieMode`, `src/Allegiance.Server/ZombieModeConfig.cs`). `Ship.ReceiveDamage` raises
  `IIgcSite.HullDamagedEvent` (`src/Allegiance.Core/Sim/IIgcSite.cs`) with the gun part id and the share of
  hull lost; `src/Allegiance.Server/InfectionMeter.cs` keeps the per-ship level (fill, fade, hold) and
  `src/Allegiance.Server/Server.Infection.cs` decides which hits count, clears it on dock, death, hull change
  and mission end, and raises `InfectionFilled` once after the mission tick. `InfectionOf(ship)` reads the
  level. Tests: `tests/Allegiance.Core.Tests/P1166InfectionMeterTests.cs`; report:
  `docs/reports/INFECTION_METER_P1166.md`.
- **Conversion (P1168)** — port-only, zombie games only. `EndInfectedShip` in
  `src/Allegiance.Server/Server.Conversion.cs` runs after the mission tick for each full meter: the ordinary
  `KillShipEvent` and pod, then `TryJoinSideCore(converting: true)` seats a human pilot at the hive
  (`src/Allegiance.Server/Server.Lobby.cs`; keeps the match score, checks the empty old side last). No seat in
  the hive, or a computer pilot: the pod stays on its own side. Gunners aboard get their own pod, as native
  does (`FedSrv.CPP:11678-11684`). Tests: `tests/Allegiance.Core.Tests/P1168ConversionTests.cs`; report:
  `docs/reports/CONVERSION_P1168.md`.
- **Returning pilots (P1168b)** — port-only, zombie games only. `src/Allegiance.Server/Server.InfectionReturn.cs` remembers
  per match who was converted (`HiveSeatOf`: the only side that takes them back, whatever its size or locks) and how
  infected a pilot was when they left (**carried infection**: it goes on every ship they fly until it fades or that ship
  is lost; docking does not cure it, and the HUD says so). A pilot is known by account, or by name without one.
  `SideAfterInfection` puts everybody back on the human side in the next match. Tests:
  `tests/Allegiance.Core.Tests/P1168bReturnTests.cs`, `tests/Allegiance.Core.Tests/P1168bReturnPinTests.cs` (mode off:
  same packets); report: `docs/reports/ZOMBIE_RECONNECT_P1168B.md`.
- **Cure / Cure Lance (P1189)** — port-only, zombie games only: the infection the other way round.
  `src/Allegiance.Server/Server.Cure.cs` says who can be cured (`ConvertedPilot`, from P1168b's memory) and gives the human
  side the gun's tech bit 398 (`OfferCure`; P1190 replaces it with research). A ship has one meter, marked as infection or
  cure (`src/Allegiance.Server/InfectionMeter.cs`), so both are never pending; `EndInfectedShip` sends the pilot home. The gun
  and its blue shot are part and projectile 1011 in `expansions/crystal/rows/`; the beam is P1164's in another colour. Same
  message and gauge as below, with a flag bit (ruleset `zombie-2`). Tests: `tests/Allegiance.Core.Tests/P1189CureTests.cs`,
  `tests/Allegiance.Core.Tests/P1189ModeOffPinTests.cs` (mode off: same packets); captures:
  `tools/p1170-infection-proof/Cure.cs`; report: `docs/reports/CURE_LANCE_P1189.md`.
- **Fair sides (P1172)** — the bot driver in a zombie game (`BotManager.ZombieGame`, from the server's `zombie` ruleset,
  `ConnectionSession.RequiredTerms`). The AI target counts the humans of both sides, so a conversion changes no size: a
  bot of the hive gives its seat to the converted pilot, one on a strike last (`IsStriking` in
  `tools/allegiance-mcp/BotManager.Backfill.cs`), commander and economy never. A seat left by a change of side is filled
  without the grace, one hive seat stays free (`HiveSeats` in `tools/allegiance-mcp/HumansVsAiMode.cs`). Tests:
  `tests/Allegiance.ClientCore.Tests/P1172FairSidesTests.cs`; report: `docs/reports/FAIR_SIDES_P1172.md`.
- **Infection bots (P1171b)** — the bot driver in a zombie game: a bot at half infection breaks off, docks and launches
  again; a hive bot finishes a pilot whom its side began to infect, with Lances alone. Rules without a game around them in
  `tools/allegiance-mcp/InfectionPolicy.cs` (`InfectionRetreat`, `InfectionSight`: the **estimate** a hive bot works out from the
  hits and the hull it sees, never the true level, and `InfectionHunt`), the bot's side in
  `tools/allegiance-mcp/BotManager.Infection.cs` (`ActiveBot.Zombie`, null in any other game). Off with
  `ALLEGIANCE_BOT_INFECTION=0`; log lines `[infection-bot]`. Tests: `tests/Allegiance.ClientCore.Tests/P1171BInfectionPolicyTests.cs`,
  `tests/Allegiance.ClientCore.Tests/P1171BInfectionBotTests.cs`; matches: `tools/p1171b-infection-match/`; report:
  `docs/reports/INFECTION_BOTS_P1171B.md`.
- **Infection gauge (P1170)** — `src/Allegiance.Server/Server.InfectionGauge.cs` sends the port-only
  `INFECTION_UPDATE(223)` (`src/Allegiance.Core/Wire/InfectionUpdate.cs`: level, hold point, hive side, why it ended) to the
  infected pilot alone, at most five times a second while it changes; nothing outside zombie games. The client keeps
  it in `src/Allegiance.ClientCore/State/InfectionState.cs`, which also raises the 50 % and 80 % warnings and the
  one-time "You are now with the hive". `src/Allegiance.ClientCore.Game/Rendering/HudInfection.cs` is the shared
  model, `src/Allegiance.ClientCore.Game/Rendering/HudRenderer.Infection.cs` draws it left of the hull gauge in every
  layout, and `src/Allegiance.ClientCore.Game/Game1.InfectionNotice.cs` draws the hive and cured lines over any screen.
  Proofs: `tools/hud2-proof/` (`--infection`), `tools/p1170-infection-proof/`; report: `docs/reports/INFECTION_GAUGE_P1170.md`.
- **Game terms: ruleset and required content (MA-042)** — what a game needs from a client: rulesets by name and version
  (`zombie-1`, `modern-0`, `modern-1`) and content by SHA-256 (an expansion core, its models). One optional tagged block, `MA42`, on
  `LOGONREQ` and `LOGONACK` (`src/Allegiance.Core/Wire/GameTerms.cs`). A server that needs something refuses a logon
  without the block and lists its needs; the client answers once with what it has
  (`src/Allegiance.ClientCore/Session/ConnectionSession.Terms.cs`); the server judges, for a resume too
  (`src/Allegiance.Server/Server.GameTerms.cs`). A server that needs nothing sends nothing. The names a build knows and the
  one refusal sentence are in `src/Allegiance.Core/Content/GameTermsCheck.cs`, the hashes in
  `src/Allegiance.Core/Content/InstalledContent.cs`. The game lists carry the same as `rulesets` and `content`;
  `src/Allegiance.ClientCore.Game/TermsStatus.cs` turns them into the warning shown before joining. **A new ruleset is a
  new line in `KnownRulesets`.** Tests: `tests/Allegiance.Core.Tests/MA042GameTermsTests.cs`; proof:
  `tools/ma042-terms-proof/`; report: `docs/reports/RULESET_HANDSHAKE_MA042.md`.
- **Part damage: ruleset `modern-1` (MA-045)** — a port-only prototype for skirmish: a direct hit that reaches the hull near
  an engine or a gun also counts against that part. Rules in plain words: `docs/PART_DAMAGE_RULES.md`; their numbers:
  `src/Allegiance.Core/Sim/PartDamage.cs`. `src/Allegiance.Core/Collision/HullPartPoints.cs` holds the points (**engine
  points** from the "thrust" frames of the ship model, **gun points** from the collision file) and the **zone**, 30 % of the
  radius. `src/Allegiance.Core/Sim/Ship.PartDamage.cs` keeps the state; the contact point comes from the hit log's
  `HitContacts` (MA043). **Engine share** is what the engines still give (1 to 0.5): it limits only what they push in
  `src/Allegiance.Core/Sim/ShipKinematics.cs`, so top speed falls with it. An **offline mount** does not fire.
  `src/Allegiance.Server/Server.PartDamage.cs` reads the models at boot and tells the crew with `PART_DAMAGE_UPDATE` (225);
  `src/Allegiance.ClientCore/State/PartDamageState.cs` keeps it for flight and fire. Without the ruleset nothing is read,
  sent or hashed. Tests: `tests/Allegiance.Core.Tests/MA045PartDamageTests.cs`; shooting range and bot match:
  `tools/ma045-part-damage-lab/`; report: `docs/reports/PART_DAMAGE_MA045A.md`.
- **AI pilot, hand-over, take-over, pilot lease (AP1)** — in an offline skirmish a bot flies the player's own ship until the
  player touches the controls. **Hand-over** is the key (`ToggleAiPilot`), **take-over** is any flight key, the flight mouse or the
  stick. The **pilot lease** (`src/Allegiance.ClientCore/Session/ConnectionSession.PilotLease.cs`) is the player's session lent to a
  brain on another thread: its controls are read by the game's own flight step and never sent, its other messages stop the moment the
  lease is revoked. The brain is a `BotManager` with one bot and no connection of its own (`tools/allegiance-mcp/BotManager.Adopt.cs`),
  made by `src/Allegiance.SinglePlayer/SkirmishHost.AiPilot.cs`. The game's part is
  `src/Allegiance.ClientCore.Game/Game1.AiPilot.cs`; what counts as a take-over is decided in
  `src/Allegiance.ClientCore.Game/Flight/AiPilotTakeover.cs`. Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/AP1AiPilotTests.cs`,
  `tests/Allegiance.ClientCore.Tests/AP1AiPilotLiveTests.cs`; proof: `tools/ap1-pilot-proof/`; report: `docs/reports/AI_PILOT_AP1A.md`.
- **Key moment, hungry, call pace (AP1B)** — what the AI pilot does that is worth watching, one at a time: a duel, an escort, the bomb
  run, the flight home. Each has a priority, a shortest and a longest time; the choice sees only what the player's client may show.
  A pilot that has had no moment for 25 s is *hungry* and takes a smaller one. The *call pace* limits its quick chat and orders to what a
  person would send. Code: `tools/allegiance-mcp/KeyMoments.cs` (the choice), `tools/allegiance-mcp/BotManager.KeyMoments.cs` (the
  flying), `src/Allegiance.ClientCore.Game/Game1.AiPilotWatch.cs` (key, view, line),
  `src/Allegiance.ClientCore.Game/Rendering/Director.Pilot.cs` (camera). Tests: `tests/Allegiance.ClientCore.Tests/AP1BKeyMomentTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/AP1BAiPilotWatchTests.cs`; report: `docs/reports/AI_PILOT_AP1B.md`.
- **`allowAiPilot`, `AI_PILOTS(226)`, pilot order, open order (AP1D)** — the AI pilot online, on servers whose operator sets
  `allowAiPilot` (off by default). The client asks, the server decides and tells everybody whose ship the AI flies
  (`src/Allegiance.Core/Wire/AiPilots.cs`, `src/Allegiance.Server/Server.AiPilot.cs`); the client puts `_bot` behind those names
  (`src/Allegiance.ClientCore/State/ClientWorld.AiPilot.cs`), bots go on treating the player as a person. A *pilot order* is an order
  of a person of the same side that the AI flies before its own key moments (`tools/allegiance-mcp/PilotOrders.cs` the rules,
  `tools/allegiance-mcp/BotManager.PilotOrders.cs` the flying); one that is not done when the player takes over is the *open order*:
  shown, not carried out (`src/Allegiance.ClientCore.Game/Game1.AiPilotOnline.cs`). Tests:
  `tests/Allegiance.Core.Tests/AP1DAiPilotServerTests.cs`, `tests/Allegiance.ClientCore.Tests/AP1DPilotOrdersTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/AP1DAiPilotOnlineTests.cs`; proof: `tools/ap1d-online-proof/`; report: `docs/reports/AI_PILOT_AP1D.md`.
- **Final event, final tape, watched sectors, closing moment (FS1, FS2)** — the *final event* is the one thing that ended the match
  and can be seen: which kind (ship destroyed, base destroyed, captured or built, flag or artifact home), who did it, to what, where.
  `FINAL_EVENT(228)` carries it directly before the result; a clock, a vote, an empty side or a technology has none. The *final
  tape* is the last 12 seconds of the sector of that event, kept by the server in the *watched sectors* (those where the match can
  end now) and sent after the end to a client that asks (`FINAL_TAPE(227)`, versions 1 and 2, `finalTape`). The *closing moment* is
  the one picture with the explosion that a tape gets when the result does not wait (`finalExplosionSeconds` 0). The client's *final
  shot* shows it. Files: `src/Allegiance.Core/Wire/FinalEvent.cs`, `src/Allegiance.Core/Wire/FinalTape.cs`,
  `src/Allegiance.Server/Server.FinalEvents.cs`, `src/Allegiance.Server/Server.FinalTape.cs`,
  `src/Allegiance.Server/Server.FinalExplosion.cs`, `src/Allegiance.SinglePlayer/FinalTape.cs`,
  `src/Allegiance.ClientCore/Replay/MatchReplay.Ending.cs`, `src/Allegiance.ClientCore/State/ClientWorld.SectorTape.cs`,
  `src/Allegiance.ClientCore.Game/Game1.FinalShot.cs`, `src/Allegiance.ClientCore.Game/Rendering/FinalShotCamera.cs`,
  `src/Allegiance.ClientCore.Game/Rendering/FinalKillCamera.cs`. Tests: `tests/Allegiance.Core.Tests/FS2MatchEndTests.cs`,
  `tests/Allegiance.ClientCore.Tests/FS2FinalEventTests.cs`, `tests/Allegiance.ClientCore.Tests/FS2FinalTapeCostTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/FS2FinalKillCameraTests.cs`; proof: `tools/fs1-final-shot-proof/`; report:
  `docs/reports/FINAL_SHOT_FS2.md`.
- **AI commander switch, command seat, parked commander (AC1)** — in an offline skirmish the player hands the side's command (money,
  research, builders, miners) to the bots and takes it back during the battle. The **command seat** is the one answer to "who
  commands", kept by the battle in `src/Allegiance.SinglePlayer/SkirmishHost.Command.cs` and told to the bot workers in one message.
  While the player has it, the side's `ResearchCommander` is **parked**: it exists, spends nothing and orders nothing; handing back
  resumes the same one (`tools/allegiance-mcp/BotManager.PlayerCommand.cs`, `tools/allegiance-mcp/ResearchCommander.Handover.cs`).
  Key, HUD line and what counts as commanding: `src/Allegiance.ClientCore.Game/Game1.AiCommander.cs`. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/AC1AiCommanderTests.cs`, `tests/Allegiance.ClientCore.Tests/AC1CommandSeatTests.cs`,
  `tests/Allegiance.ClientCore.Tests/AC1CommandSeatLiveTests.cs`; proof: `tools/ac1-commander-proof/`; report: `docs/reports/AI_COMMANDER_AC1.md`.
- **Bomb mission, leader, bomb run popup (BM1)** — a commander's order to one pilot, the **leader**, to attack one enemy base with a
  bomber; the leader has the first choice of gunners, escorts, nanite pilots and wing. It is native's attack order plus one team chat
  line that names base and leader; every client reads the mission from those two (`tools/allegiance-mcp/BombMissions.cs`: the mission,
  its ends, who can lead, which base). The bots' side: `tools/allegiance-mcp/BotManager.BombMissions.cs`. A player who commands a
  skirmish is asked in a small popup who leads and has ten seconds: `src/Allegiance.ClientCore.Game/Game1.BombRun.cs`,
  `src/Allegiance.ClientCore.Game/Rendering/BombRunPopup.cs`. Tests: `tests/Allegiance.ClientCore.Tests/BM1BombMissionTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/BM1BombRunPopupTests.cs`; proof: `tools/bm1-bomb-missions-proof/`; report:
  `docs/reports/BOMB_MISSIONS_BM1.md`.
- **Prize, ammunition pack, empty ship (PZ1)** — a *prize* is native's treasure: money, a part, a refill or a pack that floats in space.
  Bots take what lies on their way, fetch a pack when they are short, and go home when their guns are empty. What a prize is worth, where a
  part goes and which of two pilots takes it: `tools/allegiance-mcp/PrizePolicy.cs`. The pilot: `tools/allegiance-mcp/BotManager.Prizes.cs`.
  Tests: `tests/Allegiance.ClientCore.Tests/PZ1PrizeTests.cs`; proof: `tools/pz1-prizes-proof/`; report: `docs/reports/PRIZES_PZ1.md`.

## 4. Client & HUD (`src/Allegiance.ClientCore`, `ClientCore.Game/Rendering`)

- **Seated render snapshot (P1100)**. The game thread captures the sector, sky, side, visible entities,
  HUD inputs and match result under the session receive gate. Color, depth, radar and both HUD styles
  use that frame after the gate is released. See
  `src/Allegiance.ClientCore.Game/Game1.RenderSnapshot.cs` and
  `src/Allegiance.ClientCore.Game/Rendering/FlightRenderSnapshot.cs`.

- **Desktop smoke atlas fallback (P1090)** — `src/Allegiance.ClientCore.Game/Rendering/VfxAssets.cs`
  owns uploaded frames until the full grid succeeds. If Cloud01 fails, `src/Allegiance.ClientCore.Game/Game1.Lifecycle.cs`
  selects the existing native smoke path for engine trails, missile trails and damage vents.
  Two-sector flight and healthy pixel comparisons are recorded in `docs/reports/MISSING_SMOKE_FALLBACK_P1090.md`.

- **Particle staging and quad buffers (P1092)** — trails, damage smoke and explosions reuse
  render-thread scratch from `src/Allegiance.ClientCore.Game/Rendering/ParticleBuffers.cs`.
  Atlas batches follow first texture use on each draw. Replay fixture and measurements:
  `tools/p1092-particle-slice.fsx`, `docs/reports/PARTICLE_BUFFER_REUSE_P1092.md`.
- **Mining lightning bolt (MB1)** — while a ship mines, native draws one additive `lightningbmp`
  bolt from its nose 100 units ahead, re-displaced at random every frame and removed the frame
  mining stops (`WinTrek/WinTrek.cpp:8008-8013`, `WinTrek/trekigc.cpp:2269-2306`,
  `effect/efgeo.cpp:858-980`). Endpoints, subdivision LOD, amplitude and the 4-px ribbon UVs:
  `src/Allegiance.ClientCore.Game/Rendering/MiningBoltGeometry.cs`; the three-gate table:
  `src/Allegiance.ClientCore.Game/Rendering/MiningBoltTrigger.cs`; the additive screen-space
  strip: `src/Allegiance.ClientCore.Game/Rendering/MiningBoltRenderer.cs`; per-frame gather plus
  the hull-visible gate: `src/Allegiance.ClientCore.Game/Game1.MiningBolt.cs`. The trigger reads
  `miningMaskIGC` off the ship-state word, which the sim keeps on every mining ship
  (`src/Allegiance.Core/Model/Sector.cs`) with the native value in
  `src/Allegiance.Core/Sim/ShipControlState.cs` (`MiningMask` = 0x2000, `igc.h:822`). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/MiningBoltTests.cs`; real-window proof:
  `tools/mining-bolt-proof/Program.cs`; report `docs/reports/MINING_BOLT_MB1.md`.
- **Headless session** — the world-state tracker driving prediction/replay.
  `src/Allegiance.ClientCore/Session/`, `Replay/`, `State/`.
- **UI skins (P981)** — canonical skin ids (`classic`, `modern`) replace the
  persisted two-value `HudStyle`. `src/Allegiance.ClientCore.Game/Rendering/Skins/`
  holds `HudSkinIds`, `HudSkinDefinition`, source-generated `HudSkinJson`,
  `HudSkinLoader`, `HudSkinCatalog` and built-in `classic.skin.json` /
  `modern.skin.json`. `HudSettings` migrates legacy `Style` to `Skin`, keeps
  `Style` as a renderer adapter, and saves only the canonical id. Report:
  `docs/reports/SKINS_1B_IDS_MIGRATION_P981.md`.

- **Shared browser HUD info panels (P1124, C1)** — the console, mission clock,
  tips, cargo/parts, mounted-system status and flight inventory builders live in
  `src/Allegiance.ClientCore.Game/Game1.HudInfo.cs`; shared native tip retention
  and expiry in `src/Allegiance.ClientCore.Game/Game1.HudFeedback.cs`.
  Each head supplies real local selection/visibility through its
  `Game1.HudInfoState.cs`. The shared collapsed-map snapshot is
  `src/Allegiance.ClientCore.Game/Rendering/FlightMinimapInputs.cs`; measured
  geometry is retained by `src/Allegiance.ClientCore.Game/Rendering/MinimapLayoutCache.cs`.
  `src/Allegiance.ClientCore.Game/Rendering/HudGameStateInputs.cs` feeds the
  existing game-state pane's clock (no standalone badge). Actual-head equality
  and zero-allocation checks live under `tests/_shared/P1124HudInfoTests.cs` and
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1124CrossHeadTests.cs`.
  Live paired proof: `tools/p1124-hud-proof/Program.cs`; parity:
  `docs/parity/p1124-browser-hud-c1.csv`; report:
  `docs/reports/BROWSER_HUD_C1_P1124.md`.

- **Shared browser flight commands (P1130)** — both heads compile received-order
  accept/reject/join/rescue handling in `src/Allegiance.ClientCore.Game/Game1.ReceivedOrders.cs`,
  arrows in `src/Allegiance.ClientCore.Game/Game1.OrderArrows.cs`, commandee cycling and
  native command-chat fanout in `src/Allegiance.ClientCore.Game/Game1.FlightCommands.cs`
  and `src/Allegiance.ClientCore.Game/Game1.TargetingOrders.cs`, flight pointer picks in
  `src/Allegiance.ClientCore.Game/Game1.CommandPicking.cs`, and leader/ripcord/commandee
  HUD builders in `src/Allegiance.ClientCore.Game/Game1.CommandHud.cs`. Per-head
  `Game1.CommandState.cs` adapters supply local audio, pause and pointer/camera state;
  turret truth remains shared `Game1.HudInfo.cs`. Browser DOM pointer coordinates keep
  the free-pointer mode after mouse flight is toggled off. P1131 extends these shared
  picks with command-camera drag rectangles, group orders and command-bar state.
  Cross-head state/key/wire fixtures: `tests/_shared/P1130CommandsFixture.cs`,
  `tests/_shared/P1130CommandsTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1130CrossHeadTests.cs`.
  Existing live harness: `tools/p1124-hud-proof/README.md`; parity:
  `docs/parity/p1130-browser-commands-a.csv`; report:
  `docs/reports/BROWSER_COMMANDS_A_P1130.md`.

- **Shared flight telemetry and lifecycle HUD (P1129, C4)** — both heads compile
  `src/Allegiance.ClientCore.Game/Game1.HudFrame.cs` for every named telemetry
  field, life flags, live return-key text and the existing 160 ms hit pulse.
  Per-head `src/Allegiance.ClientCore.Game/Game1.HudFrameState.cs` and
  `src/Allegiance.ClientCore.Game.Browser/Game1.HudFrameState.cs` adapt controls and supported local options; the shared capture reads each
  head's real prediction and mouse controller. Classic shares the native bitmap pass in
  `src/Allegiance.ClientCore.Game/Game1.HudLifeDrawing.cs`; Modern retains its
  textual panel. The existing ghost hangar in
  `src/Allegiance.ClientCore.Game.Browser/Game1.Hangar.cs` draws the same gated HUD
  banner over its explanation; P1131 adds the same station-sector command camera
  available on desktop. Both compile `src/Allegiance.ClientCore.Game/Game1.LastBase.cs`
  for authoritative objectives and real aleph routing. Objective projection wrappers
  have frame-owned lifetime, like chat animation; unchanged world objectives and
  normal-ship routes are cached without changing native output. Pod queries use a
  retained workspace in `src/Allegiance.Core/Sim/PodReturnNavigation.cs`; the original
  simulation API and the HUD share the same routing loop and tie rules. Cross-head fixtures:
  `tests/_shared/P1129HudFrameFixture.cs`, `tests/_shared/P1129HudFrameTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1129CrossHeadTests.cs`,
  `tests/Allegiance.ClientCore.Game.Browser.Tests/P1129GhostHangarTests.cs`.
  Proof: `tools/p1124-hud-proof/LifeProof.cs`; report:
  `docs/reports/BROWSER_HUD_C4_P1129.md`.

- **Shared flight chat and compose (P1127, C3)** — both heads compile
  `src/Allegiance.ClientCore.Game/Game1.Chat.cs` (capture, colours, recipient labels,
  compose/history, quick-chat and wire send), `src/Allegiance.ClientCore.Game/Game1.ChatSubjects.cs`,
  and `src/Allegiance.ClientCore.Game/Game1.DirectoryChat.cs`. Per-head
  `src/Allegiance.ClientCore.Game/Game1.ChatState.cs` and
  `src/Allegiance.ClientCore.Game.Browser/Game1.ChatState.cs` adapt profile, identity,
  text events and UI cues. The browser uses the same Classic/Modern pane and native
  signature calculation; its DOM bridge routes compose before flight/page shortcuts.
  Retained chat projection, snapshot and text caches preserve warm frame allocations.
  Cross-head fixtures: `tests/_shared/P1127ChatFixture.cs`,
  `tests/_shared/P1127ChatTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1127CrossHeadTests.cs`.
  Proof reuses `tools/p1124-hud-proof/`; report:
  `docs/reports/BROWSER_HUD_C3_P1127.md`.

- **Shared browser radar roster (P1126)** — both heads compile
  `src/Allegiance.ClientCore.Game/Game1.RadarRoster.cs`: native per-kind contacts,
  LOD/labels, selection/nearest-enemy geometry, ore/lifetime fills and side tags.
  Each head's `Game1.RadarRosterState.cs` supplies its captured world and actual
  camera/poses; `src/Allegiance.ClientCore.Game/Rendering/FlightRenderSnapshot.cs`
  shares sector capture. One radar-mode field/key handler serves both heads.
  Warm attitude and catalogue/core mask caches retain the original values;
  browser options use the saved `hud.json` profile, including declutter and colour.
  Fixtures: `tests/_shared/P1126RadarFixture.cs`,
  `tests/_shared/P1126RadarTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1126CrossHeadTests.cs`.
  Existing live harness: `tools/p1124-hud-proof/README.md`; parity ledger:
  `docs/parity/p1126-browser-radar-roster.csv`; report:
  `docs/reports/BROWSER_RADAR_ROSTER_P1126.md`.

- **Shared browser targeting and target HUD (P1125, C2)** — both heads compile
  `src/Allegiance.ClientCore.Game/Game1.Targeting.cs`, `Game1.TargetCommands.cs`,
  `src/Allegiance.ClientCore.Game/Game1.TargetCommit.cs`,
  `src/Allegiance.ClientCore.Game/Game1.TargetHud.cs`,
  `src/Allegiance.ClientCore.Game/Game1.TargetHudDrawing.cs` and
  `src/Allegiance.ClientCore.Game/Game1.TargetPreview.cs`. Per-head
  `Game1.TargetingState.cs` and `Game1.TargetPreviewState.cs` adapt cameras,
  native renderer ownership and local lifecycle. The existing bounded
  `src/Allegiance.ClientCore.Game/Rendering/HudStringCache.cs` and
  `src/Allegiance.ClientCore.Game/Rendering/HudWireValues.cs` retain unchanged
  target text/compact attitudes; `HudWorldValues` keeps dictionary scans unboxed.
  `src/Allegiance.ClientCore.Game/Rendering/NativeMaterialParts.cs` keeps its native
  draw path outside HD closures; native ship/station/asteroid renderers retain
  texture lookup delegates for allocation-free warm preview draws. Shared target
  contact geometry supplies native selected-contact brackets, including the
  browser's selected non-ship contact.
  `src/Allegiance.ClientCore.Game/Rendering/Skins/HudSkinRenderer.cs` applies live
  preview/selection settings before either head draws, including style changes.
  Cross-head key/model fixtures: `tests/_shared/P1125TargetFixture.cs` and
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1125CrossHeadTests.cs`.
  Live proof reuses `tools/p1124-hud-proof/` with `--slice C2`;
  report: `docs/reports/BROWSER_HUD_C2_P1125.md`.

- **Compact Modern HUD (P1107)** — the **`visuals.compactHud`** flag
  (`src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs`, label "Compact HUD", default OFF,
  Modern only) plus its one geometry table
  `src/Allegiance.ClientCore.Game/Rendering/CompactHudLayout.cs`: 75 % own-status rings (48 px
  diameter/1.5 px stroke at HUD scale 1), the percentage centred inside, gauge labels one font step
  down (11/14) with an 11 px minimum rendered height, an 85 % cluster spread that stays
  proportional to the HUD size, and the bottom target pane's hull/shield ring gauges replaced by two
  slim side-tinted horizontal bars (`ARMOR ▬` left, `▬ SHIELD` right of the native model-preview
  column; empty for an aleph / out-of-sector target, i.e. native's 0 %). Only
  `ModernHudRenderer` (and its `.TargetPane` partial) reads the flag; Classic never sees it.
  Proof: `tools/p1107-compact-hud-proof` (before/after PNGs + per-element measurement + element
  overlap audit); tests: `tests/Allegiance.ClientCore.MonoGame.Tests/P1107CompactHudTests.cs`;
  report: `docs/reports/COMPACT_MODERN_HUD_P1107.md`.

- **Runtime HUD skin switching (P988)** — `src/Allegiance.ClientCore.Game/Rendering/Skins/IHudSkinRenderer.cs`
  and `src/Allegiance.ClientCore.Game/Rendering/Skins/HudSkinRenderer.cs` adapt the unchanged Classic/Modern
  drawing code; `src/Allegiance.ClientCore.Game/Rendering/Skins/HudSkinResources.cs` binds the existing frame
  passes and `src/Allegiance.ClientCore.Game/Rendering/Skins/HudSkinSwitcher.cs` owns preloaded active/pending
  references. Shift+F12 and graphics row 6 queue a switch; Game1 publishes it
  after Update, then saves `Skin`. Bound legacy `Style`/`Skin` assignments
  queue through the same owner without frame polling. Training restores the active and persisted
  pre-lesson choice. Proof: `tools/p988-skin-switch-proof/`;
  tests: `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/HudSkinSwitchingTests.cs`;
  report: `docs/reports/SKINS_1C_SWITCHING_P988.md`.

- **Player HUD skins (MA-048)** — a player's own skin definitions, read once at start from the `skins` folder beside
  `player.json` by `src/Allegiance.ClientCore.Game/Rendering/Skins/HudSkinFolder.cs` (desktop only) and checked by
  `HudSkinLoader.LoadPlayer`. A skin names a **`Base`** (`classic` or `modern`), whose renderer draws it, and may carry the
  five palette colours, held in `src/Allegiance.ClientCore.Game/Rendering/Skins/HudSkinInk.cs`; built-in skins have no ink.
  A skin shows what its base shows; `Defaults.SelectionBracket` true is refused. Ask a skin's *definition* for its id and name, and
  its *renderer* for Classic or Modern. Problems are in `HudSkinCatalog.Problems`, shown under the HUD style row.
  Guide: `docs/HUD_SKINS.md`; example: `docs/skins/ember.skin.json`; proof: `tools/ma048-skin-proof/`; tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/HudSkinFolderMa048Tests.cs`; report: `docs/reports/USER_HUD_SKINS_MA048.md`.

- **Jet skin (P1035, skin story 1/9)** — the military vector HUD designed in P972 §4, built behind the
  **`hud.jetSkin`** visual flag (`src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs`, label "Jet HUD",
  default OFF while it is in development). `HudSkinSwitcher` is now an ordered N-skin registry
  (Classic, Modern, Jet as preloaded adapters): `Cycle` skips the gated Jet, `Request("jet")` refuses while the
  flag is off, a persisted `"Skin":"jet"` shows Modern WITHOUT rewriting the saved value, and turning the flag
  off at runtime falls back to Modern at the update/draw boundary. The definition is the built-in
  `src/Allegiance.ClientCore.Game/Rendering/Skins/jet.skin.json` (`HudSkinIds.Jet`), whose optional
  `Palette` block (`#79FFC0` primary / `#3DA87B` dim / `#C9FFE3` hot / near-black plate+keyline) is validated
  all-or-nothing by `HudSkinLoader`. **`JetVectorPainter`**
  (`src/Allegiance.ClientCore.Game/Rendering/Jet/JetVectorPainter.cs`) is the shared vector-primitive layer every
  later Jet story draws with — line/polyline, circle/arc, corner brackets, plate and keyline-backed text, each with
  a near-black outer under-stroke, 1.5 px at 1080p scaled by the Modern/density rule and floored at one physical
  pixel, with pre-sized buffers (0 B/frame). `src/Allegiance.ClientCore.Game/Rendering/Jet/JetHudRenderer.cs` draws
  only the story-1 symbology (broken gun cross, boxed speed, boxed throttle %, `JET / GREEN - WIP` tag) and routes
  radar/ship tags/pod-death/command/chat/cargo/flight parts through the shared `HudSkinResources` Classic
  composition. Evidence: `tools/hud2-proof/Program.cs` (`--jet <dir>`);
  tests: `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/JetSkinScaffoldTests.cs`;
  report: `docs/reports/JET_SKIN_SCAFFOLD_P1035.md`.

- **Fixed-model Jet allocation windows (P1049b)** — the one-frame steady-state
  audit and shared 32/128 warm-up/measurement constants live in
  `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/JetAllocationWindow.cs`;
  FlightSymbology and Amber probe periods 1 and 127. Dictionary capacity is not
  a frame cycle. Evidence: `docs/reports/CI_FAST_TIMING_P1049.md` (P1049b).

- **Jet flight symbology (P1036, skin story 2/9)** — the core flight instruments of the Jet skin (P972 §4.2,
  phase 3A). **`HudFlightReference`** (`src/Allegiance.ClientCore.Game/Rendering/HudFlightReference.cs`) is the
  presentation-only snapshot the model adapter carries in `HudContext.FlightReference`: the own (source) ship's
  attitude quaternion, its velocity and the **sector reference plane** — the native command-grid plane at
  `z = 0` with normal +Z (`WinTrek/WinTrek.cpp:3099` constructs `CommandGeo(…, 0.0f, 40)` over the XY grid of
  `WinTrek/cmdview.cpp:17-115`; the port repeats it in `src/Allegiance.ClientCore.Game/Rendering/CommandGridRenderer.cs`). It is built by
  `Game1.Camera.ComputeFlightReference` from the same `TrySourcePose` the velocity marker and cameras use, and is
  null while docked, dead, in the command view without a ship, or before the first own-ship update. It never
  reads the live world. **`JetFlightGeometry`** (`src/Allegiance.ClientCore.Game/Rendering/Jet/JetFlightGeometry.cs`)
  is the pure, allocation-free math on top of it: quaternion pitch/roll/heading relative to that plane, the
  vertical-singularity rule (`JetAttitudeState` keeps the last valid heading/roll, marks it unavailable, never
  jumps), the native **FPM** (flight-path marker) gate — the rounded non-zero-speed + cockpit + projection +
  inside-view rule of `WinTrek/indicator.cpp:128-150` — plus the ladder/tape projection helpers and the
  throttle-percent mapping (idle = 50 %). The **flight-path marker** itself is drawn by `JetHudRenderer` as a
  circle with two wings and a tail at the port's existing `HudModel.VelocityMarker` (so Jet and Classic agree to
  the pixel), always distinct from the broken gun cross and any lead marker. The renderer also draws the
  sector-plane pitch ladder (10° labelled rungs + 5° ticks at ≥1080p, dashed below the plane, off-scale
  chevrons, rolled by bank), the heading tape with caret and boxed numeric (`HDG --` when unavailable, and none
  at all inside the vertical cone), and the moving speed/throttle tapes with the idle detent and reverse band;
  its `Coverage` now names `Velocity direction marker`, `Roll tutorial cue`, `Speed`, `Thrust setting` and
  `Cockpit centre reticle`. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/JetFlightSymbologyTests.cs`;
  report: `docs/reports/JET_FLIGHT_SYMBOLOGY_P1036.md`.

- **Jet target, lock, closure and order steering (P1037, skin story 3/9)** — the selected-target and indicator
  families of the Jet skin (P972 §4.3 + §4.2, phase 3B). **`TargetClosingSpeed`**
  (`src/Allegiance.ClientCore.Game/Rendering/TargetClosingSpeed.cs`) is the ONE closure derivation shared by the
  projected selection bracket (`HudTarget.ClosingSpeed`) and the bottom target pane (`HudTargetPane.ClosingSpeed`,
  new in P1037): `(ownVelocity − targetVelocity)·(targetPosition − ownPosition)/distance`, **positive = separation
  decreasing** (Modern prints it as-is; Jet prints the same sign), null when the line of sight is degenerate, so an
  off-screen target keeps its reading. **`JetTargetGeometry`**
  (`src/Allegiance.ClientCore.Game/Rendering/Jet/JetTargetGeometry.cs`) is the pure, allocation-free geometry:
  designator half-span (projected radius × 1.05 clamped to 12…150 physical px and to the viewport edge with native
  `c_flBorderSide`), relationship classification (enemy/friend/neutral by shape + word, never a second hue), the
  16-segment **lock diamond** (partial = every other segment, marching on the shared `HudLock.NowSeconds` phase;
  full = closed, hot) and the off-screen **edge chevron** anchor built from the shared normalized
  `HudContext.TargetBearing` (`Game1.ComputeTargetBearing`). `JetHudRenderer` draws the **target designator** (four
  corner strokes sized from `ScreenRadius`, relationship/name/range/closure/hull-shield beside it), the **segmented
  lock**, the **lead marker** / **aim predictor** (native green ramp mapped to dim→hot, `IN RANGE` by shape/word) /
  **chase aim**, the **order chevrons** (open+`ACC`, closed+`CUR`, double chevron when same-target, anchors at
  centre + 108·direction) and the **target data block** (name, type/side, range or `LOC <sector>`, closure, speed,
  hull/shield bars, ore, kill bonus, TTI only when the model supplies it; compact at 800×480), then names all of
  them in `Coverage` (22 ids). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/JetTargetLockTests.cs`; report:
  `docs/reports/JET_TARGET_LOCK_P1037.md`.

- **Jet stores, master caution and the F4 inventory pane (P1038, skin story 4/9)** — the stores/alerts/inventory
  families of the Jet skin (P972 §4.3, §4.4 first paragraph, §4.5, §5.1/§5.5/§5.6, phase 3B).
  **`JetStoresPanel`** (`src/Allegiance.ClientCore.Game/Rendering/Jet/JetStoresPanel.cs`) is the pure stores
  geometry + gating: bottom-left block (`96·scale`, fixed bottom inset 166 px above the two unscaled bottom-left
  text lines), eight rows (`HULL`, `SHLD`, `ENG`, `FUEL`/pod `OXY`, `GUN` %/count + empty `A`, `MSL` count + arming
  state, `KB`/`SIG`, annunciators `EYE`/`CLK nn`/`DRAINED`/`AUTO`/`VLOCK`/`FLAG`/`ART`), the shared low (≤ 0.5,
  `HudModel.cs:440`) and critical (≤ 0.15, ≤ 0.05 energy, `ModernHudRenderer.cs:166`) thresholds, and three-row
  compact collapse. **`JetCautionModel`** (`.../Jet/JetCautionModel.cs`) aggregates only existing warnings
  (missile track from `HudContext.MissileTrack`, damage flash from `HudFrame.Flashing`, pod oxygen, critical/low
  stores, boundary/crowd from `HudModel.Warnings`, ghost, critical tips, ripcord, lives/kills, vote) in the P972
  §4.4 priority bands (missile/damage/pod → critical resource → boundary/system), two lines at 800×480. The
  **master-caution panel** draws them top-right with a shape glyph + words + the shared value, above the throttle
  tape band, and owns no timer, acknowledgement or sound. **`JetInventoryPresentation`**
  (`.../Jet/JetInventoryPresentation.cs`) is the Jet F4 pane's pure presentation over the SAME
  `HudInventoryPane` rows and `InventoryPaneLayout` anchor/slide: `SLOT/KEY/PART`, selected (open box) / active
  (solid marker), `QTY` + empty `A`, `MOUNT`/`ARM` progress, launcher `READY`, and the row's own `StatsText` split
  into `RNG`/`DMG`/`ROF`, `SHD STR`/`RECH`, `AB SPD`/`AB END` (INF), `CLK STR`/`CLK END` — never a second
  derivation. `JetHudRenderer` (partial: `JetHudRenderer.StoresCaution.cs`) grows `Coverage` to 64 ids and draws
  the three widgets; the P1037 review follow-ups (designator inside the lock diamond with a gap via
  `JetTargetGeometry.DesignatorHalfInsideLock` / `LockDiamondHalf`, both radii from one projected radius in the
  proof scenes, `PITCH +05` numeral) land in the same story. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/JetStoresCautionTests.cs`; report:
  `docs/reports/JET_STORES_CAUTION_P1038.md`.
- **Jet layout rules (P1038b, skin story 4/9 follow-up)** — the readability contract of the same three widgets
  plus the lock cue. **Measured row pitch**: a text line's `MeasureString` height is the font's LINE SPACING (22 px
  at scale 1, ~half of it capital ink), so the stores block's pitch is `RowHeight(textHeight, scale) =
  max(18·scale, textHeight + 3·scale)` and the compact block drops the `STORES` header to stay clear of the speed
  readout plate. **Bars beside/under, never through**: the stores' segmented bars sit to the right of the reading
  (`BarGap`), the F4 `MOUNT`/`ARM` bars under the state word (`ProgressBarGap`), both drawn in measured gaps.
  **Icons at cap height**: annunciator and caution glyphs are `JetStoresPanel.IconSize(CapHeight(lineHeight))` and
  are reported to the optional `IJetGlyphAudit` channel (`JetVectorPainter.Glyph`), which the proof uses to pin the
  minimum icon size; the compact block keeps the words only. **Padded plates**: the caution panel's width is the
  measured widest row + `pad` on every side, right edge at `JetCautionModel.RightInset × scale`; the F4 pane keeps
  `JetInventoryPresentation.Pad` inside its plate, a `KEY SLOT PART QTY STATE STATS` caption band
  (`HeaderRow`) under the hull title, and the readout-plate opacity (0.82). **Lock cue**: the designator keeps its
  native `1.05 × radius` size and the lock is a 16-segment RING of radius `√2·LockCueHalf + LockClearance`
  (`JetTargetGeometry.LockCueHalf`/`LockRingRadius`/`LockRingSegment`), so the native `radiusBracket + 40·(1−lock)`
  shrink still drives it and a full lock closes just outside the box corners. The proof's layout audit
  (`tools/hud2-proof --jet`) now measures **stroke-vs-text**, **text-outside-plate**, **text-off-screen** and
  **icon glyph size** per scene (`jet-capture.json` schema 5). Report:
  `docs/reports/JET_LAYOUT_FIXES_P1038B.md`.
- **Jet layout rules follow-up (P1038c, skin story 4/9)** — the four defects Claude's own P1038b screenshots
  still showed. **Title row**: the F4 hull title has its own `JetInventoryPresentation.TitleRow` (24 native px =
  the font's 22-unit line box + the 2 px minimum gap) above the caption band; the pane grows by
  `TitleRow − CapHeight` and the caption/rows keep their screen position (bottom-anchored). **Pane backing**: the
  F4 pane is a full overlay, so it uses `JetInventoryPresentation.PlateOpacity` **0.97** (the lowest hundredth that
  keeps every composited ghost under 8/255 on both proof backdrops) while every other Jet plate keeps 0.82.
  **Slot marker**: `JetInventoryPresentation.MarkerColumn` (20) is a cap-height gutter; row 1's selected+active
  state is one `IconSize(CapHeight)` square (open + inset fill) reported as an icon glyph, with ≥ 8 native px before
  the part name. **Icon gap**: `JetStoresPanel.IconWordGap(capHeight, scale)` = `max(IconGap·scale, ¾·cap)`, so the
  icon and word keylines never merge (≥ ¼ cap of clean sky). **Compact lock cue**: four 30° corner arcs centred on
  the designator's diagonals at `√2·designatorHalf + LockClearance + LockClosingSpan·(1−lock)`
  (`JetTargetGeometry.LockCueCornerDistance`/`LockCueExtent`/`LockCornerAngle`), partial = every other 7.5° dash
  marching on the shared clock, full = closed hot arcs; the designator keeps its native size and the readout clears
  the cue's `cos 15°` extent. The proof records cue arcs and the lock readout through the optional
  `IJetCueAudit` channel and audits **text-vs-text inside one plate**, **cue-vs-own-readout** and
  **legible-behind-pane** as counted classes (`jet-capture.json` schema 6); all seven classes are 0 in 75 scenes.
  Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/JetStoresCautionTests.cs`; report:
  `docs/reports/JET_LAYOUT_FIXES_P1038C.md`.

- **Jet radar + readout placement (P1039, skin story 5/9)** — the Jet scope is the SAME
  native-radar-allowed contact snapshot drawn as an own-relative polar instrument
  (`src/Allegiance.ClientCore.Game/Rendering/Jet/JetRadar.cs`): square tactical scope when
  `HudSettings.RoundRadar` is off, an inscribed circular RWR when it is on, the two sharing one
  measured rectangle; a contact sits at its bearing × range fraction, four equal bands over the
  frame's own maximum range (P1039 rounded the scale to 1/2/5×10ⁿ; P1039b rounds the band step
  instead, floor 1000 m), and a null bearing falls back
  to the contact's ordinary projected point, never an invented direction. The one shared change
  is the presentation-only `HudContact.RelativeBearingRadians` (`Rendering/HudModel.cs`), derived
  by `Rendering/RadarBearing.Relative` from the own forward and the sector plane normal (0 =
  ahead, positive = LEFT, roll-invariant, null on the plane normal). Labels come from the native
  per-kind LOD tier (`RadarLabelModel.Resolve`) and the level fade is mapped to monochrome
  opacity; the renderer is `Rendering/Jet/JetHudRenderer.Radar.cs` (glyph pass → glyph-word pass →
  label pass, so no stroke can strike a label). Readout placement is a PRIORITY, not a nudge:
  `Rendering/Jet/JetReadoutPlacement.cs` tries right → left → below → above (captions above →
  below → right → left), clamped to the viewport gutter and clear of the registered FURNITURE
  (ladder numerals, `PITCH`, `ACC`/`CUR`, heading plate, tape columns, stores, caution, target
  pane, radar scope, F4 pane); the F4 pane keeps every row and shrinks its scale below the
  master-caution panel (caution is the higher-priority element,
  `JetInventoryPresentation.FitScale`). The proof stamps every run/stroke with an ELEMENT
  (`IJetElementAudit`) and audits **text-overlap-cross** (`jet-capture.json` schema 7; P1039b adds
  text-overlap-same and the TGT fallback, schema 8); all classes are 0 in 96 scenes. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/JetRadarTests.cs`; report:
  `docs/reports/JET_RWR_P1039.md`.

- **Jet radar label placement + compact corner zone (P1039b, skin story 5/9 follow-up)** — the
  readability pass over the same native-eligible labels (no inclusion rule changes).
  `Rendering/Jet/JetRadarLabels.cs` is the pure placement math: eight slots around a glyph
  (right, left, above, below, then the four diagonals) with bounded slides away from the glyph,
  the priority queue (**selected target → order subject → threat/missile → own command verb
  `ACC`/`QUE` → nearest range**, ties in model order), the fallback ladder **full block → range
  line alone → native's bare digits → hidden (glyph, overlays and verb keep)**, the diagonal
  leader stroke, and a scope-wide scan for a never-hidden label whose eight slots are taken. The
  renderer (`JetHudRenderer.Radar.cs`) plans every word and label before drawing (frame → bands →
  glyphs → leaders → band captions → words → labels, so a stroke can never strike a text),
  reserves the ring captions (one fixed vertical spoke, a caption that would touch another is
  skipped) and the `RDR <mode>` corner, and reports placed/shortened/hidden/overflow/word-drop
  counts. The band scale rounds the BAND (`ScaleFor`: 1/1.5/2/2.5/3/4/5/6/8×10ⁿ ×4, outer ring
  ≤ 1.6× the farthest contact) so contacts no longer crowd the inner rings. Below 700 px height
  `JetRadar.Scope` holds the scope in the bottom-right CORNER ZONE
  (`CompactSideFraction` 0.30·h, left edge ≥ `CompactLeftFraction` 0.66·w, right at the throttle
  band, bottom above the mini-map, top below the caution panel) instead of next to the centre.
  `JetReadoutPlacement.TargetSlot`/`TargetZone` add the fixed, labelled **TGT** target-data
  fallback (band between the stores column and the boresight column, bottom-anchored on the
  measured stores top), and a slot the viewport clamp has to move is no longer "clear". The lock
  cue clips at the fixed scope (`JetTargetGeometry.ArcEntersRect`). The proof adds
  **text-overlap-same** (same-element pairs; `jet-capture.json` schema 8) and the per-scene
  radar counts; every class is 0 in 96 scenes. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/JetRadarTests.cs`; report:
  `docs/reports/JET_RADAR_FIXES_P1039B.md`.

- **Jet radar glyph/band obstacles, compact label budget, real 800×480 scope zone (P1039c,
  skin story 5/9 follow-up 2)** — the second readability pass (still no inclusion-rule change).
  Every contact's **glyph/overlay box** (`JetRadarLabels.GlyphBox`: bracket 8.5 units plus the
  nearest-enemy bracket, flag pennant, artifact mark and ripcord stroke) is an obstacle for every
  OTHER contact's label and marker word (a contact's own box is skipped by index), the four
  **range-band strokes** are geometry (`JetRadarLabels.Rings`, square outline or exact
  circle-vs-box), leaders are tested against every other label/glyph, and a cell a band crosses is
  only taken with an **opaque backing plate** in the readout-plate opacity 0.82 (the compact
  144 px scope has 15.8 px annuli, less than one text line; plate-drawn-after-band, text-after-plate,
  so no band reads as a strikethrough). The **label budget** is a rule of the scope's own area
  (`LabelBudget` = inner area ÷ `LabelCellPixels` 4800 px² at scale 1 → 9 cells at 800×480, 24 at
  1080p; `FullFormAllowed` needs two full blocks = 24 cells): a non-priority label is only ever a
  shortest form and the budget caps how many blocks exist; a never-hidden class keeps a block and,
  when the scope has no cell clear of glyphs and readings, is HIDDEN (`RadarPriorityHidden`, 1 in 96
  scenes) rather than drawn over a glyph. The compact scope's right edge keeps
  `JetRadar.CompactPlateGap` (8 units) from the throttle plate and the report states that the
  bottom-right CORNER at 800×480 is the shared mini-map, so the scope sits in the right-hand column
  above it. The designator's TGT fallback prints only what the target pane LACKS (the relationship
  word) so the target data is never shown twice, and the compact annunciator row uses
  `JetStoresPanel.WordGap` (6 units, reduced only to stay before the ladder column). The proof adds
  **text-over-glyph** and the radar **stroke-through-text** classes (`IJetRadarAudit`,
  `jet-capture.json` schema 9), counts backing plates, and records the readout's own rows; every
  class is 0 in 96 scenes. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/JetRadarTests.cs`; report:
  `docs/reports/JET_RADAR_FIXES_P1039C.md`.

- **Jet console, chat/command, lifecycle and training (P1040, skin story 6/9)** — the console family
  (P972 slice 3D: §5.5 rows 1-18, §5.3 training callouts, §5.1 roll row, §5.6 command-view summary).
  `Rendering/Jet/JetConsoleLayout.cs` owns the placement rules: the console's left edge
  (`ConsoleLeft` 84 units, pushed right of the MEASURED speed readout plate), the native chat-pane box
  (355 px wide, `8 + rowPitch·ConfiguredLines` tall) below the heading plate and the speed caption with
  one reserved marker row, the console column's right bound (`min(ladder−6, w/2−190)`), the centred
  banner span, the pinned tip stack (`h−108`, 19 px) and the native cargo/flight-parts offsets. The
  chat pane draws the shared `HudChat` window (`ChatLogFormat` lines already carry channel + sender,
  `LeaderLines` use Jet's LARGER face scaled to the row — the native `largeBoldFont` equivalent, the
  `Offset` OLDER marker, the filter label, the configured height) and all five
  `ComposePaneLayout` states with the resolved recipient, the native `|` caret and the shared 0.5 s
  `ComposeProgress`; typing and focus are untouched. `Rendering/Jet/JetCommandConsole.cs` derives the
  `CMD` panel's recipient/verb/wing cells from the `CommandBarLayout` columns with Jet's own cell
  heights, and `Game1.Commanding.cs` (`CommandBarHit`) asks its `HitTest` (precedence wing → verb →
  recipient; unscaled, so the drawn cell IS the hit rectangle) and the renderer draws them plus the command-view summary
  (`HudContext.CommandLines` verbatim). `JetHudRenderer.Console.cs` (partial) also draws the console
  column (`SECTOR`/`VIEWING`, `TURRET / carrier`, `QUE`/`ACC`, `MISSION T-/T+`, `LIFEPOD` + `OXY`
  segmented endurance + `RETURN`), the vote banner at the native offset (clamped above the ladder's top
  numeral at 800×480), the three ordinary tips, the P949 controls hint, the thin-vector
  `HudTrainingCallout` callouts and the ladder roll pointer. New presentation-only context values:
  `CommandPaneSlide`/`CommandWing`/`CommandRecipientColumn`/`CommandVerb`, `MissionClockSeconds`/
  `MissionCountdown`, and `HudSkinResources.CommandChrome` (native NORTH + drag rectangle for a skin
  that owns the console). One display per reading: the vote banner replaced the caution line and the
  `LIFEPOD` panel owns the pod's OXY endurance, so the caution stack compacts those out. Coverage 76
  ids; the proof's layout audit is 0 in all 139 scenes (schema 11). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/JetConsoleTests.cs`; report:
  `docs/reports/JET_CONSOLE_P1040.md`.

- **Jet amber palette variant (P1041, skin story 7/9)** — P972 slice 3E: the amber alternative swaps the
  **entire** five-role palette (P972 §4.1), not just alerts. `Rendering/Skins/jet.amber.skin.json` is a
  **palette variant** of the Jet skin: the same `"Id": "jet"` plus a `"Variant": "amber"` token, so
  `HudSkinCatalog` keeps it in `TryGetVariant("jet","amber")` and OUT of `Installed` — the F-key skin cycle
  can never select it as a fourth skin (P972 §2.4). The persisted choice is
  **`HudSettings.JetPalette`** (`"green"`/`"amber"`, unknown/blank → green with one diagnostic), separate
  from `Skin`; the Ctrl+F6 panel gains `Jet palette: amber|green` directly under the `HUD style:` row only
  while the gated Jet skin is active (hidden, not disabled, with `hud.jetSkin` off; the stored value is
  kept). `Rendering/Skins/JetPaletteSwitcher.cs` owns the two **preloaded** Jet renderers (green + amber,
  both built at `LoadContent`) and publishes the active one at the same update/draw boundary as a skin
  switch — one reference read, `CommitHudSkinChange` saves and shows `SKIN: Jet / amber` — so the switch
  cannot hitch or reset HUD level, radar LOD, chat, target, part, panes, training state or sound loops.
  `JetPaletteRenderer` is the stable `IHudSkinRenderer` in the skin switcher's Jet slot. The WIP tag names
  the variant (`JET / GREEN - WIP` / `JET / AMBER - WIP`, `JetHudRenderer.TagLabel`). The training
  pre-lesson snapshot carries the palette (`Game1.TrainingIntegration.cs`), and the palette is restored with
  the skin on lesson exit. Every Jet scene draws both palettes in `tools/hud2-proof --jet` with **0
  green-vs-amber geometry diffs** and **0 off-palette colours** (both palettes, 141 scenes); the only
  non-palette colour is the native side-identity colour of the console/tips
  (`WinTrek/consoledata.cpp:99-107`, `Artwork/dialog.mdl:26,4722`). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/JetAmberPaletteTests.cs`; report:
  `docs/reports/JET_AMBER_P1041.md`.

- **Screen-chrome skin boundary (P1042, skin story 8/9 part 1)** — P972 slice 1F: the HUD skin system now
  also owns the SCREENS. `Rendering/Skins/IScreenSkinRenderer.cs` is the contract (intro menu, docked hangar,
  loadout/shop) over read-only frames in `Rendering/Skins/ScreenFrames.cs`; a frame carries the resolved
  geometry hit testing already uses (`IntroLayout` rows, `HangarScreen.Rect`, `LoadoutV2Layout` leaves) and no
  cursor/command, so chrome can never buy/launch/sort/join/navigate or change focus (P972 §6.1: one geometry
  source, no separate draw/click rectangles). `ScreenHitGeometry` is that source and
  `ClassicScreenSkinRenderer` is a pure adapter over the untouched Classic/Modern drawing
  (`Rendering/Screens/IntroScreenPainter.cs`, `HangarScreenRenderer`, `DockedScreenRenderer`,
  `LoadoutV2Renderer`); `ScreenSkinRegistry` preloads all adapters and publishes one at the same
  update/draw-boundary call as the HUD skin and palette (`Game1.CommitHudSkinChange`), gated exactly like Jet
  (`hud.jetSkin` off → Modern, nothing visible). **`Rendering/Jet/JetScreenSkinRenderer.cs`** draws the Jet
  chrome (thin-vector frames, plates, keylined text) over the SAME rectangles, both palette variants, with the
  native hangar art/launch animation and the slideshow pictures untouched. Proof: `tools/p1042-screen-proof/`
  (`--out`, `--audit` incl. the new **hit-vs-draw** class, `--compare`, `--alloc`); tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/P1042ScreenBoundaryTests.cs`; report:
  `docs/reports/JET_SCREENS_P1042.md`.

- **Pre-game screen families behind the boundary (P1042b, skin story 8/9 part 2)** — the second half of P972
  slice 1F/3F: `IScreenSkinRenderer.DrawIntroView(in IntroViewFrame)` and `DrawCareer(in CareerScreenFrame)`
  (`Rendering/Skins/IScreenSkinRenderer.cs`) route the intro sub-views (Find Server, Direct Connect, host LAN /
  internet, join link, single-player chooser, skirmish setup, training list, training-suggestion, slideshow
  hint, create game, benchmark, options / privacy, help, credits) and the career / squads / events screen.
  `IntroViewFrame` (`Rendering/Skins/ScreenFrames.cs`) carries the exact classic runs (string, anchor, scale and
  `ClassicInk`) plus each selectable row's resolved band, so Classic/Modern forward to
  `IntroScreenPainter.DrawView` byte-identically and Jet paints plates/brackets/keylined text at the same
  rectangles. Career is a CONTENT composition: `CareerScreenRenderer` keeps the P808c drawing, takes an optional
  `CareerScreenPalette`, and exposes `TabRect`/`PanelRect` as the one rectangle source the Jet chrome frames.
  **Content text inside a chrome control** is reported through `IScreenRectAudit.Content` — the
  `TextOverlapCross` / `ContentOverlap` rule that catches a chrome label painted over a content label (the
  doubled Buy/Def defect: `HangarScreenRenderer.Draw(..., drawPortChrome: false)`). Proof:
  `tools/p1042-screen-proof/` (sub-view fixtures, audit, alloc) and `tools/p1042b-screen-walk/` (real-client
  before/after goldens through the production intro views); tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/P1042bScreenChromeTests.cs`; report:
  `docs/reports/JET_SCREENS_P1042B.md`.

- **In-game screen families + legacy docked shop behind the boundary (P1042c, skin story 8/9 part 3, final)** —
  every remaining non-flight screen now goes through `IScreenSkinRenderer`
  (`Rendering/Skins/IScreenSkinRenderer.cs`): `DrawPanel(in ScreenPanelFrame)` for the panel-style overlays
  (side select, ready check incl. the civ picker / team-name edit / roster, mission briefing, team pane, quick
  chat, key bindings, connection lost), `DrawScoreboard(in ScoreboardFrame)`, `DrawStarmap(in StarmapScreenFrame)`
  and `DrawGameOver(in GameOverScreenFrame)`. `Rendering/Screens/PanelScreenFrames.cs` is the ONE frame builder:
  it reproduces each pre-boundary renderer's arithmetic (fills in draw order + every text run at its resolved
  anchor with its exact classic ink), and `Rendering/Screens/PanelScreenPainter.cs` paints that frame for
  Classic/Modern; Jet plates/brackets/keylines the same boxes. Content stays content: the leaderboard rows
  (`ScoreboardOverlayRenderer`, re-inked through `ScoreboardPalette`, geometry from `ScoreboardLayout.Layout`),
  the starmap map/sector-info text (`StarmapRenderer`, `SectorInfoPaneRenderer.Box`), the game-over tables
  (`GameOverScreenRenderer`) and the legacy docked shop (`DockedScreenRenderer`). Career gains
  `CareerScreenRenderer.TitleFor` + `drawTitle` (Jet fits the title into the band above the tab row — the
  title-vs-tab rule `ScreenAudit.TitleVsTab`, gap 6 px). Proof: `tools/p1042-screen-proof --legacy/--legacy-compare/
  --audit/--pre-title`; tests: `tests/Allegiance.ClientCore.MonoGame.Tests/Skins/P1042cScreenChromeTests.cs`;
  report: `docs/reports/JET_SCREENS_P1042C.md`.

- **Per-message receive containment (P975)** — an inbound message whose body a codec
  rejects is dropped (counted, rate-limited `fmid`+length log, never the payload)
  instead of ending the session; every case lives in one contained dispatch,
  `ConnectionSession.DispatchInboundMessage`, and `ConnectionSession.IsMandatoryFmid`
  is the explicit mandatory list (LOGONACK only). Native: `_Utility/Messages.cpp:947-994`.
  Proofs: `tests/Allegiance.ClientCore.Tests/P975ReceiveContainmentTests.cs`; report
  `docs/reports/CLIENT_ROBUSTNESS_P975.md`.
- **Per-world ship caches (P975)** — every ship-keyed client cache (remote dead
  reckoners, Hermite/remote-timeline histories, re-seed statistics and Game1's radius/side-colour/LOD
  render maps) lives in ONE `ClientWorld.ShipCaches` container, replaced at every
  world boundary (`ResetCore`, `BeginNextMission`, `ClearTeamWorld`), so a retired id
  can never hand interpolation state, a side colour or an LOD tier to the next match.
  Proofs: `tests/Allegiance.ClientCore.Tests/P975WorldBoundaryCacheTests.cs`; report
  `docs/reports/CLIENT_ROBUSTNESS_P975.md`.
- **Autopilot (G key / pod home / cluster goto)** — the native `GotoPlan` law:
  same-sector steering, dodge, docking bays, pod pickup and cross-sector routing
  through warps. Key: `src/Allegiance.ClientCore.Game/Game1.FlightInput.cs`
  (`TryGetAutopilotControls`, `AllWarps`, `TryResolveClusterWaypoint`),
  `Game1.Targeting.cs` (`TryResolveAutopilotGoal`),
  `src/Allegiance.ClientCore.Game/Flight/StarmapGotoRouter.cs`,
  `src/Allegiance.Core/Model/WarpDestinationResolver.cs`. **Routing is
  discovery-gated** exactly like native `FindPath` (`Igc/common.cpp:894-1010`, the
  `pship->CanSee(pwarp)` filter at `:920`/`:975`; `Igc/shipIGC.h:380-390`): since
  P797 a side only receives alephs it has seen (`FedSrv/fsmission.cpp:4181`), so a
  fixture that wants a multi-jump route must seed the map (`ShowMap`). Reports
  P540b/P699; guard test `P859RegressionProofTests`. **P1144 (A-02) adds the
  native auto-ripcord leg**: a cross-sector goto to a friendly station now sends
  the same `FM_C_RIPCORD_REQUEST` the manual ripcord does when
  `bShouldUseRipcord` + `IsSafeToRipcord` hold (native `Igc/shipIGC.cpp:4151-4172`
  in the player's own IGC → `clintlib/clintlib.h:1089-1113`). Shared decision:
  `src/Allegiance.ClientCore/Flight/AutopilotRipcord.cs`; shared cores
  `src/Allegiance.Core/Sim/RipcordAnchor.cs` + `RipcordSafety.cs`; the server's
  `RequestRipcord` remains the authority and the aleph route the fallback.
  Proofs: `P1144AutopilotRipcordTests`, `P1144RipcordAnchorTests`,
  `P1144AutoRipcordLiveTests`; parity SIM-0861. **Disengage (P1143/P1145/P1146):**
  any pilot input dumps a running autopilot — the movement keys'
  `oldButtonsM != buttonsM` comparison, `js.button1..button6`, and native's
  `bThrottleChange`, which `SenseJoystick` returns (`WinTrek.cpp:11015`) into
  `bControlsInUse` (`:8253`, disengage `:8302-8317`). P1146 makes the throttle leg
  an explicit per-frame WRITER set rather than a value compare —
  `FlightInput.ThrottleWriter` / `FlightInput.ThrottleChange` in
  `src/Allegiance.ClientCore.Game/Flight/FlightInput.cs` — because native sets the
  flag unconditionally in each keyboard branch (`:10917-10975`): a preset pressed at
  the value already held, a saturated step and a held `MatchSpeed` still disengage,
  while only the analogue stick's take-over stays an edge (`:10862-10869`). Proofs:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1146AutopilotThrottleWriterTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1143AutopilotParityTests.cs`.
- **Lifepod home / rescue** — ejecting leaves a pod that flies home with the same
  autopilot: target selection (`Game1.ChooseEjectRescueTarget`, native
  `clintlib/appmsg.cpp:230-238` `FindTarget(… c_ttAnyCluster …, c_sabmRescue…)`),
  oxygen budget and docking. P977 adds own+allied targeting, side-independent
  RescueAny probes, current-cluster/warp-bracket ordering and allied bay approach
  (`src/Allegiance.ClientCore.Game/Game1.Eject.cs`, `Game1.FlightInput.cs`; native
  `Igc/common.cpp:269-333,648-729`, `Igc/shipIGC.cpp:732-735`). Proofs:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P977EjectAlliedRescueTests.cs`,
  `P977AlliedEjectLiveTests.cs`; parity `docs/parity/p977-eject-rescue.csv`;
  report `docs/reports/EJECT_RESCUE_TOKEN_LOG_P977.md`. Earlier reports P699/P699c;
  live test `P699HumanPodHomeLiveTests`.
- **Player pod collision lifetime (P955)** — collision damage returns `Killed`
  even after the synchronous server callback swaps the same ship to a live pod.
  `src/Allegiance.Core/Model/Sector.cs` preserves that survivor in asteroid,
  ship and station contacts, retaining sector simulation and mission registration.
  Native: `Igc/shipIGC.cpp:1333-1334`, `FedSrv/FedSrv.CPP:11918-12021`.
  TCP/UDP oxygen and docking proofs:
  `tests/Allegiance.Core.Tests/P955PlayerPodLifetimeTests.cs`; report:
  `docs/reports/PLAYER_POD_GHOST_P955.md`.
- **Lifepod oxygen clock and hangar restore (P996)** — the pod's oxygen deadline
  (`m_timeToDie`) exists only while the pod is in space: `Ship.StationId` clears it on
  every dock and a lifepod-hull launch re-arms a fresh one, so a pod respawned by a pod
  death carries no clock from the previous life. While berthed in a pod hull the client
  restores the player's last real loadout (native `RestoreLoadout`), so the hangar and
  its Launch button use a real ship, never the pod. `src/Allegiance.Core/Sim/Ship.cs`
  (`LifepodTimeToDie`, `ChangeHull`, `StationId`),
  `src/Allegiance.Server/Server.ShipCommands.cs` (`ApplyLoadout`'s lifepod-hull gate),
  `src/Allegiance.ClientCore/State/ClientWorld.cs` (`OwnSavedLoadout`),
  `src/Allegiance.ClientCore.Game/Rendering/ShopModel.cs` (`RestoreSavedLoadout`).
  *Native:* `Igc/shipIGC.cpp:360-363,1408`, `Igc/shipIGC.h:421-459,2473-2491`,
  `clintlib/appmsg.cpp:2022-2027`, `clintlib/clintlib.h:1876-1886`. Parity
  `docs/parity/sim-rules-matrix.csv` (SIM-0859) and two eject/rescue rows in
  `docs/parity/p977-eject-rescue.csv`; tests
  `tests/Allegiance.Core.Tests/P996LifepodRespawnLiveTests.cs`,
  `tests/Allegiance.ClientCore.Tests/P996LifepodSavedLoadoutTests.cs`,
  `tests/Allegiance.ClientCore.Tests/P996BotsLifepodNoOxygenLoopLiveTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P996LifepodHangarRestoreTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P996LifepodHangarRestoreLiveTests.cs`;
  report `docs/reports/LIFEPOD_RESPAWN_P996.md`.
- **Hull-switch carry-over (P1012)** — changing hull in the loadout carries nothing over: native `BuyHull`
  clears the pending parts and rebuilds the ship from custom-loadout slot 0 for the new hull, else the hull's
  default loadout — also when going back to the docked ship's own hull. Picking the pending hull again is a
  no-op. Slot 0 is written by Buy and Default and lives on the client (`ShopCustomLoadouts`, one per client
  process), so it survives undocking. A launcher is bought with what the hull holds (capacity / expendable
  size) and priced at amount × price; the docked ship's value includes its cargo hold.
  `src/Allegiance.ClientCore.Game/Rendering/ShopModel.cs` (`BuyHull`, `ReplaySavedLoadout`,
  `ResolveSavedPart`, `DefaultAmmoFor`, `ValueOf`, `ShopCustomLoadouts`).
  *Native:* `WinTrek/load.cpp:1453-1490,1618-1625,1894-1899`, `clintlib/clintlib.h:1305-1339,1790-1874`,
  `Igc/launchertypeigc.h:130-142`, `Igc/shipIGC.h:396-406`, `FedSrv/FedSrv.CPP:6183-6199`. Parity rows
  "Loadout panel (shop) / …" in `docs/parity/parity-matrix.csv`; tests
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1012HullSwitchCarryOverTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1012HullSwitchMoneyLiveTests.cs`; report
  `docs/reports/HULL_SWITCH_CARRYOVER_P1012.md`.
- **Dead-ship parts die with the ship (P998)** — native `KillShipEvent` rolls one
  treasure per part and then `p->Terminate()`s every one of them (cargo included,
  it is a part with a negative mount) before the eject/restart hull swap, which is
  why `SetBaseHullType` asserts the part list is empty. Port:
  `src/Allegiance.Core/Sim/Ship.cs` (`TerminatePartsOnDeath` — parts, realized
  weapons, cargo, shield charge, then the `SetBaseHullType` ore/ammo/energy/fuel
  resets; wire-silent), called for every ROOT death in
  `src/Allegiance.Server/Server.Combat.cs` `BroadcastKillShip` right after the
  P411 loot rolls; the client drops its local parts in
  `src/Allegiance.ClientCore/State/ClientWorld.cs` `Apply(Eject)` /
  `Apply(EnterLifepod)` and never lets a parts-less refresh replace
  `OwnSavedLoadout` (P996 restore).
  *Native:* `FedSrv/FedSrv.CPP:11686-11696,11698-11728,11942,12052`,
  `Igc/shipIGC.cpp:1377,1428-1437,1516-1549`, `clintlib/appmsg.cpp:193-201,1973-1981`.
  Parity `docs/parity/sim-rules-matrix.csv` (SIM-0860) and
  `docs/parity/p977-eject-rescue.csv`; tests
  `tests/Allegiance.Core.Tests/P998DeadShipPartsTests.cs`,
  `tests/Allegiance.Core.Tests/P998DeadShipPartsLiveTests.cs`,
  `tests/Allegiance.ClientCore.Tests/P998DeadShipPartsClientTests.cs`; screenshots
  `tools/p998-ui-proof/`; report `docs/reports/DEAD_SHIP_PARTS_P998.md`.
- **Own small-hull effects (P915)** — `src/Allegiance.ClientCore.Game/Rendering/ShipEffectRules.cs`
  scales own external-view damage smoke from real hull length and camera distance,
  and gates afterburner trail/nozzle boost by the owner's mounted loadout (remote
  lifepods excluded). Native: `effect/thinggeo.cpp:699-760`,
  `WinTrek/WinTrek.cpp:7999-8006`. Proof: `tools/p915-smoke-proof/`;
  report `docs/reports/P915_REPORT.md`.
- **Mesh texture row convention (P916)** — native mesh UVs sample file rows
  unchanged, shared by binary and imported-image materials through
  `src/Allegiance.ClientCore.Game/Rendering/NativeStationTexture.cs`.
  `src/Allegiance.ClientCore.Game/Rendering/NativeMaterialParts.cs` adapts legacy
  HD atlas rows at binding (including PBR bitangent handedness); image/decal
  callers retain their explicit legacy reversal. P915's own-pod-only UV variant
  is removed. Native: `engine/modeler.cpp:723-733`,
  `engine/device3d.cpp:2245-2246`, `engine/context.cpp:237-240,659-660`.
  Corpus/export tests: `tests/Allegiance.ClientCore.MonoGame.Tests/P916TextureOrientationTests.cs`,
  `tests/Allegiance.Core.Tests/P916TextureExportTests.cs`; proof:
  `tools/p916-texture-proof/`; report `docs/reports/P916_REPORT.md`.
- **Sector texture preparation (P1097)** — the desktop approach queue resolves native rock
  and planet image namespaces through the renderer. Two bounded workers decode RGBA
  before sliced graphics-thread uploads. Draw finishes an outstanding texture on demand.
  Ownership and limits live in `src/Allegiance.ClientCore.Game/Rendering/SectorTexturePreparation.cs`.
  PNG imports share `src/Allegiance.Core/Data/RgbPng.cs` with the model-authoring tool.
  Replay and first-frame evidence are in `docs/reports/SECTOR_WARMUP_DECODE_P1097.md`.
- **Sector asset warm-up (P862)** — a warp must not load a sector in its transit
  frame. Per-type assets (native rock/station/hull meshes + 2048² native textures,
  the planet poster, the tier's dome) are created lazily by the renderer that
  first draws them, so entering a never-drawn sector (Alderan's 134-rock field)
  used to decode several 8.4 MB RGB565 files, allocate ~240 MB and stall the
  transit frame. The fix resolves them ahead of time under a per-frame time
  budget — the own sector as soon as the mission data is known, and the sector
  behind an aleph once the own ship is on approach (side-wide discovery means the
  client usually knows it, exactly as in the 200v200 showcase) — through the SAME
  loaders the draw path uses, so a warmed asset is resident for the match and a
  second entry loads nothing. Key: `src/Allegiance.ClientCore.Game/Rendering/SectorWarmup.cs`
  (pure queue/planner/budget), `Game1.SectorLoad.cs` (seeding, aleph approach,
  `[sector-warm]` / `[sector-entry]` accounting), `Rendering/AssetLoadLog.cs`
  (`ALLEGIANCE_ASSET_LOG_MS`, the `[asset]` slow-load line); harness
  `scripts/p862-warp-stall.sh` + `scripts/p862-warp-summary.py`
  (`ALLEGIANCE_SECTOR_PREWARM=0` is the A/B baseline). Only the ACTIVE sky tier
  resolves a sector (each tier owns its own planet/dome caches), and the aleph
  destination glimpse no longer prepares a sky it would draw fully transparent.
  Report `docs/reports/P862_REPORT.md`. *Native intent:* the cluster-entry model
  load (`WinTrek`/`Igc` cluster change) — the port does the same work earlier.
- **HD map streaming and pre-warm (PW1)** — the client never uploads a whole compressed HD
  set in one frame. A draw that needs maps queues a job in
  `src/Allegiance.ClientCore.Game/Rendering/HdMaterialRenderer.Streaming.cs`; block-row slices
  (`src/Allegiance.ClientCore.Game/Rendering/HdUploadScheduler.cs`,
  `src/Allegiance.ClientCore.Game/Rendering/HdMapStream.cs`) run under the sector warm-up's frame
  budget (2 ms flying, 12 ms otherwise), and GL samples the finished low mips meanwhile. At
  match start `src/Allegiance.ClientCore.Game/Rendering/HdPrewarm.cs` lists the hulls and
  stations each civilization can reach in the tech tree and fits them into three quarters of the
  512 MiB budget. `src/Allegiance.ClientCore.Game/Game1.HdPrewarm.cs` drives both; replays and
  offscreen captures keep whole uploads. Log: `[hd] prewarm`, `[hd] uploads`. Report
  `docs/reports/HD_PREWARM_PW1.md`.
- **Sky draw state and lifetime (P1098)** — each painter owns its device-local
  effect in `src/Allegiance.ClientCore.Game/Rendering/SkyEffect.cs`; planets,
  moons and distant objects reuse the quad in `src/Allegiance.ClientCore.Game/Rendering/SkyBillboard.cs`.
  The destination postcard cache releases its targets on device reset. Game1 unloads
  the cache, sky tiers and fallback starfields before shared graphics dependencies.
  Measurements and pixel controls are in `docs/reports/SKY_LIFETIME_REUSE_P1098.md`.
- **Native aleph bomb swell and visual flags (P1123)** — the server-deadline
  countdown in `src/Allegiance.ClientCore/State/ClientWorld.WarpBomb.cs` feeds both
  mouths through `src/Allegiance.ClientCore.Game/Rendering/WarpBombVisual.cs` and
  the exact native curve in `src/Allegiance.ClientCore.Game/Rendering/WarpVortex.cs`
  (native `effect/alephgeo.cpp:68-72,157-186`, `Igc/warpIGC.h:143-161`).
  `src/Allegiance.ClientCore.Game/Rendering/AlephVisuals.cs` shares transit dispatch
  between desktop/browser; `aleph.glimpse`, `aleph.transitSwell`, `aleph.bombPulse`
  in `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs` all default OFF.
  Native transits animate no aleph. Compatibility `--aleph-glimpse` overrides the
  profile and `--visuals` for the session. Report:
  `docs/reports/ALEPH_NATIVE_AND_FLAGS_P1123.md`.
- **Procedural sky (SK1)** — the fourth sky tier, `--sky procedural` or the **Sky** row on the Visuals page; the
  default since SK3F. It belongs to the look of the whole game: the original look has the original sky (WL1). A sky is a function of direction, computed once per sector on a background thread from the map's data alone and drawn
  as six bordered pictures plus separate stars. It uses no art, and with it on the three older tiers, their planets, moons and
  galaxies and the old star shells are not created.
  - `src/Allegiance.ClientCore.Game/Rendering/Sky/SectorLook.cs`: **sector look**, the one description of how a sector looks
    (sun direction and colour, cloud colours, brightness, family). SU1, SK2 and SK3B read it.
  - `src/Allegiance.ClientCore.Game/Rendering/Sky/SkyField.cs`: the clouds in three **sky families** (emission, wisps, dust).
    `SkyNoise.cs` and `SkyMath.cs` keep the arithmetic the same on every processor.
    The **veil** (SK4, `Veil`) is faint, even gas behind the cloud, all around. Report: `docs/reports/SKY_VEIL_SK4.md`.
  - `src/Allegiance.ClientCore.Game/Rendering/Sky/ProceduralSky.cs`: the finished sky, its stars, **SkyLight** (average light per
    direction, without the sun; `SkyLight.cs`) and **SkyLimits** (the **readability budget**; `SkyLimits.cs`).
  - `src/Allegiance.ClientCore.Game/Rendering/Sky/ProceduralSkyRenderer.cs`: worker, upload in slices, cross-fade and the draw
    slots `SunDisc`, `Planet`, `SunGlow`. `src/Allegiance.ClientCore.Game/Game1.Sky.cs`: which tier exists, live switching, dust tint.
  - Grain at the output, the only place that adds any: `src/Allegiance.ClientCore.Game/Shaders/TonemapGrain.fx`.
  - Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/ProceduralSkyTests.cs`. Measuring and captures (`measure`, `four`,
    `views`, `turn`, `battle`, `check`, `cost`, and SK4's `six`, `away`, `dark`): `tools/sk1-sky-proof/Program.cs`. Report: `docs/reports/PROCEDURAL_SKY_SK1.md`.
- **Aleph looks (AL1)** — `visuals.aleph.look`: `a` deep well (default since AL2), `classic` (the picture of native's funnel), `b` spiral,
  `c` bent space; Alt+Y switches in flight. Shapes, palette and flow: `src/Allegiance.ClientCore.Game/Rendering/AlephLook.cs`;
  shader form: `src/Allegiance.ClientCore.Game/Rendering/AlephLookRenderer.cs` with `src/Allegiance.ClientCore.Game/Shaders/AlephLook.fx`;
  *simple form* (Low effects, browser, no shader): `src/Allegiance.ClientCore.Game/Rendering/AlephLookSimple.cs`; the *sky cube* that look C
  bends: `src/Allegiance.ClientCore.Game/Rendering/AlephSkyCube.cs`; draw order: `src/Allegiance.ClientCore.Game/Game1.AlephLook.cs`.
  The *entrance* is the disc that takes a ship through: 0.4 of the drawn rim, where every look's wall crosses the aleph's plane
  (native `Igc/modelIGC.cpp:127-130`). Star and bomb countdown are the classic ones (`effect/alephgeo.cpp:157-208`).
  Beyond 1,000 units the well's light is held near classic's average (`AlephLookRenderer.Light`). A *named default*
  (`VisualFlag.DefaultChoice`) is not written to the profile until the player chooses. What compares with native asks for `aleph.look=classic`.
  Proof: `tools/al1-aleph-proof/Program.cs`. Reports `docs/reports/ALEPH_LOOK_AL1.md`, `docs/reports/ALEPH_DEFAULT_AL2.md`.
- **Shot looks (FX4)** — `visuals.shots.look`: `classic` (native's own pictures), `a` electric (default since 2026-12-24), `b` plasma; Alt+O switches in flight.
  *Streak*, *ring* and *ball* are the three forms; colours and size are read from each type's native picture at first sight:
  `src/Allegiance.ClientCore.Game/Rendering/ShotLook.cs`. Batched drawing: `src/Allegiance.ClientCore.Game/Rendering/ShotLookRenderer.cs` with
  `src/Allegiance.ClientCore.Game/Shaders/ShotLook.fx`; key, cache of styles and muzzle flash: `src/Allegiance.ClientCore.Game/Game1.ShotLooks.cs`.
  A *repair ring* (Nanite) is a ring of three turning pieces without a heart. Desktop only. Native: `Igc/projectileIGC.cpp:50-80`.
  Proof, cost and rules: `tools/fx4-shot-proof/Program.cs`. Report `docs/reports/SHOT_LOOKS_FX4.md`.
- **Laser cannon looks (FX5)** — `visuals.laserCannon.look`: `standard` (follows the shot looks), `a` electric (default), `b` dense plasma. No key.
  Only the four types with the native models `dn_ptlascan1` and `dn_ptlascan2` (Lsr Can 1 and 2, Mini-LC 1 and 2). A fourth form of the
  shot looks, the *cannon bolt*: it covers the drawn model from the shot's position to its front end. The *burning part* is the bright
  share of that length: all of it on a cannon, 60 % on a Mini-LC. Sizes and fall-off: `src/Allegiance.ClientCore.Game/Rendering/ShotLook.cs`;
  drawing in `src/Allegiance.ClientCore.Game/Rendering/ShotLookRenderer.cs`. Native: `Igc/projectileIGC.cpp:50-56`. Report `docs/reports/LASER_CANNON_FX5.md`.
- **Booster exhaust looks (BP1)** — `visuals.booster.look`: `standard` (one fire and smoke pair behind the hull's centre, P358),
  `classic` (native, exact), `a` *jet* (default), `b` *blaze*. No key. Numbers: `src/Allegiance.ClientCore.Game/Rendering/BoosterLook.cs`; drawing order:
  `src/Allegiance.ClientCore.Game/Game1.BoosterLook.cs`. An *exhaust port* is a place where exhaust leaves the drawn model, measured from its
  "thrust", "smoke" and "rocket" frames: `src/Allegiance.ClientCore.Game/Rendering/ShipExhaust.cs`. A *puff* is one cloud of the smoke, thrown out on a fixed beat;
  a *trail* is one ship's memory of its puffs: `src/Allegiance.ClientCore.Game/Rendering/BoosterPlumes.cs`. The *kick* is the first 0.6 s after lighting.
  *Shock diamonds* are the bright knots in a jet. Batched drawing: `src/Allegiance.ClientCore.Game/Rendering/BoosterPlumeRenderer.cs` with
  `src/Allegiance.ClientCore.Game/Shaders/BoosterPlume.fx`. Native's own pool: `src/Allegiance.ClientCore.Game/Rendering/BoosterClassicParticles.cs`, after
  `effect/thinggeo.cpp:758-917`. Desktop only. Proof, cost and rules: `tools/bp1-booster-proof/Program.cs`. Report `docs/reports/BOOSTER_EXHAUST_BP1.md`.
- **Native decal size (CS1)** — how far a flat picture reaches from its middle: a *round decal* `radius / √2` to each side, a *beam*
  `radius` along its flight and `width × radius` across. One place for shots, chaff and the flag:
  `src/Allegiance.ClientCore.Game/Rendering/NativeDecalSize.cs`. Native: `WinTrek/trekigc.cpp:1707-1716`, `engine/context.cpp:211-224,2322-2336`.
- **Chaff look (CS1)** — `visuals.chaff.look`: `classic` (native, default), `a` *foil glints*, small bright flakes that tumble and fade:
  `src/Allegiance.ClientCore.Game/Rendering/ChaffGlints.cs`. Desktop only. Report `docs/reports/SIZES_AND_SOUNDS_CS1.md`.
- **Construction hum (CS1)** — the sound around a station being built, from the build effect's start to its end:
  `src/Allegiance.ClientCore.Game/Audio/ConstructionSoundPlanner.cs`. Native `buildSound`, `WinTrek/trekigc.cpp:1440-1442`.
- **Lost drone voice (CS1)** — what is said when a drone of the own side is destroyed:
  `src/Allegiance.ClientCore.Game/Audio/DroneLostSoundMap.cs`. Native: `clintlib/appmsg.cpp:2857-2897`.
- **Model lights (NL1)** — the blinking lights in the `lights` data of a native ship, probe or station model (native `LightsGeo`,
  `effect/efapp.cpp:99-235`). Place, size, colour, rhythm and the 32-pixel cutoff: `src/Allegiance.ClientCore.Game/Rendering/NativeStationLights.cs`,
  called for all three through `NativeScene.AppendModelLights`. All flash in step: 0.15 s in every 1.25 s. A remodel wears its native
  hull's lights; only a *stand-in* has the three invented ones. Option `visuals.modelLights.look`: `classic`, `a` small lamps (default),
  `b` cinematic. A *lamp* is one light in A or B, its *hull light* what it throws on the model behind it, its *afterglow* the short
  fade after a flash: `src/Allegiance.ClientCore.Game/Rendering/ModelLamp.cs`, drawn by
  `src/Allegiance.ClientCore.Game/Rendering/ModelLampRenderer.cs` with `src/Allegiance.ClientCore.Game/Shaders/ModelLamp.fx`; draw order:
  `src/Allegiance.ClientCore.Game/Game1.ModelLights.cs`. Smoke of a damaged probe: `src/Allegiance.ClientCore.Game/Rendering/ProbeDamageSmoke.cs`.
  Proof: `tools/nl1-lights-proof/Program.cs`. Report `docs/reports/MODEL_LIGHTS_NL1.md`.
- **Sector map marks (SM1)** — ships per team, ripcord targets, teleport targets, build sites and orders on the small and the expanded
  sector map, by native's rules (`WinTrek/sectormap.cpp:51-76,835-1033,1101-1265`). `src/Allegiance.ClientCore.Game/Rendering/SectorMapMarks.cs`
  finds them five times a second; `Rendering/SectorMapMarkPainter.cs` draws them in the look `visuals.sectorMap.look`
  (`classic`, `a`); `Rendering/SectorMapLook.cs` has the looks and the team colours, `Rendering/SectorMapShapes.cs` the drawn shapes,
  `src/Allegiance.ClientCore.Game/Game1.SectorMap.cs` what the game hands in. Also in the browser. Proof:
  `tools/sm1-sector-map-proof/Program.cs`. Report `docs/reports/SECTOR_MAP_SM1.md`.
- **Current sighting (SM1)** — `ShipEntity.StatusIsCurrent` and `LastSeenSectorId`: native's `StatusIsCurrent()` and `LastSeenSector()`
  (`clintlib/clintlib.h:432-437`). The last status says where the ship is and was not withdrawn; the own scanner does not matter.
  `ShipEntity.Seen` is the wider question, which includes the scanner.
- **Faction art (FA1)** — the faction's own picture behind the loadout and the team lobby; `visuals.factionArt.look`: `off`, `classic`, `a`
  (default), `b`. Which team has which picture, after `WinTrek/load.cpp:845-858` and `WinTrek/teamscreen.cpp:2479-2491`:
  `src/Allegiance.ClientCore.Game/Rendering/FactionArt.cs`. The *wall* is the metal plate all lobby pictures share (`defaultwatermarkbmp`), the
  *emblem* what a faction's picture adds to it: `src/Allegiance.ClientCore.Game/Rendering/FactionArtPictures.cs` divides one by the other.
  Drawing and upload: `src/Allegiance.ClientCore.Game/Rendering/FactionArtRenderer.cs`; the game's side:
  `src/Allegiance.ClientCore.Game/Game1.FactionArt.cs`. Desktop only. Proof: `tools/fa1-faction-art-proof/Program.cs`. Report `docs/reports/FACTION_ART_FA1.md`.
- **Pre-lock (PF1)** — the target flower in a neutral colour with "IN RANGE": no lock yet, but a missile fired now would reach the
  target, because it keeps its ship's speed. Port addition, `visuals.hud.preLock`, picture only. How far a missile gets:
  `src/Allegiance.Core/Sim/MissileReach.cs`; when it is shown, its margin and its tone: `src/Allegiance.ClientCore/State/MissilePreLock.cs`;
  what it reads from the world: `src/Allegiance.ClientCore.Game/Game1.PreLock.cs`. Report: `docs/reports/PRE_LOCK_PF1.md`.
- **Launch view (LV1)** — the camera outside the ship in the first seconds after a launch (native `OverrideCamera`, `WinTrek/trekigc.cpp:2917-2925`).
  Option `visuals.launchView`: `off`, `classic` (native), `a` *orbit* (default since 2026-12-25), `b` *fly-by*. The *shot* is its 3 s outside, the *way home* the glide into
  the player's own view (1 s, 2 s to the chase view), *taking over* what ends the shot early in A and B. Camera path:
  `src/Allegiance.ClientCore.Game/Rendering/LaunchView.cs`; when it starts and ends and which keys wait: `src/Allegiance.ClientCore.Game/Game1.LaunchView.cs`.
  *Camera walls* are the stations, rocks and the carrier it must not enter: `src/Allegiance.ClientCore/Flight/CameraWalls.cs`. Not in the browser.
  Proof: `tools/lv1-launch-proof/Program.cs`. Report `docs/reports/LAUNCH_VIEW_LV1.md`.
- **Important contact (RD1)** — a radar contact that every radar mode keeps, with icon and label: the target, the accepted or queued order's target, who
  damaged you in the last 40 s, a carrier of a flag or an artifact, a flag lying in space (native `maskBrackets`, `WinTrek/radarimage.cpp:704-711`).
  The rule: `src/Allegiance.ClientCore.Game/Rendering/RadarImportance.cs`; the reasons are gathered in `src/Allegiance.ClientCore.Game/Game1.RadarRoster.cs`.
  A *stand-in* is what gets the mark for an order: the ship a gunner sits in, or the first aleph on the way to another sector
  (`src/Allegiance.ClientCore.Game/Rendering/FlightRenderSnapshot.cs`). The *order arrow*: `src/Allegiance.ClientCore.Game/Game1.OrderArrows.cs`.
  Proof: `tests/_shared/RD1RadarImportanceTests.cs`, `tools/rd1-radar-proof/Program.cs`. Report `docs/reports/RADAR_IMPORTANT_RD1.md`.
- **Effect looks (FX3)** — `visuals.shieldHits.look` (Alt+H) and `visuals.miningBeam.look` (Alt+D): `classic`, `a` (default since 2026-12-24), `b`. Names and
  choices: `src/Allegiance.ClientCore.Game/Rendering/EffectLooks.cs`; keys and draw order: `src/Allegiance.ClientCore.Game/Game1.EffectLooks.cs`.
  Which hits and which beams there are is decided before, by the pools of the classic effects. A shield *patch* lies on the ellipsoid of
  the classic lens: `src/Allegiance.ClientCore.Game/Rendering/ShieldHitRenderer.cs` with
  `src/Allegiance.ClientCore.Game/Shaders/ShieldHit.fx`. The beam's quads, width rule and thrown-out sparks and dust:
  `src/Allegiance.ClientCore.Game/Rendering/MiningBeam.cs`, drawn by `src/Allegiance.ClientCore.Game/Rendering/MiningBeamRenderer.cs`.
  The *contact* is where the line first enters the drawn rock (`src/Allegiance.ClientCore.Game/Rendering/RayMesh.cs`); the beam
  leaves the hull at the *drawn nose* (`src/Allegiance.ClientCore.Game/Rendering/ShipNose.cs`), not native's quarter of the length ahead of the
  middle (`WinTrek/trekigc.cpp:2272-2276`). Low effects: classic hits, simple beam. Browser: classic only.
  Proof: `tools/ng2-shield-flares-proof/LookStage.cs`, `tools/ng2-shield-flares-proof/LooksCheck.cs`. Report `docs/reports/EFFECT_LOOKS_FX3.md`.
- **Hull hit looks (HH1)** — `visuals.hullHits.look`: `classic` (default, native's flash and two bits, `effect/thinggeo.cpp:1324-1345`) and `a`.
  Names and numbers: `src/Allegiance.ClientCore.Game/Rendering/HullHitLook.cs`. A *spot* is a place on a hull that was hit: it stores a
  *hull patch*, a small height map of the drawn model in the ship's own axes (`src/Allegiance.ClientCore.Game/Rendering/HullPatch.cs`),
  so that light and arcs follow the ship. What is alive: `src/Allegiance.ClientCore.Game/Rendering/HullHitBursts.cs`; the quads:
  `src/Allegiance.ClientCore.Game/Rendering/HullHitQuads.cs`; which hull a hit belongs to and how strong it was:
  `src/Allegiance.ClientCore.Game/Game1.HullHitLook.cs`. Low effects: sparks alone. Browser, Android and rocks: classic.
  Proof: `tools/hh1-hull-hits-proof/Program.cs`. Report `docs/reports/HULL_HITS_HH1.md`.
- **New sun (SU1)** — `visuals.space.sun`, default OFF, for the procedural and the black sky. Replaces SK1's simple sun and, on the
  black sky, the native flare (native `effect/efimage.cpp:600-613,704-749`). Drawing only.
  - `src/Allegiance.ClientCore.Game/Rendering/Sky/SunLook.cs`: **sun look** (kind, size and glow, from the sector look alone), its
    fall-off (`SunProfile`) and the fairness limits (`SunLimits`).
  - `src/Allegiance.ClientCore.Game/Rendering/Sky/SunRenderer.cs`: core, halo and wide glow in the sky, the **veil** (the part of
    the glow over the scene) and the **mark shade** (a soft dark spot under a HUD mark on the burnt-out core).
  - `src/Allegiance.ClientCore.Game/Rendering/Sky/SunOcclusion.cs`: the **sun test**: silhouettes of what is in front in a 32x32
    picture, averaged to one texel on the graphics card and never read back. Cloaked ships do not count.
  - `src/Allegiance.ClientCore.Game/Rendering/Sky/SunRim.cs`: the **sun rim** on HD-lit hulls near the sun's direction; shader
    `src/Allegiance.ClientCore.Game/Shaders/NativePbrSun.fx`, made by `tools/su1-rim-shader/derive.py`.
  - `src/Allegiance.ClientCore.Game/Game1.Sun.cs`: frame hooks, and **Sun glare** (off, low, normal), saved in the graphics settings.
  - Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/SunTests.cs`. Captures, contrast, cost and the check on a graphics card:
    `tools/sk1-sky-proof/Sun.cs` (`sun ...`). Report: `docs/reports/SUN_SU1.md`.
- **Sky light (SK2)** — `visuals.space.skyLight`, default OFF; acts only with the procedural sky and HD lighting. Drawing only.
  - `src/Allegiance.ClientCore.Game/Rendering/Sky/HullLight.cs`: **hull light**, from the sector look's `SkyLight`: tinted ambient,
    a soft light from the sky's brightest side (`SkyFill` in `src/Allegiance.Core/Rendering/SectorLighting.cs`) and native's second light
    in the sky's colour instead of constant blue (native `Igc/clusterIGC.h:321-334`). The key light stays native's.
  - Both ways of drawing a model take it: HD maps through `src/Allegiance.ClientCore.Game/Shaders/NativePbrSky.fx` (with the reflection
    on metal; made by `tools/sk2-sky-shader/derive.py`), all others as BasicEffect's third light
    (`src/Allegiance.ClientCore.Game/Rendering/SectorLightingEffect.cs`).
  - `src/Allegiance.ClientCore.Game/Game1.SkyLight.cs`: when it is on, and its fade-in. Hangar, target pane, cabin and particles
    keep the plain sector light.
  - Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/HullLightTests.cs`. Captures, contrast, cost and the check on a graphics card:
    `tools/sk1-sky-proof/SkyLit.cs` (`light ...`). Report: `docs/reports/SKY_LIGHT_SK2.md`.
  - TF9: `tests/Allegiance.ClientCore.MonoGame.Tests/ShippedSkyCache.cs` computes each shipped sector's small sky once
    (64 a side, up to 4 threads) and shares it between the SU1 and SK2 sector tests; the quick set (every sky family plus
    the most extreme sectors) runs in the fast tier, the full 38-sector sweep in the Live tier.
- **Planets (SK3B)** — `visuals.space.planets`, default OFF; acts only with the procedural sky. Drawing only. Native draws an unlit square
  that faces the camera (`Igc/clusterIGC.cpp:45-58`, `effect/efimage.cpp:515-565`).
  - `src/Allegiance.ClientCore.Game/Rendering/Sky/PlanetLook.cs`: **planet look** (world, direction, size), part of the sector look; the
    table from native's planet pictures to the painted **worlds** (Ember, Tempest, Haven, and since SK3D Rust and Shatter; `Older` is the
    world of SK3B for a pack without the new two), the size factor per sector, and the
    numbers of each world's air, clouds and glow, with its **dim** (brightness of the whole planet, within `SkyLimits`).
  - **Planet pack**: private art, folder `planets/` in the remodel pack, made by `tools/planet-pack/make_pack.py`, read and checked by
    `src/Allegiance.ClientCore.Game/Rendering/Sky/PlanetPack.cs`. Without it the client draws the map's own picture (`PlanetPoster`).
  - `src/Allegiance.ClientCore.Game/Rendering/Sky/PlanetRenderer.cs`: loads the present sector's world in slices, frees the last one,
    draws one quad with `src/Allegiance.ClientCore.Game/Shaders/Planet.fx` (made by `tools/planet-shader/derive.py`). Cube maps reach
    the card through `src/Allegiance.ClientCore.Game/Rendering/HdCompressedUpload.Cube.cs`.
  - `src/Allegiance.ClientCore.Game/Game1.Planet.cs`: frame hook, fallback, and how much of the sun the planet leaves uncovered
    (`SkyDraw.SunSeen`), which the glow, the veil and the rims follow.
  - Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/PlanetTests.cs`. Captures, contrast, cost and the checks on a graphics card:
    `tools/sk1-sky-proof/Planet.cs` (`planet ...`). Report: `docs/reports/PLANETS_SK3B.md`.
  - **Shatter (SK3D)**, the world without air: `src/Allegiance.ClientCore.Game/Rendering/Sky/ShatterRenderer.cs` draws the far part of its
    **ring**, the globe, the near part; `src/Allegiance.ClientCore.Game/Rendering/Sky/ShatterMesh.cs` makes a globe that lies on the height
    map; shader `src/Allegiance.ClientCore.Game/Shaders/PlanetShatter.fx`. **Rust (SK3D)** is `Planet.fx` built with `RUST`
    (`src/Allegiance.ClientCore.Game/Shaders/PlanetRust.fx`). `tools/sk1-sky-proof/PlanetSame.cs`: checksums of the first three worlds.
    Report: `docs/reports/PLANETS_SK3D.md`.
- **Aleph destination glimpse (P576-B/P585/P862b/P1123)** — the opt-in (default OFF
  under `aleph.glimpse` since P1123) view of an aleph's DESTINATION sector sky composited inside its funnel
  (`Rendering/AlephGlimpseRenderer.cs` + the `WarpPulseController` transit pulse
  and lens flare). Two rules matter: (1) the destination is resolved from the
  warp's PARTNER warp (`WarpDestinationResolver`, native `warpIGC.h:129-141`) —
  `DataWarpIGC.DestinationId` is a WARP id, never a sector id, and feeding it into
  the cluster table (the pre-P862b code) resolves nothing on a map whose id spaces
  do not overlap, so the glimpse silently drew nothing; (2) the destination sky is
  rendered through the SAME sky-tier renderer the current sector uses
  (`Game1.ActiveSkyTier`), so its art is shared — the sector you just left is
  already resident, and preparing its glimpse costs one 256² pass, no decode. The
  sector warm-up (`SectorWarmupPlanner.GlimpseSky`) does that pass during the aleph
  approach, because on arrival the glimpse looks BACK at the sector just left.
  The flare's occlusion test compares against the P547 linear-depth target one frame late
  (`Rendering/FlareOcclusion.cs`, `ALLEGIANCE_FLARE_OCCLUSION=async|deferred|blocking|off`).
  **Async (FO1, default)** does it on the GPU with polled occlusion queries
  (`Rendering/FlareDepthQueries.cs`) and never waits; any single call over 20 ms turns the
  test off for the session. Real-GL proof: `tools/fo1-flare-occlusion-proof/Program.cs`.
  Reports `docs/reports/P862B_REPORT.md`, `docs/reports/FLARE_OCCLUSION_ASYNC_FO1.md`.
- **Flight prediction / dead reckoning** — `src/Allegiance.ClientCore/Flight/`
  (`KinematicsDeadReckoner` etc.), reports `P447*/P448*`.
- **Server clock (SC1)** — other ships are flown forward from the moment the *server* took their pose, not from its
  arrival (native `Igc/shipIGC.cpp:3104-3137`). `src/Allegiance.ClientCore/Flight/OwnShipServerClock.cs` is the
  session's one clock: server stamp plus half the *round trip*, native's weights (`clintlib/appmsg.cpp:393-441`);
  *measured* means an echo of our own PING has set it. `src/Allegiance.ClientCore/Flight/ServerTickClock.cs` gives the
  time of a server *tick*, because this port stamps poses with the tick number. *When true* is
  `ShipDeadReckoner.ArrivalTime` (client simulation time), *when it came* is `ShipEntity.LatestArrivalTime` (staleness).
  Tests `tests/Allegiance.ClientCore.Tests/SC1ServerClockTests.cs`; report `docs/reports/SERVER_CLOCK_SC1.md`.
- **Own-ship pose authority (P890)** — `src/Allegiance.ClientCore/Flight/OwnShipSimulator.cs`
  supplies the camera and timed client poses; `src/Allegiance.Server/Server.Dispatch.cs`
  validates those poses and retains their replayed turn rates. Time-zero commands
  explicitly select server-flown scripted pilots; local training alone permits its
  native authored origin. Native: `Igc/shipIGC.cpp:3074-3082,3139-3187`,
  `training/trainingmission.cpp:134-139`. Loopback firing/turning evidence:
  `tests/Allegiance.ClientCore.Tests/P890OwnAimLoopbackTests.cs`; report:
  `docs/reports/P890_REPORT.md`.
- **Station damage smoke (SS1)** — a damaged station vents the same continuous
  smoke stream ships do: `CstationIGC::ReceiveDamage` calls
  `GetThingSite()->AddDamage(position2 - position1, m_hullFraction)` while the hull is
  above 0 (`Igc/stationIGC.cpp:184-196`), and repair closes the vents through
  `RemoveDamage` (`stationIGC.cpp:149-153`, `effect/thinggeo.cpp:1384-1395`). The
  port derives the vent count from the drawn station's live hull fraction with the
  same table as ships (`Flight/DamageDebrisTracker.cs`), keyed per drawn station by
  `src/Allegiance.ClientCore.Game/Rendering/StationDamageSmoke.cs`
  (`StationDamageVents`: the level table plus the capture latch — native
  `CaptureStation` sets the hull with `SetFraction(GetFraction()*0.5f)`,
  `FedSrv/fsship.cpp:582`, `Igc/stationIGC.h:295-299`, and never opens vents);
  `Game1.Rendering.cs` (`PrepareSceneGeometry` / the damage-debris emit block) emits
  them through the SAME `Rendering/DamageDebrisParticles.cs` pool and renderer as
  ships, so Native/Enhanced/Volumetric tiers and both HUD styles show it, and the
  emitter never depends on the station's art (`Rendering/StationSceneGather.cs`
  carries the station id, HD pack or procedural fallback alike). Vents sit just
  outside the rendered radius and the puff size/ejection scale with it
  (`StationDamageSmoke.SizeScale`), since native never scales (constant 1.5-2.5 puff,
  `thinggeo.cpp:739`; `m_sizeSmoke` is thrust-only). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/SS1StationDamageSmokeTests.cs`; proof:
  `tools/ss1-station-smoke-proof/Program.cs`; report `docs/reports/STATION_DAMAGE_SMOKE_SS1.md`.
- **Cockpit interior (MA027)** — flag `visuals.cockpit-interior`, default off, no native equivalent (native hides the own
  hull in the internal view and draws nothing: `WinTrek/WinTrek.cpp:7297-7300`). A plain cabin drawn after the scene and
  before the HUD by `src/Allegiance.ClientCore.Game/Game1.CockpitInterior.cs`; geometry
  `src/Allegiance.ClientCore.Game/Rendering/CockpitInteriorMesh.cs`, drawing
  `src/Allegiance.ClientCore.Game/Rendering/CockpitInteriorRenderer.cs` (desktop only). A *footprint* is the screen area of
  one drawn object or HUD mark; its *core* has no cabin at all and its *ring* fades back in:
  `src/Allegiance.ClientCore.Game/Rendering/CockpitFootprints.cs`. *HUD zones* are the places kept free at all times:
  `src/Allegiance.ClientCore.Game/Rendering/CockpitHudZones.cs`. The *gate* names why a frame has a cabin or not:
  `src/Allegiance.ClientCore.Game/Rendering/CockpitInteriorGate.cs`. **A new scene object or HUD element must be added to
  `ProtectScene` or `ProtectHud`** unless it is already in one of the lists or in `HudTextLayout`. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/MA027CockpitInteriorTests.cs`; pixel comparison, captures and cost:
  `tools/ma027-cockpit-proof/Program.cs`; report: `docs/reports/COCKPIT_INTERIOR_MA027.md`.
- **Cockpit display (MA028)** — flag `visuals.cockpit-displays`, default off, only while the cabin above is drawn. One
  panel on the console with a copy of the six gauges and the active weapon. *Content* (what it says, from the HUD's own
  `HudModel.Shown` and `HudModel.Gauge`): `src/Allegiance.ClientCore.Game/Rendering/CockpitDisplayContent.cs`. *Panel*
  (where it stands, and when it is *readable*: digits of 11 pixels or more and no HUD zone across it; otherwise a *plain
  panel* without text): `src/Allegiance.ClientCore.Game/Rendering/CockpitDisplayPanel.cs`. The image, one 512x256 target
  drawn before the scene, on a change, at most 15 times a second:
  `src/Allegiance.ClientCore.Game/Rendering/CockpitDisplay.cs` (desktop only). **A changed gauge rule goes into
  `HudModel.Gauge`**, so that HUD and display stay equal. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/MA028CockpitDisplayTests.cs`; checks in the real game:
  `tools/ma027-cockpit-proof/Display.cs`; report: `docs/reports/COCKPIT_DISPLAY_MA028.md`.
- **Damage wear (DW1)** — remodelled hulls show their damage: panel seams, then worn edges, then
  *molten* cracks at the ninth smoke vent. Flags `visuals.ships.damageWear` and
  `visuals.stations.damageWear`, default off; a presentation addition, since native hulls never
  change. The driver is the smoke's own vent count (`effect/thinggeo.cpp:1358-1395`), eased 0.3 s
  per vent by `src/Allegiance.ClientCore.Game/Rendering/HullWear.cs`; a cloaked hull shows none.
  *Damage masks* live in the HD pack's alpha channels (basecolor = edge wear, emission = seams) of
  materials whose manifest entry says `damageAlpha` (`src/Allegiance.Core/HdPack.cs`). Only the
  worn techniques of `src/Allegiance.ClientCore.Game/Shaders/NativePbr.fx` read them;
  `src/Allegiance.ClientCore.Game/Rendering/HdCompressedUpload.cs` makes the unlit colour map read
  alpha 1, so Classic HD never takes a mask for opacity. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/DW1HullWearTests.cs`; captures and GL check:
  `tools/dw1-wear-proof/Program.cs`; test pack: `tools/dw1-wear-proof/make_pack.py`; report:
  `docs/reports/DAMAGE_WEAR_DW1.md`.
- **Ship look / remodel pack (MA-019)** — a *look* is the art a ship is drawn with: classic or
  remodelled. The *remodel pack* is an optional folder (`ALLEGIANCE_REMODEL_PACK_PATH`,
  `src/Allegiance.Core/ExternalPaths.cs`) with replacement `.mdl` models and textures, plus an HD
  pack for them in `hd/`. `src/Allegiance.ClientCore.Game/Assets/LookAssetSource.cs` lets a look
  replace models and textures only; collision hulls, cores, scale, mounts and engine positions are
  always the classic ones. Caches are keyed by look and name
  (`src/Allegiance.ClientCore.Game/Rendering/LookKey.cs`) in
  `src/Allegiance.ClientCore.Game/Rendering/NativeShipRenderer.cs`, so both looks stay loaded; a
  ship with no usable remodel stays classic, with one log line. HD maps come from the look's own
  pack (`src/Allegiance.ClientCore.Game/Rendering/HdPackSource.cs`). The Hull Inspector
  shows both; matches switch with MA-020 (next entry); rocks: AS2, below. A presentation addition: native also takes art from several folders
  (`Mods/*` first), but fixes them at start and caches a model by name only
  (`WinTrek/WinTrek.cpp:2755-2784`, `engine/modeler.cpp:2590-2598`), so one look at a time. Native mods cannot move collision either
  (`_Utility/HitTest.cpp:671`, `_Utility/Utility.cpp:105-128`). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/MA019ShipLookTests.cs`; GL check, captures and
  measurements: `tools/ma019-look-proof/Program.cs`; test pack:
  `tools/ma019-look-proof/make_pack.py`; report: `docs/reports/TWO_ART_SOURCES_MA019.md`.
- **Remodel pack download (RP1)** — the player gets the remodel pack from the menu: the *standard pack* (all models, smaller textures) or the
  *full pack* (largest textures); one replaces the other. A pack is published as Brotli-packed tar *parts* under 2 GiB, a file list and a signed
  *pack manifest* (`remodel-pack-<kind>.json`): `src/Allegiance.Update/Remodel/RemodelPackFormat.cs`, written by
  `src/Allegiance.Update/Remodel/RemodelPackBuilder.cs`, unpacked as a stream by `src/Allegiance.Update/Remodel/RemodelPackArchive.cs`.
  Address and allowed hosts: `src/Allegiance.Update/Remodel/RemodelPackSource.cs`. What lies on the disk (`packs/remodel` beside `player.json`,
  `current.json` names the pack in use): `src/Allegiance.Update/Remodel/RemodelPackStore.cs`. The worker with pause, retry and match pause:
  `src/Allegiance.Update/Remodel/RemodelPackService.cs`. Screen: `src/Allegiance.ClientCore.Game/RemodelPackScreenModel.cs` and
  `src/Allegiance.ClientCore.Game/Game1.RemodelPacks.cs`. `ALLEGIANCE_REMODEL_PACK_PATH` always wins (`src/Allegiance.Core/ExternalPaths.cs`).
  Tool: `tools/remodel-pack/Program.cs`; proof: `tools/rp1-remodel-pack-proof/Program.cs`; tests:
  `tests/Allegiance.Update.Tests/RemodelPackServiceTests.cs`, `tests/Allegiance.ClientCore.MonoGame.Tests/RP1RemodelMenuTests.cs`; report:
  `docs/reports/REMODEL_DOWNLOAD_RP1.md`. Not native: its AutoDownload fetches single changed files (`clintlib/AutoDownload.cpp`).
- **Live look switch (MA-020)** — `Alt+L` (`SwitchShipLook`, only with a remodel pack) or the last row of the graphics
  menu draws every ship in the other look; saved as `ShipLook` in `player.json`, classic when absent. `Look` is what
  the player asked for, the *shown look* what a ship type is drawn with now: it changes over only when model, textures
  and first HD maps are on the GPU (`src/Allegiance.ClientCore.Game/Rendering/NativeShipRenderer.Looks.cs`). Remodels
  are read and prepared on the thread pool and uploaded in slices through the HD map queue
  (`src/Allegiance.ClientCore.Game/Rendering/HdUploadScheduler.cs`); a match preloads the models of all its ships, but
  the HD maps of the active look only (`src/Allegiance.ClientCore.Game/Game1.HdPrewarm.cs`). Game side:
  `src/Allegiance.ClientCore.Game/Game1.ShipLook.cs`. Not native. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/MA020LiveLookTests.cs`; battle comparison, timing, test pack and
  captures: `tools/ma019-look-proof/Program.cs`; report: `docs/reports/LIVE_LOOK_SWITCH_MA020.md`.
- **Look comparison (MA-022)** — the button "Compare looks" on the ship preview of the loadout screen (Loadout V2, only with
  a remodel pack) draws the ship in the pane twice, classic left and remodelled right: one world matrix, one camera, one
  light, the classic model's scale. State and framing, without graphics:
  `src/Allegiance.ClientCore.Game/Rendering/LookComparison.cs`; game side:
  `src/Allegiance.ClientCore.Game/Game1.LookComparison.cs`. Both looks load through the MA-020 queue. It never changes the
  saved look and closes at launch. Not native: its pane shows one model (`WinTrek/load.cpp:860-935`). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/MA022LookComparisonTests.cs`; GL check and captures (`compare-check`,
  `compare`): `tools/ma019-look-proof/Compare.cs`; report: `docs/reports/HANGAR_COMPARE_MA022.md`.
- **Look packs (MA-047)** — a player's own models, textures and sounds: folders in `look-packs` beside `player.json`, each with a
  `pack.json`. `src/Allegiance.ClientCore.Game/LookPacks/LookPack.cs` reads the manifest and refuses any file that is not allowed;
  `src/Allegiance.ClientCore.Game/LookPacks/LookPackCheck.cs` decodes every file on a worker before use;
  `src/Allegiance.ClientCore.Game/LookPacks/LookPackList.cs` holds what is on and in what order (the last one turned on wins; saved as
  `LookPacks`); `src/Allegiance.ClientCore.Game/LookPacks/LookPackSet.cs` is the art source of the active packs, read through MA-019's
  `LookAssetSource`. The game keeps reading the original art. Only `NativeMaterialParts.Draw` and the depth passes ask
  `src/Allegiance.ClientCore.Game/Rendering/LookPackArt.cs` for other buffers, so scale, hardpoints, shields and hits cannot change.
  Sounds: `src/Allegiance.ClientCore.Game/Audio/SoundManager.LookPacks.cs`; panel rows:
  `src/Allegiance.ClientCore.Game/Game1.LookPacks.cs`. Desktop only. Native reads `Mods/*` at start, without a manifest or a list
  (`WinTrek/WinTrek.cpp:2755-2784`). Guide: `docs/LOOK_PACKS.md`; tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/MA047LookPackTests.cs`; GL check, test packs and captures:
  `tools/ma047-pack-proof/Program.cs`; report: `docs/reports/LOOK_PACKS_MA047.md`.
- **Crystal Lance (P1164)** — the crystal race's laser; not native. Flag `visuals.crystalLance`, default off.
  A projectile type whose texture is named `laserstreak` (*Laser streak*,
  `src/Allegiance.Core/Visual/ProjectileVisual.cs`; no stock type uses it) is drawn as one red beam with a
  white-hot core from the firing ship to the server's round. State and the *one-shot press* are in
  `src/Allegiance.ClientCore.Game/Rendering/CrystalLanceBeams.cs`, drawing in
  `src/Allegiance.ClientCore.Game/Rendering/LaserStreakRenderer.cs`, the game's side in
  `src/Allegiance.ClientCore.Game/Game1.CrystalLance.cs`. The press is let go before the weapon fires, because an
  armed native weapon fires once even after the trigger is up (`Igc/weaponIGC.h:103-115`,
  `Igc/weaponIGC.cpp:149`, `:326-327`). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1164CrystalLanceTests.cs`; captures and pixel comparison:
  `tools/p1164-lance-proof/Program.cs`; report: `docs/reports/CRYSTAL_LANCE_LOOK_P1164.md`.
- **Remodelled asteroids (AS2)** — flag `visuals.asteroids.remodel`, default off; its options row only shows when the
  remodel pack has rocks (`bgrnd*.mdl` with `bgrnd*_lod.mdl`). Looks only: native loads a rock's own model and scales it
  to its radius (`Igc/asteroidigc.cpp:32-39`, `effect/thinggeo.cpp:1185-1187`), and position, radius, spin, collision,
  targeting and that scale keep coming from the classic mesh and the world.
  `src/Allegiance.ClientCore.Game/Rendering/RemodelledRocks.cs` loads a rock whole or not at all, in slices in the HD
  upload queue; `src/Allegiance.ClientCore.Game/Rendering/RockDetail.cs` picks the *close*, *distance* or classic mesh
  from its pixels, with a margin; `src/Allegiance.ClientCore.Game/Game1.RockRemodel.cs` joins them to the scene.
  Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/AS2RemodelledRockTests.cs`; GL check, captures, recorded battle
  and cost: `tools/as2-rock-proof/Program.cs`; test pack: `tools/as2-rock-proof/make_pack.py`; report:
  `docs/reports/REMODELLED_ASTEROIDS_AS2.md`.
- **Probe, aleph-bomb and blast-round explosions (NG1)** — always on. A *blast round* is a
  gun projectile with blast power. The client explodes a probe it knows on `PROBE_DESTROYED`
  (`src/Allegiance.ClientCore/State/ClientWorld.cs`; native `Igc/probeigc.cpp:242`). The other
  two are raised once per blast by `RaiseBlastVisual` in `src/Allegiance.Core/Model/Sector.cs`
  (native `Igc/clusterIGC.cpp:407`) and sent as `EXPLOSION_EVENT` 207 from
  `src/Allegiance.Server/Server.Combat.cs`: aleph bombs to sides that have seen the bombed
  aleph, blast rounds to the viewers who were sent the round. Tests:
  `tests/Allegiance.Core.Tests/NG1BlastVisualTests.cs`,
  `tests/Allegiance.ClientCore.Tests/NG1ProbeExplosionTests.cs`; captures:
  `tools/ng1-explosions-proof/Program.cs`; report: `docs/reports/NATIVE_EXPLOSIONS_NG1.md`.
- **Smoke density (DS1)** — how many puffs a damaged hull and a missile let go.
  `src/Allegiance.ClientCore.Game/Rendering/NativeSmoke.cs`: `NativeSmoke` is native's count per
  picture at 60 a second (`effect/thinggeo.cpp:704-716,763-775`), the same at every frame rate;
  `SmokeShare` serves the nearest first when a pool is full; `MissileExhaust` holds a missile
  model's "rocket" frames and size (`Igc/missileigc.cpp:53-55`). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/DS1SmokeDensityTests.cs`; proof and `perf`:
  `tools/ds1-smoke-proof/`; report `docs/reports/SMOKE_DENSITY_DS1.md`.
- **Damage vent spread (SV1)** — where a ship's or station's smoke vents sit. Native
  records a hit position per damage frame (`effect/thinggeo.cpp:1358-1382`); the wire
  carries none, so `DamageDebrisParticles.VentDirection` in
  `src/Allegiance.ClientCore.Game/Rendering/DamageDebrisParticles.cs` hashes object id and
  vent index into a stable unit direction with exact 24-bit fractions. Ships place it at
  native's `0.33 × radius`, stations just outside the hull (SS1). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/SV1ShipVentSpreadTests.cs`; capture:
  `tools/p915-smoke-proof/Program.cs` (`damaged`); report `docs/reports/SHIP_VENT_SPREAD_SV1.md`.
- **Shield flares (NG2)** — always on. Every hit on a ship's working shield raises one flare: guns, missiles, blast
  splash and mines, including hits that break through; not collisions (`c_dmgidNoFlare`) and never stations.
  `Ship.ReceiveDamage` (`src/Allegiance.Core/Sim/Ship.cs`; native `Igc/shieldIGC.cpp:170-171`) raises
  `ShieldFlareEvent`, and `src/Allegiance.Server/Server.Combat.cs` sends it as the port-only `SHIELD_FLARE(222)`
  (`src/Allegiance.Core/Wire/ShieldFlare.cs`) to everyone who may see the *struck* ship; `PROJECTILE_HULL_HIT(213)`
  now drives sparks and sounds only. `src/Allegiance.ClientCore.Game/Rendering/ShieldFlareParticles.cs` refuses a ship's
  fifth flare and keeps flares on their ship (`Follow`): they move, hide and go with its hull. **Shape (NG2B):**
  `src/Allegiance.Core/Data/DirectXMeshFile.cs` mirrors the `lens30.x` cap in z as native's importer does
  (`engine/xfile.cpp:448`), so the flare is on the side that was hit; `WorldShape` in
  `src/Allegiance.ClientCore.Game/Rendering/ShieldFlareCapMath.cs` scales it with the ship model
  (`effect/thinggeo.cpp:1187`) for Desktop and Browser. Tests: `tests/_shared/NG2BFlareShapeTests.cs` (run by both
  clients' projects); report: `docs/reports/SHIELD_FLARE_SHAPE_NG2B.md`. **Drawing (NG2C):**
  `src/Allegiance.ClientCore.Game/Rendering/ShieldFlareRenderer.cs` tests depth without writing it, so the hull hides
  flares behind it (`engine/context.cpp:1026-1027`, `engine/geometry.cpp:2018-2023`), and culls one of the cap's two
  windings, so each triangle adds its light once (`engine/context.cpp:345`). Tests:
  `tests/_shared/NG2CFlareStateTests.cs`, `tests/Allegiance.ClientCore.MonoGame.Tests/NG2CFlarePixelTests.cs`; report:
  `docs/reports/SHIELD_FLARE_DEPTH_NG2C.md`. NG2 tests:
  `tests/Allegiance.Core.Tests/NG2ShieldFlareTests.cs`, `tests/Allegiance.ClientCore.Tests/NG2ShieldFlareWorldTests.cs`;
  captures: `tools/ng2-shield-flares-proof/Program.cs`; report: `docs/reports/SHIELD_FLARES_NG2.md`.
- **Explosion ejecta (FX1)** — sparks, smoke streamers and tumbling debris thrown out
  by Volumetric-tier explosions, both techniques; `visuals.explosions.ejecta`, default
  off. A presentation addition: native draws only decals and the shock ring
  (`effect/explosion.cpp:149-202`). `src/Allegiance.ClientCore.Game/Rendering/ExplosionEjecta.cs`
  holds one *burst* per blast and derives every particle from seed, index and age, with
  hard per-frame caps; `src/Allegiance.ClientCore.Game/Rendering/ExplosionEjectaRenderer.cs`
  draws half the smoke before the fireball and the rest after it;
  `src/Allegiance.ClientCore.Game/Game1.ExplosionEjecta.cs` applies the flag and tier rule.
  Proof and perf harness: `tools/fx1-ejecta-proof/Program.cs`; tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/ExplosionEjectaTests.cs`; reports:
  `docs/reports/EXPLOSION_EJECTA_FX1.md`, `docs/reports/EXPLOSION_TUNING_FX2.md`. **FX2** — sparks are two
  populations, *streaks* (long, fast, white-hot) and *embers* (small, slow, 1–3 s), under
  one cap; smoke puffs take generated ragged masks and are lit warm on the blast side.
- **Near-quality raymarch (FX2)** — the raymarched fireball while the ejecta flag is on.
  `src/Allegiance.ClientCore.Game/Shaders/VolumetricNear.fx` makes light and extinction
  follow the path length through the ball instead of the step count;
  `src/Allegiance.ClientCore/State/VolumetricNearQuality.cs` gives bigger volumes more
  steps, not fewer, and caps only the total. Flag off uses `Volumetric.fx` and the P834
  policy unchanged. `tools/fx2-near-shader/derive.py` writes the compiled shader from the
  stock one where no shader compiler is installed (`--check` verifies it). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/VolumetricNearQualityTests.cs`.
- **Volumetric explosions (raymarch tier)** — Technique A (P573/P579) plus the
  P834 near-cost policy: coverage is measured as a fraction of the viewport
  height, volumes render at full/half/quarter resolution by coverage, the
  per-frame pixel-step budget is per screen pixel (measured on the B50) with a
  bounded adaptive fallback, and the shader clamps the march to the visible
  depth range (near plane → scene depth). **View axis (`ViewForward`)** — the
  camera's forward axis as a `float3` uniform the renderer derives from the view
  matrix (`-(M13,M23,M33)`); the clamp's cosine is `dot(rayDir, ViewForward)`
  (P834b: never `-rayDir.z`, which only holds for a camera looking down world
  −Z, and never a matrix read from the pixel shader — that corrupts the PS
  constant block, see the P834 report §9). **Occlusion (VX1)** — the hull hides a
  volume only through that clamp: `VolumetricGeometry.QuadDepthScale` pulls the quad in
  front of the sphere so neither the hardware depth test nor the depth fade can cut it.
  **True view depth** — `LinearDepth.DepthWorldView` works around MojoShader's register
  packing, which made the "linear depth" target hold sideways position; Volumetric tier
  only, Native and Enhanced still upload the raw matrix. Proof:
  `tools/fx1-ejecta-proof/Program.cs` (`occlude`); report `docs/reports/VOLUMETRIC_DEPTH_VX1.md`. Key:
  `src/Allegiance.ClientCore/State/VolumetricQuality.cs`,
  `State/VolumetricExplosionSampler.cs`, `State/VolumetricGeometry.cs`,
  `src/Allegiance.ClientCore.Game/Rendering/VolumetricRenderer.cs`,
  `src/Allegiance.ClientCore.Game/Shaders/Volumetric.fx`; cost harness
  `tools/p834-vol-perf/` (has `--yaw`/`--pitch` orientation sweeps and pins the
  `.mgfxo` under test with `--shader`). Reports
  `docs/reports/P579_ADOPT_VOLUMETRIC_EXPLOSIONS.md`,
  `docs/reports/P834_VOLUMETRIC_NEAR_COST.md`. *Native:* `effect/explosion.cpp`,
  `WinTrek/trekigc.cpp:95-177`.
- **HUD settings / styles** — `Rendering/HudSettings.cs` defines `HudStyle`
  Classic/Modern; **every HUD change must work in both styles**
  (`Rendering/ModernHudRenderer.cs`). *Native:* the original classic HUD layout.
- **Sim space visuals (P982, default OFF)** — independent `visuals.subtleDust`,
  `simStars`, `simGlare`, and `starStreaks` rows in
  `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs`. The existing Debris
  level budgets the near-eye shell in `src/Allegiance.ClientCore.Game/Rendering/SubtleDust.cs`;
  direction projection and rotation history live in
  `src/Allegiance.ClientCore.Game/Rendering/SpaceVisualMotion.cs`, with batched
  points/tails in `src/Allegiance.ClientCore.Game/Rendering/SpaceStarRenderer.cs`.
  `src/Allegiance.ClientCore.Game/Rendering/HdStarSamples.cs` anchors HD tails
  to actual baked stars; `src/Allegiance.ClientCore.Game/Rendering/SimGlare.cs`
  limits sun size and ghosts. Height-aware table rows use
  `src/Allegiance.ClientCore.Game/OptionsMenuModel.cs`. All sky tiers share the choices, including
  aleph postcards without advancing flight history. Proof:
  `tools/p982-space-proof/`; tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P982SimSpaceTests.cs`; report:
  `docs/reports/SIM_SPACE_FLAGS_P982.md`. Native defaults retained:
  `effect/debrisgeo.cpp:98`, `effect/starimage.cpp:32-53`,
  `effect/efimage.cpp:601-613,716-745`. Opt-in look is a visual departure.
- **Visual-enhancement flags (`visuals.*`, P979)** — visual changes that may
  depart from native's look sit behind per-flag switches, **all default OFF**
  (the native path stays pinned by tests); a flag changes how things LOOK, never
  game rules or server knowledge. The table lives in
  `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs` (`VisualFlags.Definitions`
  drives parsing, the `--visuals key=on,...` override, the Options → Visuals page
  and the startup log); the state is one flat `visuals` group in
  `player.json` (`IntroPreferences.Visuals`, unknown keys ignored), effective
  flags resolved at startup in `Game1.cs`. The first flag,
  `visuals.radialVisibility`
  (`src/Allegiance.ClientCore.Game/Rendering/RadialVisibility.cs`,
  `src/Allegiance.ClientCore.Game/Game1.Rendering.cs` `OutsideRadialView`), draws
  objects by true camera distance instead of native's
  planar far clip (`SetZClip(5, 10000)`, `WinTrek/WinTrek.cpp:323`; projection
  shape `engine/camera.cpp:89-96,135-139`), removing the 6-10 km pop-in when the
  ship turns; `visuals.viewRange` is its range in metres. Proof:
  `tools/p979-visual-proof`; report `docs/reports/VISUAL_FLAGS_RADIAL_VISIBILITY_P979.md`.
- **Options-page scroll window (VP1)** — the intro options menu tree
  (`src/Allegiance.ClientCore.Game/OptionsMenuModel.cs`, P806/P979) draws a page longer
  than the window as a scroll window that follows the highlight — the challenge list's
  clamp (`src/Allegiance.ClientCore.Game/ChallengeScreenModel.cs` `Window`, MA-037) —
  with a "^ more above / v more below" sign taking GD1's details-panel duty
  (`src/Allegiance.ClientCore.Game/Game1.Session.cs`). `OptionsMenuModel.Scroll` and
  `HitRow` and `src/Allegiance.ClientCore.Game/Game1.OptionsMenu.cs` share one geometry
  between draw, keys, pad, wheel and click; a page that fits keeps the P982
  `LayoutRows` pixels. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/VP1OptionsMenuScrollTests.cs`; report:
  `docs/reports/OPTIONS_SCROLL_VP1.md`.
- **Find Server list window (VP3)** — the intro's Find Server list
  (`src/Allegiance.ClientCore.Game/Game1.IntroScreen.cs` `DrawIntroFindServer`) draws only
  the rows that fit above the bottom block (password edit line h - 74, F8 checkbox
  h - 52, hint h - 26, plus the requirement line at h - 104) through
  `src/Allegiance.ClientCore.Game/IntroFindServerWindow.cs`: first row y 120, step 26,
  one row slot spent on a "^ more above / v more below" sign when it scrolls, the same
  clamp as the challenge list / VP1 options pages (`effect/listpane.cpp:412-450` native's
  <c>VerifyScrollPos</c>). The cursor is the chosen server's
  `DiscoveredServer.HostPort` — the key `IntroFindServerList.FilterAndSort` de-duplicates
  by — so a refreshed, re-sorted or shrunken list keeps the same game highlighted (native
  matched items by session GUID, `WinTrek/introscreen.cpp:935-967`). A list that fits keeps
  the pre-VP3 pixels. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/VP3FindServerListTests.cs`; report:
  `docs/reports/SERVER_LIST_VP3.md`.
- **Options-line cut (VP2)** — an options-menu row whose line runs out of the window is
  cut by `OptionsMenuModel.ClipLine` (`src/Allegiance.ClientCore.Game/OptionsMenuModel.cs`):
  the name and state stay whole, the row's `Detail` (the explanation after the " - ") is
  cut at a word and ends in "...", the "  (K)" key stays at the end; the selected row's
  whole explanation is then wrapped (`OptionsMenuModel.WrapWords`) into the free space at
  the page bottom, its room (the page's longest cut explanation) taken from `Scroll`'s
  window, only where something was cut. Measured with the real font (`_hudSmall.MeasureString`,
  `src/Allegiance.ClientCore.Game/Game1.OptionsMenu.cs` `DrawPrivacySettings`). The same
  change makes the Sound page's 'M' act once (the row hotkey wins over the global music
  toggle, SD1). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/VP2OptionsMenuLinesTests.cs`; report:
  `docs/reports/OPTIONS_LINES_VP2.md`.
- **Remote-ship server-time timeline (P985, experiment, default OFF)** —
  `visuals.remoteTimeline` selects `src/Allegiance.ClientCore/Flight/RemoteShipTimeline.cs`,
  an eight-sample ring ordered by the server loop tick (mapped onto the local clock by
  `RemoteTimelineClock`, a min-offset playout clock — never the TiDi-scaled PING clock) with duplicate/expiry rejection,
  late insertion, cadence+jitter-smoothed delay, P813b's shared Hermite maths and the
  existing capped dead-reckoner past the newest sample. `ClientWorld.ShipCaches`
  owns and retires it; stall/sector/death/respawn/rotation/teleport cuts reset it.
  Only `Game1.RemoteShipDrawPose` consumes the result, never aim/target/collision/lock,
  own-ship prediction or outbound state. Replay: `tools/p985-remote-timeline-proof/`;
  tests `tests/Allegiance.ClientCore.Tests/P985RemoteTimelineTests.cs`;
  report `docs/reports/REMOTE_TIMELINE_P985.md`.
- **Delay comparison (MA038)** — remote ships with `visuals.remoteTimeline` off and on, over the same recorded flight,
  under fixed delay and loss: `tools/ma038-delay-comparison/` (`compare`, `cadence`, and `clips` for the blind A/B
  clips). A *flight tape* is what the real server sent one player, with where every ship really was; the *line* is
  MA041's `LabLink` in simulated time. Tests `tests/Allegiance.Core.Tests/MA038DelayComparisonTests.cs`;
  report `docs/reports/DELAY_COMPARISON_MA038.md`.

- **Desktop scene MSAA (P1057, default Off)** — `src/Allegiance.ClientCore.Game/Rendering/Antialiasing.cs`
  defines Off/2×/4×/8× and tolerant saved-value/device clamping;
  `src/Allegiance.ClientCore.Game/Rendering/UpscalingSettings.cs` persists the choice.
  `src/Allegiance.ClientCore.Game/Rendering/SceneAntialiasing.cs` owns a preserved
  colour/depth scene target, resolved on unbind before bloom/HDR/FSR or a plain
  output copy; HUD and backbuffer remain single-sampled. The shared Visuals menu
  exposes the desktop setting in Classic/Modern. Physical GL sample readback:
  `src/Allegiance.ClientCore.Game/Diagnostics/GlSampleCount.cs`. Matched mesh/camera
  captures, resolve proof and GPU measurement mode:
  `tools/p979-visual-proof/AntialiasProof.cs`; browser coverage control:
  `tools/p1057-browser-aa.cjs`; workstation runner: `tools/p1057-aa-measure.sh`.
  Report: `docs/reports/DESKTOP_ANTIALIAS_P1057.md`. No new native game rule.

- **Linear HDR scene foundation (`visuals.space.hdrPipeline`, P984)** — with the
  flag ON the 3-D scene renders into a floating-point target
  (`SurfaceFormat.HalfVector4`, RGBA16F), the PBR/HD-material path
  (`Shaders/NativePbr.fx` `NativePbrHdr`/`EffectLitPbrHdr`) lights in LINEAR space
  and writes the sRGB transfer once with no curve or clamp, and exactly ONE output
  transform (`Shaders/Tonemap.fx`: `Neutral` = today's HD-6 hue-preserving shoulder
  moved out of the PBR shader; `Aces` = Narkowicz's public fit) converts the scene
  before the HUD, which is never graded. The float target holds **display-encoded
  RGB with headroom** (every legacy writer — BasicGame hulls, sky billboards,
  SpriteBatch particles — emits display-referred values; only the shader we own is
  linear internally). Ordered pass list as data: `Rendering/HdrOutput.cs`
  `Plan`/`SceneFormat`/`Neutral`/`Aces`; transform: `Rendering/HdrOutputTransform.cs`;
  float targets + fallback: `Rendering/VfxPostProcessor.cs` (`HdrActive`),
  `Rendering/BloomPostProcessor.cs`, `Rendering/FsrPostProcessor.cs`; wiring in
  `Game1.Rendering.cs` (flight), `Game1.Inspector.cs` (showcase), `Game1.Lifecycle.cs`
  (startup log), `Game1.GpuBudget.cs` (resize). `visuals.space.hdrAces` selects the
  ACES curve for comparison. Default OFF; the OFF path is byte-identical to the
  native 8-bit pipeline (proven against a base-commit build). Proof:
  `tools/p984-hdr-proof`; report `docs/reports/HDR_FOUNDATION_P984.md`.

- **Sim palette (`visuals.space.simPalette`, P989)** — the FS2-Open-flavoured "sim"
  colour grade. It adds NO pass and NO target: it retunes the two things P984 already
  runs — the single output transform (`Shaders/Tonemap.fx` `Aces` pass at exposure
  0.9 with world saturation 0.75 applied in LINEAR light, no tint/lift) and the
  existing bloom pass (bright-pass threshold 1.2 linear = `HdrOutput.ToStored(1.2)`
  in the scene target's stored domain, glow contribution 0.08 = the pass's existing
  `BloomScale`). The values come from `docs/reports/FS2OPEN_STUDY_P978.md` §5.3 and
  were tuned on our captures. It **requires** `visuals.space.hdrPipeline`: without
  the float scene target the grade is a no-op and the Visuals row says
  "(inactive: needs HDR scene)" (`VisualFlag.RequiresKey`). Model:
  `Rendering/SimPalette.cs` (`HdrGrade`, `SimPalette.Grade`); wiring
  `Game1.cs` `SyncHdrGrade` + `Game1.Rendering.cs`, `Game1.Inspector.cs`; tests
  `tests/Allegiance.ClientCore.MonoGame.Tests/SimPaletteTests.cs`; GPU proof
  `tools/p989-palette-proof`; captures `docs/reports/P989_assets/`; report
  `docs/reports/SIM_PALETTE_P989.md`.
- **Modern HUD scale / text budget (P833, capped by P859)** — one scale for text,
  glyph art, gauge ring, target pane and own-status grid, derived from the desktop
  display density × the user `HudSettings.Size` (`Rendering/ModernHudScale.cs`:
  `Core(displayScale, size)`), and **capped by the window-height budget**
  `WindowFactor(height)` = 1.5 scale units per 1080 px (`Core(density, size, height)`,
  the overload the renderer calls) so a small window / large Size cannot inflate the
  HUD past the layout the HUD-2 proof verifies. Classic stays native fixed pixels.
  Report `docs/reports/P833_HUD_SCALE.md`; regressions and the cap:
  `docs/reports/P859_LIVE_MONOGAME_REGRESSIONS.md`.
- **HUD text layout (de-overlap)** — `Rendering/HudTextLayout.cs`: fixed
  instruments reserve their zones first, measured radar labels/blocks yield to
  them, notices yield to labels, and a fully crowded screen falls back to the
  native anchor instead of throwing. The centred ripcord countdown reserve is the
  union of the native 150-px StringImage box (`Artwork/dialog.mdl:5145-5151`,
  `:5429`) and the wider port glyph run (P859). Text and panel searches reuse
  screen tiles in `src/Allegiance.ClientCore.Game/Rendering/HudObstacleTiles.cs`
  to find nearby obstacles. `docs/reports/LABEL_LAYOUT_TILES_P1096.md` records the
  differential tests, timings and both-style captures from `tools/hud2-proof`.
- **Controls reference pages (P1064)** — `src/Allegiance.ClientCore.Game/Rendering/HelpManualModel.cs`
  keeps `hlpControls` (Flight) and adjacent `hlpControls2` (Other), partitioning complete
  live binding groups exactly once. The measured/cached table in
  `src/Allegiance.ClientCore.Game/Rendering/HelpOverlayLayout.cs` and
  `src/Allegiance.ClientCore.Game/Rendering/HelpOverlayRenderer.cs` reserves two spare
  rows in both HUD styles. `tools/p979-visual-proof/Program.cs` `ui --help-pages`
  captures both pages and checks production-font capacity for both key presets.
  `tools/p1064-help-images.py` packs the full PNGs without changing pixels.
  Native manual history: `effect/help.cpp:210-240`; report:
  `docs/reports/HELP_PAGES_BOT_SEND_P1064.md`.
- **HUD golden baseline / zero-delta gate (P980)** — `tools/hud2-proof` renders 22
  scenarios × 7 resolutions (800×480 … 3840×2160) × 3 sizes × 2 backdrops (dark/bright)
  × 2 skins through the production renderers, and `--capture` writes lossless RGBA
  PNGs, a SHA-256 of the *decoded* pixels, a semantic snapshot (visible `HudElement`s,
  text boxes + bounds, inventory column fit) and a deterministic `manifest.json`.
  `--compare <baseline>` re-renders and fails on any decoded-pixel or semantic
  difference (diff images + changed-pixel counts), `--diff-captures <a> <b>` is the
  double-capture determinism proof and `--self-test` proves the compare mode detects a
  deliberately changed pixel. Baseline lives outside the repo
  (`~/allegiance-evidence/hud-goldens/<short-commit>/`); only the manifest and a small
  runnable sample are committed (`docs/reports/P980_assets/`). Determinism is
  fixture-owned: Modern's frame state is reset per combination and the one wall-clock
  animated glyph (ModernHudRenderer.cs:166) is a recorded animation mask, never a
  blessed hash. Coverage inventory: `tools/hud2-proof/coverage.py` (every `hud` and
  `screens` parity row → scenarios). Report `docs/reports/SKINS_1A_BASELINE_P980.md`.
- **HUD renderer** — `Rendering/HudRenderer.cs` (shared model +
  Classic), `Rendering/ModernHudRenderer.cs` (Modern override). P786 report.
- **Colour-blind safe palette (MA012)** — `HudSettings.ColorBlindSafe`
  (`Rendering/HudSettings.cs`, the graphics-options panel's "Colour-blind safe
  palette" row, `Game1.GpuBudget.cs`) is honoured by BOTH skins through one
  palette: `Rendering/ModernHudRenderer.cs`'s `HudPalette` (safe side hues +
  friend/foe/neutral relationship tones). Classic routes through the same
  palette via `HudPalette.SelectionBracket` (target-selection bracket,
  `HudRenderer.DrawTargetSelectionBracket`), `RadarBracketRenderer.SideColour`
  (radar contacts, fed by Game1's radar delegate) and `HudPalette.Side` (ship
  side tags, `Game1.TargetHudDrawing.cs`). Off = today's colours exactly
  (Classic stays pixel-identical); the flag reaches the Classic renderer per
  frame on `HudDrawFrame.ColorBlindSafe`.
- **Weapon row and target placement (P1091)** — Classic and Modern place the mounted systems list as measured rows in
  `src/Allegiance.ClientCore.Game/Rendering/HudRenderer.cs`. Modern measures the target caption and own gauges before selecting
  the bottom layout in `src/Allegiance.ClientCore.Game/Rendering/ModernHudRenderer.TargetPane.cs`. Raster proof and captures
  are in `docs/reports/MODERN_HUD_OVERLAPS_P1091.md`.
- **Fresh-profile keys hint (P949)** — `Rendering/ControlHint.cs` (pure text +
  lifetime: 60 s or any key, once per profile), drawn by the shared
  `HudRenderer` under the native chat pane so Classic and Modern both show it;
  carried on `HudContext.ControlHint` and persisted as
  `HudSettings.ControlHintSeen` in `hud.json`. Never shows for a profile with a
  keymap (`KeyBindingStore.HasKeymap`). Wiring: `Game1.KeyBind.cs`
  (`UpdateControlHint`), `Game1.FlightInput.cs` (`UpdateFlying`).
- **Lead marker / aim predictor** — the client-solved lead and the native
  aim/missile indicators: `Rendering/ClientLead.cs` (gate + solve + the
  screen-space ramp), `Game1.Camera.cs` (`ComputeLeadIndicators`,
  `LeadGranted`, `ComputeChaseAim`), `Rendering/HudModel.cs`
  (`LeadMarkerVisible` / `AimPredictorVisible` / `ChaseAimVisible`).
  *Native:* `WinTrek/indicator.cpp:183-405`; report P804.
- **Radar** — contacts, icons, brackets, labels, overlays.
  `Rendering/Radar*.cs` (RadarBracketRenderer, RadarIconPlacement,
  RadarLabelModel, RadarProjection, RadarLod).
- **Radar label declutter** (Modern-only visual option, default on in Modern,
  off in Classic) — priority + nearest-N label selection, distance fade and the
  screen-grid count tags for crowded battles: `Rendering/RadarLabelDeclutter.cs`
  (pure selection model consumed by `HudRenderer.DrawRadarLabels`; options are
  `HudSettings.RadarDeclutterOn` / `RadarLabelMax` / `RadarLabelTelemetry`, the
  Ctrl+F6 options rows 16-18). The native label tiers it filters stay in
  `Rendering/RadarLabelModel.cs`. Report `docs/reports/P828_LABEL_DECLUTTER.md`.
- **HUD levels** (Modern-only, P836) — the Modern HUD density presets
  Full / Tactical / Combat / Cinematic / Auto, each a data preset over the P828
  declutter knobs plus a new off-screen contact rule: `Rendering/HudLevels.cs`
  (the preset table + the Auto resolver with hysteresis), persisted as
  `HudSettings.Level` in `hud.json`, set in the Ctrl+F6 options row 20 or cycled
  with the `0` key (Modern only; Classic ignores it and keeps native `.` =
  TK_CycleRadar). Off-screen ordinary contacts shrink to an edge pip
  (`RadarBracketRenderer.Draw`, `OffscreenHidden`). Report
  `docs/reports/P836_HUD_LEVELS.md`.
- **Target pane / gauges** — `src/Allegiance.ClientCore.Game/Rendering/TargetPaneModel.cs`,
  `src/Allegiance.ClientCore.Game/Rendering/ClassicGaugeSpec.cs`,
  `src/Allegiance.ClientCore.Game/Rendering/GaugeKind.cs`. Reports HUD3/HUD6/HUD7.
- **Target model preview** — the 3-D model the target pane shows for the selected
  target (native `SetTargetGeo` + `targetCamera`, `WinTrek/WinTrek.cpp:8783-8818`):
  gate/camera/light rules in `Rendering/TargetModelPreview.cs`, the 256² render
  target + per-kind draws in `Rendering/TargetModelPreviewRenderer.cs`
  (ship/station/asteroid mesh, aleph vortex via `Rendering/WarpRenderer.cs`,
  treasure model/decal and probe mesh via `Rendering/NativeTreasureRenderer.cs`).
  Reports `docs/reports/HUD21_TARGET_MODEL_PREVIEW.md`, `P805B_HUD_PROOF.md`.
  P922 preserves cached model/texture stems for ships, stations and asteroids,
  so both HUD styles follow the shared live HD material mode; treasure already
  carries them in its visual. GPU regression proof (including inherited file-level
  texture bindings): `tools/p922-target-proof/`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P922TargetMaterialTests.cs`;
  report `docs/reports/P922_REPORT.md`.
- **Live-proof automation** — the real-window proof harness: the flag grammar and
  sequencing in `src/Allegiance.ClientCore.Game/LiveProof/` (`AutoProofPlan`,
  `AutoProofMachine`), the client actions in `Game1.AutoProof.cs`, and the
  one-command launcher `scripts/live-proof.sh` (local server + MCP bots + a
  windowed client; `--mapgen` for a seeded generated arena, `--hud-settings` for
  the style, `--auto-target-seq`/`--auto-drop-probe-at`/`--auto-summon-enemy-at`
  for scripted targets). Reports P572, P805B.
- **Starmap / minimap** — `Rendering/Minimap*.cs`, `Rendering/StarmapLayout.cs`.
- **Screens** — intro, connect, hangar/loadout, team lobby, briefing, panes.
  `src/Allegiance.ClientCore.Game/Game1.*.cs` (Game1.Hangar.cs, Game1.Panes.cs,
  Game1.IntroScreen.cs, Game1.ConnectScreen.cs).
- **Loadout V2 geometry (P1013)** — pure three-column rectangles, inline slot
  expansion, row scroll offsets, text budgets and shared mouse/touch hit targets
  in `src/Allegiance.ClientCore.Game/Rendering/LoadoutV2Layout.cs` and
  `src/Allegiance.ClientCore.Game/Rendering/DockedTouchZones.cs`. Geometry is
  identical for Classic and Modern and reserves the docked 84-pixel footer.
  Native context: `WinTrek/load.cpp:785-790,797-820,2010-2043`; purchase/mount
  rules remain in `src/Allegiance.ClientCore.Game/Rendering/ShopModel.cs`.
  Wired by P1014 (renderer, flag) and P1015 (input: hit targets and scroll offsets).
  Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/LoadoutV2LayoutTests.cs`;
  debug capture: `tools/p1013-layout-proof/Program.cs`;
  report: `docs/reports/LOADOUT_V2_LAYOUT_P1013.md`.
- **Screen input ownership (P1006)** — shared hangar/loadout view and hit-test gates in
  `src/Allegiance.ClientCore.Game/Game1.Hangar.cs`; undock cleanup before modal
  returns and briefing visibility from the mission stage in
  `src/Allegiance.ClientCore.Game/Game1.Panes.cs`;
  splash/intro Back routing and popup focus in
  `src/Allegiance.ClientCore.Game/Game1.IntroScreen.cs`. Native command replaces
  the hangar/loadout screen (`WinTrek/WinTrek.cpp:6706-6740`); explicit inventory,
  investment, team and chat actions remain available. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1006ScreenInputTests.cs`; real-client
  capture harness: `tools/p1006-ui-proof/Program.cs`; report:
  `docs/reports/COMMAND_SCREEN_INPUT_P1006.md`.
  P1019 exercises the live inventory binding (Port Shift+F4 / native F4) and
  records software-GL capture setup and timings in
  `docs/reports/SCREENSHOT_DEBT_P1019.md`.
- **Intro screen (P731/P946)** — the port's keyboard intro menu: the button set/commands and the pure key→focus
  mapping (arrows always move the selection, Tab toggles typed-text focus, Enter activates) in
  `src/Allegiance.ClientCore.Game/IntroScreenModel.cs`, resolution-adaptive menu geometry (short viewports compress
  instead of clipping) in `src/Allegiance.ClientCore.Game/IntroLayout.cs`, the views/drawing in
  `src/Allegiance.ClientCore.Game/Game1.IntroScreen.cs`, and the real-window key proof in
  `tools/p946-intro-keys-proof/`; tests `tests/Allegiance.ClientCore.MonoGame.Tests/P946IntroKeysTests.cs` and
  `tests/Allegiance.ClientCore.MonoGame.Tests/IntroLayoutTests.cs`. Native is mouse-driven ButtonPanes with no key
  handler: `WinTrek/introscreen.cpp:1212-1228`.
- **Loadout screens / shop model (P519/P759/P571)** — the docked loadout's pure model:
  `src/Allegiance.ClientCore.Game/Rendering/ShopModel.cs` (slots per hull, part offers filtered by the
  native `CanMount` masks, prices/`GetValue`, Default/Revert/custom loadouts), rendered by
  `src/Allegiance.ClientCore.Game/Rendering/ShopLayout.cs` and driven from
  `src/Allegiance.ClientCore.Game/Game1.Hangar.cs`. *Native:* `WinTrek/load.cpp`.
- **Loadout V2 integration (P1018)** — `docs/LOADOUT_V2.md` documents enabling,
  controls and retained parity gaps. Visible Back/Undock header targets share
  `src/Allegiance.ClientCore.Game/Rendering/DockedTouchZones.cs` geometry; hidden
  V2 state is suspended in `src/Allegiance.ClientCore.Game/Game1.LoadoutV2Input.cs`.
  First-seat inventory is complete in `src/Allegiance.Server/Server.Lobby.cs`;
  default player weapons enter the part registry in
  `src/Allegiance.Server/Server.ShipCommands.cs`. Integration tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1018LoadoutIntegrationTests.cs`;
  real-window walkthrough and restored hardpoint modes: `tools/p1014-ui-proof/`.
  Report: `docs/reports/LOADOUT_V2_INTEGRATION_P1018.md`.
- **Loadout V2 renderer (P1014, default off)** — `visuals.hangar.loadoutV2` in
  `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs` routes the active loadout
  through `src/Allegiance.ClientCore.Game/Game1.LoadoutV2.cs` and
  `src/Allegiance.ClientCore.Game/Rendering/LoadoutV2Renderer.cs` in both HUD styles.
  The pure `src/Allegiance.ClientCore.Game/Rendering/LoadoutV2Presentation.cs`
  builds hull/slot/inline-offer rows, native-first stats, signed deltas and shared
  ShopModel prices; the P519 real hull preview uses the V2 layout's centre rect.
  The original panes remain the off path; input is P1015 (next entry).
  Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/P1014LoadoutRendererTests.cs`;
  real-window proof: `tools/p1014-ui-proof/`. Native: `WinTrek/load.cpp:176-205,
  785-820,877-887,986-1054,1497-1531`; report:
  `docs/reports/LOADOUT_V2_RENDERER_P1014.md`.
- **"What is this for?" (MA-010, MA-011, default off)** — `visuals.hangar.itemPurpose`: one sentence of at most 90
  characters in the footer of Loadout V2, for the ship or part under the pointer or the focus, in every HUD style.
  Sentences: `src/Allegiance.ClientCore.Game/Rendering/ShopTexts/iron-coalition.tsv`, keyed by item name among what the
  faction can own. Each line carries the claims it makes; `src/Allegiance.ClientCore.Game/Rendering/ShopTexts/ShopFacts.cs`
  checks them against the loaded core, and an unsupported sentence is not shown. `tools/shop-texts/` writes the check
  table `docs/shop-texts/iron-coalition.tsv`; how to edit: `docs/shop-texts/README.md`. Technologies and stations have
  sentences too, but no screen shows them yet. Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/MA010ShopTextTests.cs`;
  proof: `tools/ma010-shop-text-proof/`; report: `docs/reports/SHOP_TEXTS_MA010.md`.
- **Loadout V2 hardpoint highlight (P1016)** — pure CVH frame projection and
  convex-hull occlusion in `src/Allegiance.ClientCore.Game/Rendering/LoadoutV2Hardpoints.cs`,
  using the preview's returned matrices and existing slot hover/focus. Both HUD
  styles draw fixed-gun rings and turret aim guides with seated gunner names.
  Missing frames and non-weapon sockets produce no marker. Native's cone is
  commented out (`WinTrek/load.cpp:1321-1356`), as is `minDot` itself
  (`Igc/igc.h:1698`); PCore001 guides explicitly claim no firing limit.
  Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/P1016HardpointTests.cs`;
  proof: `tools/p1014-ui-proof/`; report:
  `docs/reports/LOADOUT_V2_HARDPOINTS_P1016.md`.
- **Loadout buy / launch flow (P1017)** — one pure flow for the old loadout and Loadout V2,
  `src/Allegiance.ClientCore.Game/Rendering/LoadoutBuyFlow.cs`: Launch buys and launches when affordable
  and sends nothing otherwise; Buy asks the team for the shortfall or buys without launch; `Sync` (every
  docked frame, `Game1.Hangar.cs` `SyncShopWithServer`) feeds the wallet and the server's
  `BUY_LOADOUT_ACK` back into `ShopModel.PurchaseCompleted` — the docked-ship snapshot becomes the real
  ship, and an incomplete or refused buy shows native's text and resets the pending loadout. Native
  button states and wording live in `src/Allegiance.ClientCore.Game/Rendering/ShopModel.cs`
  (`State`, `StateText`, `AlreadyOwn`, `LaunchEnabled`, `BuyEnabled`); V2 draws them as the **status
  line** (`LoadoutV2Presentation.Status`). No wire change. *Native:* `WinTrek/load.cpp`
  (`OnButtonLaunch`, `OnButtonBuy`, `UpdateButtons`, `OnPurchaseCompleted`).
  **Free hardware** — the spawn hull and spawn kit were never paid for: they refund nothing and cost
  nothing to keep. One rule, `src/Allegiance.Core/Sim/FreeHardware.cs`, used by the server
  (`src/Allegiance.Server/Server.ShipCommands.cs` `ApplyLoadout`, `MountedPart.FreeSpawn`) and by the
  client's record of its own ship, `src/Allegiance.ClientCore/State/OwnHardwareLedger.cs`
  (`ClientWorld.OwnHardware`), so the shown refund is the applied one.
  **Server buy rules (P1017)** — `ApplyLoadout` arms every bought part and, after a buy, sends
  passengers away as native does (`BootPassengersAfterPurchase`).
  Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/P1017BuyFlowTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1017BuyFlowLiveTests.cs`,
  `tests/Allegiance.ClientCore.Tests/P1017OwnHardwareLedgerTests.cs`,
  `tests/Allegiance.Core.Tests/P1017LoadoutBuyServerTests.cs`; parity
  `docs/parity/p1017-buy-flow.csv`; real-window proof `tools/p1014-ui-proof/Program.cs` (`--buy`);
  report `docs/reports/LOADOUT_V2_BUY_FLOW_P1017.md`.
- **Loadout V2 input (P1015)** — the pure router
  `src/Allegiance.ClientCore.Game/Rendering/LoadoutV2Input.cs`: mouse (hover,
  click, wheel per column), key-table verbs and pad buttons in, `LoadoutV2Model`
  actions out; it owns only the **focus column** (hulls / slots / buttons), the
  focused rows and the three scroll offsets, and returns Buy / Launch / Leave
  **requests** that `src/Allegiance.ClientCore.Game/Game1.LoadoutV2Input.cs`
  forwards to the old screen's own `BuyFromHangar` / `LaunchFromHangar` /
  hangar paths. `LoadoutV2Shown` switches the old loadout's hover bands, touch
  rows and shop keys off while the V2 screen is drawn; `LoadoutV2InputLive` is
  the P1006 gate (command screen, chat entry, popups, pending launch). Key-table
  actions `LoadoutFocusHulls`, `LoadoutFocusSlots` (unbound by default; Tab cycles the focus), `LoadoutDefault` (D)
  in `src/Allegiance.ClientCore.Game/Rendering/InputActionCatalog.cs`; the footer
  hint is `LoadoutV2Input.Hint` over the live table. Native:
  `WinTrek/load.cpp:233-252,1380-1384,1498-1538,1568-1648,1863-1903,2219-2255`.
  Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/P1015LoadoutInputTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1015LoadoutScreenRoutingTests.cs`;
  parity `docs/parity/p1015-loadout-input.csv`; real-window proof
  `tools/p1014-ui-proof/`; report `docs/reports/LOADOUT_V2_INPUT_P1015.md`.
- **Ship stat sheet + stat deltas (P1011)** — the pure model behind the Loadout V2 stats bar:
  `src/Allegiance.ClientCore.Game/Rendering/ShipStatSheet.cs` turns a hull type + the mounted part
  types + the side's `GlobalAttributeSet` into the ship's stats, using native's loadout info-pane
  field set and labels (hull pane `WinTrek/load.cpp:986-1054`, part pane `:1065-1245`; labels decoded
  from `hullinfobmp.mdl`/`partInfo*bmp.mdl`). Every number cites its `Igc/igc.h` `Data*TypeIGC`
  field, and the GA factors reuse the sim's `Ship.Effective*` rules (`Igc/shipIGC.cpp:4529-4580`).
  `src/Allegiance.ClientCore.Game/Rendering/ShipStatDelta.cs` pairs two sheets per stat
  (`StatDelta.Between`, same-slot keys so a hovered offer yields a real delta) with absolute values,
  signed difference and a higher/lower-is-better verdict. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1011ShipStatSheetTests.cs`; parity
  `docs/parity/p1011-loadout-stats.csv`; report `docs/reports/SHIP_STAT_SHEET_P1011.md`.
- **Native hangar screen (P945)** — the docked hangar view is the native
  `hangar.mdl` screen: `src/Allegiance.ClientCore.Game/Rendering/HangarScreen.cs`
  is the single geometry/string source (800×600 panes at their authored points,
  hover text table, in-turret badge, port-only verb cells),
  `HangarScreenRenderer.cs` draws it scaled and centred and
  `HangarArt.cs` loads the binary `.mdl` art case-insensitively (the eight
  button strips, the 800×600 background, the badge). The launch pane's
  `FrameImage` animation is decoded by `src/Allegiance.Core/Data/MdlFrameImage.cs`
  and driven by `HangarLaunchAnimation.cs` (0.7 s ramp in/out, 16 frames).
  `--auto-hangar` (`LiveProof/HangarProofScript.cs`, `Game1.HangarProof.cs`)
  scripts hover/click/screenshot steps for the real-window proof. Native:
  `WinTrek/WinTrek.cpp:6565,6706-6718,6836`, `WinTrek/hangarscreen.cpp:36-300`,
  `engine/button.cpp:108-290`, `engine/frameimage.cpp:110-500`. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P945HangarArtTests.cs`; report:
  `HANGAR_ART_P945.md`.
- **Hangar loadout V2 view-model (P1010)** — the epic's one-screen
  `hulls | ship | slots` model, a pure view-model over `ShopModel` (never a
  second copy of the buy/mount/price rules):
  `src/Allegiance.ClientCore.Game/Rendering/LoadoutV2Model.cs` — `HullRows`
  (offered hulls in native `GetNextHullType` order plus the hulls the side could
  unlock, each with core name/armour class/price and a human lock reason from
  native `CanBuy`), `SlotRows` (native `SlotValidForHull`: fixed weapons, gunner
  turrets, equipment sockets including pack), `OffersFor` (native `CanMount`
  mask filter over the station's tech-filtered catalogue, carrying the whole
  part record for the P1011 stat sheet), and the SelectHull / OpenSlot /
  ChooseOffer / ClearSlot / Default / Revert / Next-Previous actions, every
  mutation routed through `ShopModel`. The shop gained `SlotOffers`,
  `MountInSlot`, `SelectHull(hullId)`, `RevertToCurrentLoadout` and the
  `ClearSlot(slot, notify)` sound seam — all behaviour-neutral for the old
  screen. Hull availability beyond the current mask uses the side's reachable
  tech tree (`BucketCatalog.ReachableTechs`, the native `ttbmLocalUltimate`,
  `Igc/sideigc.cpp:119-206`). Native: `WinTrek/load.cpp:112-122,1568-1636,
  1656-1678,1714-1743`; tests
  `tests/Allegiance.ClientCore.MonoGame.Tests/LoadoutV2ModelTests.cs`; report
  `docs/reports/LOADOUT_V2_MODEL_P1010.md`.
- **Native sound dispatch (P871)** — the numeric `SoundID` space and the
  cue/loop routing: the generated `soundList` table
  (`src/Allegiance.Core/Audio/NativeSoundCatalog.Generated.cs`, rebuilt by
  `scripts/generate-sound-catalog.py`) plus the native gates and state machines
  (`src/Allegiance.ClientCore.Game/Audio/NativeSoundDispatch.cs`: StartSound,
  PlaySoundIf, PlaySoundEffect/offset/notification, gunner interior, MDL button
  sink) and the device mixer
  `src/Allegiance.ClientCore.Game/Audio/SoundManager.cs`. Native:
  `WinTrek/soundinit.cpp`, `WinTrek/trekigc.cpp:930-951,4955-4983`,
  `WinTrek/WinTrek.cpp:11271-11280`, `WinTrek/trekmdl.cpp:452-478`.
- **Own-ship afterburner loop (P1003)** — the boost bed is native's STATE loop,
  not a button echo: `src/Allegiance.ClientCore.Game/Audio/AfterburnerLoop.cs`
  holds the two conditions (`GetMountedPart(ET_Afterburner, 0) != NULL` and
  `AfterburnerPower() > 0`) and the mounted part's own interior/exterior
  `SoundID`s; `SoundManager.Update` maintains two `PlaySoundIf` slots and mutes
  the wrong bus by camera view. The power is the local
  `src/Allegiance.ClientCore/Flight/OwnShipSimulator.cs` `Power` ramp
  (`CafterburnerIGC::m_power`), fed by
  `src/Allegiance.ClientCore.Game/Game1.Prediction.cs` `ConfigureOwnBooster`. Native: `WinTrek/trekigc.cpp:820-825,1115-1130,
  1320-1322,1344-1347`; report `docs/reports/BOOSTER_SOUND_GATE_P1003.md`.
- **Sound templates and audio quality (P902)** — generic sample-aligned ASR
  (`src/Allegiance.ClientCore.Game/Audio/AsrSound.cs`), source/interval-cached
  repeating-fire PCM, multiplicative pitch and effect cones
  (`src/Allegiance.ClientCore.Game/Audio/SoundTemplates.cs`), with authored
  parameters in `src/Allegiance.ClientCore.Game/Audio/NativeSoundTemplateSettings.Generated.cs`
  (regenerated by `scripts/generate-client-sound-templates.py`).
  `src/Allegiance.ClientCore.Game/Audio/AudioVoice.cs` adapts regular voices and
  ASR playback: DesktopGL borrows a MonoGame OpenAL source and reuses three
  native buffers; mobile uses the framework streaming API.
  `src/Allegiance.ClientCore.Game/Audio/AudioDevice.cs` latches the shared
  SFX/music no-device fallback. Sound Options persists Low/Medium/High native
  software voice budgets (8/16/24 desired voices); OpenAL owns the device format.
  Native: `soundengine/soundtemplates.cpp:282-365,638-659,986-1367`,
  `soundengine/ds3dvirtualbuffer.cpp:41-133,764-804`,
  `soundengine/ds3dengine.cpp:492-550`, `effect/efsound.cpp:82-100`.
  Proof: `tools/p902-audio-proof/`; report: `docs/reports/P902_REPORT.md`.
- **Positional 3D sound (P893)** — the native DirectSound3D model for world
  sounds as pure math + a per-frame mix pass: native log rolloff from the
  per-family `ThreeDSound(minDistance)` values, Doppler from emitter/listener
  velocities, stereo pan from the camera basis, cones (ported, unused by
  artwork), and the −60 dB audibility radius feeding the voice budget. Key:
  `src/Allegiance.ClientCore.Game/Audio/Sound3D.cs` (`Sound3DModel`,
  `Native3DMix`, `Sound3DMix`), the 3D pass in
  `src/Allegiance.ClientCore.Game/Audio/SoundManager.cs`
  (`ApplyVoiceBudget`), listener feeds `Game1.FlightInput.cs` (velocity) /
  `Game1.Rendering.cs` (camera pose), option `IntroPreferences.Enable3DSound` +
  `OptionsMenuModel` Sound row. Native: `soundengine/ds3dvirtualbuffer.cpp:692-830`,
  `soundengine/ds3dbuffer.h:12-15`, `soundengine/ds3dengine.cpp:236-237`,
  `WinTrek/WinTrek.cpp:646-708`, `WinTrek/treksound.cpp:60-120`.
- **Voice captions (MA-016)** — the text of a voice line while it really plays; a port addition, off by default
  (Options → Sound, `IntroPreferences.VoiceCaptions`). `SoundManager` tells an `IVoiceLineListener` when a line starts,
  ends or is cut; `src/Allegiance.ClientCore.Game/Audio/VoiceCaptions.cs` holds the rules (two at most, urgent first,
  reading time, no text already on screen), `src/Allegiance.ClientCore.Game/Game1.VoiceCaptions.cs` decides where they
  may show, and `src/Allegiance.ClientCore.Game/Rendering/HudRenderer.VoiceCaptions.cs` draws them in both styles in
  room `HudTextLayout` finds free. The text ships as `src/Allegiance.ClientCore.MonoGame/Content/voice-captions.json`,
  generated from `docs/VOICE_LINES.md` by `scripts/generate-voice-captions.py`. Proof: `tools/ma016-caption-proof/`;
  report: `docs/reports/VOICE_CAPTIONS_MA016.md`.
- **Force feedback (P871)** — native `PlayFFEffect` producers and their gates:
  own-ship/gunner weapon fire, own collisions, credited damage with the impact
  direction, plus expiry/focus/disconnect stop and the settings toggle. Key:
  `src/Allegiance.ClientCore.Game/Audio/ForceFeedback.cs`,
  `Audio/MonoGameForceFeedback.cs`, `Game1.ForceFeedback.cs`,
  `IntroPreferences.EnableForceFeedback`, `OptionsMenuModel` (native
  `engine/dinput.cpp:1392-1445`, `WinTrek/trekigc.cpp:4296-4302,4985-4990`).
- **Asset preload (P871)** — core-type `Preload` requests wired to the content
  loader (model warm-up, `bmp` texture suffix, colour-key/mipmap scope). Key:
  `src/Allegiance.ClientCore.Game/Rendering/AssetPreload.cs`,
  `Game1.Preload.cs`; native `WinTrek/trekigc.cpp:4912-4937`.
- **Options menu tree** — the native root + Sound/Game/Chat submenus
  (`WinTrek.cpp:4429-4442`, `:4502-4590`). Key:
  `src/Allegiance.ClientCore.Game/OptionsMenuModel.cs`, driven by
  `Game1.BenchmarkSharing.cs` (`UpdateOptionsMenu`/`DrawPrivacySettings`).
- **New-game wizard (P871)** — server/core/map selection plus the game name and
  owner MissionParams draft, opening from Find Server (N). Key:
  `src/Allegiance.ClientCore.Game/Games/CreateGameWizard.cs`,
  `Games/LobbyGameClient.cs`, `Game1.CreateGame.cs`; native
  `WinTrek/newgamescreen.cpp:1034-1041`, `lobby/client.cpp:390-465`.
- **Server browser model** — the listing mirror, the eight native sort columns,
  the eleven game filters and the filter dialog (native `gamescreen.cpp`). Key:
  `src/Allegiance.ClientCore.Game/ServerListing.cs`, `LobbyGameSort.cs`,
  `LobbyGameMetadata.cs` (`GameParams`/`NativeGameTypes`), `Game1.Session.cs`.
- **Server browser line wrap (BR1)** — the sort-header bar, the bottom key
  hints and the password/remember line wrap BETWEEN hints (never inside one)
  when wider than a small window; the bottom band grows upwards and the GAME
  DETAILS panel ends above its grown top. Pure decisions in
  `src/Allegiance.ClientCore.Game/Connect/LobbyBandLayout.cs` (per-glyph
  advance width; the 14 px DejaVu Sans Mono HUD face bakes 8.43 px/glyph),
  wired in `Game1.Session.cs` (`DrawLobby`) with
  `Connect/ConnectScreenLayout.cs` (`DetailsBandTop`/`DetailsPanel` grown-band
  parameter); report: `docs/reports/BROWSER_LINES_BR1.md`.
- **Connect screen lift and panel line wrap (BR2)** — on the connect screen
  the password block lifts to end directly above the action-button row (the
  row never moves; at 1920x1080 the pre-BR2 line sits below the row, so the
  lift never fires and 1920 stays unchanged), and every details-panel line
  wider than the panel wraps BETWEEN WORDS, indented like its value (the
  ADDRESS line keeps BR1's own-line-then-"..." rule); the panel's page count
  counts the wrapped lines. Pure decisions in
  `src/Allegiance.ClientCore.Game/Connect/LobbyBandLayout.cs` (`Layout` block
  lift, `TermsBlockBottom`, `WrapDetailsLines`) and
  `Connect/ConnectScreenLayout.cs` (`ButtonsTop`/`ButtonRowHeight`); report:
  `docs/reports/CONNECT_SCREEN_BR2.md`.
- **Lobby availability and enrollment retry (P1004)** — native running-game
  joiner default, server aggregate/per-mission capacity, advisory team-slot status
  and truthful HTTP/transport/empty/filter messages in
  `src/Allegiance.Server/Server.MissionParams.cs`,
  `src/Allegiance.Server/LobbyHeartbeat.cs`,
  `src/Allegiance.ClientCore.Game/ServerListing.cs` and
  `src/Allegiance.ClientCore.Game/LobbyBrowserStatus.cs`. P808a enrollment expiry
  and failures back off to an hour; approved credentials retain their existing path.
  Both-style browser capture harness: `tools/p1004-lobby-proof/`; report:
  `docs/reports/LOBBY_LISTING_SLOTS_P1004.md`.
- **Lobby URL precedence (P947)** — the lobby directory URL is resolved once at
  startup with the precedence explicit `--lobby` (this session) > saved connect
  profile / player.json preferences > `ServerListing.LobbyUrlDefault`, then read
  by every consumer (host internet form, Play Online fetch, directory chat,
  career/identity, new-game wizard, P944 join targets) with a one-time
  `[lobby] using … (from …)` startup log. Key:
  `src/Allegiance.ClientCore.Game/LobbyUrl.cs`, the resolution in the
  `Game1` constructor (`Game1.cs`), `Game1.DirectoryChat.cs`.
- **Chat composer / compose recipients** — the five native compose states and
  the recipient a compose sends to. Key:
  `src/Allegiance.ClientCore.Game/Rendering/ComposeMachine.cs`,
  `Rendering/ChatTargetLogic.cs`, `Rendering/ChatSubjects.cs` (the native
  `ChatSubject` ship list: individual/group picks, shift-toggle, drag group),
  `Rendering/ChatSendPlan.cs` (one chat per subject for a group).
  *Native:* `WinTrek/console.cpp:66-455,1448-1507,2078-2193`; reports P456/P784/P818.
- **Team-lobby chat pane** — the native `ChatListPane` filter rules (players-only,
  lobby channel set, Filter Chats To All). Key:
  `src/Allegiance.ClientCore.Game/Rendering/ChatPaneModel.cs`,
  `Rendering/ChatTargetLogic.cs`, `Game1.Panes.cs`
  (`UpdateReadyCheck`/`DrawReadyCheckChat`).
- **Team screen / team-lobby pool (P864d)** — the port's TEAM SCREEN is the
  side-select overlay before admission and the ready-check overlay once seated;
  both now list the mission team lobby ("Not on a team", native
  `clintlib/clintlib.h:571`) **by name** with native's per-player status column
  (`WinTrek/teamscreen.cpp:378-386` team count, `:470-510` player rows,
  `:1330-1335` lobby row in the team list). Who is in the lobby comes from the
  normal player-info traffic — ships whose `ShipEntity.SideId` is
  `SIDE_TEAMLOBBY` (-2), named by `PLAYERINFO(10)`/`EXPORT(26)` and moved by
  `QUIT_SIDE(126)`/`JOIN_SIDE(125)`. Key:
  `src/Allegiance.ClientCore/State/ClientWorld.Lobby.cs`
  (`SideTeamLobby`, `TeamLobbyMembers()`, `SideHumanCount()` = native
  `SideNumPlayers`), `src/Allegiance.ClientCore.Game/Rendering/SideSelectLayout.cs`,
  `Rendering/ReadyCheckLayout.cs`, `Rendering/ReadyCheckRoster.cs`
  (`GatherLobby`), `Game1.Panes.cs` (`DrawSideSelect`/`DrawReadyCheck`) and
  `Game1.FlightInput.cs` (a player parked on -2 is routed to the team screen). A
  lobby player requests a side with Enter (`POSITIONREQ`), a team leader accepts
  a waiting player with A (`POSITIONACK`); the team lobby also offers the
  owner's R (randomize) and the leader's O/U/N/H controls. Server half:
  `src/Allegiance.Server/Server.Lobby.cs` `SendSideRoster` sends the native
  join-time player list (`SendLobbyMissionInfo`, `FedSrv/fsmission.cpp:3940-3971`)
  to a peer still choosing a side. Proof: `tools/p864d-teamlobby-proof/`, report
  `docs/reports/P864d_REPORT.md`. *Native:* `WinTrek/teamscreen.cpp`.
- **Host editing (P853b)** — the pre-game team lobby's two host affordances, the
  client half of P853's wire: the side leader's **team name** (native
  `TeamSettingsDialogPopup`, `WinTrek/teamscreen.cpp:856-1104` →
  `FM_CS_SET_TEAM_INFO(15)` with `squadID = NA`) and the mission owner's **game
  settings** form (native `NewGameScreen`, `WinTrek/newgamescreen.cpp:1034-1130`
  → `FM_CS_MISSIONPARAMS(113)`, validated client-side with the shared
  `MissionParamsMsg.Invalid(true)`). Rules live in
  `src/Allegiance.ClientCore/State/TeamNameEdit.cs` and
  `src/Allegiance.ClientCore/State/MissionSettingsForm.cs`; rows in
  `src/Allegiance.ClientCore.Game/Rendering/TeamNameEditLayout.cs`,
  `Rendering/MissionSettingsFormLayout.cs`; wiring in `Game1.Panes.cs`
  (`UpdateReadyCheck`, `HandleTeamNameEditKeys`, `HandleMissionSettingsKeys`) and
  `Game1.Session.cs` (`OnTextInput` text entry). The form starts from the whole
  `MissionParams` block the server advertises in `MISSIONDEF(38)`
  (`src/Allegiance.Core/Wire/MissionDef.cs` `Params`,
  `src/Allegiance.ClientCore/State/MissionInfo.cs` `Params`). Keys: T / G. Proof:
  `tools/p853b-hostedit-proof/`, report `docs/reports/P853B_REPORT.md`.
- **Input** — keyboard/mouse/joystick/gamepad rebindable.
  `src/Allegiance.ClientCore.Game/Game1.FlightInput.cs`, `Game1.KeyBind.cs`.
  P941/P949 **input layouts**: `Rendering/InputLayouts.cs` is the two selectable
  default presets — `InputLayout.Port` (the port's keyboard flight scheme:
  W/S/A/D + arrow steering, the fresh-profile default since P949) and
  `InputLayout.Native` ("Classic Allegiance", native's `defaultinputmap.mdl`
  keyboard table plus its mouse/wheel map, whose stock table binds no steering
  key so it flies with the mouse/joystick). `Rendering/InputBindings.cs`
  (`ActionMap`) resolves the live map from the selected layout, including native
  mouse/wheel bindings (`MouseButtonBinding`). Persistence is
  `Rendering/KeyBindingStore.cs` (`keymap.json`:
  `{"layout":...,"bindings":{...}}`; a fresh profile writes nothing until the
  player changes a binding, and a legacy flat file loads as the Port layout).
  `Rendering/ControlHint.cs` is the one-time fresh-profile keys hint (60 s or any
  key, persisted as `HudSettings.ControlHintSeen`). Training prompts that name a
  key are audited against the Classic preset by
  `src/Allegiance.ClientCore/Training/TrainingPromptAudit.cs`.
- **Joystick hats and per-device profiles (MA-014)** — every connected joystick is
  sampled once per update in `Game1.FlightInput.cs` (`CurrentJoystickFrame`) and
  resolved against device profiles by a case-insensitive part of the device name
  (`JoystickBindingResolver`, `JoystickDeviceProfile` in
  `src/Allegiance.ClientCore.Game/Flight/JoystickBindings.cs`; a player file
  `joystick.json` beside `player.json` adds profiles that win over the
  built-in ones). Roles bind to an axis plus invert flag, commands to a button
  (`JoystickButtonBinding`), to an axis past a threshold (`JoystickAxisCommandBinding`)
  or to a hat position (`JoystickHatBinding`). A hat's eight directions plus centre
  are virtual buttons named `hat0_up`, `hat0_upright`, … `hat0_center`
  (`JoystickHatDirection`, `JoystickHatButtons.Name`; a diagonal holds only its own
  position), and a hat that reads a direction at rest holds nothing until it has left
  it — the same rule as a button held at start (`Armed`). Native anchor: a hat is
  "Hat as Buttons", axis output 5 turned into four virtual buttons
  (`WinTrek/trekinput.cpp:976-1002`), bound with a negative `buttonCommandMap` index
  (`trekinput.cpp:696-701`). Tests: `JoystickBindingResolverTests`. Survey and
  decisions: `knowledge/joystick-input.md`.
- **Joystick page (MA-013)** — J on the F6 Controls screen, with a joystick
  connected: devices, the profile each one uses, live values, and binding by moving
  or pressing. `JoystickBindingPage`
  (`src/Allegiance.ClientCore.Game/Flight/JoystickBindingPage.cs`) is the shared
  model, `JoystickFrame`
  (`src/Allegiance.ClientCore.Game/Rendering/Screens/JoystickPageFrame.cs`) the panel
  every HUD style draws, `src/Allegiance.ClientCore.Game/Game1.JoystickPage.cs` the keys.
  `JoystickBindingStore`
  (`src/Allegiance.ClientCore.Game/Flight/JoystickBindingStore.cs`) saves
  `joystick.json`: only the changed values are edited (`JoystickJsonText` in
  `src/Allegiance.ClientCore.Game/Flight/JoystickJsonText.cs`), so comments and unknown
  fields stay, the write is atomic, and the previous file is `joystick.json.bak`. An axis can
  have its own `deadZone`. `Game1.JoystickSource` puts fake devices in for tests.
  Native anchor: `InputMapPopup` (`WinTrek/trekinput.cpp:1631`). Tests:
  `MA013JoystickPageTests`; real-game proof: `tools/ma013-joystick-proof/`.
- **Relative mouse capture (P950)** — SDL2 relative pixel deltas for mouse flight
  and spectator free-look, with centre-warp fallback in
  `src/Allegiance.ClientCore.Game/Flight/RelativeMouse.cs`. Capture ownership and
  UI/focus/exit release live in `src/Allegiance.ClientCore.Game/Game1.RelativeMouse.cs`;
  virtual-stick response settings stay in `src/Allegiance.ClientCore.Game/Flight/MouseFlightController.cs`.
  Native intent: `effect/efimage.cpp:182-209`, `engine/camera.cpp:408-425`;
  platform adaptation and proof: `docs/reports/RELATIVE_MOUSE_P950.md`.
- **Mouse-flight options (P948)** — native's persisted `FlipY` (invert mouse Y)
  and `MouseSensitivity` (default 0.6, 0.01 steps within [0.1, 2.0]) live in the
  player's `player.json` beside the other client options
  (`src/Allegiance.ClientCore.Game/IntroPreferences.cs`, `Normalize`) and drive
  `src/Allegiance.ClientCore.Game/Flight/MouseFlightController.cs`. The pure
  apply/step/label/key-repeat/notice rules are in
  `src/Allegiance.ClientCore.Game/Flight/MouseOptions.cs`; the wiring (startup
  load, save-on-change, the Ctrl+F6 settings rows and the in-flight
  `InvertMouse`/`MouseSensitivityUp/Down` actions) is
  `Game1.MouseOptions.cs`, and the intro Options → Game Options → Mouse Options
  page is `OptionsMenuModel.cs`. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P948MouseOptionsTests.cs`.
  Report: `docs/reports/MOUSE_OPTIONS_P948.md`.
- **Hosting page, only host, `--serve` (HO1)** — the choices and how each changes: `src/Allegiance.SinglePlayer/HostSetup.cs`,
  used by the menu's `HostLanScreenModel`, the start window's page (`src/Allegiance.ClientCore.Game/Game1.StartHost.cs`)
  and the command line (`src/Allegiance.SinglePlayer/ServeCommand.cs`). A game nobody here plays in is
  `SkirmishOptions.HostOnly`, run and watched by `src/Allegiance.SinglePlayer/HostedGame.cs`; what it knows comes from
  `src/Allegiance.SinglePlayer/SkirmishHost.Hosting.cs` and `Server.DescribeHostedMatch`
  (`src/Allegiance.Server/Server.LanHost.cs`). Advice about sizes: `src/Allegiance.SinglePlayer/HostAdvice.cs`. Tests:
  `tests/Allegiance.ClientCore.Tests/HO1HostTests.cs`; report: `docs/reports/HOST_TAB_HO1.md`.
- **Host LAN game (P901)** — explicit `SkirmishOptions.HostLan` exposes the embedded server
  on TCP+UDP with discovery; offline defaults remain loopback/ephemeral. Shared setup:
  `src/Allegiance.SinglePlayer/HostLanScreenModel.cs`,
  `src/Allegiance.ClientCore.Game/Game1.HostLan.cs`; owned shutdown:
  `src/Allegiance.Server/Server.LanHost.cs`. Friends join beside fixed bots with native
  numeric team balance, including the native low-rank allowance. Passwords use the
  ordinary mission join gate. Tests: `tests/Allegiance.ClientCore.Tests/P901LanHostTests.cs`;
  process/window proof: `tools/p901-lan-proof/Program.cs`; native intent:
  `docs/parity/p901-lan-host.csv`; report:
  `docs/reports/P901_REPORT.md`.
- **Internet player hosting / NAT traversal (P936, port extension)** — explicit
  `SkirmishOptions.HostInternet` uses the shared host screen and
  `src/Allegiance.SinglePlayer/InternetHostPublisher.cs` to publish and refresh a
  20-second player listing. The default-off lobby observers in
  `src/Allegiance.Lobby/NatBindingResponder.cs` / `src/Allegiance.Lobby/NatObservationStore.cs`
  issue endpoint reception receipts; `src/Allegiance.Lobby/PunchSignaling.cs`
  introduces only observed endpoints. `src/Allegiance.Core/Transport/StunBinding.cs`,
  `src/Allegiance.Core/Transport/UdpTransport.Traversal.cs` and
  `src/Allegiance.Core/Transport/NatTraversalClient.cs` share the game socket for
  discovery, bounded probes and normal UDP join. Two lobby ports detect changed
  mappings; no relay, router mapping or public STUN dependency. Local NAT shims:
  `tests/_shared/P936NatShim.cs`. Report: `NAT_TRAVERSAL_P936.md`.
- **Expansion core in Skirmish (P1160b)** — an *expansion core* is an installed `.igc` that keeps every object of
  `PCore001.igc` and adds at least one race. `src/Allegiance.Core/Content/ExpansionCore.cs` recognises it by content,
  never by name, and lists the files it needs. `src/Allegiance.SinglePlayer/SkirmishCore.cs` is the choice a match runs
  on (races, file check); the Content row in `src/Allegiance.SinglePlayer/SkirmishScreenModel.cs` exists only when one is
  installed. The host names the core to its bots (`ALLEGIANCE_BOT_STATIC_CORE`), and `Catalog.RepresentativeCore` /
  `Catalog.ExpansionOf` in `tools/allegiance-mcp/Catalog.cs` follow it for the run. An expansion race prefers its own
  fighter and guns (`tools/allegiance-mcp/TechLoadoutSelector.cs`); stock choices are pinned by
  `tests/Allegiance.ClientCore.Tests/P1160BLoadoutChoiceTests.cs`. Report: `docs/reports/EXPANSION_CORE_SKIRMISH_P1160B.md`.
- **Crystal pack (P1191)** — one folder with an expansion core, its models and `pack.json` (name, size and SHA-256 of each
  file), installed in `packs/crystal` beside `player.json` or named by `ALLEGIANCE_CRYSTAL_PACK_PATH`.
  `src/Allegiance.Core/Content/ExpansionPack.cs` is the only reader: it checks everything, loads all or nothing, and refuses a
  pack that brings a file the artwork folder has. `ExpansionPack.Locate` is how server, client core cache, hashes and bots
  find a file; `src/Allegiance.ClientCore.Game/Assets/ExpansionPackAssetSource.cs` is the drawing layer, **under** the
  artwork. The server uses the pack's `.cvh` only when its core came from the pack. Players see core and models as one item
  (`GameTermsCheck.Items`); the wire keeps two. Builder: `tools/build-crystal-pack.sh`. Player guide: `docs/CRYSTAL_PACK.md`;
  tests: `tests/Allegiance.ClientCore.Tests/P1191PackTests.cs`; report: `docs/reports/CRYSTAL_PACK_P1191.md`.
- **Skirmish (offline single player)** — `src/Allegiance.SinglePlayer/`
  (`SkirmishHost.cs`, `SkirmishOptions.cs`), hosted from `Game1.Skirmish.cs`.
  All local start paths await the previous stop owner. Run-file retention and
  redirected stderr draining live in `src/Allegiance.SinglePlayer/SkirmishRunFiles.cs`.
  Timing and retention evidence are in `docs/reports/SKIRMISH_STOP_CLEANUP_P1093.md`.
  Decision health in `tools/allegiance-mcp/BotManager.cs` counts consecutive failed
  worker passes and individual bot decisions. The skirmish heartbeat reports the
  worst worker streak and the affected bots. A recoverable host warning appears at
  three failures. Proof in `docs/reports/BOT_DECISION_HEALTH_P1095.md`.
- **Bot health: late, silent, stopped (SW1)** — `SkirmishBotsHealth` in
  `tools/allegiance-mcp/WorkerSupervisor.Health.cs`, sent with every skirmish heartbeat.
  *Slow* keeps the last known numbers and shows nothing; *NotAnswering* (60 s,
  `SkirmishBotsHost.AnswerLimit`) shows a message that ends with the next good answer;
  *Recovering* shows a notice; only *Stopped* is final and fails pending commands. A late
  question stays open, so its answer still counts. Proof tools: `tools/sw1-bot-health-proof/`
  (timings), `tools/sw1-message-proof/` (window). Report: `docs/reports/BOT_WORKER_MESSAGE_SW1.md`.
- **Skirmish bots in-process (P1114)** — `SkirmishOptions.InProcessBots` (default off,
  `ALLEGIANCE_SKIRMISH_INPROC=1` for tests) hosts the bot driver on threads in the game
  process instead of launching the `allegiance-mcp` child. The library entry point is
  `tools/allegiance-mcp/SkirmishBotsHost.cs` (`StartAsync(options, observer, focus, ct)`,
  one `InProcessWorker` over a `BotManager`); the executable's arguments and stdio
  protocol are unchanged. Configuration that crossed the boundary as arguments and
  environment variables is one `SkirmishDriverOptions` record resolved through
  `tools/allegiance-mcp/DriverEnvironment.cs`. Parity evidence:
  `docs/reports/SKIRMISH_INPROC_BOTS_P1114.md`.
- **Offline skirmish on the Android/Quest panel (P1116)** — `SkirmishOptions.OfflinePanel`
  selects `SkirmishProfile.Panel` (`src/Allegiance.SinglePlayer/SkirmishProfile.cs`):
  2v2 default, 4v4 maximum offered, one in-process bot worker, three cores reserved for
  render/server/OS and at most two decision threads (`SkirmishBudget.ComputeThreads`).
  The panel hides the LAN menu rows (`IntroScreenModel.Entries`), lands on the skirmish
  setup screen and taps the setup rows with the headset pointer. The server reads artwork
  from a filesystem root, so the APK's server set (`ServerAssetSet`) is extracted into
  app-private storage by `src/Allegiance.ClientCore.Android/ServerArtworkExtractor.cs`
  (versioned by a fingerprint; packed by `scripts/pack-android-assets.sh`). The APK's artwork set is
  the shared player-bundle list `packaging/artwork-manifest.txt` (P1119), guarded by
  `tests/Allegiance.Core.Tests/AndroidArtworkPackTests.cs`. Lifecycle:
  `src/Allegiance.SinglePlayer/SkirmishLifecycleModel.cs` (pause on background, resume on
  foreground, stop on destroy). Offline contract: `src/Allegiance.SinglePlayer/SkirmishOfflinePolicy.cs`. The
  ASP.NET-free boot seam is `src/Allegiance.Server/Transport/WebSocketTransportFactory.cs`.
  Report: `docs/reports/QUEST_Q4_OFFLINE_SKIRMISH_P1116.md`.
- **Skirmish start and Quick Skirmish (SS2)** — `SkirmishOptions.Start` (flying a scout, hangar, watching) and
  `SkirmishOptions.PlayerSide` / `OnDrawnSide` (the drawn side; `ALLEGIANCE_SKIRMISH_SIDE` fixes it) in
  `src/Allegiance.SinglePlayer/SkirmishOptions.cs`. `src/Allegiance.ClientCore.Game/ScoutStartRun.cs` buys and launches the
  scout with ordinary client messages once the server says the match runs; `src/Allegiance.SinglePlayer/SkirmishScout.cs`
  says which hull is a scout. The main menu row, its size and the ready screen's line are in
  `src/Allegiance.ClientCore.Game/Game1.SkirmishStart.cs`; `IntroScreenModel.MainLayout` is the menu's geometry with that
  row's width and arrows. The bots learn the player's side through `--player-side` and
  `SkirmishDriverOptions.CommanderSide` (`tools/allegiance-mcp/SkirmishDriverOptions.cs`). Proof:
  `tools/ss2-start-proof/`; report: `docs/reports/SKIRMISH_START_SS2.md`.
- **Skirmish spectator observation (P1099)** — `src/Allegiance.SinglePlayer/SkirmishObservationSampler.cs`
  captures a coherent local sample under the embedded tick gate and assembles the ordered
  frame after release. Warp/rock membership uses the sector's terrain revision. Station
  membership, identity and live damage are sampled independently.
  `src/Allegiance.ClientCore/State/ClientWorld.LocalObserver.cs` applies ordered frames.
  Evidence is in `docs/reports/OBSERVER_EXPORT_COST_P1099.md`.
- **Station attack alerts (P1007)** — `src/Allegiance.Core/Sim/Station.cs`
  raises damage notifications after friendly immunity, experience scaling and
  shield eligibility; `src/Allegiance.Server/Server.Combat.cs` sends the native
  defending-team/allies chat and station voice, strictly more than ten seconds
  after creation or the last report. Collision flags stay intact in
  `src/Allegiance.Core/Model/Sector.cs`. Native: `Igc/stationIGC.cpp:83,126-169`,
  `Igc/igc.h:558-564`, `FedSrv/FedSrv.CPP:12183-12233`.
  The production-host audit is `tools/p1007-skirmish-proof/Program.cs`;
  report: `docs/reports/SKIRMISH_GARRISON_ALERT_P1007.md`.
- **Conquest baseline (MA-033)** — how often and how fast bots finish a match. `tools/conquest-baseline.py` plays the
  fixed matches of `tools/conquest-baseline-set.json` without a window on the Skirmish host
  (`tools/p1007-skirmish-proof/MatchRun.cs` observes one whole match), writes a CSV, and compares two runs against the
  measured spread. *Conquest* = a side lost its last restart base; *strike* = a `[strike] … commit` line of the bots;
  *failed* = the server did not see that base fall to that side within 300 s. Report: `docs/reports/CONQUEST_BASELINE_MA033.md`.
- **Training** — the native training missions. `src/Allegiance.SinglePlayer/Training/`.
  P785 completion: the client joins its embedded host over loopback
  (`Game1.Training.cs`), the mission clock is `TrainingClock` (port of
  `zlib/ztime.cpp`, pause + debug clock shift) in
  `src/Allegiance.ClientCore/Training/`, and the pre/post slideshows are
  `SlideshowModel` + `TrainingSlideData` (native slides from the artwork corpus's
  tm_*.mdl) driven by `Game1.IntroScreen.cs`'s TrainingSlideshow view.
  P873 binds loopback login to the host trainee through `ShipSpawner`, defers the
  script until an airborne player pose is replicated, logs nested goal paths, and
  maps mission-local voice ids in `src/Allegiance.ClientCore/Training/TrainingSoundCatalog.cs`.
  Certification (including live binding gaps): `docs/parity/training-matrix.csv`,
  `tools/p873-training-audit.py`, `docs/reports/P873_REPORT.md`.
  Native training authoring commands (asteroid TSV and narration comments):
  `tools/p873-training-tools.py`.
- **First Flight (MA-008)** — the port-made first lesson, above the native list and outside native parity counts.
  Id `PortFirstFlight` (101) in `src/Allegiance.ClientCore/Training/TrainingMissionIds.cs`; script (launch, throttle,
  turn, shoot, dock) in `src/Allegiance.ClientCore/Training/FirstFlight.cs`; text in
  `src/Allegiance.ClientCore/Training/FirstFlightPrompts.cs`, named from the live bindings and listed in
  `TrainingPromptAudit.FirstFlight`. The host starts it docked on `training_1.igc`
  (`src/Allegiance.SinglePlayer/Training/TrainingHost.cs`).
  `src/Allegiance.ClientCore.Game/Game1.FirstFlight.cs` draws the full instruction (`DrawFirstFlightPrompt`) and owns the
  **hand-off** screen (`TrainingHandoffModel`: Easy skirmish / back), which never saves the skirmish options.
  `TrainingController.NativeKeys` is false for it: the player keeps the bound keys, where native lessons use native keys.
  Window proof: `tools/p912-training-proof/FirstFlightWindow.cs`. Report: `docs/reports/FIRST_FLIGHT_MA008.md`.
- **Training test isolation (P1049b)** — shared process-global input/keymap state
  is isolated by `tests/Allegiance.ClientCore.Tests/TrainingTestCollection.cs`;
  `tests/Allegiance.ClientCore.MonoGame.Tests/Allegiance.ClientCore.MonoGame.Tests.csproj`
  links that nonparallel collection definition. Jet console/palette training
  harnesses join it too. Evidence: `docs/reports/CI_FAST_TIMING_P1049.md` (P1049b).
- **Training slideshow artwork (P943)** — the native slide images, not just captions.
  Each mission's `tm_*.mdl` (native namespace table `SlideshowNamespaces`,
  `WinTrek/WinTrek.cpp:2473-2522`) is parsed by
  `src/Allegiance.ClientCore/Training/SlideshowScript.cs` (the slides list:
  `ImportImage`/`GroupImage`/`TranslateImage`/`StringImage`/`Point`, plus the narration
  comment block above each slide); `src/Allegiance.ClientCore/Training/SlideshowLayout.cs`
  evaluates it at the native 800×600 y-up layout (GroupImage paints its first child
  last, StringImage hangs below its point) and
  `src/Allegiance.ClientCore.Game/Game1.Slideshow.cs` draws it through
  `src/Allegiance.ClientCore.Game/Rendering/SlideshowArt.cs`, scaled to the window.
  A slide whose bitmap is absent falls back to its narration caption. Tests:
  `tests/Allegiance.ClientCore.Tests/P943SlideshowScriptTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P943SlideshowArtTests.cs`; captures:
  `docs/reports/P943_assets/`; report: `docs/reports/P943_REPORT.md`.
- **Local training lifecycle (P882a)** — `ITrainingLifecycleSite` in
  `src/Allegiance.ClientCore/Training/ITrainingLifecycleSite.cs` separates setup,
  authoritative respawn presence and death recovery from action/condition bindings.
  `src/Allegiance.SinglePlayer/Training/TrainingHost.Lifecycle.cs` supplies real
  equipment and queued death/last-base events; `Mission.IsTraining` keeps the lesson
  graph in charge of completion. Normal translated keys pass through
  `src/Allegiance.ClientCore.Game/Training/TrainingInputGate.cs` before handlers in
  both HUD styles. Mission5 starts docked; other lessons start airborne.
  Certification and remaining gaps: `docs/reports/P882a_REPORT.md`.
- **Training site state and drone recipes (P909)** —
  `src/Allegiance.ClientCore.Game/Training/ClientTrainingSite.cs` binds command
  selection, viewed cluster, quick-chat acknowledgement, equipment and native camera ids
  to the real client; independent key latches live in
  `src/Allegiance.ClientCore/Training/SiteConditions.cs`.
  `src/Allegiance.SinglePlayer/Training/TrainingHost.Bindings.cs` applies native
  tech substitutions, expendable base data, requested-ship turn math and rolled spawn orientation; Mission6/10
  use the live carrier-relative recipes. Live registries and fractions feed shared
  geometry/scanner predicates. Unused native sound/turn primitives are in
  `src/Allegiance.ClientCore/Training/AdditionalPrimitives.cs`.
  Both-style loopback tests: `tests/Allegiance.ClientCore.MonoGame.Tests/P909TrainingBindingsTests.cs`.
  Exact remaining gaps and the native caller audit: `docs/reports/P909_REPORT.md`.
- **Training command ownership and saved loadouts (P918)** — all four training
  command slots acquire/release native buoy consumers and rebuild typed execution
  goals while preserving the other slots in
  `src/Allegiance.Core/Sim/Ship.CommandSlots.cs`; `src/Allegiance.Core/Sim/Buoy.cs`
  owns the visible flag, 20/2 radii and last-consumer retirement. Death,
  replacement, NPC cluster completion, trainee arrived-cluster orders,
  side-quit Reset and mission exit share this path. Legacy training arrival
  also calls the ship's shared completion API. Ordinary server command chat
  also finalizes through it (`src/Allegiance.Server/Server.ShipCommands.cs`).
  Multiplayer drones write the same accepted slot and cascade current+plan
  (native `Igc/shipIGC.h:766-773`; P1141), so a new order re-translates the plan
  and drops the execution goal it replaced; buoy materialization keeps its lazy
  Goto ownership.
  `src/Allegiance.SinglePlayer/Training/TrainingHost.Loadouts.cs` caches native
  base-hull loadouts for local carrier resupply; cargo mounts come from hold
  indices. Both HUDs draw the same native decal through
  `src/Allegiance.ClientCore.Game/Game1.TrainingRendering.cs`.
  Native: `Igc/shipIGC.h:731-782`, `Igc/buoyigc.h:67-88`,
  `clintlib/clintlib.h:1437-1477,1640-1724`. Proof:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P918TrainingOrderTests.cs`,
  `tests/Allegiance.Core.Tests/P918CommandSlotsTests.cs`,
  `tools/p918-training-proof/`; report: `docs/reports/P918_REPORT.md`.
- **Arena order policy and combat waves (P911)** — shared native Practice Arena /
  Free Flight targeting, assistance, pursuit and hidden patrol buoys in
  `src/Allegiance.SinglePlayer/Training/TrainingHost.Arena.cs`, reached through
  the optional `ServerHost.HandlePickDefaultOrder` callback. The live plan reader
  `src/Allegiance.Core/Sim/Ship.CommandPlan.cs` preserves the distinction between
  accepted orders and navigation-created plan buoys. Arena movement and mounted
  recipes run in the real simulation; headless and connected client tests reach
  49 projectile deaths with the controlled range fixture
  `tests/_shared/P911ArenaFiringRange.cs`. Respawn removal releases deferred buoy
  holds. Native: `training/mission6.cpp:82-287`, `training/mission10.cpp:78-283`,
  `Igc/shipIGC.h:707-718,2438`. Non-training tick comparison:
  `tools/p911-arena-proof/`; original parity audit:
  `docs/reports/P911_REPORT.md`.
- **Arena patrol pickables (P933)** — `src/Allegiance.Core/Model/Sector.Pickables.cs`
  retains mixed cluster-entry order and live identities; `src/Allegiance.Core/Model/MissionMap.cs`
  preserves imported map record order. Hidden/visible and navigation buoys share
  the list through `src/Allegiance.Core/Model/Mission.Registry.cs`. The arena
  correction in `src/Allegiance.SinglePlayer/Training/TrainingHost.Arena.cs` includes
  missiles/treasures/buoys and excludes the choosing ship's own missiles by
  launcher identity. Coincident centers use native retail's zero return without
  its debug assertion. Native: `Igc/clusterIGC.cpp:500-518,539-551`,
  `training/mission6.cpp:248-266`, `training/mission10.cpp:244-262`,
  `zlib/vector.h:97-108`, `zlib/zassert.h:54,67`. Regression and live M6/M10 proof:
  `tests/Allegiance.ClientCore.Tests/P933TrainingPatrolTests.cs`; report:
  `docs/reports/P933_REPORT.md`. Closes the three P911 patrol-dependent gaps.
- **Training client integration (P910)** — local IGC death/station events and
  chat recipient/default-drone hooks bind through
  `src/Allegiance.ClientCore.Game/Training/TrainingRuntime.cs` and
  `src/Allegiance.SinglePlayer/Training/TrainingHost.Chat.cs`; mission-specific
  queued-order timeout stays in `src/Allegiance.Server/Server.ShipCommands.cs`.
  `src/Allegiance.ClientCore.Game/Game1.TrainingIntegration.cs` owns HUD/keymap
  restoration, modal quit and all exit cleanup for both styles. The chooser
  remembers its next lesson; native `-training` starts Free Flight. Real-window
  proof: `tools/p910-training-proof/`; row audit and remaining gaps:
  `docs/reports/P910_REPORT.md`.
- **Training loadout transactions (P932)** — station default reapplication in
  `src/Allegiance.SinglePlayer/Training/TrainingHost.Lifecycle.cs` samples the
  hull plus equipment/cargo resale value before clearing cargo. Local hangar
  purchases run synchronously through
  `src/Allegiance.SinglePlayer/Training/TrainingHost.Purchase.cs` and
  `src/Allegiance.ClientCore.Game/Game1.Hangar.cs`; the shared
  `src/Allegiance.ClientCore/Session/ConnectionSession.cs` completion event runs
  after equipment installation and before optional station launch. Both HUD
  styles use this transaction; multiplayer keeps its request/ACK path. Native:
  `training/trainingmission.cpp:810-854`, `clintlib/clintlib.cpp:1731-1744`.
  M3's station cargo fills before the missile filler; removing its mounted
  magazine leaves no spare for lesson 9 (native authored-loadout bug).
  Proof: `tests/Allegiance.ClientCore.MonoGame.Tests/P932TrainingLoadoutTests.cs`;
  Both-style window proof: `tools/p910-training-proof/` (`purchase` mode);
  report: `docs/reports/P932_REPORT.md`.
- **Training enemy ThingSite latch (P934)** — local training binds the trainee's
  side to two visibility slots in `src/Allegiance.Core/Sim/SideVisibilityState.cs`;
  `src/Allegiance.Core/Model/Sector.TrainingVisibility.cs` maintains the shared
  enemy eye, predictable knowledge and retained spotter identity. Every other
  side reads/writes that same enemy slot; multiplayer keeps independent sides.
  Native: `WinTrek/trekigc.cpp:1996-2010,2172-2249`. Nanite wingmen are exempt
  from damage retreat; targetless support uses the ordinary default-order path,
  including the accepted attack slot in `src/Allegiance.Core/Sim/Ship.cs`.
  Native: `Igc/shipIGC.cpp:1730-1747`, `Igc/shipIGC.h:2436-2459`.
  Both-style wire regressions:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P934TrainingVisibilityBindingTests.cs`;
  real-window captures: `tools/p934-training-proof/`; audit:
  `docs/reports/P934_REPORT.md` (TRN-0215 corrects an unsupported flee claim).
- **Basic Flight input and narration proof (P940)** — the real-window pilot in
  `src/Allegiance.ClientCore.Game/Game1.TrainingProof.BasicFlight.cs` checks native
  staged locks through actual keyboard/mouse handlers, both backslash variants,
  wheel and SPACE, then real docking in both HUD styles. Shared prompt-key routing
  lives in `src/Allegiance.ClientCore.Game/Game1.Training.cs`; the demo reset is in
  `src/Allegiance.ClientCore/Training/Mission2.cs`. Connected M2/M3 share simulation
  movement in `src/Allegiance.SinglePlayer/Training/TrainingHost.cs`.
  `src/Allegiance.ClientCore.Game/Training/TrainingRuntime.cs` and
  `src/Allegiance.ClientCore.Game/Training/ClientTrainingSite.cs` serialize native
  action lists with the host tick, preserving client-before-host lock order.
  `src/Allegiance.ClientCore.Game/Audio/TrainingVoicePcm.cs` decodes installed
  Vorbis narration for the sound manager's ordinary completion detection. The M3
  pilot in `src/Allegiance.ClientCore.Game/Game1.TrainingProof.cs` aims with real
  mouse deltas and fires at the native demonstration/kill gates, conserving ammo
  while the restored narration plays (`training/mission3.cpp:717-723,875-882`).
  Older loopback drivers in `tests/Allegiance.ClientCore.MonoGame.Tests/P881aTrainingMissionsTests.cs`
  bind the M2 client autopilot callback and damp the M3 bay approach through real wire controls.
  Proofs: `tools/p912-training-proof/`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P940BasicFlightInputTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P912TrainingWindowTests.cs`.
  Native: `training/mission2.cpp:157-163,298-301,391-396,516-521,585-613,725-765`,
  `training/playsoundaction.cpp:35-43`. Report: `docs/reports/P940_REPORT.md`.
  P1050 pins native waiting-player reminder timing/count without a window in
  `tests/Allegiance.ClientCore.Tests/TrainingMission2Tests.cs`; emission-time
  prompt/voice/goal receipts and the strict window oracle live in
  `tools/p912-training-proof/BasicFlightTrace.cs`. Native M2's keyboard booster
  reminder plays its initially muted wrong-key voice (`mission2.cpp:746-748`, a
  native bug); the port keeps P941's correction and repeats the on-screen text
  instead, on the native timer. Report: `docs/reports/TRAINING_REMINDERS_P1050.md`.
- **Order steps with a dead target (P1173)** — a lesson step that waits for an order about a ship uses
  `CreateOrderOrTargetDeadCondition` in `src/Allegiance.ClientCore/Training/TrainingMission.cs`, so it also passes once
  that ship is dead. Port addition: native waits for ever (`training/mission5.cpp:556`, `training/mission4.cpp:928,1004`).
  Test: `tests/Allegiance.ClientCore.Tests/P1173DeadOrderTargetTests.cs`; report `docs/reports/MISSION5_STALL_P1173.md`.
- **Lesson universes and window completion (P912)** — M2 bounds use a private
  constants copy through `src/Allegiance.Core/Model/Mission.cs`; M8 cargo/tech
  and native M5 drone placement live in
  `src/Allegiance.SinglePlayer/Training/TrainingHost.cs` and
  `src/Allegiance.ClientCore/Training/Mission5.cs`. Connected M5/M8 orders use
  real simulation plans (`src/Allegiance.SinglePlayer/Training/TrainingHost.Bindings.cs`),
  with native predictable-object visibility and station combat in
  `src/Allegiance.Core/Sim/Ship.NpcUpdates.cs`. Transfers rebase the model clock
  in `src/Allegiance.Server/ServerHost.cs` (native `Igc/shipIGC.h:235-242`)
  so the arrival sector integrates the exit before testing collisions. Docked training previews stream their confirmed sector through
  `src/Allegiance.Server/Server.ShipCommands.cs` and
  `src/Allegiance.ClientCore.Game/Game1.Commanding.cs`. Shared team-pane drone
  entries and last-known status live in `src/Allegiance.ClientCore.Game/Rendering/TeamPaneLayout.cs`.
  Training sonic chat shares the current typed-chat recipient plan in
  `src/Allegiance.ClientCore.Game/Game1.Session.cs`; command height drags use
  `src/Allegiance.ClientCore.Game/Rendering/CommandCamera.cs`.
  Explicit command-view input clears a scripted cockpit pane mask in
  `src/Allegiance.ClientCore.Game/Game1.ConsoleModes.cs`
  (`WinTrek/WinTrek.cpp:6833-6843,9894-9932`).
  Friendly Defend chat arms a real escort in the training host; readiness and
  native goal construction share one replicated-world lock in
  `src/Allegiance.ClientCore.Game/Game1.Training.cs`.
  The opt-in key/pointer
  driver is `src/Allegiance.ClientCore.Game/Game1.TrainingProof.Advanced.cs`;
  window assertions and receipts are in `tools/p912-training-proof/` and
  `tests/Allegiance.ClientCore.MonoGame.Tests/P912TrainingWindowTests.cs`.
  Training joins require `src/Allegiance.Core/Transport/TcpTransport.cs` to
  queue its greeting before exposing `IsConnected`, so concurrent keep-alive
  sends cannot precede it; the merged regression is
  `tests/Allegiance.Core.Tests/Transport/TcpClientGreetOrderTests.cs`.
  The audit distinguishes completed window proof from the interrupted repeat gate.
  Native: `training/mission2.cpp:102-103`, `training/mission5.cpp:84-106,180-247`,
  `training/mission8.cpp:87-145,442-448`, `WinTrek/trekigc.cpp:1996-2010`. Audit: `docs/reports/P912_REPORT.md`.
- **Training combat branches (P917)** — the opt-in pilot in
  `src/Allegiance.ClientCore.Game/Game1.TrainingProof.cs` hunts a Mars miner with
  ordinary targeting, cloak, mouse flight and sniper fire; the escort policies in
  `src/Allegiance.ClientCore.Game/Game1.TrainingProof.Advanced.cs` time real repair
  and wingman orders. `tools/p912-training-proof/Program.cs` observes actual deaths,
  last live sectors and the exact native ending messages through the final five-second
  announcement goal. Both HUD styles run in
  `tests/Allegiance.ClientCore.MonoGame.Tests/P912TrainingWindowTests.cs`.
  `src/Allegiance.ClientCore/Training/Mission8.cs` switches Tkela only after trainee
  hull damage; `src/Allegiance.Core/Sim/Ship.cs` exempts accepted station attack
  targets from wingman retreat. Weapon mount numbers are per equipment type:
  `src/Allegiance.ClientCore.Game/Rendering/SelectedMountWeapon.cs` skips a shield
  or dispenser sharing mount zero when resolving the swapped Nanite gun
  (`clintlib/clintlib.cpp:1585-1588`). Regressions:
  `tests/Allegiance.ClientCore.Tests/P917TrainingBranchTests.cs`.
  `tests/Allegiance.ClientCore.MonoGame.Tests/Hud18TargetPaneTests.cs`.
  `src/Allegiance.Server/Server.Lobby.cs` leaves training station losses to the
  lesson graph rather than eliminating the losing side's remaining ships
  (`WinTrek/trekigc.cpp:4325-4362`, `training/mission8.cpp:629-638`).
  `src/Allegiance.SinglePlayer/Training/TrainingHost.cs` replaces a repair
  objective when a station Goto is accepted, preserving native single-plan
  ownership (`Igc/shipIGC.h:750-774`).
  Native: `training/mission4.cpp:777-844`, `training/mission8.cpp:595-650`,
  `training/GetShipIsDamagedCondition.h:32-34`, `Igc/shipIGC.cpp:1730-1747`.
  Audit: `docs/reports/P917_REPORT.md`.
- **Sampled training branch pilot (P931)** — simulation-time key edges and
  moving-sight-line steering in
  `src/Allegiance.ClientCore.Game/Training/TrainingProofPilot.cs`, with the
  cloak/intercept input policy in `src/Allegiance.ClientCore.Game/Game1.TrainingProof.Hunt.cs`
  and visible in-flight repair budgeting in
  `src/Allegiance.ClientCore.Game/Game1.TrainingProof.Advanced.cs`.
  `tools/p912-training-proof/Program.cs` records frame/simulation timing,
  emitted inputs and loaded-binary hashes. The shared pilot forecasts ordinary digital
  thrust combinations through the actual sampled frame. Its isolated user key profile keeps
  Up thrust reachable without consuming native Insert/AcceptCommand; `tools/p931-training-qualify.py` runs bounded fresh-window
  cohorts for both HUD styles. Physics regression:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P931TrainingPilotTests.cs`;
  shipping `src/Allegiance.ClientCore/Training/TrainingClock.cs` retains whole
  frame intervals (native `zlib/ztime.h:50-77` limits only `_DEBUG_TRAINING`),
  with red/green coverage in `tests/Allegiance.ClientCore.Tests/P931TrainingClockTests.cs`.
  `src/Allegiance.ClientCore.Game/Game1.TrainingIntegration.cs` also retains whole
  framework frame intervals during lessons and restores the saved cap on every exit;
  `tests/Allegiance.ClientCore.MonoGame.Tests/P910TrainingIntegrationTests.cs` covers
  all exit routes in both HUD styles.
  Verdicts and native citations: `docs/reports/P931_REPORT.md`.
- **Training mission completion bindings (P881a)** — Basic Flight and Basic Weaponry run
  start-to-finish through the production path: client orders/target picks use the real
  `ORDER_CHANGE` (`src/Allegiance.ClientCore.Game/Game1.Training.cs`), the own ship's applied
  controls/state are `TrainingOwnState` in `src/Allegiance.ClientCore.Game/Training/TrainingRuntime.cs`,
  and `src/Allegiance.ClientCore.Game/Training/ClientTrainingSite.cs` binds autopilot, camera,
  equipment swaps/rearm and damage to the embedded host. The host flies a real station plan
  (`src/Allegiance.SinglePlayer/Training/TrainingHost.cs`) and the lesson ends on the server's
  DOCKED latch. `src/Allegiance.ClientCore/Flight/OwnShipSimulator.cs` supplies the `turnToFace`
  hull kinematics. Report: `docs/reports/P881a_REPORT.md`.

- **Training waypoint orders (P892d)** — native Warp targets resolve in both training sites;
  `src/Allegiance.ClientCore/State/ClientWorld.Orders.cs` retains local/CHATBUOY command
  geometry for legal queued-order acceptance. M4 queues its aleph order and the host applies
  constructor station data, asteroid build targets and scout attack targets in
  `src/Allegiance.SinglePlayer/Training/TrainingHost.cs`. The key-only window driver lives in
  `src/Allegiance.ClientCore.Game/Game1.TrainingProof.cs`; native P remains subject to the
  command-view filter, while G cloaks. Report: `docs/reports/P892_REPORT.md`.

- **Match recordings (MA-039)** — "Record my matches" (Options, Game Options; off by default) and "Watch a
  recording" (intro menu). `src/Allegiance.ClientCore/Replay/MatchRecorder.cs` takes the raw deliveries from
  `ConnectionSession.Recording` (`IWireRecorder`), and a background thread cleans, packs and writes them, one `.alrec`
  file per match; the stage Over closes a file. `MatchRecordingPrivacy.cs` lists the messages that are kept: a new
  server message must be added there or to its left-out list, and a test compares both with the receive switch.
  `MatchRecordingFormat.cs` is the file head, `MatchReplay.cs` the checked reader, `MatchRecordingLibrary.cs` the
  folder, its size limit and the index of own files (the last three also in `src/Allegiance.ClientCore/Replay/`).
  Game side: `src/Allegiance.ClientCore.Game/Game1.MatchRecording.cs` (option, sign), `Game1.Rewatch.cs` (list and
  playback, with its own update like the local spectator) and `MatchRecordingScreens.cs` (words, layout, controls).
  `WireRecording`/`BattleReplay` stay the benchmark's own format. Native has no recorder. Real-window proof and cost
  measurement: `tools/ma039-recording-proof`. Report: `docs/reports/RECORD_AND_REWATCH_MA039.md`.
- **Sound mix for large battles (SD1)** — a second mix beside today's, off by default, switched live with Alt+M.
  `src/Allegiance.ClientCore.Game/Audio/BattleMix.cs` holds every number (`BattleMixRules`), the "distant battle" layer
  that gathers what gets no voice of its own (`DistantBattle`) and the pause between "new enemy" cues (`ContactCueGate`).
  `src/Allegiance.ClientCore.Game/Audio/SoundManager.BattleMix.cs` decides before a sound starts;
  `src/Allegiance.ClientCore.Game/Audio/SoundMixer.cs` adds the voices up on its own thread and feeds one OpenAL source;
  `src/Allegiance.ClientCore.Game/Audio/PeakLimiter.cs` keeps the output under -1 dBFS. Today's rules stay in
  `src/Allegiance.ClientCore.Game/Audio/VoiceBudget.cs`. Volumes for both mixes:
  `src/Allegiance.ClientCore.Game/Audio/SoundVolumes.cs`, page and keys in
  `src/Allegiance.ClientCore.Game/Game1.SoundOptions.cs`. Counts per kind of sound:
  `src/Allegiance.ClientCore.Game/Audio/SoundMixStats.cs`. Measuring tool: `tools/sd1-sound-lab`. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/SD1LargeBattleSoundTests.cs`. Report: `docs/reports/SOUND_LARGE_BATTLES_SD1.md`.
- **Battle export (TR4A + TR4B)** — a recorded match written as plain data for a trailer and for the music's events:
  `tools/battle-export` plays the file into an offline `ConnectionSession` like the rewatch and writes `battle.json`
  (sectors, stations, rocks, alephs, sides), `ships.ndjson.gz` (one line per ship and life, a pose at a fixed rate),
  `shots.ndjson.gz` (one line per round: muzzle, velocity, life, and how it ended), `missiles.ndjson.gz` (one entry per
  missile with samples, its launcher, target and how it ended), `explosions.ndjson.gz` (one line per blast, its preset
  category, size and what blew up) and `events.json` (the battle's events sorted, with a shot burst, a loudness and a
  per-second count). The pose is `ClientWorld.TryGetRenderPose` — the dead-reckoner's forward replay of the flight
  model, the render seam — never the last message, and a ship the player could not see stays a gap. TR4B reads the
  messages the world applies through the optional `ClientWorld.Applied` tap, so an explosion's claimed ship and a
  missile's end are the client's own, not a second rule. The writer is
  `src/Allegiance.ClientCore/Replay/BattleExport.cs`; format, units and axes: `docs/BATTLE_EXPORT.md`. Part 3 (the
  Blender import) reads these; the format stays `version: 1`. From a server's battle log (SB1) the same tool writes the
  same six files for the whole battle, and `--pair` finds the time offset between a log and a recording
  (`src/Allegiance.ClientCore/Replay/BattlePair.cs`). A recording or an export of one is never committed.
  Tests: `tests/Allegiance.ClientCore.Tests/TR4ABattleExportTests.cs`, `TR4BBattleExportTests.cs`.
- **Recording layout number (MA-039b)** — recordings of other game versions play. Each recorded message has a layout
  number in `src/Allegiance.ClientCore/Replay/MatchRecordingLayout.cs` (1 unless listed); a file keeps the numbers of the
  messages it holds, and a different number refuses the file. `tests/Allegiance.ClientCore.Tests/MA039BRecordedLayoutTests.cs`
  fails when a recorded message is read or written differently and says what to do; its samples are in
  `tests/Allegiance.ClientCore.Tests/Fixtures/recordings/message-layouts.txt`, beside two committed matches that every
  build must play (`tests/Allegiance.ClientCore.Tests/MA039BOlderRecordingsTests.cs`). Unknown messages are skipped.
  `src/Allegiance.ClientCore/Replay/MatchRecordingCore.cs` sums up what a static core's numbers stand for, so a changed core
  is refused; the map needs no check, it is in the file. Report: `docs/reports/OLDER_RECORDINGS_MA039B.md`.

- **Weekly challenge (MA-037)** — a local match with a fixed start and a goal. The file format and its messages:
  `src/Allegiance.SinglePlayer/Challenges/ChallengeFile.cs`; the only list of goals, and the judge, which reads the match and
  never changes it: `src/Allegiance.SinglePlayer/Challenges/ChallengeGoals.cs`; shipped files, week rule and player folder:
  `src/Allegiance.SinglePlayer/Challenges/ChallengeLibrary.cs`; the watcher under the host's tick lock:
  `src/Allegiance.SinglePlayer/Challenges/ChallengeMatch.cs`. **Start code**: the fingerprint of map, sides, money, orders,
  settings and random numbers at the start (`src/Allegiance.SinglePlayer/Challenges/ChallengeStart.cs`); a wanted change of
  the map builder, the core or a shipped file changes the codes in `tests/Allegiance.ClientCore.Tests/MA037ChallengeTests.cs`.
  **Start seed** (`SkirmishOptions.StartSeed`): the server's and the bots' first random numbers
  (`tools/allegiance-mcp/BotStartRandom.cs`); without it nothing changes. Screens:
  `src/Allegiance.ClientCore.Game/ChallengeScreenModel.cs` (words, rows, match line) and
  `src/Allegiance.ClientCore.Game/Game1.Challenges.cs`. Tool: `tools/challenge`; real-window proof:
  `tools/ma037-challenge-proof`. Guide: `docs/CHALLENGES.md`. Report: `docs/reports/WEEKLY_CHALLENGE_MA037.md`.

## 5. Bots / MCP (`src/Allegiance.Bot`, `tools/allegiance-mcp`)

- **Home sector departure pacing (P1106)** — the opt-in bot scenario setting
  `pace_home` lets later pilots buy docked and wait to launch when home is crowded.
  Roster and admission policy live in `tools/allegiance-mcp/HomeDeparture.cs`.
  `tools/allegiance-mcp/BotManager.HomeDeparture.cs` coordinates worker observations
  and steers groups through known alephs. Local proof and measurements are in
  `tools/p1106-home-proof/Program.cs` and `docs/reports/HOME_SECTOR_SATURATION_P1106.md`.

- **BotClass client** — the minimal real-client used by bots.
  `src/Allegiance.Bot/Bot.cs`, `Program.cs`.
- **MCP driver / server** — the stdio JSON-RPC tool surface that spawns and
  steers bots against a live server. `tools/allegiance-mcp/Program.cs`,
  `tools/allegiance-mcp/McpTools.cs` (tool definitions), `Catalog.cs`
  (hull/part/sector resolution), `BotManager.cs` (behavior).
- **Bot behaviors** — weave/loiter/combat, scenarios, research, defense, siege.
  `tools/allegiance-mcp/BotManager.*.cs` (Combat, Defense, Siege, StrikeMass,
  Research, Support, Coordination, Orders).
- **Bot decision golden corpus (P986)** — baseline record of the current MCP bot
  driver’s pure decisions before any goal-stack/profile refactor. Recorder seam:
  `tools/allegiance-mcp/BotDecisionRecorder.cs`; golden tests and corpus:
  `tests/Allegiance.ClientCore.Tests/P986BotDecisionCorpusTests.cs`,
  `tests/Allegiance.ClientCore.Tests/GoldenCorpus/BotDecisions/*.json`.
  Regenerate with `UPDATE_CORPUS=1`. Report:
  `docs/reports/BOT_DECISION_CORPUS_P986.md`.
- **Recorded bot decision corpus (P987)** — real seeded 2-side/3-side input
  snapshots, deduped/sampled to `GoldenCorpus/BotDecisions/recorded.json` and
  replayed by `tools/allegiance-mcp/BotDecisionReplay.cs` through the same pure
  decision cores. Recording fixture/test:
  `tests/Allegiance.ClientCore.Tests/P987DecisionRecordingLiveTests.cs`,
  `tests/Allegiance.ClientCore.Tests/P987RecordedBotDecisionCorpusTests.cs`;
  re-record with `tools/p987-bot-decision-corpus/record.sh`. Full inventory,
  uncovered reasons, drift proofs and overhead:
  `docs/reports/BOT_DECISION_CORPUS_SLICE2_P987.md`.
- **Ordered miner / Piglet routines (P905)** — explicit `spawn_bot` behaviors
  `miner`, `docker`, `deathmatch`, `chatter` in
  `tools/allegiance-mcp/BotManager.Routines.cs`, with typed state and timers in
  `tools/allegiance-mcp/NativeBotRoutines.cs`. The `bot_behavior` tool pushes a
  named C# routine or pops to the retained previous role; there is no scripting
  host. Ordered peer miners supplement the engine drones; showcase keeps its
  existing fleet and economy. Chat is opt-in and capped per worker. Native:
  `Wopr/Wopr/Strategies/Miner.cs:141-284`, `Pigs/Piglets/docker.pig:36-90`,
  `Pigs/Piglets/dm.pig:65-174`, `Pigs/Piglets/chatter.pig:217-244`.
  Local income comparison: `tools/p905-local-income-proof.py`.
  Stack/timer replacement proposals await approval in
  `docs/reports/P905_REPORT.md`; their matrix statuses remain partial.
- **Showcase role fallback (P821)** — native hull ability flags do not define
  scout/interceptor duties. Missing roles score legal small craft for the requested
  duty, retaining variety and purchase gates: `tools/allegiance-mcp/TechLoadoutSelector.cs`,
  `tools/allegiance-mcp/BotManager.TechLoadouts.cs`.
  Census/local proof: `tools/p819-side-bias-proof/P821Catalogue.cs`;
  report: `docs/reports/P821_ROLE_RESOLUTION.md`.
- **Scenario spawning** — `tools/allegiance-mcp/BotManager.Scenarios.cs`,
  `SkirmishDriver.cs`, `Showcase.cs`, `ScenarioPlanner.cs`.
- **Showcase resource opening and defensive-field proof (P953)** — an automatic
  topology rendezvous yields to a side-observed resource clash after discovery.
  If still unscouted after enemy recon and the opening raid opportunity, it
  reuses the recon slot in `tools/allegiance-mcp/SideIntel.cs` and
  `tools/allegiance-mcp/BotManager.Exploration.cs`. Later rock discoveries can
  upgrade the clash to a richer area; explicit operator targets retain ownership.
  The research
  coverage fixture in `tests/Allegiance.ClientCore.Tests/SC4ShowcaseLiveTests.cs`
  orders its normally produced mine-layer drones to defend home alephs, retaining
  both-side chaff/probe/mine minimums and requiring long-lived defensive models.
  Native layers request a location (`FedSrv/FedSrv.CPP:11518-11543`). Report:
  `docs/reports/SHOWCASE_REGRESSIONS_P953.md`.
- **Desired fleet / recovery epoch (P900)** — multiplayer showcase retains
  scenario arguments and per-side slots at the supervisor, detects corroborated
  probe loss, replaces worker processes with bounded backoff, and replays only
  uncanceled slots. `tools/allegiance-mcp/WorkerSupervisor.Recovery.cs`,
  `tools/allegiance-mcp/BotManager.Fleet.cs`; process health and requested/active/
  recovering/failed fleet counts are separate. Game-owned skirmish disables
  recovery. Usage: `docs/MCP_FLEET_RECOVERY.md`; real process restart proofs:
  `tests/Allegiance.ClientCore.Tests/P900FleetRecoveryLiveTests.cs`;
  report: `docs/reports/P900_REPORT.md`.
- **Finale re-arm / new-mission objectives (P656, P831)** — after a rotation the
  next match's finale is re-armed only from fresh per-bot state; a fresh life
  always resolves its objectives (an objective the fogged world cannot derive yet
  becomes "no fixed objective" and the clash assignment re-issues it), and a bot
  blocked past a bounded grace is excluded and named instead of holding the
  deadline forever. `tools/allegiance-mcp/BotManager.Finale.cs`
  (`RearmRotatedFinales`, `LogRearmGrace`), `tools/allegiance-mcp/BotManager.Lifecycle.cs`
  (`RefreshLife`, `LogObjectiveFallback`), `tools/allegiance-mcp/BotManager.Exploration.cs`
  (`AssignClashTargets`); report: `docs/reports/P831_FALLBACK_BOMBER_REARM.md`.
- **Finale target honesty + death evidence (P896)** — a side is only ever given a
  station from its OWN bot worlds (`ObservedFinaleStations`, `PickFinaleTarget`);
  a side that has observed nothing holds a legal `NoTarget` state and re-picks the
  moment one of its worlds reports an enemy station (`ResolveFinaleTargets`,
  `ArmFinaleSide`). A station counts as dead only on real evidence — the
  WHOLE-MISSION `STATION_DESTROYED(59)` recorded by `ClientWorld.StationWasDestroyed`
  or a station the side observed and then lost — never on absence, which under
  native fog only means "not observed" (`Fsmission.cpp:4169-4250`).
  `src/Allegiance.ClientCore/State/ClientWorld.cs`, `tools/allegiance-mcp/BotManager.Finale.cs`;
  report: `docs/reports/P896_REPORT.md`.
- **Strike wave sizing (P801, P896, P959)** — `tools/allegiance-mcp/StrikeVolley.cs`
  computes the massed wave from the real station type and granted loadouts against
  the native damage/regen law; `tools/allegiance-mcp/BotManager.StrikeMass.cs`
  holds the wing at a standoff with the nose on the station, sizes it from
  observed losses/defenders behind
  `finale_survival_margin` (P959 default 1 = one hull per seen defender/loss;
  0 = the bare P801 kill + one spare), divides the ideal hull count by the
  measured landing share, and refuses to commit a wave whose loadout cannot damage
  the target. P959 also arms the live wing at the finale (`ArmFinaleWing`), refits
  it legally before the window (`finale_prearm_minutes`), grows it from spare
  fighters up to `finale_max_wing` and can fly one early pressure wave
  (`finale_early_pressure_minutes`, default 0 = off). Reports:
  `docs/reports/P801_BOMBER_MASSING.md`, `docs/reports/P896_REPORT.md`,
  `docs/reports/FINALE_STRIKE_MASS_P959.md`.
  P961's opt-in `finale_reachable_strike` counts threats near the staging/release
  path, caps requirements at live armed reserved hulls with a known route before
  the deadline, retargets unreachable volleys and commits useful assembly plateaus.
  The reachable subset's planner also owns the logged kill count and delivery
  feedback coefficients. Pure decisions: `tools/allegiance-mcp/FinaleAssembly.cs`; client-world adapter:
  `tools/allegiance-mcp/BotManager.ReachableStrike.cs`. Clash assignments preserve
  the committed wing's destination; legal fallback loadouts do not trigger upgrade
  trips, and one preparation refit is allowed per prearm/arm cycle. Report:
  `docs/reports/FINALE_REACHABLE_STRIKE_P961.md`.
  Local measurement harnesses: `tools/p896-strike-proof/`, `tools/p959-strike-proof/`.
- **Early strikes (MA-034)** — the bot option `SkirmishOptions.EarlyBotStrikes` (default off; `early_strikes` in
  `spawn_scenario`, `--early-strikes <server finale seconds>` for the skirmish driver). Before the final phase, a side that
  has seen a base it can destroy *prepares* a wing (legal refits, armed pilots wait at home), *launches* it when enough are
  armed, and *ends* the strike after one wave. One pilot always stays home. The final phase then starts on time even without
  recent kills, so the match always ends. The option also caps every wing demand at what the side can field and gives
  the bots the server's own finale timeout. Rules: `tools/allegiance-mcp/EarlyStrikePolicy.cs`; flow:
  `tools/allegiance-mcp/BotManager.EarlyStrike.cs`; log lines start with `[early-strike]`. Report: `docs/reports/EARLIER_STRIKES_MA034.md`.
- **Strike weapon envelope (P1105)** — `finale_weapon_envelope` defaults off. A
  qualified mass can release pilots whose granted weapon can fire on the observed
  station. A guided magazine needs the owner's station lock, a dumbfire round
  needs range and aim, and a fixed gun needs target feedback, range, aim and
  resources. P1105b checks the mixed ready volley against measured delivery.
  The eight-second wait starts when the arrived mass qualifies. Timeout and
  deadline release the arrived wing through ordinary flight.
  `tools/allegiance-mcp/StrikeWeaponEnvelope.cs` computes the range and lane.
  `tools/allegiance-mcp/BotManager.StrikeEnvelope.cs` flies it and reads accepted
  owner fire. See `docs/reports/STRIKE_WEAPON_ENVELOPE_P1105.md`.
- **Finale duty vs strike hardware (P733, P959, P973)** — `FinaleBomberActive` is
  the finale DUTY flag: a reserved pilot whose side has no bomber tech and no
  station-damaging weapon still relaunches with the best legal combat loadout, its
  purchase reason reads "research finale", and the server's bounded deadline ends
  the match (`docs/reports/P733_TECH_FINALE_AND_SPEED.md`). Whether a hull may be
  counted, staged or released in a strike wave is the separate predicate
  `FinaleCarriesStrikeHardware` (granted inventory + the real station damage
  matrix), which builds `FinaleStrikeMassTick`'s `armed` set.
  `tools/allegiance-mcp/BotManager.Finale.cs` (`PrepareFinaleRelaunch`,
  `ArmFinaleWing`), `tools/allegiance-mcp/BotManager.StrikeMass.cs`,
  `tools/allegiance-mcp/BotManager.ReachableStrike.cs`;
  report: `docs/reports/P959_REGRESSIONS_P973.md`.
- **Research builder rock selection (P798, P973)** — the research commander picks a
  construction target only from the side's own recorded rocks (the per-side P797/P798
  intel), never from a single peer's world: a rock a side discovers and consumes with
  its own build between two 1 Hz intel samples otherwise leaves a build on a rock no
  recorded knowledge names. `tools/allegiance-mcp/BotManager.Research.cs`
  (`ResearchSnapshot(..., recordedRocks)`), `tools/allegiance-mcp/ResearchCommander.cs`;
  report: `docs/reports/P959_REGRESSIONS_P973.md`.
- **Generated research scheduling and receipts (P942)** — canonical generated
  plans execute research before optional production through
  `tools/allegiance-mcp/ResearchCommander.cs` and the opt-in priority in
  `src/Allegiance.Core/Model/ResearchTree.cs`; authored plans retain their order.
  Native purchase/prerequisite rules are unchanged. Log-only completion times
  and per-match side totals live in `src/Allegiance.Server/Server.ResearchTelemetry.cs`.
  Paired civilization combat and full research closure proofs:
  `tests/Allegiance.ClientCore.Tests/P942ResearchCombatLiveTests.cs`;
  report: `docs/reports/P942_REPORT.md`.
- **Civilization strategy research (P999, offline only)** — the pure core-driven
  power-spike scorer in `tools/p999-civ-strategy/CivStrategyScorer.cs` ranks
  legal prerequisite routes using hull/part compatibility, civilization attributes
  and opponent defense classes; it has no server or MCP integration.
  `tools/p999-civ-strategy/audit.py` audits saved batch summaries and worker
  receipts; `tools/p999-civ-strategy/render.py` produces the core census and
  plan comparison. Reachability, determinism and modded-core tests:
  `tests/Allegiance.Core.Tests/P999CivStrategyTests.cs`. Evidence and proposed
  default-off integration: `docs/reports/CIV_BALANCE_P999.md`.
- **Prosperity commander (P832b)** — when MISSIONDEF enables team money,
  `tools/allegiance-mcp/ResearchCommander.Prosperity.cs` grows/replaces miners,
  banks half observed income and funds the economic-victory bucket above a
  replacement/defence reserve. `BotManager.ResearchTactics.cs` reads enemy
  mission-wide BUCKET_STATUS; `ResearchTactics.cs` redirects half the available
  fighters toward observed miners at 10% enemy investment, retaining home
  bomber interception. Strategy is a port policy; actions and visibility follow
  native `FedSrv/FedSrv.CPP:7182-7196`, `Igc/sideigc.h:237-243`.
  Seeded proof preset: `tools/p832b-prosperity.json`.
  Report: `docs/reports/P832B_PROSPERITY_BOTS.md`.
- **Flag raids / guards (P832c)** — wire-goal-gated carrier, escort, pedestal
  guard and visible-thief interception in `tools/allegiance-mcp/BotManager.Flags.cs`.
  `tools/allegiance-mcp/ScenarioCoordination.cs` shares one raid/guard quota across
  workers; `spawn_scenario` preset `flags` requires a configured flags goal and
  suppresses the bomber finale (ordinary showcase/skirmish also detects flags).
  Native pickup/secure/respawn remain server rules; report:
  `docs/reports/P832C_FLAG_BOTS.md`.
- **Artifact hunting (P832d)** — `tools/allegiance-mcp/BotManager.Artifacts.cs`
  searches neutral sectors in expanding bands, collects side-observed artifacts and reuses the
  flag return/escort/intercept controller and worker quota. `ArtifactSighting`
  in `tools/allegiance-mcp/SideIntel.cs` carries expiring observations and
  pickup tombstones across workers. The `artifacts` scenario preset requires
  a native artifacts goal; showcase/skirmish detect it automatically and
  suppress the bomber finale. Report: `docs/reports/P832D_ARTIFACT_BOTS.md`.
- **Conquest take / hold (P832e)** — `tools/allegiance-mcp/BotManager.Conquest.cs`
  reads native-visible flag stations and GAME_STATE percentages, shares the
  flag/artifact offense/denial budget across workers, reuses legal strike refits,
  bomber fire, escort screening and landing bays. A conquest match fields one
  legal boarding preference per side and suppresses timed finales. Native station
  event context and reasons: `src/Allegiance.Core/Model/Mission.StationVictory.cs`.
  Report: `docs/reports/P832E_CONQUEST_BOTS.md`.
- **Rig driver** — `scripts/mcp_driver.py` (drives the MCP exe from a JSONL
  command file). Reports `SC1_SHOWCASE_SKILLS.md`, `P539_MCP_COMBAT_BOTS.md`.
- **Kills / deathmatch hunting (P832f)** — `tools/allegiance-mcp/BotManager.Kills.cs`
  observes public KILL_SHIP credits and PLAYERINFO counters, adds hunt/recovery
  duties to the existing `ScenarioCoordination.cs` budget, focuses weak visible
  enemy hulls, and returns damaged pilots through ordinary docking/relaunch.
  Pods earn no team kills. The `kills` scenario preset and goal-aware skirmish
  suppress timed finales; miners, research and healthy support retain their jobs.
  Seeded local recipe: `tools/p832f-kills.json`; report:
  `docs/reports/P832F_KILLS_BOTS.md`.
- **Deathmatch without an economy (P1133, LM1)** — `tools/allegiance-mcp/BotManager.Deathmatch.cs`.
  All bots fly fighters, nobody scouts or mines. Only when the kill goal is the only
  goal AND the mission settings say the map was made with no helium-3 rocks
  (`src/Allegiance.Server/Server.MissionParams.cs`, native `Igc/igc.h:1205-1206`).
  What a side has seen so far is not evidence. Match runner for comparing two
  trees: `tools/lm1-bot-match/Program.cs`. Report: `docs/reports/LONG_MATCH_LM1.md`.
- **Fleet-scaled opening (P837)** — the opening's numbers are rig values and are
  scaled down for a small fleet: the clash fallback delay and the commit delay
  scale with the side's combat bots, a side's own home is never the clash
  objective, and with nothing contested known both sides commit to the same
  balanced topology midpoint between the homes. A small skirmish (≤ 12 bots) is a
  "meeting engagement" (`spawn_scenario meeting_engagement`, sent by
  `SkirmishDriver.cs`): it fights what it meets while travelling, skips the P539d
  staging barrier and keeps a single scout. The re-arm grace scales the same way.
  Key: `tools/allegiance-mcp/SideIntel.cs` (`ClashScoring.Choose`,
  `ClashScoring.Midpoint`, `ScoutOpening.ClashDelaySecondsFor`,
  `ClashFallbackSecondsFor`, `MeetingEngagementCombatBots`),
  `tools/allegiance-mcp/BotManager.Exploration.cs` (`AssignClashTargets`,
  `AssignExplorers`, `TryDriveExploration`), `tools/allegiance-mcp/BotManager.cs`
  (`DriveCombat`), `tools/allegiance-mcp/BotManager.Finale.cs`
  (`FinaleAwaitingRearm`, `RearmGraceSecondsFor`),
  `src/Allegiance.SinglePlayer/SkirmishOptions.cs` (skirmish `ShowMap` by size);
  report: `docs/reports/P837_BOT_LIVE_REGRESSIONS.md`.

## 6. Lobby (`src/Allegiance.Lobby`)

- **Server directory** — the ASP.NET app players browse to find servers.
  `src/Allegiance.Lobby/Program.cs`, `LobbySettings.cs`, `ServerRegistry.cs`.
  Stage docs: `docs/ALLEGIANCE_LOBBY_STAGE*_P17*.md`.
- **Published game settings** — the native `MissionInfo` fields (developments,
  lives, scores, zone, goal bits, rank window, in-progress) on the register
  payload and the listing, so the client's server-list filters/sort columns are
  real. Key: `src/Allegiance.Lobby/ServerListing.cs` (`GameParamsDto`/
  `GameParamsRequest`), `src/Allegiance.Server/LobbyHeartbeat.cs`
  (`LobbyGameParams.FromMission`), `src/Allegiance.Server/Server.cs`
  (`LiveGameParams`). Report `docs/reports/P806_SCREENS_LOBBY_COMMANDER.md`.
- **Event message (MA-054, port addition)** — one short JSON message to an
  operator-set chat webhook when a zone event is published (created) or cancelled
  (deleted before its start); off by default, sent beside the requests, and the
  address is a secret that never reaches a log. Key:
  `src/Allegiance.Lobby/Events/EventMessageSender.cs`, `EventMessage.cs`,
  `EventMessageSettings.cs`. Operator text: `docker/README.md`. Report:
  `docs/reports/EVENT_MESSAGE_MA054.md`.
- **Directory chat (P871, port extension)** — authenticated directory-wide chat
  relay with sequences, own-echo suppression and per-account mute. **Native has
  no lobby/directory chat** (every native chat target is in-mission,
  `Igc/igc.h:2731-2734`; the lobby only ingests `FM_S_LOG_CHAT_MESSAGE(216)` for
  moderation logging, `lobby/messagesls.h:152`), so P871's cite
  `clintlib/appmsg.cpp:2640-2665` (the in-mission relay) is corrected here; the
  borrowed rules are that relay's own-echo suppression and per-player mute
  (`WinTrek/trekigc.cpp:4492`, `clintlib/clintlib.h:326`). Key:
  `src/Allegiance.Lobby/Chat/DirectoryChat.cs`, `Chat/ChatEndpoints.cs`,
  `src/Allegiance.ClientCore.Game/Chat/DirectoryChatLog.cs`,
  `Chat/LobbyChatClient.cs`, `Game1.DirectoryChat.cs`.
- **New-game requests (P871/P871b)** — the native `CREATE_MISSION_REQ`/ACK/NACK
  flow as the lobby's HTTP wizard: authoritative server/core/map catalog,
  authenticated create, owner-only parameter edits, cancel and a
  token-authenticated server claim — plus the runtime provisioning that turns a
  claim into a live mission: the heartbeat polls/claims the relay
  (`src/Allegiance.Server/LobbyHeartbeat.cs`), the sim thread assembles the
  wizard's world (`src/Allegiance.Server/Server.Provisioning.cs`,
  `PlayerGameProvisioning.cs`, which maps the native `MissionParams` onto a
  `GameConfig`), the mission becomes the join target and the client joins that
  server on the ACK (`Game1.CreateGame.cs`). The mission parameters cross HTTP as
  base64 of the native packed struct (`paramsWire`), never as JSON fields. Key:
  `src/Allegiance.Lobby/Games/`,
  `src/Allegiance.ClientCore.Game/Games/`.
- **Lobby limits (P1024)** — the five R1 lobby bounds. Callsign registration
  rejects invisible (Format) and non-ASCII-space characters while the account
  table and the game server's reserved-name cache key on one shared
  **callsign skeleton** (`src/Allegiance.Core/Identity/JoinTokens.cs`,
  `src/Allegiance.Lobby/Identity/IdentityStore.cs`,
  `src/Allegiance.Server/RegisteredCallsignCache.cs`); create-game requests
  expire by age/state, are dropped when their listing disappears and cancel
  removes the row (`src/Allegiance.Lobby/Games/GameCreationStore.cs`); the STUN
  responder charges the per-source limit before the shared bucket
  (`src/Allegiance.Lobby/NatObservationStore.cs`); chat mutes accept only
  well-formed account ids and are bounded, and a channel keeps a slot only while
  it still has a line in the bounded history
  (`src/Allegiance.Lobby/Chat/DirectoryChat.cs`); advertised listing counters are
  clamped and the stats sums saturate (`src/Allegiance.Lobby/ServerRegistry.cs`).
  `docs/parity/p1024-lobby-limits.csv`. Report:
  `docs/reports/R1_LOBBY_LIMITS_P1024.md`.
- **Per-server game capacity (P883b)** — `ServerConfig.MaxGames` defaults to
  native's 99 (minimum 1); configured and player-created missions count toward
  admission in `src/Allegiance.Server/Server.Provisioning.cs`. The heartbeat's
  mission snapshot publishes `currentGames`/`maxGames` through
  `src/Allegiance.Lobby/ServerRegistry.cs` and the create-game catalog. The shared
  `src/Allegiance.ClientCore.Game/Games/CreateGameWizard.cs` displays cur/max and
  refuses full servers. Native: `FedSrv/FedSrv.CPP:9560-9562,8107,8850`,
  `lobby/server.cpp:114`, `lobby/client.cpp:361-362`,
  `WinTrek/CreateGameDialog.h:20,87`. Report: `docs/reports/P883_REPORT.md`.
- **Version advertisement** — `GET /api/update/info` (current/minimum client
  version + the signed release feed URL), the HTTP analogue of native
  `AUTO_UPDATE_INFO(253)` (`lobby/messageslc.h:45-52`). Key:
  `src/Allegiance.Lobby/LobbyEndpoints.cs`, `LobbySettings.cs`
  (`CurrentClientVersion`/`MinimumClientVersion`/`UpdateFeedUrl`).
  Report `docs/reports/P810_AUTO_UPDATE.md`.
- **Logon version gate (P894)** — the advertised minimum client version is now
  **enforced** at the logon the port's client performs: the LOGONREQ's optional
  tagged `P894` client-version extension (`src/Allegiance.Core/Wire/LogonRequest.cs`,
  `ClientVersion`) is compared with the server's resolved minimum
  (`ServerConfig.ResolveMinimumClientVersion`, `ALLEGIANCE_MINIMUM_CLIENT_VERSION`) in
  `src/Allegiance.Server/Server.Dispatch.cs` (`CheckClientVersion`); a refused client
  shows the reason + updater pointer on its connect-failure screen
  (`src/Allegiance.ClientCore.Game/Game1.Session.cs`). Native:
  `lobby/client.cpp:272-309` (`crcFileList` → `AUTO_UPDATE_INFO`, `verLobby` NACK).
- **Lobby protocol gate + approved-server list (P894)** — `LobbyProtocol`
  (`src/Allegiance.Core/LobbyProtocol.cs`) is native's `LOBBYVER_LS` match at
  registration; `src/Allegiance.Lobby/ServerAllowList.cs` +
  `LobbySettings.AllowedServers`/`ServerFilterMode` port native's `IsServerAllowed`
  (`lobby/server.cpp:24-84,131,138`). Key: `src/Allegiance.Lobby/LobbyEndpoints.cs`.
- **Hidden games and the richer listing (P894)** — paused hosts are never advertised
  and a zero-player *client-created* mission is hidden unless it is a server-owned
  arena (`ServerRegistry.IsMissionAdvertised`, native `lobby/mission.cpp:77-86`);
  listings also carry `location`, current/max games, the native percent load and the
  lobby-normalized start time, with `GET /api/servers/cores` (native master core list)
  and `GET /api/servers/stats` (native counters). Report `docs/reports/P894_REPORT.md`.

- **Web lobby Join links (P944, port addition)** — version-1
  `allegiance://join?lobby=<encoded HTTPS URL>&id=<listing id>&v=1` handoff:
  pure parser/launch isolation in `src/Allegiance.ClientCore/Session/JoinLink.cs`,
  bounded listing resolution and confirmation model in
  `src/Allegiance.ClientCore.Game/JoinLinkConfirmation.cs`, shared UI in
  `src/Allegiance.ClientCore.Game/Game1.JoinLink.cs`. Confirmation uses the browser's
  `BeginConnect` with the resolved listing and a transient punch lobby origin;
  saved lobby preferences stay unchanged. Desktop argv isolation lives in
  `src/Allegiance.ClientCore.MonoGame/Program.cs`; Cocoa's zero-window SDL URL
  event is captured by `src/Allegiance.ClientCore.MonoGame/MacJoinLinkEvents.cs`.
  OS registrations live under `packaging/`; safe web links in
  `src/Allegiance.Lobby/wwwroot/app.js`. Report: `docs/reports/P944_REPORT.md`.

- **Game-password join UX (P970)** — the mission password stays on the server
  (`FedSrv/FedSrv.CPP:648-661`), but the port now advertises the FACT so the
  player is asked before connecting: `passwordRequired` rides the server
  heartbeat (`src/Allegiance.Server/LobbyHeartbeat.cs`,
  `src/Allegiance.Server/Server.Broadcast.cs`) into the directory
  (`src/Allegiance.Lobby/ServerRegistry.cs`, `src/Allegiance.Lobby/ServerListing.cs`,
  lock in `src/Allegiance.Lobby/wwwroot/app.js`) and the client listing
  (`src/Allegiance.ClientCore.Game/ServerListing.cs`). The shared prompt model is
  `src/Allegiance.ClientCore.Game/Rendering/JoinPasswordPrompt.cs`; the refusal
  returns the player to the join screen with the field focused
  (`src/Allegiance.ClientCore.Game/Game1.Session.cs`, `Game1.JoinLink.cs`,
  `JoinLinkConfirmation.cs`), and the opt-in per-server store is
  `src/Allegiance.ClientCore.Game/SavedGamePasswords.cs`. Parity rows:
  `docs/parity/p970-join-password.csv`. Report:
  `docs/reports/JOIN_PASSWORD_UX_P970.md`.

## 6b. Auto-update (`src/Allegiance.Update`)

- **Signed release feed** — `latest.json` + `manifest-<version>.json` (one
  SHA-256 + Unix mode per application file) + the mirrored files; ECDSA P-256
  signature over the exact manifest bytes. Native analogue: the CRC file list
  over FTP (`clintlib/AutoDownload.cpp:225-282`).
- **Client updater** — apply-on-restart (`UpdateApplier`), feed check + per-file
  delta download + staging (`UpdateClient`), lobby advertisement fetch
  (`LobbyUpdateInfoClient`). Key: `src/Allegiance.Update/UpdateClient.cs`,
  `UpdateApplier.cs`, `UpdateManifestBuilder.cs`, `UpdateSignature.cs`;
  client boot hook `src/Allegiance.ClientCore.MonoGame/ClientUpdateBootstrap.cs`.
- **Apply transaction (P976)** — the apply-on-restart is failure-atomic: the
  whole staged set is verified before the first mutation, replaced/deleted files
  (and `installed.json`) are backed up in `autoupdate/apply-backup/`, targets are
  swapped by atomic rename, and a crash is recovered from
  `autoupdate/apply-journal.json` on the next boot (roll back an `applying`
  journal, finish a `committed` one); a pending update failing
  `UpdateApplier.MaxApplyAttempts` (3) times is discarded and the version is
  tombstoned in `autoupdate/discarded.json` so it is not staged again. Key:
  `src/Allegiance.Update/UpdateApplyJournal.cs` (`UpdateApplyJournal`,
  `UpdateApplyRecovery`), `src/Allegiance.Update/UpdateApplier.cs`. Fixes the
  P971-05 mixed-tree finding (`docs/reports/CLIENT_REVIEW_P971.md`); report
  `docs/reports/UPDATE_ATOMIC_APPLY_P976.md`.
- **Server self-update** — opt-in (`ServerConfig.Updates`), stages ONLY at game
  over (`src/Allegiance.Server/Server.Update.cs`, `ServerUpdateGate`), applied
  before the world loads in `src/Allegiance.Server/Program.cs`. Docker keeps
  pulling images (`docker/README.md`).
- **File-set identity (P871)** — the client's reported `LOGONREQ.crcFileList`
  (CRC-32 of its installed file list) and the server's release policy gate. Key:
  `src/Allegiance.Core/FileListCrc.cs`,
  `src/Allegiance.ClientCore/Session/ClientFileList.cs`,
  `src/Allegiance.Server/Server.Dispatch.cs` (`CheckFileList`),
  `ServerConfig.RequireFileList`/`ExpectedFileListCrc`; native
  `clintlib/clintlib.cpp:1418`, `lobby/client.cpp:272-281`.
- **Bundle version reporting (P969)** — release bundles ship
  `<appRoot>/autoupdate/installed.json` so a fresh install reports the packaged
  version instead of the "0.0.0" fallback. `packaging/package.py` writes the
  manifest with the same schema as `UpdateManifestBuilder` (full file list +
  SHA-256 + Unix mode) so the updater's delta and obsolete-file logic stays
  correct on the first upgrade. Key:
  `packaging/package.py` (`build_installed_manifest`, `write_installed_manifest`),
  `src/Allegiance.Update/UpdateApplier.cs` (`UpdateState` class),
  `src/Allegiance.Update/UpdateManifestBuilder.cs`,
  `src/Allegiance.ClientCore.Game/Game1.Session.cs` (`InstalledClientVersion`).
  Report: `docs/reports/BUNDLE_VERSION_P969.md`.
- **Feed builder** — `tools/feedbuild/` (manifest + signature + `latest.json`,
  GitHub flat-asset mode); driven by the `feed` job in
  `.github/workflows/release.yml`. Key handling: `packaging/README.md`.
  Report: `docs/reports/P810_AUTO_UPDATE.md` (design:
  `docs/P810_AUTO_UPDATE_DESIGN.md`).

## 7. Tools / proofs (`tools/`)

- **Proof harnesses** — one-off exe per task (e.g.
  `tools/p762b-sector-map-proof/`, `tools/hud-gauge-proof/`,
  `tools/collision-perf-proof/`); built by
  `tools/build-tools.sh --drop-bins` (the `-proof` projects are outside the
  solution). The screen/options proof: `tools/p806-ui-proof/` (intro options
  tree, real lobby server browser, team-lobby chat in both HUD styles).
- **Showcase side-bias audit** — `tools/p819-side-bias-proof/` runs native-map
  loopback matches with optional civilization swap; `audit.py` streams copied
  rig logs into per-side evidence and `transits.py` measures named-bomber warp
  legs. Finale station duty supersedes its old
  aleph rally in `tools/allegiance-mcp/BotManager.Finale.cs`; the showcase
  preset defaults to both sides. Report `docs/reports/P819_SIDE_BIAS.md`.
- **Position-bias evidence (P826)** — `tools/p819-side-bias-proof/audit.py`
  (`--per-match`) reconciles per-life kill/death flags with each deadline,
  separating finale phases and censored rotations; `summarize.py --position`
  aggregates the event cubes and `--map` measures the native spider geometry.
  Report: `docs/reports/P826_POSITION_BIAS.md`.
- **Corpus utilities** — `tools/cvhdump/`, `tools/fedmsgdump/`, `tools/igcdump/`,
  `tools/corpusvalidate/`.
- **Benchmark** — `tools/benchmark/` (replay benchmark) and
  `tools/bench-collector/`.
- **Meshy pipeline** — `tools/extract_meshy_textures.py`, `tools/meshy-repair/`.
- **GLB mesh pipeline (P812)** — native `.mdl` + `.cvh` → glTF 2.0 `.glb` with
  `HP_<Kind>_<Index>` hardpoint empty nodes (+Z forward) and a collision
  sidecar, plus the reverse loader stub and numeric round-trip:
  `tools/mdl-to-glb/` (commands `export` / `roundtrip` / `inspect`;
  `render-check.py` renders evidence headless in Blender). Tests
  `MdlToGlbTests`. Key finding: the `.cvh` file space is the `.mdl` space
  mirrored in z (position AND forward). Report
  `docs/reports/P812_GLB_PIPELINE.md`. Offline modding bridge — the game loads
  the imported native `.mdl`/`.cvh`, not GLB.
- **GLB → native writer (P823)** — the other half of the pipeline: a `.glb`
  (+ optional sidecar) converts to native's shipping `.mdl` + `.cvh` at pack
  time — `tools/mdl-to-glb/` commands `import` (glb+sidecar → files) and
  `verifyimport` (native → glb → files → parse-compare + byte-diff);
  `MdlWriter.cs` (binary token stream), `CvhWriter.cs` (native printf formats;
  generated hulls via quickhull + the ported `cvh/main.cpp` ellipse/adjacency
  walk), `NativeNameMapper.cs` (HP kinds → native frame names). Render check:
  `tools/p823-render-proof/`. Tests `GlbToMdlTests`. Report
  `docs/reports/P823_GLB_TO_MDL.md`. Hardpoints and lights moved or deleted in the
  editor win over the sidecar (`tools/mdl-to-glb/SidecarEdits.cs`, P1181a);
  `import --rebuild-collision` makes new collision hulls and radius for a
  reshaped hull.
- **Texture half of the pipeline (P824)** — native compiled texture units
  (`<stem>.bmp.mdl`: `BinarySurfaceInfo` + top-row-first RGB565 rows,
  *native* `engine/enginep.h:313`, `engine/modeler.cpp:715`,
  `engine/mdlbin.cpp`) now decode AND write: `MdlTextureDecoder` +
  `MdlTextureWriter` in `src/Allegiance.Core/Data/` (nearest-decoded-value
  RGB565 quantisation, power-of-two ≤2048 size rule with box resample,
  optional Bayer dithering off by default). `tools/mdl-to-glb` `export`
  embeds the decoded texture as the glTF base-colour PNG, `import` writes the
  GLB's image back as the native `<stem>.mdl` texture unit (`PngCodec.cs`,
  built-in minimal PNG codec; `gentexture`/`gentesthull` build the proof
  texture/hull in code); `tools/p823-render-proof --uv-check` asserts the UV
  mapping numerically. Tests `P824TexturePipelineTests`. Report
  `docs/reports/P824_TEXTURE_PIPELINE.md`.
- **Binary model optimization (P919)** — `tools/mdl-to-glb/MdlOptimizer.cs`
  retains the native namespace graph, lights, frames and every LOD; removes
  materials, folds textures/groups and combines meshes to a fixed point.
  `optimize` writes and reloads through `src/Allegiance.Core/Data/MdlFile.cs`,
  whose LOD traversal inherits enclosing texture bindings. Native:
  `effect/efapp.cpp:713-815`, `engine/geometry.cpp:327-377,1009-1399,1789-1900`,
  `mdlc/mdlc.cpp:109-152`. Tests:
  `tests/Allegiance.Core.Tests/P919ModelToolsTests.cs`; workflow:
  `docs/GUIDE.md`; verdicts and limitations: `docs/reports/P919_REPORT.md`.
- **GLB LOD bridge (P921)** — `tools/mdl-to-glb/GlbModel.cs` carries authored
  reduced levels; `tools/mdl-to-glb/GlbWriter.cs` writes named LOD parents
  with radius/order extras, `tools/mdl-to-glb/GlbReader.cs` restores them and
  warns on older geometry-free exports, and `tools/mdl-to-glb/MdlWriter.cs`
  emits native LODGeo pairs. Blender evidence/workflow and byte deltas:
  `docs/reports/P921_REPORT.md`; exact corpus proof:
  `tests/Allegiance.Core.Tests/P921LodBridgeTests.cs`; production renderer
  selection and pixel comparison: `tools/p921-lod-proof/Program.cs`.
  Native: `engine/geometry.cpp:1937-1953,1761-1773`.
- **TextureCraft material pilot (P920, evaluation only)** —
  `tools/p920-texturecraft.py` preserves native geometry/UVs and atlas texels,
  bakes four mesh maps, adds restrained procedural wear and builds a private
  one-atlas schema-3 pack. Game1 captures use `tools/p916-texture-proof/`;
  repeat commands, orientation/UV limits and verdict: `docs/reports/P920_REPORT.md`.
- **Test runners** — `tools/run-tests.sh`, `tools/build-tools.sh`,
  `tools/test-tiers/runner.py`.
  Training's complete Fast + Live cohort: `tools/run-training-tests.sh` (P882b).
- **`tools/core2txt` (P870/P870b)** — native `Core2Text`/`Text2Core` static-core
  text round trip (`FedSrv/FedSrv.CPP:10385-10480`): `.igc` → editable
  tab-delimited text (one CSV per native table, native headers/comments/columns)
  and back. All 13 static object types are ported (`src/Allegiance.Core/StaticCoreText/codecs/`), and
  `src/Allegiance.Core/StaticCoreText/CoreTable.cs` carries the shared native helpers. `.coremeta`
  preserves the version word, the record sequence, and the sparse non-text bytes
  (struct padding and the stale bytes after a string's NUL), which native itself
  cannot reproduce, for items whose table lines are unedited (a fingerprint per item;
  the tables always win, also for the order of the lines: LF1); `SelfTest` certifies
  all 100 shipped static cores are byte-identical after `.igc → text → .igc`. Certified by
  `tests/Allegiance.Core.Tests/P870Core2TxtTests.cs` and
  `tests/Allegiance.Core.Tests/P870StaticCoreLoaderTests.cs`; edits of every launcher and
  every table against the sidecar: `tests/Allegiance.Core.Tests/LF1LauncherRowsTests.cs`,
  hangar over loopback: `tests/Allegiance.ClientCore.MonoGame.Tests/LF1LauncherHangarLiveTests.cs`.
  Step-by-step guide to editing one value: `docs/EDIT_A_CORE.md` (MA-051).
- **`tools/corecheck` (MA-049/MA-050)** — `check` lists everything wrong with a core
  in plain words, errors apart from warnings; `compare` lists what changed by item.
  Rules with their native lines: `tools/corecheck/CoreChecker.cs`. It has no parser of its
  own: values are named by the text codecs' write side (`tools/corecheck/CoreItems.cs`),
  text cores are written back and compared cell by cell (`tools/corecheck/TextEcho.cs`), and
  `src/Allegiance.Core/StaticCoreText/CoreTextProblems.cs` collects what the text reader
  otherwise stops at (the game passes none and still throws). Guide: `docs/CORE_CHECKER.md`.
  Tests: `tests/Allegiance.Core.Tests/MA049CoreCheckerTests.cs`.
- **`tools/mapview` (MA-052)** — draws an `.igc` map as one self-contained page (sector
  graph, and each sector to scale) and prints the counts as text or JSON. It reads the
  file with `IgcReader` and `src/Allegiance.Core/Model/MissionMap.cs`, like the server;
  base sizes and the start ability come from the core. What is counted and what gets a
  warning: `tools/mapview/MapReport.cs`; the page: `tools/mapview/MapPage.cs`. Guide:
  `docs/MAP_VIEWER.md`. Tests, one server boot per shipped map:
  `tests/Allegiance.Core.Tests/MA052MapViewerTests.cs`.
- **Expansion core (P1157/P1158)** — a stock static core plus our own rows, built
  locally and never committed. `expansions/crystal/expansion.json` reserves ids and
  tech bits and names stand-in art; `expansions/crystal/rows/` holds the rows
  (civ 150 Crystal Parasite, hull 1500, Lance part and projectile 1010, tech bit
  399; Cure Lance 1011, tech bit 398, which only the server gives: `techBitsGrantedByServer`). `tools/core2txt/ExpansionBuilder.cs` checks and compiles,
  `tools/build-crystal-core.sh` runs it and can make a playable artwork overlay.
  Off by default: `staticCore=PCrys001.igc` turns it on. The client's hull tables
  follow the mission's core (`UseCatalogHulls`,
  `src/Allegiance.ClientCore.Game/Game1.Orders.cs`). Native: `Text2Core`
  (`missionigc.cpp:2358`), starting techs (`missionigc.cpp:3869-3883`). Tests:
  `tests/Allegiance.Core.Tests/P1157ExpansionBuilderTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1158CrystalFighterLiveTests.cs`;
  captures: `tools/p1158-crystal-proof/`. Report: `docs/reports/CRYSTAL_CORE_P1157.md`.
  The playtest hull `cryfig01` (P1181a) is private art, never committed; it goes in
  with `--overlay --art`. Report: `docs/reports/CRYSTAL_PLAYTEST_HULL_P1181A.md`.

## 8. Parity matrices (`docs/parity`)

- **Native n/a ruling audit (P868)** — all 199 original exclusions are
  classified in `docs/parity/p868-na-audit.csv`: A is a justified exclusion,
  B is behavior (implemented or explicitly partial), C needs a product
  decision (partial). General-matrix identities use `area::native_item`.
  `tools/p868-na-audit.py` checks coverage, statuses and citation integrity;
  `docs/reports/P868_REPORT.md` records decisions, remaining branches and gates.
  Later exclusions retain that inventory: `docs/parity/p903-exclusions.csv`
  records the source-confirmed unused `Ballot::Cancel`; the same validator checks
  its supplemental classification. `docs/reports/P903_REPORT.md` audits default
  NPC travel, replay identity and the distinct offline export/live text-import paths;
  tool reachability/scorer policy remains deferred.
- **`docs/parity/parity-matrix.csv`** — the master native-behaviour parity
  matrix (rows closed with `done` / `done-visual` / `n/a` per the lane rules; a `design-replaced` native_class row is credited only when complete with a `REPLACED:` reason and is reported in its own scorecard column).
- **`docs/parity/sim-rules-matrix.csv`** — sim-rule equivalence rows.
- **Rule reachability (P832a)** — every sim row is `production`, `config-only`
  (experimental opt-in), or `test-only` (including missing executable paths).
  `scripts/parity-scorecard.py` credits completed production rows only, retaining
  other eligible rows in the denominator. The **FedSrv mission rules
  (event-driven)** family inventories full native mission/handler bodies;
  `tools/p832a-mission-rules-audit.py` reconciles their source inventory.
- **`docs/parity/fedmsg-wiring.csv`** — wire-message wiring audit.
- **`docs/parity/p650-core-constants.csv`** — native float/constant tuning.
- **P874 area matrices (`docs/parity/*-matrix.csv`)** — per-area native behaviour
  inventories with the full 17-column sim-rule shape and a `reachability`
  column: `lobby-matrix.csv` (lobby server), `soundengine-matrix.csv` (audio
  behaviour), `allsrvui-matrix.csv` (server-admin capabilities), `effect-matrix.csv`
  (gameplay-timed effects; visual families are summary `n/a` rows),
  `bots-matrix.csv` (Pigs/Wopr bot rules, cross-refs `p819-bot-policy.csv`),
  `model-tools-matrix.csv` (mdlc/mdledit features ported to
  `tools/mdl-to-glb`). All wired into `scripts/parity-scorecard.py`.
- Wave reports: `docs/reports/P664_PARITY_WAVE3.md` … `P7xx_PARITY_WAVE*.md`.
- Every parity row needs an executable path + a test — see `docs/CI_TEST_GATES.md`.

## 9. Rig / runner / CI

- **Restart migration barrier (P965)** — `src/Allegiance.Server/Server.Lobby.cs`
  holds countdown, auto-restart, ready and manual starts while that fresh mission
  has a `PendingRotationTail`; completion retries preserved readiness and keeps
  absolute restart/briefing targets. Native synchronous reset precedes the next
  start check (`FedSrv/fsmission.cpp:3433-3546`, `FedSrv/FedSrv.CPP:8234-8241`).
  Loopback event-order proof (24/64 peers):
  `tests/Allegiance.ClientCore.Tests/P965RestartMigrationBarrierTests.cs`;
  report: `docs/reports/RESTART_MIGRATION_BARRIER_P965.md`.
- **P807 handoff loopback diagnostics (P960)** — bounded simulation/receipt waits
  and failure snapshots (match, condition, identities, readiness and captured console)
  in `tests/Allegiance.ClientCore.Tests/P807GameOverHandoffTests.cs`.
  Investigation and qualification: `docs/reports/P807_HANDOFF_HANG_P960.md`;
  the historical workstation-only two-handoff timeout remains unconfirmed.
- **Client receipt / empty space (TF1)** — two helpers for live tests. `tests/_shared/ClientReceipt.cs` waits until the
  client has read all the server sent so far: a marker behind the last message, no extra tick, no sleep.
  `tests/Allegiance.Core.Tests/EmptySpace.cs` removes the rocks the server adds at random to a file map's empty sectors
  (`src/Allegiance.Core/Model/Mission.FileMap.cs`). Causes and numbers: `docs/reports/FLAKY_TESTS_TF1.md`.
- **Private core per test class (TF16)** — `StaticCoreCache.Shared` keeps one core per path, so every server a test
  started with the plain artwork path read the same instance; a test that put its own hull, part or station type into
  it changed what later tests in that process saw. `tests/_shared/OwnCoreArtRoot.cs` names the same folder under its own
  name for `ServerConfig.ArtPath`; `tests/Allegiance.Core.Tests/SharedCoreWriteGuardTests.cs` compares the shared stock
  core with a fresh parse. Table of every writing test: `docs/reports/SHARED_CORE_TF16.md`.
- **Allocation and wire observation boundaries (P1060)** —
  `tests/Allegiance.ClientCore.MonoGame.Tests/NoGcAllocationWindow.cs` protects
  strict per-thread zero-byte measurements from GC allocation-context retirement;
  its process-wide collector reservation requires the nonparallel allocation
  collection. `tests/Allegiance.ClientCore.Tests/DeadLatchRespawnLiveTests.cs`
  drains death delivery before advancing the next simulation phase, and
  `tests/Allegiance.Core.Tests/GameOverPlayersWireTests.cs` checks exact connected
  simulation-clock intervals, excluding a disconnected gap. Root-cause evidence:
  `docs/reports/TEST_FLAKES_ROOT_CAUSE_P1060.md`. No product or native rule change.
- **`tools/run-tests.sh`** → `tools/test-tiers/runner.py` — the shared
  fast/live/perf tier runner (`--tier fast|live|perf|all`). Docs:
  `docs/reports/TT1_TEST_TIERS.md`, `docs/TEST_FLAKES.md`.
- **Clean-clone source guard (CI-2 / P1049b)** — syntax-only resource/skip audit
  in `tests/Allegiance.Core.Tests/CleanCloneSkipGuardTests.cs`; every file is read,
  a conservative marker/escape check selects parsing, and nonempty closures use
  value facts. Its fixture checks indirect artwork, skip and GPU violations. Evidence:
  `docs/reports/CI_FAST_TIMING_P1049.md` (P1049b).
- **`tools/build-tools.sh`** — builds every `tools/*/*.csproj` (as `ci.yml`).
- **.NET 10.0.16 security baseline (P1136)** — every SDK pin is **10.0.405**, the first SDK that
  ships the ASP.NET Core **10.0.16** runtime pack fixing GHSA-rqwp-67g9-2w53 / CVE-2026-136568
  (ASP.NET Core DoS; affected `>= 10.0.0, < 10.0.16`): `.github/workflows/ci.yml`,
  `release.yml`, `rust.yml` and the build stages of `src/Allegiance.Server/Dockerfile`,
  `src/Allegiance.Lobby/Dockerfile`, `src/Allegiance.ClientCore.Browser/Dockerfile`,
  `tools/vizfight/Dockerfile`. Runtime images are `aspnet:10.0.16`
  (`src/Allegiance.Lobby/Dockerfile`; `tools/vizfight/Dockerfile`), the browser generation's
  `Microsoft.AspNetCore.Components.WebAssembly`/`.DevServer` are 10.0.16
  (`src/Allegiance.ClientCore.Browser/Allegiance.ClientCore.Browser.csproj`) and
  `src/Allegiance.ClientCore.Game.Browser` pins the KNI-transitive `Microsoft.Extensions.Validation`
  to 10.0.16, so a restore with the NuGet audit on reports no `NU1901`–`NU1904`. The Native AOT
  server image still ends on `runtime-deps:10.0` (no managed runtime there). Receipt:
  `docs/reports/P1136_REPORT.md`.
- **`.github/workflows/ci.yml`** — CI: build solution, build tools, Fast tier,
  replay benchmark. `.github/workflows/guard.yml` — the publish guard.
- **`docs/reports/P597_PRIVATE_PATHS_AND_CLEAN_CLONE.md`** — how the private
  artwork/native corpus is kept out of the public clone.

## 10. Dev tooling (P811)

- **Home geometry / pod and strike audit (P925)** — `tools/p925-home-geometry/`
  dumps native station launch/bay planes, aleph entry envelopes and seeded
  file-map rock approach lanes, and runs sampled-pose pod / three-bomber
  loopback fixtures. `tools/p925-home-audit.py` joins b63 receipts by match,
  home and civilization; fixtures: `tools/test_p925_home_audit.py` and
  `tests/Allegiance.ClientCore.Tests/P925HomeGeometryTests.cs`. Event-only
  actual-target/first-radius pod receipts live in
  `tools/allegiance-mcp/BotManager.HomeTelemetry.cs`; strike edges include UTC
  and target geometry. Existing controls and strategy are unchanged. Report:
  `docs/reports/P925_REPORT.md`.

- **Allegiance Index (AIX1/AIX2)** — session effective-player benchmark in
  `scripts/allegiance-index.py`, with stdlib fixture tests in
  `scripts/tests/test_allegiance_index.py`; formula and usage in
  `docs/PERFORMANCE.md`, batch hook in `tools/aix-batch.md`, hardware and
  reference data under `docs/benchmarks/`. Calibration, evidence coverage and
  history: `docs/reports/AIX1_REPORT.md`. AIX2 adds schema-2 rig cards (a
  machine list with roles and P/E cores), weighted cores (P + 0.5·E),
  AIX/server-core and AIX/total-core, and the shared-machine AIX-S variant
  with the client `[frameprof]` frame-time log: `docs/reports/AIX2_REPORT.md`.
  Modern tooling; no native rule.

- **`GLOSSARY.md`** — this file; update it when adding a system.
- **`scripts/dev-stack.sh`** — one-command local stack
  (`up|down|status`; `--local` processes or `--docker` compose; `--bots`,
  `--client`, `--map-gen`, `--map-seed`). See `QUICKSTART.md`.
- **`QUICKSTART.md`** — how to get the whole stack running quickly.
- **Reproducible generated maps** — `--map-seed N` /
  `MapGenConfig.Seed` → `MapGenParams.Seed` →
  `MissionMapGenerator.Generate` with a `SeededMapRandom`; the server logs
  `topology=… seed=N (…sectors/…warps/…stations/…asteroids)` on one line.
  Tests: `tests/Allegiance.Core.Tests/MapGenSeedReproTests.cs`.

## 11. Map generation (`src/Allegiance.Core/MapGen`)

- **Moving warps (WP1)** — every game puts the warps (alephs) of each sector on
  new places around a ring, before asteroids and treasures, as native does for
  files (`Igc/missionigc.cpp:3913-3971`) and generated maps
  (`Igc/mapmakerigc.cpp:362-424`): `src/Allegiance.Core/MapGen/WarpPlacement.cs`.
  The map seed decides the places. Lessons keep their file's places.
  `src/Allegiance.Core/Model/WarpName.cs` reads the marks in a warp's name:
  `*` = fixed warp, `+` with `:number` = mass limit (`Igc/warpIGC.cpp:59-79`).
  Tests: `tests/Allegiance.Core.Tests/WP1MovingWarpsTests.cs`,
  `tests/Allegiance.Core.Tests/WP1WarpServerTests.cs`; bot matches:
  `tools/p1007-skirmish-proof/WarpWatch.cs`; report: `docs/reports/MOVING_WARPS_WP1.md`.
- **`MissionMapGenerator.cs`** — the procedural map generator (port of native
  `mapmakerigc.cpp`), producing `MissionMap` records. Its special-asteroid
  classes are the direct port of `Igc/asteroidigc.cpp` `NumberSpecialAsteroids`
  / `GetSpecialAsterioid` (`NumberSpecialAsteroids`, `SpecialAsteroidKind`,
  `SpecialAsteroidCapability`, `SpecialAsteroidOffset`): the three
  research-path switches select Uranium 0x10 / Silicon 0x20 / Carbonaceous 0x40
  for **generated and file maps alike** (`common.cpp:3052-3058`), and the
  per-sector start index is 1 or `randomInt(1, count)` inclusive. Generated maps
  take the switches from `MapGenParams.AllowExpansionPath` /
  `AllowTacticalPath` / `AllowSupremacyPath` (native `MissionParams`, fed from
  the game config); the file-map top-up takes `Mission.Research`. Tests:
  `tests/Allegiance.Core.Tests/P939SpecialAsteroidTests.cs`.
- **`MapGenParams.cs`** — per-run parameters incl. `Seed`.
- **`MapGenContext.cs`** — per-run plumbing (port of native `CMapData`).
- **`MapRandom.cs`** — the seeded/shared RNG abstraction.
- **`MissionMap.cs`** (`Model`) — the generated map that flows through
  `Mission.Assemble` like a file-decoded map.
- Topologies: `SingleRing`/`DoubleRing`/`BigRing`/`HiLo`/`HiHigher`/`LargeSplit`/
  `InsideOut`/`Star`/`PinWheel`/`DiamondRing`/`SnowFlake`/`Grid`/`EastWest`/
  `SplitBase`/`Brawl` (reports `P397`–`P402`).
- Server integration: `src/Allegiance.Server/Server.Lifecycle.cs`
  (`ToCoreParams`, `AssembleGameMission`), `ServerConfig.MapGenConfig`.

---

## Quick orientation by concept → files

| Concept | Key files |
|---|---|
| World assembly | `src/Allegiance.Core/Model/Mission.cs`, `src/Allegiance.Core/Model/Sector.cs` |
| Wire messages | `src/Allegiance.Core/Wire/*.cs` (+ `docs/parity/fedmsg-wiring.csv`) |
| Drop / reconnect | `src/Allegiance.Server/Server.ReconnectGrace.cs`, `src/Allegiance.Server/Server.Lifecycle.cs` (`ReleasePeerWithReason`), `src/Allegiance.ClientCore/Session/ConnectionSession.cs` |
| Server boot | `src/Allegiance.Server/Program.cs`, `src/Allegiance.Server/ServerConfig.cs`, `src/Allegiance.Server/Server.Lifecycle.cs` |
| HUD styles | `src/Allegiance.ClientCore.Game/Rendering/HudSettings.cs`, `src/Allegiance.ClientCore.Game/Rendering/ModernHudRenderer.cs` |
| Server browser / filters | `src/Allegiance.ClientCore.Game/LobbyGameSort.cs`, `src/Allegiance.ClientCore.Game/LobbyGameMetadata.cs`, `src/Allegiance.ClientCore.Game/Connect/LobbyBandLayout.cs` |
| Options menu | `src/Allegiance.ClientCore.Game/OptionsMenuModel.cs` |
| Chat pane filters | `src/Allegiance.ClientCore.Game/Rendering/ChatPaneModel.cs` |
| Map generation | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs`, `src/Allegiance.Core/MapGen/MapGenParams.cs` |
| Seed reproducibility | `src/Allegiance.Core/MapGen/MapRandom.cs`, `tests/Allegiance.Core.Tests/MapGenSeedReproTests.cs` |
| One-command stack | `scripts/dev-stack.sh`, `QUICKSTART.md` |
| Parity tracking | `docs/parity/*.csv`, `docs/reports/P7*_PARITY_WAVE*.md` |
| Test tiers | `tools/run-tests.sh`, `tools/test-tiers/runner.py` |

## 12. Player identity (P808a)

- **Lobby identity issuer / account** — stable account ID and unique callsign;
  passkeys and optional configured GitHub/Google/Steam proofs. Design:
  `docs/P808A_IDENTITY_DESIGN.md`; HTTP: `src/Allegiance.Lobby/Identity/IdentityEndpoints.cs`,
  `src/Allegiance.Lobby/Identity/PasskeyService.cs`,
  `src/Allegiance.Lobby/Identity/ExternalProviders.cs`.
- **Identity store / migration** — SQLite by default, PostgreSQL optionally;
  accounts, passkeys, sessions, challenges, device grants and enrolled servers:
  `src/Allegiance.Lobby/Identity/IdentityStore.cs`.
- **Device authorization / join ticket** — browser approves an in-game code;
  `src/Allegiance.ClientCore/Session/LobbyIdentityClient.cs`,
  `src/Allegiance.ClientCore.Game/Game1.Identity.cs`,
  `src/Allegiance.ClientCore.Game/IdentityScreenModel.cs`.
  `src/Allegiance.Core/Identity/JoinTokens.cs` signs/verifies short-lived ES256
  tickets in native LOGONREQ.ZoneTicket; canonical names/IDs bind in
  `src/Allegiance.Server/Server.Identity.cs`. Native:
  `Inc/ClubMessages.h:42-58`, `FedSrv/FedSrv.CPP:5824-5904`.
- **Verified game server / enrollment** — operator-approved persistent server
  credential in `src/Allegiance.Server/LobbyHeartbeat.cs`; verification metadata
  is authenticated by `src/Allegiance.Lobby/LobbyEndpoints.cs`.
  Public-only trust volume and optional PostgreSQL:
  `docker-compose.yml`, `docker/compose.override.postgres.yml`, `docker/README.md`.
- **Identity visual proof** — actual Game1 window with production sign-in code,
  renderer and HTTP client: `tools/p808a-identity-proof/Program.cs`.

## 13. Career / leaderboard (P808b/P808c)

- **Squad store + squad game results (P820a/P855/SIM-0765)** — persistent
  squads with native role membership (`src/Allegiance.Lobby/Squad/SquadStore.cs`);
  a finished qualifying squad game (native `RecordSquadGame`,
  `FedSrv/FedSrv.CPP:1198-1300`, gated at `fsmission.cpp:3421-3427`) rides the
  career match report (`/api/career/results`) and credits the winner squad one
  win, each loser squad one loss, idempotent per server+match.
  `src/Allegiance.Server/Server.Lobby.cs` (`ReportMissionResultsToLobby`),
  `src/Allegiance.Lobby/Career/CareerStore.cs`. Report
  `docs/reports/P855_REPORT.md`.
- **Career store + HTTP** — per-account per-civ career statistics, rank rules,
  leaderboard and profile descriptions on the lobby:
  `src/Allegiance.Lobby/Career/CareerStore.cs`,
  `src/Allegiance.Lobby/Career/CareerEndpoints.cs`,
  `src/Allegiance.Lobby/Career/CareerRankTable.cs`. Native:
  `FedSrv/FedSrv.CPP:1045-1103` (`SetCharStats`), `Inc/ClubMessages.h`.
- **Career wire contracts / client mirror** — `src/Allegiance.Lobby/Career/CareerContracts.cs`,
  `src/Allegiance.ClientCore.Game/Career/CareerModels.cs` (`CareerDto`),
  `CareerApiClient.cs` (HTTP read/edit).
- **Career screen models** — `src/Allegiance.ClientCore.Game/Career/CharacterInfoModel.cs`,
  `Career/LeaderboardModel.cs` (native `WinTrek/CharInfoScreen.cpp` /
  `leaderboardscreen.cpp` behaviour).
- **Career screens (P808c, both HUD styles)** — rendered in the MonoGame client,
  reached from the intro (Career menu): `src/Allegiance.ClientCore.Game/Game1.Career.cs`
  (drive + fetch), `Rendering/CareerScreenRenderer.cs` (draw both styles),
  `Game1.IntroScreen.cs` (`IntroView.Career`). Real-window captures in
  `docs/reports/P808C_assets/`; proof tool `tools/p808c-ui-proof/Program.cs`.
- **Reserved callsigns (P808c)** — the lobby exposes registered names
  (`src/Allegiance.Lobby/Identity/IdentityEndpoints.cs`, `IdentityStore.RegisteredCallsigns`)
  and the server caches them short-TTL, fail-open to refuse anonymous logons that
  would take a registered name: `src/Allegiance.Server/RegisteredCallsignCache.cs`,
  `Server.Dispatch.cs`.
- **Career lobby web pages (P808c)** — read-only ladder + player profile on the
  lobby site: `src/Allegiance.Lobby/wwwroot/ladder.html`, `ladder.js`,
  `profile.html`, `profile.js`, `career.css`.
- **Server-side GetExpMult career store (P864 / SIM-0528+0761)** — the port's
  in-memory stand-in for native's persisted per-player career score that
  `GetExpMult` weighs experience with (`timePlayed · persist.GetScore()`,
  `FedSrv/fsmission.cpp:3261-3272`): a server-lifetime dictionary keyed by
  character name (`src/Allegiance.Server/Server.cs` `_careerScores`), folded at
  each game over so career-based anti-stacking accumulates across games within a
  server run (cross-restart persistence is out of scope — no stats DB, P583).
  Consumed by `PlayerScore.ApplyGameOverExperienceBalance` (`PlayerScore.cs`)
  which applies the `GetExpMult` multiplier at all three `ProcessGameOver` call
  sites (connected, departed, commander) in
  `src/Allegiance.Server/Server.Lobby.cs` `FinalizeMissionScores`. Also adds
  native `PlayerScoreObject` command-time (`StartCommand`/`StopCommand`/
  `TimeCommanded`, `igc.h:5615-5630`) and the commander score
  (`SetCommanderScore`, `igc.h:5519-5527`), feeding the game-over commander
  selection and the lobby report's CommanderWin/CommanderLoss columns. Report
  `docs/reports/P864_REPORT.md`.

## 14. Match civilizations (P825)

- **Civilization rotation (P929, preset experiment)** — per-game `civRotation` (`off`, `alternate`) in
  `src/Allegiance.Server/ServerConfig.cs`; `src/Allegiance.Server/MatchCivilizations.cs` `Rotate` shifts the resolved
  civilizations one side per match (two teams: swap on even matches) so side and civ effects separate; receipts add
  `civRotation=… civShift=…`. Test: `tests/Allegiance.Core.Tests/P929CivRotationTests.cs`.
- **Home assignment trials (P924, preset experiment)** — per-game `homeSwap`
  (`off`, `on`, `alternate`) in `src/Allegiance.Server/ServerConfig.cs`;
  `src/Allegiance.Server/HomeAssignments.cs` permutes station owners before
  research resources and mission assembly. Geometry and authored files stay
  fixed; civilizations remain with their sides. Per-game rotation counters and
  seed/home receipts live in `src/Allegiance.Server/Server.Lifecycle.cs`.
  Evidence parser: `tools/p924-side-bias-audit.py`; audit and paired rig plan:
  `docs/reports/P924_REPORT.md`. This is an experiment policy, not a native rule.
- **Creation-time random civs** — `games[].civIds` accepts JSON `null` or `-1`
  for a fresh legal draw on boot and every rotation. `games[].civSeed` pins the
  sequence; each `[matchup]` logs a directly replayable match seed.
  `src/Allegiance.Server/MatchCivilizations.cs` implements swap-remove/refill
  (native `FedSrv/fsmission.cpp:175-198`, NA defaults `Igc/igc.h:1280-1281`),
  reusing `src/Allegiance.Server/Server.TeamCiv.cs`'s legal lobby pool. Fixed
  sides are excluded from random draws. `src/Allegiance.Server/Server.Lifecycle.cs`
  precomputes plans per game/side/civ before ticking; rotations select the actual
  rolled tuple without plan I/O. JSON sentinel adapter:
  `src/Allegiance.Server/CivIdsJsonConverter.cs`.
- **Race-matrix tally** — `tools/p819-side-bias-proof/matchups.py` reads assembly
  and game-over civ tuples, tallying wins/losses/draws by civ and side position
  for any number of sides. The same proof tool's `--random-rotation` mode runs
  consecutive local showcase matches. Report: `docs/reports/P825_RANDOM_CIVS.md`.

## 15. Civilization strategy observations (P1000)

- **CivProfile / prerequisite graph** — immutable core/settings/civ snapshots,
  per-station masks, all prerequisite providers, exact-replayed candidate routes,
  hull/part/damage/economy specifications and accumulated GA in
  `src/Allegiance.Core/Strategy/CivProfile.cs`. Cache uses weak core ownership and
  a content identity including version and equipment subtype data.
- **Portfolio choice** — public-opponent, crew/funding/time-aware power spikes
  and deterministic primary/counter selection in
  `src/Allegiance.Core/Strategy/CivPortfolio.cs`; server policy wiring
  and bounded grant/damage/economy/station-loss receipts in
  `src/Allegiance.Server/Server.CivStrategy.cs`. `bots.civStrategy` defaults off;
  P1000 supplies profiles; P1001 activates commander/fleet execution behind the same flag.
- **Receipt audit / comparison** — `tools/p999-civ-strategy/receipts.py` parses
  match-stamped JSON windows; the tool's `--production` mode exports the loaded
  profile choices and ordering witnesses. Tests:
  `tests/Allegiance.Core.Tests/P1000CivProfileTests.cs`,
  `tests/Allegiance.ClientCore.Tests/P1000CivStrategyLoopbackTests.cs`.
  Report: `docs/reports/CIV_STRATEGY_PROFILE_P1000.md`.

- **Civ strategy execution (P1001, default off)** — runtime portfolio orders in
  `src/Allegiance.Core/Strategy/CivExecutionPlan.cs` use the existing briefing;
  `tools/allegiance-mcp/ResearchCommander.CivStrategy.cs` separates bounded research,
  construction, repair and delivery jobs with wallet settlement and rock leases.
  `tools/allegiance-mcp/CivLoadoutPolicy.cs` ranks complete fits by live GA and
  public opponent defenses; `tools/allegiance-mcp/BotManager.CivStrategy.cs`
  shares duties across showcase/skirmish, rotation and worker recovery, retaining
  the existing SC7 strike quorum where feasible; support uses fighter seats and
  preserves scout, recon and strike allocations.
  ON flight-goal liveness reuses P707 thrust pulses; regression coverage is in
  `tests/Allegiance.ClientCore.Tests/P1001CivLivenessTests.cs`.
  Bounded exploration in `tools/allegiance-mcp/CivCoverage.cs` is distinct from
  sortie duties in `tools/allegiance-mcp/BotManager.CivMechanisms.cs` and actual
  stage evidence in `src/Allegiance.Server/Server.CivCoverage.cs`;
  `tools/p999-civ-strategy/coverage_receipts.py` audits the separate stages.
  Reused native gates: `docs/parity/p1001-native-gates.csv`; report:
  `docs/reports/CIV_STRATEGY_COMMANDER_P1001.md`.

## 16. VR client (`src/Allegiance.ClientCore.Vr`, `ClientCore.Game/Vr`)

No native analogue: native Allegiance has no VR, so there is no parity matrix.

- **Opt-in VR** — `--vr` or `ALLEGIANCE_VR=1`; `ALLEGIANCE_OPENXR_LOADER` names
  the `openxr_loader.dll` (for example SteamVR's). Without either, nothing
  changes. Key: `src/Allegiance.ClientCore.Vr/VrOptions.cs`; the head hook is in
  `src/Allegiance.ClientCore.MonoGame/Program.cs`.
- **Frame sink seam** — at the start of `Draw` the game asks the
  `IVrFrameSink` for the frame's two eye views (`BeginFrame`), and hands it the
  finished frame just before the window present (`SubmitFrame`). `VrFrameSinkHost` attaches the
  sink, hands pacing to the headset (vsync, the fixed time step and the
  inactive-window sleep off) and drops a sink that fails or throws: the fixed
  step and the sleep come back, vsync stays off until restart. Key:
  `src/Allegiance.ClientCore.Game/Vr/IVrFrameSink.cs`,
  `src/Allegiance.ClientCore.Game/Vr/VrFrameSinkHost.cs`,
  `src/Allegiance.ClientCore.Game/Game1.Vr.cs`.
- **Eye passes** (milestone 2) — when the headset gives eye views, `Draw`
  resolves the game camera once, then runs its 3-D scene once per eye into an
  eye render target (`for (int vrPass ...)` in `Game1.Rendering.cs`, body not
  re-indented). `VrEyeCamera` turns the game camera into the eye's: head
  rotation in the camera's frame, eye offset added to `cameraEye` (one game unit
  is one metre), the headset's field of view with the game's depth terms. The
  second eye skips per-frame work (`VrRepeatPass`: particle emission, clocks,
  telemetry, the target preview). Upscaling, HDR, bloom, antialiasing and soft
  particles are off in eye passes. The HUD is then drawn into its own image
  over a transparent clear. Key: `src/Allegiance.ClientCore.Game/Vr/VrEyeCamera.cs`,
  `src/Allegiance.ClientCore.Game/Vr/VrStereoFrame.cs`.
- **VR HUD zones / HUD image** (layer 4, MA030) — a stereo frame's HUD image is always
  1280 by 720 (`VrHudZones.ImageWidth`, `ImageHeight`), whatever the window's size, so
  Classic's ten cut-outs and their places are the same in every window. Other skins, or a
  layout check that fails, show the whole image on one panel. `Game1.HudViewport` is the
  size the last frame's 2-D screens were laid out in (the HUD image after a stereo frame,
  the window after a flat one): hit tests read it, never `GraphicsDevice.Viewport`, and
  `Game1.HudMouse`/`WindowToHud` bring the window's mouse and touches onto it. Key:
  `src/Allegiance.ClientCore.Game/Vr/VrHudZones.cs`,
  `src/Allegiance.ClientCore.Game/Game1.VrHud.cs`,
  `src/Allegiance.ClientCore.Game/Vr/VrScreenPointer.cs`. Design:
  `knowledge/vr-hud-design.md`. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/VrHudZonesTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/MA030VrHudAnySizeTests.cs`, which runs the real
  game with a fake headset (`tools/ma030-vr-hud-proof/Program.cs`).
- **VR comfort / VR fallback** (MA-031) — two options, off by default, in `player.json` and at the end of the
  Ctrl+F6 panel when VR was asked for. The **vignette** (`VrVignette`, `VrVignetteMotion`) is one ring mesh placed by
  direction from the head, drawn into each eye after the scene and before all of the HUD; it follows the ship's turn
  rate and acceleration. **Snap turn** (`VrSnapTurn`) turns the headset's two eye poses in the seat by 30° steps before
  the game reads them, so the ship, aim, HUD and presenter never see it. When the headset or its images fail
  (`VrStop`), the game draws the same frame flat, shows one message (`VrFallbackNotice`) and Ctrl+Home tries again
  through `Game1.VrSinkAgain`. MonoGame reports neither an image OpenGL could not make nor drawing into one that is
  gone, so the game asks both itself (`TryNewImage`, `CheckVrImages`). Key:
  `src/Allegiance.ClientCore.Game/Game1.VrComfort.cs`,
  `src/Allegiance.ClientCore.Game/Vr/VrVignette.cs`,
  `src/Allegiance.ClientCore.Game/Vr/VrSnapTurn.cs`,
  `src/Allegiance.ClientCore.Game/Vr/VrFallbackNotice.cs`. Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/MA031VrComfortTests.cs`, which runs the real game with a fake headset
  (`tools/ma031-vr-comfort-proof/Checks.cs`). Report: `docs/reports/VR_COMFORT_MA031.md`.
- **OpenXR presenter** — an OpenXR session over the platform's own GL binding
  (`GlContextBinding`): `XR_KHR_opengl_enable` with WGL on Windows and GLX on X11,
  `XR_MNDX_egl_enable` for Wayland's EGL, and `XR_KHR_opengl_es_enable` with the
  EGL/GLES binding on Android (`GlesAndroidBinding`). A stereo frame goes out as a
  projection layer (one swapchain
  per eye) plus the HUD on a quad 2 m ahead, sized to the game
  camera's vertical field of view and blended by its alpha. A flat frame (no
  tracked pose) goes out as milestone 1's opaque quad, 2.4 m wide. `GlBlitter`
  copies framebuffer 0 and the eye textures (rows flipped) into the swapchains
  with `glBlitFramebuffer`, its entry points from SDL on the desktop and from
  libGLESv2/`eglGetProcAddress` on Android. Any failure logs
  `[vr] running flat: <reason>` and tears OpenXR down. Key:
  `src/Allegiance.ClientCore.Vr/OpenXrPresenter.cs`,
  `src/Allegiance.ClientCore.Vr/GlBlitter.cs`,
  `src/Allegiance.ClientCore.Vr/GlContextBinding.cs`,
  `src/Allegiance.ClientCore.Vr/VrSessionLifecycle.cs`,
  `src/Allegiance.ClientCore.Vr/VirtualScreen.cs`.
- Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/VrPresenterTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/VrFrameSinkHostTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/VrEyeCameraTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/VrScenePassTests.cs`. Survey,
  decisions and traps: `knowledge/vr-client-survey.md`.
- **Controller flight input (P1115)** — one OpenXR action set (`allegiance_flight`) built from
  `src/Allegiance.ClientCore.Game/Vr/VrActionCatalog.cs` (the single table of action names,
  types and suggested bindings: Oculus Touch, KHR simple, and the two WMR profiles Monado
  presents). `src/Allegiance.ClientCore.Vr/OpenXrActionSet.cs` creates/attaches it and polls it
  once per headset frame; `VrControllerState` travels to the game on `IVrFrameSink.Controllers`.
  There is no second flight model: `VrFlightMapping` feeds the sticks/grips through
  `GamePadFlightRoles` into a `JoystickFlightController` (same dead zone, rescale
  and throttle latch), strafe becomes the side-thruster bits, and buttons reuse the key paths in
  `Game1.ApplyVrFlight` (`src/Allegiance.ClientCore.Game/Game1.VrInput.cs`). P1118 gives the
  controllers their OWN latch instance (`_vrFlight`) instead of the pad/touch one, so no latch is
  fed two axis sets in a frame; `FlightThrottleArbiter`
  (`src/Allegiance.ClientCore.Game/Flight/FlightThrottleArbiter.cs`) hands the throttle between the
  pad/touch latch and the VR latch — the source whose throttle axis moved last owns it, losing a
  source hands it on (P1120: a VR *tracking* loss is not a lost source — it neither hands the
  throttle away nor resets the VR latch, so a Quest aim-pose blip costs only the frames it lasts)
  — and the analog-source order lives in
  `Game1.ApplyAnalogFlightSources` (`src/Allegiance.ClientCore.Game/Game1.FlightSources.cs`). The
  aim pose is the
  menu pointer: `VrScreenPointer` crosses the ray with the screen quad (`VirtualScreen` when
  flat, `VrHudZones.ModalPanel` in stereo) and the hit becomes the `MouseState` the port's
  pointer surfaces read. Recenter comes from either thumbstick click or a held menu button
  (`VrMenuButton`), beside the joystick's ViewRecenter.
- **Android OpenXR app (P1117)** — the Quest head runs OpenXR on its own runtime.
  `VrActivity` (`src/Allegiance.ClientCore.Android/VrActivity.cs`) is the immersive
  activity: Meta's `com.oculus.intent.category.VR` launcher category, landscape,
  black full-screen theme, `singleTask`, and the Khronos loader from the pinned
  `org.khronos.openxr:openxr_loader_for_android` AAR (`libopenxr_loader.so` in the
  APK). Before the instance exists, `AndroidLoaderInit` calls `xrInitializeLoaderKHR`
  with the app's JavaVM and Activity (`XR_KHR_loader_init_android`;
  `src/Allegiance.ClientCore.Android/AndroidJni.cs` reads the VM from JNI slot 219).
  The command is an extension entry point, not a loader export, so it is fetched
  with `xrGetInstanceProcAddr(XR_NULL_HANDLE, "xrInitializeLoaderKHR", …)` and
  called through the returned pointer (P1121,
  `src/Allegiance.ClientCore.Vr/AndroidLoaderInit.cs`;
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1121AndroidLoaderInitTests.cs`
  stands a fake loader behind Silk's native context); then `xrCreateInstance` chains `XrInstanceCreateInfoAndroidKHR`
  (`XR_KHR_android_create_instance`). The session binds to MonoGame's EGL/GLES
  context (`GlesAndroidBinding`). The 2-D panel stays in `MainActivity` (Meta treats
  a VR-category activity as immersive, so it cannot double as the panel) as the
  implicit-intent / explicit-`am start` entry; an OpenXR failure does **not** start
  it: since P1122b the fate of a failed presenter is decided by
  `src/Allegiance.ClientCore.Vr/VrFallback.cs` and the game keeps running flat in
  `VrActivity` (one activity, one `Game`, one process). Both activities boot the
  same game through `AndroidGameBoot`; session focus pauses/resumes the P1116 local
  skirmish through `VrSessionLifecycle.OnFocus`. Report:
  `docs/reports/QUEST_Q5_ANDROID_OPENXR_P1117.md`.
- **Android fall-back and case-blind art names (P1122 / P1122b)** — every
  `OpenXrPresenter` failure runs the game flat in `VrActivity` through
  `src/Allegiance.ClientCore.Vr/VrFallback.cs` (`VrFallback.LogLine`,
  `VrFallbackReporter`): a start failure logs and keeps the game flat in this
  activity — it never starts `MainActivity`, never finishes, never stops the loop —
  and a session lost after frames were shown does the same. The flat pacing comes
  back from `VrFrameSinkHost.Drop`; `StopGameLoop` (`MonoGameAndroidGameView.Stop`)
  remains only in `OnDestroy`. The shared P501 key routing lives in
  `src/Allegiance.ClientCore.Android/AndroidHardwareKeys.cs` because the immersive
  activity is the flat app on a phone/emulator. Artwork lookups are case-blind like
  native's Windows file system: `src/Allegiance.ClientCore.Game/Assets/CaseBlindAssetIndex.cs`
  gives `DirectoryAssetSource` and the Android head's `AndroidAssetSource` a
  one-time lower-cased name index (exact spelling first, ambiguous fold reported and
  never guessed), and `packaging/generate-manifest.py` matches token aliases
  case-insensitively for artwork suffixes (`Misslebmp.mdl`). Tests:
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1122AndroidFallbackAndAssetCaseTests.cs`,
  `tests/Allegiance.Core.Tests/PackagingManifestTests.cs`. Reports:
  `docs/reports/ANDROID_FALLBACK_AND_ART_CASE_P1122.md`,
  `docs/reports/ANDROID_FALLBACK_P1122b.md`.
- **Rust WebSocket upgrade and source admission (RS-H30)** — the HTTP/1 upgrade half of the C# WebSocket
  listener in `src/Allegiance.Server.Rust/src/net/ws_upgrade.rs`: bounded request-head parsing with
  Kestrel's 431/414/400/404/403/408/429/503 refusal shapes, the exact configured path rule, one-header
  exact Origin allow-list, the single `allegiance-fed-v1` subprotocol, SHA-1/Base64 accept key, RFC 1123
  Date, trusted-proxy (`X-Forwarded-For`/`X-Forwarded-Proto`, one symmetric hop, known proxies only)
  client-address resolution, both admission layers (physical connection + upgrade source) with IPv6 /64
  budget keys, attempt windows, live/pending leases and inclusive expiry, the handshake dead-line abort
  with no bytes, and uint32 peer-id exhaustion. Independent production C# oracle and unchanged-client
  handshake: `tools/rs-ws-oracle/README.md`; scripted byte-equal goldens
  `tests/Allegiance.Server.Rust.Tests/fixtures/ws-upgrade/`; equality/alloc proof
  `tests/Allegiance.Server.Rust.Tests/ws_upgrade.rs` and `ws_upgrade_alloc.rs`; proof endpoint and
  report-only benchmark `src/Allegiance.Server.Rust/examples/ws_upgrade.rs`. Receipt:
  `docs/reports/RS_H30_WS_UPGRADE.md`. Native TCP admission notification is
  `FedSrv/FedSrv.CPP:4536-4546`; every HTTP/WS rule is explicitly a C# port policy
  (`WebSocketServerTransport.cs:57-149`, `WebSocketAdmission.cs:8-82`, `WebSocketConfig.cs:7-69`).
  Framing after the upgrade and the send queue are RS-H31 (`net/ws_peer.rs`); TLS and message semantics
  remain later sessions.
- **Rust WebSocket framing and backpressure (RS-H31)** — the post-upgrade half of the C# WebSocket
  listener in `src/Allegiance.Server.Rust/src/net/ws_peer.rs`: masked binary frame parsing with FIN/
  continuation and control frames on their own lane, capped message assembly (pre-logon cap until
  authentication, then the authenticated cap) from pooled buffers, per-fragment and whole-message
  deadlines with their `fragment`/`idle` causes, the exact refusal paths (text, reserved opcode, RSV,
  bad continuation, fragmented control) and close reasons/codes, plus the `WebSocketSendQueue` model —
  FIFO key-0 guarantee, keyed replace-in-place while pending but not once in flight, guaranteed age
  limit, byte/entry caps that shed best-effort traffic first and retire a guaranteed flood, flush-then-
  close, cancellation, and the `QueueReceipts` counters/high-water the C# egress accounting reports.
  Independent production C# oracle and unchanged-client logon: `tools/rs-ws-oracle/README.md`; scripted
  byte-equal goldens `tests/Allegiance.Server.Rust.Tests/fixtures/ws-peer/`; equality/alloc proof
  `tests/Allegiance.Server.Rust.Tests/ws_peer.rs` and `ws_peer_alloc.rs`; proof endpoint and report-only
  benchmark `src/Allegiance.Server.Rust/examples/ws_peer.rs`. Receipt:
  `docs/reports/RS_H31_WS_FRAMES_BACKPRESSURE.md`, measurements
  `docs/reports/RS_H31_WS_PERFORMANCE.json`, parity `docs/parity/rs-h31-ws-peer.csv`. Every framing and
  queue rule is a C# port policy (`WebSocketServerTransport.cs:190-262,300`,
  `WebSocketSendQueue.cs:11-70`); native DirectPlay-era clients never speak HTTP/WS.
- **WebSocket oracle counter sync (RS-F08)** — the independent C#/Rust differential driver
  `tools/rs-ws-oracle/Program.cs` reads both admission layers' `attempts/live/pending/sources` only after an observable
  server-side event instead of a fixed delay: a `send` that completes a request head waits for the peeked response head
  and then the join callback (101) or the physical lease release (refusal), `close` waits for `OnPeerLeft` then the
  source and physical lease releases, and a `stall` waits for handshake-deadline aborts. Each wait is bounded (12 s) and
  fails the run with the step, connection, op and counters it observed. The Rust driver
  `src/Allegiance.Server.Rust/examples/ws_upgrade.rs` is a single-threaded owner, so it needed no sampling change.
  `tools/rs-ws-oracle/check.py` runs the C# driver with `WSD_TRACE=1` and appends the traced steps to a mismatch, and its
  third compiled control (an extra upgrade-source attempt charge) must fail strict on `[1].source.attempts`. Goldens
  `tests/Allegiance.Server.Rust.Tests/fixtures/ws-upgrade/` are byte-identical. Report:
  `docs/reports/RS_F08_WS_ORACLE_SNAPSHOT.md`; flake ledger `docs/TEST_FLAKES.md` (RS-H39 resolved).
- **WebSocket 1002 close-frame teardown (RS-F09)** — a frame the managed stack rejects itself triggers
  `ManagedWebSocket.CloseWithReceiveErrorAndThrowAsync`, which writes the RFC 6455 `1002` close frame and throws
  `WebSocketException` `Faulted`; that frame only sits in Kestrel's response path, and the request-end teardown
  (`Http1OutputProducer.Dispose` → `_pipeWriter.Abort()`) drops whatever the send loop has not written. The transport
  (`WebSocketServerTransport.cs`, `AwaitPeerClose`) therefore defers the hard teardown of such a peer until the peer
  ends the connection (its answer to the close frame) or `min(2 s, sendTimeoutSeconds)` expires, so the frame and the
  teardown are ordered instead of racing; the transport's own silent `ProtocolError` refusals (text, fragment count,
  cap, fragment deadline) keep aborting at once and still send no frame. Proof: regression
  `tests/Allegiance.Core.Tests/Transport/RSF09WebSocketProtocolCloseTests.cs` and the unchanged
  `frame-violations` goldens; report `docs/reports/RS_F09_WS_PROTOCOL_CLOSE.md`.
- **Rust directory and discovery (RS-H32)** — the service plane in
  `src/Allegiance.Server.Rust/src/service/directory.rs` with its own module index (`service.rs`):
  `discovery` is the UDP "Find Server" responder (`DiscoveryResponder.cs:1-218`,
  `DiscoveryProtocol.cs:32-162`) — a bounded JSON request scanner, the magic/protocol gate with its
  member defaults and case-insensitive names, verbatim nonce echo, the per-wall-second rate window,
  every silent drop, and the PascalCase reply with the optional `udpPort`/`hostLink` members, written
  into the caller's buffer (zero steady-state allocation). `client` is the lobby listing half of
  `LobbyHeartbeat.cs` (register/refresh/delete, the register payload with the native mission and slot
  fields, the ten-second coalesce window, dirty publication, 409 re-register, shutdown delete) driven by
  an injected millisecond clock and a `Transport` seam, with `HttpTransport` as the plaintext
  loopback/LAN implementation. `latch` is the discovered-object membership bitset
  (`DiscoveryLatch.cs:8-113`). Independent C# oracle, scripted goldens, negative controls and the
  genuine-lobby proof: `tools/rs-directory-oracle/README.md`; fixtures
  `tests/Allegiance.Server.Rust.Tests/fixtures/directory/`; equality/alloc proof
  `tests/Allegiance.Server.Rust.Tests/directory.rs` and `directory_alloc.rs`; proof driver and
  report-only benchmarks `src/Allegiance.Server.Rust/examples/directory.rs`. Receipt:
  `docs/reports/RS_H32_DISCOVERY_LISTING.md`, measurements
  `docs/reports/RS_H32_DISCOVERY_PERFORMANCE.json`, parity `docs/parity/rs-h32-directory.csv`.
  Native citations: the coalesce window and mission payload are `FedSrv/fsmission.cpp:21,3983-4096,
  5606-5621`; the server logon/roll-call identity rules are `lobby/server.cpp:93,141-151` and
  `lobby/lobbyapp.cpp:426-446`; native LAN find is DirectPlay `EnumSessions`
  (`clintlib/clintlib.cpp:1561-1569`, `WinTrek/introscreen.cpp:905`), so the datagram itself is port
  policy.
- **Rust enrollment and trust (RS-H33)** — the lobby-facing trust contracts in
  `src/Allegiance.Server.Rust/src/service/identity.rs` (indexed by `service.rs`): `token` is the
  `JoinTokens.cs` rule set (ES256 verification over the ASCII `header.payload`, the 5728-unit length
  cap, audience/expiry/`+5 s` skew/60 s lifetime checks, the seatable-callsign rule and the shared
  `CallsignSkeleton` key); `bind` is `Server.BindIdentity` (standalone / anonymous / verified /
  refused verdicts with the C# failure texts, the per-bind key reopen, the `jti`→`exp` replay cache
  with its expiry prune) plus `ValidateIdentityConfiguration` and `IdentityWelcome`; `enroll` is the
  `LobbyHeartbeat` device-grant half (start/poll, five-second deadline, five-minute doubling retry,
  the 0600 `CreateNew` credential file and its construction-time reload); `callsign` is the
  fail-open 60 s registered-callsign cache; `crypto` is the std-only trust primitive set the
  dependency policy allows (SHA-256/HMAC, Montgomery P-256 arithmetic, OpenSSL-shaped ECDSA
  verification, RFC 6979 signing for proof-side round trips, PEM/SPKI loading with compressed-point
  recovery, base64/base64url). All scheduling takes an injected clock; the genuine-lobby proof uses
  run-time disposable trust roots only. Independent C# oracle (unchanged `JoinTokens`,
  `Server.BindIdentity` via reflection, the internal heartbeat/callsign seams), scripted goldens,
  named negative controls and the genuine-lobby/unchanged-client proof: `tools/rs-identity-oracle/`
  (`check.py`, `live.py`); equality tests `tests/Allegiance.Server.Rust.Tests/identity.rs`; proof
  driver and report-only benchmark `src/Allegiance.Server.Rust/examples/identity.rs`. Receipt:
  `docs/reports/RS_H33_ENROLLMENT_TRUST.md`, parity `docs/parity/rs-h33-identity.csv`.
  Native citations: native validated the opaque zone ticket and seated its canonical name
  (`FedSrv/FedSrv.CPP:5824-5904`); the JWT rules, device grant, replay cache, callsign cache and
  enrollment file are C#-port policy (P808a/P808c/P1024), cited per rule in the parity CSV.
- **Rust crypto primitives on reviewed crates (RS-H33b)** — the promotion-blocker replacement of
  RS-H33's std-only hand-written crypto: `src/Allegiance.Server.Rust/src/service/identity/crypto.rs`
  now delegates every primitive to reviewed crates — SHA-256 via `sha2`, ECDSA P-256 verification
  (OpenSSL/.NET-shaped: `r`,`s` ∈ `[1, n-1]`, malleable `s` accepted) and SEC1 point decoding via
  `p256`, PEM framing via `pem`, SPKI structure and curve-OID classification via `der`, and
  base64/base64url via `base64` (the .NET trailing-bits tolerance configured explicitly). The
  hand-written field/point/ECDSA/SHA code and the proof-side RFC 6979 signer are deleted; tests and
  the bench example sign with the `p256` crate's own deterministic RFC 6979 signing, and every key
  is generated in-process. The C# acceptance rules are unchanged (byte-equal identity oracle,
  unchanged goldens) and are pinned further by a new Wycheproof differential:
  `tools/rs-crypto-vectors/check.py` runs the pinned Wycheproof ECDSA secp256r1 SHA-256 IEEE P1363
  vectors (fetched at run time — no key material committed) through the C# `ECDsa.VerifyData` path,
  the Rust verifier and the Wycheproof expected results (the Rust runner is
  `src/Allegiance.Server.Rust/examples/crypto_vectors.rs`). The dependency review (purpose, alternatives, closure,
  features, build scripts, unsafe, licences, advisories, SBOM) is in
  `docs/plans/rust-server/DEPENDENCIES.md`; the `serde_json` pin moves to `=1.0.157` (the
  RUSTSEC-2026-0649/0650 fix) with an explicit ledger row. Receipt:
  `docs/reports/RS_H33B_CRYPTO_CRATES.md`.
- **Rust logon, ping and leave (RS-H34)** — the session admission plane in
  `src/Allegiance.Server.Rust/src/session/logon.rs` (indexed by the new `session.rs`): `admission` is the
  full LOGONREQ decision of `Server.Dispatch.cs:113-418` in C# order — credential-guess gate, name
  policy, one-logon-per-connection, mission lookup, the RS-H33 identity bind, file-set CRC, minimum
  client version, reserved callsign, USEAUTH duplicate replacement (same verified account only, the
  flagged port policy), duplicate name, STANDALONE character ids, ship-id reservation with the pending
  side-select hold, LOGONACK → STATIC_MAPINFO → mission password gate → SIDE_ROSTER — plus the
  `JoinMission` refusals (`DPR_NoMission`, `DPR_ServerPaused`, `DPR_BadPassword`), the bounded idempotent
  re-ack and the PING echo / LOGOFF-release / disconnect-release paths; `guard` is `CredentialGuessGuard`
  (per-connection and per-address windows, doubling back-off, bounded table, success clears the
  connection only); `ping` is the 1 s reply throttle (excess PINGs dropped and counted); `policy` holds
  the pure name / file-CRC / `System.Version` gates. All scheduling takes an injected millisecond clock;
  the throttled ping drop path allocates nothing. Independent C# oracle (unchanged server booted on the
  artwork corpus, `TestProcessDatagram` replay, outbound bytes captured by the server's own send hook)
  with scripted goldens, two named source-mutant controls and a real-TCP session for the unchanged
  client: `tools/rs-logon-oracle/` (`check.py`, `live.py`); equality tests
  `tests/Allegiance.Server.Rust.Tests/logon.rs`; proof drivers and the report-only benchmark
  `src/Allegiance.Server.Rust/examples/logon.rs` and `examples/logon_serve.rs`. Receipt:
  `docs/reports/RS_H34_LOGON_PING_LEAVE.md`, parity `docs/parity/rs-h34-logon.csv`.
  Native citations: version nack `FedSrv/FedSrv.CPP:6076-6082`, one-logon assert `:4830-4832`,
  duplicate-name/USEAUTH `:600-629` + `FedSrv/fsmission.cpp:1248-1276`, password gate `:648-661`,
  PING `:4897-4911`, LOGOFF `:5787-5802`, disconnect `:4549-4566`; the guess guard, reply throttle,
  re-ack bound, reservation hold and reserved-callsign rule are C#-port policy (P1022/P645/P963-02/
  P316/P281/P808c), cited per rule in the parity CSV.
- **Rust mission join and roster (RS-H53)** — the lobby/seat plane in
  `src/Allegiance.Server.Rust/src/session/join.rs` (submodules `join/{engine,burst,world}.rs`, declared by one line
  in `session.rs`): mission resolve by cookie with the NA fallback and the no-mission / over / password / private-game
  refusals, native `CheckPositionRequest` order (defections, locked sides, side gone/paused/banned, invitation,
  `MaxImbalance` ceiling, no base, team full, team balance), explicit and NA auto side picks (`PickNewSide`:
  fewest players, then lowest rank sum), team-leader and mission-owner election, the `sabmRestart` home base,
  `SaveAsOldPlayer`'s last side across a leave, the pending side-select drain in logon order (P281/P368 port
  policy), late/quick-play side selection, and the ordered per-recipient join/launch burst of
  `CompleteJoinAndLaunch` (TIMESCALE → MISSIONDEF+JOINED_MISSION → alliances → own EXPORT → PLAYERINFO →
  SET_MONEY → buckets → briefing → RANK_INFO/TREASURE_SETS/CLUSTERINFO → SET_CLUSTER → BUY_LOADOUT_ACK →
  DOCKED → leaders/owner → MISSION_STAGE → SHIP_STATUS → GAME_STATE → ENTER_GAME). Pure state plus an injected
  millisecond clock; a drain tick with an empty queue allocates nothing. Independent C# oracle replaying the
  unchanged `TestProcessDatagram` and `AdvanceSideSelection` paths with scripted goldens, two named source-mutant
  controls and a real-TCP unchanged-client session: `tools/rs-join-oracle/` (`check.py`, `live.py`); tests
  `tests/Allegiance.Server.Rust.Tests/join.rs`; proof/bench drivers `examples/join.rs` and `examples/join_serve.rs`.
  Receipt `docs/reports/RS_H53_MISSION_JOIN_ROSTER.md`, parity `docs/parity/rs-h53-join.csv`.
  Native citations: mission lookup/over/password `FedSrv/FedSrv.CPP:489-500,505-515,648-661`, side rules
  `FedSrv/fsmission.cpp:4575-4650`, auto pick `:4454-4524`, leader/owner `:584-645`, home base `:1433-1447`,
  old player `:2624-2631`, join burst `:4108-4341`; the drain order, auto-seat and quick-play balance are
  C#-port policy (P281/P368/P1132), cited per rule in the parity CSV.
- **Rust teams, owner and mission parameters (RS-H54)** — the team plane in
  `src/Allegiance.Server.Rust/src/session/team/mod.rs` (submodule `team/wire.rs`, declared by one line in
  `session.rs`) layered over the RS-H53 join seats: `FM_CS_MISSIONPARAMS(113)` (owner-only, the invalid/club/
  lock-open/total-max echo guards, the `STAGE_NOTSTARTED` gate, `SetMissionParams`'s team shrink/grow with
  `InitSide`, squad-game flip, alliance revalidation, ready recompute, rank-window boots, the whole-mission
  `MISSIONDEF(38)` re-advertisement and the lobby dirty mark), `FM_CS_SET_TEAM_INFO(15)` (`SetSideName` /
  `SetSideSquad`), `FM_CS_SET_MISSION_OWNER(123)`, `LOCK_SIDES(44)`/`LOCK_LOBBY(43)`, `AUTO_ACCEPT(52)`,
  `CHANGE_ALLIANCE(196)` with the native `UpdateAlliances` grouping, the seated `POSITIONREQ(39)`/
  `POSITIONACK(41)` side-switch and invite accept/decline, leader succession and the leaving player's
  `QUIT_MISSION(124)`. Independent C# oracle replaying the unchanged datagram handler with scripted goldens, two
  named source-mutant controls (skipped role check, wrong side-count rule) and a real-TCP two-unchanged-client
  session: `tools/rs-team-oracle/` (`check.py`, `live.py`); tests `tests/Allegiance.Server.Rust.Tests/team.rs`;
  proof/bench driver `examples/team.rs` and harness `examples/team_serve.rs`. Receipt
  `docs/reports/RS_H54_TEAMS_OWNER_PARAMS.md`, parity `docs/parity/rs-h54-teams.csv`.
  Native citations: mission params `FedSrv/FedSrv.CPP:7518-7597` + `FedSrv/fsmission.cpp:1796-1895`, team info
  `FedSrv.CPP:7430-7467` + `fsmission.cpp:1564-1600`, owner `FedSrv.CPP:7690-7715`, alliances
  `fsmission.cpp:5638-5811`, leader succession `:848-1160`, squads `:1612-1641,1683-1739`; the owner gate on
  CHANGE_ALLIANCE is C#-port policy (P190), cited in the parity CSV.
- **Rust lobby commands and moderation (RS-H55)** — the social plane in
  `src/Allegiance.Server.Rust/src/session/social.rs` (submodule `social/wire.rs`, declared by one line in
  `session.rs`) layered over the RS-H54 team plane: `CHATMESSAGE(23)` audience routing (Everyone group, Team side
  group, whisper with the same-side/allied filter and no echo, Group/GroupNoEcho rewritten to `CHAT_INDIVIDUAL`,
  AllSector, FriendlySector, Leaders, Wing) with the 255-byte cap and trailing-space trim, the per-peer chat budget
  (cost 20, debt floor, +1/s refill), the `#ban`/`#list` chat controls, the ballot commands and the
  create/cast/tally/resolve cycle (deadline tick, tie defeats, tally and verdict announcements, OfferDraw →
  AcceptDraw), `PLAYER_READY` plus the side-ready recompute and team-ready broadcast, leader-only
  `FORCE_TEAM_READY`, `FAllReady` → `StartCountdown` → owner `START_GAME`, the `QUIT_MISSION` moderator/kick/ban
  boots with every privilege refusal, and the accepted-command latch/sweep. Pure state plus an injected
  millisecond clock; the chat routing path reuses its target scratch and the refused/over-budget path allocates
  nothing. Independent C# oracle replaying the unchanged datagram handler with scripted goldens, two named
  source-mutant controls and a real-TCP two-unchanged-client session: `tools/rs-social-oracle/` (`check.py`,
  `live.py`, `bench.py`); tests `tests/Allegiance.Server.Rust.Tests/social.rs`; proof/bench driver
  `src/Allegiance.Server.Rust/examples/social.rs` and harness `src/Allegiance.Server.Rust/examples/social_serve.rs`.
  Receipt `docs/reports/RS_H55_LOBBY_SOCIAL.md`,
  parity `docs/parity/rs-h55-social.csv`.
  Native citations: chat routing `FedSrv/FedSrv.CPP:3355-3599` and controls `:5127-5231`, budget
  `FedSrv/fsship.h:24-25,455-470` + refill `FedSrv.CPP:8280-8288`, ready `FedSrv.CPP:6989-7015` +
  `fsmission.cpp:4375-4432,5452-5529`, start `FedSrv.CPP:7597-7622` + `fsmission.cpp:1926-1938`, ballots
  `fsmission.cpp:5817-6052,6182-6188`, quit/moderation `FedSrv.CPP:6749-6818`, command relay
  `FedSrv.CPP:13695-13732`; the 255-byte relay cap is C#-port policy over the native `CB_ZTS` string, cited in
  the parity CSV.

- **Rust lobby side effects and the owned HTTP client (RS-H64)** — the game server's outbound
  contracts with the lobby directory: `src/Allegiance.Server.Rust/src/service/http_client.rs`
  (the owned plain-HTTP/1.1 client on `std::net` — GET/POST/DELETE, `Content-Length` and chunked
  responses, connect/read/write timeouts, bounded header/body sizes, keep-alive reuse with one
  stale-connection retry, `https://` refused because Caddy terminates TLS at the edge) and
  `src/Allegiance.Server.Rust/src/service/results.rs` (submodules `effects`, `playlog`, `report`,
  declared by one line in `src/Allegiance.Server.Rust/src/service.rs`): the P871b claim/ready relay, the P808b career
  results built from the frozen RS-H52A game-over record (verified-account and zero-time gates,
  P844 game/team/player rows, P855 squad standings, P872 game id), the P808c callsign refresh and
  the P761b roster opt-in, and the durable JSONL play log — each byte-compared against the
  unchanged C# components (`LobbyHeartbeat.cs`, `RegisteredCallsignCache.cs`, `PlayLog.cs`) by
  the shared scripted fake lobby (`tools/rs-results-oracle/`: `check.py`, `fake_lobby.py`,
  `scenarios.json`, the C# reflection driver `Program.cs` and the Rust driver `main.rs`, built
  as the `results_oracle` example). Nothing sleeps; every schedule is an injected millisecond
  clock. Receipt `docs/reports/RS_H64_LOBBY_SIDE_EFFECTS.md`,
  parity `docs/parity/rs-h64-lobby-side-effects.csv`.

- **Rust admin and process (RS-H65)** — the server's admin surface and lifecycle in
  `src/Allegiance.Server.Rust/src/service/admin.rs` (submodules `console`, `cheats`,
  `spectate`, `skills`, `drain`, declared by one line in
  `src/Allegiance.Server.Rust/src/service.rs`): the stdin console
  (`help`/`players`/`boot`/`say`/`whisper`/`status`/`chat`/`alerts`/`skills`/`override-tech`,
  the bounded queue, the chat ring, the secret redaction — C# `Server.Console.cs`, P913), the
  admin-cheat gate with the fixed-time shared secret, the wrong-bearer guess counting and the
  `relocate`/`timescale`/`egress` tokens (`Server.AdminCheats.cs`, P554/P602/P612/P661/P1022;
  native `FedSrv/FedSrv.CPP:2814`), the admin spectator free camera (`Server.Spectate.cs`,
  P612), the skills-telemetry request latch and its row format (`Server.Skills.cs`, SC-1) and
  the process lifecycle: SIGINT/SIGTERM (and — an RS-H65 port design — stdin EOF) start the
  orderly drain (the directory deregistration DELETE through the RS-H64 client first, then
  peer cleanup, then the `[shutdown] clean:` receipt, exit code 0), with an injected drain
  deadline and no sleeping. Differential against the unchanged C# server on recorded stdin and
  chat-command scripts (console text, ordered outgoing packets as raw hex, fake-lobby requests,
  state) with two named negative controls (an unauthorized cheat applied, a SIGTERM that skips
  the directory DELETE): `tools/rs-admin-oracle/` (`check.py`, `live.py`, `fake_lobby.py`);
  the real-process proof drives `examples/admin_serve` (real stdin + real SIGTERM) against the
  production `Server.RunAsync` process for the same script; tests
  `tests/Allegiance.Server.Rust.Tests/admin.rs`; receipt
  `docs/reports/RS_H65_ADMIN_PROCESS.md`, parity
  `docs/parity/rs-h65-admin.csv`.

- **Rust broadcast publisher — frozen snapshot publication (RS-H60)** — the per-tick publication
  plane in `src/Allegiance.Server.Rust/src/broadcast/publisher.rs` (one additive
  `pub mod publisher;` line in `broadcast.rs`), porting the C# `BroadcastPublisher` design
  (`src/Allegiance.Server/BroadcastSnapshot.cs`, `BroadcastPool.cs`, `PooledPosePacket.cs`, the
  builder lifecycle of `Server.BroadcastSnapshot.cs`): frozen per-tick snapshot bytes with
  lazily CRC-sealed pooled pose leases, capture-ordered offers per recipient, submit-time
  coalescing (one active + one pending snapshot; guaranteed and same-tick streams survive,
  later-tick unsuperseded keyed streams are shed), the freshness gate with the opt-in pending
  stream index, builder abort (the next `begin` refuses with the C# message), per-delivery
  send-failure containment (the failed frame is dropped, the next attempt may succeed),
  post-publish actions in capture order, bucketed LIFO lease pools with contained double-release,
  and zero steady-state allocation (counting-allocator proof). The frozen snapshot is a C#-port
  policy — native sends per message (`FedSrv/FedSrv.CPP:501`), so every rule cites the C# oracle.
  Independent C# differential on scripted tapes (ordered offer/completion traces: recipient, key,
  bytes as raw hex, lease ordinal, post-publish markers, counters) with the pending-stream-index
  on/off equivalence and two named source-mutant controls (reused lease before completion,
  swapped publication order): `tools/rs-publisher-oracle/` (`check.py`, `live.py`); tests
  `tests/Allegiance.Server.Rust.Tests/publisher.rs` and `publisher_alloc.rs`; bench driver
  `examples/publisher_bench.rs`; the real-session feed extends `examples/join_serve.rs` (unchanged
  clients log on and join, the publisher feeds their sockets for two ticks, byte-equal with the
  C# server's production publisher). Receipt `docs/reports/RS_H60_SNAPSHOT_PUBLICATION.md`,
  parity `docs/parity/rs-h60-publication.csv`.
- **Rust visibility exports and refresh (RS-H61)** — the per-recipient object export plane in
  `src/Allegiance.Server.Rust/src/broadcast/export.rs` (+ `export/encode.rs`, one additive
  `pub mod export;` line in `broadcast.rs`), porting the C# server's cross-side object machinery
  (`src/Allegiance.Server/Server.Broadcast.cs`, `CrossSideSweepCache.cs`, `Server.ShipStatusGate.cs`):
  first-sight ship identity `EXPORT(26)/OT_ship` per (recipient, ship) with the P369
  telemetry-aligned gate and the 600-tick phase-staggered self-heal, mine identities, the static
  discovery sweep (warps, rocks, model list, `OBJECT_SPOTTED(6)` for alephs/special asteroids/
  stations, the asteroid's building-effect export), the station first-sight identity with the
  stale-rock `ASTEROID_DESTROYED(86)` retirement, the cross-side `SHIP_STATUS(90)` change gate
  (spotted/hidden edges, the hidden copy's `Unknown` bit, the 100-tick per-(conn, ship) catch-up
  phase rotation), hidden-state stripping (an unseen enemy's fields never reach a side, including
  the join dump), the N-side side-group fan-out, join-time `PLAYERINFO(10)` plus status-dump
  refresh, and stale-export expiry (latch drops at removal and peer release, the encoded-packet
  cache's generation prune, fresh-ship id reuse). Native rules cite `FedSrv/FedSrv.CPP:10749-10778`
  (ShowObject exports), `:11051-11062` (OBJECT_SPOTTED), `fsship.cpp:237-291`
  (ShipStatusSpotted/Hidden) and `fsmission.cpp:4303-4323` (join dump); the latches, cadences and
  the P863 audience/phase cache are C#-port policy, and every rule cites the C# oracle. Independent
  C# differential on scripted tapes (per-recipient ordered frames as raw hex, two named negative
  controls: an unseen enemy's status copy leaking and a swapped discovery sweep order), the
  two-unchanged-client two-side session, and the zero steady-state allocation proof:
  `tools/rs-export-oracle/README.md`; tests
  `tests/Allegiance.Server.Rust.Tests/export.rs` and `export_alloc.rs`. Receipt:
  `docs/reports/RS_H61_VISIBILITY_EXPORTS.md`; parity rows `docs/parity/rs-h61-exports.csv`.
  Ranked poses and update cadence remain RS-H62; no production backend is enabled.

- **Rust ranked poses and cadence (RS-H62)** — frozen scalar ship/peer views in
  `src/Allegiance.Server.Rust/src/broadcast/pose.rs` (+
  `src/Allegiance.Server.Rust/src/broadcast/pose/cadence.rs`,
  `src/Allegiance.Server.Rust/src/broadcast/pose/encode.rs`): native/port HEAVY/LIGHT selection, stable deviation ranking,
  the density quota, age floor and distance/tier histograms, interest tiers and
  prediction-error promotion, owner key-12 and teammate key-1 dirty streams,
  H56 one-shot turret relays, P788c mission-phase viewer retention and key-2
  H60 pooled publication. Native
  `FedSrv/FedSrv.CPP:3774-3796,3923-3950,4044-4196`,
  `FedSrv/fsship.cpp:542,807`, `Igc/shipIGC.cpp:3113-3115`; C# policies and P-task
  provenance in `docs/parity/rs-h62-poses.csv`. Strict production C#/Rust tapes,
  compiled age-floor/quota controls, two-side TCP proof and Release fan-out:
  `tools/rs-pose-oracle/README.md`; focused tests
  `tests/Allegiance.Server.Rust.Tests/pose.rs` and
  `tests/Allegiance.Server.Rust.Tests/pose_alloc.rs`. Receipt:
  `docs/reports/RS_H62_RANKED_POSES_CADENCE.md`. H50 supplies visibility;
  exports stay H61, status/combat events H63 and capture formatting H66.
  No production backend is enabled.

- **Rust combat/status/periodic output (RS-H63)** — ordered fire audiences,
  reliable source dependencies, P993 draw-range culling, P994 gunfire batches
  and lifecycle flushes, P1094 collision groups, missile launch/tracking/cleanup,
  owner mining/cloak/lock feedback, per-side station/rock/probe cadences,
  sector/ship warnings and own/mate/NPC status/loadout effects in
  `src/Allegiance.Server.Rust/src/broadcast/events.rs` and
  `src/Allegiance.Server.Rust/src/broadcast/events/`. The native before-update
  schedule snapshots mission instances; source event ticks precede the C# loop
  increment. H61 owns discovery, H62 poses, H58 objectives and H60 publication;
  a recycled pose staging sink preserves interleaving without editing those
  owners. Native `FedSrv/FedSrv.CPP:4237-4254`, `FedSrv/fsship.cpp:237-334,817-915`;
  C# policy classification: `docs/parity/rs-h63-events.csv`. Independent production
  C#/Rust scripted bytes, compiled controls and two-side flight/fire TCP proof:
  `tools/rs-events-oracle/README.md`; focused tests
  `tests/Allegiance.Server.Rust.Tests/events.rs` and
  `tests/Allegiance.Server.Rust.Tests/events_alloc.rs`. Receipt:
  `docs/reports/RS_H63_COMBAT_STATUS_PERIODIC.md`. No production backend enabled.

- **Rust signed-update staging (RS-H67)** — the server half of the auto-update in
  `src/Allegiance.Server.Rust/src/service/update_stage.rs` (+ `feed.rs`, `state.rs`,
  `staging.rs`, `dirfeed.rs`, `trigger.rs`; one additive `pub mod update_stage;` line in
  `service.rs`), porting `src/Allegiance.Update/UpdateClient.cs` (feed index, version gate,
  ECDSA P-256 signature over the exact manifest bytes, delta download, per-file size/SHA-256
  checks, `autoupdate/staging` + `staged-manifest.json` + `pending.json` byte-for-byte) and
  `src/Allegiance.Server/Server.Update.cs` (the opt-in gate and the game-over trigger).
  Native shape: `clintlib/AutoDownload.cpp:225-282,993+` (fetch the official file list,
  verify local files one by one, download only the differences, restart), the lobbied
  `AUTO_UPDATE_INFO` trigger (`lobby/client.cpp:272-281`, `lobby/messageslc.h:45-52`) and the
  standalone server updater (`AutoUpdate/AutoUpdate.cpp:325-356`); the SHA-256 manifest,
  signature and HTTPS feed replace the CRC list over plaintext FTP (era constraint). The feed
  trust key is the **update** key, distinct from `service::identity`'s backend trust. Fetching
  is the owned `FeedSource` trait with typed outcomes (not found, offline, timeout, short
  read) — no HTTP/TLS dependency is added by RS-H67 (the production HTTPS fetcher is RS-H67B,
  below) — with a directory feed for tests and the oracle.
  Applying is RS-H68 and the match-end call site is RS-H52. C#-vs-Rust differential over 13
  synthetic-release blocks (whole staged tree, marker and snapshot compared) plus two compiled
  negative controls: `tools/rs-update-oracle/`; tests
  `tests/Allegiance.Server.Rust.Tests/update_stage.rs`. Receipt:
  `docs/reports/RS_H67_UPDATE_STAGE.md`; parity rows `docs/parity/rs-h67-update-stage.csv`.
- **Rust HTTPS update feed (RS-H67B)** — the production `FeedSource` behind the RS-H67 staging
  engine, in `src/Allegiance.Server.Rust/src/service/update_stage/https.rs` (one
  `#[cfg(feature = "update-https")] pub mod https;` line in `update_stage.rs`), off by default
  behind the `update-https` Cargo feature: `ureq` 3.x blocking with `rustls` (the **`ring`**
  provider — no aws-lc-rs, no cmake/C toolchain) and the compile-time Mozilla roots from
  `webpki-roots`. Rules: names are joined exactly as `src/Allegiance.Update/UpdateClient.cs`
  (`:37`, `:41`, `:57`, `:94-96`), every response is status-checked (`:42`, `:58`, `:97`), the C#
  60 s `HttpClient.Timeout` (src/Allegiance.Server/Server.Update.cs:39) becomes ureq's
  end-to-end budget across redirects, redirects are followed under the same TLS trust with a
  5-hop cap (GitHub Release assets hop cross-host), plain `http://` is refused (a loopback-only
  constructor exists for tests), per-document size caps apply, and outcomes map to the RS-H67
  `Fetch` vocabulary (404/error status → `NotFound`, connect/DNS/TLS/redirect-cap → `Offline`,
  deadline → `Timeout`, truncated or oversized document → `ShortRead`). No proxy support: ureq
  reads no proxy environment variable on its own. `#![forbid(unsafe_code)]` stays. Tests
  `tests/Allegiance.Server.Rust.Tests/update_https.rs` (loopback server, no internet); receipt
  `docs/reports/RS_H67B_UPDATE_HTTPS_FETCHER.md`.
- **Rust apply and recover staged updates (RS-H68)** — the P976 apply transaction in
  `src/Allegiance.Server.Rust/src/service/update_apply.rs` (+ `applier.rs`, `journal.rs`,
  `paths.rs`, `recovery.rs`, `state.rs`; one additive `pub mod update_apply;` line in
  `service.rs`), porting `src/Allegiance.Update/UpdateApplier.cs` and `UpdateApplyJournal.cs`
  and the startup call site in `src/Allegiance.Server/Program.cs` (the apply runs before the
  world loads). It consumes RS-H67's
  `autoupdate/pending.json`, `autoupdate/staged-manifest.json` and `autoupdate/staging` through
  that module's public state/feed types. Rules: verify the whole staged set before the first
  mutation (path/state guard, manifest entry, size, streamed SHA-256); write
  `autoupdate/apply-journal.json` in the `backing-up` phase before backups, flip to `applying`
  before the first target changes, then `installed.json` and `committed`; back up every
  replaced/deleted file and `installed.json` with its Unix mode; replace through a
  same-directory `.update-new` temp and an atomic rename; delete obsolete files; on any error
  restore everything, delete created files/directories and count one attempt; recover on the
  next start (finish `committed`, roll back `applying`, abandon `backing-up`); discard after
  three failed attempts with the P976 tombstone `autoupdate/discarded.json`. Native shape
  (no rollback): `clintlib/AutoDownload.cpp:964-980` `MoveFilesThenRestartOrRelogOn` ->
  `clintlib/AutoDownload.h:230-278` (one `MoveFile` per file, only the registering file moved
  back at `:262-268`), the `m_bNeedToRestart` flag (`AutoDownload.cpp:239-240`, `:923`) and the
  standalone server relaunch (`AutoUpdate/AutoUpdate.cpp:54-109`, `:325-356`). The journal,
  the atomic rename, the attempt cap and the tombstone are C# port policy. The on-disk
  journal/installed/pending bytes are byte-compatible with System.Text.Json (either port can
  recover the other); the state root is a separate directory from the application tree
  (`<appRoot>/autoupdate`, mountable/symlinkable elsewhere). `apply_pending_at_startup` is the
  entry point RS-H69/H80 wires into `main.rs`. C#-vs-Rust differential over 33 boots (clean,
  attempt cap, corrupt journal, missing staged file, obsolete-only, separate roots, a crash
  after every persistent step plus two restarts), the prior executable run after every
  interrupted boot and two compiled negative controls: `tools/rs-apply-oracle/`; tests
  `tests/Allegiance.Server.Rust.Tests/update_apply.rs`. Receipt:
  `docs/reports/RS_H68_UPDATE_APPLY.md`; parity rows `docs/parity/rs-h68-update-apply.csv`.
