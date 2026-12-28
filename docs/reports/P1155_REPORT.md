# P1155 — probe spam (bot coverage spacing) + uncapped probe ambients

Lane: hermes. Base: 9d5358e58. Worktree `~/wt-p1155` (changes left uncommitted
for Claude). Native corpus read-only at `/srv/corpus/Allegiance/src`
(`local.env` → `ALLEGIANCE_NATIVE_SRC_PATH`), artwork at `/srv/corpus/Artwork`.

## Brief items

| # | Brief item | Status | Evidence |
| --- | --- | --- | --- |
| 1 | Bot probe placement: coverage test uses the probe's actual coverage (~0.8 × ScannerRange, factor justified) + a sane per-bot and per-side-per-sector cap; existing triggers (scout role, aleph/target/enemy sector, load time, rescue devices excluded) and the P796 coverage telemetry kept; native lifespans untouched | done | `tools/allegiance-mcp/Showcase.cs:402-454` (pure rules + justification), `tools/allegiance-mcp/BotManager.Dispensers.cs:85-116` (law), `tools/allegiance-mcp/BotManager.cs:6588-6591` (`ProbeLaunchers`), tests `P1155_Pure_coverage_and_budget_rules_match_the_native_coverage_radius`, `P1155_Probe_inside_a_live_probes_coverage_is_not_dropped_outside_it_is`, `P1155_Per_bot_probe_budget_stops_further_drops_until_one_is_gone`, `P1155_Per_side_sector_budget_stops_probe_stacking`, `P1155_Simulated_forty_five_minutes_keep_the_bot_probe_count_bounded` |
| 2 | Probe ambient voice cap: native engine voice limit/priority cited; planner plays at most the N nearest ambients with distance volume and stops the rest; local deploy one-shot kept; no per-frame allocations | done | `src/Allegiance.ClientCore.Game/Audio/ProbeSoundPlanner.cs:110-290` (`MaxAmbientVoices = 4`, native priority ranking), `src/Allegiance.ClientCore.Game/Game1.Audio.cs:363-373` (bounded ear-proxy line), tests `Four_hundred_probes_in_range_start_only_the_nearest_four`, `Moving_the_listener_moves_the_ambient_voice_set`, `A_sounding_ambient_keeps_its_voice_against_a_barely_nearer_rival`, `Local_deploy_one_shot_is_never_budgeted` |
| 3 | Check the other per-object loops for the same uncapped pattern; fix only the trivially identical planner; list the rest as follow-ups | done (report only) | "Other per-object loops" below |
| 4 | Tests: red on old code, bounded bot sim count reported, 400-probe ambient count, existing dispenser/probe/audio tests still pass, showcase still exercises probes | done | Red logs `~/allegiance-evidence/P1155/logs/red-bot-probe-final.log`, `red-bot-sim-count.log`, `red-audio-probe.log`; green `green-bot-probe-*.log`, `green-audio-probe-*.log`, `green-existing-dispensers.log`; fast sweep + showcase below |
| 5 | Proof: local dev-stack Brawl 10v10 run ~15 min, probes deployed/alive over time before/after, ear-proxy planner log | done | "Proof" below |

## Native sources read

All lines below were opened in `/srv/corpus/Allegiance/src` (verified with
`grep -n` + `sed -n`); the quotes are the actual native text.

**Probe coverage — `Igc/probeigc.h:163-189` (`CprobeIGC::InScannerRange`)**

```cpp
        bool            InScannerRange(ImodelIGC*   pModel) const
        {
            IclusterIGC*    pcluster = GetCluster();
            if (pModel->GetCluster() == pcluster)
            {
                if (pModel->GetFlag() == NA)
                {
                    float   m = m_probeType->GetScannerRange() * pModel->GetSignature() * GetSide()->GetGlobalAttributeSet().GetAttribute(c_gaScanRange);
                    { IsideIGC* pside = pModel->GetSide(); if (pside) m /= pside->GetGlobalAttributeSet().GetAttribute(c_gaSignature); }
                    float   r = GetRadius() + pModel->GetRadius() + m;
                    rc = ((GetPosition() - pModel->GetPosition()).LengthSquared() <= r * r) &&
                         LineOfSightExist(pcluster, this, pModel);
                }
                else rc = true;
            }
            else rc = false;
            return rc;
        }
```

