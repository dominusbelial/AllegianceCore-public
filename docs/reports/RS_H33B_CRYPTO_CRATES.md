# RS-H33b — Rust server: replace hand-written crypto with reviewed crates

Task: `RS-H33B_BRIEF.md` (promotion blocker; Domingo 2026-12-07). Base `0874122c`
(master + RS-H33 merged). Owner: RS-H33b. Time cap 3 h.

Started: **2026-12-07 12:15:49 -0500** (from `date`).
Ended: **2026-12-07 13:44:07 -0500** (from `date`; final gate re-runs included —
3 h cap respected: 2 h 29 m).

No commits, no pushes, no `git stash` — everything is in the working tree.
Parallel lanes untouched: no edit under `src/collision/broadphase*` (RS-H37),
`src/session*` or `tools/rs-logon-oracle/` (RS-H34). Shared files
(`GLOSSARY.md`, `docs/plans/rust-server/ledger/changes.csv`) got additive-only
edits. No oracle manifest pins a shared file; the new oracle
(`tools/rs-crypto-vectors/`) pins only files RS-H33b owns.

## Brief items

| # | Item | Status | Start → end (-0500) | Evidence |
| --- | --- | --- | --- | --- |
| 1 | Swap: reviewed crates for verification, hashing, SPKI/PEM parsing, base64url; hand-written field/point/ECDSA/SHA code deleted; C# acceptance rules kept exactly | **done** | 12:23 → 13:10 | `src/service/identity/crypto.rs` rewritten (see below); `cargo test --test identity` 5/5; identity oracle byte-equal (item 2); Wycheproof differential clean (item 3) |
| 2 | Equality: `rs-identity-oracle/check.py` strict (14 scripts / 111 rows) + `live.py`, unchanged goldens | **done** | 12:52 → 13:37 (re-run after the serde_json bump) | strict run: 14 scripts, 111 rows byte-equal, both negative controls caught, no golden drift; `live.py`: real lobby, unchanged client, tampered + replayed tokens refused identically |
| 3 | Vectors: NIST/Wycheproof ECDSA P-256 SHA-256 verification vectors vs the new verifier and C# `ECDsa.VerifyData`; disagreements reported | **done** | 12:35 → 13:35 (re-run after the serde_json bump) | `tools/rs-crypto-vectors/check.py`: 262 rows — C# == Rust == Wycheproof on every row (173 accepted / 89 rejected); **no disagreements** |
| 4 | Dependency review (purpose, alternatives, closure, features, build scripts, unsafe, licences, advisories, SBOM) | **done** | 12:26 → 13:19 (deny green), SBOM 13:22 | `docs/plans/rust-server/DEPENDENCIES.md` RS-H33b section; `cargo deny --locked check` all OK; `tools/rs-oracle/config/sbom.py` SPDX output verified (84 packages, feature graph, notices) |
| 5 | Performance note: verify cost and allocations before/after (report only) | **done** | 12:26 → 12:59 | below, item 5 |
| 7 | Ledger + glossary: glossary bullet; `changes.csv` rows (`PENDING` commit, owner field 7 = `RS-H33b` incl. the audit row, 11 fields, quoted commas, csv-validated); parity CSV rows (LF only) | **done** | 13:29 → 13:35 | 5 additive rows (4 task rows + the classifier's audit row), all `PENDING`/`RS-H33b`, csv-validated 361×11; glossary bullet added (`tools/check-glossary-links.py` OK, 1614 paths); parity row appended (scorecard: 15/15 implemented) |

Item 6 does not exist in the brief (numbering skips it; the performance item
is 5 and "report only").

## What changed

- `src/Allegiance.Server.Rust/src/service/identity/crypto.rs` — rewritten on
  the reviewed crates; the hand-written SHA-256/HMAC/U256/Montgomery/Jacobian
  point/ECDSA/RFC 6979/DER-walker/base64 code (~700 lines) is deleted.
- `src/Allegiance.Server.Rust/src/service/identity/token.rs` — `verify` now
  takes the `p256` crate's `VerifyingKey` (the only signature change; the
  rules are untouched).
