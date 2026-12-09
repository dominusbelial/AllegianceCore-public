"""RS-H49 production oracle corpora: smoke, scripted and live-sourced tapes.

The frozen `facts` block is MEASURED from the booted production world
(XXV_simple.igc + PCore001.igc through the unmodified Allegiance.Server)
with `rs-production-oracle.dll facts` and committed as `facts.json` beside
this file; the C# driver re-asserts every fact against the live production
state on every run (fail-closed drift detection), so a stale freeze fails the
check loudly instead of drifting silently. Re-freeze deliberately only when
the core/map genuinely changes.

Measured world (2026-12-08, base c5842e9e): side 0 (Dreghklar) home station
1051 (type 26, successor 18), side 1 (Ga'Taraan) home station 1052 (type 44,
successor 45); each side carries the REAL production catalog — 1 ship-type
bucket, ~290 development buckets (incl. the c_didTeamMoney bucket id 2),
5-6 drone-type buckets and 12-14 station-type buckets. All PCore001 part
prices are 0; hull prices are real (e.g. hull 23 = 250), so the pricing leg
is exercised through hull value. No research plans are attached to either
side, so the RESEARCH_PRODUCTION(993) broadcast gate is false on the tape
(the fact is asserted); the spawn registry rows carry the same identity.

The tape's tech unlock (`devtechset`) grants, in one step: hull 23's missing
bits (byte0 0x03, byte7 0x80), hull 20's bits (byte0 0x02, byte1 0x80,
byte9 0x40, byte11 0x80) so the hull-21 buy walks its successor to 20, the
station-18 bit (byte22 0x01) that makes owned station type 26 obsolete (the
funded type-26 bucket migrates its funding to the type-18 bucket, and the
team-money completion's P845 upgrade swaps the owned station to type 18), and
development 135's bit (byte1 0x80) so its gas-delta bucket 126 becomes
buyable and completes with a real attribute delta.
"""
import json
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent

FACTS = json.loads((HERE / "facts.json").read_text())


def f64(t: float) -> str:
    return format(struct.unpack("<Q", struct.pack("<d", t))[0], "016x")


def _or_techs(side: int, edits: dict) -> str:
    """The side's frozen devTechs with the given byte/bit edits applied."""
    b = bytearray(bytes.fromhex(_side(side)["devTechs"]))
    for byte, bit in edits:
        b[byte] |= bit
    return b.hex()


def _side(side: int) -> dict:
    return next(s for s in FACTS["sides"] if s["id"] == side)


# One tech unlock granting every bit the tape needs (see the module docstring).
TECH_EDITS_SIDE0 = [(0, 0x03), (1, 0x80), (7, 0x80), (9, 0x40), (11, 0x80), (22, 0x01)]
DEVTECHS_SIDE0_UNLOCKED = _or_techs(0, TECH_EDITS_SIDE0)

PLAYERS = [
    # p0: the buyer — docked at side 0's home, starts on hull 14.
    {"conn": 700, "shipId": 10000, "side": 0, "hull": 14, "dockStation": 1051,
     "wallet": 5000, "refundableHull": 0, "parts": []},
    # p1: the swap/drop subject — hull 21 with two mount-0/1 weapons.
    {"conn": 701, "shipId": 10001, "side": 0, "hull": 21, "dockStation": -1,
     "wallet": 2000, "refundableHull": 0,
     "parts": [
         {"part": 9, "mount": 0, "amount": 1, "fraction": 240},
         {"part": 122, "mount": 1, "amount": 1, "fraction": 240},
     ]},
    # p2: the quiet side-1 peer (side-group audience for side-0 traffic is
    # scoped by side, so p2 only receives nothing; it keeps the dump honest).
    {"conn": 702, "shipId": 10002, "side": 1, "hull": 114, "dockStation": 1052,
     "wallet": 1000, "refundableHull": 0, "parts": []},
]

SETUP = [
    {"side": 0, "devTechs": _side(0)["devTechs"]},
    {"side": 1, "devTechs": _side(1)["devTechs"]},
]


