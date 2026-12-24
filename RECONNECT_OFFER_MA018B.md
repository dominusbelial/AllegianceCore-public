# The server says how long it holds a lost player's ship (MA-018B)

## What a player sees now

It depends on one server setting, `reconnect.enabled` (default **off**), and its length `reconnect.graceSeconds`
(default 5).

| Server | When the connection drops, desktop | Browser page |
| --- | --- | --- |
| Setting **off** (default) | The usual connection-lost screen at once, as before | **New:** says at once "Connection lost. This server does not hold your ship.", with Join again and Server list. Before, it tried for five seconds for nothing |
| Setting **on** | **New:** the MA-018 panel "Connection lost, reconnecting" with the server's own time, for example "19 seconds left", and the game tries to get back in | The same panel, now with the server's time instead of always five seconds |
| Older C# server or the Rust server, whatever its setting | As with "off": they do not say that they hold a ship | As with "off". **This is a loss** where such a server has the setting on: the page used to get back in there |

Nobody has to set anything on their own computer. Lessons, skirmish, a game hosted on this computer, benchmarks and
bots do not use the offer. `ALLEGIANCE_RECONNECT_GRACE_SECONDS` still wins over the server's number on desktop, for tests.

If the time shown reaches zero, the panel says "The time may be up. Still trying." The reason is under "Seconds left".

## Decision needed: one red test

**Decided at the merge (2026-12-24): the number stays 1, only the new sum was taken.** A 655 s match recorded before this change still opens in full.

`MA039BRecordedLayoutTests` guards the match recordings on players' computers. It fails now, because the logon answer
has a new optional field. I did not change its value, as the brief asks.

- **Its instructions say** to raise the message's number when a field is added. Every recording holds a logon answer, so
  the game would then **refuse every recording made before this change**.
- **I recommend keeping the number at 1** and only taking the new sum. Old recordings are read exactly as before: with
  the new field left out of the sum, the test gives the old value. Older games ignore the 12 bytes in new recordings.
- **If you agree**, line 3 of `tests/Allegiance.ClientCore.Tests/Fixtures/recordings/message-layouts.txt` becomes
  `2 LogonAck 1 DAC1C332B6F260F2`. That is the whole change.

## The field

The answer to the logon (`LOGONACK`) can end with 12 more bytes: the tag `MA18`, a length, and the time in milliseconds
(`src/Allegiance.Core/Wire/LogonAck.cs:46`). The server adds them only if the setting is on, the client sent a token,
and the match lets this player in (not over, right password). Zero, or more than the 300 seconds a server accepts as
its setting, counts as no offer.

- **Default setting:** the answer is byte for byte the same as before.
- **Old client, new server:** older clients never look behind the name in this message. The original does the same: it
  finds the name by its offset (`Allegiance/src/clintlib/appmsg.cpp:34-67`).
- **New client, old server:** no block means no offer.

## The secret token

Every ordinary online join now sends the token, because the client does not know the answer yet.

| Who receives it | What happens to it |
| --- | --- |
| The original server | Ignored. It reads the logon by offsets and steps over the rest by the message length (`Allegiance/src/FedSrv/FedSrv.CPP:5805-5823`, `Allegiance/src/_Utility/Messages.cpp:947-960`). The original's own `dwCookie` is not used for it |
| C# server, setting off | Kept in memory, never used or logged |
| C# server, setting on | Used to give the seat back. One log line, for a wrong token, printed the sender's token in full. **Fixed:** it now prints a short tag. Older servers still print it |
| Rust server | Read and kept; I found no place that logs it |
| Match recordings | Hold only messages from the server, so no token |
| The server's diagnostic journal (off by default) | Stores raw incoming messages, so the token is in there, like the game password already is. I did not check whether anything removes it |

## Seconds left

The time now counts from the moment the line dropped, not from when the game noticed. How far off it can be:

| Situation | Error |
| --- | --- |
| Flying | A fraction of a second: the server normally sends all the time |
| Docked or choosing a side, line closed cleanly | About none |
| Docked, line goes silent and stays silent | Up to 6 seconds too few (the client asks for a sign of life every 6 seconds) |
| Docked, line goes silent and then closes before a question went unanswered | Up to about 7 seconds too many |

