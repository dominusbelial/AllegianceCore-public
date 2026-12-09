# RS-H64 — Lobby side effects and the owned HTTP client

Repo: `AllegianceCore` (public). Base `f02ca81b` (master + RS-H52A victory/game over and
RS-H52B restart/rotation). Hermes lane; **no commits, pushes or stash** — every change stays in
the working tree. Time cap 5 h. Session started **2026-12-09 15:25:56 -0500**; the report was
created first, before any code. All clock times below are actual `date` reads on 2026-12-09,
offset -0500.

## Brief items

| Item | Status | Start → end | Evidence |
| --- | --- | --- | --- |
| 1 Owned plain-HTTP/1.1 client | done | 15:25:56 → 16:12:33 | `src/Allegiance.Server.Rust/src/service/http_client.rs`: `std::net::TcpStream`, GET/POST-JSON (plus the DELETE the directory shutdown already issues), `Content-Length` **and** chunked responses (chunk extensions, trailers), connect/read/write timeouts, bounded header/body, keep-alive reuse with one stale-connection retry (the .NET `SocketsHttpHandler` stale-idle case; a failure after the response starts is never retried), `https://` refused with the Caddy-edge reason. **No crate** — zero new dependencies. 12 unit tests against in-process test servers (malformed status line, split chunks, trailers, early close, slow-server timeout, stale retry, size bounds); all green in `cargo test --lib service::` at 16:12:33 and in the 3× workspace runs. |
| 2 Lobby side effects | done | 16:12:33 → 16:41:09 | `src/service/results.rs` + `results/{effects,playlog,report}.rs` (one line each in `src/service.rs`): P871b claim poll (5 s, capacity gate, first-Queued-only) and ready queue (failure keeps the head), P808b career results from the **frozen RS-H52A game-over record** (`rules::matchplay::Match` after its single declaration; P841 verified-account/zero-time gate, P844 rows, P855 squad gate, P872 game id), P808c callsign refresh driven through the owned client (RS-H33 rules, called), P761b roster opt-in (payload roster dropped when off), and the durable JSONL play log (monthly files, 12-month prune, byte cap, drop counters, drain-on-close). Heartbeat listing/composition calls RS-H32's `service::directory::client`. Injected millisecond clock everywhere — nothing sleeps. |
| 3 Differential | done | 16:12:33 → 17:07:01 (final strict pass) | `tools/rs-results-oracle/`: one scripted fake lobby (`fake_lobby.py` + `scenarios.json`) records every answered request (method, path, content type, raw body bytes) and plays one scripted response per step. The C# arm (`Program.cs`) drives the **unchanged** `LobbyHeartbeat`/`RegisteredCallsignCache`/`PlayLogWriter` through their existing internal seams (reflection — see Boundaries); the Rust arm (`main.rs`, the `results_oracle` example) drives the new plane. Six scenarios — duplicate + retried claim, full server, completed match, abandoned match, outage then recovery, 5xx + slow response — compare ordered request records (bytes), JSONL output and retry outcomes: `check.py --write` then strict both **PASS** (6 scenarios; e.g. duplicate_claim 9 requests, abandoned_match 1 request + 1 JSONL file byte-equal). |
| 4 Negative controls | done | same strict runs | Both caught **and named** by `check.py`: `no-backoff` (claim retry that skips the five-second backoff) — caught at scenario `duplicate_claim`, step 9 (extra `GET /api/games`, request count 11 != 9); `leak-private` (results body leaking a private pilot field) — caught at scenario `completed_match`, step 1, field `pilotPrivateEmail`. A control that is not caught fails the run. |
| 5 C# goldens | done | 16:42:18 → 16:42:56 | Under the shared `/tmp/allegiance-test-tiers.lock`, each class **3× alone**: `LobbyHeartbeatTests` 9/9 ×3, `P871bCreateGameProvisioningLiveTests` 2/2 ×3, `P808cReservedCallsignTests` 4/4 ×3 (Allegiance.Core.Tests), `HeartbeatTests` 2/2 ×3 (Allegiance.Lobby.Tests) — every run **0 failed / 0 skipped**. |
| 6 Ledger and glossary | done | 16:43:00 → 17:07:01 | Glossary bullet (link check **OK, 1,799 paths**); `classify_changes.py --from f02ca81b --to WORKTREE --audit-clean` emitted the audit row (no watched path changed — 23 files outside the watched set), owner rewritten to `RS-H64`; **4 rows appended** to `changes.csv` (audit + implementation + oracle + docs), commit column **`PENDING`**, owner column (7th field) `RS-H64` on every row; Python `csv` validation: **every row 11 fields**, LF only, no CRLF. Parity `docs/parity/rs-h64-lobby-side-effects.csv`: **15 rows**, `parity-scorecard.py` clean (production weight 20, test-only 1). |

## What landed

