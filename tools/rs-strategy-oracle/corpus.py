"""RS-H59 strategy oracle corpora: the seeded civ scenarios and the receipt tape.

Every civ of PCore001 gets one seeded portfolio (opponents = all other civs), a
second seed for civ 18, the disabled-research civ 4 case and an invalid profile.
The receipt tape boots one real two-side world (m2xspiderw.igc, CivSeed 999) so
the policy receipts and the research telemetry are produced by the production
handlers themselves.
"""
import json
from pathlib import Path

HERE = Path(__file__).resolve().parent

CIVS = [1, 2, 3, 4, 5, 18, 25, 35, 101, 201]

WORLD = {
    "map": "m2xspiderw.igc",
    "civs": [18, 4],
    "civSeed": 999,
    "coverageShare": 0.15,
    "botsCivStrategy": True,
}

RECEIPT = {
    "steps": [
        {"op": "ship", "name": "spawn", "id": 10000, "side": 0, "hull": 14},
        {"op": "ship", "name": "spawn", "id": 10001, "side": 1, "hull": 114},
        {"op": "skills", "name": "guns", "side": 0, "skill": "Guns", "count": 3},
        {"op": "skills", "name": "missiles", "side": 0, "skill": "Missiles", "count": 1},
        {"op": "skills", "name": "research", "side": 1, "skill": "Research", "count": 2},
        {"op": "inventory", "name": "inventory", "id": 10000},
        {"op": "event", "name": "part", "id": 10000, "kind": "part", "key": 33, "amount": 2},
        {"op": "event", "name": "launched", "id": 10000, "kind": "launched", "key": 14},
        {"op": "event", "name": "gunner", "id": 10000, "kind": "completed:gunner", "key": 33},
        {"op": "damage", "name": "damage", "id": 10000},
        {"op": "ore", "name": "ore", "id": 10000, "ore": 12.5, "proceeds": 34.75},
        {"op": "payday", "name": "payday", "side": 0, "income": 2500},
        {"op": "station", "name": "station", "side": 1, "ship": 10000},
        {"op": "flush", "name": "flush-1", "now": 60.5},
        {"op": "event", "name": "hull", "id": 10001, "kind": "hull", "key": 114},
        {"op": "inventory", "name": "inventory", "id": 10000},
        {"op": "flush", "name": "flush-2", "now": 120.25},
        {"op": "research", "name": "research-1", "side": 0, "tech": 222, "now": 20.125},
        {"op": "research", "name": "research-2", "side": 0, "tech": 75, "now": 200.75},
        {"op": "summary", "name": "summary"},
        {"op": "flush", "name": "flush-final", "now": 180.75, "final": True},
    ]
}


def scenarios():
    rows = []
    for civ in CIVS:
        rows.append({"name": f"civ-{civ}", "civ": civ, "seed": 999})
    rows.append({"name": "civ-18-seed-1000", "civ": 18, "seed": 1000})
    rows.append({
        "name": "disabled-civ-4",
        "civ": 4,
        "seed": 999,
        "settings": {"developments": False},
    })
    rows.append({
        "name": "invalid-miners",
        "civ": 18,
        "seed": 999,
        "settings": {"miners": 200},
    })
    return rows


def tape():
    return {"world": WORLD, "scenarios": scenarios(), "receipt": RECEIPT}


if __name__ == "__main__":
    print(json.dumps(tape(), separators=(",", ":")))
