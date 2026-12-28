# Additive server configuration manifests

`server-options.v2.json` records post-freeze C# settings using RS-H17's stable
`owner_class.property` ids, public JSON paths, activation, sensitivity and
supported/refused dispositions. Its `extends` names the frozen v1 manifest.
Absent `quickPlayBalance` is false. The public perpetual-battle preset opts in.
The option applies only to NA side requests; explicit side choices do not change.
Human classification reuses the operator's `playLog.botNames` patterns; NPCs and
matching external bot peers contribute to the total-count tie breaker.

Absent `hitLocationLog` is off (MA043). Set it to a file path on a developer's own server, for example
`"hitLocationLog": "logs/hits.jsonl"`: the server appends one JSON line per hit on a ship, stops at 256 MiB
and never logs names or addresses. Read it with `tools/hit-location-table.py`.

Absent `battleLog` is off (SB1). `"battleLog": { "enabled": true, "folder": "battle-logs" }` writes one file per match
with every ship, shot and explosion and no names; `ALLEGIANCE_BATTLE_LOG` overrides it. See `docs/BATTLE_LOG.md`.

Absent `movementReport` is false (MA041). With `"movementReport": true` the server counts position corrections per
player and writes, at the end of each match, one `[movement]` console line per player whose movement was unusual. It
holds the player name and no address. It punishes nobody; a bad connection can look unusual too. How to read it:
`docs/reports/MOVEMENT_REPORT_MA041.md`.

Absent `allowAiPilot` is false (AP1D). With `"allowAiPilot": true` a player may hand the own ship to the AI pilot (Alt+P)
and take it back at any time. The others then read `_bot` behind the name, and what the AI does is not counted as the
person's in the play log and the career. When it is false the server refuses every request, and the key says that this
server does not allow it. See `docs/reports/AI_PILOT_AP1D.md`.

Absent `finalTape` is false (FS1, FS2). With `"finalTape": true` the server keeps in memory the last 12 seconds of the sectors
where the match can end now: around a side's last base, near the last kills of a deathmatch, where a deciding flag or artifact is
carried. It is at most 96 MB for each match; 400 ships in one battle take about 41 MB. After the match a client that shows the final shot (`visuals.finalShot`) may ask for them once, so the
replay also works for a pilot who was in another sector. Nothing is sent while a match runs.

This additive file is documentation for the C# change and the subsequent Rust
compatibility review. The frozen oracle and Rust sources are outside P1132's
scope and remain untouched. A Rust lane must consume this extension, refresh its
resolved-config corpus and enforce the new refused setting before claiming v2
configuration compatibility. This file does not enable a Rust backend.
