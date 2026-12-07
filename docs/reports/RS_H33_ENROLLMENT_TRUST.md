# RS-H33 — Rust server port: enrollment and trust

Hermes lane; base `26a34ab1`. No commits, pushes or stashes; changes remain in
the working tree. Report created at **2026-12-07T14:05:51Z** (the first action
of the session) and kept current. The per-item clocks below are `date -u`
readings at the boundaries of each stream. Time cap 5 h; the session finished
inside it (last gate 16:25:46Z).

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Identity module (`service/identity*`) | done | 2026-12-07T14:05:51Z | 2026-12-07T14:53:16Z | `src/Allegiance.Server.Rust/src/service/identity.rs` + `identity/{crypto,token,bind,enroll,callsign,http}.rs`; one index line in `service.rs`; `tests/Allegiance.Server.Rust.Tests/identity.rs` 7/7 green (14:53:16Z run) |
| 2. Scripted differential | done | 2026-12-07T14:53:16Z | 2026-12-07T15:45:09Z | strict `python3 tools/rs-identity-oracle/check.py --no-build`: 14 scripts / 111 rows byte-equal, both named controls caught (15:45:09Z, `/tmp/h33-check-strict.log`) |
| 3. Genuine lobby | done | 2026-12-07T15:45:09Z | 2026-12-07T15:56:59Z | `python3 tools/rs-identity-oracle/live.py` transcript below (artifact mtime 15:56:59Z, `.scratch/rs-h33-live/`) |
| 4. Unchanged client | done | 2026-12-07T15:50:00Z | 2026-12-07T15:56:59Z | the same live run: the unchanged `LobbyIdentityClient` obtained a lobby-issued join token and both verifiers accepted it with identical claims |
| 5. Negative controls | done | 2026-12-07T15:30:00Z | 2026-12-07T15:45:09Z | `expiry-off-by-one` → `token-valid [7].claims`; `skipped-audience-check` → `bind-audience [3].reason` (strict-run output below) |
| 6. Performance note | done | 2026-12-07T16:00:00Z | 2026-12-07T16:16:28Z | `docs/reports/RS_H33_ENROLLMENT_PERFORMANCE.json` (16:16:28Z; measurements 16:08:05Z) |
| 7. Ledger and glossary | done | 2026-12-07T16:05:00Z | 2026-12-07T16:24:00Z | glossary bullet (link check OK 16:04 distinct paths); 12 `changes.csv` rows owner `RS-H33` all `PENDING` (11 fields validated with Python `csv`); parity `docs/parity/rs-h33-identity.csv` 14 rows validated (`parity-scorecard.py`: 14 eligible / 14 implemented, test-only) |
| Verification | done | 2026-12-07T16:10:00Z | 2026-12-07T16:27:55Z | full table below (last gate: oracle suite 16:25:46Z) |

## What landed

`src/Allegiance.Server.Rust/src/service/identity.rs` (declared by one line in
`service.rs`) is the trust plane:

- **`crypto`** — the std-only primitive set the dependency policy allows
  (`docs/plans/rust-server/DEPENDENCIES.md` admits no crypto crate and the
  brief allows only additive `[[test]]`/`[[example]]` blocks in `Cargo.toml`,
  so no registry dependency was added): SHA-256 + HMAC-SHA256 (FIPS 180-4 /
  RFC 4231 vectors in the tests), P-256 field arithmetic in Montgomery form
  (cross-checked against a naive shift-subtract reducer over 200 PRNG pairs),
  Jacobian point arithmetic, OpenSSL-shaped ECDSA verification (`r`,`s` in
  `[1, n-1]`, `v = x(u1·G + u2·Q) mod n == r`), an RFC 6979 deterministic
  signer that exists **only** so the tests can round-trip a token without
  committing key material, PEM/SPKI loading (uncompressed and compressed
  points, on-curve validation, curve-OID → .NET `KeySize` mapping) and the
  `JoinTokens.FromBase64Url` codec. The curve constants were taken from this
  host's OpenSSL (`openssl ecparam -name prime256v1`), not from memory — the
  unit tests caught two misremembered limbs early.
- **`token`** — `JoinTokens.cs:25-173` exactly: the fixed ES256 header, the
  5728 UTF-16-unit cap, the 64-byte fixed-field signature over the ASCII
  `header.payload`, `iss`/`aud` equality, `exp > now`, `iat <= now+5`
  (wrapping semantics), `exp > iat`, the 60-second lifetime window, the
  seatable-callsign rule, the two "N"-format GUIDs, the record-binding
  defaults (missing string → null, wrong type → the whole-verify refusal) and
  `CallsignSkeleton` (whitespace runs collapsed, controls/`Format` stripped,
  invariant-culture fold including the sharp-s → SS expansion).
