#!/usr/bin/env python3
"""Author the RS-H32 directory/discovery action scripts.

Every script is a declarative list of actions the independent C# oracle and the
Rust driver replay: request datagrams in and reply bytes out for the UDP
responder, lobby responses/failures/timeouts plus clock advances for the
directory client, and membership operations for the discovery latch. The bytes
of every script are fixed here; `check.py --write` records the C# result as the
golden and strict runs compare the Rust bytes against it.
"""
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
FIXTURES = ROOT / 'tests/Allegiance.Server.Rust.Tests/fixtures/directory'


def write(name, payload):
    FIXTURES.mkdir(parents=True, exist_ok=True)
    (FIXTURES / f'{name}.script.json').write_text(
        json.dumps(payload, indent=2, sort_keys=True) + '\n', encoding='utf-8')


def request(magic='allegiance-disc', version=1, nonce='0123456789ABCDEF', **extra):
    body = {'magic': magic, 'v': version, 'nonce': nonce}
    body.update(extra)
    return json.dumps(body, separators=(',', ':'), ensure_ascii=False).encode('utf-8').hex()


def raw(text):
    return text.encode('utf-8').hex()


SNAPSHOT = {
    'name': 'RS H32 Probe',
    'map': 'PCore001.igc',
    'players': 3,
    'maxPlayers': 16,
    'version': '216',
    'gamePort': 6073,
    'udpPort': 6074,
    'hostLink': 'unknown',
}


def discovery():
    # Nonce echo, live snapshot drift, the optional udpPort member and the
    # sender-link classification. Every reply shape in one script.
    write('discovery-echo', {
        'settings': {'rateLimitPerSecond': 20, 'boundPort': 6074},
        'snapshot': dict(SNAPSHOT),
        'actions': [
            {'op': 'send', 'hex': request()},
            {'op': 'send', 'hex': request(nonce='')},
            {'op': 'send', 'hex': request(nonce='a"b\\c&d<e>f+g`h')},
            {'op': 'send', 'hex': raw('{"magic":"allegiance-disc","v":1,"nonce":"\\u00e9\\u4e2d\\uD83D\\uDE00"}')},
            {'op': 'snapshot', 'players': 9, 'maxPlayers': 32, 'version': '217'},
            {'op': 'send', 'hex': request(nonce='ff')},
            {'op': 'snapshot', 'udpPort': 0},
            {'op': 'send', 'hex': request(nonce='01')},
            {'op': 'snapshot', 'udpPort': 70000},
            {'op': 'send', 'hex': request(nonce='02')},
            {'op': 'snapshot', 'udpPort': 6074, 'hostLink': 'wired'},
            {'op': 'send', 'hex': request(nonce='03')},
            {'op': 'snapshot', 'hostLink': 'wireless', 'name': 'Named "quoted" & <tagged>'},
            {'op': 'send', 'hex': request(nonce='04')},
        ],
    })
    # Every silent drop: empty, junk, truncated, wrong magic, wrong protocol,
    # wrong types, trailing data, control characters inside a string, and the
    # members that legitimately default (absent magic/V) or are ignored.
    write('discovery-refusals', {
        'settings': {'rateLimitPerSecond': 20, 'boundPort': 6074},
        'snapshot': dict(SNAPSHOT),
        'actions': [
            {'op': 'send', 'hex': ''},
            {'op': 'send', 'hex': raw('hello')},
            {'op': 'send', 'hex': raw('{"magic":"allegiance-disc","v":1')},
            {'op': 'send', 'hex': request(magic='allegiance-discovery')},
            {'op': 'send', 'hex': request(magic='ALLEGIANCE-DISC')},
            {'op': 'send', 'hex': request(version=2)},
            {'op': 'send', 'hex': raw('{"magic":5,"v":1,"nonce":"x"}')},
            {'op': 'send', 'hex': raw('{"magic":"allegiance-disc","v":"1","nonce":"x"}')},
            {'op': 'send', 'hex': raw('{"magic":"allegiance-disc","v":1,"nonce":7}')},
            {'op': 'send', 'hex': raw('{"magic":"allegiance-disc","v":1,"nonce":"x"} trailing')},
            {'op': 'send', 'hex': raw('{"magic":"allegiance-disc","v":1,"nonce":"a\\u0001b"}')},
            {'op': 'send', 'hex': raw('{}')},
            {'op': 'send', 'hex': raw('{"nonce":"defaults"}')},
            {'op': 'send', 'hex': raw('{"MAGIC":"allegiance-disc","V":1,"Nonce":"case"}')},
            {'op': 'send', 'hex': raw('{"magic":"allegiance-disc","v":1,"nonce":"n","extra":{"a":[1,2,{"b":null}]},"flag":true}')},
            {'op': 'send', 'hex': raw('{"magic":"allegiance-disc","v":1,"nonce":"dup","nonce":"last"}')},
        ],
    })
    # The per-second budget: a burst to the limit, the window restart at one
    # second, drops beyond the limit and a malformed request that costs nothing.
    write('discovery-rate', {
        'settings': {'rateLimitPerSecond': 3, 'boundPort': 6074},
        'snapshot': dict(SNAPSHOT),
        'actions': [
            {'op': 'send', 'hex': request(nonce='a')},
            {'op': 'send', 'hex': request(nonce='b')},
            {'op': 'send', 'hex': request(nonce='c')},
            {'op': 'send', 'hex': request(nonce='d')},
            {'op': 'send', 'hex': raw('junk')},
            {'op': 'window', 'elapsedMs': 500, 'count': 3},
            {'op': 'send', 'hex': request(nonce='e')},
            {'op': 'window', 'elapsedMs': 1000, 'count': 3},
            {'op': 'send', 'hex': request(nonce='f')},
            {'op': 'send', 'hex': request(nonce='g')},
            {'op': 'send', 'hex': request(nonce='h')},
            {'op': 'send', 'hex': request(nonce='i')},
            {'op': 'window', 'elapsedMs': 1200, 'count': 1},
            {'op': 'send', 'hex': request(nonce='j')},
        ],
    })


