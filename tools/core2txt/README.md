# core2txt — native static-core text round trip (P870/P870b)

A `tools/` dev command that ports the native FreeAllegiance `Core2Text` /
`Text2Core` operators (`AllSrv -Core2Text` / `-Text2Core`,
`FedSrv/FedSrv.CPP:10385-10480`) to a portable .NET CLI. It converts a static
core `.igc` into editable tab-delimited text (one CSV per native table, with the
native headers, comments, column order and `%g` float spelling) and back into a
`.igc`. Useful for modding and the planned new-races expansion.

## Build and register

    tools/build-tools.sh                              # every tools/*/*.csproj
    ~/.dotnet/dotnet build tools/core2txt/core2txt.csproj
    # also listed in AllegianceCore.slnx under /tools/

## Usage

    core2txt Core2Text <core.igc> [outDir]     # .igc -> text folder
    core2txt Text2Core  <textDir> [out.igc]    # text folder -> .igc
    core2txt SelfTest   <core.igc> ...         # byte-identity check per core
    core2txt SelfTest   --all [artworkDir]     # every static core in the corpus
    core2txt Expand     <folder> <stock.igc> <outDir> [--overlay [--art <dir>]]   # stock core + new rows

`Core2Text` mirrors native: the folder (default `<core>.txt`) holds one CSV per
object table — `Constants`, `GlobalAttributes`, `ShipsSFX`, `StationsSFX`,
`TypesOfStations`, `TypesOfProjectiles`, `ExpendableMissiles`, `ExpendableMines`,
`ExpendableChaff`, `ExpendableProbes`, `Expendables`, `Weapons`, `Shields`,
`Cloaks`, `Afterburners`, `Packs`, `TypesOfShips`, `Hardpoints`, `Developments`,
`TypesOfDrones`, `Civilizations`, `TypesOfTreasures`. As in native, an optional
`BitsOfTechs.csv` / `BitsOfParts.csv` placed in that folder switches tech/part
masks from raw hex/decimal to the named form (and back).

To find mistakes in an edited folder, or to see what changed, use `tools/corecheck` (`docs/CORE_CHECKER.md`).

`Text2Core` itself reads every cell before it writes. A table saved with commas instead of tabs (or with quotes around its
cells), a decimal comma (`4,2`), or a line with the wrong number of columns stops it: it names the file, the line, the
column and a good value for up to ten faults, says how many more there are, and writes no file. A line may be one column
short, as native's reader allows (a last column left empty ends its line with a tab, which `std::getline` drops). The
game's own text-core read keeps its tolerant native rules.

## Expansion cores (P1157)

`Expand` adds the rows of a folder such as `expansions/crystal/` to a stock core and writes a new core.
`tools/build-crystal-core.sh` runs it with your own artwork. The folder holds only our rows:

- `expansion.json`: the stock file and its sha256, the output name, the reserved id ranges and tech bits, and the stock art
  that stands in for art we do not have yet (`modelFallbacks`, `textureFallbacks`).
- `rows/<Table>.json`: `{ "note", "copyFrom": { column: value }, "set": { column: value } }`. `copyFrom` takes every other
  column from the one stock row it matches, read from your stock core at build time. A tech column takes a list of bits
  (exactly these) or `{ "add": [..], "remove": [..] }`, which changes the copied mask.

Stock records keep their bytes and their order; new records follow them. The version word comes from the content, so the same
input gives the same file. All problems are listed together and nothing is written. `--overlay` makes a playable artwork
folder of links plus the new core; `--art <dir>` puts real files in place of the stand-ins. Built cores hold original game
data: never commit one.

## Round-trip fidelity and the `.coremeta` sidecar

`igc → text → igc` is byte-identical for all 100 shipped static cores (verified by
`SelfTest --all`). Native itself cannot do that, for three reasons this tool
handles explicitly:

1. **Version word.** `DumpIGCStaticCore` stamps a fresh `time(0)` version each run
   (`missionigc.cpp:2358`). `.coremeta` records the original version word (and the
   exact record-type/id sequence) so `Text2Core` reproduces it. A foreign folder
   without the sidecar imports in native's canonical order with a fresh stamp.
2. **Uninitialised struct memory.** `ImportStaticIGCObjs` allocates payloads with
   `new char[]`, so C++ struct padding and the bytes after a string's NUL keep
   whatever the heap held; the shipped cores carry `0xCC`/`0xCD` there. The codecs
   mark every payload byte that a text column determines and `.coremeta` stores the
   rest as a sparse `offset:HH` list (rendered as exactly the bytes native cannot
   reproduce), with a fingerprint of the item's table lines. A foreign text folder
   gets zeros in those bytes.
3. **Floats.** `ZString(float)` is `sprintf("%g")` (6 significant digits). The
   codecs use that spelling whenever it parses back to the identical float and an
   exact shortest-round-trip spelling otherwise, so no value loses precision while
   the text stays native-shaped for normal data.