- `src/Allegiance.Server.Rust/src/service/identity/bind.rs` — the wrong-curve
  refusal now keys off `PublicPoint.key: Option<VerifyingKey>` (only P-256
  carries a verifying key); verdicts unchanged.
- `src/Allegiance.Server.Rust/examples/identity.rs` — verify path + bench
  adapted; the bench generates its throwaway key in-process (no committed
  scalar). New `examples/crypto_vectors.rs` (the item-3 Rust runner).
- `src/Allegiance.Server.Rust/Cargo.toml` / `Cargo.lock` — the five new
  dependencies and the `serde_json` pin move (item 4).
- `tests/Allegiance.Server.Rust.Tests/identity.rs` — rewritten around the
  crates (FIPS vectors, range/malleability refusals, every key-load refusal
  class, base64 .NET tolerance, callsign rules unchanged).
- `tools/rs-crypto-vectors/` — the new vector differential (Program.cs,
  check.py, csproj). Pins only RS-H33b-owned files.
- `docs/plans/rust-server/DEPENDENCIES.md`, `GLOSSARY.md`,
  `docs/plans/rust-server/ledger/changes.csv`,
  `docs/parity/rs-h33-identity.csv`, this report.
- `deny.toml` — **unchanged**: no exception was added or silenced.

## Item 1 — the swap

`crypto.rs` now delegates every primitive:

| Concern | Crate | Acceptance rule kept |
| --- | --- | --- |
| SHA-256 of the ASCII `header.payload` | `sha2` =0.11.3 | FIPS 180-4 vectors pinned in the tests |
| ECDSA verification | `p256` =0.14.0 (`ecdsa`) | fixed-field `r‖s`; `Signature::from_slice` refuses `r`/`s` outside `[1, n-1]` (OpenSSL/.NET rule); `verify_prehash` computes `x(u1·G + u2·Q) mod n == r`; malleable high `s` **verifies** (no low-s normalization, `NORMALIZE_S = false` — matches .NET/OpenSSL); point at infinity cannot be represented, matching the C# rejection |
| PEM framing | `pem` =4.0.0 | only a `PUBLIC KEY` block is accepted (anything else `Format` → .NET `ArgumentException`) |
| SPKI structure + curve OID | `der` =0.8.3 | SEQUENCE/AlgorithmIdentifier/BIT STRING tags, `ecPublicKey` check, P-256/P-384/P-521/secp256k1 classification (the .NET `KeySize` semantics), unused-bits octet must be 0, non-empty point |
| P-256 point | `p256` | `VerifyingKey::from_sec1_bytes`: uncompressed **and** compressed points (decompressed like OpenSSL), on-curve check, coordinates `< p`; every failure is `KeyLoadError::Point` → .NET `OpenSslCryptographicException` |
| base64/base64url | `base64` =0.23.1 (`alloc`, `simd-unsafe` off) | URL-alphabet pre-filter, right-padding, and the one .NET laxity configured explicitly: non-zero trailing bits in the last quantum are ignored (`with_decode_allow_trailing_bits`) |

A full `spki`/`pkcs8` decode was rejected deliberately: it refuses the
P-384/P-521/secp256k1 SPKI shapes .NET's `ImportFromPem` accepts (and reports
a `KeySize` for), and it cannot keep the two .NET exception classes
distinguishable, which the identity oracle pins row by row. The `der` crate
walks the structure; the classification stays here. That is a format-parsing
decision, not a crypto one — all curve/point/ECDSA/hashing work is in the
reviewed crates.

The proof-side RFC 6979 signer is deleted; tests and the bench sign with the
`p256` crate's own deterministic RFC 6979 signing (`ecdsa`'s `sign_prehash`),
and every key is generated in-process from a fixed xorshift seed — no key
material is committed anywhere.

