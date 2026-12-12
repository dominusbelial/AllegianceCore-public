"""Tapes for the RS-H51 combat-aftermath oracle.

Every tape is data (JSON): check.py writes it to .scratch, the C# driver and
the Rust driver replay it and dump the canonical trace, and check.py compares
the bytes strictly. Three tapes:

  smoke    — the boot world, one tick: proves the harness, the world build
             and the canonicalization all agree.
  scripted — the hand-authored coverage suite on the frozen world facts:
             the damage-track death path with assist + eject, the NPC death
             path, the station rescue, the station-kill rescue, partial-death
             bookkeeping, station capture (old side has exactly one restart
             station left — the elimination chat fires), the first station's
             destruction (the surviving side restarts on the synthetic
             injection), and the double elimination (both last stations die
             in one step — the side-departure cascade runs twice).
  live     — the public RS-H36 v1/combat.json recording timeline (1,200
             recorded ticks at dt 0.05 s) replayed as the mission clock —
             EVERY recorded tick is a compared step — with the scripted
             aftermath events interleaved at recorded tick boundaries. The
             aftermath slice is event-driven (the surrounding sim is not
             ticked; the report states the scope): the clock, counters,
             lifecycle states, alerts and draw counts are compared after
             every tick.
"""
import json
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]


def f64(x):
    # The driver parses these as bare hex UInt64 bit patterns.
    return "%016x" % struct.unpack("<Q", struct.pack("<d", float(x)))[0]


def _facts(name="facts.json"):
    """The frozen world facts (tools/rs-loss-oracle/facts.json — measured
    from the production C# and re-asserted fail-closed on every run) plus the
    boot world's two RNG seeds. The driver replaces Mission.Random and the
    server's _rand with counting System.Random instances seeded exactly
    these, so the draw streams (loot direction/rolls, eject direction) match
    the production world's seed-for-seed; the C# re-measures everything else
    fail-closed.

    RS-F10: the scale fixtures keep the frozen XXV_simple world; the
    more-than-16-sector fixture freezes its own map's facts in
    `facts-bigmap.json` (booted with `RS_H51_MAP=m2xWE.igc`)."""
    facts = json.loads((ROOT / "tools/rs-loss-oracle" / name).read_text())
    facts["missionSeed"] = 20261204   # XXV_simple.igc mission seed (measured)
    facts["serverSeed"] = 12052026    # Allegiance.Server _rand seed (measured)
    return facts


# The synthetic injection (AttachStation template clone; the driver marks it
# mission-less — the injection leaves Station.Mission null, so the P752 side
# base-kill credit is a no-op for it). Side 0's second restart station: it
# keeps side 0 alive through the first station kill and makes the final
# double-elimination possible.
EXTRA = [
    {"template": 1051, "stationId": 1053, "side": 0, "cluster": 1053,
     "name": "Outpost", "x": 10.0, "y": 0.0, "z": 0.0},
]


def _players():
    return [
        {"conn": 700, "shipId": 10000, "side": 0, "hull": 14,
         "x": 0.0, "y": 0.0, "z": 0.0, "vx": 0.0, "vy": 0.0, "vz": 0.0,
         "parts": [{"part": 9, "mount": 0, "amount": 1, "fraction": 240}],
         "ammo": 50, "fuel": 30.0},
        {"conn": 701, "shipId": 10001, "side": 1, "hull": 14,
         "x": 100.0, "y": 0.0, "z": 0.0, "vx": 0.0, "vy": 0.0, "vz": 0.0,
         "parts": [], "ammo": 0, "fuel": 0.0},
        {"conn": 702, "shipId": 10002, "side": 0, "hull": 14,
         "dockStation": 1051, "x": 0.0, "y": 0.0, "z": 0.0,
         "vx": 0.0, "vy": 0.0, "vz": 0.0, "parts": [], "ammo": 0, "fuel": 0.0},
        {"conn": 703, "shipId": 10003, "side": 1, "hull": 14,
         "x": 100.0, "y": 10.0, "z": 0.0, "vx": 0.0, "vy": 0.0, "vz": 0.0,
         "parts": [], "ammo": 0, "fuel": 0.0},
        {"conn": 704, "shipId": 10004, "side": 1, "hull": 14,
         "x": 100.0, "y": 20.0, "z": 0.0, "vx": 0.0, "vy": 0.0, "vz": 0.0,
         "parts": [], "ammo": 0, "fuel": 0.0},
    ]