- **`bind`** — `Server.Identity.cs:43-124`: the standalone / anonymous
  (AllowAnonymous, P1068) / verified / denied verdicts with the verbatim C#
  failure texts, the too-long / audience / key-or-file / token-invalid /
  replay refusal classes, the **per-bind key reopen** (the file is re-read on
  every bind like production, so an operator rotation takes effect on the
  next logon), the replay cache (jti → exp, expiry prune before the add,
  duplicate refusal, **no capacity bound** — C# has none; expiry is the only
  eviction) and `ValidateIdentityConfiguration` / `IdentityWelcome`.
  "Permission sets" here are the acceptance permissions the C# path grants:
  standalone, anonymous/guest and verified (the lobby-side operator gating of
  device approvals is the lobby's own rule and is unchanged).
- **`enroll`** — the `LobbyHeartbeat` enrollment half (`:139-144`, `:395-448`):
  device start/poll, the five-second poll deadline, the
  started/pending/expired/approved/approved-incomplete classes, the
  five-minute retry doubling to sixty, the `FileMode.CreateNew` 0600 credential
  file and the construction-time reload with its invalid-null / bad-json
  classes. All scheduling takes `now_ms`; nothing sleeps.
- **`callsign`** — `RegisteredCallsignCache.cs:47-118`: the 60-second TTL,
  fail-open on status/exception (last snapshot kept), the silent literal-null
  body, and skeleton-key `Contains`.
- **`http`** — the identity-plane `Transport` seam plus the plaintext
  `HttpTransport` (GET + POST); the frozen RS-H32 directory trait carries no
  GET, and `src/service/directory*` is not editable in this lane.

`src/Allegiance.Server.Rust/examples/identity.rs` is the proof driver
(`verify|bind|enroll|callsign <script>`, `live-enroll`, `bench`). No production
backend is started; the module has no listener.

Native/policy classification: **nearly all of this task is C#-port policy** —
native validated the opaque zone ticket and seated its canonical name
(`FedSrv/FedSrv.CPP:5824-5904`); the JWT rules, device grant, replay cache,
callsign cache and enrollment file have no native counterpart (P808a/P808c/
P1024). Per-rule citations are in `docs/parity/rs-h33-identity.csv` and the
module docs.

## Scripted differential (items 2, 5)

`tools/rs-identity-oracle/check.py` regenerates every script through the
unchanged production components (`JoinTokens.Verify`; `Server.BindIdentity` /
`ValidateIdentityConfiguration` / `IdentityWelcome` on an uninitialized Server
whose stores are set by reflection; the internal `LobbyHeartbeat` enrollment
half on a mock clock and a scripted handler; `RegisteredCallsignCache` with
its 1 s timer killed) and through the Rust module; canonical dumps must match
byte for byte, then match the saved goldens.

```
bind-audience.script: 8 rows byte-equal (fresh tokens)
bind-reopen.script: 6 rows byte-equal (fresh tokens)
bind-replay-expiry.script: 7 rows byte-equal (fresh tokens)
bind-validate-blank.script: 1 rows byte-equal
bind-validate-enrollment-only.script: 1 rows byte-equal
bind-validate-missing-key.script: 1 rows byte-equal
bind-validate.script: 1 rows byte-equal
bind-verified.script: 6 rows byte-equal (fresh tokens)
callsign-null.script: 5 rows byte-equal
callsign-refresh.script: 19 rows byte-equal
enroll-expired.script: 7 rows byte-equal
enroll-file.script: 11 rows byte-equal
enroll-flow.script: 11 rows byte-equal
enroll-retry.script: 11 rows byte-equal
token-valid.script: 16 rows byte-equal
negative control expiry-off-by-one: caught at token-valid {'step': 7, 'op': 'verify'} field [7].claims
negative control skipped-audience-check: caught at bind-audience {'step': 3, 'op': 'bind'} field [3].reason
H33 independent identity/enrollment oracle clean (111 scripted rows)
```

Covered: valid token (with squad claims), wrong audience, expired,
not-yet-valid, tampered payload, flipped signature bit, the expiry boundary
itself, a foreign trust root, missing/garbage/headerless/bad-point key files
(the .NET `FileNotFoundException` / `ArgumentException` /
`OpenSslCryptographicException` classes), structural refusals (2-part token,
empty signature, 5729-char token), verified bind + replay + welcome, guest
accepted/denied, standalone, audience from the enrollment file (valid / null
/ bad-JSON / missing), credential-file reopen after rotation and mid-run
removal, the replay-cache expiry prune (observed with a real 61 s sleep
because the production `BindIdentity` clock is not injectable), configuration
validation, grant pending / denied-by-expiry / approved, retry timing (5 → 10
→ 20 minutes, the 500-status catch class, the fresh grant afterwards), the
`CreateNew` clobber refusal, callsign refresh / skip / status-kept /
network-kept / recovery / null body / wrong-type body.

**Fresh-token note.** The four bind scripts whose tokens must be valid on the
real C# clock are regenerated per run under the shared lock (the production
`BindIdentity` reads `DateTimeOffset.UtcNow`; the gate for them is the
C#-vs-Rust byte equality within the run, with the dump recorded as evidence).
The other ten scripts are fully deterministic and strictly golden-compared.

**No key material is committed.** The disposable trust roots (two P-256 key
pairs), the issued tokens, the scripts and the goldens are generated at run
time into `.scratch/rs-h33-workspace/` (gitignored; 176 KB). The ledger's
fixture column points at the oracle tooling, not at committed fixtures.

## Genuine lobby and unchanged client (items 3, 4)

`python3 tools/rs-identity-oracle/live.py` starts the unchanged
`Allegiance.Lobby` on loopback with a run-time-generated SQLite identity
database (one synthetic account + session), a lobby-generated signing key and
synthetic identities only:

```
lobby healthy on http://127.0.0.1:53041 (disposable trust root, synthetic identities)
rust enrollment: device grant approved for user code 65675A25C2
rust enrollment: enrolled as 284a1e861f9a45458dfe9e458aac5a93
rust credential file written mode 0600 (serverId, serverSecret)
csharp enrollment: device grant approved for user code CD0EA94AC7
csharp enrollment: enrolled as 93cfdd3948494adcb68aea1a7a368255
C# and Rust enrollment files carry the same members (serverId, serverSecret)
server registered verified as 284a1e861f9a45458dfe9e458aac5a93
client device grant: device grant approved for user code 33257C5878
unchanged LobbyIdentityClient obtained a join token for Live Pilot
C# and Rust verifiers accept the lobby token with identical claims: {"aud": "284a1e861f9a45458dfe9e458aac5a93", "callsign": "Live Pilot", "exp": 1796659078, "iat": 1796659018, "iss": "http://127.0.0.1:53041", "jti": "e081b5d2432d47788358a1266249895e", "squads": null, "sub": "a1b2c3d4e5f60718293a4b5c6d7e8f90"}
tampered token refused identically by both verifiers
replayed token: first bind verified, second refused as replay (identical C#/Rust dumps)
lobby log: listening line present
evidence: .scratch/rs-h33-live
```

Item 4 rides the same run: the token came from the **unchanged**
`Allegiance.ClientCore.Session.LobbyIdentityClient` (device start → poll →
`JoinTokenAsync`) and was presented through the Rust verifier; the verdict
equals the C# `JoinTokens.Verify` verdict claim-for-claim.

## Performance note (item 6)

`docs/reports/RS_H33_ENROLLMENT_PERFORMANCE.json` (report only, no gate),
20 000 iterations of the full verify path, measured twice per side:

| Side | Verify cost | Allocation | Note |
| --- | --- | --- | --- |
| Rust (release) | 161.6 µs / 162.5 µs | 48 allocs, 5 652 B/op | counting global allocator (test/example binaries only) |
| C# (Debug oracle) | 47.9 µs / 48.1 µs | ≈4.7 kB/op | `GC.GetAllocatedBytesForCurrentThread`; OpenSSL-backed ECDsa |

Rust is ~3.4× the Debug C# verify time with comparable allocation volume;
both are sub-millisecond against any realistic logon cadence. The remaining
Rust cost is the two unwindowed double-and-add scalar multiplications and the
Montgomery-domain Fermat inverses (a Montgomery-domain exponentiation cut
the first 1.6 ms implementation by ~10×); a fixed-base precomputed table for
G and windowed multiplication are the identified next optimizations. An H2
honesty note: the C# row is the Debug runtime (the same caveat as the RS-H32
note); a Release/PublishAot C# row would be faster.

