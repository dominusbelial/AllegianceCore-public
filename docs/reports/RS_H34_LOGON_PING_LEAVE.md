# RS-H34 — Rust server port: logon, ping and leave

Hermes lane; base `0874122c`. No commits, pushes or stashes; changes remain in
the working tree. Time cap 5 h.

Clock note (honest): the session's first `date -u` reading was taken late — the
report file itself was created at **2026-12-07T18:09:36Z** rather than first
(a deviation from the brief's "created first", recorded here). Per-item
boundaries below are either recorded `date -u` readings or the UTC mtime of the
artifact that ended the stage (converted from the container's `-0500` local
clock); the session's first command ran at ≈15:05Z.

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Logon module (`session/logon*`) | done | 2026-12-07T17:20Z | 2026-12-07T17:44Z | `src/Allegiance.Server.Rust/src/session.rs` + `session/logon.rs` + `logon/{admission,guard,ping,policy}.rs`; `tests/.../logon.rs` 22/22 green; welcome burst order LOGONACK→STATIC_MAPINFO→SIDE_ROSTER proven byte for byte |
| 2. Admission-matrix differential | done | 2026-12-07T17:44Z | 2026-12-07T17:56Z | `python3 tools/rs-logon-oracle/check.py`: 16 scripts / 76 rows C#-vs-Rust byte-equal (goldens saved) |
| 3. Short real session | done | 2026-12-07T18:05Z | 2026-12-07T18:06Z | `python3 tools/rs-logon-oracle/live.py`: unchanged `TcpTransport` client, Rust harness over RS-H25 reader/RS-H27 writer vs the C# server, 6-frame streams byte-equal after the named PING `timeServer` |
| 4. Negative controls | done | 2026-12-07T18:06Z | 2026-12-07T18:06Z | two real source mutants caught and named (below) |
| 5. Performance note | done | 2026-12-07T18:07Z | 2026-12-07T18:08Z | Rust release and C# Debug bench (below) |
| 6. V2 hand-off | done | 2026-12-07T18:07Z | 2026-12-07T18:08Z | documented command below (desktop UI not run) |
| 7. Ledger and glossary | done | 2026-12-07T18:08Z | 2026-12-07T18:10Z | glossary bullet; 8 `changes.csv` rows all `PENDING`/owner `RS-H34` (364 rows validated with Python `csv`, 11 fields); parity `docs/parity/rs-h34-logon.csv` 19 rows validated by `scripts/parity-scorecard.py` |
| Verification | done | 2026-12-07T18:10Z | 2026-12-07T18:54Z | full table below (last gate: the strict logon oracle re-run 18:54:28Z) |

## What landed

`src/Allegiance.Server.Rust/src/session/logon.rs` (declared by one line in the
new `session.rs`, itself one line in `lib.rs`) is the session admission plane:

- **`admission`** — the complete LOGONREQ decision of
  `src/Allegiance.Server/Server.Dispatch.cs:113-418`, in C# order, with every
  refusal class C# can send: credential-guess back-off drop, 24-char/control-char
  name policy (`:2535-2542`), one-logon-per-connection (`:178-198`, native
  `FedSrv/FedSrv.CPP:4830-4832`), the bounded idempotent re-ack inside the 1 s
  retry interval (`:199-252`), mission resolution (`dwCookie` NA = first), the
  RS-H33 `BinIdentity` verdicts called from `service::identity::bind`, the
  file-set CRC gate, the minimum-client-version gate, reserved callsigns,
  USEAUTH replacement (same verified account only — the flagged P864c port
  policy), duplicate name, STANDALONE ids, ship-id reservation with the pending
  side-select hold, LOGONACK → STATIC_MAPINFO → `JoinMission` (password/over/no
  mission) → SIDE_ROSTER, the PING echo, and graceful LOGOFF / disconnect
  release. The `failureReason` priority order (`:315-320`) is reproduced.
- **`guard`** — `CredentialGuessGuard.cs:110-227` rule for rule: per-connection
  failures, per-address windows, doubling back-off capped at the ceiling, the
  bounded table (prune expired then evict least-recently-touched), success
  clearing the connection only.
- **`ping`** — `ServerHost.cs:252-263`: one reply per interval, excess PINGs
  dropped and counted; the drop path allocates nothing.
- **`policy`** — the pure gates: `HasIllegalName`, `FileListCrc.IsAccepted` with
  the two native refusal texts, `UpdateVersionGate.IsTooOld` over a
  `System.Version.TryParse`-shaped parser (missing build/revision = -1).

`examples/logon.rs` replays scripts and carries the report-only bench;
`examples/logon_serve.rs` serves the same engine over the RS-H25 TCP reader and
the RS-H27 output writer for the real-TCP proof.

All scheduling takes an injected millisecond clock; nothing sleeps in the
engine. `#![forbid(unsafe_code)]` stays — the only `unsafe` is the counting
global allocator of the example (`examples/logon.rs`), the established
test-binary pattern.

## Scripted differential (items 2, 4)

`tools/rs-logon-oracle/check.py` boots the **unchanged** server on the artwork
corpus (`/srv/corpus/Artwork`), replays each authored script through the
production `Server.TestProcessDatagram` (the real LOGONREQ/PING/LOGOFF
handlers), and captures the exact outbound packets through the server's own
`_testSendCapture` hook; the Rust driver produces the same canonical dump from
`session::logon`. Dumps are compared byte for byte, then against goldens.

```
logon-valid.script: 6 rows byte-equal
refuse-name.script: 4 rows byte-equal
refuse-version.script: 3 rows byte-equal
refuse-duplicate.script: 5 rows byte-equal
refuse-file.script: 4 rows byte-equal
refuse-client-version.script: 5 rows byte-equal
refuse-reserved.script: 3 rows byte-equal
refuse-anonymous.script: 3 rows byte-equal
identity-verified.script: 6 rows byte-equal (fresh tokens)
guard-lockout.script: 10 rows byte-equal
ping-throttle.script: 6 rows byte-equal
leave-welcome.script: 4 rows byte-equal
disconnect-mid-logon.script: 4 rows byte-equal
replacement.script: 7 rows byte-equal (fresh tokens)
no-mission.script: 3 rows byte-equal
over-mission.script: 3 rows byte-equal
negative control welcome-order: caught at logon-valid {'step': 1, 'op': 'logon'} field [1].frames[0].hex
negative control ping-throttle-off: caught at ping-throttle {'step': 3, 'op': 'ping'} field [3].frames.length
H34 independent logon/ping/leave oracle clean (76 scripted rows, 16 scripts)
```

Covered: the full refusal matrix (wrong fedsrvVer, illegal name/control char,
duplicate name, both file-CRC texts, missing/too-old client version, reserved
callsign, anonymous denied, invalid/expired/replayed/foreign-audience join
token), the validated welcome burst and its order, the pending re-ack
(suppressed inside the interval, re-sent after it), the credential-guard
lockout (5 failures from one address → 15 s back-off → the next LOGONREQ is
dropped with no reply → accepted after expiry), ping throttle edges (0 / 0 /
1100 ms), leave during welcome, disconnect mid-logon, no-mission and over-mission
joins, and the same-account replacement (QUIT_MISSION before the new welcome).

The **negative controls are real source mutants** compiled in a disposable
scratch copy of the crate (the tree is never mutated): a swapped welcome-message
pair (STATIC_MAPINFO inserted before LOGONACK) is caught on the frame bytes of
step 1, and a disabled ping-throttle check is caught on the ping step's frame
count. Both are named in the output above.

The identity scripts' tokens are generated per run into the gitignored
`.scratch/rs-h34-workspace/` (two disposable `keygen`s never leave the scratch
dir); their gate is the C#-vs-Rust equality within the run, and the dump is
recorded as evidence. No key material is committed.

## Genuine short session (item 3)

`python3 tools/rs-logon-oracle/live.py` builds the fixture from the C#
`probe` mode (the map's side table and reserved NPC ship ids), starts the Rust
harness (`examples/logon_serve`) on a real TCP port, connects the **unchanged**
client (`Allegiance.Core.Transport.TcpTransport` + `LogonRequest.Encode` —
the same client the bots/MCP path uses), and compares that stream with the same
client run against the **unchanged C# server** booted on a real port with its
sim loop pumping:

```
rust harness frames: 2:LOGONACK, 11:STATIC_MAP_INFO, 211:SIDE_ROSTER, 35:PING, 35:PING, 3:LOGOFF
csharp server frames: 2:LOGONACK, 11:STATIC_MAP_INFO, 211:SIDE_ROSTER, 35:PING, 35:PING, 3:LOGOFF
streams byte-equal after the named per-run field: {'LOGONACK': 1, 'STATIC_MAP_INFO': 1, 'SIDE_ROSTER': 1, 'PING': 2, 'LOGOFF': 1} (6 frames each)
```

The named per-run field is the PING echo's `timeServer` (each server's own
clock); it is zeroed before comparison. PLAYERINFO(10), the map's own NPC player
list, is outside the admission observation set and filtered on both sides (the
same filter as the scripted differential, which is why it is named here).

## Performance note (item 5, report only)

`examples/logon bench 3000` (release, counting global allocator) and
`rs-logon-oracle bench 3000` (Debug C# oracle,
`GC.GetAllocatedBytesForCurrentThread`):

| Side | Logon | Ping (alternating answer/drop) |
| --- | --- | --- |
| Rust release | 0.67 µs/call, 22.0 allocs, 2 936 B, 3 frames | 0.033 µs/call, 1.00 allocs, 22 B |
| C# Debug | 20.3 µs/call, ≈6 886 B | 2.22 µs/call, ≈1 472 B |

The Rust ping allocation average is exactly one echo packet per *answered* ping
(half the calls are throttled in the bench loop, which allocates zero on the
drop path); the steady-state drop path is allocation-free. The C# row is the
Debug runtime (same caveat as RS-H33: a Release/PublishAot row would be faster).

## V2 hand-off (item 6)

Claude's later release-client (desktop) proof can run the unchanged desktop
client against the same Rust harness without touching the UI automation:

```
# fixture: the C# probe's side table + the map's reserved NPC ship ids
ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork \
  dotnet tools/rs-logon-oracle/bin/Debug/net10.0/rs-logon-oracle.dll probe > /tmp/rs-h34-probe.json
# start the Rust admission harness (prints port=N)
cargo run --locked --manifest-path src/Allegiance.Server.Rust/Cargo.toml \
  --example logon_serve -- <fixture.json>
# point the release desktop client at 127.0.0.1:<N> and log in; the expected
# stream is LOGONACK, STATIC_MAP_INFO, SIDE_ROSTER, PING echoes, LOGOFF echo.
```

The desktop UI itself is not run in this lane.

## Verification

| Gate | Result |
| --- | --- |
| `cargo fmt --check` | clean |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | clean |
| `cargo test --workspace --locked` 3× (`TMPDIR=/tmp`) | every binary green in all three runs (153 `test result: ok` lines, 0 failures; `logon` 22/22 each run) |
| `cargo deny --locked check` | **not available** on this host (`error: no such command: deny`) |
| `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` | `0 Warning(s) 0 Error(s)` in 1:24 |
| `tools/build-tools.sh` | `all 180 tool projects built`, exit 0 |
| `tools/rs-igc-oracle/check.py` | **FAILS on this host, pre-existing and unrelated**: `test_public_catalog_oracle_drift` compares a catalog case string `"e\u0301"` (NFD) against the generated `"\u00E9"` (NFC) — a Unicode-normalisation difference in `cases.json`, not reachable from this task's diff (no IGC/catalog/collation file changed). The suite's other 13 tests pass; `public H23: 1144 complete boot and map/mission draw streams match` |
| `tools/rs-igc-oracle/check_h24.py` | `OK (skipped=2)` |
| `tools/rs-cvh-oracle/check.py` | `OK (skipped=2)` |
| `tools/rs-oracle/bundles/check.py` | `bundle oracle: 19 hashed payload files match; manifest and SHA256SUMS match` |
| `tools/rs-oracle/schema/check.py` | `schema corpus clean: 4 file(s) match the shipped C# oracle` |
| `tools/rs-tcp-oracle/check.py` | `H25 independent loopback oracle clean` |
| `tools/rs-ingress-oracle/check.py` | `H26 independent ordered ingress oracle clean` |
| `tools/rs-output-oracle/check.py` | `H27 independent TCP output/mux oracle clean` |
| `tools/rs-udp-oracle/check.py` | `H28 independent UDP oracle clean: 91 scripts / 614 steps` |
| `tools/rs-udp-oracle/schedule/check.py` | `H29 independent UDP scheduling oracle clean: 55 scripts / 1626 steps` |
| `tools/rs-ws-oracle/check.py` | `H31 independent WebSocket framing/queue oracle clean` |
| `tools/rs-motion-oracle/check.py` | `motion oracle: all C#/Rust canonical bytes and owned source/golden hashes match` |
| `tools/rs-directory-oracle/check.py` | `H32 independent directory/discovery oracle clean (190 scripted rows)` |
| `python3 tools/rs-directory-oracle/live.py` | exit 0 (`evidence: .scratch/rs-h32-live`) |
| `tools/rs-stage-oracle/check.py` | `stage oracle: all independent C#/Rust stage, clock and motion bytes match` |
| `tools/rs-identity-oracle/check.py` | `H33 independent identity/enrollment oracle clean (111 scripted rows)` + two named controls |
| `python3 tools/rs-identity-oracle/live.py` | exit 0 (`evidence: .scratch/rs-h33-live`) |
| `python3 tools/rs-logon-oracle/check.py` (new, strict) | `H34 independent logon/ping/leave oracle clean (76 scripted rows, 16 scripts)` + both named controls |
| `python3 tools/rs-logon-oracle/live.py` (new) | 6-frame streams byte-equal (above) |
| `python3 tools/check-glossary-links.py` | `GLOSSARY.md link check OK (1616 distinct paths checked)` |
| `python3 scripts/parity-scorecard.py docs/parity/rs-h34-logon.csv` | 19 rows validated; 19 eligible / 19 implemented (test-only) |

No C# seam and no change under `src/Allegiance.Server/`, `src/Allegiance.Core/`
or `src/Allegiance.Lobby/`, so the brief's seam clause was not triggered. The
oracle reaches the production internals by reflection exactly as RS-H32/RS-H33
did; the server's source is untouched.

## Ledger

`docs/plans/rust-server/ledger/changes.csv` gained 8 rows (the classifier's
audit row for this diff, with its owner field set to `RS-H34` as the brief
requires, plus 7 implementation rows), every row's commit column `PENDING` and
owner column (7th field) `RS-H34`, validated with Python `csv`: 364 rows, all 11
fields, commas double-quoted, LF endings. The classifier itself reports
`no watched path changed (19 file(s) outside the watched set)` — the new module,
examples and tool are outside the frozen manifest's watched set.

## Deviations and notes

- The report file was created late (18:09Z), not as the session's first action;
  per-item clock readings are recorded above as described.
- The C# `ShouldAnswerPing` clock is `DateTime.UtcNow` (not injectable), so the
  ping-throttle script sleeps real time and compares the *decisions*, while the
  Rust engine takes the injected clock; the ping-path deadline is asserted in
  the Rust unit tests.
- The C# pre-logon sweep clock is `Environment.TickCount64` (not injectable), so
  the sweep is not in the differential; the Rust engine carries the deadline and
  the unit tests cover it.
- The startup catalog and the mission's side display data are fixture data
  (RS-H17/H18); the script pins them and the C# oracle asserts the booted map
  matches, so the differential proves the encoders and order, not the catalog.
- Side selection beyond what logon sends is out of scope: the `seat` op runs the
  real C# drain and the Rust engine's `seat` fixture transition, and the launch
  burst is deliberately not compared.
- `service.rs`, `lib.rs` and `Cargo.toml` are shared files: `lib.rs` got one
  additive `pub mod session;` line, `Cargo.toml` one additive `[[test]]` and one
  additive `[[example]]` block each; no shared file is pinned in the oracle
  manifest.
- The RS-H33 identity oracle's scratch workspace was absent on this run, so it
  was regenerated with `--write` (scratch only, gitignored) before the strict
  run; the RS-H33 ledger rows and goldens in the repo are untouched.
- No commits, pushes or stashes; all changes are in the working tree.
