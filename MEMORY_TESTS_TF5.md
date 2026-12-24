# TF5 — memory tests that the garbage collector can disturb

Guard: `tests/Allegiance.ClientCore.MonoGame.Tests/NoGcAllocationWindow.cs` (16 MB reservation, one warmed
measurement, empty assertion outside the window, class in the nonparallel `AllocationMeasurement` collection).

## What changed

- Guard linked into `tests/Allegiance.Core.Tests/Allegiance.Core.Tests.csproj` (one line, same pattern as
  `tests/Allegiance.ClientCore.Tests/Allegiance.ClientCore.Tests.csproj:36` and
  `tests/Allegiance.ClientCore.Game.Browser.Tests/Allegiance.ClientCore.Game.Browser.Tests.csproj:14`).
  Core.Tests files that now use it import `Allegiance.ClientCore.MonoGame.Tests`.
- 24 files / 28 measurement sites wrapped: the warm-up, the frames and the measured delta are unchanged; only the
  two `GetAllocatedBytesForCurrentThread()` reads and the frame loop sit inside the guard; output and assertions
  stay outside.
- Classes that had no nonparallel collection got `[Collection(AllocationMeasurementCollection.Name)]`
  (RSH03TapeTests, P1129PodNavigationTests, P766SimDrillSpinTests, P994GunfireBatchTests, P817NativeGotoPlanTests,
  Hud20ArtGapsTests, NG4CEngineGlowTests, P1096HudTextLayoutTests, P781TeleportSparkTests, MA039MatchRecordingTests,
  P789ShowcaseScoreTests). Classes already in `LiveNetwork`, `P1125`, `DecisionSnapshotFlag` or `Training` keep
  their collection.
- `src/` untouched.

## Brief vs code

- The brief says `Training` has no nonparallel definition. It has one: `tests/Allegiance.ClientCore.Tests/
  TrainingTestCollection.cs:11` — `[CollectionDefinition("Training", DisableParallelization = true)]`, linked into
  MonoGame.Tests at `Allegiance.ClientCore.MonoGame.Tests.csproj:69`. So `JetConsoleTests` (Training) needed no
  move; no serialisation was dropped anywhere.
- `tests/_shared/P1125TargetTests.cs:7` defines `P1125` with `DisableParallelization = true`; the `_shared` classes
  in that collection are already serial.
- The guard class is shared by four projects through csproj links, not copied.

## Table (57 files that read the GC counter without the guard)

"exact" = the measured number must be 0 (or one fixed value); "tolerant" = a budget or a comparison.

