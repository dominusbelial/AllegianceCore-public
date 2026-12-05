#!/usr/bin/env python3
"""RS-H03 — generate the time/RNG site inventory.

`sites.csv` is derived from three greps over the server + Core tree (the commands
are printed in SITES.md so a reviewer can re-derive the same rows), deduplicated by
file:line, and each row is then classified:

* **taped** — sim-affecting; the site reads through `Allegiance.Core.Determinism`
  (a `RecordingRandom`/`RecordingMapRandom` wrapper or a `TapeClock`/`Rng` helper),
  so its draw/sample is written as an `RngDraw`/`TimeSample` record;
* **diagnostic** — logging/metrics/telemetry only: the value cannot change a
  simulation decision or a wire byte (the reason column says why);
* **security** — real OS entropy (a CSPRNG, a GUID that authenticates); plan §4
  keeps it with the OS.

Run from the repository root: `python3 tools/rs-oracle/tapes/gen_sites.py`.
Site ids are frozen: an existing `site_id` is never renumbered.
"""
import csv
import os
import re
import subprocess
import sys

from sites_doc import write_markdown

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))

GREP_A = (
    "grep -rn --include=*.cs -E "
    "'new Random\\(|Random\\.Shared|DateTime\\.UtcNow|DateTimeOffset\\.UtcNow|"
    "Stopwatch\\.(GetTimestamp|StartNew)|Environment\\.TickCount(64)?|Guid\\.NewGuid|"
    "RandomNumberGenerator' src/Allegiance.Server src/Allegiance.Core"
    " | grep -v '/Determinism/'"
)
GREP_B = (
    "grep -rn --include=*.cs -E '\\.(Next|NextDouble|NextSingle|NextBytes|NextInt64)\\(' "
    "src/Allegiance.Core/Model/Mission.Treasure.cs src/Allegiance.Core/Sim/Weapon.cs "
    "src/Allegiance.Core/Sim/Ship.cs src/Allegiance.Core/Sim/Station.cs "
    "src/Allegiance.Core/Collision/Separate.cs src/Allegiance.Core/MapGen/MapRandom.cs "
    "src/Allegiance.Core/MapGen/MissionMapGenerator.cs src/Allegiance.Core/MapGen/MapGenContext.cs "
    "src/Allegiance.Core/Model/Mission.cs src/Allegiance.Core/Model/AlephExit.cs "
    "src/Allegiance.Server/Server.Lifecycle.cs src/Allegiance.Server/MapRotationConfig.cs"
)
GREP_C = (
    "grep -rn --include=*.cs -E 'TapeClock\\.|TapeSites\\.|Rng\\.(Next|NextDouble|NextSingle|"
    "NextGuid|NextBytes)' src/Allegiance.Server src/Allegiance.Core | grep -v '/Determinism/'"
)
# D — the RS-H03 review's plain-receiver check (RS-H04 item 0): a draw issued
# through the plain System.Random API on a receiver the recorder wraps (`_rand`,
# a `Random stream` parameter). It must be EMPTY: every such draw routes through
# `Rng.*` with a frozen site code, so recorder-on draws are named and ordered.
GREP_D = (
    "grep -rn --include=*.cs -E '(\\b_rand|\\bstream)\\.(Next|NextDouble|NextSingle|NextBytes|NextInt64)\\(' "
    "src/Allegiance.Server src/Allegiance.Core | grep -v '/Determinism/'"
)
COMMENT = re.compile(r"^[^:]+:\d+: *(//|/\*|\*)")