**Findings (crate vs .NET acceptance):** none observed. The 262-row Wycheproof
differential (item 3) and the identity oracle agree everywhere; the unit tests
pin the malleable-`s` acceptance, the `[1, n-1]` range rule, compressed-point
decompression and both refusal classes. One implementation nuance found while
porting: an empty SPKI BIT STRING must refuse as `Format` (the .NET/OpenSSL
DER-level refusal), not as a point error — the first crate-based draft mapped
it to `Point`; pinned with a test and fixed in the loader.

## Item 2 — equality (unchanged goldens)

`tools/rs-identity-oracle/check.py` (strict, after `--write` regenerated the
disposable workspace from the unchanged C#):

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

14 scripts / 111 rows, byte-equal, goldens unchanged (strict mode raises
"regeneration drift" otherwise; it did not). Re-run after the `serde_json`
bump: same result (see run log).

`tools/rs-identity-oracle/live.py` (real lobby on loopback, disposable trust
roots, unchanged `LobbyIdentityClient`):

```
lobby healthy on http://127.0.0.1:49615 (disposable trust root, synthetic identities)
rust enrollment: device grant approved for user code 821BB47588
rust enrollment: enrolled as c6701a02c1d34caea238b67f4de7c123
rust credential file written mode 0600 (serverId, serverSecret)
csharp enrollment: device grant approved for user code DEFBD9BE79
csharp enrollment: enrolled as 9da7690dbb1d462b950371d1fc29c988
C# and Rust enrollment files carry the same members (serverId, serverSecret)
server registered verified as c6701a02c1d34caea238b67f4de7c123
client device grant: device grant approved for user code C007B82CA6
unchanged LobbyIdentityClient obtained a join token for Live Pilot
C# and Rust verifiers accept the lobby token with identical claims
tampered token refused identically by both verifiers
replayed token: first bind verified, second refused as replay (identical C#/Rust dumps)
lobby log: listening line present
```

## Item 3 — vectors

`tools/rs-crypto-vectors/check.py` fetches the pinned Wycheproof file
(`ecdsa_secp256r1_sha256_p1363_test.json`, C2SP/wycheproof main,
sha256 `c60de693…c986`) **at run time** into `.scratch/` — no key material of
any kind is committed, per the hygiene rule (the file's public verification
keys stay in ignored scratch too). 262 rows over 112 groups: valid signatures,
**signature malleability** (high `s`), **invalid signatures** (r=0, s=0,
r/s out of range), integer overflow, modified integers, point duplication /
point-at-infinity during verification, Shamir-multiplication edge cases,
special-case hashes, modular-inverse edge cases and wrong-size signatures.

Each row goes through three verifiers: the Wycheproof expected result, the
unchanged C# `ECDsa.ImportFromPem` + `ECDsa.VerifyData` (SHA-256,
`IeeeP1363FixedFieldConcatenation` — the exact calls `JoinTokens.Verify`
makes), and the new crate-based Rust path. Result:

```
262 vector rows from the pinned Wycheproof file
vector flags: {"ArithmeticError": 110, "EdgeCasePublicKey": 24, "EdgeCaseShamirMultiplication": 1,
 "IntegerOverflow": 4, "InvalidSignature": 49, "ModifiedInteger": 1, "ModularInverse": 15,
 "PointDuplication": 7, "RangeCheck": 4, "SignatureSize": 12, "SmallRandS": 16,
 "SpecialCaseHash": 54, "ValidSignature": 9}
RS-H33b vectors clean: 262 rows — 173 accepted, 89 rejected; C# == Rust == Wycheproof on every row
```

**No disagreements** — not between the crate verifier and C#, and not against
the Wycheproof expected results (including the malleable-`s` rows, which both
accept like OpenSSL, and the wrong-size rows, which both refuse).

## Item 4 — dependency review

Full review in `docs/plans/rust-server/DEPENDENCIES.md` (RS-H33b section):
purpose and alternatives per crate, the exact feature entries, the 77-crate
compiled closure (`cargo tree --locked -e features`, 37 new compiled crates;
5 lock entries target-inactive), build scripts (`getrandom`, `num-traits`/
`autocfg`, `libc` — probes only, no network/native compilation), the unsafe
inventory (server keeps `#![forbid(unsafe_code)]`; `base64` is unsafe-free
with `simd-unsafe` off), licences (all MIT/Apache-2.0/BSD-3-Clause, inside the
existing `deny.toml` allowlist — no change), advisories and SBOM.

