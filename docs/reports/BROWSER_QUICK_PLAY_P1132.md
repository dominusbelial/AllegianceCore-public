# P1132 — Browser quick play

Codex lane. Started 2026-12-07T17:53:03+00:00. No commits, pushes, stash or deployment.
Base/HEAD remains `0874122c2`. Item starts include shared brief/source investigation; end clocks are actual acceptance receipts.

The browser now accepts `/?play=1[&server=<id>]` and uses the existing identity,
session, purchase and undock paths to enter flight without menu choices. Human-first
NA seating is an explicit server option, false by default and enabled only in the
repository's perpetual VPS preset. Nothing is deployed.

## Brief items

| Item | Status | Start (UTC) | End (UTC) | Evidence |
| --- | --- | --- | --- | --- |
| 1. Link and join selection | done | 2026-12-07T17:53:03+00:00 | 2026-12-07T18:24:24+00:00 | URL tests 17/17 ×3; lobby entry 5/5 ×3; real no-game → retry → disabled-guest reason → Menu → Play now → Flight. |
| 2. Optional side balance | done | 2026-12-07T17:53:03+00:00 | 2026-12-07T18:29:16+00:00 | Balance tests 8/8 ×3; actual preset flag true/false in both successful browser receipts. |
| 3. Default ship | done | 2026-12-07T17:53:03+00:00 | 2026-12-07T18:24:24+00:00 | All 10 static-core civs at wallet $0, default parts/cost verified; browser purchase ACKs for 510/710 and control 187/310. |
| 4. Automatic undock | done | 2026-12-07T17:53:03+00:00 | 2026-12-07T18:24:24+00:00 | Flow tests 19/19 ×3; both browser wires show BUY_LOADOUT(false), successful ACK, DOCKED, moving undocked ships, zero clicks. |
| 5. Fast headless tests | done | 2026-12-07T18:03:20+00:00 | 2026-12-07T21:39:06+00:00 | 201 classes ×3 alone: 603 processes, 4288 passed, 0 skipped, 11 failed cases (6 pristine-matched, 4 existing-ledger, one unresolved pose rejection). All 53 new cases pass ×3. Both original gates remain red; 39 Fast isolation processes complete. |
| 6. Two-browser proof and native control | done | 2026-12-07T18:07:43+00:00 | 2026-12-07T18:29:16+00:00 | BROWSER_QUICK_PLAY_PASS on / off; opposite sides, zero page errors, two reviewed PNGs (256705 B). |
| 7. Desktop regression checks | done | 2026-12-07T18:15:11+00:00 | 2026-12-07T21:39:06+00:00 | AutoProof 26/26 ×3; P928 both Live cases 2/2 ×3; existing side/entry/guest/launch/shop coverage ×3. Pod test has three post-failure passes and three pristine passes; its initial one-reject failure remains unexplained and red (below). |

## Verification

Raw output stays under `.scratch/p1132/`. Finished 2026-12-07T21:40:38+00:00 (within the four-hour cap). Source/test/tool fingerprints were captured before the final Fast sweep and remain unchanged.

The first broad isolation wrapper used a 240-second process cap, shorter than the extra P540b pod-navigation fixture's 550-second simulation cap. That interrupted attempt is not a test assertion or a flake claim. Completed three-pass classes are retained; remaining classes run with a 900-second process allowance after Fast, in bounded batches. The early standalone-tools process was interrupted near its end; its complete replacement uses disabled build servers and normal NuGet auditing.

- Initial browser build: 0 warnings / 0 errors (`browser-build.log`).
- Initial new browser-game tests: `Passed! Failed: 0, Passed: 19, Skipped: 0, Total: 19` (`quickplay-first.log`, `quickplay-first.trx`), including every static-core civilization.
- Solution build after implementation: `Build succeeded. 0 Warning(s), 0 Error(s)` (`build-sixth.log`, 41.66 s).
- Side-balance tests: `Passed! Failed: 0, Passed: 8, Skipped: 0, Total: 8` (`balance-second.log`), including an NPC tie-break case.
- Lobby URL tests: `Passed! Failed: 0, Passed: 5, Skipped: 0, Total: 5` (`lobby-second.log`).
- Glossary: `1618 distinct paths checked`; parity: `validated 4 rows`; Compose config validation exit 0.
- Standalone tools: `build-tools: all 179 tool projects built`, exit 0, normal NuGet audit (`build-tools-final.log`). The wrapper adds `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`.
- Final solution build: `Build succeeded. 0 Warning(s), 0 Error(s)` (`build-final.log`, 16.62 s), with NuGet auditing enabled. Initial bootstrap commands used `-p:NuGetAudit=false` and a worktree-local package/cache copy after the read-only shared-cache failure; the final gate needs no audit override.

