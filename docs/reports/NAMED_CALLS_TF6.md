# NAMED_CALLS_TF6 — tests that call game functions by name

## What I did

I checked every reflection-by-name call (`GetMethod("...")`, `GetField("...")`,
`GetProperty("...")`, `Invoke(...)`) in the test files whose class or method carries
`[Trait("Tier", "Live")]` or `"Perf"`. I followed the helper wrappers (`Set`, `Get`,
`Call`, `Pu`, `Field`, `Count`) to the names they receive, and I checked each name
against the built assemblies with a throwaway reflection program (not committed; it
lived in /tmp and loaded the three test projects' output directories). I changed
nothing in `src/`.

Counts:

- 89 test files have both a Live/Perf trait and a named reflection call.
- 606 literal-name lookup sites were extracted from those files.
- 343 of them are `System.Text.Json` document access (`JsonElement.GetProperty`),
  not type reflection; they cannot break from a rename and were left alone.
- 139 sites (a `typeof(X)` or `x.GetType()` receiver, not JSON) were checked by the
  program against the built assemblies: 120 ok, 16 ok via the any-type check (the
  receiver type is only known at runtime), 1 member missing, 1 ambiguous overload
  (checked by hand: fine), 1 arity flag (checked by hand: false positive), and 16
  sites whose type name (`Ship`, `Sector`) resolves to several loaded types; I
  checked all 16 member names against the source by hand (all exist, cited below).
- 29 helper wrappers were traced. Every name they receive exists at runtime on the
  types the tests use (`ActiveBot`, `BotManager`, `FinalePlan`, `FinaleRun`,
  `Game1`, `Server`, ...). The `Game1` field names passed through P695's helpers
  (`_session`, `_ownSim`, `_ownServerClock`, `_shipSendCadence`, `_ownShipSendArmed`,
  `_ownClockConnectionGeneration`, `_shopCatalog`, `_flashTracker`, `_ownSimLastSectorId`,
  `_nowSeconds`, `_ownShipCookie`) were also checked against the source; all exist.

## Broken calls

| Test | Name | What was wrong | Repaired? |
|---|---|---|---|
| `P778ABomberPushLiveTests` (`P778ABomberPushLiveTests.cs:107`, helper `LaunchRange`) | `BotManager.TryWeaponBallistics` | The member no longer exists: it is not in any source file and not on any loaded assembly. The code silently fell back to a reach estimate of 0 (`if (reach is not null && ...)`). | Yes, made it fail loudly with `MissingMethodException`. I do not know what replaced the member, so I did not guess a new name (see below). |
| `P1000CivStrategyLoopbackTests.cs:49` | `ServerConfig.Bots` | The member exists, but the lookup was `?.GetValue(config)` — a null result would skip quietly. | Yes, now throws `MissingMemberException` with a clear message. Note: the old comment said this kept the file runnable on a base revision that lacked the property; per the TF6 brief the quiet skip is now a loud failure, so the file no longer runs on such a base revision. |
| `P1000CivStrategyLoopbackTests.cs:125,128` | `Server.FlushCivStrategy` | The member exists, but both calls were `GetMethod(...)?.Invoke(...)` — quiet skip. | Yes, both now throw `MissingMethodException` when the lookup returns null. |

## Quiet skips (null looked up and skipped without failing)

- `P1000CivStrategyLoopbackTests.cs:49,125,128` — fixed as above.
- `P778ABomberPushLiveTests.cs:107-110` — fixed as above. The test still passes
  because the bomber fixture takes the missile path in `LaunchRange`, so the gun
  branch (and the missing member) is not reached on this data; the failure will now
  surface the moment a fixture needs the gun reach. What the fixture should call
  instead is not clear from the code, so I described it instead of guessing.
- `RunHullMatrixLiveTests.cs:69-79` (`ResultText`) — `prop?.GetValue(result)` inside
  a `try`/`catch` that returns `""`. Listed, not changed: this is a best-effort text
  extractor, the `Content`/`Text` properties were not found on any loaded type, and
  any consumer assertion on an empty string fails loudly on its own. Changing it
  could break a currently passing test, and the brief says not to guess.
- `P777bAlephTriggerPerfTests.cs:232-235` — the old names `ResolveWarpCollisions`
  and `ResolveWarpBombTriggers` no longer exist on `Sector`, but this is not quiet:
  the fallback already throws `MissingMethodException`, and the primary path
  `ResolveAlephCollisions` exists (`src/Allegiance.Core/Model/Sector.cs:4560`).
  No change needed.

## Test runs

Artwork path from `local.env`; `ALLEGIANCE_PLAYER_SETTINGS` pointed at a temporary
`player.json`. None of the repaired tests needs a window.

- `P1000CivStrategyLoopbackTests` — run 3× alone (~19 s per run):
  - `Enabled_strategy_keeps_combat_and_bounded_receipts_on_the_seeded_tape` passed all 3.
  - `Seeded_loopback_off_is_pinned_to_base` failed all 3 with the same digest mismatch
    (expected `06BAB376...`, actual `EFDC6CC4...`, `P1000CivStrategyLoopbackTests.cs:153`).
    I reproduced the identical failure with the unmodified file (checked out from
    HEAD, rebuilt, run), so it is pre-existing and not caused by my repair — the pin
    appears to be from a different artwork or revision. I did not re-baseline it:
    that would be guessing.
- `P778ABomberPushLiveTests.Staged_finale_pushers_contact_the_bomber_and_do_not_slow_the_strike`
  — run 3× alone: passed all 3 (2 m 36 s each).
- The P695 soak test (`Human_flies_for_ten_minutes...`) runs about 10 minutes of real
  time and I changed nothing in that file, so I did not run it.

## Hand-checked members (the 16 the program could not resolve uniquely)

All exist on `Allegiance.Core.Model.Sector` / `Allegiance.Core.Sim.Ship`:
`_warps` (Sector.cs:153), `_asteroids` (Sector.cs:158), `_mineable` (Sector.cs:179),
`NoteHitContact` (Sector.cs:2415, static private), `ResolveAlephCollisions`
(Sector.cs:4560), `_fraction` (Ship.cs:71), `_cloakEmitterActive` (Ship.cs:648),
`UpdateDamageRetreat` (Ship.cs:9602, one `double` parameter; the tests pass `[100d]`),
`DecideMiningOrSelling` (Ship.cs:8166).

Other hand checks:

- `P695HumanShipUpdatesLiveTests.cs:122` `SendPeer` — three overloads exist; the
  call passes the type arguments `[ConnectionId, byte[]]`, which matches the
  `(ConnectionId, Byte[])` overload exactly. Fine.
- `P699bPodLoadTests.cs:123` — the program flagged an arity mismatch, but the actual
  `Invoke` is at line 207 and passes `[ship, sector]`, matching
  `UndockShipState(Ship, Sector)` at `src/Allegiance.Server/Server.Docking.cs:2498`.
  False positive.
- `P695HumanShipUpdatesLiveTests.cs:28-33` — the `Call` helper already fills default
  parameter values, which is the repair the brief describes as done. Confirmed.
- `P918TrainingOrderTests` (repaired in TF2) — its `Set`/`Get` helpers
  (`P918TrainingOrderTests.cs:18-19`) use `!`, so a missing field fails loudly, and
  the names they receive (`_trainingClock`, `_trainingSession`, `_trainingSounds`)
  exist on `Game1`.

## What I did not check

- The 343 `JsonElement` sites and the roughly 60 remaining sites whose receiver the
  program classified as a variable of unknown type (most are JSON documents or
  `GetType()` on data objects whose member names were covered by the any-type check).
- Exact declaring-type binding flags for every helper call site: the names were
  verified to exist at runtime, but not always against the one type the helper binds.
- The arity of `DecideMiningOrSelling` at `ConsoleVerbosityLiveTests.cs:331` (the
  method exists; I did not machine-match the invoke arguments).
- `P778ABomberPushLiveTests.Natural_research_finale_push_counts_evidence_only` alone
  (it shares the repaired `LaunchRange` helper; the staged test was run instead).

## Corrected at the review

- `BotManager.TryWeaponBallistics` does exist (`tools/allegiance-mcp/BotManager.cs:3584`). It is static, and the test looked for instance members only, so it never
  found it. The test now asks for the static member; both `P778ABomberPushLiveTests` pass.
- `Seeded_loopback_off_is_pinned_to_base`: the pinned value was from the time of P1000. Two machines now give the same new value, so it was renewed, with a note on
  what it means.
