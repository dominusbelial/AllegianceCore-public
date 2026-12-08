"""Deterministic, raw-bit input scripts for the RS-H40 equipment oracle.

All published hulls, parts, projectiles and poses are synthetic; the live
script re-uses only the public RS-H36 control/clock fixture (which itself
carries no world data). Floats travel as IEEE bit patterns; times as 64-bit
hex, exactly like the RS-H35/RS-H36 tapes."""
import json
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
LIVE = ROOT / "tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json"


def f32(v):
    return struct.unpack("<f", struct.pack("<f", v))[0]


def bits(v):
    return struct.unpack("<I", struct.pack("<f", v))[0]


def time(v):
    return struct.pack(">d", v).hex()


# ── Static-row builders (native DataHullTypeIGC / DataPartTypeIGC layouts,
#    RS-H19 catalog; both production decoders consume these bytes). ──────────

def hull(hull_id=509, mass=2.5, thrust=5100.0, speed=120.0, max_fuel=1000.0,
         max_energy=120.0, recharge=1.75, max_ammo=180, max_weapons=4,
         max_fixed=2, fixed_pattern=(True, False, True, False)):
    b = bytearray(540 + 30 * max_weapons)
    floats = {364: mass, 372: speed, 400: thrust, 404: 4.0, 408: 4.444,
              416: max_fuel, 428: max_energy, 432: recharge}
    for k in range(3):
        floats[376 + 4 * k] = 4.666
        floats[388 + 4 * k] = 5000.0
    for off, v in floats.items():
        struct.pack_into("<f", b, off, v)
    struct.pack_into("<h", b, 444, max_ammo)
    struct.pack_into("<h", b, 446, hull_id)
    b[450] = max_weapons
    b[451] = max_fixed
    for i in range(max_weapons):
        b[540 + 30 * i + 28] = 1 if (i < len(fixed_pattern) and fixed_pattern[i]) else 0
    return b.hex()


def part(kind, part_id, **kw):
    sizes = {"weapon": 424, "shield": 412, "cloak": 416, "afterburner": 416, "pack": 400}
    ets = {"weapon": 1, "shield": 4, "cloak": 5, "afterburner": 7, "pack": 6}
    b = bytearray(sizes[kind])
    struct.pack_into("<h", b, 372, part_id)
    struct.pack_into("<h", b, 376, ets[kind])
    if kind == "weapon":
        struct.pack_into("<f", b, 396, kw.get("dtime_ready", 0.5))
        struct.pack_into("<f", b, 400, kw["dtime_burst"])
        struct.pack_into("<f", b, 404, kw["energy_per_shot"])
        struct.pack_into("<f", b, 408, 0.0)  # dispersion 0: no RNG draws at all
        struct.pack_into("<h", b, 412, kw["c_ammo_per_shot"])
        struct.pack_into("<h", b, 414, kw.get("projectile_type_id", 77))
    elif kind == "shield":
        struct.pack_into("<f", b, 396, kw["rate_regen"])
        struct.pack_into("<f", b, 400, kw["max_strength"])
        b[404] = 3
    elif kind == "cloak":
        struct.pack_into("<f", b, 396, kw["energy_consumption"])
        struct.pack_into("<f", b, 400, kw["max_cloaking"])
        struct.pack_into("<f", b, 404, kw["on_rate"])
        struct.pack_into("<f", b, 408, kw["off_rate"])
    elif kind == "afterburner":
        struct.pack_into("<f", b, 396, kw["fuel_consumption"])
        struct.pack_into("<f", b, 400, kw["max_thrust"])
        struct.pack_into("<f", b, 404, kw["on_rate"])
        struct.pack_into("<f", b, 408, kw["off_rate"])
    elif kind == "pack":
        b[396] = kw["pack_type"]
    return b.hex()


