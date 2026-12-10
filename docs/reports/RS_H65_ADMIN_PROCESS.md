# RS-H65 — Admin and process (stdin console, cheats, spectate, skills, lifecycle drain)

Repo `AllegianceCore`, base `34189d79`. Lane: mac lane worktree, 2026-12-09.
Session `date` anchors: start **17:42:59 -0500**, mid-session **18:53:10** and
**19:39:42**; per-item windows below are reconstructed from those `date` calls
and the artifact mtimes (`stat`), the only clock evidence this session kept —
flagged, not fabricated. No commits, no pushes; everything is in the working
tree. No new dependency; `Cargo.toml` carries only the additive `[[test]]`
block for `admin`. `#![forbid(unsafe_code)]` stays in the library
(`src/lib.rs:1`); the one FFI site is the three-line `signal(2)` adapter in
the `admin_serve` **example** harness (examples are separate crates; the plan's
§5 "small reviewed OS adapters" clause — std exposes no signal API).

## Brief items

| Item | Status | Evidence |
|---|---|---|
| 1. Admin and process (`service/admin*`) | done | 17:43 → 19:01. `src/Allegiance.Server.Rust/src/service/admin.rs` (+ `admin/{console,cheats,spectate,skills,drain}.rs`, one `pub mod admin;` line in `src/service.rs`): every console command (`help/players/boot/say/whisper/status/chat/alerts/skills/override-tech`, queue 64 / 8-per-pass / 1024-char oversize / never-echo, the 200-entry ring, redact-before-truncate), the cheat gate (fixed-time secret, wrong-bearer guess counting with the close-and-consume cap, relocate/timescale/egress with the P1029 gates), the spectator override, the skills latch + row format, and the drain (DELETE → peer cleanup → `[shutdown] clean:` receipt, exit 0, injected deadline, no sleeping). 16 unit tests green (`cargo test --test admin`, 3× within the workspace runs). |
| 2. Differential (`tools/rs-admin-oracle/`) | done | 17:50 → 19:32. `check.py` PASS (strict, goldens committed under `tools/rs-admin-oracle/goldens/`): 4 scenarios — every console command; unauthorized refused → relayed and authorized applied with isolated side effects (QUIT_MISSION/reply packet raw hex, seats, timescale); spectator record/clear/spoof-refusal; EOF/SIGTERM drain — console text, ordered outgoing packets as raw hex, fake-lobby requests (register → exactly one DELETE `/api/servers/srv-1?token=tok-1`), state and exit-shape equal across arms. |
| 3. Real process | done | 18:55 → 19:33. `tools/rs-admin-oracle/live.py` PASS: `examples/admin_serve` (real stdin + real SIGTERM) vs the production `Server.RunAsync` process (`dotnet rs-admin-oracle.dll serve <config>`) on the same stdin script — both: register POST, then exactly one DELETE after the trigger, the `[shutdown] clean: <ticks> ticks, <overruns> overruns` receipt (counts normalized: each process's own loop), the same console command output, exit code **0**. |
| 4. Negative controls | done | 18:50 → 19:32, both caught **and named** by the strict run: `apply-unauthorized` (scenario `cheats`, step 7, state field `seats` — the refused relocate moved the ship) and `skip-delete` (scenario `spectate_drain`, step 1, requests — the missing `DELETE /api/servers/srv-1?token=tok-1`). |
| 5. C# goldens (chosen classes, 3× alone) | done | 19:05 → 19:25, under the shared tiers lock: `P913ServerConsoleTests` 5/5, `P602AdminCheatSafetyTests` 7/7, `P554AdminCheatLiveTests` 7/7, `P612ServerCinematicTests` 19/19, `SC1SkillTelemetryTests` 6/6 — each 3× alone, all `Passed!`. |
| 6. Ledger and glossary | done | 19:30 → 19:40. `changes.csv`: one appended row from `classify_changes.py --from 34189d79 --to WORKTREE --audit-clean` (no watched C# path changed), commit column `PENDING`, owner (7th field) `RS-H65` including the audit row; Python `csv` validation: 579 rows, every row 11 fields, last owner `RS-H65`. Parity `docs/parity/rs-h65-admin.csv` (10 rows, LF only, `scripts/parity-scorecard.py` clean). Glossary bullet added; `tools/check-glossary-links.py` OK (1817 paths). |

## What was ported, and the design classifications

Native authority (read-only, `/srv/corpus/Allegiance/src`): the admin console
this replaces is AllSrvUI (`PagePlayers.cpp:94-120,431-454,472-511,776-829`,
`PageChat.cpp:515-520`, `AdminPageThreadWnd.cpp:182-213`,
`AllSrvUISheet.cpp:155-204`); the cheat hook is `FedSrv/FedSrv.CPP:2814`
`DoCheatCode` called at `:5023-5027` (`bForward=false` consumes the line),
privilege at `:664` (`CanCheat`/`UTL::PrivilegedUser`,
`_Utility/Utility.cpp:60-67`), replies in the `CHAT_INDIVIDUAL_NOFILTER`
shape (`FedSrv.CPP:2834`); the spectator gate extends native's
`GetStation()!=NULL` map preview (`FedSrv.CPP:6420-6454`). Every rule is
classified in `docs/parity/rs-h65-admin.csv`.

Port designs (C#-only, cited per the brief):

- **stdin console** — P913 (commit `294ac448`; the bounded queue, ring,
  redaction and never-echo rules are all P913 port policy; native has the
  AllSrvUI windows, not a stdin console).
- **admin cheats** — P554 (the hook + `relocate`, a port extension: native's
  token table `FedSrv.CPP:2822-3022` has no relocate), P602 (the shared
  secret + bootstrap), P612 (`timescale`), P661 (`egress`), P1022 R1 F7 (the
  wrong-bearer guess counting), P1029 (flying-only targets). Native's other
  tokens stay unported follow-ups, as in C#.
- **spectate** — P612 (the admin free camera; native has no admin spectator).
- **skills telemetry** — SC-1 (the latch + the `SkillTelemetry` row format;
  the counters themselves are RS-H66).
- **signal-driven drain** — the headless-boot commit `181e020d` ("server:
  headless boot — core+map missions, 20Hz tick, logon transport, signals");
  native has no signal path (the Windows host terminates the process).
  **stdin EOF also starts the drain — an RS-H65 port design**: in C# EOF does
  not stop the server (`Server.Console.cs:59`); the Rust process harness
  treats it as the operator's stop. The drain itself (order, console text,
  exit code) is the C# one.
- The drain's per-peer cleanup is **silent** (C# prints nothing per peer at
  shutdown); the deadline is an injected bound the caller observes
  (`Drain::past_deadline`), never a sleep.

## C# test classes found (grep) and the five chosen for item 5

Found exercising these files directly: `P913ServerConsoleTests`,
`P602AdminCheatSafetyTests`, `P554AdminCheatLiveTests`,
`P612ServerCinematicTests`, `SC1SkillTelemetryTests` (plus adjacent
`P935TechOverrideTests`, `P1029RepositionSyncTests`, `P661EgressLiveTests`,
`P655GameStateIntegrityTests`, `LiveBoardShipTests`). Chosen, one per ported
source file plus the live cheat path: **P913** (every console command),
**P602** (the authorization/safety surface item 1 names first), **P554** (the
relocate live path — the only test that seats a bot and moves it),
**P612** (timescale + the spectator/cinematic gates), **SC1** (the skills
latch). `P935`/`P661`/`P1029` are covered transitively (override-tech and
egress are console/cheat steps in the differential; P1029's gates are unit
tests here).

## Normalized comparison fields (named, per the brief)

- chat-ring entry **timestamps** (C# stamps real UTC; the Rust arm injects
  the scenario clock) — `<ts>`;
- the console **uptime** (`Stopwatch` vs injected clock) — `uptime=<t>s`;
- the live-process receipt's **tick/overrun counts** (each process's own loop)
  — `<ticks>/<overruns>`;
- the register **request body** is the RS-H32/H64 directory payload contract
  (byte-compared by those oracles); this oracle compares its method/path and
  the DELETE's path/identity.

Everything else — console text, packet bytes as raw hex per message, the
DELETE, seats, spectator overrides, the authenticated set, the time scale and
the cheat-gate outcome — is compared byte-for-byte across arms.

## Verification (actual runs)

- `cargo fmt --check` clean; `cargo clippy --workspace --all-targets --locked
  -- -D warnings` 0 errors/warnings; `cargo test --workspace --locked`
  (`TMPDIR=/tmp`) **3× green** (no failing suite in any round);
  `cargo deny --locked check`: advisories ok, bans ok, licenses ok, sources ok
  (one pre-existing unmatched-skip notice in `deny.toml`, unchanged here).
- `dotnet build AllegianceCore.slnx -p:NuGetAudit=false`: 0 errors / 0
  warnings (the `-p:NuGetAudit=false` flag used, as the brief allows);
  `tools/build-tools.sh`: all 212 tool projects built.
- Existing oracles touching this area, clean: `rs-results-oracle/check.py`
  PASS (both controls caught); `rs-directory-oracle/check.py` + `live.py`
  clean; `rs-social-oracle/check.py --write` once then strict clean, and
  `live.py` byte-equal (the `audiences` golden was regenerated by the
  instructed `--write`; no source of that oracle changed).
- This lane: `check.py --write` then strict PASS from committed goldens;
  `live.py` PASS (both real processes, exit 0, drain order equal).
- Hygiene: no secrets/emails/home-paths in tracked content (obj/bin are
  gitignored; the scan hit only those); synthetic identities only
  (`srv-1`/`tok-1`, `synthetic-secret`); evidence is summaries only (< 2 MB).

## Known limits (stated, not hidden)

- The cheat gate's guess counting here counts per connection with the default
  cap; the full per-address window/lockout/doubling policy is
  `Server.CredentialLimits.cs` (RS-H69 coverage when the full server lands).
- The `boot` command's departure side effects (SHIP_DELETE, side recompute)
  belong to the RS-H53/54 session planes; the differential compares the
  admin plane's QUIT_MISSION notice and the released-peer fact, and the
  session planes' own packets are excluded by the documented prefix rule.
- UTF-8 stdin counts characters by UTF-8 start bytes (exact for the BMP);
  documented at `console.rs` `Stdin`.