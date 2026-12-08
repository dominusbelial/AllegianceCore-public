"""Deterministic, raw-bit input scripts for the RS-H47 treasure oracle.

All hulls, clusters, treasure sets and poses are synthetic; the live script
re-uses only the public RS-H36 control/clock fixture (which itself carries no
world data). Floats travel as IEEE bit patterns; times as 64-bit hex, exactly
like the RS-H35/RS-H36/RS-H40 tapes. The script carries the treasure-set,
launcher and pack tables so both drivers resolve the same static rows without
a private corpus.
"""
import json
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
LIVE = ROOT / "tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json"


def f32(v):
    return struct.unpack("<f", struct.pack("<f", v))[0]


def bits(v):
    return struct.unpack("<I", struct.pack("<f", v))[0]


def fbits(v):
    """f32 or f64 value -> its bit pattern as stored in a script."""
    return struct.unpack("<I", struct.pack("<f", v))[0]


def time(v):
    return struct.pack(">d", v).hex()


def dtime(v):
    return struct.pack(">d", v).hex()


# ── Static-row builders (native layouts; both decoders consume these). ──────

def hull(hull_id=509, length=40.0, mass=2.5, speed=120.0, max_fuel=1000.0,
         max_energy=120.0, recharge=1.75, max_ammo=180, max_weapons=4,
         habm=0x02):
    """HabmRescue (0x02, igc.h) by default; Length at offset 424 drives the
    pickup threshold (PickupRadius + 0.5·Length) and the drop geometry."""
    b = bytearray(540 + 30 * max_weapons)
    floats = {364: mass, 372: speed, 400: 5100.0, 404: 4.0, 408: 4.444,
              416: max_fuel, 424: length, 428: max_energy, 432: recharge}
    for k in range(3):
        floats[376 + 4 * k] = 4.666
        floats[388 + 4 * k] = 5000.0
    for off, v in floats.items():
        struct.pack_into("<f", b, off, v)
    struct.pack_into("<h", b, 444, max_ammo)
    struct.pack_into("<h", b, 446, hull_id)
    b[450] = max_weapons
    b[451] = 2
    struct.pack_into("<h", b, 494, habm)
    return b.hex()


def cluster(cluster_id, home=False):
    """92-byte OT_cluster; the home flag is byte 89 (DataClusterIGC.cs)."""
    b = bytearray(92)
    struct.pack_into("<h", b, 8, cluster_id)
    b[89] = 1 if home else 0
    return bytes(b)


def treasure_set(set_id, entries):
    """32-byte head + 4-byte entries (treasureID ushort, code byte, chance
    byte) — DataTreasureSetIGC layout (igc.h:2100-2118)."""
    b = bytearray(32 + 4 * len(entries))
    name = f"set{set_id}".encode()
    b[:len(name)] = name
    struct.pack_into("<h", b, 26, set_id)
    for i, (tid, code, chance) in enumerate(entries):
        off = 32 + 4 * i
        struct.pack_into("<H", b, off, tid)
        b[off + 2] = code
        b[off + 3] = chance
    return bytes(b)


def launcher(part_id, amount):
    """24-byte compact launcher form (DataLauncherTypeIGC, igc layout)."""
    b = bytearray(24)
    struct.pack_into("<h", b, 0, amount)
    struct.pack_into("<h", b, 2, part_id)
    return bytes(b)


def pose(x=0.0, y=0.0, z=0.0, vx=0.0, vy=0.0, vz=0.0):
    return [bits(v) for v in (x, y, z, vx, vy, vz)]


def ship(idx, sector=0, side=0, pilot=10, habm=True, hull_hex=None,
         position=(0.0, 0.0, 0.0), velocity=(0.0, 0.0, 0.0), dead=False,
         station=None, flag=None, money=10000):
    return {
        "id": 900 + idx,
        "sector": sector,
        "sideId": side,
        "pilotType": pilot,
        "habmRescue": habm,
        "hull": hull_hex or hull(hull_id=509 + idx, habm=0x02 if habm else 0x00),
        "pose": pose(*position, *velocity),
        "dead": dead,
        "stationSide": station,
        "flag": flag,
        "money": money,
    }


