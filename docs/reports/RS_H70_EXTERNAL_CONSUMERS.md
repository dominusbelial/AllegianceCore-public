# RS-H70 external consumers

Base `e5dfc468`; Codex lane. Started **2026-12-09T23:19:07Z** (`date -u`).
Finished **2026-12-09T23:55:53Z** (`date -u`), within the 5 h cap. No commits, pushes or stash.

## Brief items

| Item | Status | Start / end UTC (2026-12-09) | Actual run evidence |
|---|---|---|---|
| 1 Endpoint selection and launcher | done | 23:19:07 / 23:45:35 | `check.py` **3×**: `ENDPOINT_OPTIONS_PASS 20 cases`; `RS_H70_CHECK_PASS parser=20 launcher=4 generated_help=6`. Actual announcement + bounded port probe, consumer-failure cleanup, startup timeout/death and SIGTERM cleanup. |
| 2 Real-process smoke | done | 23:33:02 / 23:45:35 | `smoke-final-captures.log`: **PASS 10 external-consumer checks**. Four TCP logon pairs byte-equal; four join pairs (including Classic/Modern), **382 ordered messages/arm** byte-equal through ENTER_GAME. Actual WS/UDP attempts fail without TCP fallback; gaps below. |
| 3 Unchanged clients and default checks | not done | 23:20:44 / 23:55:53 | **9/9** before/after client assembly hashes equal; **4/4** loaded consumer ClientCore copies match. Browser default/directory, WS default and reconnect default pass. **HUD committed golden fails identically with original sources**; details below. |
| 4 Generated V3/V4 scripts | done | 23:33:02 / 23:45:35 | `GENERATED 6 V3/V4 scripts; no consumers executed`; all six syntax/help checks pass in each `check.py` run. Both HUD styles, browser companion, WS, reconnect and unchanged MCP driver translation. **V3/V4 not run.** |
| 5 Ledger/glossary/parity | done | 23:33:02 / 23:55:53 | Final classifier `--from e5dfc468 --to WORKTREE --audit-clean`: **590 ledger rows ×11 fields**, **7 new PENDING/RS-H70 rows**, including classifier audit; **9 LF parity rows**; glossary **1,822 paths OK**. |

Clock endpoints are actual `date` reads. Item 3 remains not done because its required committed golden does not pass on this base.
Small public evidence, including exact assembly hashes: [receipt](RS_H70_assets/receipt.json).
Local command output stays under `.scratch/rs-h70/`.

## Implementation and boundaries

`tools/rs-clients/README.md` documents the one opt-in URI contract
(`--server-endpoint tcp://…`, `ws(s)://…`, `udp://…`) and fixture launcher.
Each original `Program.cs` body is byte-identical after removing its additive
entry branch. No production source, Rust example, existing oracle, dependency,
service, server environment setting or client code changed. No C# production seam
was added, so the brief's conditional seam-class/Fast gate does not apply.

The HUD adapter freezes the actual join before graphics initialization, then
uses unchanged `ConnectionSession` decoding and `Game1` gather/capture/draw.
Both **960×540** captures invoke the selected actual HUD renderer. The fixture
is **docked**: the shared model correctly hides flight instruments. No flight
pixel equivalence or Chromium acceptance is claimed. Byte comparison normalizes
only H53's two per-run clocks: SET_CLUSTER bytes 14–17 and SHIP_STATUS bytes 20–23.

Public fixtures are synthetic; the full join template consumes the H53 local
probe world, kept ignored. No artwork-derived world or new media is published.
The existing H53 checker retains its pre-existing scratch goldens; only its
requested write → strict sequence was run. This lane introduces no golden or
shared-source manifest pin.

## Actual gaps for RS-H69