def projectile(projectile_id=77, speed=900.0, lifespan=2.0, power=12.0):
    b = bytearray(88)
    for off in (0, 4, 8, 12):
        struct.pack_into("<f", b, off, 1.0)
    struct.pack_into("<f", b, 52, power)     # Power
    struct.pack_into("<f", b, 56, 0.0)       # BlastPower: no target leading
    struct.pack_into("<f", b, 64, speed)
    struct.pack_into("<f", b, 68, lifespan)
    struct.pack_into("<h", b, 72, projectile_id)
    struct.pack_into("<h", b, 84, -1)        # AmbientSound
    return b.hex()


def constants(mount_rate=0.5):
    b = bytearray(1760)
    struct.pack_into("<f", b, 4 * 10, mount_rate)  # c_fcidMountRate (igc.h:69)
    return b


GA_LEN = 25


def ga(values):
    out = [bits(1.0)] * GA_LEN
    for i, v in enumerate(values):
        out[i] = bits(v)
    return out


def pose(x=100.0, y=-40.0, z=370.0, vx=9.5, vy=-2.5, vz=-31.0):
    return [bits(v) for v in (x, y, z, vx, vy, vz,
                              1, 0, 0, 0, 1, 0, 0, 0, 1,
                              0.7712, -0.4921, 0.6011)]


WEAPON = dict(dtime_burst=0.125, energy_per_shot=3.5, c_ammo_per_shot=2)
ENERGY_WEAPON = dict(dtime_burst=0.25, energy_per_shot=1.5, c_ammo_per_shot=0)
SHIELD = dict(rate_regen=0.45, max_strength=800.0)
CLOAK = dict(energy_consumption=6.0, max_cloaking=0.92, on_rate=1.6, off_rate=1.1)
AB = dict(fuel_consumption=0.35, max_thrust=9000.0, on_rate=2.25, off_rate=1.5)


def ship(idx, hull_hex=None, parts=(), cargo=(), mount_rate_core=None, ga_values=None):
    s = {"id": 900 + idx, "hull": hull_hex or hull(hull_id=509 + idx),
         "parts": [dict(part=p[0], amount=p[1], mount=p[2], fraction=p[3]) for p in parts],
         "cargo": [dict(part=c[0], amount=c[1], mount=c[2]) for c in cargo],
         "pose": pose()}
    if ga_values is not None:
        s["ga"] = ga(ga_values)
    return s


def tick(ship_idx, now):
    return {"ship": ship_idx, "mode": "tick", "now": time(now)}


def mount(ship_idx, part_hex, amount, mount_id, fraction=240):
    return {"ship": ship_idx, "mode": "mount", "part": part_hex, "amount": amount,
            "mount": mount_id, "fraction": fraction}


def step(kind, ship_idx, **kw):
    return {"ship": ship_idx, "mode": kind, **kw}


def core(mount_rate=0.5, ga_values=None):
    # Always explicit: a side's civ attributes are read as-is (an all-zero
    # civ would scale every pool to zero — Ship.cs:1249 EffectiveMaxEnergy).
    return {"mountRate": bits(mount_rate), "projectile": projectile(),
            "ga": ga(ga_values or [1.0] * 14)}


