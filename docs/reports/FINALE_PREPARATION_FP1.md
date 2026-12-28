# FP1 — the preparation before the final phase now buys the ship it chose

`FINAL_PHASE_MT4.md` measured the fault: with `finale_prearm_minutes` above 0 the driver reserves ten pilots and
sends them to a dock to buy the ship for the final attack, but every pilot then walks into the ordinary purchase,
which re-picks the ship from the pilot's usual role. Ten of ten reserved pilots bought their usual fighter.

The change is in the bot driver only — no `src/`, no server, no wire, no simulation, no native rule.

## What changes

Two lines of behaviour, one choice:

| Where | What |
|---|---|
| `tools/allegiance-mcp/BotManager.Finale.cs:1141-1148` | New `FinalePreparationLoadout`: **one** choice for a reserved pilot — `SelectEarlyLoadout` while MA-034's option is on and the finale has not started, `SelectFinaleLoadout` (the arm's own hull, turret-carrier split for a lone wolf) otherwise. This is the expression `PrepareFinaleRelaunch` already used. |
| `BotManager.Finale.cs:1184` | The relaunch order now calls that helper instead of spelling the choice out. Same result, one source of truth. |
| `BotManager.EarlyStrike.cs:181-196` | New dock gate `PickFinalePreparationFit`: a reserved pilot whose preparation window is open buys that ship. It is `null` — the pilot buys its usual ship, as before — when the finale is already armed or the run rotated, when `finale_prearm_minutes` is 0 (`ShowcaseFinale.cs:18,49`; window test `BotManager.StrikeMass.cs:131-132`), when the plan has no window open and the pilot is not refitting, when the target type is unknown, when the selection fails (technology/station: the dock type and the side's real techs are gated inside the selectors, `BotManager.Finale.cs:629-697`), or when the strike costs more than the shop budget (money). |
| `BotManager.TechLoadouts.cs:221` | The dock purchase asks MA-034's gate first (`:220`, unchanged) and then this one, before the ordinary role re-pick (`:230-238`). |

Nothing else in the driver changed: the refusal fallback to a previous legal loadout (`TechLoadouts.cs:211-215`),
the money opt-out and the trip check (`BotManager.Siege.cs:91-108`), the reservation set (`BotManager.Finale.cs:550-586`)
and the defaults are untouched. The purchase is still a real dock-and-buy through `BUY_LOADOUT`
(`BotManager.Lifecycle.cs:212,231-237,252-254`), which the native server honours exactly as requested
(`FedSrv/FedSrv.CPP:6174`, `:6186-6187`).

Not done as MT4 section 4 literally proposed: `PickEarlyStrikeFit`'s own guard was **not** loosened (dropping
`Settings.EarlyStrikes` there would send a prearm-only side through MA-034's ranking and change MA-034's tested
contract, `tests/Allegiance.ClientCore.Tests/MA034EarlyStrikeTests.cs:190-210`). A separate gate beside it keeps
MA-034 byte-identical and answers the brief's scope 2.

## Before and after counts

Ten reserved pilots, conquest mission, all technology, the side's own garrison as dock, one observed enemy garrison,
the deployed combat bot shape (`BotManager.cs:601`) and a real `ConnectionSession` world per pilot.

| Case | Before (MT4 probe, `~/allegiance-evidence/MT4/run-1.log`) | After (FP1 suite) |
|---|---|---|
| `finale_prearm_minutes` = 2, wallet 1,000,000 | **0/10** bought the finale hull `23` "Stealth Bomber"; 10/10 bought the usual fighter `67` "Omni Fighter" | **10/10** buy the finale hull `23` (cost 250, SRM Anti-Base 3 ×2); 0/10 the fighter |
| default 0, wallet 1,000,000 | 10/10 the usual fighter `67` | 10/10 the usual fighter `67` — identical |
| 2 with MA-034's option also on | 10/10 hull `24` "Hvy Bomber" (its own ranking), 0/10 the arm's hull | 10/10 hull `24`, 0/10 hull `23` — identical |
| after the final phase armed | 10/10 hull `23`, `FinaleBomberActive` | 10/10 hull `23`, identical to a run with the option at 0 |
| 2, wallet one unit below the price (499) | not measured | the usual cheaper fighter `588` "Adv Fighter", the same purchase a run with the option at 0 makes — the strike is refused, not forced |

The counts come from the suite's own assertions and log lines in `~/allegiance-evidence/FP1/` (see below); the
"before" column is the probe log the report MT4 left behind. Both used the same corpus (garrison type 10, civ 25).

## Which option wins when both are on

