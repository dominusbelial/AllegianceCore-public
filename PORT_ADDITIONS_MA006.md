# MA006b report — register for port additions

## Summary

Added `docs/PORT_ADDITIONS.md` as a single table registering AllegianceCore additions beyond native FreeAllegiance: all 19 `VisualFlags` keys, HUD/graphics/player preferences, offline Training and Skirmish, bots, browser quick play, lobby, transports, server live settings, broadcast, telemetry and tooling. The register has 284 rows and records layer, exact key/setting, current default, `src/...:line`, and approval report/task or `"not found"`.

Added `tools/check-port-additions.py`, a standalone verifier that extracts every `VisualFlags` key from `VisualFlags.cs` and checks that each appears as `visuals.<key>` in the table. No production code, flag, default, parity score or test was changed. Native FreeAllegiance sources are not present in this worktree, so the table cites this repository and says so.

## Files

- `docs/PORT_ADDITIONS.md` — the register (one table, 284 rows).
- `tools/check-port-additions.py` — VisualFlags coverage checker.
- `PORT_ADDITIONS_MA006.md` — this report.

## Verification

### VisualFlags coverage

Command: `python3 tools/check-port-additions.py`

```text
VisualFlags definitions: 19
Table rows: 284
VisualFlags keys present: 19/19
  ok      visuals.radialVisibility
  ok      visuals.remoteTimeline
  ok      visuals.viewRange
  ok      visuals.subtleDust
  ok      visuals.simStars
  ok      visuals.simGlare
  ok      visuals.starStreaks
  ok      visuals.space.hdrPipeline
  ok      visuals.space.hdrAces
  ok      visuals.space.simPalette
  ok      visuals.constructionHandoff
  ok      visuals.hangar.loadoutV2
  ok      visuals.hud.jetSkin
  ok      visuals.ships.fullDetail
  ok      visuals.aleph.glimpse
  ok      visuals.aleph.transitSwell
  ok      visuals.aleph.bombPulse
  ok      visuals.trail.perEngine
  ok      visuals.compactHud
```

Exit status: 0.

### Spot-checks (5 approvals)

1. **`visuals.radialVisibility`**
   - Source: `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:158-164` defines the toggle; current `DefaultOn: true` at line 163.
   - Approval: `docs/reports/VISUAL_FLAGS_RADIAL_VISIBILITY_P979.md:14` and `:58` record the original decision to put the visual departure behind a flag **off by default** (Domingo, 2026-11-08).
   - Later default promotion: commit `b1d8a26ce` (`Visuals: the approved sim-space look is the MonoGame client default`) flipped this and the other sim-space looks to on.

2. **`visuals.compactHud`**
   - Source: `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:251-259` defines the toggle and current `DefaultOn: true` at line 259; `:256-257` cites Domingo's 2026-11-28 playtest approval to make it the Modern default.
   - Approval: `docs/reports/COMPACT_MODERN_HUD_P1107.md:8` records Domingo's flight and `:14` records the initial default-off implementation.
   - Later default promotion: commit `4d9e599f5` (`P1107: compact Modern HUD (visuals.compactHud, default on)`) set the default on. The register notes both the report line and the later promotion.

3. **`visuals.aleph.glimpse`**
   - Source: `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:236-238` defines the flag `DefaultOn: false`.
   - Approval: `docs/reports/ALEPH_NATIVE_AND_FLAGS_P1123.md:27` states the three Aleph visual options all start off to preserve native behavior; `:37` confirms the independent default-off registry toggles. Default off matches the report.

4. **`server.quickPlayBalance`**
   - Source: `src/Allegiance.Server/ServerConfig.cs:1398-1401` declares `QuickPlayBalance` with no initializer, so the bool default is `false`; the comment says native rank-based `AutoPickSide` remains the default.
   - Approval: `docs/reports/BROWSER_QUICK_PLAY_P1132.md:8` says it is false by default; `:40` records `ServerConfig.QuickPlayBalance`, false by default. Default off matches the report.

5. **`lobby.playerHostedGames`**
   - Source: `src/Allegiance.Lobby/LobbySettings.cs:10-12` declares `PlayerHostedGames` with no initializer, so the bool default is `false`; the comment says P936 opts in to client-hosted listings and observers.
   - Approval: `docs/reports/NAT_TRAVERSAL_P936.md:11-12` states the UDP observers run only when `Lobby:PlayerHostedGames` is enabled (default off). Default off matches the report.

### Other checks

- All 141 distinct approval-report markdown paths cited in the table were checked for existence: all present.
- All 283 distinct `src/...:line` citations in the table were checked against file length and line existence: all valid.
- Public-repo hygiene scan over the two new files found no home paths, IP addresses, emails, private keys or secret patterns.
- No new media files were added.

## Build gate

- `~/.dotnet/dotnet build -c Release AllegianceCore.slnx` could not run in this environment: `global.json` pins SDK `10.0.405`, while only `10.0.404` is installed. Running the same build from outside the worktree restored projects but then failed at the MonoGame content step because the nested `dotnet tool restore`/`mgcb` also resolves the worktree `global.json` and reports SDK `10.0.405` missing.
- This is an environment/SDK-version block, not a known test flake in `docs/TEST_FLAKES.md`. No production C# code or tests changed; the fast suite was not run after the build gate failed. `tools/build-tools.sh` was not run because every .NET project resolves the same missing SDK.
