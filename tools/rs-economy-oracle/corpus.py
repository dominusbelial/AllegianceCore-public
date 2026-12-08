"""RS-H48 economy oracle corpora: smoke, scripted and live-sourced tapes.

The frozen `facts` block is MEASURED from the booted production world
(XXV_simple.igc + PCore001.igc through the unmodified Allegiance.Server)
with `rs-economy-oracle.dll facts`; the C# driver re-asserts every fact
against the live production state on every run (fail-closed drift
detection), so a stale freeze fails the check loudly instead of drifting
silently. Re-freeze deliberately only when the core/map genuinely changes.

Measured values (2026-12-08, base e133d04e):
  c_fcidSecondsBetweenPaydays = 60.0, c_fcidIncome = 600.0,
  c_fcidStartingMoney = 16000.0, c_fcidTeamMoney = 0x478ca000,
  side 0 civ (Dreghklar): IncomeMoney 0.125, BonusMoney 0.15 -> seed 18400;
  side 1 civ (Ga'Taraan): 0.0 / 0.0 -> seed 16000;
  station income 0 on both sides (the map's stations carry no income and
  the tape never changes station ownership);
  bucket 1/side = synthetic ship-type (price 5800, 30 s, CanBuy false —
  no owned station builds hull 504), bucket 2/side = the c_didTeamMoney
  development (price 72000, 600 s, CanBuy true, tech-only gas, one effect
  tech bit at byte 26).

The scripted tape's side setup PRE-SEEDS both sides' development techs with
the team-money effect bit (byte 23) so its completion cannot upgrade owned stations
(the station-upgrade effect is out of RS-H48 scope; the pre-seed keeps
station ownership — and therefore the frozen station income — static).
"""
import json
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]

def _set_bit(hexmask: str, byte: int, bit: int) -> str:
    b = bytearray(bytes.fromhex(hexmask))
    b[byte] |= bit
    return b.hex()


GA0 = ["3f99999a","3f800000","3fa00000","3faccccd","3f800000","3f800000","3f800000","3f800000",
       "3f666666","3f800000","3f800000","3f666666","3f733333","3f933333","3f800000","3f800000",
       "3fa00000","3f266666","3faccccd","3f733333","3f800000","3f800000","3f8ccccd","3fa00000","3f000000"]
GA1 = ["3f800000","3f800000","3f800000","3f800000","3f8ccccd","3f800000","3f8ccccd","3f800000",
       "3f800000","3f8ccccd","3f800000","3f800000","3f800000","3f800000","3f800000","3f800000",
       "3f666666","3f4ccccd","3f800000","3f800000","3f666666","3f800000","3f800000","3f4ccccd","3f800000"]
DEV0 = "7a0001012404001000400004221a00030000e02004e000100000c00000000000000000000000000000000000100000000000"
DEV1 = "7a2000012404001000400004221a00030000602004e000100000c00004000000000000000000000000000000100000000000"
# The c_didTeamMoney effect bit (byte 26 = 0x04) pre-seeded so its completion
# cannot trigger the (out-of-scope) station-successor upgrade.
DEV0_SEEDED = _set_bit(DEV0, 23, 0x04)
DEV1_SEEDED = _set_bit(DEV1, 23, 0x04)
TEAM_GAS = ["3f800000"] * 25
TEAM_EFFECTS = "00" * 23 + "04" + "00" * 26


def f64(t: float) -> str:
    return format(struct.unpack("<Q", struct.pack("<d", t))[0], "016x")


def f32(v: float) -> str:
    return format(struct.unpack("<I", struct.pack("<f", v))[0], "08x")


