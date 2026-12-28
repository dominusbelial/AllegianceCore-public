# MA-042: one handshake for rulesets and content packs

2026-12-23, on base `9344c88be`. Nothing is committed.

## What you get

**As a player.** If a game needs rules or files you do not have, you are told before you join, in one sentence that says
what to do:

| Situation | Sentence |
| --- | --- |
| Core and models not installed | Install PCrys001.igc and the PCrys001 models to join: this server uses them and your artwork folder does not have them. |
| Installed, but another build | Install this server's copy of PCrys001.igc and the PCrys001 models to join: yours are different. |
| Your game does not know the rules | Update your game to join: it does not know this server's zombie-1 rules. |
| Your game has older rules | Update your game to join: this server uses the zombie-1 rules and your game has zombie-0. |
| The server has older rules | You cannot join: this server still uses the zombie-1 rules, which are older than your game's, and only its owner can change that. |
| Your game is from before this change | Update your game to join: this server needs the zombie-1 rules, and your game cannot tell whether it has them. |

The game list shows the rules and the core in the row, for example `[zombie-1, PCrys001.igc]`. The details panel lists each
item and marks it missing or different, and the sentence stands under the list. Find Server, web links and Quick Play use
the same check. The server decides again when you join, and when you come back after a dropped connection.

**As a server owner.** There is nothing to set for zombie games or for the crystal core; both are announced by themselves.
You can also name a ruleset:

```json
"games": [ { "name": "Friday", "ruleset": "modern-0" } ]
```

`modern-0` changes no rule. It only keeps out games that do not know the name. A server does not start with a name it does
not know. If you use none of this, your server sends exactly the bytes it sent before.

**What changes for you today:** players with an older client can no longer join a zombie game or a crystal-core game. They
could before, with wrong rules or missing models. They see the last sentence of the table.

## How it works

1. A client logs on as before and says nothing about rules or content.
2. A server that needs something refuses with an ordinary `LOGONACK`. The sentence is in the usual text field, so old
   clients show it. The list of needs follows in a tagged block, `MA42`.
3. A new client answers once, with the same `LOGONREQ` plus its own block. The server compares and lets it in or refuses.

The check runs before a resume, before a join ticket is used up and before a name is reserved.

**Unknown blocks are skipped; I checked instead of assuming.** `LogonRequest` and the Rust server's `scan_extension` step
over tags they do not know, and `LogonAck` ignores bytes after its text. Programs built from the base commit confirmed it
over real sockets (table below).

## Choices made

- **The server asks; the client does not volunteer.** Had the client always sent a block, no logon would be byte-identical
  any more. The cost is one extra round trip, only on games that need something.
- **Only expansion cores count as content.** A stock or text core keeps today's version check. For an expansion core the
  client compares the hash too, also when a mission is announced later.
- **Names are data.** The code knows a name and a number. Whatever "Modern" ends up being called is one line in
  `KnownRulesets` (`src/Allegiance.Core/Content/GameTermsCheck.cs`).
- **Limits:** 2,048 bytes for the block, 16 entries of each kind, 32 characters per name, letters, digits and a few signs only. A
  broken block counts as no block. Names of the other side are checked before they are shown or logged.
- **The browser client** knows the rulesets but cannot load an expansion core, so it says that the desktop client is needed.
- **The Rust server** refuses to start with `games[].ruleset` and never asks a client for anything. It behaves like a server
  from before this change.

## Where the plan, the brief and the code differ

- The plan (`#### MA-042`) speaks of rulesets only. I followed the brief and included content.
- Hosting an expansion core for LAN or internet guests from inside the client is still refused, as before. The pack loader (P1191) is the
  place to change that.
- Native has no rulesets and no list of required content. It has one version number at logon, answered with a sentence
  (`Allegiance/src/FedSrv/FedSrv.CPP:6076-6082`, shown at `Allegiance/src/clintlib/clintlib.cpp:4212-4221`), and a lobby
  that compares one checksum of the file list and sends the client an update when it differs
  (`Allegiance/src/lobby/client.cpp:272-288`). This follows the same shape, but names what is missing.