Implementation, real browser proof and requested verification are complete. Both original test gates remain red, including one unresolved initial pose rejection. Actual baseline NA selection uses native rank sums (`Server.Lobby.cs`, `AutoPickSide`; native `FedSrv/fsmission.cpp:4473-4516`), rather than the brief's older round-robin description. The option-off branch and injected-spawner round-robin policy are retained.

The new versioned additive config manifest is `docs/config/server-options.v2.json`. It extends the frozen RS-H17 manifest without editing any forbidden `tools/rs-*` or Rust paths. It records `ServerConfig.QuickPlayBalance`, false by default, C#-only behavior and Rust refusal pending its own port lane.

## Final Fast sweep (red)

One full `tools/run-tests.sh --tier fast --no-build` invocation on the final
source: **17,737 reported / 17,749 expected; 17,727 passed, 4 failed,
6 not executed; 745.303 s**. All **9/9 infrastructure checks** passed.
The unchanged calibrated limit was **13.927 s**; two passing executions exceeded
it (P1000 civ 3 at 19.113 s, P999 civ 5 at 22.127 s). No threshold, filter,
test, quarantine or golden was changed. [Compact sweep receipt](BROWSER_QUICK_PLAY_P1132_assets/fast.json).

| Failure | Actual sweep signature | Follow-up |
| --- | --- | --- |
| WorldPopulation teammate side | Expected 0, observed lobby -2 at line 167; exact existing ledger signature | Three isolated repeats pass. |
| Jet screen draw allocation | Expected 0 B, observed 6,184 B; rendering/test sources untouched; not previously ledgered | Three isolated repeats pass. |
| P1091 Classic / Modern 1920-default | Existing `C100F69A43C7A4E8…` / `1093B39B5B9BA161…` software-GL hashes | 19 pass / same 2 known failures in each of three method-group runs. |
| Coverage | Twelve discovered Fast methods absent from main/quarantine results; quarantine process exited successfully | All 12 cases pass three explicit runs without a tier filter. No host crash is inferred. |

Timing method groups also pass three isolated runs each (all ten civs per group); maximum case times are 1.731 s (P1000) and 4.601 s (P999). The unchanged Jet allocation test passes the original zero-byte assertion three times. The new allocation/coverage observations are recorded in `docs/TEST_FLAKES.md`, restricted to unchanged rendering/test infrastructure. [Isolation receipt](BROWSER_QUICK_PLAY_P1132_assets/isolations.json).

The original red sweep remains red regardless of subsequent isolated recovery.
All new quick-play tests and all Core assertions passed in that sweep.

## Implementation map

| Source | Responsibility |
| --- | --- |
| `Pages/BrowserEntry.cs` / `Pages/BrowserQuickPlay.cs` | Closed URL parsing; first compatible, open, non-full listing and first running open mission in directory order; pinned id never falls through. |
| `Pages/Menu.QuickPlay.cs` / `Pages/Menu.Online.cs` | Existing signed-in or persisted/generated guest identity; NA request after roster; default buy + matching success ACK; manual DOCKED undock, flight camera/focus; one retry per buy/launch, then hangar reason. Join failures offer Try again / Menu. |
| `Rendering/AutoLaunchLoadout.cs` / `Rendering/QuickPlayFlow.cs` | Head-neutral requested/default hull selection and retry model. Desktop AutoProof calls the extracted requested-hull selector with the same old bounded hull-cycle behavior. |
| `ServerConfig.cs` / `Server.QuickPlay.cs` / `Server.Lobby.cs` | Default-off option. Eligible side ordering is humans, total incl. bots/NPCs, id. Native admission gates, explicit selections and option-off rank/spawner behavior remain in use. |
| Lobby `BrowserPreviewHosting.cs`, `wwwroot/app.js`, `wwwroot/index.html`; browser `Menu.razor` | Host-root redirect uses the same closed parser; lobby/menu Play now URL; ordinary entry flow remains available. |
| `docker/public/server.perpetual.example.json` / `docs/config/server-options.v2.json` | Preset opt-in and additive RS-H17-style setting metadata. Frozen Rust files/oracle are untouched; a future Rust lane must consume/refuse the extension and refresh its own config corpus. |