# ── curated dispositions for the sites that go through the seam ─────────────
# key = (path relative to repo, unique substring of the line)
# value = (logical stream, tape_stream_id, site code, operation, bounds, seeding, native cite)
NONE = "-"
NATIVE_RAND = "zlib/zmath.h:114-129; FedSrv/FedSrv.CPP:10245 (one process rand()/srand() per mission)"
TAPED = {
    ("src/Allegiance.Server/Server.Lifecycle.cs", "_rand = SimulationRandom"):
        ("mission", 1, 1, "new Random(seed) / new Random()", "int seed (32-bit)", "config benchmarkSeed, else Random()'s own seed", NATIVE_RAND),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "WarpExitRandom = new Random(warpSeed"):
        ("warp", 2, 18, "new Random(seed ^ 'WARP')", "int seed", "benchmarkSeed ^ 0x57415250, else SimulationRandom", "FedSrv/fsship.cpp:96-132"),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "Seed = seedOverride ?? cfg.Seed ?? Allegiance.Core.Determinism.Rng.Next"):
        ("map", 3, 19, "Next()", "[0, int.MaxValue)", "config seed / --map-seed, else the shared generator", "Igc/missionmap.cpp srand(iSeed) per run (P811)"),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "stream.Next();"):
        ("civ", 4, 25, "Next()", "int", "per-game civ stream seeded at :1383", NATIVE_RAND),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "_civSeedStreams.Add(game, Tape"):
        ("civ", 4, 24, "new Random(seed)", "int seed", "game.CivSeed, else OS CSPRNG (:1382)", NATIVE_RAND),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "mission.CreatedWallTime = ClockTape"):
        ("mission", 1, 4, "UTC now", "DateTime ticks", "OS UTC clock", "Igc/missionigc.cpp:4225-4230 (m_ftCreated)"),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "Rng.Next(mapSeedStream"):
        ("map", 3, 20, "Next()", "int", "mission generator (SimulationRandom)", NATIVE_RAND),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "Rng.Next(fileSeedStream"):
        ("map", 3, 20, "Next()", "int", "mission generator (SimulationRandom)", NATIVE_RAND),
    ("src/Allegiance.Server/MatchCivilizations.cs", "new Allegiance.Core.Determinism.RecordingRandom"):
        ("civ", 4, 26, "new Random(seed)", "int seed", "per-match civ seed", NATIVE_RAND),
    ("src/Allegiance.Server/MatchCivilizations.cs", "Rng.Next(random"):
        ("civ", 4, 26, "Next(count)", "[0, count)", "the match's civ stream", NATIVE_RAND),
    ("src/Allegiance.Server/GoalRotationConfig.cs", "new Allegiance.Core.Determinism.RecordingRandom"):
        ("goals", 5, 27, "new Random(seed)", "int seed", "per-match goal seed", NATIVE_RAND),
    ("src/Allegiance.Server/GoalRotationConfig.cs", "Rng.Next(random"):
        ("goals", 5, 27, "Next(n)", "[0, entries-1]", "the match's goal stream", NATIVE_RAND),
    ("src/Allegiance.Server/MapRotationConfig.cs", "state = (Tape is { } rotationTape"):
        ("rotation", 9, 33, "new Random(seed)", "int seed", "showcase.mapRotation seed, else OS CSPRNG (:108)", NATIVE_RAND),
    ("src/Allegiance.Server/MapRotationConfig.cs", "TapeSites.RotationSelectDraw"):
        ("rotation", 9, 34, "Next(n)", "[0, entries-1]", "the rotation stream", NATIVE_RAND),
    ("src/Allegiance.Server/MapRotationConfig.cs", "Rng.Next(state.Stream"):
        ("rotation", 9, 33, "Next()", "int", "the rotation stream", NATIVE_RAND),
    # RS-H04 item 0 — the RS-H03 review's plain `_rand` receivers, now routed.
    ("src/Allegiance.Server/Server.Combat.cs", "TapeSites.LootPartRoll"):
        ("mission", 1, 35, "Next(5)", "[0,5)", "the server's seeded mission stream (Server._rand)", "FedSrv.CPP:11686-11696 (randomInt(0,4)==0 per part)"),
    ("src/Allegiance.Server/Server.Combat.cs", "TapeSites.LootAmmoRoll"):
        ("mission", 1, 36, "Next(5)", "[0,5)", "the server's seeded mission stream (Server._rand)", "FedSrv.CPP:11699-11713 (ammo-pack 1-in-5)"),
    ("src/Allegiance.Server/Server.Combat.cs", "TapeSites.LootFuelRoll"):
        ("mission", 1, 37, "Next(5)", "[0,5)", "the server's seeded mission stream (Server._rand)", "FedSrv.CPP:11714-11728 (fuel-pack 1-in-5)"),
    ("src/Allegiance.Server/Server.Combat.cs", "TapeSites.FlagPedestalPick"):
        ("mission", 1, 38, "Next(candidates.Count)", "[0, candidates)", "the server's seeded mission stream (Server._rand)", "FedSrv.CPP:13906-13920 (eligible pedestal pick)"),
    ("src/Allegiance.Server/Server.TeamCiv.cs", "TapeSites.RandomCivPick"):
        ("mission", 1, 39, "Next(legal.Length)", "[0, legal civs)", "the server's seeded mission stream (Server._rand)", "teamscreen.cpp:1065-1067, :2683-2685 (randomInt(0, numCivs-1))"),
    ("src/Allegiance.Server/Server.cs", "TapeSites.RelaunchJitter"):
        ("mission", 1, 40, "NextDouble x3 (one per axis)", "[0,1) -> [-amplitude, amplitude]", "the server's seeded mission stream (Server._rand)", "FedSrv.CPP:12965-12967 (relaunch random(-0.5f,0.5f) per axis)"),
    ("src/Allegiance.Server/Server.cs", "TapeSites.EjectDirection"):
        ("mission", 1, 41, "NextDouble x2 (sinPitch, yaw)", "[0,1)", "the server's seeded mission stream (Server._rand)", "vector.cpp:37-49 (Vector::RandomDirection)"),
    ("src/Allegiance.Server/Server.UpdateCadence.cs", "TapeClock.MonotonicSeconds"):
        ("cadence", 6, 29, "monotonic seconds", "Stopwatch ticks / frequency", "OS monotonic clock", "FedSrv/FedSrv.CPP main loop cadence"),
    ("src/Allegiance.Server/Server.Timescale.cs", "TapeClock.SampleLong"):
        ("timescale", 7, 30, "monotonic ms elapsed", "ms since boot", "the time-dilation wall stopwatch", "P618 model (Server.Timescale.cs)"),
    ("src/Allegiance.Server/Server.Broadcast.cs", "double simDt = Allegiance.Core.Determinism.TapeClock.Sample"):
        ("timescale", 7, 31, "sim dt seconds", "period x scale", "computed (P612/P618)", "Igc/missionigc.cpp tick advance; P612"),
    ("src/Allegiance.Server/Server.Broadcast.cs", "TimeSources.TimeScale"):
        ("timescale", 7, 32, "time scale", "clamped [0.1,1.0]", "configured/auto controller", "P612/P618 time scale"),
    ("src/Allegiance.Core/Model/Mission.cs", "public Random Random { get; set; }"):
        ("mission", 1, 2, "ambient generator default", "n/a", "Random.Shared unless a caller supplies one", NATIVE_RAND),
    ("src/Allegiance.Core/Model/Mission.cs", "Random = random ?? Random.Shared"):
        ("mission", 1, 3, "generator installed", "n/a", "caller-supplied (server: the seeded mission stream)", NATIVE_RAND),
    ("src/Allegiance.Core/Model/Mission.cs", "public string ResearchEpoch"):
        ("cookie", 8, 28, "Guid.NewGuid()", "128-bit GUID", "OS entropy, recorded as two u64 halves", "port-only (research epoch identity; reaches TeamCiv.Epoch)"),
    ("src/Allegiance.Core/Model/Mission.cs", "Rng.NextGuid(taped"):
        ("cookie", 8, 28, "Guid.NewGuid()", "128-bit GUID", "OS entropy, recorded", "port-only"),
    ("src/Allegiance.Core/Model/AlephExit.cs", "Rng.NextSingle(rng, TapeSites.WarpExitSeed"):
        ("warp", 2, 18, "NextSingle x5 (pitch, yaw, roll, up, right)", "[0,1) scaled by random(min,max)", "the warp stream", "FedSrv/fsship.cpp:113-132"),
    ("src/Allegiance.Core/Sim/Weapon.cs", "Rng.NextDouble(_rng ?? _ship.Mission"):
        ("weapon", 1, 5, "NextDouble x2 per shot (r, a)", "[0, dispersion), [0, 2pi)", "the mission stream", "Igc/weaponIGC.cpp:262-267"),
    ("src/Allegiance.Core/Model/Mission.Treasure.cs", "Rng.Next(random, TapeSites.TreasureChoice"):
        ("treasure", 1, 6, "Next(total)", "[1, total+1)", "the mission stream", "Igc/missionigc.cpp:4125-4214"),
    ("src/Allegiance.Core/Model/Mission.Treasure.cs", "TapeSites.TreasurePositionZ"):
        ("treasure", 1, 7, "NextDouble", "[0,1)", "the mission stream", "Igc/missionigc.cpp:4158-4169"),
    ("src/Allegiance.Core/Model/Mission.Treasure.cs", "TapeSites.TreasurePositionAngle"):
        ("treasure", 1, 8, "NextDouble", "[0,1)", "the mission stream", "Igc/missionigc.cpp:4158-4169"),
    ("src/Allegiance.Core/Model/Mission.Treasure.cs", "TapeSites.TreasurePositionDistance"):
        ("treasure", 1, 9, "NextDouble", "[0,1) -> cube root", "the mission stream", "Igc/missionigc.cpp:4158-4169"),
    ("src/Allegiance.Core/Model/Mission.Treasure.cs", "TapeSites.TreasureAmount"):
        ("treasure", 1, 10, "Next(min,max)", "part amount bounds", "the mission stream", "Igc/treasureIGC.cpp:46-92"),
    ("src/Allegiance.Core/Model/Mission.Treasure.cs", "TapeSites.TreasureLifetime"):
        ("treasure", 1, 11, "NextDouble", "[0,1) -> 300..600 s", "the mission stream", "Igc/treasureIGC.cpp:46-92"),
    ("src/Allegiance.Core/Model/Mission.Treasure.cs", "TapeSites.TreasureNeutralPick"):
        ("treasure", 1, 12, "Next(neutral.Length)", "[0, sectors)", "the mission stream", "FedSrv/FedSrv.CPP:13847-13868"),
    ("src/Allegiance.Core/Sim/Ship.cs", "TapeSites.ShipHullVector"):
        ("mission", 1, 13, "NextDouble x2 (u, phi)", "[0,1)", "the mission stream", "zlib/vector.cpp:37-46; FedSrv.CPP:4329"),
    ("src/Allegiance.Core/Sim/Ship.cs", "TapeSites.ShipRoll"):
        ("mission", 1, 14, "NextDouble", "[0,1)", "the mission stream", "FedSrv.CPP:5697-5705 (chaff spoof roll)"),
    ("src/Allegiance.Core/Sim/Ship.cs", "TapeSites.ShipChatter"):
        ("chatter", 1, 15, "NextSingle", "[0,1)", "the mission stream", "Igc/shipIGC.cpp:2308-2350; shipIGC.h:1723-1734"),
    ("src/Allegiance.Core/Sim/Station.cs", "TapeSites.StationLaunch"):
        ("mission", 1, 16, "NextDouble x2..5", "[0,1)", "the mission stream", "Igc/stationIGC.cpp:299-382"),
    ("src/Allegiance.Core/Collision/Separate.cs", "TapeSites.CollisionDirection"):
        ("mission", 1, 17, "NextDouble x2", "[0,1)", "the mission stream", "zlib/vector.cpp:37-46 (coincident centres)"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "public int Next() => Allegiance.Core.Determinism.Rng"):
        ("map", 3, 21, "Next()", "int", "the map stream", "Igc/mapmakerigc.cpp rand()"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "MapRandomNextMax"):
        ("map", 3, 22, "Next(min,max)", "caller bounds", "the map stream", "Igc/common.cpp:3052-3054"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "MapRandomNextDouble"):
        ("map", 3, 23, "NextDouble", "[0,1)", "the map stream", "Igc/mapmakerigc.cpp rand()"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "public int Next() => _rng.Next();"):
        ("map", 3, 21, "Next()", "int", "the map stream (seeded)", "Igc/mapmakerigc.cpp rand()"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "public int Next(int min, int max) => _rng.Next(min, max);"):
        ("map", 3, 22, "Next(min,max)", "caller bounds", "the map stream (seeded)", "Igc/common.cpp:3052-3054"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "public double NextDouble() => _rng.NextDouble();"):
        ("map", 3, 23, "NextDouble", "[0,1)", "the map stream (seeded)", "Igc/mapmakerigc.cpp rand()"),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "TapeSites.CivSeedDraw"):
        ("civ", 4, 25, "Next()", "int", "per-game civ stream seeded at :1404", NATIVE_RAND),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "_civSeedStreams.Add(game, Tape"):
        ("civ", 4, 24, "new Random(seed)", "int seed", "game.CivSeed, else OS CSPRNG", NATIVE_RAND),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "TapeStreams.Civ, civTape"):
        ("civ", 4, 24, "new Random(seed)", "int seed", "game.CivSeed, else OS CSPRNG", NATIVE_RAND),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "DateTimeOffset.UtcNow"):
        ("mission", 1, 4, "UTC now", "DateTime ticks", "OS UTC clock", "Igc/missionigc.cpp:4225-4230 (m_ftCreated)"),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "TapeSites.MissionCreatedWallTime"):
        ("mission", 1, 4, "UTC now", "DateTime ticks", "OS UTC clock", "Igc/missionigc.cpp:4225-4230 (m_ftCreated)"),
    ("src/Allegiance.Server/Server.Lifecycle.cs", "Random.Shared, tape, Allegiance.Core.Determinism.TapeStreams.Map"):
        ("map", 3, 19, "Next()", "[0, int.MaxValue)", "config seed / --map-seed, else the shared generator", "Igc/missionmap.cpp srand(iSeed) per run (P811)"),
    ("src/Allegiance.Core/Model/Mission.cs", "CreatedWallTime { get; internal set; } = DateTimeOffset.UtcNow"):
        ("mission", 1, 4, "UTC now (default)", "DateTime ticks", "OS UTC clock, overwritten at mission creation", "Igc/missionigc.cpp:4225-4230"),
    ("src/Allegiance.Core/Collision/Separate.cs", "RandomDirection(random ?? Random.Shared)"):
        ("mission", 1, 17, "NextDouble x2 via RandomDirection", "[0,1)", "the mission stream", "zlib/vector.cpp:37-46 (coincident centres)"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "public int Next() => Random.Shared.Next();"):
        ("map", 3, 21, "Next()", "int", "the ambient shared generator (unseeded run)", "Igc/mapmakerigc.cpp rand()"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "public int Next(int min, int max) => Random.Shared.Next(min, max);"):
        ("map", 3, 22, "Next(min,max)", "caller bounds", "the ambient shared generator (unseeded run)", "Igc/common.cpp:3052-3054"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "public double NextDouble() => Random.Shared.NextDouble();"):
        ("map", 3, 23, "NextDouble", "[0,1)", "the ambient shared generator (unseeded run)", "Igc/mapmakerigc.cpp rand()"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "_tape.Rng(Allegiance.Core.Determinism.TapeStreams.Map, TapeSites.MapRandomNext,"):
        ("map", 3, 21, "Next()", "int", "the map stream", "Igc/mapmakerigc.cpp rand()"),
    ("src/Allegiance.Server/Server.Lifecycle.cs", ": new Random(seed));"):
        ("civ", 4, 24, "new Random(seed)", "int seed", "game.CivSeed, else OS CSPRNG", NATIVE_RAND),
    ("src/Allegiance.Server/MapRotationConfig.cs", "new Allegiance.Core.Determinism.RecordingRandom(new Random(seed)"):
        ("rotation", 9, 33, "new Random(seed)", "int seed", "showcase.mapRotation seed, else OS CSPRNG (:108)", NATIVE_RAND),
    ("src/Allegiance.Server/MapRotationConfig.cs", ": new Random(seed), seed, 0, -1);"):
        ("rotation", 9, 33, "new Random(seed)", "int seed", "showcase.mapRotation seed, else OS CSPRNG (:108)", NATIVE_RAND),
    ("src/Allegiance.Server/MapRotationConfig.cs", "int index = stream.Next(Entries.Length"):
        ("rotation", 9, 34, "Next(n)", "[0, entries-1]", "the rotation stream", NATIVE_RAND),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "int value = _inner.Next();"):
        ("map", 3, 21, "Next()", "int", "the map stream", "Igc/mapmakerigc.cpp rand()"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "int value = _inner.Next(min, max);"):
        ("map", 3, 22, "Next(min,max)", "caller bounds", "the map stream", "Igc/common.cpp:3052-3054"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "double value = _inner.NextDouble();"):
        ("map", 3, 23, "NextDouble", "[0,1)", "the map stream", "Igc/mapmakerigc.cpp rand()"),
    ("src/Allegiance.Core/MapGen/MapRandom.cs", "TapeSites.MapRandomNext, _ordinal++,"):
        ("map", 3, 21, "Next()", "int", "the map stream", "Igc/mapmakerigc.cpp rand()"),
    ("src/Allegiance.Core/Sim/Ship.cs", "var r = rng ?? Mission?.Random ?? Random.Shared;"):
        ("mission", 1, 14, "generator choice for the chaff roll", "n/a", "the mission stream (or the caller's rng)", "FedSrv.CPP:5697-5705"),
    ("src/Allegiance.Core/Sim/Station.cs", "random ??= ship.Mission?.Random ?? Random.Shared;"):
        ("mission", 1, 16, "generator choice for launch jitter", "n/a", "the mission stream (or the caller's random)", "Igc/stationIGC.cpp:299-382"),
    ("src/Allegiance.Core/MapGen/MapGenContext.cs", "_rng.Next(0,"):
        ("map", 3, 22, "Next(max)", "[0, cluster names)", "the map stream", "Igc/common.cpp cluster names"),
}

