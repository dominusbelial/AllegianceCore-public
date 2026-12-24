# Lost connection: say so, try again, say how it ended (MA-018)

## What a player sees

Your connection drops in the middle of a fight. The picture freezes and goes dark, and a panel says **"Connection
lost, reconnecting"** with the seconds left. The game tries to get back in by itself. You can stop it with Esc, the
button, or Back on a gamepad. Nothing you press reaches the game, and keys you were holding do not fire when it returns.

Then one of these happens:

| Ending | What it says | What you can do |
| --- | --- | --- |
| Back in the same ship | "The connection is back and you are in the same ship." (4 seconds, over the running game) | keep flying |
| Back, ship gone | "The server no longer has your ship. Choose a side to launch in a new one." | Choose a side, Server list |
| Match over | "The match ended while you were away. ..." | Join again, Server list |
| Seat taken | "The server says a player with your name is already in the match. ..." | same |
| Server restarted | "The match you were in is gone. ..." | same |
| Wrong password | "The server did not accept the game password. Join again and type the new one." | same |
| Too late | "The time to come back has run out. ..." | same |
| Server does not answer | "It may have stopped, or your network may be down. ..." | same |
| Any other refusal | "It said: (the server's reason). ..." | same |
| You stopped it | "You stopped reconnecting. Join again, or pick another server." | same |

If you were not in a ship when the line dropped, the first line just says "The connection is back."

**Ordinary desktop players do not see this yet.** It needs the decision below. Until then their screen after a lost
connection is the same as before.

## Decision needed: the server never says that it offers a grace time

The brief says desktop should try "if the server says it offers a grace time". No server does: it is not in the logon
answer, the server search or the lobby list. The plan assumes otherwise. The brief also says to stop before adding a
message, so I added none.

- **Today:** desktop tries only when `ALLEGIANCE_RECONNECT_GRACE_SECONDS` is set, as before this change.
- **Proposal:** an optional extra field at the end of the logon answer with the grace time, sent only when
  `reconnect.enabled` is on. Servers with the default setting would send exactly the same bytes as now. The client
  must also send its resume token at the first logon, before it knows the answer. The Rust server needs the same change.
- **In the client** only `OfferedReconnectSeconds` in `Game1.Reconnect.cs` would have to read it.

## What existed before

| Question | Answer |
| --- | --- |
| What does the server keep, how long? | Ship and seat, 5 seconds, **off by default** (`reconnect.enabled`, `reconnect.graceSeconds`; `Server.ReconnectGrace.cs`). Counted in game time. |
| What must the client send? | A logon with the same name, the same match and the same secret token (`LOGONREQ.ResumeToken`). The answer is "Welcome back" with the same ship number. |
| Browser client | Already retried after every loss, always for 5 seconds, whatever the server offers. It said little about it. |
| Desktop client | Only with the environment variable above, without any message. |
| Ship meanwhile | Stays in its sector and coasts with neutral controls. It can be shot and destroyed. A docked player or turret gunner keeps the place. |
| Pod | A pod is a ship like any other here, so it is held the same way (read in the code, not tested separately). |
| Money | Not paid out again on return. |
| Wing and command | The ship keeps its wing; a side leader stays leader. |
| Players still choosing a side | Not held. |
| Time runs out, or the match ends | The seat is removed as in the original. |
| The original game | **No reconnect.** A lost line removes the player at once (`Allegiance/src/FedSrv/FedSrv.CPP:4549-4566`, `Allegiance/src/FedSrv/fsship.cpp:58-68`); the client ends the session with a message (`Allegiance/src/clintlib/clintlib.cpp:2063-2068`). |

## Choices

- **The world stays until the server lets the player in.** Before, it was emptied at once. Until then the client sends
  only the logon. Bots keep the old behaviour.
- **Tries** wait 250 ms, then 500 ms, then 1 second. If the line drops again within 10 seconds of a return, the first
  try waits 1 second, so a server that accepts and drops is not flooded.