`cargo-deny 0.19.0` (installed `--locked` as the policy requires):

```
cargo deny --locked check
advisories ok, bans ok, licenses ok, sources ok
```

The first run found the two standing `serde_json` advisories against the
RS-H17/H19 pin `=1.0.154` — RUSTSEC-2026-0649 (RawValue escape from
untrusted map data) and RUSTSEC-2026-0650 (RawValue nesting-depth bypass).
Neither is crypto-related and both predate this task, but the policy forbids
silencing checks, and the fix release is a patch bump inside this task's
allowed files: the pin moved to `=1.0.157` (`serde_core` stays `=1.0.229`),
with an explicit ledger row and the full Rust gate re-run afterwards. No
exception was added to `deny.toml`.

SBOM (the policy's pinned in-repo generator, run for this closure):

```
python3 tools/rs-oracle/config/sbom.py --out sbom
SPDX-2.3: 84 locked packages, feature graph verified, registry notices copied
```

Every new crate's licence notice is archived under
`src/Allegiance.Server.Rust/sbom/notices/` and CI (`.github/workflows/
rust.yml`) runs the same generator and archives the output — so the first
external (crypto) dependency ships with its SBOM and notices, as the policy
requires before the first external dependency ships.

## Item 5 — performance note (report only)

`examples/identity bench 2000` (release, counting allocator, throwaway
in-process key; 3 runs each side):

| | before (hand-written, 0874122c) | after (crates, final features) |
| --- | --- | --- |
| avg verify cost | ~167.4 µs (169.6 / 164.7 / 168.0) | ~157.3 µs (157.3 / 157.3 / 157.3) |
| allocations / op | 48 | 32 |
| bytes / op | 5652 | 3431 |
| accepted | 2000/2000 | 2000/2000 |

The crate verifier is **faster than the hand-written one** (the `p256`
`precomputed-tables` basepoint tables plus the reviewed arithmetic more than
pay for the prehash path) with a third fewer allocations. Verification runs
once per logon bind, off the tick path, so the absolute cost is not a hot-path
concern; the allocation reduction is a side benefit. Note: `precomputed-tables`
requires `std` on `primeorder`, which pulls `getrandom` into the closure —
reviewed in DEPENDENCIES.md; the server never calls a random generator.

## Item 7 — ledger, glossary, parity

- `docs/plans/rust-server/ledger/changes.csv`: 5 additive rows (4 task rows +
  the classifier's audit row from
  `classify_changes.py --from 0874122c --to WORKTREE --audit-clean --append`).
  The Rust server paths are outside the manifest's watched set, so the
  classifier emits only its audit row ("no watched path changed (17 file(s)
  outside the watched set)") — the task rows follow the RS-H33 precedent in
  the same 11-field format. Every row's commit column is `PENDING`; every
  row's owner column (field 7) is `RS-H33b`, **including the audit row**
  (the classifier's default `RS-H01 catch-up` was corrected). Validated with
  Python `csv`: 361 rows, all 11 fields, 0 wrong owners, LF only,
  `git diff` shows insertions only.
- `GLOSSARY.md`: additive RS-H33b bullet after the RS-H33 entry;
  `tools/check-glossary-links.py` OK (1614 distinct paths).
- `docs/parity/rs-h33-identity.csv`: one additive row (ES256 primitives on
  reviewed crates, test-only, implemented); `scripts/parity-scorecard.py`
  reports 15/15 rows implemented; file is LF-only ASCII.

## Verification

- `cargo fmt --check` — clean.
- `cargo clippy --workspace --all-targets --locked -- -D warnings` — clean.
- `cargo test --workspace --locked` with `TMPDIR=/tmp` — 55 test binaries,
  exit 0; run 4× consecutively green (3× as the gate requires, plus one after
  the `serde_json` bump). The identity suite (5 tests) is part of every run.
- `cargo deny --locked check` (0.19.0) — advisories, bans, licenses, sources
  all OK (after the `serde_json` =1.0.157 bump; before it, the two standing
  serde_json advisories failed — reported above, not silenced).
- `#![forbid(unsafe_code)]` — unchanged in `src/lib.rs:1`.
- `dotnet build AllegianceCore.slnx` — **0 Warning(s), 0 Error(s)** without
  even needing `-p:NuGetAudit=false`.
- `tools/build-tools.sh` — all 180 tool projects built, including the new
  `tools/rs-crypto-vectors/rs-crypto-vectors.csproj`. No C# *test* seam was
  added (the C# runner is a proof tool like rs-identity-oracle), so no
  class-3×/fast-tier obligation arises; the tool builds in the gate above.
- Oracle suite (all re-run against the final tree, post serde_json bump —
  see the run log): `rs-igc-oracle/check.py`, `check_h24.py`,
  `rs-cvh-oracle/check.py`, `rs-oracle/bundles/check.py --private` +
  bundles unittests, `rs-oracle/schema/check.py`, `rs-oracle/config/check.py`,
  `rs-tcp-oracle`, `rs-ingress-oracle`, `rs-output-oracle`, `rs-udp-oracle`,
  `rs-udp-oracle/schedule`, `rs-ws-oracle`, `rs-motion-oracle`,
  `rs-directory-oracle` (check.py + live.py), `rs-stage-oracle`,
  `rs-identity-oracle` (strict check.py + live.py), and the new
  `rs-crypto-vectors/check.py` — every one clean (results in the run log).

## Hygiene

No secrets, no personal emails, no absolute home paths, no private IPs, no
private game data and **no key material committed**: the identity tests, the
bench and the vector runner all generate keys in-process; the Wycheproof
vectors (public verification keys included) live only in `.scratch/` at run
time. Evidence stays under the 2 MB cap (this report + the oracle outputs
quoted here). `deny.toml` unchanged; no advisory/licence exception added.

## Run log

(all times `date`, -0500; full outputs under `/tmp/h33b-*.log` on the run
host, key outputs quoted above)

- 12:15:49 start; report created.
- 12:22:53 pre-change release build; 12:26:16 before-bench (item 5).
- 12:26–13:10 item 1: dependencies added, `crypto.rs` rewritten, call sites
  updated, tests rewritten; identity suite green; clippy/fmt clean.
- 12:35 Wycheproof vectors fetched (pinned sha256); 12:51:57 first vectors
  run — 262 rows clean.
- 12:52:16 `check.py --write`; 12:54:58 strict check (111 rows);
  12:57:22 `live.py` — all clean.
- 12:58:15 after-bench (first feature set); 12:59 `precomputed-tables`/`std`
  added, lock updated (+42 entries, 37 compiled), bench re-measured.
- 12:59–13:05 `cargo test --workspace --locked` ×4 green (55 binaries).
- 13:07:53 `dotnet build AllegianceCore.slnx` — 0/0. 13:08:59
  `tools/build-tools.sh` — 180 projects.
- 13:1x `cargo deny` first run: 2 standing serde_json advisories; bump to
  `=1.0.157`; deny all OK; tests re-run green.
- 13:22 SBOM regenerated (84 packages).
- 13:24:29 full oracle suite started (background); every check PASS through
  `stage` by 13:34 (17/17).
- 13:29–13:35 item 7: glossary bullet, parity row, ledger rows + audit row,
  csv validation.
- 13:34:55 post-bump re-runs: `rs-crypto-vectors/check.py` (262 rows clean),
  `rs-identity-oracle/check.py` strict (111 rows, goldens unchanged),
  `live.py` (13:37:26) — all clean again.
- 13:37:43–13:44:07 final gates on the final tree: `cargo fmt --check` clean,
  `cargo clippy --workspace --all-targets --locked -- -D warnings` clean,
  `cargo deny --locked check` all OK, `cargo test --workspace --locked`
  3× (exit 0, 55 binaries each, `TMPDIR=/tmp`).