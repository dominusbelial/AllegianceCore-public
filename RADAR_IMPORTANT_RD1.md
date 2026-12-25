# RD1 — The radar never drops a contact that native always keeps

The rule is in, on the desktop and in the browser. Only the client changed: no wire, server or simulation. There is no new option, because this is the original's behaviour. Nothing is committed.

## What a player notices

- **Who shoots you stays on the radar.** In every radar mode, also in "None", a ship that hit you in the last 40 s keeps its mark, name, distance and bars.
- **So do** your target, the target of an order (waiting or accepted), whoever carries a flag or an artifact, and a flag lying in space.
- **The order arrow is there when the target is behind you.** It turns smoothly from ahead to behind.
- **An order into another sector** marks the aleph you have to take. An order at a gunner marks the ship the gunner sits in.
- **Docking, ejecting or a new hull** clears your attackers, as in the original.
- An attacker you cannot see stays invisible.

In each picture the left column is before and the right column after. Top to bottom: None with the order target ahead, None with it behind, Target ahead, Target behind.
The rocks differ because the launch direction is random. The green arrow points at the order target.

![Classic](docs/reports/RD1_assets/classic.jpg)
![Modern](docs/reports/RD1_assets/modern.jpg)

I looked at all 16. Before: None shows none of the three ships, Target shows only the attacker, and there is no arrow for a target behind. After: all three ships and the arrow, in both HUDs.

## What each mode shows

"Always" is native `WinTrek/radarimage.cpp:704-711`. The other columns are contacts that matter to nobody (`:724-963`).

| Kind | Reasons that keep it in every mode | All | Default | Target | None |
| --- | --- | --- | --- | --- | --- |
| Ship | target, order, attacker, flag, artifact | yes | yes | enemies only | no |
| Station | target, order | yes | yes | enemies, or in view | no |
| Aleph | target, order | yes | yes | yes | no |
| Missile | order | yes | aimed at your side | aimed at your side | no |
| Probe, mine field | target (probe only), order | yes | yes | enemies within 1000 m | no |
| Treasure | target, order, a flag in space | yes | useful | useful within 1000 m | no |
| Rock | target, order | named, or within 1000 m | the same | within 1000 m | no |

The client has no way to pick a missile or a mine field as target, and no order in this port names a missile yet; the rule covers them all the same.

## The brief's claims

All correct. Two things it did not mention, and I also ported:

- Native marks a **stand-in** for some orders: the gunner's ship, or the first aleph on the way (`radarimage.cpp:535-568`). The port marked nothing.
- Native forgets attackers on docking (`Igc/shipIGC.h:453`) and on a hull change (`Igc/shipIGC.cpp:1357`). The port did not. That matters more now that an attacker passes every filter.

## Choices

- **One rule:** `Rendering/RadarImportance.cs`. The mode filter, the label levels, the brightness and the label thinning all ask it.
- **Unseen stays unseen:** native draws a mark only if your ship can see the object (`radarimage.cpp:588`), before any of these reasons. Ours does the same.
- **Marker fade (SI1):** unchanged for ordinary contacts. An important one shows at full strength at once, because native has no fade and these are the ones it never holds back. Before, this held only for the picked target.
- **Arrow:** native always has a screen position. Outside the view or behind, it is the edge point in the target's direction (`WinTrek/WinTrek.cpp:7881-7946`), on the same line as inside the view. So nothing jumps. The 108-pixel gate (`WinTrek/indicator.cpp:424-425`) is unchanged.

## Attackers the client cannot know about

The server tells you about damage only for **direct hits by a ship's shot or missile** (`VICTIM_DAMAGED`, 217). Native also counts these (`Igc/shipIGC.cpp:1212-1300`):

| Missing on the wire | Native marks |
| --- | --- |
| Blast damage | the ship that fired |
| Mine fields | the ship that laid them (`Igc/mineigc.h:134`) |
| Probe shots | the ship that laid the probe, or the probe itself (`Igc/probeigc.cpp:500`) |
| Ramming | the ship, rock or station you hit |

This needs a server change, so I left it. **It means a minelayer or a probe that hurts you is still not marked.** The parity row "Radar threat damage flash" now says `partial` for this reason.

## Gates

| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| New tests, alone, three times | 297 of 297 each time, on the desktop and on the browser client |
| Fast suite, once | 22,055 cases, 5 failed, 10 skipped. All 5 are in `docs/TEST_FLAKES.md` with the same picture hashes: `P1098SkyTests` (3) and `P1091HudOverlapTests` (2). 29 tests were over the time limit, none of them mine |
| Document checks (glossary links, port additions, parity table) | pass |

The new tests cover each kind x mode x reason in both HUDs, three views (cockpit, chase, command), the round radar, the arrow in 24 directions at 7 depths, the sweep from ahead to behind, and an unseen attacker.

**Cost of the radar per frame**, 400 ships, 400 rocks and 40 attackers, median of three alternating runs (release build, computer in use by another task):

| Mode | Before | After | Contacts before / after |
| --- | --- | --- | --- |
| All | 219 µs | 198 µs | 675 / 675 |
| Default | 214 µs | 196 µs | 673 / 673 |
| Target | 142 µs | 137 µs | 288 / 290 |
| None | 92 µs | 97 µs | 2 / 50 |

No memory is allocated per frame, before or after. The differences in the first three rows are noise.

## For a person at the controls

1. Radar on None, let someone shoot you: does the mark help, or do 40 seconds feel long in a large battle?
2. Accept an order and turn away from the target: does the arrow lead you round well?
3. Modern HUD: labels of distant contacts are dim, important ones too. That is how it was; I did not change it.

## Also found, not changed

- With the command view on another sector, an order target there keeps its mark; native marks only the aleph in your own sector. It was like that before (row in `docs/PORT_ADDITIONS.md`).
- The key "target who attacked me" knows ships only, for the same missing data.
- Waypoints are not radar contacts here; native draws them. They do have an order arrow now.
- The Jet HUD ranks flag and artifact carriers as "other" when it thins labels.
- One object that is both the accepted and the waiting order's target shows only the accepted mark.
- `docs/VISUAL_OPTIONS.md` has no new row: that page lists options, and this has none.
- New picture tool: `tools/rd1-radar-proof`.