NPCS = [
    {"conn": 0, "shipId": 10100, "side": 1, "hull": 14,
     "x": 100.0, "y": 30.0, "z": 0.0, "vx": 0.0, "vy": 0.0, "vz": 0.0,
     "parts": [], "ammo": 0, "fuel": 0.0},
    {"conn": 0, "shipId": 10101, "side": 1, "hull": 14,
     "x": 100.0, "y": 0.0, "z": 10.0, "vx": 0.0, "vy": 0.0, "vz": 0.0,
     "parts": [], "ammo": 0, "fuel": 0.0},
]

BOARDINGS = [{"child": 10101, "parent": 10001}]


def _dmg(now, ship, by, amount, p1=(100.0, 0.0, 0.0), p2=(0.0, 0.0, 0.0)):
    return {"mode": "damage", "ship": ship, "by": by, "amount": amount,
            "type": 0, "now": f64(now),
            "p1": [float(p1[0]), float(p1[1]), float(p1[2])],
            "p2": [float(p2[0]), float(p2[1]), float(p2[2])]}


def _destroy(station, by, now):
    return {"mode": "destroy", "station": station, "by": by, "amount": 100000.0,
            "type": 0, "now": f64(now),
            "p1": [0.0, 0.0, 0.0], "p2": [0.0, 0.0, 0.0]}


def smoke():
    return {"facts": _facts(), "extraStations": [],
            "players": _players(), "npcs": NPCS, "boardings": BOARDINGS,
            "steps": [{"mode": "tick", "now": f64(0.0)}]}


def scripted():
    steps = [
        # 0. A lives count (the lives-decrement rule's baseline).
        {"mode": "lives", "lives": 3},
        # 1-3. The damage-track death path: shields eat it, armor chips,
        #      then the kill (eject + lifepod respawn + kill credit + assist).
        _dmg(1.0, 10001, 10000, 50.0),
        _dmg(1.5, 10001, 10002, 30.0),
        _dmg(2.0, 10001, 10000, 150.0),
        # 4-5. The NPC death paths (no owner): kill credit, no respawn.
        _dmg(2.5, 10100, 10000, 500.0),
        _dmg(3.0, 10101, 10000, 500.0, p2=(100.0, 0.0, 0.0)),
        # 6. The station rescue: the side's station docks the pod.
        {"mode": "rescue", "pod": 10001, "by": 10003},
        # 7-8. A second kill, then the station-kill rescue (the pod docks
        #      the OTHER side's station via perform_station_rescue).
        _dmg(3.5, 10003, 10000, 500.0),
        {"mode": "rescuestation", "pod": 10003, "station": 1052},
        # 9-10. Partial-death bookkeeping (deaths counters + side tallies).
        {"mode": "deathset", "player": 1, "deaths": 5},
        {"mode": "deathset", "player": 2, "deaths": 5},
        # 11. The capture of side 0's station by the opposing side: side 0
        #     has exactly one restart station left (the injection) — the
        #     capture still re-sides and credits; the old side keeps playing.
        {"mode": "capture", "station": 1051, "by": 10004},
        # 12. The first station's destruction: side 0 restarts on the
        #     injection (1053); side 1 keeps 1052.
        _destroy(1051, 10000, 4.0),
        # 13. The unlist control: park the mission out of the server's live
        #     list so the P439 post-game-over rotation (RS-H52 territory)
        #     cannot migrate the peers mid-tape.
        {"mode": "unlist"},
        # 14. The double elimination: both last stations die in one step —
        #     the side-departure cascade runs for BOTH sides.
        {"mode": "bothdestroy",
         "a": _destroy(1052, 10000, 4.5),
         "b": _destroy(1053, 10004, 4.5)},
    ]
    return {"facts": _facts(), "extraStations": EXTRA,
            "players": _players(), "npcs": NPCS, "boardings": BOARDINGS,
            "steps": steps}


