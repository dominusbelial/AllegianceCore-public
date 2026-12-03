# P1123 — Native aleph behavior and visual flags

Base: `0d50e28721122113399800e4b1d629688f63c49b`.

Started: **2026-12-03 03:39:21 UTC**. Completed: **2026-12-03 04:15:54 UTC**.
No commits or pushes; changes remain in the working tree. Elapsed under one hour (3-hour cap).

## Brief items

Item clocks begin with the shared brief/source review; work was interleaved.
Completion stamps record final review of each item.

| Item | Status | Start (UTC) | End (UTC) | Evidence |
| --- | --- | --- | --- | --- |
| 1. Native bomb swell and destabilized text | done | 2026-12-03 03:39:21 | 2026-12-03 04:15:54 | Verified installed native sources; receipt duration + both-mouth snapshot + eight native reference values. Existing P758 alert retained. |
| 2. Three default-off visual flags and CLI override | done | 2026-12-03 03:39:21 | 2026-12-03 04:15:54 | Registry and session override resolver; final desktop affected classes passed 109 cases ×3. |
| 3. Shared desktop/browser flags and preparation gate | done | 2026-12-03 03:39:21 | 2026-12-03 04:15:54 | Shared dispatch and browser gather/preparation/draw/pump gates; final browser affected classes passed 81 cases ×3. |
| 4. Comments, guide and startup log | done | 2026-12-03 03:39:21 | 2026-12-03 04:15:54 | [Guide](../GUIDE.md), glossary, both startup logs and historical native-label corrections. |
| 5. Tests and verification including window proof | done | 2026-12-03 03:39:21 | 2026-12-03 04:15:54 | 585/585 isolated cases; both-style real-window proofs; solution/tools green. One full Fast run completed, with only ledgered failures/timing overruns (details below). |

## Native classification (design / era constraint / bug)

Verified `effect/alephgeo.cpp:68-72,157-186`, `Igc/warpIGC.h:143-161`, `WinTrek/trekigc.cpp:1594-1599,2976-2991` and `clintlib/appmsg.cpp:850-868` in the installed reference source. Ship transits have no aleph effect in native; bomb countdowns animate the star. This is treated as design, not an era constraint or bug.

## Modern option considered

Retain the destination glimpse/open-wide/flare/funnel boost as one option, with transit star swell and red bomb pulse as two independent options. All start off, preserving the native bomb-warning behavior and the existing custom looks for opt-in use. Domingo can evaluate a future default after playtesting. Native bomb star swell remains unconditional.

## Implementation notes

The native curve is preserved literally, including scale 10.72 at the exact
countdown zero and the native discontinuity into the 0.25-second collapse.
Duration is captured once at receipt, while remaining time follows the carried
server deadline and simulation time scale. Both mouths use the latest received
bomb event, including multiple receipts in the same local clock tick.

`aleph.glimpse`, `aleph.transitSwell`, `aleph.bombPulse` are independent default-off
registry toggles with Visuals-page hotkeys L/W/E. Precedence is defaults → profile
→ `--visuals` → explicit `--aleph-glimpse on|off`. Launch values do not mutate the
saved profile; Options → Visuals can change the effective session values live.

The browser clears destination interest while off and skips destination
resolution, target preparation, moon preparation and glimpse compositing.
P1110c's partner-warp destination mapping and incremental poster preparation stay
in use when enabled. Current-sector and normal navigation prefetch remain active.

## Verification

