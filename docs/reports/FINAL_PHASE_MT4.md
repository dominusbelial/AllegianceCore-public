# MT4 — the bots' two minutes of preparation before the final phase

**The answer in three sentences.** With `finale_prearm_minutes` = 2 the bot driver reserves ten pilots of the side and
sends them to a base to buy the ship for the final attack, but every one of them then walks into the ordinary dock
purchase, which re-picks the ship from the pilot's usual role because the strike flag is still off until the final
phase starts — so the pilot buys its usual fighter and the preparation buys nothing. The order is lost in
`RepickRelaunchLoadout` (`tools/allegiance-mcp/BotManager.TechLoadouts.cs:230-237`), which overwrites the hull
`PrepareFinaleRelaunch` had just chosen (`BotManager.Finale.cs:1171-1185`), and only MA-034's early-strike option has
its own gate for a pre-phase purchase (`BotManager.EarlyStrike.cs:163-176`). A ten-pilot probe with money and full
technology measured 0/10 pilots buying the finale ship with the preparation on, 10/10 after the final phase arms, and
10/10 buying *a* bomber once MA-034's option is on.

Native has nothing like this preparation: its server buys exactly the loadout the client asks for and never picks a
ship for a pilot, and its AI has no per-phase re-armament (see the last section).

No game code was changed. This report is the whole deliverable.

## 1. The path, with `file:line`

| Step | What happens | Where |
|---|---|---|
| Who starts it | `FinalePrearmTick`, called every finale tick before the trigger | `tools/allegiance-mcp/BotManager.Finale.cs:1059` (tick `:970`), body `:550-586` |
| Which clock | the **bot driver's own stopwatch** (`Now()` = `_clock.Elapsed.TotalSeconds`), measured from `run.Created` at finale registration | `BotManager.cs:263`, `BotManager.Finale.cs:312`; window test `now - run.Created` at `Finale.cs:552-553` |
| When | `age >= max(0, afterMinutes - min(prearm, afterMinutes)) * 60`, i.e. 120 s before the configured 30 min | `BotManager.StrikeMass.cs:131-132` |
| Which option | `finale_prearm_minutes` (schema `McpTools.cs:116`, parsed `:1552`), into `ShowcaseFinale.Settings.PrearmMinutes` (`ShowcaseFinale.cs:18`); **default 0 = off** (`ShowcaseFinale.cs:37-39`, `:49`) | as cited |
| Which bots | non-support bots of the side that are already bombers **or** on a research/conquest side, bomber-role first, then by ship id, at most `finale_bombers` (12) | `BotManager.Finale.cs:560-563` |
| What order they get | `FinaleBomberReserved = true` and `FinaleRefitCheckAt = now` only — a legal dock-and-buy trip; no target, no attack | `BotManager.Finale.cs:563`, `:579`, docstring `:546-549` |
| Who flies them to the dock | `TryDriveResearchFinaleRefit` (pre-arm branch), which picks a loadout, checks the price, then drives the pod home | `BotManager.Siege.cs:16-135` (`:20-26` pre-arm, `:87`, `:96-108`, `:109-118`, `:120-134`); ship chosen at the dock by `PrepareFinaleRelaunch` `BotManager.Finale.cs:1138-1211` (`:1171-1185`) |
| Who decides what is really bought | `RelaunchDockedPod` → `RepickRelaunchLoadout` when `TechLoadouts` is on (every combat bot: `BotManager.cs:601`) | `BotManager.Lifecycle.cs:173-254` (`:211`, `:230-236`), `BotManager.TechLoadouts.cs:201-261` (`:220`, `:228-237`) |
| What the final phase then expects | the arm orders the wing and flies only members whose **granted** loadout damages the station; everyone else refits *after* the arm | `BotManager.Finale.cs:443-488`, `:495-544` (`:512-537`); verified grant `BotManager.Lifecycle.cs:277-284` |

Two clocks, not one: the trigger uses `FinaleAge` (`BotManager.EarlyStrike.cs:28-33`), which starts when every side has
seen an enemy base, while the preparation counts from registration. So "two minutes" is approximately, not exactly,
two minutes before the final phase.

## 2. Where the order is lost

Counts are from the probe in section 3 (ten reserved pilots, money and full technology, `finale_prearm_minutes` = 2).