def live():
    """The live-sourced run: the public RS-H36 v1/combat.json recording
    timeline (1,200 recorded ticks at dt 0.05 s) replayed as the mission
    clock — EVERY recorded tick is a compared step — with the scripted
    aftermath events interleaved at recorded tick boundaries. The aftermath
    slice is event-driven (the surrounding sim is not ticked; the report
    states the scope): the clock, counters, lifecycle states, alerts and
    draw counts are compared after every tick.

    The story on the real two-station world: the kill/eject/rescue suite, a
    mid-match SIDE DEPARTURE (side 0 eliminated by peer departure — the
    no-kills variant), the capture of side 0's station by the surviving side,
    the station kill with docked ships (the ghost pod RELOCATES to the
    survivor's other restart base with its TELEPORT_ACK; the live pilot's pod
    undocks), and the final destruction of the last station."""
    ticks = json.loads(
        (ROOT / "tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json")
        .read_text()
    )["ticks"]
    dts = [struct.unpack("<d", struct.pack("<Q", int(t["dt"], 16)))[0] for t in ticks]
    now = 0.0
    times = []
    for dt in dts:
        now += dt
        times.append(round(now, 10))

    # The events fire right AFTER the recorded tick at the given index.
    events = {
        50: [
            _dmg(times[50], 10001, 10000, 50.0),
            _dmg(times[50], 10001, 10002, 30.0),
            _dmg(times[50], 10001, 10000, 150.0),
        ],
        100: [
            _dmg(times[100], 10100, 10000, 500.0),
            _dmg(times[100], 10101, 10000, 500.0, p2=(100.0, 0.0, 0.0)),
        ],
        150: [{"mode": "rescue", "pod": 10001, "by": 10003}],
        200: [_dmg(times[200], 10003, 10000, 500.0)],
        250: [{"mode": "rescuestation", "pod": 10003, "station": 1052}],
        300: [{"mode": "deathset", "player": 1, "deaths": 5}],
        # The side departure mid-match (the no-kills peer-departure
        # elimination). The unlist control parks the mission out of the
        # server's live list first so the P439 rotation (RS-H52) cannot
        # migrate the peers mid-tape.
        350: [{"mode": "unlist"}, {"mode": "depart", "side": 0}],
        # The capture of side 0's station by the surviving side (old side
        # already inactive — the capture still re-sides and credits).
        400: [{"mode": "capture", "station": 1051, "by": 10004}],
        # The station kill with docked ships: the ghost pod relocates to the
        # survivor's other restart base (TELEPORT_ACK), the live pod undocks.
        450: [_destroy(1052, 10000, times[450])],
        # The last station's destruction: the final elimination.
        500: [_destroy(1051, 10000, times[500])],
    }
    steps = []
    for k, t in enumerate(times):
        steps.append({"mode": "tick", "now": f64(t)})
        for m in events.get(k, ()):
            steps.append(m)

    return {"facts": _facts(), "extraStations": EXTRA[:0],
            "players": _players(), "npcs": NPCS, "boardings": BOARDINGS,
            "steps": steps}


# ── RS-F10 scale fixtures ─────────────────────────────────────────────────
#
# The H51 fixed capacities were 24 ships, 8 peers, 8 stations, 16 sectors and
# 12 parts per ship. These tapes are at real mission scale and run through the
# SAME production C# handlers as the RS-H51 tapes: the C# server sizes its
# lists from the mission, so the byte-for-byte comparison is the proof that
# the Rust engine now does too.

MINER_HULL = 1    # a DataHullTypeIGC HabmMiner hull (facts.json carbon hull)
BUILDER_HULL = 4  # a DataHullTypeIGC HabmBuilder hull