# ── file-level dispositions for everything else ─────────────────────────────
SECURITY = {
    ("src/Allegiance.Core/Transport/StunBinding.cs", "RandomNumberGenerator"):
        "STUN transaction id from the OS CSPRNG; NAT binding identity, never a sim input",
    ("src/Allegiance.Core/Transport/UdpTransport.cs", "RandomNumberGenerator"):
        "UDP cookie secret / hello challenge from the OS CSPRNG (address validation)",
    ("src/Allegiance.Core/Discovery/DiscoveryProtocol.cs", "Random.Shared.NextBytes"):
        "discovery nonce from the OS CSPRNG (anti-spoofing), not a sim input",
    ("src/Allegiance.Core/Identity/JoinTokens.cs", "Guid.NewGuid"):
        "token id GUID: authentication entropy; a replay never mints tokens",
    ("src/Allegiance.Server/Server.Identity.cs", "DateTimeOffset.UtcNow"):
        "credential/token expiry wall clock: authentication decision, outside the sim",
    ("src/Allegiance.Server/Server.Lifecycle.cs", "RandomNumberGenerator.GetInt32"):
        "OS CSPRNG picks a civ seed when none is configured; the resulting stream's draws are taped (site 24/25)",
    ("src/Allegiance.Server/MapRotationConfig.cs", "RandomNumberGenerator.GetInt32"):
        "OS CSPRNG picks the rotation seed; that seed's draws are taped (site 33)",
}

