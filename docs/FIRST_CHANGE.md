# FIRST_CHANGE — one real change, from idea to pull request

This walks one real, tiny change through every step: find the text, change
it, test it, and open a pull request. It was run for real in this repository
(and then undone, because it was only a demonstration). If you follow along,
you will see exactly the outputs shown here.

The change: when the server refuses your quick-play join because both teams
are full, the client says **"Both teams are full."** As an example, we make
the sentence say what is full. The new wording:
**"That match is full: both teams already have players."**

## 0. What you need

- The .NET 10 SDK (CI pins 10.0.405), and your own fork of this repository,
  cloned to your computer. You push to your fork, not to this repository.
- An editor, and optionally an AI helper (see `CLAUDE.md`).
- No original-game artwork is needed for this change or its test.

Set the SDK path once per terminal session:

```bash
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$PATH"
```

Tests must not write your real player profile. Point the settings file at a
temporary one (the name must end in `player.json`):

```bash
export ALLEGIANCE_PLAYER_SETTINGS=/tmp/allegiance-ma003/player.json
mkdir -p /tmp/allegiance-ma003
```

## 1. Find the text

The quick-play failure sentences all live in one file:
`src/Allegiance.ClientCore.Game/QuickPlayText.cs`. The sentence we want is at
line 58:

```csharp
DelPositionReqReason.TeamFull => "Both teams are full.",
```

You appear on this screen when you press the main menu's **Quick play** button
(RIGHT + ENTER) and the server answers the join with the "team full" reason.
The screen is drawn by the quick-play view (`GLOSSARY.md`, "Desktop quick
play (MA007)").

If you do not know where the text is, search for it:

```bash
grep -rn "Both teams are full" src
```

## 2. Find the test that pins it

Search the tests for the same sentence:

```bash
grep -rn "Both teams are full" tests
```

Two places pin the old wording:

- `tests/Allegiance.ClientCore.MonoGame.Tests/MA007QuickPlayTests.cs:160`,
  in the test `Failure_text_names_the_cause`:
  `Assert.Equal("Both teams are full.", QuickPlayText.Refused(DelPositionReqReason.TeamFull));`
- `tests/Allegiance.ClientCore.MonoGame.Tests/MA007QuickPlayLiveTests.cs:286`,
  an `[InlineData("side", "Both teams are full.")]` row of the test
  `A_refusal_is_said_in_plain_words_and_disconnects`.

Both must be updated with the source, or the tests fail. (The same class also
checks every failure sentence is readable plain text —
`Every_failure_is_readable_text` — so the new wording must start with a
capital letter and end with `.`, `!` or `?`. Ours does.)

## 3. Make the change

Edit the three lines:

- `src/Allegiance.ClientCore.Game/QuickPlayText.cs:58` →
  `DelPositionReqReason.TeamFull => "That match is full: both teams already have players.",`
- `tests/Allegiance.ClientCore.MonoGame.Tests/MA007QuickPlayTests.cs:160` →
  the same sentence inside `Assert.Equal`.
- `tests/Allegiance.ClientCore.MonoGame.Tests/MA007QuickPlayLiveTests.cs:286` →
  the same sentence inside `[InlineData("side", ...)]`.

If you changed only the source and forgot the tests, the test run below would
fail on the old `Assert.Equal` — that is the failing-first check doing its
job. Update the test and run again.

## 4. Build and test

Build the test project (this also builds the client project you edited):

```bash
dotnet build tests/Allegiance.ClientCore.MonoGame.Tests/Allegiance.ClientCore.MonoGame.Tests.csproj
```

You should see `0 Warning(s)` and `0 Error(s)`.

Run the named test alone:

```bash
dotnet test tests/Allegiance.ClientCore.MonoGame.Tests \
  --filter "FullyQualifiedName~MA007QuickPlayTests.Failure_text_names_the_cause" \
  --no-build
```

What you should see (this is the real output from the run of this example):

```text
Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1, Duration: 6 ms - Allegiance.ClientCore.MonoGame.Tests.dll (net10.0)
```

The repository rule is: a changed test is run three times alone before the
pull request. Repeat the command twice more; each run must print `Passed!`.
The live-tier test above is loopback-only (no real server, no bots) and can
be run the same way with
`--filter "FullyQualifiedName~MA007QuickPlayLiveTests.A_refusal_is_said_in_plain_words_and_disconnects"`.

## 5. Show the change and open the pull request

```bash
git diff                      # read it yourself: three lines, one idea
git switch -c quick-play-team-full-text
git add src/Allegiance.ClientCore.Game/QuickPlayText.cs \
        tests/Allegiance.ClientCore.MonoGame.Tests/MA007QuickPlayTests.cs \
        tests/Allegiance.ClientCore.MonoGame.Tests/MA007QuickPlayLiveTests.cs
git commit                    # message: what changed and why, in one paragraph
git push -u origin quick-play-team-full-text
```

Then open the pull request on the repository's hosting page. In the
description, say: what changed and why (the sentence now says what is full),
which test covers it, and what you ran (`git diff` output, the three `Passed!`
lines). Do not include machine paths, emails or original-game data. A
maintainer reviews; `AGENTS.md` and the PR checklist in `CONTRIBUTING.md`
list what the review looks for.

## What this example did not cover

- Visual changes need a real-client-window screenshot (`scripts/live-proof.sh`,
  see `CONTRIBUTING.md`). A text-only change like this one does not.
- The full gate (`tools/run-tests.sh`, `tools/build-tools.sh`) is run by CI
  and by the maintainer merging your change; for a one-sentence fix the named
  test plus the build is what you were asked to run.
