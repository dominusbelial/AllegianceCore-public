# TQ1 — Three tests that cannot be trusted

No mistake was found in the game code. All three faults were in the tests, and all three are fixed there. Nothing under `src/` changed.

## 1. Allocation with the counter on (`BroadcastTelemetryTests.cs:225`)

**Cause.** The three numbers came from calls that did different work.
- The first "off" call also sent 16 overdue status frames (20 packets instead of 4).
- The first "on" call built four new player records, 13,120 bytes once, because the test switch starts a new counter (`Server.BroadcastTestSeams.cs:443`).
- The ranking sends 974, 1,013 or 1,052 bytes in turn.

**Why it passed earlier.** The brief's numbers are **Release** numbers: a Release build here gives the same 21,280 and 15,536, and the ledger has all three from a Release run on 2026-12-10. In Debug the 16 extra frames cost far more (98,896 bytes), so "off" was always largest and the test passed. The test runner uses Debug. Neither test order nor the code since `dbb8d0f61` is needed to explain it: today's code passes in Debug and fails in Release. I did not run `dbb8d0f61` itself.

**Does the counter allocate when on?** Not per send. With 1,013 bytes sent, on and off are equal: 60,704 bytes in Debug, 15,536 in Release. It allocates once per player: 3,280 bytes.

**Now.** One call per side is not measured, then only calls that sent the same bytes are compared.

## 2. Overhead under 1 % of the tick

**Cause.** The test timed an invented workload (8 sends and 6 position stamps per player) once, against a limit about equal to the result. The same code gave 0.55 to 1.57 % here.

**The brief is wrong on one point:** this test was already in the Perf tier, not in the fast tests.

**The 1 % claim does not hold.** Over the real workload (about 790 sends per tick, 20 stamps per player) the share was 1.9–2.2 % in Debug and 0.8–4.0 % in Release, on a busy machine. The counter is off by default.

**Now.** `Enabled_diagnostic_does_each_piece_of_work_once_per_tick` replaces it, in the Fast tier. It counts one record per frame, one sweep per player and one stamp per position sent. **This removes the only time limit on the counter:** a record that became slower without extra work or allocation would not be noticed.

## 3. The wingman's lead (`NpcWingmanLeadLiveTests.cs`)

**The lead is right.** The solve, the 0.75 skill, the 0.10 rad gate and the 95 % range match native (`Igc/common.cpp:121-149`, `Igc/shipIGC.cpp:2359,2476,2600`). The known exception is the gun's offset from the ship's centre, which the port leaves out and documents.

**Cause.** The server draws a new map seed at each start (`Server.Lifecycle.cs:1595`). On some maps an asteroid lies in the enemy's path; the enemy crashed and died before the test saw what it waited for.

**The old test was also blind:** with the lead removed it still passed 4 of 4. It counted 0.908 (25°) as "facing", but the gate fires only within 0.10 rad (6°).

**Now.** The map seed is fixed, and a busy machine no longer changes the tick length. The wingman starts facing the enemy, must hold fire, turn, and fire at the lead point. It fires on the same tick (18) in every run.

## Proof

| Test | Alone | In its class | Deliberate mistakes caught (all taken out) |
| --- | --- | --- | --- |
| 1 | Debug 30/30, Release 30/30 | 5/5 | one small object per send: 96 bytes too many |
| 2 | Debug 30/30 | 5/5 | each frame recorded twice; sweep marked per ship |
| 3 | Debug 30/30 | 5/5 | no lead (fired on tick 0); lead the wrong way |

Both classes also passed 5/5 in Release.

**Gate.** Build: 0 warnings, 0 errors. Fast suite: **red, 22,189 passed, 6 failed, 10 skipped**, and 57 over the time limit while a render ran beside it. The three tests here passed. Five failures are ledgered picture mismatches (`P1098SkyTests` three, `P1091HudOverlapTests` two). The sixth, `LV1LaunchViewTests.Choosing_the_way_is_cheap_and_a_picture_beside_a_station_allocates_nothing` (7,912 bytes instead of 0), is new to the ledger; it passed 3/3 alone and its cause is open. After the suite only comments changed; the build and both classes were run again and passed.

## Files

The two test files, `docs/TEST_FLAKES.md`, and `docs/reports/BROADCAST_TELEMETRY_P983.md` (its 1 % claim corrected). Nothing is committed.