| # | Place that overrides or ignores the order | Where | Count |
|---|---|---|---|
| 1 | **The usual ship choice wins.** `PrepareFinaleRelaunch` sets the strike hull, then `RepickRelaunchLoadout` re-picks from `bot.Role`; during the pre-arm `FinaleBomberActive` is false (`Finale.cs:1198`) and `Role` is still the usual one (only set to `"bomber"` when armed, `:1201`), so `allowRoleFallback: true` / `preserveFinaleFit: false` (`TechLoadouts.cs:231`,`:237`) send the pilot through the civ coverage plan (`:95-98`) and the ordinary role selection (`:228-237`) | `TechLoadouts.cs:230-237` | **10/10 bought the fighter (hull 67), 0/10 the strike hull** |
| 2 | **Only MA-034's option knows about a pre-phase purchase.** `PickEarlyStrikeFit` is the one strike-aware gate in the dock path and it requires `run.Settings.EarlyStrikes` | `BotManager.TechLoadouts.cs:220` → `BotManager.EarlyStrike.cs:163-176` (`:166`) | with the option on: 10/10 bought a bomber (hull 24), still 0/10 the arm's own hull 23 |
| 3 | **One try per pilot.** `ShouldRefit(..., FinalePreparationRefitUsed)` plus the latch at `:110` means a refused or failed trip is never retried inside the window (only reset at a new life / next mission, `Finale.cs:1285`) | `BotManager.Siege.cs:87`, `:110`; `FinaleAssembly.cs:67-68` | not measured (needs a death/refusal run) |
| 4 | **Money.** If the strike cost exceeds the wallet the driver returns without docking and silently opts the pilot out of auto-donate; a refused purchase then buys the previous legal loadout with the leftover budget | `BotManager.Siege.cs:96-108`; `TechLoadouts.cs:211-219` | not measured (probe gives 1,000,000) |
| 5 | **Missing technology or the wrong station type.** The loadout is chosen at the dock the pilot is in or its first home; in the pre-arm only MA-034's option asks a named base that really sells the bomber (`EarlyStrikeShop`), otherwise a base without the bomber yields `null` and the pilot never starts the trip | `BotManager.Siege.cs:91-95`; `BotManager.Finale.cs:629-...` (`SelectFinaleLoadoutAt`) | not measured (garrison dock in the probe) |
| 6 | **Bots already in flight, pods, docking too late.** The refit loop skips pods (`:574`); a pilot that relaunches makes its purchase under `RelaunchAttempts == 0` (`Lifecycle.cs:211`), so a pilot that dies inside the window, or docks a second time, keeps the usual ship; `PrepareFinaleRelaunch` also returns unless `PodDocked` (`Finale.cs:1140`) | `BotManager.Finale.cs:574-575`; `Lifecycle.cs:211` | not measured |
| 7 | **Role with priority.** Support/economy pilots are excluded from the wing entirely, so they never get the order even in a conquest side | `BotManager.Finale.cs:447`, `:456`, `:504`; `BotManager.Support.cs:29` | 0 of the 10 (probe has no support pilot) |
| 8 | **No target seen.** A side with no observed enemy station skips the whole preparation | `BotManager.Finale.cs:557` | 0 (probe sees the garrison) |
| 9 | **Option off, or the finale itself off.** `PrearmMinutes` defaults to 0; and a run with `finale_after_minutes = 0` (the `conquest` preset) is `Enabled == false`, so it never prepares at all | `ShowcaseFinale.cs:18`,`:31`,`:49`; `McpTools.cs:655-656` | — |

## 3. The proof (scratch only, no match)

Probe: `.scratch/mt4-prep/` (a console project outside the tree, `AssemblyName p959-strike-proof` so the bot driver's
internals are visible as they are to the existing proofs). Log and source kept at `~/allegiance-evidence/MT4/`, the
numbers also in `docs/reports/MT4_assets/prearm-probe.csv`.

It builds one real `ConnectionSession` world per pilot with: a conquest mission (`ConquestPercentage = 90`), all
technology, a civ roster, 1,000,000 money, the side's own garrison as dock, an observed enemy garrison, and ten combat
bots (`TechLoadouts = true`, role `fighter`, the deployed shape). It registers a real showcase finale
(`AfterMinutes = 30`, `Bombers = 12`, `PrearmMinutes = 2`), runs the real `UpdateFinales` at 28 min so the real
`FinalePrearmTick` opens the window, then drives the real `RelaunchDockedPod` with the production BUY_LOADOUT sender
replaced by a recorder. No server, no TCP, no match.

```
arm,settings,wing_reserved,bomber_final_attack_hull,bought_bomber_role,bought_fighter_role,chose_final_attack_hull,first_buy_hull
A-prearm-earlystrikes-off,prearm=2min,10,23,0/10,10/10,0/10,67
B-prearm-earlystrikes-on,prearm=2min,10,23,10/10,0/10,0/10,24
C-armed-earlystrikes-off,prearm=2min,10,23,10/10,0/10,10/10,23
```

- **A** — the deployed configuration (preparation on, MA-034's option off): the wing is reserved and ten refits start,
  and all ten pilots buy the usual fighter ("Omni Fighter", hull 67, `role=Fighter` in the purchase line). **0 of 10**
  buy the ship for the final attack.
- **B** — the same preparation with MA-034's option on: ten of ten buy a bomber ("Hvy Bomber", hull 24 with
  SRM Anti-Base 3) — a station-damaging hull, but not the hull the arm itself selects (23, "Stealth Bomber"), because
  that gate has its own ranking.
- **C** — after the arm: ten of ten buy the arm's hull 23 and carry `FinaleBomberActive`.

To re-run (artwork corpus via `local.env`):

