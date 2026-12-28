# MA-051 — Editing a core: what I ran, what I could not, gaps

**Delivered:** `docs/EDIT_A_CORE.md` (the guide), links from `README.md` (More list) and `docs/GUIDE.md` (end of
§5 Model modding), and a line in `GLOSSARY.md` under `tools/core2txt`. Plan entry: MA-051 in
`docs/plans/MODERN_ALLEGIANCE_PLAN.md:978-984`.

**Changed at review:** a skirmish *can* use an edited core, through a second artwork folder with links and the core named `PCore001.igc` (guide, step 9). Tried with
`SkirmishHost` and nine bots for 20 s: shot 39 had 3.2 with the original folder and 4.2 with the edited one. So "What I could not do" and gap 1 below are only about the Skirmish screen.

**The edit demonstrated:** PW Gat Gun 1 (gun 33, shot 39) damage `POWER` 3.2 -> 4.2, in `TypesOfProjectiles.csv`.

## What I ran (all inside this worktree, output in `.scratch/`)

Builds: `tools/core2txt` and `tools/corecheck` only (`dotnet build <csproj> --disable-build-servers
-nodeReuse:false -p:UseSharedCompilation=false`, both 0 warnings / 0 errors).

| Step | Command | Result |
|---|---|---|
| copy + checksum | `cp <artwork>/PCore001.igc .scratch/corework/PCore001.igc; sha256sum` | `f73aa7bb…a55de8` |
| export | `dotnet run --project tools/core2txt -- Core2Text .scratch/corework/PCore001.igc .scratch/corework/MyCore` | 22 tables + `.coremeta` |
| edit | `TypesOfProjectiles.csv` row 39, `3.2` -> `4.2` | one line changed |
| rebuild | `dotnet run --project tools/core2txt -- Text2Core .scratch/corework/MyCore .scratch/corework/MyCore.igc` | `wrote …/MyCore.igc` |
| check | `dotnet run --project tools/corecheck -- check .scratch/corework/MyCore.igc` | `no errors, 104 warnings` (stock: same 104) |
| compare | `dotnet run --project tools/corecheck -- compare …/PCore001.igc …/MyCore.igc` | `Shot "PW Gat Gun 1" (number 39): POWER: 3.2 -> 4.2` — `1 change` |
| proof | `sha256sum` before/after, `cmp -l \| wc -l` | same size 648118; new sha `8a72abc9…85c019`; original still `f73aa7bb…a55de8` (artwork copy too); 18 bytes differ, all in that row |

Mistakes, each run to get the real message (logged in `.scratch/`):
1. editing the gun row in `Weapons.csv` (`ENERGY PER SHOT` 0 -> 1): compare shows the Gun line and **no Shot line** —
   the shot stays 3.2.
2. saving `TypesOfProjectiles.csv` comma-separated: **no error**, but `compare` reports **893 changes** and `check`
   **201 warnings** — a silently broken core.
3. typing `4,2`: **no error**; `compare` shows `POWER: 3.2 -> 4`.

Logs: `.scratch/corework.log` (the whole walkthrough: export, build, hashes, check, compare, byte count),
`.scratch/check-orig.txt`, `.scratch/compare-comma.txt`, `.scratch/compare-gunrow2.txt`, `.scratch/compare-dec.txt`,
`.scratch/text2core-comma.txt`. Nothing was written into `src/`, `tests/` or `tools/`.

## What I could not do

- **Using the core in a skirmish: not tried in the game window.** From the code, a local skirmish offers the stock core
  plus expansion cores only (`src/Allegiance.ClientCore.Game/Game1.Skirmish.cs:61`,
  `src/Allegiance.SinglePlayer/SkirmishCore.cs:35-37`), and an expansion must keep every stock object and add a
  civilization below 300 (`src/Allegiance.Core/Content/ExpansionCore.cs:38-52`). A one-value edit is therefore not
  offered, and the screen has no "load a core file" row. The only route today is a server started with
  `--staticcore MyCore.igc` (`src/Allegiance.Server/ServerConfig.cs:1732-1733`, default at `:1356`) with the file in
  the artwork folder (`Server.Lifecycle.cs:841-843`), and every client must hold the same file
  (`Server.Lobby.cs:5253`, `src/Allegiance.ClientCore/State/ClientWorld.cs:5548`). I did not build or start the server
  (out of the time budget), so that route is described from code, not run.
- **No test was added or run.** The brief named none and I changed no code.

## Gaps in the tools (do not write a tool for these in this task)

1. **No skirmish route for a plain core.** Only race-adding expansions can be picked from the Skirmish screen; a core
   that merely changes values cannot be played single-player, which is why step 9 of the guide is code-read only.
2. **`Text2Core` does not reject a mis-shaped table.** A comma-separated file and a decimal comma both build without a
   message; only `corecheck compare`/`check` reveals the damage. `corecheck` reports these as text problems for folders
   (`src/Allegiance.Core/StaticCoreText/CoreTextProblems.cs`), but `Text2Core` itself keeps going. A one-line refusal
   ("table has 1 column where the header has 17") would catch mistake 2 immediately.
3. **A rebuilt row loses its non-text bytes.** The edited row is built from the tables alone (documented in
   `tools/core2txt/README.md`), so 14 of the 18 differing bytes are leftovers the game does not read (old name tail, fill
   bytes). Harmless, but the tools offer no way to see or keep them for an edited row.
4. **No "restore the original" command** is needed (the artwork file is never touched), but nothing verifies that either;
   the guide uses `sha256sum` by hand.

## Verification

- `python3 tools/check-glossary-links.py` — see the result printed with this report's run.
- LF endings kept in every file I touched (no `\r` added); no core file or long extract is in the repository — only one
  example row of `TypesOfProjectiles.csv` appears in the guide, as the brief allows.
- Not run, per the brief: fast suite, bot matches, `tools/build-tools.sh`, AOT publish, whole-solution build.
