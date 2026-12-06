# RS-H25 — TCP admission and read path

Codex lane; base `3d430618`, frozen C# oracle `85ec8623`. No commits or pushes.
Started **2026-12-06T16:03:09Z**; final receipt **2026-12-06T16:48:28Z**.
The implementation and all seven brief items are complete. Changes remain in the working tree.

All clocks are UTC from `date`. Starts are recorded workstream checkpoints;
workstreams overlap. End checkpoints include the final verification of each item.

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Listener and admission | done | 2026-12-06T16:03:09Z | 2026-12-06T16:30:55Z | `transport/tcp_read.rs` Settings/Listener; cap, greeting and timer loopback goldens |
| 2. Read path | done | 2026-12-06T16:03:09Z | 2026-12-06T16:30:55Z | `Reader`; checked capped growth and borrowed RS-H08 Frame; scratch reused across frames |
| 3. Admission timeline oracle | done | 2026-12-06T16:05:35Z | 2026-12-06T16:44:52Z | `tools/rs-tcp-oracle/check.py`; 20 independent production C# loopback timelines |
| 4. Unchanged client loopback | done | 2026-12-06T16:05:35Z | 2026-12-06T16:44:52Z | Unchanged `Bot.Connect` + `SendLogonRequest`; exact 1160-byte packet, dribble and live neighbour cases |
| 5. Negative controls | done | 2026-12-06T16:11:40Z | 2026-12-06T16:44:52Z | Mutation reruns: pending-cap event 1 outcome; frame-deadline event 5 established count |
| 6. Performance note | done | 2026-12-06T16:12:45Z | 2026-12-06T16:42:42Z | `RS_H25_TCP_PERFORMANCE.json`; 5 fresh samples at 1/256 sockets, allocation sensitivity control |
| 7. Ledger and glossary | done | 2026-12-06T16:19:33Z | 2026-12-06T16:48:28Z | Glossary; 11 validated test-only parity rows; 9 PENDING/RS-H25 ledger rows; WORKTREE audit |

## Implementation and scope

The new library surface is test/oracle-only. It binds caller-selected sockets,
uses std nonblocking reads, and invokes borrowed join/packet/close callbacks.
H26 must reserve/copy any packet retained after a callback. Full FedPacket CRC
and message validation is available through RS-H08 `Reader.frame()`, but remains
consumer-owned: the C# transport itself only rejects bodies shorter than four
bytes. There is no runtime backend or egress path.

TCP uses exact remote IP and IPv6-scope accounting (`TcpTransport.cs:1272-1281`). The separate
`SourceAddressBudget` IPv6 /64 and IPv4-mapped key is ported for its later
consumer; it must not silently change TCP admission. Cap precedence is total,
per-IP, pending. A refusal sends no bytes, consumes no peer ID or slot and does
not count as a disconnect. Pending and source slots survive partial greetings;
established peers retain source charges until close. IDs are wrapping uint32
increments minted only on successful greeting. UTF-8 replacement behavior and
empty/4096-byte names match the independent C# oracle.

The greeting has one absolute deadline. The first data header byte switches from
the idle bound to the in-progress frame bound, with strict `now > deadline` and
no per-byte rearming. The first data frame uses the same idle/frame split; the
separate authenticated pre-logon timeout is owned by the server lifecycle and
is outside this transport. Data timeouts, wrong types and oversize lengths end
as `ReadErrorOrEof`; short data bodies end as `BadCrc`. These are deliberately
the existing C# reason shapes.

No crate or feature was added. The reusable safe-Rust reader and nonblocking std
adapter avoid an unneeded runtime dependency in this test-only slice. They do
not implement an epoll service or an IO worker pool; integration and ingress
scheduling remain later work. The caller must service readiness and timers;
the proof pump scans sockets explicitly. The sim tick must never run this IO.
`forbid(unsafe_code)` remains in place.

## Independent timeline proof

The oracle is a new one-off tool, referencing unchanged Core and Bot projects.
It uses public transport APIs plus reflection for existing settings/accounting;
no C# production seam or behavior changed. Action barriers wait for real accept,
join, packet, refusal and close completion on loopback. Rows contain logical
step, connection and peer IDs, greeting/data/closed phase, exact bytes, decoded
name UTF-8, outcome, close reason, pending/established/source counters.