| file | kind | changed | why |
|---|---|---|---|
| MonoGame.Tests/Hud11LayoutPerfTests.cs | tolerant | no | bytes/frame compared with a 4 KB slack (`:87`) |
| MonoGame.Tests/Hud12bReviewFixTests.cs | tolerant | no | `< 1024` budgets (`:60`, `:115`) |
| MonoGame.Tests/Hud13RadarBracketTests.cs | tolerant | no | per-frame average returned for a budget (`:156`) |
| MonoGame.Tests/Hud14ClassicGaugeTests.cs | tolerant | no | `< 8192` budgets (`:322`, `:336`) |
| MonoGame.Tests/Hud16RadarIconTests.cs | tolerant | no | min-of-rounds average, budgeted (`:249`) |
| MonoGame.Tests/Hud20ArtGapsTests.cs | exact | **yes** | `Assert.Equal(0, allocated)` ×2 (`:210`, `:231`) |
| MonoGame.Tests/Hud21TargetModelPreviewTests.cs | exact | no | retry-until-zero loop (`:584`); needs a block rewrite |
| MonoGame.Tests/MA027CockpitInteriorTests.cs | exact | no | retry min-of-rounds loop (`:242-246`) |
| MonoGame.Tests/MA028CockpitDisplayTests.cs | exact | no | retry min-of-rounds loop (`:183-187`) |
| MonoGame.Tests/NG4CEngineGlowTests.cs | exact | **yes** | `Equal(0)` (`:256`) |
| MonoGame.Tests/P1096HudTextLayoutTests.cs | exact | **yes** | `Equal(0)` (`:126`) |
| MonoGame.Tests/P1154TrailAnchorTests.cs | exact | no | retry-until-zero loop (`:377`) |
| MonoGame.Tests/P781TeleportSparkTests.cs | exact | **yes** | `Equal(0)` ×2 (`:261`, `:294`) |
| MonoGame.Tests/P836HudLevelTests.cs | exact | no | retry min-of-rounds loop (`:397`) |
| MonoGame.Tests/Skins/HudSkinSwitchingTests.cs | exact | **yes** | `Equal(0)` (`:211`) |
| MonoGame.Tests/Skins/JetAmberPaletteTests.cs | tolerant | no | bytes/frame returned to the caller (`:340`) |
| MonoGame.Tests/Skins/JetConsoleTests.cs | exact | **yes** | `Equal(0)` (`:958`) |
| MonoGame.Tests/Skins/JetRadarTests.cs | tolerant | no | `< 32 KB` (`:173`) |
| Core.Tests/BroadcastSnapshotLoopbackTests.cs | tolerant | no | producer bytes/tick recorded as evidence (`:408`) |
| Core.Tests/BroadcastTelemetryTests.cs | exact | **yes** (1 of 2) | `Equal(0)` (`:107`); the helper at `:258` feeds a relative comparison |
| Core.Tests/Determinism/RSH03TapeTests.cs | exact | **yes** | `Equal(0)` (`:372`) |
| Core.Tests/Determinism/RSH05ReplayTests.cs | exact | **yes** | `Equal(0)` (`:254`) |
| Core.Tests/MA041MovementReportTests.cs | exact | no | measured in a warm-up-then-measure helper (`:414-426`) |
| Core.Tests/MA042GameTermsTests.cs | tolerant | no | `< 4096` (`:125`) |
| Core.Tests/MA043HitLocationTests.cs | exact | no | helper `Measure()` measured twice (`:362-371`) |
| Core.Tests/P1129PodNavigationTests.cs | exact | **yes** | `Equal(0)` (`:37`) |
| Core.Tests/P766SimDrillSpinTests.cs | exact | **yes** | `Equal(0)` (`:368`) |
| Core.Tests/P777bAlephTriggerPerfTests.cs | exact | no | min over rounds mixed with timing (`:199-213`) |
| Core.Tests/P780PodRescueProbeTests.cs | exact | **yes** | `Equal(0)` ×2 (`:380`, `:390`) |
| Core.Tests/P817NativeGotoPlanTests.cs | exact | **yes** | `Equal(0)` ×3 (`:241`, `:261`, `:268` area) |
| Core.Tests/P869bReviewTests.cs | exact | no | inside a per-scenario loop (`:43-46`); needs a block rewrite |
| Core.Tests/P907SchedulingMetricsTests.cs | exact | **yes** | `Equal(0)` (`:23`) |
| Core.Tests/P990BroadcastLaneTelemetryTests.cs | exact | **yes** (1 of 3) | `Equal(0)` (`:167`); the other two accumulate perf counters |
| Core.Tests/P991ShipStatusChangeGateTests.cs | exact | no | `Equal(0)` (`:486`) — ran out of time |
| Core.Tests/P994GunfireBatchTests.cs | exact | **yes** | `Equal(0)` (`:223`) |
| Core.Tests/PipelineCostTests.cs | tolerant | no | bytes/tick written to a JSON budget (`:210`) |
| Core.Tests/Transport/P1101IngressTests.cs | tolerant | no | `< 24 * 256` (`:167`) |
| Core.Tests/Transport/P661EgressAccountingTests.cs | exact | no | retry min-of-rounds loop (`:139-145`) |
| Core.Tests/Transport/P670SendStallTests.cs | exact | **yes** | `Equal(0)` (`:267`) |
| Core.Tests/Transport/RSH02JournalTests.cs | tolerant | no | per-packet budgets (`:225`, `:235`) |
| Core.Tests/UpdateCadenceTests.cs | exact | **yes** | `Equal(0)` ×2 (`:50`, `:210`) |
| ClientCore.Tests/BotFixRegressionTests.cs | tolerant | no | bytes/ship budget (`:507`) |
| ClientCore.Tests/DecisionSnapshotAllocationTests.cs | tolerant | no | bytes/ship budget (`:104-106`) |
| ClientCore.Tests/MA039MatchRecordingTests.cs | exact | **yes** | `Equal(0)` (`:440`) |
| ClientCore.Tests/P1104bRaidManagerTests.cs | tolerant | no | allocation samples, not a zero assertion (`:367`) |
| ClientCore.Tests/P789ShowcaseScoreTests.cs | exact | **yes** | `Equal(0)` (`:140`) |
| ClientCore.Tests/P911TrainingArenaTests.cs | exact | no | `Equal(0)` (`:213`) — ran out of time |
| ClientCore.Tests/P913ServerConsoleTests.cs | exact | **yes** | `Equal(0)` (`:277`) |
| Browser.Tests/P1069EngineSceneTests.cs | exact | no | retry-until-zero loop (`:268`) |
| Browser.Tests/P1131BSceneTests.cs | exact | **yes** | `Equal(0)` (`:49`) |
| _shared/P1124HudInfoTests.cs | exact | no | failure diagnostics re-measure per step (`:77-91`) |
| _shared/P1125TargetTests.cs | exact | no | already opens a raw `GC.TryStartNoGCRegion(16 MB)` at `:196` |
| _shared/P1126RadarTests.cs | exact | **yes** | `Equal(0)` ×2 (`:52`, `:78`) |
| _shared/P1127ChatTests.cs | exact | no | diagnostics re-measure per step (`:99-108`) |
| _shared/P1129HudFrameTests.cs | exact | no | diagnostics re-measure per step (`:106-114`) |
| _shared/P1130CommandsTests.cs | exact | **yes** | `Equal(0)` (`:116`) |
| _shared/P1131CommandViewTests.cs | exact | no | four compressed one-line bodies (`:104-105`, `:128-129`, `:148-149`, `:159`) |

