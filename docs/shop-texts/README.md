# "What is this for?" - the shop sentences

One plain sentence per item of the Iron Coalition: when to pick it, or what it is good against. The game shows the ones for
ships and parts when `visuals.hangar.itemPurpose` is on (off by default). Technologies and stations are texts only for now.

- **The sentences:** `src/Allegiance.ClientCore.Game/Rendering/ShopTexts/iron-coalition.tsv`. Six cells per line, separated by
  tabs: kind, item name, sentence, claims, rule in the original's code, what is unsure. At most 90 characters, only ASCII.
  An empty sentence means "known to be missing", and the last cell says why.
- **The check table:** `iron-coalition.tsv` in this folder. Written by the tool, never by hand.

## Change a sentence

1. Edit the line. Every claim needs a number: `dmg.heavy > dmg.light`, `range > range@PW Gat Gun 1`, `fits:Sm Shield 1 = 1`,
   `reach = max(reach)`, or a number alone (`life`). The names are in `ShopFacts.cs`, next to the sentences.
2. `dotnet run --project tools/shop-texts -- write` checks every claim and writes the check table.
3. `dotnet run --project tools/shop-texts -- report` prints all sentences with their numbers for a person to read.

## After a core edit

`dotnet run --project tools/shop-texts -- check` (also run by `MA010ShopTextTests`) names every sentence whose numbers changed,
with the old and the new ones, and every sentence that is no longer true. Read those again, then run `write`. In the game a
sentence that the loaded core does not support is simply not shown.

The tool reads `PCore001.igc` from `ALLEGIANCE_ARTWORK_PATH`; another core file can be given as the last argument.
