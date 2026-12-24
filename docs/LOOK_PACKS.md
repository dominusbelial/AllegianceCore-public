# Look packs: your own models, textures and sounds

A look pack is a folder with models, textures or sounds that replace the game's own on your screen and in your speakers.
It never changes the match: scale, hardpoints, shields and hits always come from the original art, and other players see nothing of it.

## Install one
1. Make a folder named `look-packs` beside your `player.json`
   (Windows: `%AppData%\AllegianceCore`; Linux: `~/.config/AllegianceCore`; macOS: `~/Library/Application Support/AllegianceCore`).
2. Put the pack in it as one folder: `look-packs/my-pack/pack.json` and the other files beside it.
3. Start the game, press **Ctrl+F6** and go to the last rows. Left or Right turns a pack on or off, also during a match.

The game looks for new packs when it starts. Your choice is saved.

**When two packs change the same file, the one you turned on last wins.** To put a pack on top, turn it off and on again. The row of
the other pack says how many files it lost.

## Make one
`pack.json` has exactly these four fields, each with 1 to 60 characters:

```json
{ "name": "My pack", "version": "1.0", "author": "Me", "licence": "CC BY 4.0" }
```

All other files go directly beside it, named as in the game's artwork folder. Letters, digits, `-` and `_` only.

| File | Replaces | Rules |
| --- | --- | --- |
| `fig05.mdl` | the model of that name | binary model, up to 16 MB and 500,000 triangles, 80 % to 125 % of the original's size |
| `ss303.png` | the texture with that picture | 8-bit RGB or RGBA PNG, up to 4096 x 4096; transparency is ignored |
| `fig05bmp.png` or `fig05bmp.mdl` | the texture of that name | the same, or a binary texture |
| `pulselaser.wav` or `.ogg` | the sound of that name | mono or stereo, 8 to 48 kHz, up to 60 seconds; WAV as 16-bit PCM |

- **Your own texture names work too:** a model may use `mypaint`, with `mypaint.png` in the pack.
- **`tools/mdl-to-glb` writes models** from a GLB file.
- **Whole pack:** at most 2,000 files, 1 GB, and 64 MB of decoded sound. All packs together get 512 MB of graphics memory; what does not
  fit is shown as the original.

## Why is my pack refused?
One bad file refuses the whole pack, and its row says which file and why. The usual reasons:
- **Something else is in the folder:** a collision file (`.cvh`), core data (`.igc`), a script, a program, a read-me, a sub-folder, a link,
  or a hidden file such as `.DS_Store`.
- **A file is damaged** or too large, or a model names a texture that neither the pack nor the game has.
- **A model is too small or too large.** Hits use the original shape, so another size would mislead you.

After a repair, turn the pack off and on again.

## What a pack does not change
HUD, effect, sky and planet pictures, music, and training recordings. With remodelled ships (Alt+L), a pack's model is shown in both looks;
a pack's texture alone is shown only on classic models.