CLIENT_CONFIG = {
    'url': 'http://lobby.invalid/',
    'displayName': 'RS H32 Probe',
    'publicAddress': '10.1.2.3',
    'port': 6073,
    'heartbeatIntervalSeconds': 25,
    'publishPlayerNames': True,
    'location': 'Somewhere',
    'minimumClientVersion': '216',
}

CLIENT_PAYLOAD = {
    'missionName': 'Mission One',
    'coreFile': 'PCore001.igc',
    'version': '216',
    'port': 6073,
    'players': ['Alice', 'Bob'],
    'maxGames': 99,
    'udpPort': 6074,
    'webSocketUrl': 'wss://example.invalid/game',
    'acceptsGuests': True,
    'game': {
        'allowDevelopments': True, 'lives': 0, 'scoresCount': True,
        'objectModelCreated': True, 'inProgress': True, 'goalConquest': True,
        'goalDeathmatch': False, 'goalProsperity': True, 'goalCountdown': False,
        'goalArtifacts': False, 'goalFlags': False, 'goalTerritory': False,
        'minRank': -1, 'maxRank': 1000, 'teams': 2, 'maxPlayersPerGame': 8,
        'minPlayersPerTeam': 1, 'maxPlayersPerTeam': 4, 'numPlayers': 3,
        'numNoatPlayers': 1, 'startTimeOffsetMs': 15000, 'countdownStarted': False,
        'squadGame': False, 'ejectPods': True, 'invulnerableStations': False,
        'anySlotsAvailable': True, 'guaranteedSlotsAvailable': False,
    },
    'missions': [
        {'cookie': 1, 'name': 'Mission One', 'playerCount': 3, 'passwordRequired': False,
         'game': {'teams': 2, 'maxPlayersPerGame': 8, 'objectModelCreated': True,
                  'goalConquest': True, 'inProgress': True}},
        {'cookie': 2, 'name': 'Second "game" & <one>', 'playerCount': 0, 'passwordRequired': True,
         'game': {'teams': 4, 'maxPlayersPerGame': 12}},
    ],
}

START_MS = 1_700_000_000_000


def ok(body):
    return {'op': 'respond', 'status': 200, 'body': body}