FACTS = {
    "paydayInterval": "42700000",
    "incomePerPayday": "44160000",
    "startingMoneyPerSide": "467a0000",
    "teamMoneyPriceConstant": "478ca000",
    "allowDevelopments": True,
    "prosperityEnabled": False,
    "sides": [
        {"id": 0, "civIncome": "3e000000", "civBonus": "3e19999a", "stationIncome": 0,
         "ga": GA0, "devTechs": DEV0},
        {"id": 1, "civIncome": "00000000", "civBonus": "00000000", "stationIncome": 0,
         "ga": GA1, "devTechs": DEV1},
    ],
    "buckets": [
        {"side": 0, "id": 1, "itemType": 0, "devId": -1, "price": 5800, "timeToBuild": 30,
         "canBuy": False, "gas": [], "effects": ""},
        {"side": 0, "id": 2, "itemType": 3, "devId": 1, "price": 72000, "timeToBuild": 600,
         "canBuy": True, "gas": TEAM_GAS, "effects": TEAM_EFFECTS},
        {"side": 1, "id": 1, "itemType": 0, "devId": -1, "price": 5800, "timeToBuild": 30,
         "canBuy": False, "gas": [], "effects": ""},
        {"side": 1, "id": 2, "itemType": 3, "devId": 1, "price": 72000, "timeToBuild": 600,
         "canBuy": True, "gas": TEAM_GAS, "effects": TEAM_EFFECTS},
    ],
}

PLAYERS = [
    {"conn": 700, "shipId": 10000, "side": 0, "wallet": 5000, "donateTo": -1},
    {"conn": 701, "shipId": 10001, "side": 0, "wallet": 3000, "donateTo": -1},
    {"conn": 702, "shipId": 10002, "side": 1, "wallet": 1000, "donateTo": -1},
]

# Side1's attribute set with element 4 doubled (0.7 -> 1.4): the mid-sequence
# side attribute change (SIDE_ATTRIBUTE_CHANGE(76) whole mission).
GA1_CHANGED = list(GA1)
GA1_CHANGED[4] = f32(1.4)

SETUP = [
    {"side": 0, "leader": 10000, "devTechs": DEV0_SEEDED},
    {"side": 1, "devTechs": DEV1_SEEDED},
]


def scripted_steps():
    """The short multi-side sequence: several paydays, donate, request
    granted/refused, duplicate payment, insufficient funds, a bucket funded
    exactly to its outstanding balance, a full-refund donation, chain-resolved
    auto-donate with the leadership pass, a cross-side allied transfer and a
    mid-sequence side attribute change."""
    s = []
    # Pre-start refusals (every handler gates on STAGE_STARTED).
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 2, "amount": 100})
    s.append({"mode": "playerdonate", "player": 0, "to": 10001, "amount": 100})
    s.append({"mode": "autodonate", "player": 0, "to": 10001, "amount": 100})
    s.append({"mode": "requestmoney", "player": 0, "amount": 100, "hidFor": -1})
    # The real start: starting treasuries + the immediate first payout.
    s.append({"mode": "start", "now": f64(100.0)})
    s.append({"mode": "tick", "now": f64(100.5)})
    # Duplicate payment: a repeated tick at the same time is a no-op.
    s.append({"mode": "tick", "now": f64(100.5)})
    s.append({"mode": "walletset", "player": 0, "money": 30000})
    # Insufficient funds on a bucket donation.
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 2, "amount": 40000})
    s.append({"mode": "tick", "now": f64(120.25)})
    # A real bucket donation (partial).
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 2, "amount": 10000})
    # Funded exactly at zero: the second donation matches the outstanding
    # balance exactly — spent == offered, no refund.
    s.append({"mode": "walletset", "player": 1, "money": 70000})
    s.append({"mode": "bucketdonate", "player": 1, "bucket": 2, "amount": 62000})
    # An unbuyable bucket: the whole donation is refunded.
    s.append({"mode": "bucketdonate", "player": 0, "bucket": 1, "amount": 500})
    # First periodic payday (t = 160).
    s.append({"mode": "tick", "now": f64(160.0)})
    # Player donate: wrong side (not allied) -> bounce-back echo.
    s.append({"mode": "playerdonate", "player": 0, "to": 10002, "amount": 100})
    # Ally the sides (BOTH need a group — native AlliedSides refuses when
    # the donor's own group is NA, igc.h:4297-4304), then the same gift
    # crosses sides for real.
    s.append({"mode": "allyset", "side": 0, "allyGroup": 0})
    s.append({"mode": "allyset", "side": 1, "allyGroup": 0})
    s.append({"mode": "playerdonate", "player": 0, "to": 10002, "amount": 100})
    # A nonexistent recipient -> echo; insufficient funds -> refused.
    s.append({"mode": "playerdonate", "player": 1, "to": 12000, "amount": 100})
    s.append({"mode": "playerdonate", "player": 0, "to": 10002, "amount": 2000000000})
    # Auto-donate with a one-time gift (chain state for the next step).
    s.append({"mode": "autodonate", "player": 0, "to": 10001, "amount": 5000})
    # Chain resolution + the donation-confidence leadership pass.
    s.append({"mode": "autodonate", "player": 1, "to": 10000, "amount": 0})
    # Second payday (t = 220): credits land on the donate targets.
    s.append({"mode": "tick", "now": f64(220.0)})
    # Request money: no recipient on side 1 (dropped); the side-0 request
    # forwards to the auto-donate target that holds the funds.
    s.append({"mode": "requestmoney", "player": 2, "amount": 50, "hidFor": -1})
    s.append({"mode": "requestmoney", "player": 0, "amount": 100, "hidFor": 7})
    # The leader-only toggle (amount = -1) stops the donation.
    s.append({"mode": "autodonate", "player": 1, "to": 10000, "amount": -1})
    # A side-1 bucket donation.
    s.append({"mode": "bucketdonate", "player": 2, "bucket": 2, "amount": 10000})
    # GiveSideMoney: an immediate payout, and the zero no-op.
    s.append({"mode": "giveside", "side": 0, "money": 5000})
    s.append({"mode": "giveside", "side": 1, "money": 0})
    # Mid-sequence side attribute change (SIDE_ATTRIBUTE_CHANGE(76) mission).
    s.append({"mode": "gaset", "side": 1, "gas": GA1_CHANGED})
    # Third payday (t = 280), then the long leg to the team-money bucket's
    # completion at t = 730 (funded AND time-invested -> DEV_COMPLETED(8)).
    s.append({"mode": "tick", "now": f64(280.0)})
    s.append({"mode": "tick", "now": f64(730.0)})
    # Duplicate payment again: the same time twice.
    s.append({"mode": "tick", "now": f64(730.0)})
    return s


