# RS-H69E periodic output and process scenario

Started **2026-12-11T05:02:45Z**; stopped **2026-12-11T08:44:52Z**, before the **10:02:45Z** deadline (`date -u`). Runtime work is complete; one out-of-home checksum refresh awaits approval.
Base: **`a6ec5118 RS-H69H (partial): host purchase/peer economy, automation slice`**
(`git log --oneline -1 base/rs-h69e`). No commits, pushes, staging or stash.

## Brief items

| Item | Status | Recorded start / completion (UTC) | Run evidence under `.scratch/rs-h69e/` |
| --- | --- | --- | --- |
| 1 Default live periodic parity; unchanged consumers | done | 05:02:45 / 07:00:24 | `external-final2.log`: **14/14**, including Classic and Modern captures; `process-write3.log`: both mixed transport orders and nine complete periodic proofs. |
| 2 Normal-game process scenario | done | 06:22:27 / 07:51:17 | `process-write3.log`: **150 seconds**, C# twice and Rust, TCP/WS/UDP, exact result and migration packets, rotation=1, on_game_over=1. |
| 3 Compiled negative controls | done | 05:18:09 / 05:43:40 | `controls.log`, repeated in full write: EOF, changed resume seat, missing warning, and new dropped `ASTEROIDS_UPDATE(179)` all caught and named. |
| 4 Ledger and glossary | done | 06:25:24 / 08:44:20 | Glossary and twelve LF parity rows validate; seven own rows have 11 fields, PENDING commits and owner RS-H69E, including the audit row. The checksum exception is explicitly outstanding. |

Item starts are retained `date` verification checkpoints; exploratory work overlaps, including earlier normal-scenario work. All references live in repository paths; scratch contains observations only.

## Verification

- Final Rust: `fmt --check`, workspace/all-target Clippy/locked/`-D warnings` pass. Workspace tests: **878 passed, 2 ignored, three runs**, `TMPDIR=/tmp` (`workspace-final-{1,2,3}.log`). All **12 new tests ×3 individually**, **36 isolated executions** (`new-tests-final-isolated.log`).
- Python comparators: **9/9**, including dropped/extra packets, changed repeated bytes, reliable order, boundaries and CRCs; three new replay tests each pass three isolated runs (`comparison-tests-final.log`, `migration-tests-isolated.log`).
- Solution: **0 warnings, 0 errors**, `-p:NuGetAudit=false`; tools **217/217** (`solution-final.log`, `build-tools-final.log`). The shader tool uses a task-local writable NuGet cache.
- Required legacy checks: **14/14 steps**, exit 0 (`legacy-summary.json`): H70 check/default smoke; admin check/live; join write/strict/live; events check/live; resume; directory check/live; metrics; config. A final source audit found one Events manifest hash stale after the permitted 18-line accessor; deleting those added lines reproduces the base file byte-for-byte. Its **121 final-source packet tapes pass**, with the sole failure `owned-source manifest stale` (`events-final.log`); refreshing that one Rust hash needs an exception to the existing-oracle read-only boundary. The prepared patch is `events-pin-review.patch`; approval is pending.
- Full process **write PASS** (`process-write3.log`), including all inherited proofs/controls, 130-second TCP/WS combat flight and the new 150-second scenario. **Fresh strict PASS**, 07:51:15–08:43:10 (`process-strict.log`, `strict-fresh-run.log`): all fourteen proof work directories archived before starting; **211 repository references unchanged** afterward.
- Required Fast tier remains **red**: **17,738 passed / 4 failed / 7 skipped**, 693.1 seconds, **9 timing overruns** (`fast.log`). The four cases were already ledgered: P1091 Classic/Modern renderer hashes, P974 stalled reconnect disposal, BS1 upload timeout. The latter two pass three fresh isolated processes each. Core and quarantine groups pass. Full results and timing cases are recorded in `docs/TEST_FLAKES.md`; isolation does not make the sweep green.
- `cargo deny` is unavailable. No dependency or lockfile changed.

## Parity and comparison

H61/H62/H63 now read committed live ship, static, target, armament and pickup state by default. Nine deterministic C# scenarios compare **12,926 complete packets**, including bytes, CRC, stream key, reliability and recipient order. Parked seats retain H62 viewer history; mine export shares H63 source-pose history; UDP enqueue gives the production-equivalent sender turn.

The inherited C# driver disabled H60; removing that override restores production scheduling. A **24-run C# experiment** measured **389 messages ×20 / 393 ×4** (`goldens/periodic-variance.json`). Idle UDP comparison retains every message and repetition, compares each independent ADU2 lane in order, and admits only its measured C# multiplicities. It normalizes four named tick fields: SET_CLUSTER, SHIP_STATUS, own pose and HEAVY. Packet comparisons validate/reseal CRCs. Raw order/counts remain in observations; no FMID is filtered. H70 defaults and consumer sources are unchanged.

The public normal fixture uses real controls and the existing synthetic free-energy core. Rust observed **1,181 shots and 147.49–147.50 seconds of fire per pilot**. H52 expires the countdown; H60 flushes combat/results before H52B/H24 installs the successor and H53 replays admission. H67 consumes the real permission once; updates are configured disabled, so this proves gate invocation/drain, not a network update. Results, roster, stages and the complete terminal replay compare with C# (**35 TCP / 33 WS / 35 UDP frames**). Only bounded `TimePlayed` and the named replay ticks vary. The explicit fixture input `freezeAfterRotation` pauses simulation after the complete rotation tick while transports drain, avoiding a receiver-timed cutoff across UDP lanes. No damage or result is injected.

## Boundaries and remaining qualification

Four unavoidable additive fixed-owner accessors expose H63 source history, H53 match archives and its retained-connection join encoder, and H34 seated identity. Existing owner bodies remain unchanged and none is manifest-pinned. The full replay proof caught cookie **1 versus C# 3**: rotation now preserves H56's connection receipt and advances it through the existing owner; socket resume still restarts at 1. Fresh rotation also calls the existing visibility seed and leaves status histories uncommitted for their first periodic pass. H24 retirement balances the pre-existing compatibility ship-ID lease. Native/C# citations and classifications are in `docs/parity/rs-h69e-periodic-scenario.csv` (all twelve rows test-only, no headline production credit).

One intervening consumer run was **13/14** despite identical parked/resumed IDs. Twenty paired fault-consumer runs reproduced the ACK-before-JOINED_MISSION observation window on both backends: **Rust 18/20, C# 19/20**. The next complete run passes **14/14**. Both observations remain in `docs/TEST_FLAKES.md`; the client/consumer is unchanged.

This qualifies the fixed-map/civ/home, zero-NPC countdown fixture. Ordinary Games admission, variable rotation, automatic restart, other victory/AI/H56 families and V3 certification retain their gates. The protected compact-orientation difference is unchanged. No C# production source changed. Final strict, CSV, glossary and hygiene audits pass (`final-audit.log`, `glossary-check.log`, `parity-check.log`, `hygiene-final.log`). New public evidence is about **0.52 MB**, below 2 MB; no secrets, personal emails, absolute home paths, private IPs or media were added. The previous ledger bytes, index and HEAD remain unchanged.

**Exact remaining step:** approval to apply `events-pin-review.patch` to the single Events manifest hash, followed by a green checksum check. The task makes existing oracle directories read-only, so that file is untouched. The final Events rerun proves all 121 packet tapes, then exits 1 solely at the stale-hash guard. The seven-row ledger records this outstanding exception. Fast remains red as detailed above; `cargo deny` is unavailable. No runtime implementation item remains.