def _fleet(per_side, ship_base=10000, conn_base=700, parts=1, sector=None):
    """2 sides × `per_side` players, each with one mounted gun part (the loot
    rolls read the per-ship part list). `sector` may be a callable mapping the
    player index to a mission cluster id."""
    players = []
    for side in (0, 1):
        for i in range(per_side):
            k = side * per_side + i
            p = {
                "conn": conn_base + k,
                "shipId": ship_base + k,
                "side": side,
                "hull": 14,
                "x": 100.0 * side + 2.0 * i,
                "y": 2.0 * (k % 10),
                "z": -2.0 * (k % 7),
                "vx": 0.0, "vy": 0.0, "vz": 0.0,
                "parts": [{"part": 9, "mount": m, "amount": 1, "fraction": 240}
                          for m in range(parts)],
                "ammo": 40, "fuel": 20.0,
            }
            if sector is not None:
                p["sector"] = sector(k)
            players.append(p)
    return players


def _npc(ship_id, side, hull, x, y, z=0.0, sector=None):
    out = {"conn": 0, "shipId": ship_id, "side": side, "hull": hull,
           "x": x, "y": y, "z": z, "vx": 0.0, "vy": 0.0, "vz": 0.0,
           "parts": [], "ammo": 0, "fuel": 0.0}
    if sector is not None:
        out["sector"] = sector
    return out


def scale50():
    """(a) 2 sides × 50 players (>24 live ships) plus NPC miners/builders, with
    a ship ejection, a pod's true death, NPC deaths and a station kill whose
    docked pilots vacate. Side 0 owns the injected second restart base, so the
    station kill never eliminates a side.

    The EJECT is the tape's FIRST death: its server-RNG draws then sit at the
    stream positions the frozen RS-H51 goldens already prove byte-identical
    (the eject direction's `MathF.Sin`/`f32::sin` differ by 1 ULP for some
    yaw draws — see the report's deferred H43 finding)."""
    players = _fleet(50)
    # The ejecting pilot carries no mounted parts/ammo/fuel: no loot draw can
    # precede its eject-direction draws.
    players[50]["parts"] = []
    players[50]["ammo"] = 0
    players[50]["fuel"] = 0.0
    # The docked pilots (the station kill's VacateStation walk).
    players[1]["dockStation"] = 1051
    players[3]["dockStation"] = 1051
    players[52]["dockStation"] = 1052
    npcs = [
        _npc(10100, 1, MINER_HULL, 150.0, 0.0),
        _npc(10101, 1, BUILDER_HULL, 150.0, 5.0),
        _npc(10102, 0, MINER_HULL, 0.0, 5.0),
    ]
    steps = [
        {"mode": "lives", "lives": 3},
        # The ejection (kill credit + assist + pod conversion). It is the first
        # death, so its direction draws are the tape-proven ones.
        _dmg(1.0, 10050, 10000, 500.0),
        # The ejected pod's true death (lifepod hull -> respawn, no eject).
        _dmg(1.5, 10050, 10001, 500.0),
        # The NPC miner/builder deaths (no owner -> no respawn).
        _dmg(2.0, 10100, 10000, 500.0),
        _dmg(2.5, 10101, 10002, 500.0),
        _dmg(3.0, 10102, 10051, 500.0),
        # The station kill: side 0 keeps its injected restart base; the docked
        # pilots vacate (cookie rotation + the ghost relocation search).
        _destroy(1051, 10051, 6.0),
        {"mode": "tick", "now": f64(6.5)},
    ]
    return {"facts": _facts(), "extraStations": EXTRA,
            "players": players, "npcs": npcs, "boardings": [],
            "steps": steps}


def scale100():
    """(b) 2 sides × 100 players (200 peers / 200 ships): an ejection that is
    the tape's first death (the tape-proven direction draws), the pod's true
    death, NPC deaths and a station kill."""
    players = _fleet(100)
    # Ship 10100 (side 1, the tape's first death) carries no loot loadout, so
    # its eject-direction draws are the tape-proven stream positions.
    players[100]["parts"] = []
    players[100]["ammo"] = 0
    players[100]["fuel"] = 0.0
    players[4]["dockStation"] = 1051
    npcs = [_npc(10200, 1, MINER_HULL, 200.0, 0.0)]
    steps = [
        {"mode": "lives", "lives": 3},
        _dmg(1.0, 10100, 10000, 1500.0),
        _dmg(1.5, 10100, 10001, 1500.0),
        _dmg(2.0, 10200, 10050, 500.0),
        {"mode": "tick", "now": f64(3.0)},
    ]
    return {"facts": _facts(), "extraStations": EXTRA,
            "players": players, "npcs": npcs, "boardings": [],
            "steps": steps}