This is completion-barrier normalization, **not a virtualized C# clock**.
Explicit observation windows use broad real-time margins (for example 600 ms
against a 200 ms frame deadline). The numbered observations serialize only
logical steps; no elapsed wall timestamps enter goldens. Rust unit tests also
exercise exact equality and +1 ms deadline boundaries with an injected clock.
Independent C# oracle cases cover late first-byte transition, absolute greeting dribble,
header/body stalls, silent idle, and neighbour survival. The negative deadline
control stays open at the observation barrier, changing event 5's established
count. The off-by-one pending cap changes event 1's outcome.

The checker regenerates C# output and requires exact byte equality with Rust
and saved goldens, then verifies source/input/golden hashes and mutation-control
receipts. It owns the shared .NET test lock. Public inputs are synthetic; the
unchanged Bot sends disposable proof credentials and receives no handler reply.

## Verification

Final Rust gate: fmt/clippy pass; all 11 new TCP tests pass 3× alone; all three
workspace runs pass with **102 passed / 0 failed / 2 existing ignored doctests**.
The solution builds with **0 warnings / 0 errors** and all **171 tool projects**
build. Builds use `NuGetAudit=false` and writable task-local package/HTTP caches
with the existing package cache as a read-only fallback. No dependency changed.
`cargo deny --locked check` was attempted but unavailable (`cargo-deny` is not
installed); the brief permits explicitly recording that condition when no
crate is added. All public and mounted-private oracle checks pass. The Fast disposition is
recorded below; its overall gate remains red.

## Oracle revision reconciliation

The three primary source comparisons were checked against `85ec8623`.
`SourceAddressBudget.cs` and `Bot.cs` are byte-identical. `TcpTransport.cs` has
only the existing 17-line RS-H05b `BeginHostWithoutListener` addition at the base
revision; the admission/read production methods are unchanged (line citations
here use the current file). This proof never calls that opt-in replay seam.
The fixture manifest pins actual source SHA-256 values rather than relying on
the short revision label alone.

Native references were also checked against the mounted source named by the
existing local configuration: `Inc/messagecore.h:23,431-438`,
`FedSrv/FedSrv.CPP:4536-4546,4591-4603`, and
`clintlib/clintlib.cpp:2047,2050-2087`. TCP outer framing/admission hardening has
no native DirectPlay analogue; its parity rows explicitly identify C# policy.

## Performance observations

Five fresh-process Release samples at each socket count. Latency runs serial
admissions into a cohort of 1 or 256 live sockets. Its endpoints are the C#
runtime `System.Net.Sockets` AcceptStop event (no production seam) and the first
packet callback; Rust samples immediately after accept and at its callback.
The one-socket figures are **cold first admissions**, including C# JIT/thread
startup. The 256-socket distribution also includes each process's cold first
connection. P99 uses the nearest-rank sample quantile; there are only five
cold observations at one socket and 1280 observations at 256 sockets. These latency figures are not a warmed production-server promise.

| Live sockets | Rust accept→first frame median / p99, µs | C# accept→first frame median / p99, µs | Rust read-only ns/frame | C# read-only ns/frame | Rust end-to-end ns/frame | C# end-to-end ns/frame |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 10.780 / 22.121 | 14517.500 / 15970.300 | 538.81 | 945.16 | 854.59 | 1523.79 |
| 256 | 24.381 / 59.010 | 166.900 / 14851.800 | 572.39 | 2146.93 | 2100.52 | 1589.89 |

Read-only timing uses prequeued kernel-ready bytes, excluding producer writes,
admission, JSON and callbacks. C# calls its unchanged private ReadFrame through
a delegate created outside timing; Rust calls its reusable Reader. End-to-end
adds same-process producer writes and packet callback completion. Rust's proof
caller queues those writes before servicing reads; C#'s existing reader threads
run concurrently. The 256-socket end-to-end result is slower in Rust. IO service
integration and whole-process tail performance remain unqualified; these are
report-only observations without a speed threshold or full-server speedup claim.