def obstacle(sector, kind, position, radius=None, hull_length=None,
             mine_radius=None):
    return {"sector": sector, "kind": kind,
            "position": pose(*position),
            "radius": None if radius is None else bits(radius),
            "hullLength": None if hull_length is None else bits(hull_length),
            "mineRadius": None if mine_radius is None else bits(mine_radius)}


def params(**kw):
    p = {"playerSectorRate": bits(kw.get("player_rate", 0.2 / 60.0)),
         "neutralSectorRate": bits(kw.get("neutral_rate", 0.5 / 60.0)),
         "playerRegenSet": kw.get("player_regen_set", 1),
         "neutralRegenSet": kw.get("neutral_regen_set", 1),
         "playerStartSet": kw.get("player_start_set", 1),
         "neutralStartSet": kw.get("neutral_start_set", 1),
         "allowDevelopments": kw.get("allow_developments", True)}
    return p


def core(seed=1234567, sets=None, launchers=(), packs=(), parts=(), params_=None,
         allow_developments=True, sectors=None):
    return {
        "seed": seed,
        "sets": [{"id": sid, "entries": entries}
                 for sid, entries in (sets or DEFAULT_SETS)],
        "launchers": [[pid, amt] for pid, amt in launchers],
        "packs": [[pid, amt] for pid, amt in packs],
        "parts": [[pid] for pid in parts],
        "params": params_ or params(),
        "allowDevelopments": allow_developments,
        "sectors": sectors if sectors is not None else [{"home": True}, {"home": False}],
    }


# The mixed-kind set used across the tapes: cash, launcher part, powerup,
# pack part — every TreasureCode the pickup pass accepts except flag.
DEFAULT_SETS = [
    (1, [(500, 4, 40), (701, 1, 30), (19, 2, 20), (702, 1, 10)]),
    (2, [(2500, 4, 1), (38, 2, 1)]),
    (3, [(0, 4, 0)]),  # zero-chance set: the ZeroChance refusal
]
LAUNCHERS = [(701, 12)]
PACKS = [(702, 40)]


def generate(sector, set_id):
    return {"mode": "generate", "sector": sector, "set": set_id}


def respawn_artifact():
    return {"mode": "respawnArtifact"}


def regenerate(elapsed):
    return {"mode": "regenerate", "elapsed": dtime(elapsed)}


def populate(home_count, neutral_count, artifacts):
    return {"mode": "populate", "homeCount": home_count,
            "neutralCount": neutral_count, "artifacts": artifacts}


def place(sector, code, treasure_id, amount, p0, v0, lifespan, time0=0,
          object_id=None, create_now=True):
    return {"mode": "placeTreasure", "sector": sector, "code": code,
            "treasureId": treasure_id, "amount": amount,
            "p0": pose(*p0)[:3], "v0": pose(*v0)[:3],
            "lifespan": bits(lifespan), "time0": time0,
            "objectId": object_id, "createNow": create_now}


def move(ship_idx, position, velocity=None):
    return {"mode": "move", "ship": ship_idx,
            "pose": pose(*position, *(velocity or (0.0, 0.0, 0.0)))}


def resolve(dt):
    return {"mode": "resolve", "dt": bits(dt)}


def drain():
    return {"mode": "drain"}


def update_treasures(now, dt, defers=False):
    return {"mode": "updateTreasures", "now": dtime(now), "dt": bits(dt),
            "defers": defers}


DROP_PART_IDS = {"magazine": 701, "dispenser": 704, "pack": 702, "other": 703}


def kill_ship(ship_idx, drops=(), time0=0):
    return {"mode": "killShip", "ship": ship_idx,
            "drops": [{"kind": k, "amount": a, "partId": DROP_PART_IDS[k]}
                      for k, a in drops],
            "time0": time0}


def secure_flag(ship_idx, station_side):
    return {"mode": "secureFlag", "ship": ship_idx, "stationSide": station_side}


def set_money(ship_idx, money):
    return {"mode": "setMoney", "ship": ship_idx, "money": money}