BIGMAP_SECTORS = [1050, 1051, 1052, 1053, 1054, 1055, 1056, 1057, 1058, 1059,
                  1060, 1061, 1062, 1063, 1064, 1065, 1066, 1067, 1068, 1069,
                  1070, 1071, 1072, 1073, 1074, 1075]


def bigmap():
    """(c) a map with more than 16 sectors (m2xWE.igc: 26 clusters, 4 restart
    stations) and a side elimination whose ships sit in DIFFERENT sectors —
    the sector-order × model-order walk and the per-sector audiences are then
    directly observable. Both of side 1's restart stations die in one step, so
    the DeactivateSide cascade runs over side 1's ships in sector order."""
    players = _fleet(6, sector=lambda k: BIGMAP_SECTORS[(k * 5) % len(BIGMAP_SECTORS)])
    players[0]["dockStation"] = 4290   # side 1's station (vacated by the kill)
    npcs = [_npc(10300, 1, MINER_HULL, 300.0, 0.0, sector=1075),
            _npc(10301, 0, BUILDER_HULL, 0.0, 0.0, sector=1060)]
    steps = [
        {"mode": "lives", "lives": 3},
        # A kill and an eject in the ships' own sectors (the same-sector
        # audiences differ per sector).
        _dmg(1.0, 10300, 10000, 500.0),
        _dmg(1.5, 10006, 10000, 60.0),
        _dmg(2.0, 10006, 10001, 60.0),
        _dmg(2.5, 10006, 10000, 1500.0),
        # Both of side 1's restart stations in one step: the side-elimination
        # cascade (sector order × model order).
        {"mode": "bothdestroy",
         "a": _destroy(4290, 10000, 3.0),
         "b": _destroy(4291, 10000, 3.0)},
        {"mode": "tick", "now": f64(3.5)},
    ]
    return {"facts": _facts("facts-bigmap.json"), "extraStations": [],
            "players": players, "npcs": npcs, "boardings": [],
            "steps": steps}


def parts():
    """(d) a ship with more than 12 mounted parts: the C# `Ship.MountPart`
    allows up to the wire's 255-part cap (Ship.cs:3408-3421), and the loot leg
    rolls once per mounted part, so the draw counts and the drop rows prove the
    per-ship list is sized by the ship, not by a fixed H12. The victim is an
    NPC (no owner), so its death is a real death and no eject direction draw
    follows the 22 loot rolls."""
    players = _players()
    npcs = [_npc(10200, 1, 14, 100.0, 30.0)]
    npcs[0]["parts"] = [{"part": 9, "mount": m, "amount": 1, "fraction": 240}
                        for m in range(20)]
    npcs[0]["ammo"] = 10
    npcs[0]["fuel"] = 5.0
    steps = [
        {"mode": "lives", "lives": 3},
        # 20 mounted parts + ammo + fuel: 22 server-RNG rolls and their
        # mission-RNG treasure directions, then the real NPC death.
        _dmg(1.0, 10200, 10000, 500.0),
        {"mode": "tick", "now": f64(1.5)},
    ]
    return {"facts": _facts(), "extraStations": EXTRA,
            "players": players, "npcs": npcs, "boardings": [],
            "steps": steps}


# ── RS-F12 eject-direction parity ─────────────────────────────────────────
#
# `Vector::operator/(float)` multiplies by the reciprocal (zlib/vector.h:158-162;
# C# `Allegiance.Core.Collision.Vector3.operator /`, Vector3.cs:44-48:
# `float divisor = 1f / s;`). `rules/loss.rs::eject_survivor` used a true
# division, so an eject that follows loot rolls could ship a forward/velocity
# one f32 ULP off the production C# server. These deaths place the eject's two
# `_rand` NextDouble draws at the positions the RS-F12 probe found: three
# loot rolls first (one per loot roll, which shifts the eject pair), then the
# edge pair. Every loot roll consumes exactly one sample, so the sample index
# of a death's eject pair is the sum of all prior loot rolls and eject pairs.

