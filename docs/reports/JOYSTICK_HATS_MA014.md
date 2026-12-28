# MA-014 — Joystick hat switches as bindable buttons

**Lane:** MA014 (C# client, `src/Allegiance.ClientCore.Game`) · **Base:** the commit this worktree was given
(`40630705c`) · **Report date:** 2026-12-22

## What the task asked

Read a stick's hat as virtual buttons, let `joystick.json` bind them to actions exactly like buttons (same
press/release semantics, rest-state rule, reconnect behaviour), decide and document whether a diagonal also fires
its two cardinals, and test all eight directions, release to centre, a hat idle at a non-centre rest value, and an
old `joystick.json` without hats. Binding-screen UI and changes to the default bindings of existing profiles are
out of scope.

## What changed

### The model — `src/Allegiance.ClientCore.Game/Flight/JoystickBindings.cs`

| What | Where |
| --- | --- |
| `JoystickHatDirection` — the eight directions plus centre, one position per frame | `JoystickBindings.cs:66` |
| `JoystickHatButtons` — the virtual button names (`hat0_up`, `hat0_upright`, … `hat0_center`), `DirectionCount = 9`, and `FromCardinals` | `JoystickBindings.cs:70-112` |
| `JoystickHatBinding(Hat, Direction, Command)` — one hat position bound to a command | `JoystickBindings.cs:118` |
| `JoystickDeviceProfile.Hats` — a profile's hat bindings, defaulted so existing profiles/files are unchanged | `JoystickBindings.cs:137-146` |
| `JoystickDeviceSample.Hats` — one reported position per hat, null when the platform reports none | `JoystickBindings.cs:151-156` |
| Per-device armed state for buttons **and** hat positions (`ArmState`), reset on re-enumeration or reconnect | `JoystickBindings.cs:291-298`, `385-413` |
| Hat resolution in `Resolve` — a hat position is held when the hat reports exactly that position and the position has been seen released once | `JoystickBindings.cs:365-367`, `418-425` |
| `joystick.json` `hats` entries, validated like the other entries | `JoystickBindings.cs:516-526` |

The resolver stays free of MonoGame types, so the whole hat path is unit-testable with synthetic samples (the same
discipline as the axis and button paths).

### The glue — `Game1.FlightInput.cs`

`CurrentJoystickFrame` reads `JoystickState.Hats` once per frame and turns each hat's four cardinal bits into one
position (`JoystickHatButtons.FromCardinals`), buffered per SDL index like the buttons
(`Game1.FlightInput.cs:78-91`; buffer field `Game1.cs:1185`). The device log line gained `hats=N` so a device
readout shows the hat count (`Game1.FlightInput.cs:129`), and loading a player file logs each hat binding by its
virtual button name (`Game1.FlightInput.cs:107-113`).

Nothing else changes: the key/targeting press detection is untouched, so a hat bound to `Ripcord`, chaff or a
targeting action acts once per press through the same edge detection its key uses, and a hat bound to `Fire`,
`Booster` or a strafe command is held like the key it stands for. `Disarm()` (entering flight, undocking) clears
the hat state with the button state, and a device that goes away forgets both.

### Binding file

```json
{ "devices": [ { "match": "VKB-Sim Gunfighter",
    "hats": [ { "hat": 0, "direction": "Up", "command": "TargetEnemy" },
              { "hat": 0, "direction": "UpRight", "command": "TargetCenter" },
              { "hat": 0, "direction": "Centered", "command": "TargetNothing" },
              { "hat": 1, "direction": "Up", "command": "Ripcord" } ] } ] }
```

`direction` is one of `Up`, `UpRight`, `Right`, `DownRight`, `Down`, `DownLeft`, `Left`, `UpLeft`, `Centered`
(read case-insensitively, as the other enum fields are). No default bindings changed: the built-in VKB Gunfighter
and VPC Throttle profiles bind no hat, per the task's out-of-scope rule, so a hat is bound only by the player's
file. A file written before this change has no `hats` list and loads exactly as before.

## Rules behind it

