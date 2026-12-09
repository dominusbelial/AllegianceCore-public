# RS-H64 — lobby side-effects oracle

The differential proof for the Rust lobby side-effect plane
(`src/Allegiance.Server.Rust/src/service/results*`) and its owned plain-HTTP
client (`src/Allegiance.Server.Rust/src/service/http_client.rs`).

Both arms run the **same scripted scenario** against **one** scripted fake
lobby (`fake_lobby.py`) that records every answered request (method, path,
content type, raw body bytes) and plays one scripted response per step
(`scenarios.json`: a FIFO of rules per method+path; an exhausted queue answers
404; `close` reproduces a lobby outage; `delay_ms` reproduces a slow lobby):

- **C# arm** (`Program.cs`): drives the **unchanged production components** —
  `LobbyHeartbeat` (the internal injected-client/injected-clock test seam),
  `RegisteredCallsignCache` and `PlayLogWriter` — reached by reflection
  because this tools assembly is not on the `InternalsVisibleTo` list and
  `src/Allegiance.Server/` is read-only for this lane.
- **Rust arm** (`main.rs`, built as the `results_oracle` example): the
  `service::results` plane over the owned client; the completed-match report
  is built from the frozen RS-H52A game-over record.

Scenarios: duplicate and retried claim, full server, completed match,
abandoned match (JSONL play log, no career report), lobby outage then
recovery, a 5xx and a slow response. `check.py` compares the ordered request
records (bytes), the JSONL output and the retry outcomes, against the
committed goldens under `goldens/` (written by `--write` from the C# arm).

Negative controls (item 4), each of which `check.py` must catch **and name**
(scenario, step, field):

- `--mutant no-backoff` — a claim retry that skips the five-second backoff
  (extra `GET /api/games`);
- `--mutant leak-private` — a career-results body that leaks a private pilot
  field (`pilotPrivateEmail`).

## Run

```sh
python3 tools/rs-results-oracle/check.py --write   # refresh the owned goldens
python3 tools/rs-results-oracle/check.py           # strict
```

No shared file (`Cargo.toml`, `Cargo.lock`, `lib.rs`, ledgers, glossary, the
frozen modules) is pinned; the manifest pins only this directory and the
owned Rust sources. `.scratch/rs-h64/` holds the per-run working data and is
never read by strict mode.