New code lives only in the lane's home: `src/Allegiance.Server.Rust/src/service/http_client.rs`
and `src/Allegiance.Server.Rust/src/service/results*` (declared by two one-line `pub mod`
additions to `src/service.rs`), `tools/rs-results-oracle/`, one additive `[[example]]` block in
`Cargo.toml` (`results_oracle`), the report, the parity CSV, the glossary bullet and the ledger
rows. **No new dependency**: the HTTP client is written on `std::net`; `ureq` stays behind its
`update-https` feature (RS-H67B) and is not used. `#![forbid(unsafe_code)]` is untouched.

Per-rule native/C# citations are in `docs/parity/rs-h64-lobby-side-effects.csv`. The HTTP/JSON
lobby API, career results, squads/callsigns, pilot privacy and the play log are **C#-port
design** with no native counterpart; where a native message is the origin (SetCharStats
`FedSrv/FedSrv.CPP:1045-1140`, CREATE_MISSION_REQ `lobby/client.cpp:390-465`,
RecordGameResults/RecordTeamResults/RecordSquadGame `FedSrv/fsmission.cpp:2757-2915,3421-3427`,
CQPlayerResults `:2969-2986`) the row cites it.

## Boundaries and decisions

- **Two clients, like C#.** The heartbeat's one client (register, claim, ready, career results
  share one connection pool) and the callsign cache's own — mirroring `LobbyHeartbeat._http`
  and `RegisteredCallsignCache._http`.
- **Stale retry semantics.** The pooled connection is retried once when the failure proves the
  request never reached the server (write failure, or peer closed before any response byte —
  the stale-idle-keep-alive case .NET retries). A failure once response bytes started is an
  error, never a retry (the non-idempotent POST rule). Unit-proven both ways.
- **DELETE.** Item 1 names GET and POST; the client also carries the DELETE the directory
  shutdown already issues (`LobbyHeartbeat.Dispose`), because the composed RS-H32 directory
  transport requires it — same method set the C# side observes.
- **C# arm reaches internals by reflection.** `src/Allegiance.Server/` is read-only for this
  lane, so the tools assembly is not on the `InternalsVisibleTo` list; the driver uses the
  components' *existing* internal test seams (injected `HttpClient` + `TimeProvider`) via
  reflection rather than adding a seam. No C# production code changed.
- **The C# arm's play-log/match facts** mirror the Rust arm's frozen-record facts as the same
  literals (match id, scores, sides, pinned timestamps); the Rust arm genuinely consumes the
  RS-H52A `Match` (declared game over, `ResultsReady` observed) through
  `MatchReport::from_game_over`.
- **Out-of-scope respected**: no update-feed use, no NAT traversal, no lobby-service changes,
  no `main` wiring (RS-H69), no C# behaviour change, no client code.

## Verification

| Check | Actual result |
| --- | --- |
| `cargo fmt --check` | **pass** (final 17:06:08) |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | **pass** — 0 warnings/errors (final 17:06:08) |
| `cargo test --workspace --locked` 3× (`TMPDIR=/tmp`) | **pass 3×** — runs at 16:43:21, 16:46:41, 16:49:12, all done 16:51:37; 24 green `test result` blocks, 0 failed |
| `cargo deny --locked check` | **available and pass**: "advisories ok, bans ok, licenses ok, sources ok" (pre-existing unmatched `getrandom` skip warning) |
| `dotnet build AllegianceCore.slnx` | **pass**, 0 warnings / 0 errors (with `-p:NuGetAudit=false`) |
| `tools/build-tools.sh` | **pass** — all **209** tool projects built (includes the new `rs-results-oracle.csproj`), done 17:03:53 |
| `tools/rs-results-oracle/check.py` | `--write` then strict **PASS** (final strict 17:06:08 → 17:07:01); goldens are committed files under `tools/rs-results-oracle/goldens/`; owned-source hashes pinned — no shared file pinned |
| `tools/rs-identity-oracle/check.py` | `--write` **clean** (111 scripted rows, both controls caught) 16:47:26; strict **clean** 16:50:02; `live.py` **pass** (replayed-token bind refused, lobby listening line; evidence `.scratch/rs-h33-live`) |
| `tools/rs-match-oracle/check.py` | **pass** — production C# == Rust, 82 cases / 181 steps / 2,637 rows, pristine repeat equal, hashes match (16:52:50) |
| `tools/rs-update-oracle/check.py` | **pass** — 13 blocks, 2 negative controls caught (16:54:38) |
| C# goldens 3× alone | **pass** (item 5) |
| Public hygiene | no secrets, emails, home paths or private IPs in tracked content (`bin/`+`obj/` are gitignored); no media; HEAD unchanged; no `git stash` |

No C# seam was added (the C# arm reaches the components' existing internal test seams by
reflection), so the brief's conditional "C# seam classes 3× + one fast tier" does not apply; the
named goldens still ran 3× alone (item 5). The full oracle sweep at merge belongs to Claude.
No existing oracle's pin of a C# source was stale on this base — every requested check ran and
passed without refreshing any pin.

Evidence budget: goldens 21.7 KB, this report 9.4 KB — far under the 2 MB cap.

Detailed receipts: `.scratch/rs-h64/{cargo-test-3x,oracles,build-tools}.log` (summaries only;
the report itself carries the numbers above).