def scripted_steps():
    """The full production sequence: pre-start refusals, the real start,
    drone-hull/tech/funds/nobucket/negative refusals, the funded station bucket
    that migrates to its successor after the tech unlock, the priced hull buy
    with a pack into cargo, the successor-upgraded hull buy with the refund,
    the incompatible-part rejection, the gas-delta development completion, the
    team-money completion (tech change + P845 station upgrade), the miner and
    mine-layer drone builds and the station-type bucket's constructor spawn
    (the RS-H46A builder hand-off) — all landing on the final production tick
    so the spawned drones are never flight-ticked afterwards (their ore sales
    and idle chatter are the sim's domain, RS-H46A/H45) — the underfunded
    carrier bucket, and the swap/drop legs with their no-op/bad-request
    controls."""
    s = []
    # Pre-start refusals (every handler gates on STAGE_STARTED).
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 2, "amount": 100})
    s.append({"mode": "swap", "player": 1, "et": 1, "mountOld": 0, "mountNew": 1})
    s.append({"mode": "drop", "player": 1, "et": 1, "mount": 0})
    # The real start.
    s.append({"mode": "start", "now": f64(100.0)})
    s.append({"mode": "tick", "now": f64(100.5)})
    # Buy refusals: unknown hull (no ACK), drone-only hull, untech'd hull.
    s.append({"mode": "buy", "player": 0, "hull": 9999, "parts": []})
    s.append({"mode": "buy", "player": 0, "hull": 2, "parts": []})
    s.append({"mode": "buy", "player": 0, "hull": 23, "parts": []})
    # Fund the type-26 station bucket (it will migrate after the unlock), then
    # the donate refusals: nonexistent bucket, negative amount, insufficient
    # funds.
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 314, "amount": 5000})
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 999, "amount": 100})
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 2, "amount": -5})
    s.append({"mode": "walletset", "player": 1, "money": 50})
    s.append({"mode": "bucketdonate", "player": 1, "bucket": 298, "amount": 3500})
    # The one-step tech unlock (see the module docstring).
    s.append({"mode": "devtechset", "side": 0, "devTechs": DEVTECHS_SIDE0_UNLOCKED})
    # The reconcile: bucket 314 loses CanBuy (type 26 obsolete) and migrates
    # its 5000 to the type-18 bucket 309; bucket 314 empties.
    s.append({"mode": "tick", "now": f64(101.0)})
    # The valid priced buy: hull 23 (250) + weapon 50 on mount 0 + ammo pack
    # 24 into cargo slot -1 (clamped by the hull's ammo capacity).
    s.append({"mode": "buy", "player": 0, "hull": 23, "launch": True,
              "parts": [{"part": 50, "mount": 0, "amount": 1},
                        {"part": 24, "mount": 255, "amount": 3}]})
    # The successor-upgraded buy: hull 21 walks to 20; the refund leg (hull
    # 23's 250 comes back); weapon 50 is skipped (hardpoint mismatch), the
    # pack re-mounts into cargo.
    s.append({"mode": "buy", "player": 0, "hull": 21,
              "parts": [{"part": 50, "mount": 0, "amount": 1},
                        {"part": 24, "mount": 255, "amount": 3}]})
    # The incompatible-part rejection: part 87 (mask 8192) on hull 20's
    # hardpoints (mask 24) — skipped, FBoughtEverything=false, cost 0.
    s.append({"mode": "buy", "player": 0, "hull": 21,
              "parts": [{"part": 87, "mount": 0, "amount": 1}]})
    # Fund the gas-delta development (bucket 126 / dev 135) and the team-money
    # bucket. The 60 s development completes on the first mid-run tick (its
    # attribute delta is a whole-mission SIDE_ATTRIBUTE_CHANGE); the team money
    # then rides a chain of 60 s ticks to its 600 s — no tick may exceed 600 s
    # (missionigc.cpp:3148), and a 60 s cadence also keeps the sim's ship legs
    # (out of this slice's scope) from compressing a whole drone work cycle
    # into one step.
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 126, "amount": 2500})
    s.append({"mode": "walletset", "player": 0, "money": 80000})
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 2, "amount": 72000})
    for t in (161.0, 221.0, 281.0, 341.0, 401.0, 461.0, 521.0, 581.0, 641.0, 701.0):
        s.append({"mode": "tick", "now": f64(t)})
    # Fund the production buckets AFTER the 600 s team-money completion so the
    # spawns land on one final, short-delta tick — the spawned drones are never
    # flight-ticked with a big step afterwards (their ore sales, collisions and
    # idle chatter are the sim's domain, RS-H46A/H45/H56).
    s.append({"mode": "walletset", "player": 0, "money": 30000})
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 298, "amount": 3500})
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 300, "amount": 1000})
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 304, "amount": 6250})
    # The miner and mine-layer spawns land on this tick (delta 90.5 s), and
    # the constructor 30 s later — the spawned drones only ever get short
    # flight steps (their ore sales, collisions and idle chatter are the sim's
    # domain, RS-H46A/H45/H56), and the tape ends with the constructor spawn.
    s.append({"mode": "tick", "now": f64(791.5)})
    # The final production tick (delta 30 s): the constructor spawn (the
    # RS-H46A builder hand-off) with its need-rock plea, and the underfunded
    # carrier bucket still short (time clamps to its money-proportional share).
    s.append({"mode": "tick", "now": f64(821.5)})
    # Swap/drop legs on p1 (hull 21, weapons 9@0 and 122@1): the exchange, the
    # drop echo, an out-of-range mount (silent no-op) and a bad request.
    s.append({"mode": "swap", "player": 1, "et": 1, "mountOld": 0, "mountNew": 1})
    s.append({"mode": "drop", "player": 1, "et": 1, "mount": 1})
    s.append({"mode": "swap", "player": 1, "et": 1, "mountOld": 0, "mountNew": 9})
    s.append({"mode": "drop", "player": 1, "et": 9, "mount": 0})
    # p0's cargo swap + cargo drop (the pack in cargo slot -1).
    s.append({"mode": "swap", "player": 0, "et": 6, "mountOld": -1, "mountNew": -2})
    s.append({"mode": "drop", "player": 0, "et": 6, "mount": -1})
    return s