def client():
    # Publication cadence: first publish, coalesce-window skips, the lease
    # refresh at the interval, a dirty republish and the player-count change.
    write('client-publish', {
        'startMs': START_MS, 'startPlayers': 3, 'startDirty': 1,
        'config': dict(CLIENT_CONFIG), 'payload': dict(CLIENT_PAYLOAD),
        'actions': [
            ok('{"id":"srv-a","token":"tok-a"}'),
            {'op': 'tick', 'advanceMs': 1000, 'periodic': True},
            {'op': 'tick', 'advanceMs': 1000, 'periodic': True},
            ok('{"id":"srv-a","token":"tok-a"}'),
            {'op': 'tick', 'advanceMs': 9000, 'periodic': True},
            ok('{"id":"srv-a","token":"tok-a"}'),
            {'op': 'tick', 'advanceMs': 15000, 'periodic': True},
            {'op': 'setDirty', 'value': 2},
            ok('{"id":"srv-a","token":"tok-a"}'),
            {'op': 'tick', 'advanceMs': 10000, 'periodic': True},
            {'op': 'setPlayers', 'value': 4},
            ok('{"id":"srv-a","token":"tok-a"}'),
            {'op': 'tick', 'advanceMs': 10000, 'periodic': True},
            ok('{"id":"srv-a","token":"tok-a"}'),
            {'op': 'tick', 'advanceMs': 25000, 'periodic': True},
            {'op': 'tick', 'advanceMs': 1, 'periodic': False},
            ok('{"id":"srv-a","token":"tok-a"}'),
        ],
    })
    # TCP-only shape: no UDP listener, no WS route, no roster, no min version,
    # no game settings and no missions, plus the optional members off.
    payload = {
        'missionName': '', 'coreFile': 'PCore001.igc', 'version': '216', 'port': 6073,
        'maxGames': 20, 'acceptsGuests': False,
    }
    config = dict(CLIENT_CONFIG)
    config.update({'publishPlayerNames': False, 'location': '', 'minimumClientVersion': None})
    write('client-publish-tcp', {
        'startMs': START_MS, 'startPlayers': 0, 'startDirty': None,
        'config': config, 'payload': payload,
        'actions': [
            ok('{"id":"srv-b","token":"tok-b"}'),
            {'op': 'tick', 'advanceMs': 1000, 'periodic': True},
        ],
    })
    # Failure classes: 409 (foreign/stale token), 5xx, network, timeout, the
    # literal null body and an unparseable body.
    write('client-failures', {
        'startMs': START_MS, 'startPlayers': 3, 'startDirty': 1,
        'config': dict(CLIENT_CONFIG), 'payload': dict(CLIENT_PAYLOAD),
        'actions': [
            {'op': 'respond', 'status': 409},
            {'op': 'tick', 'advanceMs': 1000, 'periodic': True},
            {'op': 'respond', 'status': 500, 'body': ''},
            {'op': 'tick', 'advanceMs': 10000, 'periodic': True},
            {'op': 'respond', 'throw': 'network', 'detail': 'connection refused'},
            {'op': 'tick', 'advanceMs': 10000, 'periodic': True},
            {'op': 'respond', 'throw': 'timeout', 'detail': 'The request timed out'},
            {'op': 'tick', 'advanceMs': 10000, 'periodic': True},
            ok('null'),
            {'op': 'tick', 'advanceMs': 10000, 'periodic': True},
            ok('not json'),
            {'op': 'tick', 'advanceMs': 10000, 'periodic': True},
            ok('{"id":"srv-c","token":"tok-c"}'),
            {'op': 'tick', 'advanceMs': 10000, 'periodic': True},
        ],
    })
    # Expiry then re-register: the listing disappears from the directory, the
    # refresh is refused with 409, the token is dropped and the following tick
    # registers fresh (token null) and succeeds.
    write('client-expiry', {
        'startMs': START_MS, 'startPlayers': 2, 'startDirty': 2,
        'config': dict(CLIENT_CONFIG), 'payload': dict(CLIENT_PAYLOAD),
        'actions': [
            ok('{"id":"srv-d","token":"tok-d"}'),
            {'op': 'tick', 'advanceMs': 1000, 'periodic': True},
            {'op': 'respond', 'status': 409},
            {'op': 'tick', 'advanceMs': 25000, 'periodic': True},
            ok('{"id":"srv-e","token":"tok-e"}'),
            {'op': 'tick', 'advanceMs': 10000, 'periodic': True},
        ],
    })
    # Clean shutdown: the ownership token rides the query string, escaped
    # exactly like Uri.EscapeDataString (id/token with /, space and +). A second
    # shutdown is a no-op because the C# Dispose is final.
    write('client-delete', {
        'startMs': START_MS, 'startPlayers': 1, 'startDirty': 1,
        'config': dict(CLIENT_CONFIG), 'payload': dict(CLIENT_PAYLOAD),
        'actions': [
            ok('{"id":"srv/one","token":"tok en+2"}'),
            {'op': 'tick', 'advanceMs': 1000, 'periodic': True},
            {'op': 'respond', 'status': 204},
            {'op': 'shutdown'},
            {'op': 'shutdown'},
        ],
    })
    # A vanished directory entry is answered 404: the delete completed, so the
    # C# wait returns and nothing is logged (the listing's expiry already ran).
    write('client-delete-missing', {
        'startMs': START_MS, 'startPlayers': 1, 'startDirty': 1,
        'config': dict(CLIENT_CONFIG), 'payload': dict(CLIENT_PAYLOAD),
        'actions': [
            ok('{"id":"srv-f","token":"tok-f"}'),
            {'op': 'tick', 'advanceMs': 1000, 'periodic': True},
            {'op': 'respond', 'status': 404},
            {'op': 'shutdown'},
        ],
    })
    # A transport failure on deregistration is logged and swallowed.
    write('client-delete-failures', {
        'startMs': START_MS, 'startPlayers': 1, 'startDirty': 1,
        'config': dict(CLIENT_CONFIG), 'payload': dict(CLIENT_PAYLOAD),
        'actions': [
            ok('{"id":"srv-g","token":"tok-g"}'),
            {'op': 'tick', 'advanceMs': 1000, 'periodic': True},
            {'op': 'respond', 'throw': 'network', 'detail': 'connection refused'},
            {'op': 'shutdown'},
        ],
    })
    # A delete that times out: the C# bounded wait surfaces the request's own
    # timeout as a caught exception, so it is the same logged failure class.
    write('client-delete-timeout', {
        'startMs': START_MS, 'startPlayers': 1, 'startDirty': 1,
        'config': dict(CLIENT_CONFIG), 'payload': dict(CLIENT_PAYLOAD),
        'actions': [
            ok('{"id":"srv-h","token":"tok-h"}'),
            {'op': 'tick', 'advanceMs': 1000, 'periodic': True},
            {'op': 'respond', 'throw': 'timeout', 'detail': 'The request timed out'},
            {'op': 'shutdown'},
        ],
    })
    # No listing yet: shutdown makes no request and logs nothing.
    write('client-delete-none', {
        'startMs': START_MS, 'startPlayers': 0, 'startDirty': None,
        'config': dict(CLIENT_CONFIG), 'payload': dict(CLIENT_PAYLOAD),
        'actions': [{'op': 'shutdown'}],
    })


