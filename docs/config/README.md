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
`MOVEMENT_REPORT_MA041.md`.

This additive file is documentation for the C# change and the subsequent Rust
compatibility review. The frozen oracle and Rust sources are outside P1132's
scope and remain untouched. A Rust lane must consume this extension, refresh its
resolved-config corpus and enforce the new refused setting before claiming v2
configuration compatibility. This file does not enable a Rust backend.