```
export ALLEGIANCE_ARTWORK_PATH=<artwork folder> ALLEGIANCE_PLAYER_SETTINGS=$PWD/probe-player.json
~/.dotnet/dotnet build .scratch/mt4-prep/mt4-prep.csproj --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false
~/.dotnet/dotnet .scratch/mt4-prep/bin/Debug/net10.0/p959-strike-proof.dll
```

## 4. The smallest change (not made)

**One condition, in one place.** Let a reserved pilot who is inside the preparation window pick the strike ship at the
dock regardless of MA-034's option: in `RepickRelaunchLoadout` (`TechLoadouts.cs:220`), call the strike gate when
`bot.FinaleBomberReserved && (plan.PrearmAt is not null || bot.FinaleRefitting)` — i.e. drop
`Settings.EarlyStrikes: true` from `PickEarlyStrikeFit`'s guard (`EarlyStrike.cs:166`) — and, for the pre-arm, rank it
with `SelectFinaleLoadout` (the arm's own hull) instead of `SelectEarlyLoadout`. No server, wire or simulation change;
the purchase stays a real dock-and-buy through `BUY_LOADOUT` (`FedSrv/FedSrv.CPP:6174-6190`).

**Put it behind the same option as MA-034** so it can be compared: gate the new condition on
`run.Settings.PrearmMinutes > 0` (P959's existing option) and keep the early-strike branch as it is. Then the A/B is
"prearm 0 vs prearm 2" (today's comparison) plus "prearm 2 with the fix", and with `PrearmMinutes = 0` the spawn call
and the bot settings stay byte-identical, exactly as MA-034 requires.

**Tests that cover it** (all in `tests/Allegiance.ClientCore.Tests/`):
`MA034EarlyStrikeTests.cs` (option off = unchanged spawn/settings, and the strike purchase gate),
`P959FinaleStrikeMassTests.cs` (pre-arm rules and defaults), `P656ShowcaseFinaleTests.cs` (the pod purchase path on a
docked bot), `P961ReachableStrikeTests.cs` (`PrearmMinutes: 2` wing), `P704TechLoadoutTests.cs` (role selection stays
legal). Add one new test in the probe's shape: "ten reserved pilots in the pre-arm window buy the finale hull; with the
option off they buy the usual ship" — that is the measurement above, moved into the suite.

**What else it might affect**

- **Money for miners and defence.** A strike hull costs 250-500 and the preparation already opts the pilot out of
  auto-donate (`Siege.cs:98-107`), so more of each payday stays with the pilots and less reaches the commander; the
  miner/defence pilots are not in the wing, but the treasury they donate to is.
- **Dogfights.** Bombers with anti-base missiles fight worse for the two minutes before the trigger; MA-034 measured
  60 % fewer ships lost when bombers replaced fighters.
- **The wave itself.** Slightly more of the wing will be truly ready at the arm (`ArmFinaleWing` `:512-537`), which
  changes the "refits after the arm" share in the `[strike] ... ready= refits=` line the rig reads.
- **Nothing in the server**: prices, `CanBuy`, technology and the dock legality are unchanged.

## 5. Does the original have anything like this preparation?

**No.** Native has no showcase finale and no per-phase re-armament:
- the server buys exactly what the client requests (`FedSrv/FedSrv.CPP:6174-6190`, `:6247-6254`) — it never picks a
  ship for a pilot;
- native's AI is Wopr's three strategies (`Wopr/Strategies/ConnectToGame.cs`,
  `ScoutExploreMap.cs`, `CommanderResearchAndExpand.cs`) and it buys a **default** loadout at the station
  (`Wopr/Strategies/ConnectToGame.cs:158-247`, `BuyDefaultLoadout` at `:222`) with no finale, no bomber wing and
  no preparation step;
- native's conquest end condition is "a side that lost all its restart stations" (`FedSrv/fsmission.cpp:3697-3714`).

The preparation, its clock, its wing and the strike are **port policy** (P959/P801/P733), like the finale itself. So
this fault exists only in the port's bots, and a change here cannot break native parity.

## 6. What I did not check

- No full match: causes 3 (one try), 4 (money), 5 (station type/technology), 6 (pods, in flight, late docking) and 7
  (support exclusion) are read from the code and are **not** measured.
- I did not run the solution build, the fast suite, `tools/build-tools.sh` or an AOT publish (brief limit). Only the
  probe project and the projects it references were built; nothing in the tree was edited, so the tree builds as it
  did.
- The defect shows up in the driver's own configuration only; I did not measure how much processor time the change
  costs, nor whether the earlier MA-034 "fewer dogfights" effect grows.

### One-line finds (not followed up)

- The preparation window runs on the bot process's wall clock while the trigger runs on the "both sides have seen a
  base" clock, so the lead is not exactly the configured two minutes (`Finale.cs:552` vs `EarlyStrike.cs:28-33`).
- `finale_prearm_minutes` is off by default, and the source records that only the rig A/B sets it (proposed 2)
  (`ShowcaseFinale.cs:37-39`, parser default `McpTools.cs:1552`), so the deployed defaults prepare nothing at all.