def smoke():
    """Short mixed-kind tape: generation, one pickup of every kind, expiry."""
    steps = [
        populate(1, 1, True),
        generate(0, 1),
        generate(1, 2),
        generate(0, 3),          # zero-chance refusal
        generate(0, 9),          # missing-set refusal
        generate(0, -1),         # setId == -1 refusal
        respawn_artifact(),
        regenerate(120.0),       # 120 s * 0.5/60 = exactly 1 neutral tick
        regenerate(30.0),        # 0.25 -> 0, accumulator stays fractional
        place(0, 4, 500, -1, (30.0, 0.0, 0.0), (0.0, 0.0, 0.0), 300.0),
        place(0, 2, 19, -1, (-30.0, 0.0, 0.0), (0.0, 0.0, 0.0), 300.0),
        place(0, 1, 701, 5, (0.0, 30.0, 0.0), (0.0, 0.0, 0.0), 300.0),
        move(0, (28.0, 0.0, 0.0)),
        resolve(0.05),
        drain(),
        move(0, (-28.0, 0.0, 0.0)),
        resolve(0.05),
        drain(),
        move(0, (0.0, 28.0, 0.0)),
        resolve(0.05),
        drain(),
        update_treasures(1000.0 + 301.0, 0.05),   # the 300 s ones expire
    ]
    return {"schema": "rs-h47-treasure/1", "core": core(), "ships": [ship(0)],
            "obstacles": [], "steps": steps}


