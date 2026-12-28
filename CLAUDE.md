# CLAUDE.md — notes for AI helpers working in AllegianceCore

## What this project is

AllegianceCore is a from-scratch C#/.NET 10 port of Microsoft's *Allegiance*
(the 2000 space-combat RTS, MIT-licensed source), reproducing the game's
simulation, wire protocol and data formats so the original plays on modern
systems. Behaviour must match the native C++ game exactly; only the visuals
may differ, and every ported rule cites its native `file:line`. The project is
a living port with a published plan (`docs/plans/MODERN_ALLEGIANCE_PLAN.md`),
so contributions range from code to play reports.

## The rules live elsewhere

Read [`AGENTS.md`](AGENTS.md) for the rules — it is the single source and this
file does not repeat it. Read [`GLOSSARY.md`](GLOSSARY.md) to find where a
system lives before you search the tree. `CONTRIBUTING.md` covers the human
side; `docs/FIRST_CHANGE.md` walks one real change end to end.

## The three commands

```bash
dotnet build AllegianceCore.slnx     # build; must stay 0 warnings / 0 errors
tools/run-tests.sh --tier fast       # tests; the fast tier needs no artwork
scripts/dev-stack.sh up              # a local game: server + lobby (+ bots)
```

Tests that need the original art read `ALLEGIANCE_ARTWORK_PATH` from the
gitignored `local.env` (see `README.md`). Never write a machine path into a
tracked file.

## Working with a person who is not a developer

Many contributors know the game deeply and write no C#. With them:

- Explain in plain words: what a command does and what output to expect,
  before they type it. Name the file and line you are about to change.
- Work in small steps. One change, one test run, show the result, then ask
  before the next step. Do not batch ten edits into one surprise.
- Show what changed: run `git diff` and walk through it line by line, or keep
  the diff short enough to read in the terminal.
- Let them decide what the game should do; you handle how. Parity questions
  ("what does native do?") are theirs to answer or research.
- Run the checks yourself and report what passed and what you did not run.
  Never claim a test passed that you did not run.
- Put work reports in `docs/reports/`, not at the repository root.

## Never do these

- Never commit original-game data, art or assets, or anything derived from
  them without a clear licence review.
- Never commit secrets, tokens, personal emails, or absolute home paths.
  `scripts/publish-guard.sh` checks this; do not fight it.
- Never push, and never commit unless the person asked for it. Leave changes
  in the working tree and let them review.
- Never change a rule, a default or a test gate silently. If a rule in
  `AGENTS.md` would have to change, stop and say so.
- Never widen scope: do the task asked, note other findings in one line each.
