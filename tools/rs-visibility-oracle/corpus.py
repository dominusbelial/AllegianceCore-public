"""Deterministic raw-bit input scripts for the RS-H50 visibility oracle.

All hulls and world geometry are synthetic; the live script re-uses only the
public RS-H36 control/clock fixture (which carries no world data). Floats travel
as IEEE bit patterns, exactly like the RS-H35/RS-H36/RS-H40/RS-H47 tapes.
"""
import json
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
LIVE = ROOT / "tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json"


def bits(v):
    return struct.unpack("<I", struct.pack("<f", v))[0]


def fbits(v):
    return bits(v)


def time(v):
    return struct.pack(">d", v).hex()


def hull(hull_id=509, length=40.0, signature=0.5, scanner_range=3600.0,
         habm=0x02, max_weapons=4):
    """540-byte hull head + 30-byte mount rows; Signature@368, ScannerRange@412,
    Length@424 (DataHullTypeIGC.cs)."""
    b = bytearray(540 + 30 * max_weapons)
    floats = {364: 2.5, 368: signature, 372: 120.0, 400: 5100.0, 404: 4.0,
              408: 4.444, 412: scanner_range, 416: 1000.0, 424: length,
              428: 120.0, 432: 1.75}
    for off, v in floats.items():
        struct.pack_into("<f", b, off, v)
    for k in range(3):
        struct.pack_into("<f", b, 376 + 4 * k, 4.666)
        struct.pack_into("<f", b, 388 + 4 * k, 5000.0)
    struct.pack_into("<h", b, 444, 180)
    struct.pack_into("<h", b, 446, hull_id)
    b[450] = max_weapons
    b[451] = 2
    struct.pack_into("<h", b, 494, habm)
    return b.hex()


def side(sid, scan_range=1.0, signature=1.0, ally_group=None):
    return {"id": sid, "scanRange": bits(scan_range),
            "signature": bits(signature), "allyGroup": ally_group}


def ship(index, sid, sector=0, position=(0.0, 0.0, 0.0), length=40.0,
         signature=0.5, scanner_range=3600.0, cloak=1.0, hull_id=None):
    return {"id": 900 + index, "sector": sector, "side": sid,
            "hull": hull(hull_id=509 + index if hull_id is None else hull_id,
                         length=length, signature=signature,
                         scanner_range=scanner_range),
            "pose": [bits(v) for v in position], "cloak": bits(cloak)}


def station(sid, sector=0, side_id=1, position=(0.0, 0.0, 0.0), radius=200.0,
            scanner_range=3900.0, signature=2.0, index=0):
    return {"id": 950 + index, "sector": sector, "side": side_id,
            "position": [bits(v) for v in position],
            "radius": bits(radius), "scannerRange": bits(scanner_range),
            "signature": bits(signature)}


def probe(sid, sector=0, side_id=0, position=(0.0, 0.0, 0.0), radius=20.0,
          scanner_range=2000.0, signature=1.0, index=0):
    return {"id": 960 + index, "sector": sector, "side": side_id,
            "position": [bits(v) for v in position], "radius": bits(radius),
            "scannerRange": bits(scanner_range), "signature": bits(signature)}


def mine(sid, launcher, sector=0, position=(0.0, 0.0, 0.0), radius=12.0,
         signature=1.0, index=0):
    return {"id": 970 + index, "sector": sector, "launcher": launcher,
            "position": [bits(v) for v in position], "radius": bits(radius),
            "signature": bits(signature)}


def treasure(sid, sector=0, position=(0.0, 0.0, 0.0), index=0):
    return {"id": 980 + index, "sector": sector,
            "position": [bits(v) for v in position]}


def warp(sid, sector=0, position=(0.0, 0.0, 0.0), radius=15, signature=1.0,
         destination=0, index=0):
    return {"id": 1000 + index, "sector": sector,
            "position": [bits(v) for v in position], "radius": radius,
            "signature": bits(signature), "destination": destination}


def rock(sid, sector=0, position=(0.0, 0.0, 0.0), radius=50,
         signature=1.0, index=0):
    """`radius` is the record's short radius, carried as its float bit pattern."""
    return {"id": 1100 + index, "sector": sector,
            "position": [bits(v) for v in position], "radius": bits(float(radius)),
            "signature": bits(signature)}