def latch():
    # Slot allocation/growth (one word per 64 recipients, doubling on growth),
    # duplicate adds, single and cohort removals, slot reuse from the free stack,
    # row truncation at the rotation trim, clear and post-clear trim. Trimming
    # only ever runs while every row still holds a membership: the C# sweep
    # removes an all-zero row from the dictionary inside its own foreach, which
    # .NET rejects; the port retires the row after the walk (see the report).
    actions = []
    for recipient in range(0, 70):
        actions.append({'op': 'add', 'recipient': recipient, 'kind': 1, 'id': 7})
    actions += [
        {'op': 'add', 'recipient': 0, 'kind': 1, 'id': 7},
        {'op': 'add', 'recipient': 130, 'kind': 1, 'id': 7},
        {'op': 'add', 'recipient': 0, 'kind': 2, 'id': 9},
        {'op': 'add', 'recipient': 64, 'kind': 2, 'id': 9},
        {'op': 'add', 'recipient': 65, 'kind': 3, 'id': -1},
        {'op': 'removePeer', 'recipient': 3},
        {'op': 'removePeer', 'recipient': 3},
        {'op': 'add', 'recipient': 3, 'kind': 1, 'id': 7},
        {'op': 'removePeers', 'recipients': [64, 65, 130, 200]},
        {'op': 'add', 'recipient': 64, 'kind': 4, 'id': 1},
        {'op': 'removePeers', 'recipients': []},
        {'op': 'trim'},
        {'op': 'add', 'recipient': 1, 'kind': 5, 'id': 2},
        {'op': 'removePeer', 'recipient': 1},
        {'op': 'removePeer', 'recipient': 1},
        {'op': 'add', 'recipient': 1, 'kind': 5, 'id': 2},
        {'op': 'clear'},
        {'op': 'trim'},
        {'op': 'add', 'recipient': 9, 'kind': 6, 'id': 2},
    ]
    write('latch-membership', {'actions': actions})


if __name__ == '__main__':
    discovery()
    client()
    latch()
    print('scripts written to', FIXTURES)
