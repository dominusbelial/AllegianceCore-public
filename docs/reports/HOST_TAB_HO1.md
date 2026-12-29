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
