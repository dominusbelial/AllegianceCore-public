# MA003 report — contributor guide for people who do not write C#

## What is new

- **`CONTRIBUTING.md`**: a new section near the top, "You don't write C#? You
  can still help", with four routes and end-to-end steps for each: play and
  report, compare with the original, correct maps and text, and make a small
  change with an AI helper. It also says where to find work (the ★ tasks in
  `docs/plans/MODERN_ALLEGIANCE_PLAN.md`; section 6 names the veteran-suitable
  ones). All previous rules are kept; the technical sections follow the new
  part.
- **`CLAUDE.md`** (repo root, 57 lines): what the project is in three
  sentences, a pointer to `AGENTS.md` as the single source of rules (nothing
  copied), the three commands (build, fast tests, local game via
  `scripts/dev-stack.sh up`), how to work with a non-developer (plain words,
  small steps, show the diff, let them decide the behaviour), and the never-do
  list (original game data, secrets, personal paths, pushing unasked).
- **`docs/FIRST_CHANGE.md`**: one worked example — the quick-play refusal
  sentence "Both teams are full." at `src/Allegiance.ClientCore.Game/QuickPlayText.cs:58`,
  changed to "That match is full: both teams already have players.", with the
  two tests that pin it named
  (`tests/Allegiance.ClientCore.MonoGame.Tests/MA007QuickPlayTests.cs:160`
  and `MA007QuickPlayLiveTests.cs:286`). I ran the example for real in this
  worktree — build, the named test 3× alone (all `Passed!`), the live-tier
  test once, and the whole `MA007QuickPlayTests` class once (75 passed) — then
  undid the change, so no `src/` or `tests/` edit stays.

## What was out of date in `CONTRIBUTING.md` (now corrected)

- `scripts/run-tests.sh` is only a compatibility wrapper; the real entry point
  is `tools/run-tests.sh` with tiers (`--tier fast`). Updated, including the
  PR checklist.
- "the four test assemblies" → there are seven .NET test projects under
  `tests/` (plus the Rust server tests run by `cargo test --workspace` in
  `src/Allegiance.Server.Rust`, per `.github/workflows/rust.yml`).
- The CI command `dotnet test AllegianceCore.slnx --filter ...` is not what
  CI runs; CI runs `tools/run-tests.sh --tier fast --no-build` with the
  filter in `.github/workflows/ci.yml:64`. Updated.

## How I checked

- `python3 tools/check-glossary-links.py` → OK (2367 paths).
- Every path named in the three files checked with `test -e` (all exist);
  every line number cited re-checked with `grep -n` after the revert.
- Every command in `docs/FIRST_CHANGE.md` was actually run (see above), with
  `ALLEGIANCE_PLAYER_SETTINGS` pointed at a temporary `player.json`.
- The working tree was scanned for the publish-guard patterns (home paths,
  personal emails, secret shapes): clean. The guard itself checks commits and
  I made none, so I did not run it.
- `CLAUDE.md` is 57 lines (limit 60).

## Where a newcomer will still get stuck

- **No issue templates and no starter issues exist yet** (MA-002 is not done;
  `.github` holds workflows only, and I cannot see the hosting service's
  board from here). The guide says so plainly instead of pretending, but a
  first-timer still has to write their first issue from scratch.
- **The art corpus is external.** Playing or testing most things needs the
  FreeAllegiance Artwork clone; the guide points to the release bundles for
  play-only visitors, but the setup is still a hurdle.
- **`GLOSSARY.md` cites the native reference at a `~/Development/...` path**
  that only exists on the maintainer's machine; a newcomer comparing with the
  original must clone `FreeAllegiance/Allegiance` themselves. One line: worth
  a follow-up note in the glossary.
- **First build is slow** (the MonoGame test project pulls many `tools/`
  proof projects). The guide does not promise a time; a newcomer may think
  something is wrong while it builds.

## What I did not check

- The fast tier, `tools/build-tools.sh`, the full solution build and the AOT
  publish — excluded by the brief's limits.
- Whether the GitHub issues/board actually list the ★ tasks (no remote access
  allowed); the guide only cites the in-repo plan.
- The real-client window: no screenshot was taken, and none was needed for a
  text-only example.