DIAGNOSTIC_DEFAULT = (
    "logging/metrics/telemetry only: the value is printed or counted, never feeds a "
    "sim decision or a wire byte"
)

SPECIFIC_DIAGNOSTIC = {
    "src/Allegiance.Server/Server.Lifecycle.cs:2207":
        "pre-logon admission deadline (wall clock); the timeout's effect is RS-H02's AdmissionTimeout record and a replay fixture never reaches the 20 s deadline",
    "src/Allegiance.Server/Server.Lifecycle.cs:2228":
        "start of the same pre-logon deadline; the decision is recorded as AdmissionTimeout, not re-derived from the clock",
    "src/Allegiance.Server/Server.Lifecycle.cs:1741":
        "boot step timing printout",
    "src/Allegiance.Server/ServerHost.cs:254":
        "P645 ping reply throttle: a transport courtesy reply, not simulation state (RS-H27 owns the writer tape)",
    "src/Allegiance.Server/Server.BroadcastTelemetry.cs:633":
        "telemetry row timestamp",
    "src/Allegiance.Server/BroadcastTelemetry.cs:433":
        "injectable telemetry clock",
    "src/Allegiance.Server/MapRotationConfig.cs:108":
        "OS CSPRNG picks the rotation seed; the seed's draws are taped (site 33) and its effect on the map is the taped map stream",
    "src/Allegiance.Server/Server.Lifecycle.cs:1382":
        "OS CSPRNG picks a civ seed when none is configured; the resulting stream's draws are taped (site 24/25)",
}


