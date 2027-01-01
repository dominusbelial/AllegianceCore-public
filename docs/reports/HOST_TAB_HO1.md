# HO1 — hosting from the start window and without a window

For 1.0.2. A player can host a game for friends from the start window, with or without playing in it, and the same
program can do it over ssh with no screen.

## Plan

### What existed

| Part | Where |
| --- | --- |
| A server inside the game, with bots, for the home network or over a lobby | `src/Allegiance.SinglePlayer/SkirmishHost.cs`, `SkirmishHost.Lan.cs`, `InternetHostPublisher.cs` |
| The two menu entries "Host LAN game" and "Host internet game" | `HostLanScreenModel.cs`, `src/Allegiance.ClientCore.Game/Game1.HostLan.cs` |
| The rules for a hosted game (port, name, password, no cheats) | `SkirmishOptions.CreateConfig` |
| The next match after a result, by itself | `AutoNextMatch` in the server |

### What was missing

- A way to host without a pilot on this computer: the options refused it.
- Anything to look at while hosting: who is there, the addresses, the load.
- A start without a window, graphics and sound.
- Sizes above Medium, and measurements behind any size.
- Remembered choices.

### What the internet path can and cannot do

It lists the game on a lobby the player names, finds this computer's outside address with that lobby's help, and
opens a direct UDP connection between the two home routers.

- It needs a lobby that allows games of players, over https. There is no built-in lobby and none is contacted unasked.
- There is no relay. Where both routers change the port for every connection, a direct connection is impossible; the
  friend is told so. The way out is a forwarded port or a private network such as Tailscale.
- It was only ever tested with simulated routers. **Two different home networks have not been tried.**

## What was built

**One set of choices.** `HostSetup` (`src/Allegiance.SinglePlayer/HostSetup.cs:9`) holds the choices and how each one
changes. The two menu entries (`HostLanScreenModel.cs`), the Host page (`src/Allegiance.ClientCore.Game/Game1.StartHost.cs:10`)
and `--serve` (`src/Allegiance.SinglePlayer/ServeCommand.cs:12`) all use it, and the rules stay in
`SkirmishOptions.CreateConfig`. The last choices are kept in `player.json:Host`, never the password.

**A game without a pilot here.** `SkirmishOptions.HostOnly` gives the server exactly the same configuration as a hosted
game with a pilot (tested byte for byte); only the bots differ, they fill both sides. `HostedGame.cs` starts it, looks
once a second and ends it. `Server.DescribeHostedMatch` (`src/Allegiance.Server/Server.LanHost.cs`) says who is there.

**The Host page.** Two choices for who can join, the game, the battle, "Host and play" and "Only host". While a game is
hosted the page shows addresses, players, match time, load and the listing. Stop asks when people are there; closing the
window always asks.

**`--serve`.** Before any window, graphics or sound is touched (`src/Allegiance.ClientCore.MonoGame/Program.cs`).

### After a result

The next match starts by itself, as on an ordinary server. Friends who come back after a break find a running game, and
nobody has to sit at the host's computer. "After a match: Stop" is there for a
single match, in both ways to host: with "Only host" the host ends after the result; with "Host and play" everybody stays
connected and nothing more starts (`liveSettings.autoNextMatch.singleMatch`).

## What a guest may do in a hosted game

Compared with an ordinary server, a guest gets nothing more:

- No cheats: unlocked tech, admin commands and the test tools are off for every hosted game (`SkirmishOptions.CreateConfig`).
  A test sends "timescale" and "money" from a guest and checks that nothing changes (`P901LanHostTests.cs`).
- Admin rights without a secret belong to connections from the host's own computer only (`src/Allegiance.Server/Server.Privileges.cs:11`).
  Secrets in the host's environment are not handed to the bots.
- Wrong passwords: 3 for a connection, then it is closed; 5 in a minute from an address, then growing pauses
  (`src/Allegiance.Server/CredentialGuessGuard.cs`). On by default.
- 64 connections for an address. The bots of a larger game all come from this computer's own address, so that one address
  has a limit of its own (`transport.maxConnectionsLoopback`); no other address gets more.
- The password keeps strangers out. It does not encrypt anything; it crosses the network as in every other game.
- A name is not proof of who somebody is. The host's list counts only this computer's own connections as bots, so a guest
  who uses a bot's name is still shown as a person.

## Sizes: what was measured

On a virtual machine of a Ryzen 9 9955HX, release build, only host, bots at Normal. "Step" is the server's work for one
of its 20 steps a second; it may take 50 ms. Processor and memory are the server and the bots together.

A match of 24 minutes without people, on few whole processor cores of their own, the three at the same time:

