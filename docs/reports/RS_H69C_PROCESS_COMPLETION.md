# RS-H69C process completion — incomplete

Base **`c55698c3 WIP rs-h69 (codex, lane codex) — pending Claude review`**
(`git log --oneline -1 base/rs-h69c`). Codex lane. Started
**2026-12-10T04:52:42Z** (`date -u`); five-hour cap. No commits, pushes or stash.
Final checkpoint **2026-12-10T06:55:44Z** (`date -u`); **items 1/2/5/6 remain incomplete**.

## Brief items

All item starts include the common brief/source review at 04:52:42 UTC. End
checkpoints below are actual `date` reads; independent workstreams overlap.

| Item | Status | Start / end UTC (2026-12-10) | Actual run evidence |
|---|---|---|---|
| 1 Live world adapters | not done | 04:52:42 / 06:53:28 | Explicit main-process fixtures and H17 tests run. Normal `ServerConfig.Games` is still refused before bind: H35–H59 live entity/rule adapters, H50 visibility and automatic match completion/rotation are missing. No placeholder hook is called gameplay. |
| 2 Periodic/UDP output | not done | 04:52:42 / 06:50:51 | Final external run: **10/14**, Rust **382** vs C# **386–389**, first differing message **335**; all four UDP consumers fail. Experimental H61/H62/H63 adapter produced **393/389**, and another run **393/386**; physical UDP order and tick fields still differ. It remains explicit-fixture opt-in, preserving existing default proofs. `external-final.log`, `compare.log`, `compare2.log`. |
| 3 Dynamic briefings | done | 04:52:42 / 06:19:29 | **10/10** C# decompressed bytes and unchanged production decoders pass; compressed bytes also **10/10 identical**, including signed zero/exponent boundaries. **6/6 Rust tests ×3**. Selected H58 facts pass ordered TCP/WS/UDP comparison; unchanged browser companion and Classic/Modern HUD consume **both 992 and 996** with matching C# bytes. `research-write-artwork.log`, `research-focused-{1,2,3}.log`. Live plan selection remains item 1. |
| 4 H17 startup assertion | done | 04:52:42 / 05:03:16 | **7/7 config tests pass**. Only the two stale startup assertions changed: real refusal names `ServerConfig.Games` and the incomplete process adapter. `first-tests.log`; no existing test/oracle/golden weakened. |
| 5 Directory/provisioning | not done | 04:52:42 / 06:37:35 | **PROCESS_PROVISIONING_PASS scenarios=2**: loaded credentials/device grant, authenticated register, GET/claim, 503 ready retained/retried, canonical signed-token callsign, replay rejection, 0600 and DELETE. Valid claimed worlds still cannot be created and never receive a fabricated cookie. `process-strict-research-fresh.log`. |
| 6 Process oracle | not done | 04:52:42 / 06:37:35 | Write (**06:19:24–06:21:49**) and fully fresh strict (**06:21:49–06:37:35**) runs pass all transport/service comparisons, ten codecs, both provisioning cases, selected-plan consumers and **all three compiled controls**, including the dropped warning. Required normal-game flight/fire → match end → rotation → `on_game_over` scenario is absent. `process-write-complete.log`, `process-strict-research-fresh.log`. |
| 7 Ledgers/glossary | done | 04:52:42 / 06:21:08 | Classifier: **34 files outside watched contracts**. **8 appended rows**, PENDING/RS-H69C, **614 data rows ×11 fields**, quoted commas/LF and original prefix preserved. Refusal inventory **345 rows**; parity **7 rows validated**, all test-only (**0 production credit**); glossary **1,859 links OK**. `classifier-final.log`. |

## Implemented boundaries and limits