TRACKED = [[0, 2], [0, 126], [0, 298], [0, 299], [0, 300], [0, 304], [0, 309], [0, 314],
           [1, 2]]


def smoke():
    return {
        "facts": FACTS,
        "trackedBuckets": TRACKED,
        "players": PLAYERS[:2],
        "setup": SETUP,
        "extraBuckets": [],
        "steps": [
            {"mode": "start", "now": f64(0.0)},
            {"mode": "tick", "now": f64(0.5)},
            # The layer drone (bucket 299 / drone 2, the tower plea). The 90 s
            # build time accumulates in 10 s steps so its completion lands on a
            # short-delta final tick — the spawn is captured before any flight
            # risk materialises (the sim's flight legs are out of scope).
            {"mode": "bucketdonate", "player": 0, "bucket": 299, "amount": 1000},
            {"mode": "tick", "now": f64(10.5)},
            {"mode": "tick", "now": f64(20.5)},
            {"mode": "tick", "now": f64(30.5)},
            {"mode": "tick", "now": f64(40.5)},
            {"mode": "tick", "now": f64(50.5)},
            {"mode": "tick", "now": f64(60.5)},
            {"mode": "tick", "now": f64(70.5)},
            {"mode": "tick", "now": f64(80.5)},
            {"mode": "tick", "now": f64(90.5)},
            {"mode": "buy", "player": 1, "hull": 21, "parts": []},
        ],
    }


def scripted():
    return {
        "facts": FACTS,
        "trackedBuckets": TRACKED,
        "players": PLAYERS,
        "setup": SETUP,
        "extraBuckets": [],
        "steps": scripted_steps(),
    }


def live():
    """The live-sourced run: the public RS-H36 v1/combat.json recording
    timeline (1,200 recorded ticks at dt 0.05 s, provenance in
    tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.provenance.json)
    replayed as the production clock ONCE, with a research donation, one
    completed development bucket, one drone build and loadout purchases
    interleaved. Every mask, stock, money total, ack and the draw count are
    compared after every tick."""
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
    steps = [{"mode": "start", "now": f64(-0.5)}]
    for k, t in enumerate(times):
        steps.append({"mode": "tick", "now": f64(t)})
        if k == 200:
            # The research donation + the drone build funding mid-run: the
            # cheap always-buyable development (bucket 213 / dev 222, price 12,
            # 5 s) completes inside the first pass, and the miner drone
            # (bucket 298) in the second. The gas-delta development needs the
            # tech unlock, which the scripted tape exercises instead.
            steps.append({"mode": "walletset", "player": 0, "money": 40000})
            steps.append({"mode": "bucketdonate", "player": 0, "bucket": 298, "amount": 3500})
            steps.append({"mode": "bucketdonate", "player": 0, "bucket": 213, "amount": 12})
        if k == 399:
            # The tech unlock so the mid-run loadout purchase is a real buy.
            steps.append({"mode": "devtechset", "side": 0, "devTechs": DEVTECHS_SIDE0_UNLOCKED})
        if k == 400:
            # The loadout purchase mid-run (a bought part is ARMED — fraction
            # 240 — so the flight sim's mount-fraction ramp never touches it;
            # the swap legs stay on the scripted tape, which has no post-swap
            # ticks, because the ramp is flight-sim territory, RS-H45).
            steps.append({"mode": "buy", "player": 0, "hull": 23,
                          "parts": [{"part": 50, "mount": 0, "amount": 1}]})
    # The second pass re-uses the recorded cadence offset by +60 s, so the
    # 90 s drone bucket and the 60 s development both complete inside the run.
    for t in times:
        steps.append({"mode": "tick", "now": f64(round(t + 60.0, 10))})
    return {
        "facts": FACTS,
        "trackedBuckets": TRACKED,
        "players": PLAYERS,
        "setup": SETUP,
        "extraBuckets": [],
        "steps": steps,
    }