| Size | Cores | Step, mean | Step, 95 of 100 seconds below | Longest step | Processor, mean | Memory, most |
| --- | --- | --- | --- | --- | --- | --- |
| Medium 15v15 | 2 | 1.3 to 1.6 ms | 2.3 ms | 21 ms | 8 % | 0.6 GB |
| Large 30v30 | 2 | 1.7 to 2.1 ms | 3.3 ms | 14 ms | 11 % | 0.7 GB |
| Epic 60v60 | 4 | 2.8 to 4.1 ms | 5.7 ms | 21 ms | 13 % | 1.2 GB |

The first five minutes with two guests, one over UDP and one over TCP, on 8 threads:

| Size | Step, mean | Longest step | Memory, most | Upload to both, mean | Most in one second |
| --- | --- | --- | --- | --- | --- |
| Small 5v5 | 0.9 ms | 18 ms | 0.4 GB | 26 KB/s | 79 KB/s |
| Medium | 1.2 ms | 17 ms | 0.5 GB | 28 KB/s | 96 KB/s |
| Large | 2.0 ms | 30 ms | 0.6 GB | 29 KB/s | 104 KB/s |
| Epic | 2.3 ms | 15 ms | 0.9 GB | 31 KB/s | 137 KB/s |

The game was never slowed down. So Large and Epic are offered; `HostAdvice.cs` warns on a computer with fewer
processors or less memory than was tried, and forbids nothing. Grand (200v200) is not offered: it was not measured here.

What these numbers do not say: these cores are fast, an old computer needs more; "Host and play" also has to draw the
game on the same computer, and that was not measured; big battles late in a match, with many people, were not measured.

### Two computers in one network

The server ran on one virtual machine, two guest programs on another; both machines are guests of one physical host. The
guests found the game with discovery, one played over UDP and one over TCP, and they stayed for four and a half minutes
of a match that was already 30 minutes old:

| Size | Step, mean | Longest step | Upload to both, mean | Most in one second |
| --- | --- | --- | --- | --- |
| Medium | 1.3 ms | 8 ms | 38 KB/s | 214 KB/s |
| Epic | 2.8 ms | 24 ms | 43 KB/s | 263 KB/s |

So a guest costs about 20 KB/s of upload on average, with short peaks above that. Both guests got the goodbye at the stop.

## Checked

- `--serve` on Linux without a display: ready in about 5 s (Small) to 14 s (Large); no graphics or sound library is
  loaded; Ctrl+C to the whole terminal group, TERM and HUP each end it in under half a second with code 0 and no process left.
- Exit codes tried for real: 2 wrong option, 3 port taken, 4 no artwork, 5 lobby silent, 5 lobby that refuses.
- A real lobby program on the same machine: listed as a game of a player, gone from the list after the stop.
- The Host page by keys and pointer, a real game from "Only host" and one from "Host and play": `tools/la1-start-proof host-check`
  (`Host.cs`), run by `LA1StartWindowTests.Both_ways_to_host_work_in_the_real_client`; three passes in a row. Pictures: `tools/la1-start-proof host`.
- `tests/Allegiance.ClientCore.Tests/HO1HostTests.cs`, and in `P901LanHostTests.cs` a host without a pilot: a guest joins,
  the match ends, the next one starts, the stop reaches the guest, all ports are free again.

### Gate

- Solution and all 307 tool projects build with 0 warnings. The HO1, P901 and LA1 tests passed three times in a row.
- One run of the fast tier: 23025 tests, 8 failures. One was caused by this work (`P944JoinLinkUiTests`: the place of
  `--serve` in `Program.cs`), is repaired and passes. Five (`P1091HudOverlapTests` twice, `P1098SkyTests` three times)
  fail the same way without this work on that machine. Two need what the machine lacks: `node`, and a git checkout.
  The full tier was not run again after the repair.
- The same run also failed on time: `The_start_window_works_in_the_real_client` is longer than the fast tier allows. It was
  so before this work (91 s without it, 92 s with it, on one machine). The hosting part with real games is a test of its own
  in the Live tier, so that it does not add to that.

## Not verified

- **Two different home networks.** The internet path was tried against a lobby on the same machine only.
- Windows: the console, Ctrl+C there, and the firewall question. Nothing was run on Windows or macOS.
- A start through the released package's scripts; the tests ran a build from source.
- A real window on a desktop: the pictures come from a hidden one. The question at closing was tested at the place where
  the game decides about closing, not by a click on a window's cross.
- "Host and play" under load, computers slower than the one above, and a long match with many people.

## Choices for the owner

1. **After a match** (decided 2026-12-29): the next one starts by itself, and "Stop" plays one match only.
2. **Largest size**: Epic (60 against 60). Grand would need its own measurements first.
3. **Lobby address**: the page starts with the address saved for Play Online, if there is one. An address typed on the Host
   page does not change the saved one. There is no built-in lobby.
4. **Password**: never remembered, so it is typed again each time. `--serve` can read it from a file.
5. **Before 1.0.2**: somebody has to try the internet path between two homes, and the program on Windows.
