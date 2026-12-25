# GM1: the port's own music

The original game has no music files: its sound list names a flight and a station track, but both are empty
([MUSIC_SYSTEM_P304.md](MUSIC_SYSTEM_P304.md)). GM1 gives the main menu and the offline skirmish four tracks of the port's own.

| File | Where it plays |
| --- | --- |
| `menu.ogg` | main menu, server list, and while a skirmish is being prepared |
| `hangar.ogg` | docked, on the ready screen and after a match, in an offline skirmish |
| `patrol.ogg` | in flight in an offline skirmish, and while watching one |
| `battle.ogg` | the same, with an enemy ship on the radar nearer than 2,500 m; it stays 12 seconds after the last one |

Online matches, training, the benchmark and recordings have no music. The game reads the files from the `music` folder beside
`player.json`, or from `ALLEGIANCE_MUSIC_PATH`. Missing files are silent. The files do not come with the game yet.

Patrol and battle must be equally long and fit each other: they start together and run together, and the game fades between
them (1.5 seconds into a battle, 5 seconds out of it). Each file is one loop, so it has to end where it begins.

The switch (**J**, or Options, Sound) and the level (**Ctrl +** and **Ctrl -**) are the ones that were there. New: both are
remembered in `player.json` as `music` and `musicLevel`, and music is on until the player turns it off. The music volume of
the Sound page applies on top. Four tracks of two minutes take about 85 MB of memory.

Not in the browser version, which has no sound mixer.