| Capability | Exact missing endpoint piece / observed result |
|---|---|
| WS/browser | `join_serve` has no HTTP Upgrade, subprotocol or binary WS listener. Actual WS client fails. No lobby heartbeat/enrollment in this executable. The browser external mode is explicitly a transport companion with an optional **real** directory check; it does not fabricate a listing or replace Chromium acceptance. |
| UDP/discovery | No datagram socket, Hello/Challenge/Confirm/Accept handshake, output scheduler, LAN responder or directory registration in this executable. Direct UdpTransport fails; no fallback counts as UDP success. |
| Reconnect | EOF calls `JoinSession.leave` without `session::resume` parking/restoration. External C# fault: **sameSeat=true, resumed=1**. Rust client resumes with a **different ship ID**; adapter correctly exits 1. |
| Full game/shutdown | Flight/fire/rotation owners are not integrated; feeds are scripted fixtures. The fixed Rust executable has no application SIGTERM drain handler. Launcher terminates/reaps its exact process and consumer with bounded fallbacks. |

Endpoint provenance: `src/Allegiance.Server.Rust/examples/join_serve.rs:220-223` binds TCP only; `:302-304` removes the seat on EOF.

These gaps are recorded rather than extending the fixed endpoint. Generated
wrappers are handoff entry points; long acceptance remains V3/V4 work.

## Verification

| Check | Actual result / local log |
|---|---|
| Rust format / clippy | **pass**; warnings denied. `cargo-fmt.log`, `cargo-clippy.log`. |
| Rust workspace tests | **654 passed / 0 failed ×3**, 104 result blocks/run; `TMPDIR=/tmp`. `cargo-test-{1,2,3}.log`. |
| `cargo deny --locked check` | **unavailable**: Cargo reports no `deny` command. `cargo-deny.log`. |
| Solution build | **Final pass: 0 warnings / 0 errors**, `NuGetAudit=false`; writable temporary NuGet root + existing fallback. `solution-final.log`. Baseline also passed. |
| `tools/build-tools.sh` | **Pass: all 213 tool projects built**. `build-tools-final.log`. An initial existing-shader restore hit the read-only home cache; retry used a writable temporary root + existing fallback. One early file-copy retry warning resolved. No dependency added. |
| Existing join oracle | Write → strict **12 scripts / 86 rows / 5,532 packets**, both compiled controls caught. Live **376 filtered join-sync messages byte-equal**. `join-write.log`, `join-strict.log`, `join-live.log`. |
| Existing events oracle | **PASS 121 tapes** with persistent goldens unchanged. `events-strict.log`. |
| New adapter checks | **3× pass**, 20 parser + 4 launcher cases; 6 generated syntax/help checks. `adapter-check-final-{1,2,3}.log`. |
| Browser default | **BROWSER_DEFAULT_PASS**: actual verified directory, desktop + keeper joined, minimum-version refusal, external directory/logon and absent-listing rejection. `browser-directory.log`. No Chromium run. |
| WS default | Canonical authenticated logon, join, ping echo and replay refusal **pass**; embedded startup also passes. `ws-default.log`, `ws-default-embedded.log`. Used the managed Debug server apphost; no AOT certification claimed. |
| Reconnect default | **2 bots / 1 fault round**, both resume same seats; `allGood=true`. `reconnect-default.log`. |
| HUD committed self-test | **FAIL**, `flight/800x480/s1/dark/Classic`: **11,583 changed pixels**, **0 semantic differences**. Original HEAD tool sources built separately reproduce the exact failure. `hud-default.log`, `hud-original-default.log`. Golden and renderer left unchanged; item 3 remains not done. |

Final audit: **590 ledger rows ×11 fields; 7 PENDING/RS-H70 rows including audit; LF only**. Glossary/parity checks and `git diff --check` pass. Added-content scan found no secrets, personal emails, absolute home paths or private IPs. All pre-existing ledger bytes are preserved. Public evidence is under 16 KiB; raw logs, generated credentials, worlds and captures stay ignored in `.scratch/rs-h70/`. No new media is part of the changes.
