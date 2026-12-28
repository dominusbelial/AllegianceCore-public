# Does the smoother timeline help under delay and loss? (MA038)

## What a player or server owner gets

**Leave `visuals.remoteTimeline` off.** That is today's default, and nothing in the game changes with this work.

The option was meant to make other ships move more smoothly on a bad connection. Measured over the same flights, it does
the opposite in a fight with several ships:

- Other ships are drawn **further from where they really are**. At 60 ms delay the middle error goes from 4 m to 13 m.
- They **hop**. Without any loss, the largest move between two frames goes from 3 m to 24 m.
- You see them **turn later**. At 60 ms delay, 254 ms after the real turn and not 128 ms.

This held in every one of 12 flights and at every delay and loss tried, with one exception: with loss on TCP, the largest
hop was sometimes a little smaller with the option on (1 flight of 12 at 120 ms and 5 %, 1 at 200 ms and 1 %, 5 at 200 ms
and 5 %).

There is one case where the option does what it promises: **the ship you have as your target, on a line without loss**. It
then moves in smaller steps (1.5 m and not 2.4 m a frame) and stays closer to its true path. The price is about 65 ms more
delay before you see it turn. Whether that feels better is for pilots to say. Six pairs of clips are ready for that.

## The numbers

Six ships, 12 flights of 40 s, TCP (the game's default connection). Each cell is the middle flight, with the lowest and
highest flight in brackets. The delay is **one way**, server to player, so the ping is about twice as much. Up to 20 ms
of jitter comes on top.

| Delay, loss | Error, median m: off | on | Error, 95 % m: off | on | Largest step m: off | on | Turn seen late ms: off | on |
|---|---|---|---|---|---|---|---|---|
| 0 ms 0 % | 0.6 (0.6-0.6) | 9.3 (8.3-9.9) | 1.4 (1.3-1.4) | 23.2 (21.3-24.9) | 3.4 (3.2-3.7) | 23.5 (18.0-30.1) | 71 (36-109) | 195 (180-234) |
| 0 ms 1 % | 0.6 (0.6-0.7) | 10.2 (8.9-10.8) | 1.5 (1.4-1.5) | 24.5 (22.9-27.5) | 15.1 (10.4-19.9) | 25.3 (22.9-32.7) | 73 (41-114) | 224 (196-275) |
| 0 ms 5 % | 0.7 (0.7-0.8) | 14.1 (12.4-15.6) | 5.2 (3.8-7.2) | 31.3 (29.7-34.9) | 20.9 (17.6-29.9) | 36.6 (32.2-42.5) | 88 (42-169) | 314 (265-358) |
| 60 ms 0 % | 4.0 (3.9-4.2) | 13.0 (11.6-13.9) | 6.0 (5.7-6.3) | 27.6 (25.1-29.7) | 3.3 (3.0-3.5) | 23.8 (17.4-29.8) | 128 (101-163) | 254 (240-293) |
| 60 ms 1 % | 4.1 (4.0-4.2) | 14.1 (12.6-15.0) | 6.2 (6.0-6.4) | 29.9 (28.1-32.1) | 16.0 (14.5-20.3) | 27.1 (22.4-30.9) | 133 (96-170) | 283 (251-318) |
| 60 ms 5 % | 4.2 (4.1-4.4) | 18.0 (15.9-20.2) | 9.4 (6.9-11.3) | 36.5 (34.2-39.4) | 19.8 (16.7-31.8) | 35.3 (28.1-43.4) | 144 (115-215) | 369 (325-443) |
| 120 ms 0 % | 7.5 (7.3-7.9) | 16.4 (14.8-17.6) | 10.9 (10.5-11.3) | 31.9 (29.2-34.2) | 3.2 (3.0-3.6) | 21.9 (17.6-29.5) | 189 (156-221) | 313 (302-352) |
| 120 ms 1 % | 7.6 (7.4-7.9) | 18.6 (16.2-20.1) | 11.2 (10.8-11.6) | 37.4 (33.8-39.9) | 20.2 (15.5-23.8) | 31.1 (28.1-38.8) | 194 (169-230) | 373 (316-407) |
| 120 ms 5 % | 7.9 (7.6-8.3) | 22.7 (20.9-25.5) | 17.6 (12.7-26.9) | 43.0 (38.6-46.2) | 27.2 (24.5-80.8) | 40.7 (33.0-68.8) | 260 (196-314) | 506 (463-553) |
| 200 ms 0 % | 12.2 (11.7-12.7) | 20.7 (19.6-22.3) | 17.5 (16.9-18.1) | 37.7 (34.3-40.8) | 3.2 (3.0-3.6) | 22.3 (17.3-28.8) | 265 (239-314) | 393 (376-429) |
| 200 ms 1 % | 12.2 (11.8-12.7) | 22.1 (20.7-24.1) | 18.0 (17.0-19.4) | 43.9 (40.1-48.3) | 29.3 (17.5-56.4) | 37.1 (31.3-56.4) | 282 (268-336) | 475 (413-540) |
| 200 ms 5 % | 13.0 (12.7-13.9) | 26.0 (24.8-28.4) | 35.4 (19.5-59.1) | 50.7 (47.0-59.9) | 46.7 (38.5-127.7) | 45.6 (37.7-127.7) | 434 (281-624) | 690 (576-723) |

- **Error**: how far the drawn ship is from where the server has it at that moment.
- **Largest step**: the longest way a ship moved from one frame to the next. A fighter at full speed moves 2 m a frame.
- **Turn seen late**: how much later than on the server the nose has swung by 10 degrees. 545 turns.

The same at 60 ms without loss, by ship and by size of the fight:

| | Error, middle m: off | on | Largest step m: off | on | Turn late ms: off | on |
|---|---|---|---|---|---|---|
| Your target, 6 ships | 3.7 | 6.9 | 2.4 | 1.5 | 82 | 146 |
| The other ships, 6 ships | 4.2 | 14.6 | 3.3 | 23.8 | 141 | 288 |
| All, 2 ships (6 flights) | 3.9 | 7.4 | 2.8 | 1.6 | 86 | 143 |
| All, 16 ships (4 flights) | 4.1 | 17.4 | 3.9 | 31.9 | 199 | 366 |

On UDP the picture is the same, and loss hardly matters: at 60 ms and 5 % loss the middle error is 4.1 m off and 13.0 m
on. On TCP a lost packet holds up everything behind it.

All settings, UDP, every flight and more measures are in `docs/reports/MA038_assets/numbers/`.

## Why it hops

The server does not send every ship equally often. As native does, each tick a player gets the target and two more ships
in full (`src/Allegiance.Server/Server.RankedPose.cs`; native `Allegiance/src/FedSrv/FedSrv.CPP:3860-3955`, `4141-4146`).
So the target comes every 50 ms, but the others come unevenly: with six ships usually after 200 ms and sometimes after
300 ms, with ten ships up to 500 ms.

The timeline waits as long as the *average* gap plus a margin. When a longer gap comes, it runs out of history and hands
over to the old method, which draws the ship much further ahead. Then it hands back. Each change is a hop. With six ships
that is 13 % of all frames, without any loss; with sixteen ships 21 %.

## The recommendation

1. **Keep the flag off.** The numbers are clear for fights with several ships, and pilots cannot overrule hops of 24 m.
2. **Only the pilots can decide** whether the calmer target is worth its extra delay. If they say yes, the option should
   be used for the target alone, or wait for the longest gap and not the average one. Both are new work.
3. **A better next step may be something else.** See "not like native" below.

## Found on the way (nothing of this was changed)

- **The option stops working after the first session.** Only the start of the game and the options page set it
  (`src/Allegiance.ClientCore.Game/Game1.cs:1781`, `Game1.BenchmarkSharing.cs:79`). When the client replaces its session
  (`Game1.Session.cs:1267`, also after a quick-play cancel and in a recording), `WireSession` does not pass it on, and
  ships are drawn the old way although the option says on. A pilot who tries it live after joining a second game compares
  nothing. This needs a fix before any live trial.
- **The default is not like native in one point.** Native flies the last update forward from the moment the *server* sent
  it: it maps the server's time to its own clock, half the round trip included (`Allegiance/src/Igc/shipIGC.cpp:3104-3137`,
  `Allegiance/src/clintlib/appmsg.cpp:405-429`). This port starts at the moment the update *arrived*, so every ship is
  late by the whole delay. `docs/reports/REMOTE_TIMELINE_P985.md` calls the port's method native's own path; in this point
  it is not. As a reference I measured the port's method with a perfect clock: the middle error at 60 ms falls from 4.0 m
  to 0.3 m. A real clock would do a little worse, and turns are not seen any sooner. The columns `nativeClock` in the CSV
  have it. I recommend looking at this before any more work on the timeline.
