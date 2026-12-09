# rs-update-oracle — RS-H67 signed-update staging differential

The independent C# half and the Rust half of the signed-update staging proof
(`RS-H67_BRIEF.md` item 2). The C# arm is authoritative: it builds every
synthetic release with the unchanged production `UpdateManifestBuilder` /
`UpdateSignature` and stages it with the unchanged `UpdateClient` against a
local `HttpListener` feed (the repo's loopback-test shape). The Rust arm stages
the same feeds through `service::update_stage` on a directory feed and prints
the same dump, which must be byte-equal.

```
python3 tools/rs-update-oracle/check.py --write   # first run / refresh
python3 tools/rs-update-oracle/check.py           # strict
```

No flock: the script builds and runs a standalone tool, not the .NET test
suite (`/tmp/allegiance-test-tiers.lock` guards test runs only). No source
these drivers use is instrumented, so the C# run is its own pristine control.

## What is compared

One block per case and run (`field|value` lines):

| Field | Meaning |
|---|---|
| `status` / `version` / `changed` / `bytes` / `error` | `UpdateCheckResult` (`Failed` prints an empty version, as the C# result carries the feed URL there) |
| `log` | every line the client writes (`UpdateClient.cs:137-138`, `:145`) |
| `pending` | the exact `autoupdate/pending.json` bytes |
| `staged-manifest` | SHA-256 of `autoupdate/staged-manifest.json` (the signed bytes) |
| `reserialize` | SHA-256 of re-serializing the served manifest — proves the Rust codec reproduces System.Text.Json's bytes |
| `file` | every file under the app root after the run: path, SHA-256, Unix mode, size |

## Cases

`valid`, `wrong-target` (index names a manifest of another release),
`wrong-key`, `signature-tampered`, `up-to-date`, `older`, `hash-mismatch`,
`size-mismatch`, `offline`, `timeout`, `interrupted-retry` (short body, then a
clean retry in the same tree) and `cross-read` (a manifest built by
`UpdateManifestBuilder.Build` over a real tree with the GitHub-Release flat
asset names and a 755 launcher).

## Normalization

Only transport text is normalized: an `HttpClient` failure carries
socket/port text that has no parity meaning, so both sides report
`feed offline` / `feed check timed out` for those two cases. Every
protocol-level message (signature, index completeness, version binding, size,
SHA-256, unsafe path, tombstone) is compared verbatim, and the staged tree,
marker and manifest snapshot are compared byte for byte.

## Negative controls

`check.py` compiles two real source mutants in a disposable scratch copy of the
crate (the tree is never mutated) and requires each to be caught, naming the
case and field:

* `skipped-signature` (the manifest signature check removed) → caught at
  `wrong-key` field `status`;
* `accepted-hash-mismatch` (the per-file SHA-256 comparison bypassed) → caught
  at `hash-mismatch` field `status`.

## Workspace

`.scratch/rs-h67-workspace/` (gitignored): the feeds, initial app trees, the
per-run throwaway key pair (`key-a-*.pem`, `key-b-public.pem`), `case.json`
per case (installed version + fault plan), `cases.json` (case order),
and `manifest.json` (source hashes + control receipts). Keys are generated at
run time by `UpdateSignature.GenerateKeyPair` and never committed. The golden
(`tools/rs-update-oracle/golden.dump`) is committed: it holds no key material,
only the per-case outcome, log, marker and staged-tree rows.
