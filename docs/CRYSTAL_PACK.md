# The crystal pack

A pack is one folder that adds a new race: its core, its models and a list of both. It never changes the normal game.

## Install

1. Close the game.
2. Copy the pack's folder, named `crystal`, into the folder `packs` beside `player.json`:
   - Windows: `%APPDATA%\AllegianceCore\packs\crystal`
   - Linux: `~/.config/AllegianceCore/packs/crystal`
   - macOS: `~/Library/Application Support/AllegianceCore/packs/crystal`
3. Start the game. **Single Player > Skirmish** now has a line **Content**.

## Uninstall

1. Close the game.
2. Delete the folder `packs/crystal`.
3. Start the game. Everything is as it was before.

## Run a server with it

Install the pack the same way for the user that runs the server, or set `ALLEGIANCE_CRYSTAL_PACK_PATH` to its folder. Then set
`"staticCore": "PCrys001.igc"`. For Docker see [`docker/crystal-pack/README.txt`](../docker/crystal-pack/README.txt).
Players without the same pack are told what to install before they join.

## Build one

```
tools/build-crystal-core.sh                                             # makes .scratch/crystal/PCrys001.igc
tools/build-crystal-pack.sh .scratch/crystal/PCrys001.igc <models>      # makes .scratch/crystal-pack/crystal
```

`<models>` is a folder with the `.mdl` and `.cvh` files. The result holds original game data: never commit it.

## What is in the folder

| File | Content |
| --- | --- |
| `pack.json` | The list below |
| one `.igc` | The core. It must keep everything the stock core has and add a race |
| `<model>.mdl`, `<model>.cvh` | The shape you see and the shape you collide with, both for every new ship and station |
| `<texture>.mdl` | Textures of those models, and pictures the core names |

```json
{
  "format": 1,
  "core": "PCrys001.igc",
  "files": [ { "name": "PCrys001.igc", "size": 1234567, "sha256": "..." } ]
}
```

- A pack loads completely or not at all. Files that are not listed are ignored.
- A pack may only **add** files. One that brings a file the artwork folder has, by name with or without its ending, is refused.
- Names are letters, digits, `-` and `_`, then `.igc`, `.mdl` or `.cvh`. No folders and no links.
- At most 512 files, 64 MB each, 512 MB together, and 128 KB for `pack.json`. Unknown fields are refused.