def _loot_ship(ship_id, conn, side, pos, vel, parts, ammo=40, fuel=20.0):
    return {"conn": conn, "shipId": ship_id, "side": side, "hull": 14,
            "x": pos[0], "y": pos[1], "z": pos[2],
            "vx": vel[0], "vy": vel[1], "vz": vel[2],
            "parts": [{"part": 9, "mount": m, "amount": 1, "fraction": 240}
                      for m in range(parts)],
            "ammo": ammo, "fuel": fuel}


def ejectloot():
    """(e) RS-F12: ejects that follow a loot roll, at the probe-found edge
    draw positions. Seeded `serverSeed` 12052026 (`_rand`).

    Eject-pair sample positions and what the pre-fix division differs in
    (probe `compare.py rng`, C# vs old: fpx 239041, fpy 207161, fpz 217235,
    vpx 173433, vpy 156565, vpz 141051 of 1,000,000 cases):

      1. samples 3,4   — the RS-F10 failing position (three loot rolls, then
                         the eject pair): forward.x / velocity.x, 0xbf7f24ca vs
                         0xbf7f24c9 (probe case 0, `recorded`);
      2. samples 36,37 — probe case 18 (geometry 0): forward.x / velocity.x;
      3. samples 72,73 — probe case 36 (geometry 0): forward.y / velocity.y;
      4. samples 176,177 — probe case 88 (geometry 7: p1=(1000,1000,1000),
                         look=(-1000,-999,1000), velocity=(300,-200,100)):
                         forward.x/.z and velocity.x/.z.

    The victims' loadouts put exactly the right number of loot rolls before
    each eject (parts + ammo roll + fuel roll): 3, 31, 34 and 102 samples."""
    killers = [
        _loot_ship(9000, 700, 0, (0.0, 0.0, 0.0), (0.0, 0.0, 0.0), 0,
                   0, 0.0),
        _loot_ship(9001, 702, 0, (0.0, 0.0, 0.0), (0.0, 0.0, 0.0), 0,
                   0, 0.0),
        _loot_ship(9002, 704, 0, (0.0, 0.0, 0.0), (0.0, 0.0, 0.0), 0,
                   0, 0.0),
        _loot_ship(9003, 706, 0, (-1000.0, -999.0, 1000.0), (0.0, 0.0, 0.0),
                   0, 0, 0.0),
    ]
    victims = [
        _loot_ship(9100, 701, 1, (100.0, 0.0, 0.0), (0.0, 0.0, 0.0), 1),
        _loot_ship(9101, 703, 1, (100.0, 0.0, 0.0), (0.0, 0.0, 0.0), 29),
        _loot_ship(9102, 705, 1, (100.0, 0.0, 0.0), (0.0, 0.0, 0.0), 32),
        _loot_ship(9103, 707, 1, (1000.0, 1000.0, 1000.0),
                   (300.0, -200.0, 100.0), 100),
    ]
    steps = [
        {"mode": "lives", "lives": 3},
        # 1. three loot rolls, eject at samples 3,4 (the RS-F10 position).
        _dmg(1.0, 9100, 9000, 500.0, p1=(100.0, 0.0, 0.0)),
        # 2. 31 loot rolls, eject at samples 36,37 (forward.x edge).
        _dmg(2.0, 9101, 9001, 500.0, p1=(100.0, 0.0, 0.0)),
        # 3. 34 loot rolls, eject at samples 72,73 (forward.y edge).
        _dmg(3.0, 9102, 9002, 500.0, p1=(100.0, 0.0, 0.0)),
        # 4. 102 loot rolls, eject at samples 176,177 (forward.x/.z edge).
        _dmg(4.0, 9103, 9003, 5000.0, p1=(1000.0, 1000.0, 1000.0)),
        {"mode": "tick", "now": f64(4.5)},
    ]
    return {"facts": _facts(), "extraStations": [],
            "players": killers + victims, "npcs": [], "boardings": [],
            "steps": steps}