Files already using the guard (unchanged): P1066BrowserSceneTests, P1066NativeSceneTests, MA016VoiceCaptionTests,
P804ClientLeadTests, Hud18TargetPaneTests, P828RadarLabelDeclutterTests, JetTargetLockTests, JetFlightSymbologyTests,
JetSkinScaffoldTests, JetStoresCautionTests, P1042*ScreenChrome/ScreenBoundary, P902SoundTemplateTests,
P985RemoteTimelineTests, NoGcAllocationWindowTests.

## Other finds (one line each)

- The 16 MB reservation was never raised; every wrapped measurement stayed well inside it.
- `P1069EngineSceneTests`, `Hud21TargetModelPreviewTests`, `P1154TrailAnchorTests`, `MA027`, `MA028`, `P836`,
  `P661` retry rounds until one reads zero — the workaround the guard exists to remove; each needs the loop body
  rewritten as one guarded block.

## Verification

Logs: `~/allegiance-evidence/TF5/` (`build.log`, `core-changed.log`, `repeat.log`).

- Builds — 4 touched test projects (`Allegiance.Core.Tests`, `Allegiance.ClientCore.MonoGame.Tests`,
  `Allegiance.ClientCore.Tests`, `Allegiance.ClientCore.Game.Browser.Tests`): 0 warnings, 0 errors.
  Commands used `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`.
- Changed classes, all together, three passes:
  - Core.Tests 159 tests — pass, pass, pass.
  - MonoGame.Tests 141 tests — pass, pass, pass.
  - ClientCore.Tests 34 tests — pass, pass, pass.
  - Browser.Tests 4 tests — pass, pass, pass.
- Alone: only `P1129PodNavigationTests` was run 3× alone (pass 3/3). The other changed tests were not run
  one-by-one; the three passes above ran each changed class together. Not checked at all: the fast suite, bots,
  AOT, and the unchanged files listed in the table.

## Unfinished

- Files marked "no" above with an exact assertion were left for a later pass: P991ShipStatusChangeGateTests,
  P911TrainingArenaTests, P869bReviewTests, the retry-loop tests (P1069, Hud21, P1154, MA027, MA028, P836, P661,
  MA041, MA043, P777b), the retry/helper files, and the four diagnostic-style `_shared` tests (P1124, P1127,
  P1129HudFrame, P1131CommandView).
- No run was made of the whole assemblies outside the changed class filters.

## Corrected at the review

Four classes opened the guard but could run beside others, because `[Collection]` stood on another class of the same file: `P780PodRescueProbeTests`,
`BroadcastTelemetryUnitTests`, `P990BroadcastLaneTelemetryTests` and `UpdateAgeMetricsTests`. They are in `AllocationMeasurement` now, and a script checked every
class that opens the guard.