def run_grep(command):
    # grep exits 1 when nothing matches: an empty command D is the expected,
    # asserted state (no plain draw on a taped receiver), not an error.
    out = subprocess.run(command, shell=True, cwd=ROOT, capture_output=True, text=True).stdout
    return [line for line in out.splitlines() if line and not COMMENT.match(line)]


def parse(lines):
    rows = []
    for line in lines:
        path, number, text = line.split(":", 2)
        rows.append((os.path.relpath(os.path.join(ROOT, path), ROOT), int(number), text))
    return rows


def classify(path, number, text):
    matches = [(len(needle), value) for (p, needle), value in TAPED.items() if p == path and needle in text]
    if matches:
        _, (stream, tape_stream, code, op, bounds, seeding, native) = max(matches, key=lambda m: m[0])
        return dict(stream=stream, tape_stream=tape_stream, code=code, operation=op,
                    bounds=bounds, seeding=seeding, disposition="taped", native=native,
                    why="sim-affecting; the value is drawn/read through Allegiance.Core.Determinism and written as a typed record")
    if path.endswith("MissionMapGenerator.cs") and ".NextDouble(" in text:
        return dict(stream="map", tape_stream=3, code=23, operation="NextDouble", bounds="[0,1)",
                    seeding="the map stream", disposition="taped", native="Igc/mapmakerigc.cpp rand()",
                    why="sim-affecting; drawn through the taped IMapRandom wrapper (method-level site 23)")
    if path.endswith("MissionMapGenerator.cs") and ".Next(" in text:
        return dict(stream="map", tape_stream=3, code=22, operation="Next(min,max)/Next(max)",
                    bounds="caller bounds", seeding="the map stream", disposition="taped",
                    native="Igc/common.cpp:3052-3054",
                    why="sim-affecting; drawn through the taped IMapRandom wrapper (method-level site 22)")
    for (p, needle), why in SECURITY.items():
        if p == path and needle in text:
            return dict(stream="-", tape_stream="-", code="-", operation="-", bounds="-", seeding="-",
                        disposition="security", native="-", why=why)
    key = f"{path}:{number}"
    why = SPECIFIC_DIAGNOSTIC.get(key, DIAGNOSTIC_DEFAULT)
    return dict(stream="-", tape_stream="-", code="-", operation="-", bounds="-", seeding="-",
                disposition="diagnostic", native="-", why=why)