- **Rest state (kept, unchanged).** An input that reads as held while idle is its rest state, not a press — the
  resolver's own rule, now stated per hat position in its class remarks (`JoystickBindings.cs:193-208`; the brief's
  lines 117-123 of the base file). Applied per hat *position*: the real stick's hat 1 reads "up" with the hands
  off (`knowledge/joystick-input.md`, device readout), so `hat1_up` counts only after the hat has reported some
  other position once since the device appeared. Centre is bindable and follows the same rule, so a centre binding
  fires only after the hat has left centre and come back.
- **Reading.** MonoGame reports each hat as its four cardinal bits (`JoystickHat` with an Up/Right/Down/Left
  `ButtonState`), which is how SDL reports a POV's single position (`SDL_JoystickGetHat` returns
  `SDL_HAT_UP|SDL_HAT_RIGHT` for up-right). Opposite bits together (up+down, left+right) cannot come from a real hat
  and read as centre, so a faulty report never holds a real direction.
- **Diagonals — decided: a diagonal holds only its own position.** Pushing up-right holds `hat0_upright`; it does
  **not** also hold `hat0_up` and `hat0_right`. Ground: a hat reports one position at a time, and native's hat sets
  exactly one of its four direction buttons per frame — it zeroes all four and then sets one
  (`Allegiance/src/WinTrek/trekinput.cpp:987-1001`). This follows common flight-sim practice: an eight-way hat is
  eight switch positions (the standard DirectX POV reports one angle, so up-right is a position, not "up and right
  together"), and crosstalk where a diagonal also sends the cardinal is what owners of 4-way hats work around in
  the Virpil configurator *(derived from that one-position-per-hat reading and native's exclusivity)*.
  Native itself has no diagonal position — it reads the hat as one scalar axis and folds a diagonal onto the
  nearest cardinal: up-right reads as up, down-right as right, down-left as down, up-left as left
  (`trekinput.cpp:991-1001`). A player who wants that fold here binds the diagonal position to the same command as
  the cardinal; nothing is lost, and both behaviours are expressible.
- **Native anchor.** Native's "Hat as Buttons" is axis output 5 (`g_ppccAxisDescription`,
  `WinTrek/trekinput.cpp:1095-1103`) fed by `numericValuesNew`, which it turns into four virtual buttons (forward,
  right, backward, left; `trekinput.cpp:976-1002`); an input map binds one with a negative `buttonCommandMap` index
  (`trekinput.cpp:696-701`, labels `trekinput.cpp:1849-1852`). Native's stock map binds no hat position at all
  (`Artwork/defaultinputmap.mdl:117-121` binds buttons 0 and 1 only; `:122-130` binds outputs 0-4), so the port's
  built-in profiles binding none matches native's default. This port reads the position the device actually reports,
  which is why it can name eight directions plus centre instead of native's four. Native's output 4 (the hat axis
  as head look) stays unported — hats here are commands, not a view axis (parity rows updated).
- **Game rules stay native.** No flight or combat rule changed: a hat feeds the same commands the keys and buttons
  feed. No presentation change, so no setting/flag was needed, and there is no HUD surface involved (hence no
  Classic/Modern work).

## Tests

New and affected tests in `tests/Allegiance.ClientCore.MonoGame.Tests/JoystickBindingResolverTests.cs`:

| Test | Covers |
| --- | --- |
| `EachHatDirection_IsItsOwnVirtualButton` (8 cases) | every direction, bound from `joystick.json`, holds exactly its own command |
| `Diagonal_HoldsOnlyItsOwnPosition` | up-right holds only up-right, never up or right |
| `HatReleasedToCentre_HoldsNothing` | release to centre drops the command |
| `HatIdleAtANonCentreRestValue_IsItsRestState_NotAPress` | hat 1 reading up while idle (the real stick) fires only after it leaves up |
| `Centre_IsBindable_LikeAnyOtherPosition` | centre bound, rest-state rule, fires on return |
| `Disarm_HatActsOnlyAfterTheHatLeavesItsPosition` | entering flight/undocking disarms hats |
| `HatReconnect_ForgetsTheArmedState` | unplug/replug starts from rest again |
| `HatCountChange_StartsFromRestAgain` | a device re-enumerated with a different hat count starts over |
| `HatIndexPastTheDevice_IsNeverHeld` | out-of-range hat index is inert |
| `DeviceWithoutHats_HoldsNoHatBinding` | a device reporting no hats behaves as before |
| `OldFileWithoutHats_LoadsUnchanged` | the pre-MA-014 file shape parses and resolves identically |
| `HatBindings_ParseLikeButtons` | hat entries parse into `JoystickHatBinding`, names case-insensitive |
| `BadFile_IsRejectedWithAReason` (+3 rows) | null hat entry, negative hat index, unknown direction |
| `FromCardinals_ReadsOnePosition` (11 cases) | the eight positions, centre, and the impossible opposite-bit pairs |
| `HatButtonNames_AreHatPlusDirection` | `hat0_up`, `hat0_upright`, `hat1_downleft`, `hat1_center` |

The class went from 73 to 107 cases; all 107 passed 3× alone.

## Verification

- `~/.dotnet/dotnet build -c Release AllegianceCore.slnx` (with `--disable-build-servers -nodeReuse:false
  -p:UseSharedCompilation=false`): **0 warnings, 0 errors**.
- `tools/build-tools.sh`: **all 221 tool projects built**, each `0 Warning(s) / 0 Error(s)`.
- Affected tests 3× alone (`--filter FullyQualifiedName~JoystickBindingResolverTests`, Release, `--no-build`):
  **107/107 passed in each of 3 runs** (~66 ms each; `hats-1..3.log`).
- Fast tier, `python3 tools/test-tiers/runner.py --tier fast --no-build --results-dir
  ~/allegiance-evidence/MA014/fast-tier-final` (the final tree): **18,119 cases, 784.1 s, FAIL** — Fast
  infrastructure checks PASS, calibration factor 1.285, Fast limit 12.851 s. Per project: ClientCore.Browser 69
  pass, Game.Browser 581 pass, Lobby 332 pass, Update 55 pass, MonoGame 7258 pass / 2 fail / 4 skip, ClientCore
  2707 pass, Core 7104 pass / 4 fail / 3 skip; quarantine green. The host was loaded by another lane (the runner
  waited for its lock; the same sweep took 646 s on the tree before that one-line log addition), which is why the
  live/wire families fired this time and not before.

  Every red and its ledger status (`docs/TEST_FLAKES.md`):

  | Failed case(s) | Signature | Isolated 3× on this tree | Ledger status |
  | --- | --- | --- | --- |
  | `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` 1920/default Classic **and** Modern | RGBA goldens `C100F69A43C7A4E8` / `1093B39B5B9BA161` instead of `DEAF3D5912741439` / `28FB84F3BD41A188` | not re-run, per the ledger's convention for this exact signature | **Ledgered** (P1155/P1146/P1145/… entries): this host's software-GL rasterisation. No HUD/renderer source in this diff |
  | `P761bCommandRelayTests.QueuedStationGoto_KeepsOwnTarget_AndRelaysTheStationToTheTeammate` | expected `goto Garrison`, got `goto` | **pass / pass / pass** (0.57-0.60 s) | **Ledgered** relay/lookup receipt family |
  | `LivePositionRequestTests.Empty_side_request_auto_accepts` | only `SetTeamLeader`, auto-accept receipt missing | **pass / fail / pass** | **Ledgered** side-selection receipt timing family (same intermittent pattern) |
  | `LiveCombatWireTests.Real_Bot_class_observes_its_own_kill_over_the_wire` | kill credit not decoded by the shooter (31.9 s in the sweep) | **pass / pass / pass** (0.45 s each) | **Ledgered** contention-only family ("31.8 s in the sweep, 0.4 s alone") |
  | `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` | extra queued mining receipt at capacity | **pass / pass / fail** | **Ledgered** mining-receipt sweep-context family |

  None of the five is in code this task touches (client joystick input only). An earlier sweep of the same gate
  before the last log-only edit (`fast-tier.log`, 646.1 s, host quieter) recorded three reds — P1091 ×2,
  `FullSessionIntegrationTests.FullSession_Join_Ready_Loadout_Launch_Movement_Chat_Compose` (ledgered side-export
  ordering family; isolated **fail / fail / pass**, same `Expected: -2, Actual: 0` at `FullSessionIntegrationTests.cs:229`)
  and `WarpTransitServerTests.ShipInsideWarp_GetsTransited_AndPeerSeesSectorChange` (ledgered warp-receipt flake;
  isolated **pass / pass / pass**, 0.35 s) — again only ledgered families.

  Seven cases were NotExecuted (skips, not failures): three Meshy-pack tests (private pack not configured), one
  training-voice test (no audio device), two `P760ServerCallbacksTests` (map has no enemy station), one
  packaging-manifest test (the local artwork corpus is not a git checkout of the packaging pin).

  Eight Fast executions exceeded the calibrated limit in the final sweep; seven are ledgered heavy/live families
  (SC2 nanite civ 25 18.5 s, P814b 13.5 s, P796 varied civ 35 14.8 s, P999 civ 5 15.5 s, P750 asteroid research
  13.9 s, P1000 civ 3 14.2 s, TechTreeDevelopment 15.5 s; the LiveCombatWire red is the 31.9 s above). The eighth is
  `PrivatePathGuardTests.NoTrackedFileContainsAnAbsoluteHomePath` (16.2 s in the quieter sweep) — it **passed** and
  is not in the ledger, and it cannot be this change: the base commit (HP1) widened that guard from the source
  dirs to the whole tracked tree, and the tracked file set is unchanged from base (nothing here is committed), so
  the scan does the same work under a loaded shared host.
- `python3 scripts/parity-scorecard.py docs/parity/parity-matrix.csv`: validates (723 rows); the two
  `input-defaults` joystick rows were updated (`defaultinputmap.buttonCommandMap`,
  `defaultinputmap.numericValuesNew`) and stay `partial` for the reasons they now state (no binding screen;
  native's hat head-look axis not ported).
- `python3 tools/check-glossary-links.py`: OK (2020 distinct paths checked) — `GLOSSARY.md` has a new
  "Joystick hats and per-device profiles (MA-014)" entry.
- CSV hygiene: `docs/parity/parity-matrix.csv` has 0 CR bytes (LF kept, written with `csv.writer(newline='')`).
- Publish hygiene: the diff contains no home paths, host names, IP addresses, emails or secrets.

Evidence (outside the repo): `~/allegiance-evidence/MA014/logs/` (`build-solution.log`, `build-debug.log`,
`build-tools.log`, `hats-1..3.log`, `warp-iso-1..3.log`, `fullsession-iso-1..3.log`, `iso-<method>-1..3.log` for the
four Core reds, `fast-tier.log`, `fast-tier-final.log`) and `~/allegiance-evidence/MA014/fast-tier*/` (per-project
TRX, discovery manifests, `summary.json`).

## Not done / next steps

- **No real-device check.** This host has no joystick (`/dev/input` has no device and `/proc/bus/input/devices`
  lists none); every test is synthetic. ragesaq's VKB Gunfighter (2 hats,
  the device this is built for) is the acceptance device, and the flight test that binds hats is the owner's later
  step. The log now prints `hats=N` per device, which is what that readout needs.
- **No hat bindings in the built-in profiles** — deliberate, per the task's out-of-scope rule. ragesaq's preferred
  hat commands are the owner's decision; once made they are four lines in `JoystickBindingResolver.BuiltIn`.
- **Binding screen UI** stays out of scope, as the brief says; `joystick.json` is the only way in, as it was for
  buttons.
- Native's output 4 ("Hat" as head look, `numericValuesNew`'s fifth entry) is still unported.
- Nothing was committed; all changes are in the working tree (`git status` shows the 7 modified files, no new
  files except this report).