def scripted():
    """The compact mount/reload tape (item 2 coverage)."""
    w = part("weapon", 101, **WEAPON)
    e = part("weapon", 102, **ENERGY_WEAPON)
    sh = part("shield", 103, **SHIELD)
    ck = part("cloak", 104, **CLOAK)
    ab = part("afterburner", 105, **AB)
    pa = part("pack", 106, pack_type=0)
    pf = part("pack", 107, pack_type=1)
    ships = [
        # 0: full weapon loadout, partial mounts, packs in cargo.
        ship(0, parts=[(w, 1, 0, 0), (e, 1, 1, 120), (sh, 1, 0, 0),
                       (ck, 1, 0, 0), (ab, 1, 0, 0)],
             cargo=[(pa, 400, -1), (pf, 900, -2)]),
        # 1: GA-scaled side (shield/energy factors != 1), energy weapon only.
        {**ship(1, parts=[(e, 1, 0, 240), (sh, 1, 0, 240)]),
         "ga": ga([1.0] * 9 + [0.8, 1.25, 1.0, 1.0, 1.0, 1.0, 1.0, 0.7])},
        # 2: twin ammo weapons on fixed+turret mounts, no packs (depleted).
        ship(2, parts=[(w, 1, 0, 240), (w, 1, 3, 240)],
             hull_hex=hull(hull_id=511, max_weapons=6, max_fixed=3)),
    ]
    steps = []
    t = [1000.0]

    def T(i, dt=0.05):
        t[0] += dt
        steps.append(tick(i, t[0]))

    def S(kind, i, **kw):
        steps.append(step(kind, i, **kw))

    # Initial pools: drain ammo on ship 2 to near-empty, ship 0 partial fuel,
    # ship 1 near the energy starvation edge.
    S("setAmmo", 2, values=[4])
    S("setFuel", 0, values=[bits(120.0)])
    S("setEnergy", 1, values=[bits(2.0)])
    # Cooldown edges + firing with the AllWeapons bit.
    S("state", 0, state=32768)
    T(0); T(0)                       # weapons activate; first fire armed
    for _ in range(6):
        T(0)                         # burst to empty -> auto-reload edge
    S("state", 0, state=0)
    # Energy weapon fires on energy only (c_ammo_per_shot == 0).
    S("state", 1, state=32768)
    for _ in range(4):
        T(1)
    S("setEnergy", 1, values=[bits(0.0)])
    T(1)                             # energy starvation: no fire
    S("state", 1, state=0)
    # Cloak on/off/drained on ship 0 (cloak forces readiness on first update).
    S("state", 0, state=2048)
    for _ in range(8):
        T(0)
    S("setEnergy", 0, values=[bits(1.0)])
    T(0)                             # r^2 throttle
    S("state", 0, state=0)           # decloak ramp
    for _ in range(6):
        T(0)
    # Afterburner: partial mount ramp, burn toward exhaustion, out-of-gas,
    # zero-transition fuel auto-reload from the cargo pack.
    S("setFuel", 0, values=[bits(3.0)])
    S("state", 0, state=1024)
    for _ in range(10):
        T(0)
    S("state", 0, state=0)
    # Shield recharge after a simulated hit (fraction set directly; damage
    # resolution is RS-H41).
    S("setShield", 0, values=[bits(0.15)])
    for _ in range(20):
        T(0)
    # Mount/unmount/swap choreography.
    S("swap", 0, et=1, mountOld=0, mountNew=1)   # trades with the energy gun
    S("swap", 0, et=1, mountOld=1, mountNew=0)
    S("swap", 0, et=1, mountOld=0, mountNew=0)   # same-slot no-op
    S("swap", 0, et=4, mountOld=0, mountNew=0)   # shield same-slot
    S("swap", 2, et=1, mountOld=0, mountNew=3)   # trades twin guns
    S("swap", 2, et=1, mountOld=3, mountNew=0)
    S("swap", 1, et=5, mountOld=0, mountNew=0)   # no source -> false
    S("unmount", 0, et=7, mount=0)               # drop the afterburner
    T(0)
    S("mount", 0, part=ab, amount=1, mount=0, fraction=0)
    T(0)                                         # remount ramp
    S("mount", 2, part=w, amount=1, mount=9)     # out-of-range mount ok (list store)
    S("mount", 0, part=pa, amount=-5, mount=-1)  # negative amount refused
    S("mount", 0, part=pa, amount=99999, mount=-1)  # occupied cargo slot refused
    S("mount", 0, part=pa, amount=250, mount=-4, fraction=0)  # cargo, clamped
    # Reload choreography: partial transfer, whole-pack terminate, debounce.
    S("reloadEntry", 0, mount=-1, transfer=120)
    S("reloadEntry", 0, mount=-1, transfer=120)
    S("reloadEntry", 0, mount=-1, transfer=999)  # >= amount -> boot refusal
    S("reloadEntry", 0, mount=-6, transfer=5)    # slot range refusal
    S("reloadEntry", 0, mount=0, transfer=5)     # non-cargo refusal
    S("autoReloadAmmo", 0, now=time(t[0]))
    S("autoReloadAmmo", 0, now=time(t[0] + 0.01))  # debounced
    S("reloadEntry", 0, mount=-2, transfer=-1)   # terminate fuel pack
    S("setFuel", 0, values=[bits(0.0)])          # zero edge, no pack -> Depleted
    S("setFuel", 0, values=[bits(10.0)])
    S("autoReloadFuel", 0, now=time(t[0] + 1))
    # Ship 2: fire the twin guns toward zero -> auto-reload depleted.
    S("state", 2, state=32768)
    for _ in range(30):
        T(2)
    S("state", 2, state=0)
    # Ship 0: a fresh ammo pack, then fire the ramped weapon to exactly zero
    # so the zero-transition reload drains the LAST pack (highest slot).
    S("mount", 0, part=pa, amount=400, mount=-3, fraction=0)
    S("setEnergy", 0, values=[bits(120.0)])
    S("setAmmo", 0, values=[4])
    S("state", 0, state=32768)
    for _ in range(60):
        T(0)
    S("state", 0, state=0)
    # Fuel exhaustion without a pack, then a pack refill through reload entry.
    S("setFuel", 2, values=[bits(2.0)])
    S("mount", 2, part=ab, amount=1, mount=0, fraction=240)
    S("state", 2, state=1024)
    for _ in range(12):
        T(2)
    S("state", 2, state=0)
    S("reloadEntry", 2, mount=-1, transfer=-1)   # empty slot refusal
    return {"schema": "rs-h40-equipment/1", "core": core(), "ships": ships, "steps": steps}