- **Some refusals are final at once** (wrong password, match over). "Name in use" is tried again, because the server
  may not have noticed the old line is dead.
- **Enter does not stop the attempt.** Someone typing chat would lose the ship.
- **A restarted server** is recognised by its clock, which then shows an earlier time than before the loss.
- **"Ship gone" does not say why.** A destroyed ship and a new match in the gap look the same to the client.
- **Lessons, skirmish, a game hosted on this computer and benchmarks** never arm it.
- **Screen reader:** the browser page speaks the message once, without the counting seconds. Desktop has no screen
  reader support at all, so there the text only goes to the log. Voice captions are cleared when the panel opens.

### One server fix

With the grace on, the server also held the seat of a **kicked** player, so the client could have come straight back.
Now only a dead line is held (`Server.Lifecycle.cs`). With the default setting nothing changes. The Rust server has the
same gap (`src/Allegiance.Server.Rust/src/session/resume/engine.rs:300`). I did not change it: there is no Rust compiler
on this machine to test it. Until it is fixed the two servers differ here when the grace is on.

## Pictures

From the real game window against a real server in the same process, with the line really cut
(`tools/ma018-reconnect-proof`). Each sheet: waiting, same ship, ship gone, server does not answer. I looked at all of
them; text and buttons fit at both sizes.

| | 1920x1080 | 800x480 |
| --- | --- | --- |
| Classic | [sheet](docs/reports/MA018_assets/sheet_classic_1920x1080.jpg) | [sheet](docs/reports/MA018_assets/sheet_classic_800x480.jpg) |
| Modern | [sheet](docs/reports/MA018_assets/sheet_modern_1920x1080.jpg) | [sheet](docs/reports/MA018_assets/sheet_modern_800x480.jpg) |
| Jet | [sheet](docs/reports/MA018_assets/sheet_jet_1920x1080.jpg) | [sheet](docs/reports/MA018_assets/sheet_jet_800x480.jpg) |

The 1920x1080 sheets are shown at half size.

## Gate

| Check | Result |
| --- | --- |
| Full build | 0 warnings, 0 errors |
| All tool projects | built, 0 warnings, 0 errors. The first 78 with `tools/build-tools.sh`; I stopped it because it was very slow on the busy machine and built the other 189 together in one temporary solution |
| `MA018ReconnectTests` (real server and client, line cut on loopback) | 12 of 12, three times |
| `MA018ReconnectScreenTests` (Classic and Modern; scripted server) | 7 of 7, three times |
| Older reconnect tests | passed |
| Fast suite | one run, 20,460 tests, 4 failed. Two are the known P1091 picture mismatch (same values as in `docs/TEST_FLAKES.md`). **Two were mine and showed a real bug**: a key held while the world was loading again could reach the game. Fixed, and the test now always goes through that moment; 7 of 7, three times. I did not run the whole suite again after this fix. 68 tests ran over the time limit on the busy machine, none of them from this task |
| Training lessons | reduced: no training code changed, and a full pass takes over four hours. All training tests that need no window passed, including lessons 2, 3 and 4 played to the end. Lesson 2 also passed in a real window (Classic). The other long window lessons were not run. An earlier run that I stopped had one failure outside this task, in a P918 test; it passes alone three times and is in the ledger |
| Glossary, port additions, parity table | checks pass |

The tests cover: same ship, ship destroyed, too late, server gone, match over, wrong password, server restarted, seat
taken, stopped by the player, kicked, and a server without an offer.

## What still needs a person

1. **Decide on the new field** above. Without it desktop players do not get this.
2. **MA-017** (does the grace itself work well?) is still open, and the plan puts it before this task.
3. Try it with a **real network fault**, such as a pulled cable. Then the line goes silent instead of closing, and the
   message appears only when the client notices. The tests close the line.
4. **Look at the browser page** and listen to it with a screen reader. It builds, but I did not open it.
5. **VR headset:** not tested. There the frozen picture is not shown behind the panel.
6. **The Rust server** needs the kick fix.
