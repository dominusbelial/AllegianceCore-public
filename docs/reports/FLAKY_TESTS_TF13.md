# FLAKY_TESTS_TF13 — the chased bot that sometimes drops no mine

`P877MineDamageLiveTests.Chased_bot_wake_mine_damages_pursuer`
(`tests/Allegiance.ClientCore.Tests/P877MineDamageLiveTests.cs`). No commit; the changes are in the working tree.
I built only that test project and ran only that test (plus its own on-demand trace), as the brief limits.

## Cause: the two seats raced, so the bot could be given the pursuer's ship

Not the bot's rule and not the game — the test assumed the order the two clients log on in.

* The server hands out seats in LOGON order: `PendingSideSelect.JoinSeq` exists exactly so the side-select drain
  seats peers "in the order they LOGGED ON … keeping round-robin sides and injected ShipSpawner ordering
  deterministic" (`src/Allegiance.Server/Server.Lobby.cs:1123-1127`; the seat itself is
  `CompleteSideSelection` → `AssignShip`, `Server.Lobby.cs:4885-4958`).
* The test's own spawner assigns a role, not a player: spawn #0 = the pursued scout in the FRONT slot, spawn #1 =
  the pursuer 400 u astern (`P877MineDamageLiveTests.cs:63-88`). So the roles follow the *spawn* order.
* The test logged both peers on at once and only then waited for both ships (`…:98-105`, before the fix), so the two
  logons raced: when the pursuer's arrived first it took spawn #0, and the bot was seated on the REAR ship.

The failing run (run 39 of 60, 4 copies side by side) shows exactly that in the trace:

```
bot session ship 8099 pos z=1328 (= the rear slot) hull=1.000 loadout=[223@0:1]   <-- the gun, not the dispenser
bot's view of 8098 pos z=928  (= the front slot) hull=0.300  dotFwd=+400 (AHEAD, not behind)  pursuit=none
```

1000 decision ticks, `escape=false` on every one: the ship the bot flew was never damaged and never had a pursuer
behind it, so no mine was ever requested. The damaged, mine-carrying ship 8098 was the *other* client's. Hence
"the chased bot never dropped a wake mine" (28.7 s, the whole loop budget).

The suspects the brief named, checked per decision tick (distance and direction of the pursuer, own hull share,
mines left, cooldown; print with `TF13_TRACE=1`):

* stale views — not the cause. In healthy runs the decision read the pursuer within 0 to 6 u of the server's own
  pose, opening speed 0.00 to 1.25 m/s (tolerance 5), own hull 0.300 throughout, dispenser 59 at mount 0 with
  amount 1 and fraction 240 (= `FullyMounted`), cooldown satisfied; the drop went out on the first decision tick.
* hull growing back / the bot dying — not seen: the streamed hull stayed 0.300 and the ship was never dead.
* the pursuer falling behind — it does fall behind *after* it crosses the mine (it steers at the bot's streamed
  pose), which is harmless because it crosses the mine first.

## Fix (test only)

1. The bot takes its seat and its ship first and only then the pursuer joins, each naming its side with
   `FM_C_POSITIONREQ` (`SendPositionReq`), so the ship the spawner placed for that role is the ship that role
   flies (an explicit side keeps the spawner's position — `Server.Lobby.cs:4654-4655` only relocates on a side
   mismatch). `P877MineDamageLiveTests.cs:101-128`.
2. The test now asserts the roles: the bot session's ship id must be the spawned front ship and the pursuer's the
   spawned rear ship. A swap now fails with a sentence instead of an obscure "never dropped a wake mine".
3. The harness waits on the two STATES it needs, not on the clock: (1) a mine launched by this bot is in the bot's
   own client world, then (2) the pursuer's streamed hull is below 1 and the launcher's P877 counter scored the
   hit. The 45 s / 20000-tick caps are unchanged and now only stop a runaway (`…:151-225`).
   Assertions are unchanged in strength: real drop seen on the wire, real hull damage on the pursuer, counter > 0.
4. `TF13_TRACE=1` prints one line per decision tick (what `MaybeUseDispensers` sees beside the server's truth);
   off by default.

## Proof (4 copies side by side, same test, same machine)

| | Runs | Failures | Times |
| --- | --- | --- | --- |
| before | 60 (load average 25 → 14 → 28) | 1 — run 39, "never dropped a wake mine", 28.7 s | passing runs 2.4-5.0 s |
| after | 40 (load average 44 → 57) | 0 | 2.38-4.96 s |

After the fix alone, 3 runs in a row: pass, pass, pass (3.56 / 3.56 / 3.63 s); after the final rebuild (comment-only
edits) 3 more alone: pass, pass, pass (2.19 / 1.81 / 1.79 s), and once with `TF13_TRACE` off. Raw logs:
`~/allegiance-evidence/TF13/pre-fix/` and `~/allegiance-evidence/TF13/post-fix/`.

## What I did not check

* The full gate: no fast suite, no bot matches, no `tools/build-tools.sh`, no AOT publish (brief). Only
  `tests/Allegiance.ClientCore.Tests` was built (0 warnings, 0 errors).
* Whether the swap also shows up in a sweep or a joint run; 60 runs at load 14 to 65 is all I have.
* The `hull=1` variant from the forty-fifth sweep: TF11 already fixed it (lowest-hull tracking) and it did not
  recur in these 60 runs.

## Other finds (one line each)

* The spawner's third ship never spawns (every call past the first re-uses the pursuer slot) so the escape gate
  here is met by low hull, never by "outmatched" — comment corrected in the test (TF11 noted the same).
* `MountPart(mineType, 5, …)` is clamped to amount 1 by the hull's dispenser capacity
  (`Ship.ClampPartAmount`, `src/Allegiance.Core/Sim/Ship.cs:507-524`), so every run has exactly one drop available.
* Pre-existing: the pursuer's command block reads `botCs.World` while holding `pursuerCs.Gate`
  (`P877MineDamageLiveTests.cs:179-192`) — a single `TryGetValue`, left as found.
