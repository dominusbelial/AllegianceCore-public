# Contributing to AllegianceCore

Thanks for considering a contribution. This project is a from-scratch C#
port of Microsoft's *Allegiance* (MIT) and takes the native C++ reference
very seriously. Please read the short front page ([`README.md`](README.md)),
the [full guide](docs/GUIDE.md), and the [security notes](SECURITY.md) first.

## You don't write C#? You can still help

Most of what keeps this port honest does not need code. Four routes, each with
the steps from start to finish. The technical sections below still apply to
anything you touch.

**1. Play and report.** The game is playable today: download a release bundle
(Windows, Linux or macOS Apple silicon — see [`README.md`](README.md#download-and-play)
for the link) or build it as described below. Play a match, then write down:
what you set up (map, seed if logged, sides, bots), the moments that mattered
(with approximate times), what felt wrong, and what felt right. Post it as an
issue on the repository. The repository has no issue templates yet (task MA-002
in [`docs/plans/MODERN_ALLEGIANCE_PLAN.md`](docs/plans/MODERN_ALLEGIANCE_PLAN.md)
plans them); until then, put those fields in your issue in plain words. Do not
attach original-game art or data files — describe what you saw instead.

**2. Compare with the original.** You know what native Allegiance does; the
port must match it. When the port behaves differently, note what native does,
how you know (you played it, or you remember the source), and what the port
did instead. If you can name the native file (for example `shipIGC.cpp`), do
so; a maintainer will find the exact line. Post it as an issue titled with the
behaviour, not the ship. The parity register lives in `docs/parity/*.csv`;
maintainers turn your report into an entry there.

**3. Correct maps and text.** Generated maps log a `seed=N` line; if a
replayed map differs from what it should be, report the seed and the
difference. Text on screens — mission hints, failure sentences, labels — can
be corrected the same way as code: a veteran who knows the right wording
proposes it. Find the sentence (search the repository for it, or ask an AI
helper), and either propose the new wording in an issue or make the change
yourself with a helper (route 4). [`docs/FIRST_CHANGE.md`](docs/FIRST_CHANGE.md)
walks one real sentence from idea to pull request.

**4. Make a small change with an AI helper.** "Veteran + Claude Code" is a
normal way to contribute here: you supply the game knowledge and the
judgement, the AI helper writes the commands and the code. Steps: install the
.NET 10 SDK, fork the repository and clone your fork, open it with your AI helper, and let it
read [`AGENTS.md`](AGENTS.md) (the rules) and
[`GLOSSARY.md`](GLOSSARY.md) (where things live). Ask for one small change at
a time, follow [`docs/FIRST_CHANGE.md`](docs/FIRST_CHANGE.md) to the end, and
run the checks it names before you ask for a review. Never let the helper
commit original-game data, secrets or personal paths.

Where do I find work? The task list is
[`docs/plans/MODERN_ALLEGIANCE_PLAN.md`](docs/plans/MODERN_ALLEGIANCE_PLAN.md);
tasks marked ★ are the good first issues, and the table in its section 6 says
which suit a veteran (MA-011, MA-023, MA-035) and which suit a developer.
Nothing in the
repository shows who is working on a task, so open an issue and ask before you
start one.

## Ground rules

- **The native source is the oracle.** This is a *port*, not a re-imagining.
  Every ported behaviour must cite the original C++ `file:line` it came from
  (for example `ReceiveDamage`, `shipIGC.cpp:1212`). If you change simulated
  behaviour, show the native code that justifies it — or, if the change is a
  deliberate port *extension* (many exist: debug-mode aids, the relocate
  cheat, test unlocks), say so explicitly in a doc comment and don't pretend
  native does it.
- **Exact byte consumption is the acceptance property.** Decoders must land
  precisely on end-of-body for every file; a wrong field width anywhere
  desynchronises everything after it. If the native `igc.h` and the shipped
  corpus disagree, `igc.h` wins (it is the actual writer), and corpus-measured
  corrections are recorded in the design notes.
- **No personal emails in the repo.** Use GitHub for all communication.

## Build & test

```bash
export DOTNET_ROOT="$HOME/.dotnet"      # your SDK install, not the snap stub
export PATH="$DOTNET_ROOT:$PATH"

dotnet build AllegianceCore.slnx        # must be 0 warnings / 0 errors
tools/run-tests.sh --tier fast          # the fast tier (no artwork needed)
tools/run-tests.sh                      # every tier, artwork-aware
```

- The build treats warnings as errors (`TreatWarningsAsErrors=true` in
  `Directory.Build.props`); a clean build prints `0 Warning(s) / 0 Error(s)`.
- `tools/run-tests.sh` (`scripts/run-tests.sh` is only a compatibility wrapper) runs the seven .NET test projects under
  `tests/` in tier order — Fast, Live, Perf — with each project's live-network
  tests serialised, to avoid the cross-assembly flakes a bare `dotnet test`
  triggers. The Rust server tests are separate: `cargo test --workspace` from
  `src/Allegiance.Server.Rust` (CI runs them in `.github/workflows/rust.yml`).
  The artwork-aware tiers need the art corpus via `local.env` /
  `ALLEGIANCE_ARTWORK_PATH`.
- CI runs the non-corpus gate `tools/run-tests.sh --tier fast --no-build` with
  the corpus traits filtered out (`Requires!=Artwork`, `Requires!=NativeSource`,
  `Requires!=Gpu`, `Requires!=MeshyPack`, `Lane!=LiveTiming` — see
  `.github/workflows/ci.yml`). It also runs `tools/build-tools.sh` so the
  proof harnesses under `tools/` can't rot against later API changes.

### Test traits

- `[Trait("Requires", "Artwork")]` / `[Trait("Requires", "NativeSource")]` —
  these need the external corpus and are filtered out in CI; locally they must
  pass.
- `[Collection("LiveNetwork")]` — live-socket test classes; serialized so they
  don't contend with each other or the unit-test collections.
- New tests must **fail on today's code and pass after** your fix
  (failing-first). For behaviour fixes, prove the regression is caught.

### Flaky tests

[`docs/TEST_FLAKES.md`](docs/TEST_FLAKES.md) is the single source of truth for
flaky/failing tests. Cite it instead of free-text flake lists. A ledgered
load-flake is not something to casually "fix"; read the entry first.

## Coding conventions

Taken from the existing codebase (do not invent new ones):

- **Language/compile settings** come from `Directory.Build.props`: `net10.0`,
  nullable reference types, implicit usings, `TreatWarningsAsErrors=true`,
  latest language version.
- **File-scoped namespaces** (`namespace Allegiance.Core.Model;`).
- **XML doc comments** on every public/internal type and member, including the
  native `file:line` citation and the "port vs port-extension" distinction.
- **Immutable data carriers** for wire payloads are `readonly record struct`
  with a `Decode(ReadOnlySpan<byte>)` that throws on a wrong record size, and
  a matching `Encode()` for outbound messages.
- **The server is authoritative and single-owned.** Control input only sets
  state; `Mission.Update` alone moves ships and fires weapons, on the sim
  thread — never on a network reader.
- **Report-and-ignore, never crash.** Unknown/unimplemented wire inputs are
  logged plainly and dropped, never thrown and never guessed at.
- **Comments explain *why*, not *what*** — and where a port deviates from
  native, the deviation and its reason are stated in the comment.

## PR checklist

- [ ] Branch from `master`; never push directly to `master`.
- [ ] The solution builds: `0 Warning(s) / 0 Error(s)`.
- [ ] Every `tools/*` project still builds.
- [ ] Full suite passes: `tools/run-tests.sh` (and check
      `docs/TEST_FLAKES.md` before declaring a failure a flake).
- [ ] New/ported behaviour cites the native `file:line`; port extensions are
      labelled as such.
- [ ] Failing-first test included for the fix.
- [ ] No personal email addresses or machine-specific paths committed
      (machine paths go in gitignored `local.env`, never in the repo).
- [ ] `git grep -nI "@/gmail\|@"` in your new files is clean (no email).
- [ ] Visual/feel changes include a real-client-window screenshot (the
      backbuffer, e.g. via `ALLEGIANCE_AUTOSHOT` / `scripts/live-proof.sh`)
      — offscreen/`--capture` renders do not count.

Please keep pull requests focused; if a change touches several subsystems,
split it. Thank you!
