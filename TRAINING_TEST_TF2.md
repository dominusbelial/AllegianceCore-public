# TF2 — repair a broken training test

## The fault and the error

`P918TrainingOrderTests.Trainee_side_departure_and_mission_exit_retire_slots_and_registered_recipes`
(Classic and Modern) called the server's private `LeaveSideForSwitch` through
reflection with 4 values. The method takes 5 parameters —
`src/Allegiance.Server/Server.Lobby.cs:2713`:

```csharp
private void LeaveSideForSwitch(Mission mission, Ship ship, short oldSideId, QuitSideReason reason, bool converting = false)
```

Reflection does not fill in default parameter values, so the call threw. The
brief was accurate about the code. First run, both styles failed with:

```
System.Reflection.TargetParameterCountException : Parameter count mismatch.
Stack Trace:
   at System.Reflection.MethodBaseInvoker.ThrowTargetParameterCountException()
   at System.Reflection.RuntimeMethodInfo.Invoke(Object obj, BindingFlags invokeAttr, Binder binder, Object[] parameters, CultureInfo culture)
   at Allegiance.ClientCore.MonoGame.Tests.P918TrainingOrderTests.Trainee_side_departure_and_mission_exit_retire_slots_and_registered_recipes(HudStyle style) in <repo>/tests/Allegiance.ClientCore.MonoGame.Tests/P918TrainingOrderTests.cs:line 224
Failed!  - Failed:     2, Passed:     0, Skipped:     0, Total:     2
```

## The fix

`tests/Allegiance.ClientCore.MonoGame.Tests/P918TrainingOrderTests.cs:233` now
passes the fifth value (`false`, the current default, so behaviour is unchanged):

```csharp
leave.Invoke(server, [c.Host.Mission, c.Host.PlayerShip, (short)0, QuitSideReason.SwitchingSides, false]);
```

The test then passed with no further changes — the game is right, the test was
wrong. No game code was touched.

## Making the call safer

The same file (`:227-232`) now checks the signature before invoking, so a new
or removed parameter gives a clear message instead of
`TargetParameterCountException`:

```csharp
var leave = server.GetType().GetMethod("LeaveSideForSwitch", BindingFlags.Instance | BindingFlags.NonPublic)!
    ?? throw new InvalidOperationException("Server.LeaveSideForSwitch no longer exists; update this test.");
if (leave.GetParameters().Length != 5)
    throw new InvalidOperationException(
        $"Server.LeaveSideForSwitch now takes {leave.GetParameters().Length} parameters; " +
        "this test passes 5 (mission, ship, oldSideId, reason, converting). Update the call.");
```

One local guard in this test only; no framework.

## Scan for more of the same

Method: a script indexed every method definition in `src/`, `tests/` and
`tools/` (parameter counts), then paired every `GetMethod("Name")` in the test
projects with its `.Invoke(` site (via the assigned variable or the call chain)
and compared the value count. `GetMethod(nameof(...))` calls were checked
separately by hand.

**Checked: 89 `GetMethod`→`Invoke` call sites plus 9 `nameof`-based calls.**
79 matched exactly. 10 were flagged by the script; every one was opened and
verified by hand — **none is actually broken**, so there was nothing else to
repair. The flags and their dispositions:

| Test site | Method | Script said | Reality (opened and checked) |
|---|---|---|---|
| `tests/Allegiance.ClientCore.Tests/ClientWalletLiveTests.cs:106` | `SetAutoDonate` | 2 vals vs 4 params | False positive: two helpers in the file both use `var m`, so the scanner paired the wrong invoke. Real call passes 4 (`:109`); def is 4 params (`src/Allegiance.Server/Server.Economy.cs:38`). Fits. |
| `tests/Allegiance.ClientCore.Tests/ClientWalletLiveTests.cs:117` | `OnPayday` | 4 vals vs 2 params | Same `var m` collision. Real call passes 2 (`:120`); def is 2 params (`src/Allegiance.Server/Server.Economy.cs:1259`). Fits. |
| `tests/Allegiance.Core.Tests/P847MissionRulesCertifyTests.cs:378` | `MoveToTeamLobby` | 1 val vs 3 params | False positive: `var mi` used twice in the file. Real call passes 3 (`:381`); def is 3 params (`src/Allegiance.Server/Server.Lobby.cs:2674`). Fits. |
| `tests/Allegiance.Core.Tests/P847MissionRulesCertifyTests.cs:440` | `RestockOnDock` | 3 vals vs 1 param | Same `var mi` collision. Real call passes 1 (`:443`); def is 1 param (`src/Allegiance.Server/Server.Docking.cs:1932`). Fits. |
| `tests/Allegiance.ClientCore.Tests/P778ABomberPushLiveTests.cs:108` | `TryWeaponBallistics` | variable `args`, no `src/` def | Def lives in `tools/allegiance-mcp/BotManager.cs:3584` (5 params: `short` + 4 `out`). `args = [gun, 0f, 0f, 0f, false]` (`:107`) = 5. Fits. |
| `tests/Allegiance.ClientCore.Tests/BotFixRegressionTests.cs:469` | `TryCsPose` | variable `poseArgs` | Def `tools/allegiance-mcp/BotManager.cs:2548` (4 params). `poseArgs = [cs, (short)1, null, null]` (`:468`) = 4. Fits. |
| `tests/Allegiance.Core.Tests/NpcWingmanLeadLiveTests.cs:185` | `Ship.SolveForLead` | variable `args` | Def `src/Allegiance.Core/Sim/Ship.cs:7498` (4 params, last `out Vector3`). `args = new object[] { target, weapon, skill, null! }` (`:187`) = 4. Fits. |
| `tests/Allegiance.Core.Tests/P708ShipUpdateTests.cs:125` | `Ship.SolveForLead` | variable `solveArgs` | Same def. `solveArgs = [target, expected.Weapons[0], .5f, default(Vector3)]` (`:126`) = 4. Fits. |
| `tests/_shared/P1125TargetFixture.cs:114` | `Game1.ComputeLeadIndicators` | variable `args` | Def `src/Allegiance.ClientCore.Game/Game1.TargetHud.cs:692` (5 params, two `out`). `args = [View, Projection, Eye, null, null]` (`:115`) = 5. Fits. |
| `tests/Allegiance.ClientCore.MonoGame.Tests/P785TrainingHandlerTests.cs:120` | `DrawTrainingCallout` | variable `args` | False positive: this test never invokes the method — it only asserts `NotNull` and `DeclaringType` (`:121-129`). The flagged invoke belongs to a later, unrelated test in the file. |

The `nameof` calls (`StarmapClickGotoTests.cs:145`, `LockBracketStyleTests.cs:85`,
`Skins/P1042bScreenChromeTests.cs:193`, `Skins/P1042cScreenChromeTests.cs:241`,
five in `P1047ProfileStorageTests.cs:14-18`) are metadata assertions
(`GetParameters`, `DefaultValue`, `NotNull`) with no `Invoke`; four of them
actually guard signatures against change. All fit today.

Related calls that the first (count-only) pass flagged and the corrected pass
cleared, all verified to fit: `TryJoinSide` (2/2), `DeclareGameOver` (3/3),
`BroadcastKillShip` (6/6, e.g. `tests/Allegiance.Core.Tests/PlayerScoreCombatScoringTests.cs:253`
vs `src/Allegiance.Server/Server.Combat.cs:1847`), `UndockShipState` (2/2,
`tests/Allegiance.Core.Tests/P699bPodLoadTests.cs` invoke pair vs
`src/Allegiance.Server/Server.Docking.cs:2498`), `SpawnNpcShip` (5/5),
`TryWriteHead`, `SendGuaranteedCoalescing`, `UpdateFinales`, `RelaunchDockedPod`,
`SelectFinaleLoadout`, `EmbedTextures`, `MemberwiseClone` (BCL `Object`),
`MaybeUseDispensers` (test-local, 3/3).

## Tests run

`ALLEGIANCE_ARTWORK_PATH` from `local.env`; `ALLEGIANCE_PLAYER_SETTINGS` set to
a temporary `player.json` so the real profile is untouched. Only
`Allegiance.ClientCore.MonoGame.Tests` was built (0 warnings, 0 errors).

`P918TrainingOrderTests` (the whole class — 8 tests × Classic/Modern = 16
cases), run 3 times alone: **16/16 passed each run** (runs 1, 2, 3).

No other test files were changed, so no other tests were run. No fast suite,
no bot matches, no `tools/build-tools.sh`, no AOT publish (per the brief).

## Not checked / other finds (one line each)

- Types of the 79 count-matched values were not machine-checked (only counts,
  plus manual type review of every flagged site); a same-count type swap would
  not be caught by this scan.
- `GetMethod` results used through indirection (passed to a helper, stored in
  a collection) may escape the pairing scan; the 369 raw `GetMethod` mentions
  include many metadata-only uses that were not each opened.
- `GetField`/`GetProperty` reflection was out of scope per the brief.
- `BotManager` lives in `tools/allegiance-mcp/`, not `src/` — a src-only scan
  would miss its six reflection call sites above; worth knowing for future scans.
- `P778ABomberPushLiveTests.cs:108` tolerates a missing `TryWeaponBallistics`
  silently (`if (reach is not null ...)`), so a future rename would degrade the
  test's reach estimate quietly instead of failing.