## Proof

**Nothing set.** About 2,350 packets were recorded with the commit before this one (`c0f4041dc` after the merge): logons, a fight, two refusals, a drop and a resume, the
registration at the lobby, the lobby list and the LAN reply. This code must send the same, packet by packet (`tests/Allegiance.Core.Tests/MA042RecordedTrafficTests.cs`).

**Old and new programs against each other**, base-commit binaries and this code in separate processes:

| Server | Client | Game | Result |
| --- | --- | --- | --- |
| old / new | new / old | stock core | joins, either way |
| new | old | zombie | refused: update your game |
| old | new | zombie | joins, as before |
| new | new | zombie | joins |
| new | old | crystal core | refused: update your game |
| old | new | crystal core | joins with the core; without it, "Install PCrys001.igc to join" |
| new | new | crystal core | joins with the core; without it, "Install PCrys001.igc and the PCrys001 models to join" |

**Tests** cover missing, wrong, older, newer and matching rulesets; missing, wrong and matching content; resume; and hostile
blocks (too long, cut short, thousands of entries, control characters). MA039's `MatchRecordingPrivacy` test passes:
nothing about terms reaches a recording. `LogonAck` keeps recording layout 1: the block
is only on refusals, and the recorder keeps accepted logons only (`MatchRecorder.cs:219`).

**Real window**, software GL, 1920x1080 and 800x480, Classic and Modern: `docs/reports/MA042_assets/`. I looked at them and
fixed five things because of it: text over the footer on the web-link screen, a sentence running out of the connection-lost
panel, clipped item names, a warning lying over the details panel, and "yours is different" for several files.

- The game list, details, Find Server, web-link and connection-lost pictures are the same file in Classic and Modern. Those
  two styles share the drawing of these screens (`src/Allegiance.ClientCore.Game/Rendering/Skins/ScreenSkinRegistry.cs`).
- The refusals come from real servers. The listed games are made up. The "older", "newer" and "unknown" clients are this
  client with its list of known rules changed.
- At 800x480 a long row is cut off, so the rules may only be readable in the details panel. The bottom of that panel runs
  into the footer, which it already did.

Repeat it with `tools/ma042-terms-proof/`.

## Gate

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 252 projects build |
| New tests, 3x alone | 80 + 9 + 2 pass each time |
| `P928` goldens, Live included, 3x | 10 of 10 each time |
| Two tests that need the crystal core | pass; they are skipped without `ALLEGIANCE_CRYSTAL_CORE` |
| `P1160B`, Live skirmish included | 17 pass |
| Config oracle, `--write` and then a clean run | match |
| Rust server's config tests | pass |
| Fast suite, once | **failed**: 14 of 19,583, see below |

**The fast suite.** Nine failures came from this change:

- Six Quick Play tests build the client without running its field initializers, so a new field was empty. It is now shared by the
  whole process.
- Three crystal fighter tests have a client that keeps its core in a folder of its own, but it answered for the normal artwork
  folder. The test now names its folder.

All nine pass 3x since. I did not repeat the whole suite, so the final code has had the build and the affected tests, not a second
full sweep. The other five failures are in `docs/TEST_FLAKES.md`: three pass 3x alone, and two (`P1091`, picture hashes)
fail on this machine every time, with the same hashes as in earlier sweeps.

The crystal-core tests also found a real fault: a server whose expansion core is given as a path outside the artwork
folder no longer started. That is fixed and has a test.

## What still needs a person

1. **Join from a second computer** through the real lobby, once with and once without the crystal core.
2. **Look at the browser client.** Its logic is tested, but there is no browser on this machine, so I have no picture of it.
3. **Decide about the Rust server:** it cannot ask for rules or content yet. It needs this before it hosts such games.
4. **Tell zombie and crystal hosts** that players must update first.
5. **Pick the name** for "Modern" before the first ruleset that changes something.