The requested owner-specific dotnet path is absent on this lane. Using the
installed `dotnet` (SDK 10.0.404). The initial restore hit read-only global caches;
NuGet package/http/scratch caches were redirected to temporary storage. No
repository build settings changed.

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx -m:8` | **PASS**, 0 warnings / 0 errors (final build 7.24 s). |
| `tools/build-tools.sh` | **PASS**, all 163 standalone tool projects. |
| New/affected classes, each in a fresh host, 3 repetitions | **PASS**, 585/585 cases in 45 hosts, 0 skips. Desktop 109 ×3, browser 81 ×3, client handler 5 ×3. |
| `tools/check-glossary-links.py` | **PASS**, 1,275 paths. |
| `scripts/parity-scorecard.py docs/parity/p1123-aleph-native.csv` | **PASS**, 5 rows validated. |
| `git diff --check` | **PASS**. |
| One `tools/run-tests.sh --tier fast --no-build` | **FAIL (existing ledgered issues)**: 17,019 cases in 599.8 s; 17,010 passed / 3 failed / 6 skipped. Nine infrastructure checks passed; six assertion-passing timing overruns. |

Isolated repetitions ran **2026-12-03 04:03:14.784473–04:04:16.950924 UTC**.
The [per-class receipts](ALEPH_NATIVE_AND_FLAGS_P1123_assets/repetitions.json)
record the exact start/end, counts and exit status of every host. Classes cover
native formula values, both mouths and time scale, latest-bomb ordering,
scene/preview flag parity, the full transit-flag matrix, CLI/profile precedence,
Visuals rows/hotkeys, P1110c texture preparation/cancellation and the existing
P758 destabilized alerts. No gameplay expectation or timing limit was weakened.

Real desktop skirmish captures succeeded for Classic and Modern: rest, actual
NPC transit with all aleph flags off, transit swell on, and native bomb swell with
all flags off. The bomb fixture places a loaded-core capable missile in the
collision cone; it exercises real server collision and WARP_BOMB delivery, not
a manual player firing sequence.

## Real-window proof

`tools/p1123-aleph-proof/Program.cs` starts a seeded local skirmish with the
ordinary in-process AI bots, attaches the real desktop Game1 through TCP and
stages NPCs just outside the aleph cone. Moving them inside the cone produces
real simulation transits and client signals. The proof neither injects a client
transit signal nor fabricates WARP_BOMB. Each JSON receipt records source/destination
sectors, detection, scale and every active flag. An NPC passed from sector 1050
to 1057 through warp 2167 in both styles. The all-off star scale stayed 0.1;
the enabled transit capture reached 2.01715. The bomb capture also exceeded 2
with all three flags off.

| Phase | Classic | Modern |
| --- | --- | --- |
| Rest, all aleph flags off | [PNG](ALEPH_NATIVE_AND_FLAGS_P1123_assets/aleph-classic-rest.png) | [PNG](ALEPH_NATIVE_AND_FLAGS_P1123_assets/aleph-modern-rest.png) |
| Real transit, all aleph flags off | [PNG](ALEPH_NATIVE_AND_FLAGS_P1123_assets/aleph-classic-transit-off.png) | [PNG](ALEPH_NATIVE_AND_FLAGS_P1123_assets/aleph-modern-transit-off.png) |
| Real transit, transit swell on | [PNG](ALEPH_NATIVE_AND_FLAGS_P1123_assets/aleph-classic-transit-on.png) | [PNG](ALEPH_NATIVE_AND_FLAGS_P1123_assets/aleph-modern-transit-on.png) |
| Native bomb swell, all aleph flags off | [PNG](ALEPH_NATIVE_AND_FLAGS_P1123_assets/aleph-classic-bomb-native.png) | [PNG](ALEPH_NATIVE_AND_FLAGS_P1123_assets/aleph-modern-bomb-native.png) |

Receipts: [Classic](ALEPH_NATIVE_AND_FLAGS_P1123_assets/proof-classic.json),
[Modern](ALEPH_NATIVE_AND_FLAGS_P1123_assets/proof-modern.json).
The missile fixture uses the loaded core's warp-bomb-capable type 5 and native
15-second delay. This proves real collision, broadcast and rendering; manually
buying and firing that missile through the player controls was not exercised.

Reproduction (with the artwork corpus configured):

```sh
dotnet build AllegianceCore.slnx
dotnet build tools/p1123-aleph-proof
LIBGL_ALWAYS_SOFTWARE=1 xvfb-run -a -s '-screen 0 1280x800x24' \
  dotnet run --no-build --project tools/p1123-aleph-proof -- .scratch/p1123 classic
# Repeat with modern as the last argument.
```

Filtered startup/receipt log: [proof.log](ALEPH_NATIVE_AND_FLAGS_P1123_assets/proof.log).

The shared renderer also supplies native bomb scale and the live transit flag to
the target preview, preventing a previous enabled transit from leaking into that
view after switching off. No server, wire, HUD layout, VR or Android rule changed.

The browser also refreshes planet interest immediately before its Update-time
texture pump after switching glimpse off. This cancels destination-only rows
queued by the preceding frame while preserving current-sector and explicit
navigation interest. The real staged-poster queue regression covers that edge.

## Fast gate classification

The single complete Fast sweep remains **red**. All three failed cases and all
six slow methods already occur in [TEST_FLAKES.md](../TEST_FLAKES.md). None is an
aleph test; this task changes no simulation, wingman or HUD layout code. The
same named cases and signatures provide the comparison; no second full sweep
was run, and no assertion, golden, timeout, quarantine or filter was altered.

| Failure | Observed / expected | Existing evidence |
| --- | --- | --- |
| P1091 HUD overlap, Classic, 1920/default | `C100F69A43C7A4E8` / `DEAF3D5912741439` | Exact software-GL signature in `TEST_FLAKES.md:23` and the P1096/P1098/P1099 entries. |
| P1091 HUD overlap, Modern, 1920/default | `1093B39B5B9BA161` / `28FB84F3BD41A188` | Same existing signature. |
| `NpcWingmanRangeMaintenanceLiveTests.Wingman_throttle_responds_to_target_closing_speed` | 528 / 16 at line 305 | Exact existing throttle-state signature in `TEST_FLAKES.md:409`. |

All timing offenders passed their assertions. The calibrated limit was
**12.036 seconds**, with these measured durations:

| Method / case | Seconds | Existing ledger reference |
| --- | ---: | --- |
| P796 varied loadouts, civ 35 | 18.297 | P1085; `TEST_FLAKES.md:53`. |
| SC2 Nanite support, civ 25 | 16.710 | P1085; `TEST_FLAKES.md:52`. |
| P814b turret-carrier loadout | 19.367 | P1085; `TEST_FLAKES.md:54`. |
| P1000 civ profiles, civ 3 | 12.936 | P1085; `TEST_FLAKES.md:56`. |
| P750 native research-map rocks | 17.399 | Existing asset-load timing; `TEST_FLAKES.md:118`. |
| P999 strategy purchase gates, civ 5 | 21.710 | P1085; `TEST_FLAKES.md:57`. |

Full local runner receipts remain under `TestResults/p1123-fast/` (gitignored).
Durable summaries: [Fast text](ALEPH_NATIVE_AND_FLAGS_P1123_assets/fast-summary.txt),
[Fast JSON](ALEPH_NATIVE_AND_FLAGS_P1123_assets/fast-summary.json),
[build summary](ALEPH_NATIVE_AND_FLAGS_P1123_assets/build-summary.txt),
[validation](ALEPH_NATIVE_AND_FLAGS_P1123_assets/validation.json).

The code additions passed the working-tree secret/email/absolute-home-path
scan, glossary links, native parity validation and whitespace checks. Captures
use the configured native artwork corpus and controlled proof/bot names.
No publication or repository-history operation was performed.
