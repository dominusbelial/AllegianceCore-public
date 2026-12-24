# P1168b: quitting is no cure, and the next match starts human

2026-12-23. Off by default (`games[].zombieMode`). No new setting. Nothing is committed.

## What a player gets

**In a normal game: nothing changes.**

**In a zombie game:**

- **Converted, then disconnected or quit:** you are back in the hive, whenever you return during that match. The human side says "You can't join
  this team - defections are not allowed." The hive always takes you, even if it is full, locked or invitation-only.
- **Infected, connection lost, back within the grace period:** same ship, same infection, and docking still cures it.
- **Infected, and you quit or come back too late:** the infection is on the next ship you fly. **Docking no longer cures it.** It ends when it fades
  (below half), when you lose that ship, or when you join the hive. The gauge says "DOCK WON'T CURE".
- **Next match:** everybody starts on the human side, clean.

| Back after quitting, Modern | Classic | Converted pilot asks for the human side |
|---|---|---|
| ![](docs/reports/P1168B_assets/returned-modern-1920x1080.png) | ![](docs/reports/P1168B_assets/returned-classic-1024x768.png) | ![](docs/reports/P1168B_assets/converted-refused-1024x768.png) |

Real client, real window, software GL, real loopback server. The earlier visit was a second client with the same name; the tool applied its hit.

## What a server owner gets

- Nothing to configure. The grace period is still off by default (`reconnect.enabled`). Without it, every lost connection counts as quitting.
- Log lines `[infection] '<name>' left ship … at 70 %` and `… flies again … still infected`.

## Who is recognised, and what still works for a cheat

A pilot is recognised by **verified account**, also under a new callsign. **Without an account, only by name**, ignoring case.

- **A new name without an account is a clean new player.** This is the one real way out. It costs their ship and score. To close it, require
  sign-in (`identity.allowAnonymous: false`).
- I did not use the network address: people behind one router would inherit each other's infection.
- Someone who takes a converted pilot's name, without an account, gets that pilot's fate until the match ends.
- Losing a cheap ship on purpose ends a brought-back infection. A pilot who stayed can do the same.

## Decisions

| Question | Decision |
|---|---|
| The meter fills while the pilot is away (grace period) | They are converted. The ship explodes, everybody reads the usual line, and they return to the hive. Their held seat ends at once |
| The hive is full when a converted pilot returns | They get in, above the limit. The limit still holds for everybody else |
| The hive is full, or has no base, when an away pilot's meter fills | As for a pilot who is present: the ship is lost and they stay human |
| The hive has no station left when they return | The human side takes them |
| Does time away fade the infection? | Grace period: yes, as in flight, because the ship is still there to be shot. After quitting: no, the clock stops |
| Why docking does not cure a brought-back infection | You return in a hangar. Launching and docking again would be a free cure, better than flying home |
| Next match: which side | Humans vs AI: the human side for every human. Other zombie games: the side they were converted from, even above the team limit |
| Converted commander | Commands neither side after returning; the successor keeps command in the next match |

## Needs a person

1. **Is "docking does not cure it" too hard on honest players?** With the grace period off, a dropped connection has the same result as quitting.
   I recommend turning `reconnect` on for zombie servers; 5 seconds is short, so consider 60.
   The desktop client only resumes by itself when `ALLEGIANCE_RECONNECT_GRACE_SECONDS` is set on it.
2. **The refusal text talks about "defections".** It is the stock text. "You are with the hive" would be clearer.
3. **If the last connected human is converted while another human is in the grace period, the hive wins.** Held seats do not count as
   players. That is how the grace period already works.
4. **If a converted pilot is the hive's only player and quits, the humans win.** That is the ordinary rule for an empty side; bots in the hive prevent it.
5. **A pilot who is out of lives is refused by both sides**, converted or not. This is native (`Allegiance/src/FedSrv/FedSrv.CPP:686-696`) and only
   matters with a lives limit.
6. **Review the three pictures** before a push, and fly it with several people.

## Brief and plan against code

- P1156 was right about the lost seat: the human side refused by last side, the AI side because of the bots-only rule.
- Outside Humans vs AI, a converted pilot who quit was already sent back to the hive, by the last-side memory (native `fsmission.cpp:4583-4585`).
- That memory is by name. In Humans vs AI it could also lock out a different account that now has the name. Fixed, zombie games only.
- `MODERN_ALLEGIANCE_PLAN.md` has no P1168b entry; MA-036 only mentions P1156. The brief's "zombie plan" is not in this repository.

## Where it is

- New: `src/Allegiance.Server/Server.InfectionReturn.cs`. Small hooks in the join check, drop, grace and match-change code.
- Wire: one unused bit in `INFECTION_UPDATE(223)`, which only zombie games send. An old client ignores it and still says "dock to cure".
- `docs/PORT_ADDITIONS.md` and `GLOSSARY.md` have entries. `tools/p1170-infection-proof` has `--returning infected|converted`.

## Gate

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| All 254 tool projects | 0 warnings, 0 errors, **but not through `tools/build-tools.sh`**: it builds them one by one, so I stopped it and built the same projects in one run |
| New tests, 3 times alone | 42 of 42 each time |
| P1156, P1166, P1168, P1170 and P813c server tests, 3 times | 89 passed, 2 skipped each time (they need the crystal core) |
| Their client tests, 3 times | 40 of 40 each time |
| P928 Live goldens, 3 times | 2 of 2 each time |
| Config ledger, glossary links | OK |
| One fast suite | **Not green:** 19,637 passed, 7 failed, 9 not run. All 7 failures are already in `docs/TEST_FLAKES.md` with the same symptoms (below) |

- **The 7 failures, each rerun 3 times alone:**
  - Five passed all three times: `FO1FlareOcclusionAsyncTests.Refresh_rate_is_kept_when_the_gpu_is_fast`,
    `BS1BenchmarkSharingTests.Timeout_retains_payload_and_retries_without_waiting_forever`,
    `ThreePeerSeededSessionTests.SeedThreePeers_TwoSameSide_OneCrossSide_DeterministicVisibility`,
    `P974ClientConnectTests.Shutdown_during_connect_rejects_a_late_real_socket_before_starting_workers` and
    `LiveRelaunchTests.Depleted_lander_relaunches_off_carrier_with_slots_and_is_resupplied`.
  - Two failed all three times: `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` at 1920, Classic and
    Modern. They give exactly the picture hashes the ledger records for this machine's software graphics.
- **Time limit:** the suite also listed 39 tests as over its 17.2 s limit. One is an infection test: the P1170 gauge layout test
  at 2560x1440 Compact took 17.9 s in the suite and 6 s when its class method ran alone. I did not time the other 38 alone.
- **Zombie mode off:** I recorded all packets on the old commit, before changing the server, in four set-ups: plain, grace on, no defections, Humans
  vs AI. Each one drops, resumes, quits, rejoins and changes match twice. The packets are identical now.
- **Tested over loopback:** every case in the brief. One test uses two real clients; the others send the same messages straight into the server.
  Positions and hits are set by the tests.
- **Not run:** `scripts/publish-guard.sh`, which checks commits. I searched the new code for home paths, addresses and emails: none.
