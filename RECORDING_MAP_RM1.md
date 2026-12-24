# RM1 — a match recording knows its map

Short report. Changes are in the working tree, not committed.

## 1. What the server says about the map, and where the client keeps it

The only place the map's name travels is `MissionParams.szCustomMapFile`, inside `MISSIONDEF(38)`:

- native field: `char szCustomMapFile[c_cbFileName]` — `Allegiance/src/Igc/igc.h:1119` ("used only if not blank");
  filled from the static-map catalog: `Allegiance/src/WinTrek/newgamescreen.cpp:1001` copies the map combo's
  `cbIGCFile` in; empty means a generated map, which native lays out from `mmMapType`
  (`Allegiance/src/Igc/missionigc.cpp:3903-3906`);
- the native client names the map from it (`Allegiance/src/WinTrek/teamscreen.cpp:683-725`: catalog match →
  friendly name, else "Custom Map <file>"; with it blank, the `mmMapType` names);
- on the client this port keeps the whole block on the mission's parameters:
  `MissionDef.Decode` fills `MissionInfo.Params` (`src/Allegiance.Core/Wire/MissionDef.cs:430`,
  `src/Allegiance.ClientCore/State/MissionInfo.cs:70`), reachable as
  `ClientWorld.Mission` (`src/Allegiance.ClientCore/State/ClientWorld.cs:2107`).

**The brief was wrong about this port's server:** `ParamsOf` never set `SzCustomMapFile`, so the client was told
nothing about the map at all (`src/Allegiance.Server/Server.MissionParams.cs`). The client half (the recorder
reading the field) existed but could never fire; that is why a directly joined match said "Unknown map".

## 2. What changed

Client (`src/Allegiance.ClientCore/Replay/MatchRecorder.cs`, `MatchRecordingLibrary.cs`,
`src/Allegiance.ClientCore.Game/Game1.MatchRecording.cs`):

- the recorder keeps the map of *each* mission definition it sees, as a bare name: last path element, extension
  dropped (`MatchRecordingLibrary.MapName`, `MatchRecordingLibrary.cs:118`) — so no folder from another computer
  and no `.igc`;
- new option `MatchRecorderOptions.Map` (`MatchRecorder.cs:29`): the client's own mission parameters
  (`session.World.Mission?.Params?.SzCustomMapFile`, `Game1.MatchRecording.cs:38`), read on the writer thread
  like `Side`/`Core`; it is the fallback when no definition named the map;
- at the file's close the head is written again (as before) with the name known *then*
  (`MapForHead`, `MatchRecorder.cs:197`, applied at `:444`), then the file takes the name it would have had
  (`MatchRecordingLibrary.Rename`, `:98`, called at `:460`). The rename happens **after the handle is closed**, so
  it also works on Windows (a late name that cannot be given still lands in the head);
- the head, the list (it reads the head) and the file name all use the same cleaning as before: the head text is
  the privacy-cleaned name, the file name `SafeName` (letters/digits/dash/underscore);
- a name that never arrives leaves "Unknown map", and the file keeps `..._Unknown-map.alrec`;
- each mission definition names its own mission (`:258`, an empty field clears the previous name), so the next
  mission on the same connection names its own file;
- no format change: `MatchRecordingHeader.FormatVersion` stays 2, old format-1/2 files still read and play.

Server (`src/Allegiance.Server/Server.MissionParams.cs:98`): the advertised mission parameters now carry the map
file name the game was built from (the catalog file, extension dropped, as native does), so the client is told.
A generated map stays blank. **Changed at the merge:** the name is that of the map this match is on (`AdvertisedMap`), so a map rotation names its own
entry and not the game's setting, and it is cut to the 12 letters the field holds; `tests/Allegiance.Core.Tests/RM1AdvertisedMapTests.cs`. `SetMissionParams` keeps the server's own name when an owner echoes params
(`:282`): native preserves only `verIGCcore`/`szIGCStaticFile`
(`Allegiance/src/FedSrv/fsmission.cpp:1798-1799`), but this port assembles the map once, so adopting a claim would
advertise a map the mission is not on — a stated divergence.

## 3. Tests

`tests/Allegiance.ClientCore.Tests/RM1RecordingMapTests.cs` (7 tests, profile isolated to a temporary
`player.json`):

- joined with a name in the definition → head, list and file name;
- name arriving late → head, list and file name all move, the old file name is gone;
- never named → "Unknown map";
- strange name (folders, dots) → last element only, `SafeName` file name, still inside the recordings folder;
- a late-named recording plays to its end (wallet at the last delivery, `Finished`);
- the next mission on the same connection gets its own name;
- the client's kept parameters are used when no definition is seen.

Verification (this machine, `.scratch`-free, build servers disabled):

- `dotnet build tests/Allegiance.ClientCore.Tests/...csproj` → 0 warnings, 0 errors;
- RM1RecordingMapTests 7/7 passed **3× alone**;
- neighbours, once each: MA039MatchRecordingTests 18/18, MA039B 19 passed / 1 skipped.

## 4. The field named `Time` (looked at, not changed)

`ProjectileInstance.TimeCreate` (`src/Allegiance.Core/Wire/ProjectileInstance.cs:58`) is written with the server's
tick index (`src/Allegiance.Server/Server.Combat.cs:41,58`, and `GunfireBatch` packs the batch tick,
`src/Allegiance.Core/Wire/GunfireBatch.cs:148`).

What the original puts there: the native message `FM_CS_PROJECTILE_INSTANCE(12)` declares
`Time timeCreate` (`Allegiance/src/Inc/Messages.h:131-135`), and native's `Time` is a 4-byte millisecond clock
(`uint32_t m_dwTime`, resolution 1000/ms — `Allegiance/src/zlib/ztime.h:22,36,88`), i.e. mission milliseconds, not a
tick index. But nothing in the native client or server ever sends or reads this message: outside the declaration and
the interop wrapper it appears nowhere in `Allegiance/src`. So the original has no behaviour to match: the message is
dead there, and the port repurposed it as a server→client broadcast.

What our client does with it: it treats the value as a tick index and converts it through the session's server clock
to a local instant, which sets the round's expiry and motion origin
the renderer advances the round from that local instant and expiry counts from it
(`src/Allegiance.ClientCore/State/ClientWorld.cs:1444` `EffectAge`, `:4439`; `ProjectileEntity.cs:15-18,63-67`;
`src/Allegiance.ClientCore.Game/Game1.Rendering.cs:916`; pruning at `ClientWorld.cs:4448`). A player cannot notice:
nothing compares the field to a wall-clock or mission-time value, the tick→clock mapping is the same one ships use,
and every other consumer only needs a monotonic instant. The only visible effect would be on a native client reading
the recording — none exists.

## 5. Not checked / left open

- Not run, per the limits: whole-solution build, fast tier, bot/live matches, `tools/build-tools.sh`, AOT publish.
- The fallback that reads the client's current mission (no definition seen at all) could in principle name the
  previous/next mission's map in a rotation; with this server every mission definition carries the name, so it is a
  corner case.
- Windows rename not exercised (the rename runs on a closed file, so it should work); only Linux was run.
- No `docs/parity/*.csv` row added (no parity-scorecard run in this limit).