- P985's own test sent every ship evenly ten times a second, so it could not show the hops.

## Choices made

- **The real parts:** the real server runs the flight, and a real client joins it over a connection inside the process.
  What the server sent is kept once and then played through every setting, with the option off and on, into the client's
  own world code. So both ways get the same seed, flight and packets.
- **The line is emulated in simulated time**, with the link of MA041 (`tools/ma041-movement-proof/MovementLab.cs`). Nothing
  on the machine is changed and no `tc` is used. On TCP a lost packet is sent again after 200 ms or three delays,
  whichever is longer, and everything behind it waits. That is a model and not the kernel's TCP; the numbers with loss
  depend on it. For UDP the link follows `src/Allegiance.Core/Transport/UdpTransport.cs`: lost poses stay lost and
  overtaken ones are dropped.
- **Only what the game would draw is counted.** Ships out of scanner range are left out (9 % of the frames, the same for
  both ways).
- **Checked against the game itself:** the clips come from the real client. In 23,040 drawn positions the client and the
  measurement are 0.0005 m apart in the middle. Five differ by more than 5 cm, by 5.6 m at most; I take them for frames in
  which a rounding of 1 ms decides whether the timeline or its fallback draws, but did not trace each one.
- **The pilots of the flight are simple:** Advanced Fighters at full speed, one straight line after another, no shooting
  and no afterburner. The watching ship stands still, so its own movement is not in the numbers.