def scripted():
    """The brief's case list: simultaneous pickup, sector-boundary sweep,
    artifact carry + death drop, flag capture + refusals, respawn timer
    edges, every kind, award gates, drops."""
    ships = [
        ship(0, sector=0, side=0),                       # player, side 0
        ship(1, sector=0, side=1),                       # player, side 1
        ship(2, sector=0, side=0, pilot=9),              # carrier NPC: gated
        ship(3, sector=0, side=0, habm=False),           # no HabmRescue: gated
    ]
    steps = [
        # — every treasure kind, generated —
        populate(2, 2, True),
        generate(0, 1), generate(0, 1), generate(0, 1), generate(0, 1),
        generate(0, 2), generate(1, 2), generate(1, 1),
        respawn_artifact(), respawn_artifact(),
        # — respawn timer edges —
        regenerate(60.0),      # 0.5 neutral tick: accumulator 0.5, none yet
        regenerate(60.0),      # crosses 1.0: exactly one neutral treasure
        regenerate(1.0),       # 0.5/60 + 0.25/60*... fractional carry
        # — cash award + wallet clamp —
        set_money(0, 2147483640),
        place(0, 4, 2500, -1, (60.0, 0.0, 0.0), (0.0, 0.0, 0.0), 300.0),
        move(0, (58.0, 0.0, 0.0)),
        resolve(0.05),
        drain(),
        set_money(1, -5),
        place(0, 4, 900, -1, (0.0, 60.0, 0.0), (0.0, 0.0, 0.0), 300.0),
        move(1, (2.0, 58.0, 0.0)),
        resolve(0.05),
        drain(),
        # — part offer gate: two part touches, one pending offer —
        place(0, 1, 701, 5, (0.0, 0.0, 60.0), (0.0, 0.0, 0.0), 300.0),
        place(0, 1, 701, 7, (0.0, 0.0, -60.0), (0.0, 0.0, 0.0), 300.0),
        move(0, (0.0, 0.0, 58.0)),
        resolve(0.05),
        drain(),
        move(0, (0.0, 0.0, -58.0)),
        resolve(0.05),
        drain(),
        # — powerup: fuel/ammo/energy bits top the pools —
        place(0, 2, 19, -1, (60.0, 60.0, 0.0), (0.0, 0.0, 0.0), 300.0),
        move(0, (58.0, 58.0, 0.0)),
        resolve(0.05),
        drain(),
        # — simultaneous pickup by two ships: first in model order wins —
        place(0, 4, 750, -1, (0.0, -60.0, 0.0), (0.0, 0.0, 0.0), 300.0),
        move(0, (2.0, -58.0, 0.0)),
        move(1, (-2.0, -58.0, 0.0)),
        resolve(0.05),
        drain(),
        # — sweep crossing: ship moves through the treasure within dt —
        place(0, 4, 800, -1, (200.0, 0.0, 0.0), (0.0, 0.0, 0.0), 300.0),
        move(0, (190.0, 0.0, 0.0), (400.0, 0.0, 0.0)),
        resolve(0.05),
        drain(),
        # — flag: pickup, own-side refusal, carry refusal, capture —
        place(0, 5, 1, -1, (0.0, 0.0, 200.0), (0.0, 0.0, 0.0), 864000.0),
        move(1, (0.0, 0.0, 198.0)),      # side 1 picks side 1's own flag: refused
        resolve(0.05),
        drain(),
        move(0, (0.0, 0.0, 198.0)),      # side 0 picks it up: carried
        resolve(0.05),
        drain(),
        place(0, 5, 0, -1, (0.0, 0.0, 260.0), (0.0, 0.0, 0.0), 864000.0),
        move(0, (0.0, 0.0, 258.0)),      # already carrying: refused
        resolve(0.05),
        drain(),
        secure_flag(0, 0),               # secure side 0's flag at own station
        # — artifact: sentinel pickup, carry, death drop —
        place(0, 5, -2, -1, (0.0, 0.0, 400.0), (0.0, 0.0, 0.0), 864000.0),
        move(1, (0.0, 0.0, 398.0)),
        resolve(0.05),
        drain(),
        secure_flag(1, 1),               # sentinel -> Artifacts[1]
        kill_ship(1, drops=[("magazine", 5), ("pack", 3), ("other", 0)]),
        # — expiry edge: alive just below ExpireAt, dead exactly at it —
        place(0, 4, 1200, -1, (500.0, 500.0, 0.0), (10.0, 0.0, 0.0), 60.0),
        update_treasures(1000.0 + 59.95, 0.05),
        update_treasures(1000.0 + 60.0, 0.05),
        # — deferred movement holds the sweep origin —
        place(0, 4, 1300, -1, (-500.0, 0.0, 0.0), (20.0, 0.0, 0.0), 300.0),
        update_treasures(1000.0 + 65.0, 0.05, defers=True),
        update_treasures(1000.0 + 65.05, 0.05),
        # — gated ships never appear in the scan —
        place(0, 4, 1400, -1, (300.0, 300.0, 0.0), (0.0, 0.0, 0.0), 300.0),
        move(2, (298.0, 300.0, 0.0)),
        move(3, (298.0, 302.0, 0.0)),
        resolve(0.05),
        drain(),
    ]
    # — indexed-grid case: 16+ in-domain treasures, one sweeping ship —
    # Three corridor treasures share one cell; thirteen far fillers push the
    # sector past the 16-treasure indexing threshold and into a second cell,
    # so the pass indexes and the candidate order matters.
    for i, (cx, cy) in enumerate([(5193.0, -92.0), (5197.0, -108.0), (5203.0, -100.0)]):
        steps.append(place(0, 4, 3000 + i, -1, (cx, cy, 0.0),
                           (0.0, 0.0, 0.0), 300.0))
    for i in range(13):
        steps.append(place(0, 4, 3100 + i, -1,
                           (9000.0 + 100.0 * i, 9000.0, 0.0), (0.0, 0.0, 0.0), 300.0))
    steps.append(move(0, (5198.0, -100.0, 0.0), (120.0, 0.0, 0.0)))
    steps.append(resolve(0.05))
    steps.append(drain())
    # — sector-boundary sweep: coordinates beyond the grid domain —
    steps.append(place(0, 4, 1000, -1, (2097152.0 + 16.0, 0.0, 0.0), (0.0, 0.0, 0.0), 300.0))
    steps.append(place(0, 4, 1100, -1, (2097152.0 - 24.0, 0.0, 0.0), (0.0, 0.0, 0.0), 300.0))
    steps.append(move(0, (2097152.0, 0.0, 0.0), (64.0, 0.0, 0.0)))
    steps.append(resolve(0.05))
    steps.append(drain())

    obstacles = [
        obstacle(0, "ship", (4000.0, 0.0, 0.0), hull_length=40.0),
        obstacle(0, "mine", (-4000.0, 0.0, 0.0), radius=30.0, mine_radius=12.0),
        obstacle(0, "probe", (0.0, 4000.0, 0.0), radius=20.0),
        obstacle(0, "rock", (0.0, 0.0, 4000.0), radius=50.0),
        obstacle(0, "station", (0.0, 0.0, -4000.0), radius=200.0),
        obstacle(0, "warp", (4000.0, 4000.0, 0.0), radius=15.0),
    ]
    return {"schema": "rs-h47-treasure/1",
            "core": core(seed=987654, sets=DEFAULT_SETS, launchers=LAUNCHERS,
                         packs=PACKS, parts=[703, 701, 704]),
            "ships": ships, "obstacles": obstacles, "steps": steps}


