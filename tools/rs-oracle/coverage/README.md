# RS-H69B responsibility audit

Run from the repository root:

```sh
python3 tools/rs-oracle/coverage/check.py --write
python3 tools/rs-oracle/coverage/check.py
python3 tools/rs-oracle/coverage/show.py --source Server.Dispatch.cs
python3 tools/rs-oracle/coverage/show.py --excluded
```

Strict mode builds a small Roslyn scanner using the compiler assemblies already
in the .NET SDK, scans every **tracked** C# file in Server and Core, and obtains
the actual operator schema from the existing production C# config-dump tool.
No package dependency or production seam is added. .NET executions acquire
`/tmp/allegiance-test-tiers.lock`; the checker itself is never flocked.

The deterministic gzip manifest contains explicit declaration identities and
owner groups (RS-H session, existing Rust module, disposition and reason).
It is a source responsibility inventory, **not source hash pins** or a claim
that each kernel is connected to main. `owned.json` hashes only this tool's
own files. The readable CSV view includes the reason for every exclusion.

Named methods, constructors, local functions, operators, properties/accessors,
indexers, fields, delegates, types and enum values are included. Generic type
arity and primary constructor signatures are part of identity. Anonymous
functions and initializer expressions belong to their enclosing named member.
Partial declarations of the same type in one file share a type responsibility;
the members remain individually inventoried. Dispatch branches, console verbs,
CLI switch labels and environment literals have separate identities.
Every combination of a file's conditional compilation symbols is scanned and
their declarations joined, including otherwise inactive BROWSER branches.

All Core declarations form a conservative superset of reached Core rules;
this avoids losing virtual, delegate or reflection calls. Explicit exclusions
cover client rendering/WS, offline authoring, retained C# instrumentation/test
metadata and the embedded LAN host retained by plan section 1. Runtime-only
responsibilities stay assigned even where process wiring is missing.

The audit joins the complete config and consumer ledgers, every declared wire
direction (including historical inactive directions with reasons), and all
fourteen H66 parser entry points. Parser helper declarations are inventoried
too. Wire layout assignment does not imply server producer/consumer activation.
The existing wire schema checker remains the independent layout proof.

`--write` cannot assign a new C# function/setting/file, console verb, config
contract, environment binding, consumer, parser file or wire direction.
Review and explicitly add its identity/owner to the manifest first. The
selectors in `owners.py` document the initial assignment review and can help
propose a group; strict mode never uses a file's default to own new functions.
Fresh source changes fail even inside an already owned file. Both a real
Roslyn function overlay and a real property overlay demonstrate that boundary.

The report and separate main-process replays record implementation gaps:
[receipt](../../../docs/reports/RS_H69B_COVERAGE_INTEGRATION.md),
[family driver](../../rs-integration-oracle/check.py).