A probe's detection radius is its **own** `ScannerRange` scaled by the target's
signature and the side scan-range attribute — its coverage sphere is centered on
the probe, so a second probe inside that sphere adds no coverage.

**Probe lifespan (NOT changed by this task) — `Igc/probeigc.cpp:133` and `Igc/probeigc.cpp:335-338`**

```cpp
        assert (dataProbeType->lifespan > 0.0f);
        m_timeExpire = m_time0 + dataProbeType->lifespan;      // probeigc.cpp:133
...
void    CprobeIGC::Update(Time now)
{
    if (now >= m_timeExpire)
        GetMyMission()->GetIgcSite()->KillProbeEvent(this);    // probeigc.cpp:335-338
```

**Probe ambient site — `WinTrek/trekigc.cpp:1443-1446`**

```cpp
            case OT_probe:
                m_pSoundSite = new AmbientSoundSite(pmodel,
                    ((IprobeIGC*)pmodel)->GetAmbientSound());
                break;
```

One `AmbientSoundSite` per probe; `AmbientSoundSite::UpdateSounds` starts the
type's ambient sound (`trekigc.cpp:710-717`). Every in-sector probe therefore
contributes a *virtual* sound.

**Engine voice budget — `soundengine/ds3dengine.cpp:404-424`**

```cpp
        // get the m_nNumBuffersDesired most important sounds by popping
        // them off of the queue
        listNewSounds.reserve(m_nNumBuffersDesired);
        for (int nSound = 0; nSound < std::min<int>(m_nNumBuffersDesired, listAllSounds.size()); nSound++)
        { ... if (pbuffer->IsAudible()) listNewSounds.push_back(pbuffer); }
...
        // stop all of the old buffers
        for (; iterDead != listPrevSounds.end(); iterDead++) { hr = (*iterDead)->StopBuffer(); ... }
```

Only the `m_nNumBuffersDesired` most important audible virtual sounds own a
hardware buffer; the rest are stopped.

**Voice counts per quality — `soundengine/ds3dengine.cpp:517-530` (midQuality; the init default at `:333`)**

```cpp
    case midQuality:
    default:
        ...
        m_nNumBuffersDesired = 16;      // software (no hardware buffers)
        m_nNumBuffersMax = 24;
```

**Dynamic priority (incl. distance gain and the playing boost) — `soundengine/ds3dvirtualbuffer.cpp:384-389` and `:807`**

```cpp
    m_fDynamicPriority = m_fGain + m_fPriority
        + (m_bBufferPlaying ? 0.1f : 0)
        + std::max(0.0f, 1.0f * (2 - m_fAge));      // ds3dvirtualbuffer.cpp:384-389
...
                m_fDynamicPriority += fDistanceGain + fConeGain;   // :807
```

Distance attenuation is part of the ranking, so the *nearest/loudest* sounds win
voices; a sound already playing keeps a 0.1 dB edge over an equal rival.

**Deploy one-shot gate — `clintlib/clintlib.cpp:3245-3257`**

```cpp
    if (pShip == m_ship) {
        switch (type) {
        case OT_probeType: this->PlaySoundEffect(deployProbeSound, pShip); break;
```

**Remote-ship engine loops are silent natively — `WinTrek/trekigc.cpp:1219`**

```cpp
            bool bIsPlayersShip = trekClient.GetShip()->GetSourceShip() == m_pship;
```

`ShipSoundSite::UpdateSounds` drives engine/thruster beds only for the player's
own ship, so "engine ambients of many ships" is not a native pattern.

