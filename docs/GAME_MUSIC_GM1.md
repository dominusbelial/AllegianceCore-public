# GM1: the port's own music

The original game has no music files: its sound list names a flight and a station track, but both are empty
([MUSIC_SYSTEM_P304.md](MUSIC_SYSTEM_P304.md)). GM1 gives the main menu and the offline skirmish four tracks of the port's own.

| File | Where it plays |
| --- | --- |
| `menu.ogg` | main menu, server list, and while a skirmish is being prepared |
| `hangar.ogg` | docked, on the ready screen and after a match, in an offline skirmish |
| `patrol.ogg` | in flight in an offline skirmish, and while watching one |
| `battle.ogg` | the same, with an enemy ship on the radar nearer than 2,500 m; it stays 12 seconds after the last one |

Online matches have the same music when the player turns on **Music in Online Matches** (Options, Sound; `onlineMusic` in
`player.json`). It is off by default, and the switch for all music goes before it. Training, the benchmark and recordings have no
music. The four files come with the desktop game
(`Content/Music`, 9.5 MB, MIT like the rest). To use your own, put them in a `music` folder beside `player.json`: if it has any
of the four, the game reads only that folder. `ALLEGIANCE_MUSIC_PATH` names another folder and wins over both. A missing file is
silent.

Patrol and battle must be equally long and fit each other: they start together and run together, and the game fades between
them (1.5 seconds into a battle, 5 seconds out of it). Each file is one loop, so it has to end where it begins.

The switch (**J**, or Options, Sound) and the level (**Ctrl +** and **Ctrl -**) are the ones that were there. New: both are
remembered in `player.json` as `music` and `musicLevel`, and music is on until the player turns it off. The music volume of
the Sound page applies on top. Four tracks of two minutes take about 85 MB of memory.

Not in the browser version, which has no sound mixer.