**The tables always win over `.coremeta` (LF1).** An item gets its old bytes back only
while all its table lines are exactly as exported; the fingerprint shows that. An
edited item is built from the tables alone, as if there were no `.coremeta`; the
other items keep every byte. The order of the lines in a table decides the order of
the records: a line moved up moves its record up, and a new line goes in front of the
known line below it (new lines at the end of a table follow all known records). A
`.coremeta` from before LF1 has no fingerprints, so only its version word and order
are used; run `Core2Text` again to get byte identity back.

The text remains byte-compatible with native's format: native can read a folder
this tool writes, and this tool reads a folder native writes. Where native's own
writer and reader disagree the reader follows the writer/header so the round trip
is lossless:

- booleans are written `true`/`false` (`ZString(bool)`) and read as booleans,
  where native's reader runs them through `atoi` and always gets 0;
- colour channels are written as floats (`ZString(float)`) and read as floats,
  where native's reader uses `GetInteger()`;
- `PartMask` is a signed short, so its decimal spelling can be negative (e.g.
  `-32768` for a lone `c_pbm16`); the reader accepts a leading sign;
- `CanRescue` / `CanRescueAny` (expendable abilities) prefix-overlap in native, so
  native's reader sets both bits from the writer's `"CanRescueAny"`; the port
  resolves each token to its longest exact name;
- `TypesOfShips`' `ALLOWED MISSILES` / `ALLOWED DISPENSERS` columns are written in
  the header/reader order (magazine then dispenser), where native's writer swaps
  them;
- `GlobalAttributes.csv` has no owning-type column and development/civilization
  ids overlap, so native's development reader can consume a civilization row; the
  port matches the row's `COPY OF NAME`;
- a CRLF file leaves `\r` in native's last field (corrupting the final mask), so
  the importer treats it as the line terminator.

Fields that no column holds (hull `pmEquipment[ET_Weapon]`/`[ET_Pack]`) are not
text-covered: a round trip keeps the original bytes, a foreign folder gets zeros, as
native's reader writes (`missionigc.cpp:1881-1882`). The `RADIUS` column of a mine is
read (LF1), though native writes it and skips it on reading
(`missionigc.cpp:1256-1258`): nothing uses that field (`mineigc.cpp:103-106` takes
MINE RADIUS), and reading it leaves `.coremeta` without any table column.

## Pack (P1191)

`core2txt Pack <core.igc> <modelsDir> <artworkDir> <outDir>` puts a core and its models into the folder a player installs and
writes its `pack.json`. Use `tools/build-crystal-pack.sh`; see `docs/CRYSTAL_PACK.md`.

## Game loading (P908)

Export to `<artwork>/<core>` and configure the server's `staticCore` as
`<core>.igc` (or `<core>`). A binary at `<artwork>/<core>.igc` wins; only its
absence selects `<core>/Constants.csv` and the remaining text tables. Both the
server and client use the shared importer in `src/Allegiance.Core/StaticCoreText/`.
Malformed runtime tables are rejected before caching. Runtime always advertises
native version **1337**, including when `.coremeta` preserves a binary timestamp.

Clients joining a text-core server must install the same text folder and remove
any same-name binary: native compares the local and advertised versions. The 1337
sentinel is not a content checksum; operators must distribute matching files.
The optional `.coremeta` preserves non-text fields, as in `Text2Core`, for unedited
lines only; it cannot overwrite anything in an edited CSV. Without it, native canonical order
and deterministic zero defaults apply to fields native text does not encode.

## Layout

The following shared files now live in `src/Allegiance.Core/StaticCoreText/`:

- `CoreTable.cs` — the shared native helpers (`TechBitFromToken`,
  `TechsListToBits`, `PartMaskFromToken`, `PartsListToMask`, `BitsToTechsList`,
  `BitsToPartsList`, `LoadTechBitsList`, `LoadPartsBitsList`, `readCSV`,
  `AbilitiesListToMask`, the damage/global constant comments, `%g` formatting).
  Masks follow `TLargeBitMask` (`zlib/mask.h:167-212`): MSB-first bits, uppercase
  `%02X`, odd-length hex rejected.
- `TypeCodec.cs` — the codec interface, registry, and the verbatim native file
  headers/order (`CoreFiles`).
- `TextCore.cs` — row parsing, the `PayloadBuilder` (tracks text-determined
  bytes), and the whole-core catalog for the projectile "copy of names" column
  and launcher definitions.
- `codecs/` — one codec per object type (constants, projectile, missile/mine/
  chaff/probe, all six part files, hull + hardpoints, station, development,
  drone, civilization, treasure set).
- `StaticCoreRoundtrip.cs` — export/import orchestration + `.coremeta`.
The CLI and verification wrapper remain in `tools/core2txt/`:

- `Program.cs` — command entry point.
- `StaticCoreVerify.cs` — per-core byte-identity checker and the static-core
  corpus enumerator.
