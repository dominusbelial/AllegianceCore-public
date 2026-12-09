#!/usr/bin/env python3
"""Deterministic generator of the RS-H57 scripted scenarios.

Writes `scripts/*.json`, each pinned to the committed `world.json` probe dump
(the C# booted mission's world facts) — no randomness, no clocks. Run it only
when a scenario changes:

    python3 tools/rs-resume-oracle/make_scripts.py
"""
import json
from pathlib import Path

HERE = Path(__file__).resolve().parent
SCRIPT = HERE / 'scripts'
WORLD = HERE / 'world.json'

PACKET_IDS = [2, 20, 42, 52, 121, 123, 124, 126, 156, 189]


def sides(world):
    return [{'id': s['id'], 'civId': s['civId'], 'name': s['name'], 'rgba': s['rgba']}
            for s in world['sides']]


def config(world, stage=2, grace=30, enabled=True):
    return {
        'world': '../world.json',
        'serverSeed': 20261209,
        'map': 'XXV_simple.igc',
        'grace': {'enabled': enabled, 'graceSeconds': grace},
        'packetIds': PACKET_IDS,
        'maps': world['maps'],
        'mission': {'cookie': 1, 'stage': stage, 'password': '', 'sides': sides(world)},
        'maxPlayersPerTeam': 200,
        'maxTeamImbalance': 32767,
    }


def peer(peer_id, name, side, token=0x5A5A0000, account=None, wallet=0):
    out = {'peer': peer_id, 'name': name, 'side': side, 'cookie': 1, 'time': 100,
           'token': token, 'freshSeat': True}
    if account is not None:
        out['account'] = account
    if wallet:
        out['wallet'] = wallet
    return out


def rejoin(peer_id, name, token, cookie=1, account=None, fresh_seat=False, side=0):
    out = {'op': 'rejoin', 'peer': peer_id, 'name': name, 'cookie': cookie, 'time': 100,
           'token': token, 'freshSeat': fresh_seat, 'side': side}
    if account is not None:
        out['account'] = account
    return out