The new configuration metadata checker reports **353 frozen settings + 1 additive
C# option**. This task makes no Rust compatibility claim. No service, store, port,
product environment variable or package dependency is added.

## Browser proof

The actual VPS preset (`docker/public/server.perpetual.example.json`) is loaded by
`QuickPlayProof.Configure`. Only local artwork/listeners, disposable identity,
loopback listing endpoints and the play-log location are replaced. Two ordinary
`mcp-quick-seed-*` clients select sides and send PLAYER_READY to start the match;
there is no server world mutation, harness grant, unlock or debug admission bypass.
The browser pages then open `/?play=1` one after another in independent contexts.
The control changes only `quickPlayBalance` to false. Its native rank behavior is
also distinguished from human-first ordering by the isolated rank test.

| Run | HUD | Side | Hull / parts | Speed (server) | Clicks | Purchase / launch attempts |
| --- | --- | --- | --- | --- | --- | --- |
| on | Classic | 0 | 510 / 5 | 62.481 | 0 | 1 / 1 |
| on | Modern | 1 | 710 / 5 | 70.303 | 0 | 1 / 1 |
| off | Classic | 0 | 187 / 5 | 69.722 | 0 | 1 / 1 |
| off | Modern | 1 | 310 / 6 | 75.619 | 0 | 1 / 1 |

Actual run output: `BROWSER_QUICK_PLAY_PASS on`, `BROWSER_QUICK_PLAY_PASS off`,
`OFF_PROOF_EXIT 0`, `HOST_EXIT 0`. Both receipts independently assert simultaneous
undocked moving ships after both players have joined, different sides, a successful
purchase ACK matching each requested hull/part count, ordinary NA requests, focus
on the canvas, unchanged secure route gates, and zero JavaScript page errors.
Expected signed-out identity probes return HTTP 401; these are not page errors.

The on run additionally exercises an empty directory (plain reason + Try again /
Menu), disables guest admission before retry (plain unavailable reason), returns
to Menu and follows the actual menu Play now link back into flight. Zero-click
claims apply to the two original flight entries, not these explicit failure-UI checks.

The two PNGs show Classic and Modern flight in Tjeerd / Aeroflex, their respective
HUDs, speed, starmap and guest/flight controls. The own ships are shown as solid side-colored
stand-ins with exhaust. These captures qualify
entry/flight, not final hull-art loading quality. Both images were opened and
reviewed; no private content. Total media: 256,705 bytes.

Evidence: [on receipt](BROWSER_QUICK_PLAY_P1132_assets/quick-play-on.json),
[off receipt](BROWSER_QUICK_PLAY_P1132_assets/quick-play-off.json),
[default hulls](BROWSER_QUICK_PLAY_P1132_assets/default-hulls.json),
[Classic](BROWSER_QUICK_PLAY_P1132_assets/player-1.png),
[Modern](BROWSER_QUICK_PLAY_P1132_assets/player-2.png),
[image review](BROWSER_QUICK_PLAY_P1132_assets/images.json).

Initial local proof attempts reused a pre-P1130 asset generation. Missing command
sounds, then a partial regeneration's absent core/conflicting manifests, were
visible failures. They are excluded from successful evidence. The final run used
a fresh Release application plus the complete current P1047/P1051/P1054/P1065/
P1066/P1083/P1053 staging/provenance pipeline with the recorded desktop traces.
No product fallback or asset validation was weakened.

## Standalone child runtime setup

