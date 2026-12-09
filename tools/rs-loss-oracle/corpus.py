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


def _facts():
    """The frozen world facts (tools/rs-loss-oracle/facts.json — measured
    from the production C# and re-asserted fail-closed on every run) plus the
    boot world's two RNG seeds. The driver replaces Mission.Random and the
    server's _rand with counting System.Random instances seeded exactly
    these, so the draw streams (loot direction/rolls, eject direction) match
    the production world's seed-for-seed; the C# re-measures everything else
    fail-closed."""
    facts = json.loads((ROOT / "tools/rs-loss-oracle/facts.json").read_text())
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