def smoke():
    return {
        "facts": FACTS,
        "players": PLAYERS[:2],
        "setup": SETUP,
        "steps": [
            {"mode": "start", "now": f64(0.0)},
            {"mode": "tick", "now": f64(0.5)},
            {"mode": "bucketdonate", "player": 0, "bucket": 2, "amount": 1000},
            {"mode": "tick", "now": f64(60.0)},
        ],
    }


def scripted():
    return {"facts": FACTS, "players": PLAYERS, "setup": SETUP, "steps": scripted_steps()}


def live():
    """The live-sourced run: the public RS-H36 v1/combat.json recording
    timeline (1,200 recorded ticks at dt 0.05 s, provenance in
    tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.provenance.json:
    tapeSha256 90b5b019..., seed 74004) replayed as the economy clock TWICE
    (0..59.95 s and 60.05..119.95 s), anchored so the payday cadence fires
    inside the window, with two bucket donations mid-run. Wallet/side totals
    and payday events are compared after every tick."""
    ticks = json.loads(
        (ROOT / "tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json")
        .read_text()
    )["ticks"]
    dts = [struct.unpack("<d", struct.pack("<Q", int(t["dt"], 16)))[0] for t in ticks]
    # The mission clock starts at 0 (Mission.LastUpdate seeds at 0 and refuses
    # backwards time); the payday anchor sits just before the window so the
    # cadence fires inside it.
    now = 0.0
    times = []
    for dt in dts:
        now += dt
        times.append(round(now, 10))
    steps = [{"mode": "start", "now": f64(-0.5)}]
    for k, t in enumerate(times):
        steps.append({"mode": "tick", "now": f64(t)})
        if k == 300:
            # Mid-run donations so the bucket legs move on both the live
            # clock and the wallet totals.
            steps.append({"mode": "walletset", "player": 0, "money": 40000})
            steps.append({"mode": "bucketdonate", "player": 0, "bucket": 2, "amount": 30000})
        if k == 700:
            steps.append({"mode": "walletset", "player": 2, "money": 20000})
            steps.append({"mode": "bucketdonate", "player": 2, "bucket": 2, "amount": 12000})
            steps.append({"mode": "autodonate", "player": 2, "to": 10002, "amount": 0})
    # The second pass re-uses the recorded cadence offset by +60 s.
    for t in times:
        steps.append({"mode": "tick", "now": f64(round(t + 60.0, 10))})
    return {"facts": FACTS, "players": PLAYERS, "setup": SETUP, "steps": steps}