P655ProbeWorkersLiveTests initially reports 1 pass / 2 child-startup failures in
each of three isolated runs: `Microsoft.Extensions.Logging.Abstractions` cannot
load. Both the working-tree and pristine test output directories lack the same
nine Microsoft.Extensions package DLLs listed by the copied MCP executable's
deps file. The normally built standalone tool output contains those files.
Pristine HEAD reproduces 1 pass / the same 2 startup failures in all three runs.
Staging only those nine missing DLLs from the normal standalone-tool build into
the ignored test output (no existing file overwritten) recovers **3/3 ×3**.
The main inventory repeats the class again after provisioning. Initial failures,
pristine controls and this recovery are separate from its completed inventory
runs and remain in the [runtime receipt](BROWSER_QUICK_PLAY_P1132_assets/child-runtime.json).
No source, project, test, package version, assertion or golden changed; this
setup failure is not ledgered.

## Desktop pod observation (unresolved origin)

The first completed P540b repetition fails the unchanged zero-pose-reject
assertion at line 396: expected 0, observed 1, after completing the two-warp route.
The next two working-tree repetitions and one additional isolation all pass:
three post-failure passes, unchanged code and assertions. A clean pristine-HEAD
MonoGame build and three pristine controls also pass. Those controls did not
reproduce the original failure, so no pristine-match or cause claim is made.
The original failure remains red and its origin remains unresolved. No pose
threshold, fixture, assertion or gameplay change, and no new flake entry.
[All pod observations](BROWSER_QUICK_PLAY_P1132_assets/pod-control.json).

## Existing Live full-loop signature

The first P798FullLoopLiveTests repetition fails at the unchanged assertion
`at least one station must be destroyed` after 168.445 s. Its output records
mining, research, a constructor build, mission rotation and the next match
starting, but no station kill. This exact mode is already recorded under
“P973 base rate — P798 full loop, no station kill before the match cap” in
`docs/TEST_FLAKES.md` (line 2690 in this working tree). All three isolated repetitions fail at this same unchanged assertion (1 failed case per run). This is an existing-ledger comparison, separate from
the pristine controls below; no pristine-match claim is made for P798.
No new ledger entry, assertion, match cap, fixture or gameplay change is made.
The failed result remains red.

## Existing strike-mass assertion

P801StrikeMassLiveTests completes three isolated runs: **pass / pass / fail**.
The last run fails `Assert.NotEmpty(kills)` at the unchanged line 205 after
167.346 s of process time. Output records two real massed commits, zero station kills and game
ending at 162 s. The empty-`kills` assertion is already recorded in the
2026-10-30 Claude triage table in `docs/TEST_FLAKES.md`; that historical entry
ran to 600 s, so identical timing or cause is not claimed here. The assertion
site was checked to distinguish it from the preceding massed-commit assertion
at line 204, which passes. No new ledger entry or fixture/gameplay change.
The failed result remains red; all three requested runs are retained.

## Pristine baseline controls (Live failures)

Two additional Live methods fail three times in the affected-class inventory.
Both entire classes were also built from a read-only archive of pristine
`0874122c2` and run three times alone with the same artwork. All six baseline
controls reproduce the exact working-tree failure messages and case counts:

| Class / method | Working tree ×3 | Pristine HEAD ×3 | Evidence |
| --- | --- | --- | --- |
| P1000CivStrategyLoopbackTests / Seeded_loopback_off_is_pinned_to_base | 1 pass / 1 fail each | 1 pass / same 1 fail each | Older pinned digest expects `06BAB376…`; both revisions produce `76CF2094A15BD29C8466FA63ECF7FDF166CA76BFFD71A166897262FCB1449751`, 21,410 frames, 1,061,622 bytes, 4,140 hits, in every run. |
| P1071PerpetualLiveTests / Public_example_boots_legal_seeded_civs_and_cap_auto_next_starts_second_match | 4 pass / 1 fail each | 4 pass / same 1 fail each | Assertion expects transport cap 32; preset already contains 64 on pristine HEAD, with its existing minimum-64 comment. |