## Verification

| Gate | Result |
| --- | --- |
| `cargo fmt --check` | clean (whole workspace) |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | clean |
| `cargo test --workspace --locked` 3× (`TMPDIR=/tmp`) | every binary green in all three runs (141 `test result: ok` lines, 0 failures; incl. `identity` 7/7 each run) |
| `cargo deny --locked check` | **not available**: `error: no such command: deny` (no cargo-deny on this host) |
| `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` | `0 Warning(s) 0 Error(s)` in 1:09 |
| `tools/build-tools.sh` | `all 178 tool projects built`, exit 0 |
| `tools/rs-igc-oracle/check.py` | `OK (skipped=6)` — **passes on this host run**; the RS-H32 report's documented pre-existing catalog-collation failure did not reproduce here |
| `tools/rs-igc-oracle/check_h24.py` | `H24: 9 scripts regenerated; every canonical C#/Rust byte matches` |
| `tools/rs-cvh-oracle/check.py` | `OK (skipped=2)` |
| `tools/rs-oracle/bundles/check.py` | `bundle oracle: 19 hashed payload files match; manifest and SHA256SUMS match` |
| `tools/rs-oracle/schema/check.py` | `schema corpus clean: 4 file(s) match the shipped C# oracle` |
| `tools/rs-tcp-oracle/check.py` | `H25 independent loopback oracle clean` |
| `tools/rs-ingress-oracle/check.py` | `H26 independent ordered ingress oracle clean` |
| `tools/rs-output-oracle/check.py` | `H27 independent TCP output/mux oracle clean` |
| `tools/rs-udp-oracle/check.py` | `H28 independent UDP oracle clean: 91 scripts / 614 steps` |
| `tools/rs-udp-oracle/schedule/check.py` | `H29 independent UDP scheduling oracle clean: 55 scripts / 1626 steps` |
| `tools/rs-ws-oracle/check.py` | clean (exit 0) |
| `tools/rs-motion-oracle/check.py` | `motion oracle: all C#/Rust canonical bytes and owned source/golden hashes match` |
| `tools/rs-directory-oracle/check.py` | `H32 independent directory/discovery oracle clean (190 scripted rows)` |
| `python3 tools/rs-directory-oracle/live.py` | exit 0 |
| `python3 tools/rs-identity-oracle/check.py --no-build` (new, strict) | `H33 independent identity/enrollment oracle clean (111 scripted rows)` + two named controls |
| `python3 tools/check-glossary-links.py` | `GLOSSARY.md link check OK (1604 distinct paths checked)` |
| `python3 scripts/parity-scorecard.py docs/parity/rs-h33-identity.csv` | 14 test-only rows, 14 eligible, 14 implemented |