These numbers follow from the code and its intervals. The tests check the calculation in all these cases, but only one
runs against a real server: two seconds of silence, then a close.

**A silent line, such as a pulled cable, is different.** The game notices only after 30 to 36 seconds and the server
after about 30. So with 5 or 20 seconds the player sees "The time may be up" straight away. The ship may still be
there, because the server starts its own count when *it* notices. That is why the tries last the full offered time
from when the game noticed.

## Recorded joins that change

**With the default setting: none.** I compared with an untouched copy of the starting commit, and the recorded traffic
was identical. With the setting on and a token sent, these change by exactly the 12 new bytes per answer. **New values
were taken at the merge, after RM1's:**

| Recording | Change |
| --- | --- |
| `MA042RecordedTrafficTests` | two answers: 32 to 44 and 45 to 57 bytes |
| `P1168bReturnPinTests`, "grace" | 579,251 to 579,323 bytes (six answers) |
| same, "no defections" | 491,488 to 491,560 |
| same, "humans vs ai" | 491,580 to 491,652 |

**These tests were already red.** Seven byte comparisons fail on the untouched starting commit too:
`P1189ModeOffPinTests` (2), `P1168bReturnPinTests` (4) and `MA042RecordedTrafficTests` (1). The likely cause is RM1
(`88bb7d055`, the server names the right map); I did not verify that. Whoever takes new values for RM1 will take the
changes above with them.

## The Rust server

Not touched. It sends no offer, so new clients treat a lost connection there as final even if its own setting is on.
Comparisons between the two servers will now differ in the logon answer when the setting is on and a token is sent. In
`tools/rs-resume-oracle` that should be `timely-rejoin-tcp`, `timely-rejoin-ws`, `logoff-during-grace`, `wrong-account`
and `wrong-token`; probably also runs of `rs-process-oracle` and `rs-integration-oracle`. I read this in the code and did
not run them: there is no Rust compiler here.

## Pictures

From the real game window (software graphics) against a real C# server set to 20 seconds, with no client setting. Left:
the line was cut. Right: the line was silent for 21 seconds first. I looked at all six; the text fits.

| | 1920x1080 | 800x480 |
| --- | --- | --- |
| Classic | [sheet](docs/reports/MA018B_assets/offer_classic_1920x1080.jpg) | [sheet](docs/reports/MA018B_assets/offer_classic_800x480.jpg) |
| Modern | [sheet](docs/reports/MA018B_assets/offer_modern_1920x1080.jpg) | [sheet](docs/reports/MA018B_assets/offer_modern_800x480.jpg) |
| Jet | [sheet](docs/reports/MA018B_assets/offer_jet_1920x1080.jpg) | [sheet](docs/reports/MA018B_assets/offer_jet_800x480.jpg) |

## Gate

| Check | Result |
| --- | --- |
| Full build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | 275 of 276 projects built. The other was this task's own picture tool; fixed and built alone, 0 warnings, 0 errors. The whole script was not run again |
| New and extended tests, alone | 62 of 62, three times (21 message and server, 19 real client and server, 22 screen) |
| Fast suite | one run, 20,744 tests, **10 failed**: the recording guard above (this task's own, waits for your decision), the seven byte comparisons that were already red, and the two known P1091 picture mismatches with the values in `docs/TEST_FLAKES.md`. 37 tests were over the time limit, none of them added by this task |
| Glossary links, port additions, home paths | checks pass. `scripts/publish-guard.sh` reads only commits, so it was not run; I searched the changed text for home paths, addresses and emails by hand and found none |

The tests cover: offered and not offered, wrong password, old client with new server, new client with an old answer,
servers that hold 5 and 20 seconds, the panel in Classic and Modern, and no token from local games.

## What still needs a person

1. **Open the browser page.** It builds, but there is no browser here and its reconnect code has no test of its own.
2. **Try a real network fault**, such as a pulled cable. The silence was only simulated here.
3. **MA-017** (does holding the ship work well in play?) is still open. Nothing here turns the setting on.
4. **The Rust server** needs the same field before its players get this.
5. **The plan is out of date:** `docs/plans/MODERN_ALLEGIANCE_PLAN.md:145` still says the browser always tries and
   desktop only on request. I left it as it is.