def move(kind, index, position):
    return {"mode": "move", "object": kind, "index": index,
            "position": [bits(v) for v in position]}


def cloak(index, value):
    return {"mode": "cloak", "index": index, "value": bits(value)}


def leave(index):
    return {"mode": "leave", "index": index}


def enter(index):
    return {"mode": "enter", "index": index}


def dock(index):
    return {"mode": "dock", "index": index}


def undock(index):
    return {"mode": "undock", "index": index}


def respawn(index):
    return {"mode": "respawn", "index": index}


def passes(n=10):
    return {"mode": "passes", "n": n}


def sweep():
    return {"mode": "sweep"}


def allied(on):
    return {"mode": "allied", "on": on}


def friendly(a, b, on=True):
    return {"mode": "friendly", "a": a, "b": b, "on": on}


def world(ships=(), stations=(), probes=(), mines=(), treasures=(), warps=(),
          rocks=(), sides=None, sectors=(0,), steps=()):
    return {"schema": "rs-h50-visibility/1",
            "sides": sides if sides is not None else [side(0), side(1)],
            "sectors": [{"id": s} for s in sectors],
            "ships": list(ships), "stations": list(stations),
            "probes": list(probes), "mines": list(mines),
            "treasures": list(treasures), "warps": list(warps),
            "asteroids": list(rocks), "steps": list(steps)}


def latch_control():
    """Negative-control tape for the seen-before latch: only predictable statics
    are targets, so clearing the latch one tick early surfaces on a `seen` bit the
    moment the side's last scanner leaves — never through the warp revision."""
    return world(
        ships=[ship(0, 0, position=(0.0, 0.0, 0.0), length=300.0, signature=1.5,
                    scanner_range=3600.0),
               ship(1, 1, position=(300.0, 0.0, 0.0), length=4.0, signature=0.5)],
        stations=[station(0, side_id=1, position=(0.0, 2_000.0, 0.0),
                          radius=200.0, scanner_range=3900.0, signature=2.0)],
        treasures=[treasure(0, position=(0.0, 0.0, 600.0))],
        steps=[passes(10), leave(0), passes(10)])


def smoke():
    """Two ships, one at the range edge, one warp pair: cadence, range, latch."""
    return world(
        ships=[ship(0, 0, position=(0.0, 0.0, 0.0), length=300.0,
                    signature=1.5, scanner_range=3600.0),
               ship(1, 1, position=(300.0, 0.0, 0.0), length=4.0,
                    signature=0.5)],
        warps=[warp(0, position=(0.0, 0.0, -900.0), destination=1001),
               warp(1, position=(8000.0, 0.0, 0.0), destination=1000, index=1)],
        steps=[
            passes(10),
            move("ship", 1, (50_000.0, 0.0, 0.0)),
            passes(10),
            move("ship", 1, (300.0, 0.0, 0.0)),
            cloak(1, 1.0),
            sweep(), sweep(), sweep(), sweep(), sweep(),
            sweep(), sweep(), sweep(), sweep(), sweep(),
        ])