Every warmed Rust measured region reports **0 allocation requests / 0 requested
bytes**, over 1,380,000 frame operations across both regions and all samples.
The separate sensitivity control observes exactly one 4096-byte allocation.
C# read-only allocation is exactly **32 managed bytes/frame**; end-to-end is
32.000–32.034 B/frame including small process-wide overhead. Kernel buffers,
RSS and joins/new peaks are outside that steady-frame allocation claim.
The [performance receipt](RS_H25_TCP_PERFORMANCE.json) records raw samples,
source/binary hashes, host/toolchains, flags and measurement scope. Commands and
API lifetime requirements are in the [oracle README](../../tools/rs-tcp-oracle/README.md).

## Fast tier disposition

The single requested Fast run finished red: **17,696 executions, 17,685 passed,
7 skipped, 4 assertion failures**, in 605.6 s. Coverage and infrastructure
checks passed. The two P1091 1920/default Classic/Modern image cases match their
existing renderer-failure family. The full-session side mismatch (expected 1,
observed -2) and missed pod-rescue receipt also have prior ledger entries; both
methods passed **3/3** fresh isolated processes with artwork under the shared
lock. Three passing executions exceeded the unchanged calibrated 12.405 s
limit (Nanite support 19.691 s, varied loadout 13.666 s, gunner 18.391 s).

The exact observations and isolation outcomes are appended to
[TEST_FLAKES.md](../TEST_FLAKES.md). No assertion, filter, timing limit or C#
behavior was changed. These results do not turn the full Fast gate green.

## Final gate receipt and repository hygiene

| Check | Result |
| --- | --- |
| `cargo fmt --check` | pass |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | pass |
| New `tcp_read` tests, 3× alone | 11/11 each run |
| `cargo test --workspace --locked`, 3× with `TMPDIR=/tmp` | 102 passed, 0 failed, 2 existing ignored doctests each run; the known catalog collation issue did not reproduce |
| `cargo deny --locked check` | unavailable; no dependency/feature/lockfile change |
| `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 171 tool projects built |
| H06 bundle check | public and mounted private corpus pass |
| H18–H23 IGC/catalog/topology/population checks | public and mounted private corpus pass, including 1144 populated public boots and 794 topology streams |
| H20 CVH checks | public plus 627 mounted input/decode digests and 447 hull/143 station geometry entries pass |
| H24 strict regeneration | 9 C#/Rust scripts byte-equal; no drift |
| H08/H09 schema check | corpus clean; schema lane untouched |
| H25 strict regeneration | 20 scripts / 174 action barriers byte-equal, unchanged Bot and both mutations pass; source/fixture manifests clean |
| Single Fast tier | red: four existing assertion signatures and three passing duration overruns; both non-image failed methods pass 3/3 in fresh isolation |
| Glossary / parity / whitespace / worktree content checks | pass |

The [validation receipt](RS_H25_TCP_VALIDATION.json) retains per-command UTC
clocks, outcomes, Fast timing cases and isolation results. Raw logs and caches
remain in ignored `.scratch/rs-h25/` and task-local caches. Final .NET gate, oracle and recorded performance runs
used the shared lock. A preliminary 100-frame benchmark probe ran before lock
wrapping; its discarded results are absent from the final performance receipt. Oracle scripts were never wrapped in flock; the unchanged
schema check used its existing `--dotnet` option with a scratch wrapper that
locks each .NET invocation individually. Private corpus checks used only the
existing local artwork/native-source configuration; private decoded bytes and
media were not added to the public tree.

The required WORKTREE classifier emits one no-watched-contract-change audit row;
that row is assigned to RS-H25, alongside eight manually classified transport,
proof, measurement and documentation rows. All nine use commit **PENDING** and
pending Claude review:

```sh
python3 tools/rs-oracle/classify_changes.py --from 3d430618 --to WORKTREE --audit-clean
```

The glossary and `docs/parity/rs-h25-tcp-read.csv` are updated. All 11 parity rows
are test-only and earn no production gameplay credit. Cargo.toml gains only the
H25 test block. No C# production source/seam, client, wire lane, journal/replay,
checkpoint, diff, state or tape source changed. No crate, service, operator env
variable, deployment port or backend entrypoint was added. Public evidence is
below 2 MB; content checks found no secrets, personal emails, absolute home
paths, private addresses or new media. The original untracked brief is unchanged.
HEAD remains `3d4306186`; no commits, pushes, stashes or staged changes.