- **Briefing producer:** `server/briefing.rs` writes declaration-ordered STJ
  JSON and uses Brotli quality **1**, window **22**. The direct dependency is
  **`brotli = "=9.1.5"`**, default features off, `std` enabled; registry metadata
  was checked with `cargo info`. It adds four pure-Rust packages, no C build.
  C# authorities: `src/Allegiance.Core/Wire/MissionBriefingInfo.cs:60-69`,
  `ResearchBriefing.cs:26-35`, `src/Allegiance.Server/Server.Lobby.cs:5796-5831`
  and `Server.TeamCiv.cs:264-276`. Native reads the mission inputs locally:
  `WinTrek/teamscreen.cpp:636-639,732-793`; compressed extensions/research plans
  are port-only. Source-generated `byte[] null` serializes as an empty base64
  string; the independent C# oracle caught and pinned that behavior.
  The explicit selected-plan seam supplies uncompressed H58 facts and inserts
  992 after the final bucket status (C# `Server.Lobby.cs:4600-4631`). The C#
  driver sets only those world facts; unchanged production methods encode/send.
  Public inputs prove all three transports. HUD/browser arms regenerate a
  private artwork-backed world with zero initial miners; raw facts/frames/PNGs
  stay ignored. NPC production identity and live plan selection remain refused.
- **Service worker:** `server/lobby.rs` calls the existing H64 bounded HTTP
  client/parser and H33 enroller. Registration, grants and claims share their
  connection pool; callsign polling owns a separate client. Enrollment forces
  an immediate verified heartbeat. Completion failures retain their FIFO head.
  C# `LobbyHeartbeat.cs:202-224,348-446` and `Server.Provisioning.cs:43-90` own
  the ordering; native `lobby/client.cpp:390-465` supplies the creation shape.
  Mutations are compared exactly; read-only poll counts at real timer
  boundaries and the independent callsign-client order are explicitly separate.
- **Fresh identity:** H34 receives UTC for H33 token checks. The composition
  projects the signed canonical name before passing H34's immutable request to
  H53 (C# `Server.Identity.cs:108-119`; native USEAUTH `FedSrv.CPP:5834-5878`).
  This cold path verifies twice; H34 alone consumes replay state. Authenticated
  reconnect and anonymous identity/reserved-name admission remain explicit
  startup refusals while their account/name adapters are uncomposed.
- **Periodic prototype:** `server/output.rs` calls H61/H62/H63 and preserves
  keys/reliability through H60. Initial status/cluster acknowledgements match
  only already-delivered contents. It is off by default and does not supply
  live positions, equipment, visibility, damage, economy or match state.

Normal-start activations, the two identity-combination refusals and the
selected-plan NPC refusal are listed with owners in
[`refused-settings.csv`](../../tools/rs-process-oracle/refused-settings.csv).
H69A's report/ledger rows remain unchanged. No C# production/client source,
fixed owner module, Docker/backend switch or new production port/env was edited.

## Verification

| Check | Current actual result |
|---|---|
| Solution | **0 warnings / 0 errors**, `dotnet build AllegianceCore.slnx -p:NuGetAudit=false`; `solution-final.log`. NuGet audit disabled as permitted. |
| Clippy | **pass**, final workspace/all targets/locked with warnings denied and `cargo fmt --check`; `clippy-research-final.log`, `fmt-research-final.log`. |
| Focused tests | Current briefing **6/6 ×3**, existing process **5/5 ×3**, **06:09:26–06:09:28 UTC**; the new target also passed alone **3× at 06:34:16 UTC**. `rust-research-gates.log`, `briefing-alone-gates.log`. |
| Rust workspace | **705 passed / 0 failed / 2 ignored ×3**, 111 result blocks/run, **06:09:28–06:16:42 UTC**, current source, locked with `TMPDIR=/tmp`. Earlier pre-research runs also passed. |
| Cargo deny | **Unavailable**: `no such command: deny`; no substitute clean audit claimed. |
| Tool projects | **217/217 built**, 05:46:13–05:58:26 UTC; changed owned C# driver rebuilt separately with 0 warnings/errors. `build-tools.log`, `owned-csharp-final-build.log`. |
| Fast tier (one run) | **RED**: **17,737 passed / 5 failed / 7 skipped**; seven calibrated time offenders (factor 1.153, limit 11.528 s), 05:58:26–06:12:05 UTC. Failures: P1075 handler-start timeout, P1091 Classic/Modern software-GL digest, P877 wake mine, AsteroidMined capacity receipts. All signatures already in `docs/TEST_FLAKES.md`; no C# production/test source or threshold changed. `fast-tier.log`, `fast-results/summary.json`. |
| H70 defaults | Parser/launcher/generated help and default smoke **pass**. |
| Existing admin/join/events | **pass** admin strict/live; join write→strict→live retry; events **121 tapes** and live **34 frames**, two clients/two sides/four audited inputs. `admin-{check,live}.log`, `join-{write,strict,live-retry}.log`, `events-{check,live}.log`. |
| New process oracle | **PASS write→fresh strict**, 38 owned pins / 0 shared pins; all five scratch proof directories moved before strict. `fresh-work-proof.log`, `owned-gates-final.log`. |
| Existing resume/directory/metrics | **PASS** resume **12 scripts / 65 rows / 69 packets**, both controls, two sequential isolated runs (**06:49:37–06:51:25**); directory **190 rows** + actual lobby/expiry/discovery; metrics **23 tapes**. `resume-isolated-{1,2}.log`, `directory-{check,live}.log`, `metrics-check.log`. |
| Config oracle | **RED**, pre-existing C# drift: schema/successful dumps omit `quickPlayBalance: false`. The property already exists at base `ServerConfig.cs:1401`; C# production/config-dump source is unchanged. No schema or golden was refreshed: this is not the narrow stale-source-hash exception. `config-check.log`, `config-drift-detail.log`. |
| Broad unchanged consumers | **10/14**; TCP/WS browser, proof and both HUD styles pass; both reconnect faults preserve the seat. All four UDP arms fail. **9/9 consumer/core assembly hashes unchanged**. `external-final.log`, `client-assemblies-{before,after}.json`. |
| Hygiene | **33 files**, new public artifacts **about 540 KB**; **0** secrets/personal emails/absolute home paths/private IPs, Python syntax and `git diff --check` pass. No new media. `final-audit.log`. `publish-guard reports no new commits; the separate scan covers the working tree. |

Logs above are relative to ignored `.scratch/rs-h69c/`. Persistent oracle
inputs/goldens live under the oracle directory or public fixtures, not only in
scratch. .NET test executions wait for the shared test-tier lock; no oracle
`check.py` is wrapped in `flock`. Existing normal games remain refused, and the
four private-world UDP consumer comparisons remain open.

A four-run unchanged **C#→C#** UDP control also varied: **387 / 389 / 389 /
389 messages**, every later normalized sequence differing from the first.
`udp-csharp-self.log` records the existing observation boundary’s timing
variance. Rust still lacks required default periodic output; this diagnostic
does not excuse that gap or turn the four consumer failures green.

The first legacy join-live run failed because its 60-second Rust harness idled
out while the .NET client queued for the lock. The ignored execution wrapper
now leases the lock across the test-server lifetime; the unchanged retry
passes (**06:26:40–06:32:31 UTC**). No oracle was edited to obtain the pass. Two overlapping resume attempts then
collided in the old oracle’s fixed mutant directory; both sequential reruns
use distinct scratch roots and pass all scripts/controls. Cargo mutant builds
used the already-populated offline registry cache. These runner corrections
change no production rule, assertion or expected file.

## Exact remaining work

1. Build the common live entity/rule/visibility adapter graph and ordinary
   configured-game projection; replace the empty H36 hook only with tested
   synchronous owners. Preserve the explicit fixtures and refusal inventory.
2. Resolve periodic transport publication timing, reverse mixed-transport
   order and tick clocks against C#, then achieve **14/14** unchanged consumers.
3. Use that same live world for valid claimed-game creation and for the
   multi-minute flight/fire → automatic victory → H52B rotation → H67 trigger
   scenario over all transports. The existing manual H52/H67 ordering test is
   not a substitute.

The normal-world graph remains unimplemented. Successful claimed-game creation
and the required multi-minute process scenario depend on that graph; the
fixture projections and successful codec/service proofs do not close it. The
config schema/dump drift also remains an out-of-home follow-up.