def scripted():
    """The brief's case list: cloak at the range edge, warp out/in, destroyed id
    reuse, ally sharing on/off, a side losing its last scanner, discovery cadence
    boundaries, occlusion, every static kind."""
    ships = [
        ship(0, 0, position=(0.0, 0.0, 0.0), length=300.0, signature=1.5,
             scanner_range=3600.0),                      # side-0 scanner
        ship(1, 1, position=(300.0, 0.0, 0.0), length=4.0, signature=0.5),
        ship(2, 1, position=(50_000.0, 0.0, 0.0), length=4.0, signature=0.5),
        ship(3, 2, position=(260.0, 0.0, 0.0), length=300.0, signature=1.5,
             scanner_range=2000.0),                      # side-2 scanner (ally)
    ]
    steps = [
        # — occlusion: rock0 covers ship1 from ship0; the scanner moves off the
        #   ray and the target is revealed (the rock itself is static geometry).
        passes(10),
        move("ship", 0, (0.0, 100.0, 0.0)),
        passes(10),
        # — cloak on/off at the range edge (signature 0.5 -> 0.005) —
        cloak(1, 0.01),
        passes(10),
        cloak(1, 1.0),
        passes(10),
        # — a side losing its last scanner: ship0 leaves the sector —
        leave(0),
        passes(10),
        enter(0),
        passes(10),
        # — ally sharing on/off: side 2's scanner shares with side 0 —
        leave(0),
        allied(True),
        friendly(0, 2, True),
        passes(10),
        allied(False),
        passes(10),
        allied(True),
        passes(10),
        friendly(0, 2, False),
        passes(10),
        enter(0),
        # — discovery cadence boundaries: one run in every ten passes —
        sweep(), sweep(), sweep(), sweep(), sweep(),
        sweep(), sweep(), sweep(), sweep(), sweep(),
        # — destroyed object whose ID is reused in the same and next tick —
        passes(10),
        respawn(2),
        passes(10),
        respawn(2),
        passes(10),
        # — docked ship (detached) loses every non-own side's flag —
        dock(1),
        passes(10),
        undock(1),
        passes(10),
        # — warp pair: the near aleph is seen, its far partner is revealed —
        move("ship", 0, (7_900.0, 0.0, 0.0)),
        passes(10),
    ]
    return world(
        ships=ships,
        stations=[station(0, side_id=1, position=(0.0, 2_000.0, 0.0),
                          radius=200.0, scanner_range=3900.0, signature=2.0)],
        probes=[probe(0, side_id=2, position=(250.0, 0.0, 0.0), radius=20.0,
                      scanner_range=2000.0)],
        mines=[mine(0, launcher=901, position=(400.0, 0.0, 0.0), radius=12.0)],
        treasures=[treasure(0, position=(0.0, 0.0, 600.0))],
        warps=[warp(0, position=(0.0, 0.0, -900.0), destination=1001),
               warp(1, position=(8_000.0, 0.0, 0.0), destination=1000, index=1)],
        rocks=[rock(0, position=(150.0, 0.0, 0.0), radius=60),
               rock(1, position=(20_000.0, 0.0, 0.0), radius=50, index=1)],
        sides=[side(0), side(1), side(2)],
        steps=steps)


def live():
    """The public RS-H36 1,200-tick clock/control stream re-targeted onto its three
    models (visibility has no motion of its own: poses follow the fixture's
    initial velocity), plus a static net in sector 0; one P324 sweep per ten
    ticks, every viewer/object bit compared each tick."""
    src = json.loads(LIVE.read_text())
    models = src["models"]
    sectors = src["sectors"]
    ships = []
    positions = []
    for k, m in enumerate(models):
        p = [struct.unpack("<f", struct.pack("<I", int(v)))[0] for v in m["initial"][:3]]
        v = [struct.unpack("<f", struct.pack("<I", int(v)))[0] for v in m["initial"][3:6]]
        positions.append((p, v))
        ships.append({"id": 900 + k, "sector": int(m["sector"]),
                      "side": k % 2, "hull": hull(hull_id=600 + k, length=40.0,
                                                  signature=0.6, scanner_range=3600.0),
                      "pose": [bits(x) for x in p], "cloak": bits(1.0)})
    steps = []
    now = 1000.0
    for tick in src["ticks"]:
        now += struct.unpack(">d", bytes.fromhex(tick["dt"]))[0]
        elapsed = now - 1000.0
        for k, (p, v) in enumerate(positions):
            steps.append(move("ship", k, tuple(p[i] + v[i] * elapsed for i in range(3))))
        steps.append(sweep())
    return world(
        ships=ships,
        stations=[station(0, sector=0, side_id=1, position=(0.0, 0.0, 0.0),
                          radius=200.0, scanner_range=3900.0, signature=2.0)],
        warps=[warp(0, position=(400.0, 0.0, 0.0), destination=1001),
               warp(1, position=(900.0, 0.0, 0.0), destination=1000, index=1)],
        rocks=[rock(0, position=(200.0, 100.0, 0.0), radius=60),
               rock(1, position=(-300.0, 0.0, 0.0), radius=40, index=1)],
        sectors=list(range(sectors)),
        sides=[side(0), side(1)],
        steps=steps)


def bench(per_side, spacing=900.0):
    """2 x per_side ships on one sector's lattice: the visibility pass cost."""
    ships = []
    for sid in (0, 1):
        for i in range(per_side):
            ships.append(ship(sid * 1000 + i, sid,
                              position=(i * spacing, sid * 500.0, 0.0),
                              length=40.0, signature=0.5))
    return world(ships=ships, sides=[side(0), side(1)], steps=[])
