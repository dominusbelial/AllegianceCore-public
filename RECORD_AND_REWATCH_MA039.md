# MA-039: record and rewatch my match

Base: `f15498edf`, branch `claude/MA039`. The dispatcher committed the first half as WIP `8c4ee305e`; the rest is
uncommitted in the working tree.

## What a player gets

- **Record my matches** is a new line in Options, Game Options. It is off until the player turns it on, and it is saved
  with their other settings. The line below it sets how much disk space recordings may use (500 MB at first).
- While a match is recorded, a small red **REC** sign is shown on the left, in flight and in the hangar, in Classic and
  Modern.
- Each match becomes its own file in a `recordings` folder beside the player settings, named by date and map. When the
  space is used up, the oldest recording is deleted, and the sign says so. The option and the list say it beforehand.
- **Watch a recording** is a new last line in the main menu. It lists the recordings with date, map, length and result.
  Keyboard and mouse both work there.
- During playback: `Space` pauses, `F` changes the speed (1, 2, 4, 8 times), `V` switches between the own cockpit view and
  the director camera, `Esc` closes. The same four are buttons for the mouse. At the end the result screen appears.
- A file that cannot be played stays in the list and gives its reason in one sentence, for example "This recording is cut
  short and cannot be played."
- **Chat is not included.** The option, the list and the playback bar all say so.

| | |
|---|---|
| ![Sign, Classic](docs/reports/MA039_assets/classic-1920-4-recording-flight.jpg) | ![Sign, Modern](docs/reports/MA039_assets/modern-1920-4-recording-flight.jpg) |
| ![List](docs/reports/MA039_assets/classic-1920-5-list.jpg) | ![Own view](docs/reports/MA039_assets/classic-1920-6-own-view.jpg) |
| ![Director](docs/reports/MA039_assets/classic-1920-7-director.jpg) | ![Result](docs/reports/MA039_assets/classic-1920-9-end.jpg) |

Also: [hangar](docs/reports/MA039_assets/classic-1920-3-recording-hangar.jpg),
[options](docs/reports/MA039_assets/classic-1920-2-options.jpg), and at 800x480 the
[sign](docs/reports/MA039_assets/classic-800-4-recording-flight.jpg),
[list](docs/reports/MA039_assets/classic-800-5-list.jpg) and
[playback](docs/reports/MA039_assets/classic-800-6-own-view.jpg).

## Decisions to check

1. *(Changed by MA-039b, see `OLDER_RECORDINGS_MA039B.md`.)* **A recording plays only in the exact game version that made it.** The brief asks for files from another version to be
   refused. The price is that every update makes the older recordings unplayable. Comparing only the file format and wire
   version would keep them, at the risk of a wrong picture after a rule change. It is one comparison in
   `MatchRecordingHeader.Read`.
2. **Chat is left out completely.** The stream does hold it, private messages included. Server announcements use the same
   message, so they are missing too.
3. **If the game crashes or is killed, that match's file is refused as incomplete.** A normal exit finishes the file.
4. **Not recorded:** training, benchmarks, and a local skirmish watched without a ship (it has no network stream).

## What the plan did not know

- The existing recorder could not be used as it is: its reader refuses anything over ten minutes and loads the whole file
  into memory, and the recorder compresses on the network thread and keeps passwords. It stays as the benchmark's format.
- The game password really is in the stream. Native keeps it in the mission parameters (`Allegiance/src/Igc/igc.h:1120`),
  which every mission definition carries (`Allegiance/src/Inc/Messages.h:294-304`, with fields for a server name and
  address). These fields are blanked.
- Native has no recorder, so nothing here is a parity rule.

## How it works

- **Recording.** The network thread only copies each delivery into a buffer. A background thread sorts, cleans, packs and
  writes. Any disk error ends the recording, never the match, and what was written stays playable.
- **What is kept.** Only server messages on a fixed list. A test compares the list with the messages the client reads, so
  a new message stays out until somebody decides about it. Nothing the client sends is recorded, so the account ticket and
  resume token never reach the file. Text is also searched for the password typed, the host, and IP or e-mail addresses.
- **Deleting.** An index beside the recordings lists the files this feature wrote. Only those are ever deleted. A renamed
  recording still counts; a file from a friend does not.