def live():
    """The RS-H36 1,200-tick v1/combat.json control/clock stream (public
    fixture; no world data of its own) re-targeted onto synthetic ships with
    treasure lines placed along each ship's initial-velocity ray plus one
    guaranteed near-start pickup and one mid-run expiry, so the recorded
    manoeuvres cross pickups and the tape exercises motion + sweep + award."""
    src = json.loads(LIVE.read_text())
    n = len(src["models"])
    ships = []
    for k in range(n):
        m = src["models"][k]
        init = [struct.unpack("<f", struct.pack("<I", int(v)))[0]
                for v in m["initial"]]
        ships.append({"id": 900 + k, "sector": k % 2, "sideId": k % 2,
                      "pilotType": 10, "habmRescue": True,
                      "hull": hull(hull_id=600 + k),
                      "pose": [int(v) for v in m["initial"]],
                      "dead": False, "stationSide": None, "flag": None,
                      "money": 10000})
    steps = []
    idx = 0
    for k, s in enumerate(ships):
        pos = [struct.unpack("<f", struct.pack("<I", v))[0] for v in s["pose"][0:3]]
        vel = [struct.unpack("<f", struct.pack("<I", v))[0] for v in s["pose"][3:6]]
        speed = sum(v * v for v in vel) ** 0.5
        dirn = [v / speed for v in vel] if speed > 0 else [1.0, 0.0, 0.0]
        # Guaranteed: 10 units off the start (threshold 25 at hull length 40).
        steps.append(place(k % 2, 4, 500 + (idx % 4) * 250, -1,
                           (pos[0] + 10.0, pos[1], pos[2]), (0.0, 0.0, 0.0),
                           864000.0))
        idx += 1
        # Ray lines along the initial velocity: the xy path stays on the ray
        # (thrust is -Z only until the tape's controls arrive).
        for d in (150.0, 400.0):
            p = [pos[i] + dirn[i] * d for i in range(3)]
            steps.append(place(k % 2, 4, 500 + (idx % 4) * 250, -1,
                               tuple(p), (0.0, 0.0, 0.0), 864000.0))
            idx += 1
        # A drifting treasure (analytical deceleration + sweep pickup).
        p = [pos[i] + dirn[i] * 60.0 for i in range(3)]
        v0 = [dirn[i] * 8.0 for i in range(3)]
        steps.append(place(k % 2, 4, 500 + (idx % 4) * 250, -1,
                           tuple(p), tuple(v0), 864000.0))
        idx += 1
        # Mid-run expiry (30 s), far enough off the path that the ship does
        # not reach it before it dies.
        p = [pos[i] + dirn[i] * 2000.0 for i in range(3)]
        steps.append(place(k % 2, 4, 2500, -1, tuple(p), (0.0, 0.0, 0.0),
                           30.0))
        idx += 1
        steps.append(place(k % 2, 2, 19, -1,
                           (pos[0], pos[1], pos[2] + 15.0), (0.0, 0.0, 0.0),
                           864000.0))
        idx += 1
    now = 1000.0
    controls = {k: ([bits(1.0), 0, 0, bits(1.0)], 0) for k in range(n)}

    def as_bits(v):
        return int(v) if isinstance(v, int) else bits(v)

    for t in src["ticks"]:
        now += struct.unpack(">d", bytes.fromhex(t["dt"]))[0]
        for c in t["controls"]:
            k = next(i for i, m in enumerate(src["models"]) if m["id"] == c["id"])
            controls[k] = ([as_bits(v) for v in c["values"]], int(c["state"]))
        steps.append({"mode": "liveTick", "now": dtime(now), "dt": bits(0.05),
                      "controls": [{"values": controls[k][0], "state": controls[k][1]}
                                   for k in range(n)]})
        steps.append(drain())
    return {"schema": "rs-h47-treasure/1",
            "core": core(seed=5150, sets=DEFAULT_SETS, launchers=LAUNCHERS,
                         packs=PACKS),
            "ships": ships, "obstacles": [], "steps": steps}