## Run it

From the repository root, after `dotnet build tools/ma038-delay-comparison`:

```
tools/ma038-delay-comparison/bin/Debug/net10.0/ma038-delay-comparison compare
```

It takes about a minute, writes `runs.csv`, `summary.csv` and the tables, and prints the short table. `--ships`,
`--flights`, `--seconds` and `--jitter` change the test. `cadence` prints how often the server sends each ship.

## The blind comparison

`docs/reports/MA038_assets/blind/` has six pairs of clips of 8 s, 1280x720 at 60 frames a second, with instructions
(`README.md`) and a rating sheet (`RATING.csv`). Three pairs show two ships and three show six, at 60, 120 and 200 ms.
Clip A and clip B are the same flight. Which one has the option on is only in `key/KEY.csv`; half of the pairs have it in
A, in random order. The clips are pictures of the real game window. No preference is claimed here: nobody has rated them.

`ma038-delay-comparison clips <dir> --ffmpeg <program with VP9>` makes a new set, with a new key.

I looked at pictures of the clips at 1920x1080 and 1280x720 in the Classic HUD and at 1024x600 in the Modern HUD
(`still-1024x600-modern.jpg`), with software rendering. I did not watch them as moving pictures.

## Gate

| Step | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| All 256 projects under `tools/` | 0 warnings, 0 errors. Built as one solution and not with `tools/build-tools.sh`, which takes them one by one: I stopped that after about ten |
| New tests (4), three times alone | 4 of 4 each time |
| One Fast suite | 19,663 cases, 6 failed, 9 not run |
| Glossary links, port additions | pass |
| `scripts/publish-guard.sh` | not run: it reads commits, and there are none. I searched the new files for home paths, addresses and e-mails by hand; the only hit is the loopback address in the tool |

The six failures: two are the known picture mismatch of `P1091HudOverlapTests` on this machine. Three others are in
`docs/TEST_FLAKES.md` already and pass 3 of 3 alone. One is new there,
`P974SessionOwnershipTests.Explicit_connect_drains_late_reconnect_before_publishing_a_replacement`; it passes 3 of 3 alone
and tests code this work does not touch.

Changed besides the new files: `tools/ma041-movement-proof/MovementLab.cs` can take a hull for a pilot (MA041 itself behaves
as before), `src/Allegiance.Server/Properties/AssemblyInfo.cs` lets the new tool see the server's insides, the test project
compiles the lab, and `GLOSSARY.md`, `docs/PORT_ADDITIONS.md` and `docs/TEST_FLAKES.md` have their entries. No game rule,
network code or default changed.

## What still needs a person

- **Three pilots** for the blind clips, and somebody who sends them out **without the folder `key`**.
- After that, the final word on the flag. Until then it stays off.
- A decision whether to fix the option that gets lost, and whether to give the default native's clock.
- Real lines: nobody has flown this over the internet. The delays here are emulated.