def smoke():
    w = part("weapon", 101, **WEAPON)
    sh = part("shield", 103, **SHIELD)
    ships = [ship(0, parts=[(w, 1, 0, 0), (sh, 1, 0, 0)])]
    steps = [step("state", 0, state=32768)]
    t = 1000.0
    for _ in range(12):
        t += 0.05
        steps.append(tick(0, t))
    steps.append(step("setAmmo", 0, values=[0]))
    t += 0.05
    steps.append(tick(0, t))
    return {"schema": "rs-h40-equipment/1", "core": core(), "ships": ships, "steps": steps}


def live():
    """The RS-H36 1,200-tick v1/combat.json control/clock stream (public
    fixture; provenance in its live.provenance.json), re-targeted onto
    synthetic weapon-bearing hulls with a full equipment loadout."""
    src = json.loads(LIVE.read_text())
    w = part("weapon", 101, **WEAPON)
    e = part("weapon", 102, **ENERGY_WEAPON)
    sh = part("shield", 103, **SHIELD)
    ck = part("cloak", 104, **CLOAK)
    ab = part("afterburner", 105, **AB)
    pa = part("pack", 106, pack_type=0)
    pf = part("pack", 107, pack_type=1)
    ships = []
    for k in range(len(src["models"])):
        ships.append(ship(k, hull_hex=hull(hull_id=600 + k),
                          parts=[(w, 1, 0, 240), (e, 1, 1, 240), (sh, 1, 0, 240),
                                 (ck, 1, 0, 240), (ab, 1, 0, 240)],
                          cargo=[(pa, 500, -1), (pf, 500, -2)]))
        ships[-1]["pose"] = src["models"][k]["initial"]
    steps = []
    now = 1000.0
    def as_bits(v):
        # The fixture stores control floats as int bit patterns; be robust to
        # a plain float too.
        return int(v) if isinstance(v, int) else bits(v)

    controls = {k: ([bits(1.0), 0, 0, bits(1.0)], 0) for k in range(len(ships))}
    for t in src["ticks"]:
        now += struct.unpack(">d", bytes.fromhex(t["dt"]))[0]
        for c in t["controls"]:
            k = next(i for i, m in enumerate(src["models"]) if m["id"] == c["id"])
            controls[k] = ([as_bits(v) for v in c["values"]], int(c["state"]))
        for k, (values, state) in controls.items():
            steps.append(step("controls", k, values=values))
            steps.append(step("state", k, state=state))
            steps.append(tick(k, now))
    return {"schema": "rs-h40-equipment/1", "core": core(), "ships": ships, "steps": steps}