**MA-034's early strike wins.** Its dock gate is tried first (`BotManager.TechLoadouts.cs:220-221`) and its own
pre-phase condition is met (`BotManager.EarlyStrike.cs:164-176`), so its ranking (`SelectEarlyLoadout`, hull 24 in this
corpus) decides. The preparation agrees with it rather than competing: while MA-034's option is on and the finale has
not started, the preparation's own choice *is* `SelectEarlyLoadout` (`BotManager.Finale.cs:1145-1147`), so the pilot
that reaches the dock either way buys the same ship. In a long run MA-034 is usually the earlier actor too — its
`PrepareEarlyStrike` sets the shared `plan.PrearmAt` at its first check (`BotManager.EarlyStrike.cs:121`), and the
2-minute window skips a side whose plan already has one (`BotManager.Finale.cs:557`). The final phase itself still
buys the arm's hull `23` in both configurations.

## Tests (`tests/Allegiance.ClientCore.Tests/FP1FinalePreparationTests.cs`)

The MT4 measurement, moved into the suite: a real `ConnectionSession` world per pilot, a real showcase finale
registered through `RegisterFinale`, the real `UpdateFinales` tick at 28 minutes (so `FinalePrearmTick` opens the
window), the real `RelaunchDockedPod` purchase with the production `BUY_LOADOUT` sender replaced by a recorder, and
`TechLoadouts = true` with a real wallet.

- `FP1_The_dock_keeps_the_ship_the_preparation_chose(2)` — ten reserved pilots; the purchase equals the hull the
  relaunch order chose and the arm's `SelectFinaleLoadout` hull (23); 0 pilots buy the usual fighter.
- `..._(0)` — the default: the window never opens, nobody is reserved, all ten buy the usual fighter `67`.
- `FP1_One_short_of_the_price_falls_back_to_the_ordinary_ship_as_before` — the gate returns the strike at its price
  and refuses one unit short; through the real purchase path that wallet buys exactly the purchase a run with the
  option at 0 makes, never the finale hull.
- `FP1_Both_options_on_leave_MA034s_early_strike_choice_in_charge` — both options on: the purchase is MA-034's hull,
  not the arm's.
- `FP1_After_the_final_phase_starts_the_purchases_are_the_old_ones` — after the arm, the purchases are identical to
  a run with the option at 0, and all ten are the arm's hull.

Each of these, and the tests the brief names, was run three times alone (`--no-build`, `~/.dotnet/dotnet test`,
`ALLEGIANCE_ARTWORK_PATH=<artwork folder>`, `ALLEGIANCE_PLAYER_SETTINGS` a scratch `player.json`), logs in
`~/allegiance-evidence/FP1/`:

| Filter | Runs | Result |
|---|---|---|
| `FP1_` | 3 | 5/5 passed each run |
| `MA034EarlyStrikeTests` | 3 | 30/30 |
| `P959FinaleStrikeMassTests` | 3 | 14/14 |
| `P656ShowcaseFinaleTests` | 3 | 24/24 |
| `P961ReachableStrikeTests` | 3 | 13/13 |
| `P704TechLoadoutTests` | 3 | 8/8 |
| `P1000` | 3 | 15/15 |

No test that records bot decisions changed with the option at 0: the option-0 purchases are the ordinary path's,
and the tests above (all of which were green before the change) stay green.

## What is not checked

- No full solution build, no fast suite, no bot match, no `tools/build-tools.sh`, no AOT publish (brief limits). I
  built only `tests/Allegiance.ClientCore.Tests` (which builds the driver, `src/Allegiance.ClientCore`,
  `src/Allegiance.Core`, `src/Allegiance.Bot`) — 0 warnings, 0 errors — and ran only the filters above.
- **No live or rig run.** Whether a real wave now arms with more pilots already carrying the strike hull
  (`ArmFinaleWing`, `BotManager.Finale.cs:495-544`), and what it costs the dogfight before the trigger, is not
  measured here; MA-034's report measured 60 % fewer ships lost when bombers replaced fighters.
- An unaffordable strike is checked at the dock gate and through the purchase, **not** through the driver's own trip
  decision (`BotManager.Siege.cs:96-108`), which still refuses the trip before docking; a wallet that drops between
  the trip and the dock is covered only by the gate.
- Deaths, pods, a second dock visit and a station that does not sell the bomber are not re-measured; MT4 read them
  from the code (its causes 3-6) and this change does not touch them — except that a pilot refused by the money gate
  keeps the usual purchase exactly as before (asserted).
- `preferTurretCarrier` is exercised only as the corpus decides it; the bot-gunner split itself is P814b's, not this
  task's.

### One-line finds (not followed up)

- The preparation window runs on the driver's own stopwatch from registration (`BotManager.Finale.cs:552`), while the
  trigger runs on `FinaleAge` (both sides seen a base, `BotManager.EarlyStrike.cs:28-33`), so "two minutes" is
  approximate.
- MA-034 and P959 share `plan.PrearmAt`, so with both options on the earlier actor's reservation wins the field
  (`BotManager.EarlyStrike.cs:121` vs `BotManager.Finale.cs:557`); the dock now agrees with whichever prepared.
- `finale_prearm_minutes` is still 0 by default, so the deployed default prepares nothing; the fix only pays off in a
  run that sets it (the rig A/B proposed 2).