No C# seam and no change under `src/Allegiance.Server/`, `src/Allegiance.Core/`
or `src/Allegiance.Lobby/`, so the brief's seam clause (classes 3× + one fast
tier) was not triggered; the new Rust test target ran inside all three
workspace runs and standalone during development. `#![forbid(unsafe_code)]`
stays in the production crate — the only unsafe is the established
counting-allocator pattern in the test/example binaries (same as RS-H32's
`directory_alloc`).

## Ledger

`docs/plans/rust-server/ledger/changes.csv` gained 12 rows (the classifier's
audit row plus 11 implementation rows), every row's commit column `PENDING`
and owner column (7th field) `RS-H33`, validated with Python `csv`: 346 rows,
all 11 fields, commas double-quoted. The classifier itself reports `no watched
path changed (22 file(s) outside the watched set)` — the new module and tool
are outside the frozen manifest's watched set, exactly as RS-H32's new files
were before their ledger rows.

## Deviations and notes

- The C# `Server.BindIdentity` clock is not injectable, so the four bind
  scripts that need a valid token regenerate under the lock (above); the
  replay-cache prune is observed with a real 61 s sleep.
- `service.rs` (shared) got exactly one additive line (`pub mod identity;`);
  `Cargo.toml` (shared) got exactly one additive `[[test]]` block; no shared
  file is pinned in the oracle manifest.
- The .NET-generated catch messages (`EnsureSuccessStatusCode`,
  `JsonException`, the key-import exceptions) are normalised to `$detail` on
  both sides, the RS-H32 pattern; the refusal *classes* (exception names) are
  compared verbatim.
- No commits, pushes or stashes; all changes are in the working tree.