def main():
    a = parse(run_grep(GREP_A))
    b = parse(run_grep(GREP_B))
    c = parse(run_grep(GREP_C))
    d = parse(run_grep(GREP_D))
    seen = {}
    order = []
    duplicates = 0
    for row in a + b + c + d:
        if "/Determinism/" in row[0]:
            continue          # the seam itself, not a site
        key = (row[0], row[1])
        if key in seen:
            duplicates += 1
            continue
        seen[key] = True
        order.append(row)
    order.sort(key=lambda r: (r[0], r[1]))

    out_dir = os.path.join(ROOT, "tools", "rs-oracle", "tapes")
    os.makedirs(out_dir, exist_ok=True)
    with open(os.path.join(out_dir, "sites.csv"), "w", newline="") as f:
        writer = csv.writer(f, lineterminator="\n")
        writer.writerow(["site_id", "path", "line", "stream", "tape_stream_id", "site_code",
                         "sample", "operation", "bounds", "seeding", "disposition", "native_cite", "why"])
        for index, (path, number, text) in enumerate(order, start=1):
            info = classify(path, number, text)
            writer.writerow([index, path, number, info["stream"], info["tape_stream"], info["code"],
                             text.strip(), info["operation"], info["bounds"], info["seeding"],
                             info["disposition"], info["native"], info["why"]])

    taped = sum(1 for i, (p, n, t) in enumerate(order, 1) if classify(p, n, t)["disposition"] == "taped")
    security = sum(1 for i, (p, n, t) in enumerate(order, 1) if classify(p, n, t)["disposition"] == "security")
    diagnostic = len(order) - taped - security
    files = len({r[0] for r in order})
    write_markdown(out_dir, order, classify, (len(a), len(b), len(c), len(d), duplicates),
                   (GREP_A, GREP_B, GREP_C, GREP_D))
    print(f"command A: {len(a)} rows; command B: {len(b)} rows; command C: {len(c)} rows; "
          f"command D: {len(d)} rows (must be 0 — plain draws on a taped receiver); {duplicates} duplicate rows")
    print(f"sites.csv: {len(order)} rows over {files} files — {taped} taped, {diagnostic} diagnostic, {security} security")
    return 0


if __name__ == "__main__":
    sys.exit(main())