def scripts(world):
    battery = {}

    # A — timely rejoin over TCP: the same ship, its seat, wallet and side.
    battery['timely-rejoin-tcp'] = {
        **config(world),
        'peers': [peer(11, 'Pilot A', 0, account='acct-a', wallet=150), peer(12, 'Pilot B', 1)],
        'steps': [
            {'op': 'snapshot', 'nowMs': 0},
            {'op': 'drop', 'peer': 11, 'nowMs': 1000},
            {'op': 'snapshot', 'nowMs': 1000},
            rejoin(21, 'Pilot A', 0x5A5A0000),
            {'op': 'snapshot', 'nowMs': 2000},
        ],
    }

    # B — timely rejoin from a WS session: the accept-time pre-logon deadline is
    # armed for the new connection and the resume retires it (P1023).
    battery['timely-rejoin-ws'] = {
        **config(world),
        'peers': [peer(11, 'Pilot A', 0), peer(12, 'Pilot B', 1)],
        'steps': [
            {'op': 'drop', 'peer': 11, 'nowMs': 1000},
            rejoin(21, 'Pilot A', 0x5A5A0000),
            {'op': 'advance', 'nowMs': 40000},
            {'op': 'snapshot', 'nowMs': 40000},
        ],
    }

    # C — the window elapses: the native drop removal runs, then the returning
    # client gets a fresh seat (not the old ship), with the leader succeeded.
    battery['rejoin-after-expiry'] = {
        **config(world),
        'peers': [peer(11, 'Pilot A', 0, wallet=90), peer(12, 'Pilot B', 0)],
        'steps': [
            {'op': 'drop', 'peer': 11, 'nowMs': 1000},
            {'op': 'advance', 'nowMs': 31000},
            {'op': 'snapshot', 'nowMs': 31000},
            rejoin(21, 'Pilot A', 0x5A5A0000, fresh_seat=True, side=0),
            {'op': 'snapshot', 'nowMs': 31000},
        ],
    }

    # D — the rejoin names a cookie that selects no mission: the lease stays.
    battery['wrong-cookie'] = {
        **config(world),
        'peers': [peer(11, 'Pilot A', 0), peer(12, 'Pilot B', 1)],
        'steps': [
            {'op': 'drop', 'peer': 11, 'nowMs': 1000},
            rejoin(21, 'Pilot A', 0x5A5A0000, cookie=99),
            {'op': 'snapshot', 'nowMs': 2000},
        ],
    }

    # E — right cookie/name, wrong token: the claimant is refused, the seat is
    # left parked and resumable by its owner.
    battery['wrong-token'] = {
        **config(world),
        'peers': [peer(11, 'Pilot A', 0), peer(12, 'Pilot B', 1)],
        'steps': [
            {'op': 'drop', 'peer': 11, 'nowMs': 1000},
            rejoin(21, 'Pilot A', 0xBEEF),
            {'op': 'snapshot', 'nowMs': 2000},
            rejoin(22, 'Pilot A', 0x5A5A0000),
            {'op': 'snapshot', 'nowMs': 3000},
        ],
    }

    # F — right token, a different claimed account: the parked verified account
    # carries into the resumed seat (P808a).
    battery['wrong-account'] = {
        **config(world),
        'peers': [peer(11, 'Pilot A', 0, account='acct-a'), peer(12, 'Pilot B', 1)],
        'steps': [
            {'op': 'drop', 'peer': 11, 'nowMs': 1000},
            rejoin(21, 'Pilot A', 0x5A5A0000, account='acct-b'),
            {'op': 'snapshot', 'nowMs': 2000},
        ],
    }

    # G — another player took the parked name: the resume is refused-as-flag
    # (LOB-0033) and the seat stays parked for its window.
    battery['name-taken'] = {
        **config(world),
        'peers': [peer(11, 'Pilot A', 0), peer(12, 'Pilot B', 1)],
        'steps': [
            {'op': 'drop', 'peer': 11, 'nowMs': 1000},
            {'op': 'seat', 'peer': 13, 'name': 'Pilot A', 'side': 0, 'cookie': 1,
             'time': 100, 'token': 0x11110000, 'freshSeat': True},
            rejoin(21, 'Pilot A', 0x5A5A0000),
            {'op': 'snapshot', 'nowMs': 3000},
        ],
    }

    # H — a lease from the previous match after a rotation: the rotation drops
    # it; re-imported (the production ParkedPeer record), the rejoin must refuse
    # it and its expiry must never retire a ship of the new match (wire-ID reuse).
    battery['stale-epoch-rotation'] = {
        **config(world),
        'peers': [peer(11, 'Pilot A', 0), peer(12, 'Pilot B', 1)],
        'steps': [
            {'op': 'drop', 'peer': 11, 'nowMs': 1000},
            {'op': 'rotate', 'nowMs': 50000, 'winner': 0},
            {'op': 'snapshot', 'nowMs': 50000},
            {'op': 'plantStale', 'nowMs': 50000},
            rejoin(21, 'Pilot A', 0x5A5A0000, fresh_seat=False),
            {'op': 'advance', 'nowMs': 200000},
            {'op': 'snapshot', 'nowMs': 200000},
        ],
    }
    battery['stale-epoch-rotation']['peers'] = [peer(11, 'Pilot A', 0)]
    battery['stale-epoch-rotation']['steps'] = [
        {'op': 'drop', 'peer': 11, 'nowMs': 1000},
        {'op': 'rotate', 'nowMs': 50000, 'winner': 0},
        {'op': 'snapshot', 'nowMs': 50000},
        {'op': 'plantStale', 'nowMs': 50000},
        {'op': 'tryResume', 'peer': 21, 'name': 'Pilot A', 'cookie': 1, 'time': 100,
         'token': 0x5A5A0000},
        {'op': 'advance', 'nowMs': 200000},
        {'op': 'snapshot', 'nowMs': 200000},
    ]

    # I — LOGOFF during the grace: a resumed peer that quits voluntarily is
    # retired at once, never parked a second time.
    battery['logoff-during-grace'] = {
        **config(world),
        'peers': [peer(11, 'Pilot A', 0), peer(12, 'Pilot B', 0)],
        'steps': [
            {'op': 'drop', 'peer': 11, 'nowMs': 1000},
            rejoin(21, 'Pilot A', 0x5A5A0000),
            {'op': 'logoff', 'peer': 21, 'nowMs': 2000},
            {'op': 'snapshot', 'nowMs': 2000},
        ],
    }

    # J — voluntary side departure of a plain member: QUIT_SIDE only.
    battery['voluntary-departure-member'] = {
        **config(world, stage=2),
        'peers': [peer(11, 'Pilot A', 0), peer(12, 'Pilot B', 0, wallet=40)],
        'steps': [
            {'op': 'depart', 'peer': 12, 'nowMs': 1000},
            {'op': 'snapshot', 'nowMs': 1000},
        ],
    }

    # K — voluntary side departure of the side leader AND mission owner: the
    # successor is announced, then QUIT_SIDE, then the leaver's wallet zeroed.
    battery['voluntary-departure-leader'] = {
        **config(world, stage=2),
        'peers': [peer(11, 'Pilot A', 0, wallet=75), peer(12, 'Pilot B', 0)],
        'steps': [
            {'op': 'depart', 'peer': 11, 'nowMs': 1000},
            {'op': 'snapshot', 'nowMs': 1000},
        ],
    }

    # L — many peers: a mixed battery over two sides at the started stage.
    steps = []
    # Leave one peer on each side seated: a started mission whose side empties
    # would run the RS-H51 victory plane, which this session does not own.
    for i, p in enumerate(range(11, 21)):
        steps.append({'op': 'drop', 'peer': p, 'nowMs': 1000 + i})
    steps.append({'op': 'advance', 'nowMs': 32000})
    steps.append({'op': 'snapshot', 'nowMs': 32000})
    for i, p in enumerate(range(31, 39)):
        steps.append(rejoin(p, f'Pilot {chr(65 + (p - 31))}', 0x5A5A0000 + (p - 31)))
    steps.append({'op': 'snapshot', 'nowMs': 33000})
    battery['many-peers'] = {
        **config(world),
        'peers': [peer(11 + i, f'Pilot {chr(65 + i)}', i % 2, token=0x5A5A0000 + i)
                  for i in range(12)],
        'steps': steps,
    }
    return battery


def main():
    world = json.loads(WORLD.read_text())
    SCRIPT.mkdir(exist_ok=True)
    for name, script in scripts(world).items():
        (SCRIPT / f'{name}.json').write_text(json.dumps(script, indent=1) + '\n')
        print(f'{name}.json')


if __name__ == '__main__':
    main()