**Data check (real core, `tools/core2txt` dump of `Artwork/PCore001.igc`)**

`ExpendableProbes.csv`: id 15 SCAN RANGE 600 LIFE SPAN 3600; id 16 range 700,
lifespan 3600; id 22 range 500, lifespan 3600 (all signature 0.25/0.2/0.3).
The brief's "scan range 600, lifespan 3600 (id 15/16/22)" is the family; the
per-id ranges are 500-700, so the old `0.15 × range` spacing was 75-105 u while
the probe's own detection sphere is 500-700 u.

## Native intent

Native gives each probe a coverage sphere of its own `ScannerRange` (times the
target's signature and the side scan-range attribute) and a full `Lifespan` of
1 h for the EWS family. Human pilots exploit this: one probe watches an aleph or
a contested patch, and a second probe is only worth its price outside an
existing sphere (piglet scripts place no probes at all — native has no AI
probe rule, `Pigs/Piglets/*` dispose mines/chaff only). On the audio side native
starts a virtual ambient for *every* probe, but the DirectSound3D engine keeps at
most `m_nNumBuffersDesired` (16 at the default mid quality, 24 max) audible
buffers for the **whole mix**, ranked by `gain(dB) + priority + playing boost`;
a hundred probe hums therefore can never sum — only the loudest/nearest few take
voices and the rest are stopped (`ds3dengine.cpp:436-445`).

## Modern approach

**Bots.** The coverage test now reads each *live own-side scanning probe's own*
`ScannerRange` (`Showcase.ProbeCovers(distance, scannerRange)` = distance <
0.8 × range) instead of a fraction of the launcher's range. The 0.8 factor: the
native sphere is `ScannerRange · targetSignature · sideScanRange / targetSideSignature`
(`probeigc.h:170-176`) and its edge also depends on line of sight
(`LineOfSightExist`), so a point inside 80 % of the sphere is covered even for a
stealth target (signature < 1 shrinks the sphere) or a shadowed line, while the
outer 20 % still rewards a second probe. Two caps (documented bot policy, native
has no AI rule here): **≤ 2 live scouting probes per bot** (the EWS probe lives an
hour, so an uncapped scout re-dropped every 8 s for 3600 s — two durable posts is
what a pilot keeps; probes launched from an earlier hull of the same bot still
count, so a respawn cannot refresh the budget) and **≤ 4 live scouting probes per
side per sector** (four 0.8·range spheres already watch a ~2 km contested core).
Rescue-capability probes are excluded from both coverage and budget, matching the
existing rescue gate (`Igc/igc.h:781-782`). All previous triggers (scout role,
contested home, aleph/target/enemy sector, `max(8 s, LoadTime)`) are unchanged and
`WeaponCoverage.RecordDispenserDrop` (P796 telemetry) still fires on every real
drop; the `[sc4] probe` line now also reports `ownLive`/`sectorLive`.

**Audio.** `ProbeSoundPlanner` now ranks the audible own-side probes exactly the
way the native engine ranks virtual buffers — distance gain in dB
(`20·log10(1 − d/range)`, floored at `c_fMinAudible = −60 dB`) plus the native
0.1 dB "already playing" boost — and keeps only the top `MaxAmbientVoices = 4`
(the probe family's quarter of the 16-voice mid-quality budget, leaving 12 for
weapons, beds, explosions and the warp/station loops that share the port's
8-voice `WorldAmbient` group cap). The selected four get `AmbientStart`/`AmbientUpdate`
with their distance volume; every other sounding probe gets `AmbientStop`; the
local deploy one-shot is never budgeted (`pShip == m_ship`). The selection uses
fixed-size arrays (insertion into ≤ 4 slots) — no per-frame allocation. A bounded
`[monogame] audio: probe ambient voices N/4` line prints only when the count
changes (the ear-proxy).

## Other per-object loops (item 3)

| Loop | Cap today | Verdict |
| --- | --- | --- |
| Projectile ambients (`ProjectileSoundPlanner`) | capped at the 64 nearest by the caller (`Game1.Audio.cs:138-145`), 6-voice `ProjectileAmbient` group cap | bounded — no change |
| Asteroid ambients | capped at the 64 nearest (`Game1.Audio.cs:546-552`) | bounded — no change |
| Warp / station ambients | planner uncapped, but the shared `WorldAmbient` group cap is 8 and the probe family now takes at most 4 of it | bounded by the budget — the probe cap frees 4 slots for them |
| Missile ambients (`MissileSoundPlanner`) | planner uncapped (no nearest-N at the caller); only the 6-voice `MissileAmbient` group cap bounds the audible mix | **follow-up**: same planner pattern as probes (a nearest-6 selection would also stop instancing every missile); left unchanged here because missiles live seconds, not the probe's hour, and this task's scope is probes |
| Mines | no ambient loop at all — only the deploy one-shot (`PlayMineDeploy`) | nothing to cap |
| Remote-ship engine ambients | none: native gates `ShipSoundSite` on `bIsPlayersShip` (`trekigc.cpp:1219`) and the port mirrors that (own-ship beds only) | nothing to cap |
| Explosions / hits / gunfire | one-shots under the same P614 voice budget with per-category group caps | bounded — no change |

## Tests (red on old code, then green)

All commands use the lane pattern
`flock /tmp/allegiance-test-tiers.lock dotnet test <proj> --no-build --disable-build-servers ...`.

**Red (old law restored temporarily).** With the pre-fix body back in
`BotManager.Dispensers.cs` (`spacing = Math.Min(1500, ScannerRange * .15f)`, no
caps) and `MaxAmbientVoices` raised to 1000 (i.e. uncapped):

- `red-bot-probe-final.log`: 4 of 5 failed — `P1155_Probe_inside_a_live_probes_coverage_is_not_dropped_outside_it_is`
  (`Expected: -Infinity, Actual: 10`: the old law dropped inside a teammate probe's
  sphere), `P1155_Per_side_sector_budget_stops_probe_stacking` (dropped at t=10 with
  four probes already in the sector), `P1155_Per_bot_probe_budget_stops_further_drops_until_one_is_gone`
  (`Expected: 20, Actual: 30`: no per-bot budget), and
  `P1155_Simulated_forty_five_minutes_keep_the_bot_probe_count_bounded`
  (`probe drops grew past the per-bot budget: 3 at t=16s`).
- `red-bot-sim-count.log` (in-loop budget assert disabled for one measurement run):
  the old law dropped **338 probes in 45 simulated minutes** for ONE bot
  (`Assert.Equal: Expected: 2, Actual: 338`).
- `red-audio-probe.log`: 4 of 11 failed with the cap disabled —
  `Four_hundred_probes_in_range_start_only_the_nearest_four` (`Expected: 1000,
  Actual: 400` — all 400 probes started a loop), `Moving_the_listener_moves_the_ambient_voice_set`
  (no stops: active set `[1,2,3,4,5,6]`), `Local_deploy_one_shot_is_never_budgeted`
  (`Expected: 1000, Actual: 5`), `A_sounding_ambient_keeps_its_voice_against_a_barely_nearer_rival`.

**Green (final tree, 3× alone each).**

- `green-bot-probe-1..3.log`: `Passed! 5/5` each (88 / 85 / 76 ms).
- `green-audio-probe-1..3.log` (same tests, first green arm) and
  `green-audio-probe-final-1..3.log` (final binaries): `Passed! 11/11` each
  (54 / 55 / 42 ms; 41 / 44 / 43 ms).
- `green-existing-dispensers.log`: the existing dispenser/probe/mine suites
  (`SC4Dispenser`, `P779b1`, `P877`) `Passed! 24/24` (6 s).

## Verification (light gate)

All runs on the final tree, in gate order; raw logs in `~/allegiance-evidence/P1155/logs/`
and `~/allegiance-evidence/P1155/fast-tier/`.

**Build.** `dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false
-p:UseSharedCompilation=false -p:NuGetAudit=false` → `Build succeeded. 0 Warning(s) 0 Error(s)`
(`logs/build-solution-final-pre.log`; re-run last after the final tree change,
`logs/build-solution-final.log`).

**`tools/build-tools.sh`** (through a `$DOTNET` wrapper adding `-p:NuGetAudit=false`) →
`build-tools: all 221 tool projects built`, every project `0 Warning(s)` / `0 Error(s)`
(`logs/build-tools.log`).

**Targeted / new tests 3× alone** (`--no-build`, tier lock):

- `green-bot-probe-1..3.log` — the five `P1155_*` bot tests: `Passed! 5/5` each
  (88 / 85 / 76 ms).
- `green-audio-probe-final-1..3.log` — `ProbeSoundPlannerTests` (7 existing + 4 new):
  `Passed! 11/11` each (41 / 44 / 43 ms).
- `green-existing-dispensers.log` — `SC4Dispenser`, `P779b1`, `P877` (24 tests):
  `Passed! 24/24` (6 s).

**ONE Fast sweep** (`tools/run-tests.sh --tier fast --no-build --results-dir
~/allegiance-evidence/P1155/fast-tier`, `logs/fast-tier.log`):
**18,081 tests, 667.6 s, FAIL** — Fast infrastructure checks PASS, calibrated limit
12.236 s (P744 factor 1.224). Per project: Browser 69/69, Update 55/55, Game.Browser
581/581, Lobby 332/332, MonoGame 7,223 passed / 2 failed / 4 not executed, ClientCore
2,701 passed / 1 failed, Core 7,091 passed / 3 not executed (+19 quarantine green).

Every red is an already-ledgered family on a path this task does not touch:

| Method | Sweep observation | Isolated reruns | Classification |
| --- | --- | --- | --- |
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` 1920/default Classic and Modern | RGBA goldens `C100F69A43C7A4E8` / `1093B39B5B9BA161` instead of `DEAF3D5912741439` / `28FB84F3BD41A188` | not re-run: the sweep signature is exactly the recorded 3/3 host signature | Existing host software-GL rasterisation characterization; no HUD/renderer source changed |
| `MissileTrackWarningLiveTests.EnemyMissileHomingOnLocalShip_ArmsWarning_ThenClearsOnDestruction_OverTheWire` | "warning must arm while an in-sector enemy missile targets the local ship", 25.5 s (also a timing offender) | **pass / pass / pass** alone (1 s each, load 19.3 / 19.3 / 17.9; `triage-warning-1..3.log`) | Ledgered warning-receipt load-flake family; no missile/warning source changed |

Seven Fast executions exceeded the calibrated 12.236 s limit, all previously ledgered
heavy-fixture families: MissileTrackWarning 25.47 s (the flake above), SC2 nanite
13.46 / 18.99 s, P796 varied civ 35/25 15.72 / 12.68 s, P814b 17.06 s, P999 civ 5
12.68 s. No threshold, filter, tier or quarantine was changed.

**Showcase never-parks 5×** (`logs/showcase-1..5.log`): **4 batches green, 1 failed**
(12 m 21 s / 8 m 21 s / 8 m 18 s / 6 m 42 s / 9 m 04 s). The single red is run 1's
`P924_swapped_showcase_never_parks_with_target_for_five_seconds`: the separate wall-clock
objective `Most showcase ships must reach their objectives` (reached=20/30 at the 480 s cap)
while the 5-second never-park predicate held (`longest speed<1 with target=1.903s`).
Same shape and base rate as the ledgered P1141/P1145/P1146/P1149/P1150 arrival-window arm
(3-4 green + 1-2 red per 5 runs). Isolated 3× of that method (`showcase-iso-1..3.log`):
fail / pass / pass — run 1 `reached=19/30` at the 480 s cap, runs 2-3 green at `reached=24/30` in
235.2 s / 239.0 s; `longest speed<1 with target` was 2.005 / 1.804 / 2.005 s, i.e. the
never-park predicate held in every run.

**Showcase still exercises probes** (`logs/coverage-live-detailed.log`, the loopback
`P796CoverageLiveTests`, Live tier, `Passed 1/1`, 4.5 min): the end-of-match coverage table
lists `22 | utl23 | probe | fired=6` and `81 | EWS Probe 1 | probe-launcher | equipped=3 |
fired=3` — probe coverage telemetry is non-zero after the placement change, and the
fire-capable share is 83 % (15/18).

**Docs.** `python3 scripts/parity-scorecard.py` → every matrix validated
(`bots-matrix.csv: validated 26 rows`, `soundengine-matrix.csv: validated 24 rows`,
exit 0); both edited CSVs have 17 columns on every row and zero `CR`
(`grep -c $'\r'` = 0).

## Proof

Local dev-stack runs (real server + lobby + MCP bots + the MonoGame client as a real pilot),
generated **Brawl** map, seed 812377, **10 v 10** MCP bots ("Adv Scout" hulls carrying the
EWS scanner-probe launcher, `behavior: combat`, converging on sector 0), 15 minutes each,
identical configuration before and after. Harness: `~/allegiance-evidence/P1155/run-stack-v2.sh`
(state and logs in `~/allegiance-evidence/P1155/stack-<tag>/`). Probe counts are the server's own
`[probe] ship N deployed -> EXPORT(26)/OT_probe …` lines and `[probe] … expired probe N ->
PROBE_DESTROYED(85)` removals, so alive(t) = deployments − removals at each minute.

**Probes deployed and alive over time** (`stack-before/samples.csv`, `stack-after/samples.csv`)

| minute | before: deployed / alive | after: deployed / alive |
| --- | --- | --- |
| 2 | 56 / 9 | 8 / 8 |
| 5 | 184 / 13 | 8 / 8 |
| 8 | 331 / 19 | 11 / 6 |
| 11 | 473 / 20 | 105 / 5 |
| 14 | 619 / 18 | 105 / 5 |
| 15 (total) | **669 deployed / 19 alive (peak 25)** | **105 deployed / 5 alive (peak 8)** |

- Old law: 669 probe deployments in 15 min (~45/min, the live report's spam shape) and every
  minute more probes alive than the minute before until combat churn capped it near 25
  (run 2 of this harness showed the same at 156 deployments in 4 min).
- New law: 105 deployments in 15 min (~7/min, −84 %) and the live count bounded at 8 = the
  per-side-per-sector cap (4) on both sides; the later churn (minutes 9-11) is combat killing
  probes, with each bot refilling only up to its own 2-probe budget.
- Probe types in the runs: type 16 (EWS Probe 3, SCAN RANGE 700, LIFE SPAN 3600) plus the
  armed Nova Bomb Reactor (type 94, LIFE SPAN 600) that the loadout rotation mounts; both are
  `OT_probe` objects, and no lifespan was shortened (the same type mix appears in both runs).

**Ear-proxy** (`stack-before/client.out`, `stack-after/client.out`; the client ran under Xvfb with
OpenAL's null backend so the real `SoundManager` loaded — `[monogame] audio: loaded … probe … cues`):
the bounded planner line printed `probe ambient voices 0/4 → 1/4 → 2/4 → 3/4 → 4/4` and never
exceeded **4/4**, while the old-law run had 669 probe deployments and 19 probes alive in that
sector (the client saw a steady stream of `probe ambient start`/`stop` events). The uncapped
behaviour is the red test run: 400 in-range probes started 400 loops
(`red-audio-probe.log`, `Expected: 1000, Actual: 400`), and the 0.1 dB playing boost keeps the
selection from flapping.

## Unfinished / notes

- **Follow-up (item 3), not fixed here:** `MissileSoundPlanner` starts an ambient for every
  in-sector missile with no planner-side nearest-N; only the P614 `MissileAmbient` group cap (6)
  bounds the audible mix. It is the same planner pattern as probes (a nearest-6 selection at the
  gather site would stop instancing every missile), but missiles live seconds, not the probe's
  hour, so it is out of this brief's scope. Projectile and asteroid ambients already have the
  caller's nearest-64 bound; warp/station share the 8-voice `WorldAmbient` group with probes and
  the new 4-probe cap leaves them four slots; mines have no ambient loop; remote-ship engines are
  silent natively (`bIsPlayersShip`, `trekigc.cpp:1219`).
- **Loadout observation (not changed):** the scout loadout rotation mounts the armed
  "Nova Bomb Reactor" probe (type 94, LIFE SPAN 600, ammo 1) alongside/instead of the EWS scanner
  probe in homogeneous spawns; those armed probes destroy themselves after their shot
  (`probeigc.cpp:513-521`), so they churn deployments without accumulating. This is the existing
  loadout policy, not part of the probe-placement rule; the per-bot/per-sector caps bound the
  live count either way.
- **Per-bot budget identity:** `ActiveBot.ProbeLaunchers` collects every hull id the bot has
  launched a probe from, so a respawn cannot refresh the two-probe budget; probes launched before
  a reseat by a different bot are not attributed to it (they are still bounded by the 4-per-side
  per-sector cap and by the coverage rule).
- **Proof environment:** the container has no sound device, so the live client used OpenAL's null
  backend (`ALSOFT_DRIVERS=null`, Xvfb) to exercise the real `SoundManager`; without it the
  manager stays inert and the ear-proxy line never prints. The live probe counts come from the
  server log only (no client instrumentation was added for them).
- **Variance:** the two 15-minute runs are the same configuration but not bit-identical bot
  behaviour (MCP bots decide per tick); a 4-minute run of the same harness showed the same old-law
  shape (156 deployments / 4 min), and the 45-minute bot sim shows the analytic bound
  (338 → 2 drops per bot).
- No server, core, sim, wire or Rust file changed; probe lifespans, the wire bytes and the P796
  coverage telemetry are untouched. The changes are uncommitted in the working tree for Claude.

## Files changed

- `tools/allegiance-mcp/Showcase.cs` — P1155 coverage/budget pure rules.
- `tools/allegiance-mcp/BotManager.Dispensers.cs` — probe law reads live probe coverage + budget.
- `tools/allegiance-mcp/BotManager.cs` — `ActiveBot.ProbeLaunchers` (per-bot budget across respawns).
- `src/Allegiance.ClientCore.Game/Audio/ProbeSoundPlanner.cs` — nearest-4 ambient voice budget.
- `src/Allegiance.ClientCore.Game/Game1.Audio.cs` — bounded ear-proxy line + doc.
- `tests/Allegiance.ClientCore.Tests/P1155ProbePlacementTests.cs` — new bot tests (5).
- `tests/Allegiance.ClientCore.MonoGame.Tests/ProbeSoundPlannerTests.cs` — 4 new audio tests.
- `docs/parity/bots-matrix.csv` — `BOT-0026` (probe placement coverage + budget).
- `docs/parity/soundengine-matrix.csv` — `SND-0026` (probe ambient voice budget).
- `docs/TEST_FLAKES.md` — P1155 lane section (sweep totals, red triage, showcase arm).
- `P1155_REPORT.md` — this report.

Evidence (`~/allegiance-evidence/P1155/`): `logs/` (every build, red/green test run, triage,
showcase arm, coverage run), `fast-tier/` (summary.json + per-project logs/TRX),
`stack-before/` and `stack-after/` (server/client logs, `samples.csv`), and the two harness
scripts `run-stack.sh` / `run-stack-v2.sh` (kept for reruns).

No server, core, sim, wire or Rust file was touched; probe lifespans, the wire
bytes and the P796 telemetry are unchanged.