The default-off replay is byte-exact across both revisions. The old golden and
transport-cap assertion remain unchanged. These failures keep the repeated-test
gate red; they are neither hidden nor entered in the flake ledger because their
paths intersect this task. [Compact baseline controls](BROWSER_QUICK_PLAY_P1132_assets/baseline-control.json).

## Repeated tests and final checks

The final affected inventory contains **201 test classes**, each run in
three fresh processes with a single class filter and serial collection settings:
**603 class executions, 4288 passed cases,
0 skipped cases, 11 failed cases**. Six failures are the two pristine-matched Live methods, each observed
three times; 4 additional failures match the existing full-loop/strike-mass ledger
assertions; one initial pod pose rejection has unresolved origin despite three
post-failure passes. The original results remain red. Artwork was present.
This includes the existing P281/P368 side selection, optional auto-seat, rebalance,
browser entry/guest, launch, AutoProof, default-loadout and config-default families.
P928's two Live goldens pass **2/2 ×3**. New tests total **53 cases ×3** across
six assembly/class combinations. Desktop AutoProof passes **26/26 ×3** unchanged.

The extra long pod-navigation class was repeated with an allowance longer than
its own fixture cap; the initial externally interrupted attempt is retained only
in raw scratch and is excluded from completed counts. Completed earlier class
runs were retained at the batch checkpoints.

[Per-class receipt](BROWSER_QUICK_PLAY_P1132_assets/focused.json).
[Validation clocks and source fingerprint](BROWSER_QUICK_PLAY_P1132_assets/validation.json).
The source/test/tool fingerprint is unchanged from the final Fast invocation.
Final glossary, parity, JS syntax, whitespace and Compose checks pass. The two
screenshots are reviewed; no secrets, personal emails, absolute home paths,
private IPs or real VPS names were added. The supplied brief remains untouched.
No commits, pushes, stash or deployment. Frozen Rust paths are unchanged.

## Reproduction

Use the installed SDK and original artwork, with writable NuGet caches. Publish
with `scripts/publish-browser-flight.sh GENERATION INTRO_CLASSIC INTRO_MODERN
FLIGHT_TRACE...` and `BROWSER_CLIENT_VERSION=2.0.0`; the traces must cover both
styles and the recorded companion miners. The script runs the existing complete
pack builders and provenance checks.

Start `tools/p1051-browser-host` with artwork, generation and a scratch directory,
`--guests 1 --quick-play-config docker/public/server.perpetual.example.json`.
Run `node tools/p1132-browser-quick-play.cjs NPM_DIRECTORY HOST_SCRATCH OUTPUT on`.
For the control, restart the host with `--quick-play-balance 0` and run the harness
with `off`. All proof traffic is loopback. Stop the host with its scratch `stop`
file. Screenshots are generated only for the on run.

Focused tests use `dotnet test PROJECT --no-build --filter FullyQualifiedName~CLASS
--settings tools/test-tiers/sequential.runsettings`, three separate processes per
class, with artwork. The full sweep was exactly one final-code invocation of
`tools/run-tests.sh --tier fast --no-build`; its original red status is retained.

## Native classification

**Design:** native creates a new pilot in the civilization's lifepod (`FedSrv/fsship.cpp:147-158`), docks it at the base (`FedSrv/fsmission.cpp:791-796`), then the client replaces the empty loadout with the first affordable offered hull in core order (`clintlib/clintlib.h:1850-1868`) and its preferred default parts (`:2110-2160`). Quick play uses the existing `ShopModel.RestoreDefaultLoadout` implementation of that rule. It does not impose a separate cheapest-price sort where native already defines a choice.

**Design:** the optional human-first side ordering differs from native rank-sum auto selection (`FedSrv/fsmission.cpp:4473-4516`). All existing side admission gates are reused (`:4575-4721`); explicit choices and default-off behavior stay on their existing paths.

**Era constraint:** a browser URL, existing local guest identity, automatic purchase/undock and bounded retry UI replace the manual menu sequence. Manual launch wire actions are reused (`WinTrek/hangarscreen.cpp:145-160`, `FedSrv/FedSrv.CPP:7031-7034`). No native bug correction is claimed.

## Modern option considered

An explicit browser quick-play URL and a default-off server balancing policy, preserving ordinary menu and desktop flows.