- **Playback.** The whole file is checked before it starts. No flight key reaches the game. While the pilot was docked the
  view is from outside, because the hangar was never sent.

The parts are listed in `GLOSSARY.md` section 4, and `docs/PORT_ADDITIONS.md` has three new rows.

## Cost

One match in the real window at 1280x720 with software OpenGL, a 5v5 skirmish, the recorder switched off and on every five
seconds, 100 seconds per arm and run:

| | mean frame | p95 | p99 | allocation |
|---|---|---|---|---|
| Run 1, off | 8.338 ms | 28.6 ms | 37.7 ms | 5.41 MB/s |
| Run 1, on | 8.327 ms | 29.1 ms | 39.0 ms | 5.39 MB/s |
| Run 2, off | 8.332 ms | 20.6 ms | 28.4 ms | 5.96 MB/s |
| Run 2, on | 8.327 ms | 20.5 ms | 27.8 ms | 5.96 MB/s |

The difference between on and off is smaller than the difference between the runs. The mean is held by the game's frame
pacing, so p95 and p99 say more. The network thread spends about 0.2 microseconds per delivery and allocates nothing.
A 5v5 match takes about 160 KB per minute. Larger battles were not measured.

## Checks

| Check | Result |
|---|---|
| Solution build (Release) | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 233 projects |
| New tests, 3 times alone | 31 of 31 passed, each time |
| Real window, real key and mouse events, 1920x1080 and 800x480, Classic and Modern | pass (`tools/ma039-recording-proof`) |
| `check-glossary-links.py`, `check-port-additions.py` | pass |
| Fast suite | one run, red: 5 failures and a host crash, all known; see below |

The tests cover: a whole match against bots with the same final state as the live client, and the next match on the same
connection; a connection lost in the middle; every refusal, 300 randomly damaged files and crafted ones; the size limit
with foreign files present; a full disk (simulated, and the kernel's own error from `/dev/full`); a search of the
unpacked file for password, ticket, token and addresses; and no recorder and no file when the option is off.

### The fast suite

18,293 cases passed, 5 failed, 7 were not executed, on a machine that other lanes kept busy (load 35 to 50). None of the
failures is in the new tests or in code this task changed, and all are in `docs/TEST_FLAKES.md`:

| Test | Alone |
|---|---|
| `P1091HudOverlapTests.Painted_mount_rows...`, 1920 Classic and Modern | known picture mismatch on this machine, same two hashes; not rerun |
| `FO1FlareOcclusionAsyncTests.Refresh_rate_is_kept_when_the_gpu_is_fast` | 3 of 3 |
| `P877MineDamageLiveTests.Chased_bot_wake_mine_damages_pursuer` | 5 of 6 |
| `P1031TreasureVisibilityTests.Dropped_part_treasure...` | 3 of 6 |

The `Allegiance.ClientCore.Tests` host also crashed, which left 382 cases without a result. The cause is the known
"not connected" exception in the session's keep-alive thread, set off by `BotFixRegressionTests.P1104c_Collection_cost...`.
That test crashes the host alone, on the unchanged base commit too. I ran the other 381 cases separately: all passed except
`ThreePeerSeededSessionTests.SeedThreePeers...`, a known one, which then passed 3 of 3.

The keep-alive crash is worth its own task: the thread has no guard against a connection that closes between the check and
the send, so in principle it can end a real client too. I did not change it here.

## What still needs a person

- **Sound.** This machine has no audio device. Playback should sound like the game at normal speed and be silent when
  paused or faster. Nobody has heard it.
- **A long online match.** All proofs are local 5v5 skirmishes of one to two minutes. A big battle on a real server should be
  recorded and watched once, also to see whether 500 MB is a sensible default.
- **How the own view feels.** The stream has 20 positions a second for the own ship. Between them it is predicted like every
  other ship; I judged still pictures, not motion.
- **VR.** The sign was not checked in a headset, and in the Classic zones it may not be visible.
- **800x480.** The playback bar covers the title of the result screen there; the bar itself names the result.
- The main menu itself has no mouse support on desktop, so the new line is reached with the keyboard, like the others.
