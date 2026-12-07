#!/usr/bin/env python3
"""Authored RS-H30 WebSocket-upgrade request scripts. Inputs only: no expected
outcomes live here; C# and Rust regenerate them independently."""
from pathlib import Path
import json

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'tests/Allegiance.Server.Rust.Tests/fixtures/ws-upgrade'
PEER_OUT = ROOT / 'tests/Allegiance.Server.Rust.Tests/fixtures/ws-peer'
KEY = 'dGhlIHNhbXBsZSBub25jZQ=='


def settings(**kw):
    s = dict(path='/game', allowedOrigins=['http://localhost'], knownProxies=[],
             allowLoopbackDevelopment=True, maxConnections=1024, maxPerIp=64, maxPending=256,
             attemptsPerWindow=2048, attemptsPerIpPerWindow=128, maxTrackedSources=4096,
             handshakeWindowSeconds=60, handshakeTimeoutSeconds=10)
    s.update(kw)
    return s


def request(path: str = '/game', method: str = 'GET', version: str = 'HTTP/1.1',
            origin: str | None = 'http://localhost', protocol: str | None = 'allegiance-fed-v1',
            key: str | None = KEY, wsver: str | None = '13', upgrade: str | None = 'websocket',
            conn: str = 'Upgrade', extra=(), host: str = '127.0.0.1', ending: str = '\r\n'):
    lines = [f'{method} {path} {version}', f'Host: {host}']
    if origin is not None:
        lines.append(f'Origin: {origin}')
    if upgrade is not None:
        lines.append(f'Upgrade: {upgrade}')
    lines.append(f'Connection: {conn}')
    if key is not None:
        lines.append(f'Sec-WebSocket-Key: {key}')
    if wsver is not None:
        lines.append(f'Sec-WebSocket-Version: {wsver}')
    if protocol is not None:
        lines.append(f'Sec-WebSocket-Protocol: {protocol}')
    lines.extend(extra)
    return ending.join(lines) + ending + ending


def connect(n):
    return [{'connection': n, 'op': 'connect'}]


def send(n, text, chunk=None):
    action = {'connection': n, 'op': 'send', 'text': text}
    if chunk is not None:
        action['chunk'] = chunk
    return [action]


def response(n):
    return [{'connection': n, 'op': 'response'}]


def close(n):
    return [{'connection': n, 'op': 'close'}]


def upgrade(n, text=None, chunk=None):
    return (connect(n) + send(n, text or request(), chunk) + response(n))


# ── RS-H31: authored WebSocket frame scripts (inputs only) ──────────────────

MASK = bytes([0x12, 0x34, 0x56, 0x78])


def frame(fin, opcode, payload, mask=MASK):
    """One masked client frame as authored hex (RFC 6455 §5.2-5.3)."""
    out = bytearray([(0x80 if fin else 0) | opcode])
    if len(payload) < 126:
        out.append(0x80 | len(payload))
    elif len(payload) <= 0xFFFF:
        out.append(0x80 | 126)
        out.extend(len(payload).to_bytes(2, 'big'))
    else:
        out.append(0x80 | 127)
        out.extend(len(payload).to_bytes(8, 'big'))
    out.extend(mask)
    out.extend(byte ^ mask[i & 3] for i, byte in enumerate(payload))
    return out.hex()


def close_frame(code=1000, reason=b''):
    return frame(True, 0x8, code.to_bytes(2, 'big') + reason)


def peer_settings(**kw):
    s = dict(fragmentProgressTimeoutSeconds=5, messageTimeoutSeconds=30, idleTimeoutSeconds=30,
             authenticationTimeoutSeconds=60, maxFragments=256, preLogonMaxMessageBytes=16384,
             maxQueuedBytes=33554432, maxQueuedEntries=8192, maxGuaranteedAgeSeconds=60,
             sendTimeoutSeconds=30)
    s.update(kw)
    return s


def write_peer(name, cfg, actions):
    payload = json.dumps({'settings': cfg, 'actions': actions}, indent=2, sort_keys=True) + '\n'
    (PEER_OUT / f'{name}.script.json').write_text(payload)


def up(n):
    return [{'connection': n, 'op': 'upgrade'}]


def fr(n, data, chunk=None):
    action = {'connection': n, 'op': 'frame', 'hex': data}
    if chunk is not None:
        action['chunk'] = chunk
    return [action]


def recv(n, timeout=150):
    return [{'connection': n, 'op': 'recv', 'timeoutMs': timeout}]


def queue(n, text, kind='send', key=0):
    return [{'connection': n, 'op': 'queue', 'kind': kind, 'key': key, 'text': text}]


def op(n, name, **kw):
    action = {'connection': n, 'op': name}
    action.update(kw)
    return [action]


def make_peer_scripts():
    PEER_OUT.mkdir(parents=True, exist_ok=True)

    # Fragmented input, ping/pong interleaved, arbitrary byte splits.
    actions = up(1) + fr(1, frame(False, 0x2, b'hel'), chunk=3) + fr(1, frame(True, 0x9, b'k'))
    actions += fr(1, frame(True, 0x0, b'lo')) + recv(1) + close(1)
    write_peer('fragments-ping-pong', peer_settings(), actions)

    # A ping between fragments, then a second message split byte by byte.
    actions = up(1) + fr(1, frame(False, 0x2, b'head')) + fr(1, frame(True, 0x9, b'pi'))
    actions += fr(1, frame(False, 0x0, b'-'), chunk=1) + fr(1, frame(True, 0x0, b'tail'))
    actions += fr(1, frame(True, 0x2, b'second'), chunk=1) + recv(1) + close(1)
    write_peer('ping-dribble-fragments', peer_settings(), actions)

    # Message types and frame-level violations end the peer with C#'s reasons.
    rsv = bytearray.fromhex(frame(True, 0x2, b'x'))
    rsv[0] |= 0x40  # RSV1 without a negotiated extension
    cases = [
        ('text-frame', frame(True, 0x1, b'hi')),
        ('continuation-start', frame(True, 0x0, b'abc')),
        ('rsv-bit', bytes(rsv).hex()),
        ('bad-opcode', frame(True, 0x3, b'')),
        ('fragmented-control', frame(False, 0x9, b'')),
    ]
    actions = []
    for i, (_, data) in enumerate(cases, start=1):
        actions += up(i) + fr(i, data) + recv(i) + close(i)
    write_peer('frame-violations', peer_settings(), actions)

    # Caps: pre-logon boundary (exactly 16 KiB accepted, one more refused).
    actions = up(1) + fr(1, frame(True, 0x2, b'a' * 16384)) + recv(1)
    actions += fr(1, frame(True, 0x2, b'b' * 16385)) + recv(1) + close(1)
    write_peer('prelogon-boundary', peer_settings(), actions)

    # Authenticated cap: 64 KiB + one byte is a protocol error.
    actions = up(1) + op(1, 'authenticate') + fr(1, frame(True, 0x2, b'c' * 65537)) + recv(1) + close(1)
    write_peer('authenticated-cap', peer_settings(), actions)

    # Fragment-progress deadline and the whole-message deadline.
    cfg = peer_settings(fragmentProgressTimeoutSeconds=0.1)
    actions = up(1) + fr(1, frame(False, 0x2, b'abc')) + op(1, 'stall', delayMs=350) + recv(1) + close(1)
    write_peer('fragment-deadline', cfg, actions)
    cfg = peer_settings(fragmentProgressTimeoutSeconds=10, messageTimeoutSeconds=0.2)
    actions = up(1) + fr(1, frame(False, 0x2, b'start')) + op(1, 'stall', delayMs=350)
    actions += recv(1) + close(1)
    write_peer('message-deadline', cfg, actions)

    # Keyed replacement while pending (behind a blocked writer) vs in flight.
    actions = up(1) + op(1, 'gate') + queue(1, 'head')
    actions += queue(1, 'frame-one', 'coalesce', 7) + queue(1, 'frame-two', 'coalesce', 7)
    actions += op(1, 'hold') + op(1, 'release') + recv(1) + close(1)
    write_peer('replace-pending', peer_settings(), actions)

    actions = up(1) + op(1, 'gate') + queue(1, 'frame-one', 'coalesce', 7)
    actions += op(1, 'hold') + queue(1, 'frame-two', 'coalesce', 7)
    actions += op(1, 'release') + recv(1) + close(1)
    write_peer('replace-inflight', peer_settings(), actions)

    # Guaranteed age expiry retires the peer although the writer is stalled.
    cfg = peer_settings(maxGuaranteedAgeSeconds=0.1)
    actions = up(1) + op(1, 'gate') + queue(1, 'old-guaranteed')
    actions += op(1, 'hold') + op(1, 'stall', delayMs=350) + recv(1) + op(1, 'release') + close(1)
    write_peer('guaranteed-age', cfg, actions)

    # Byte/entry caps: a guaranteed overflow retires the peer; best-effort sheds.
    cfg = peer_settings(maxQueuedBytes=64)
    actions = up(1) + op(1, 'gate') + queue(1, '0123456789abcdef0123')
    actions += queue(1, '0123456789abcdef0123') + queue(1, '0123456789abcdef0123')
    actions += recv(1) + close(1)
    write_peer('queue-hard-cap', cfg, actions)

    cfg = peer_settings(maxQueuedEntries=2)
    actions = up(1) + op(1, 'gate') + queue(1, 'head') + op(1, 'hold')
    actions += queue(1, 'best-one', 'coalesce', 3) + queue(1, 'best-two', 'coalesce', 4)
    actions += op(1, 'release') + recv(1) + close(1)
    write_peer('queue-shed', cfg, actions)

    # Flush-then-close sends the queued frames and one normal-closure frame; the
    # peer retires at the `Stop.CancelAfter` deadline (2 s) that follows it.
    actions = up(1) + queue(1, 'one') + queue(1, 'two') + op(1, 'flush') + recv(1)
    actions += op(1, 'stall', delayMs=2200) + recv(1) + close(1)
    write_peer('flush-close', peer_settings(), actions)

    # Peer close and cancellation end the peer without a server close frame.
    actions = up(1) + fr(1, close_frame(1000, b'bye')) + recv(1) + close(1)
    write_peer('peer-close', peer_settings(), actions)
    actions = up(1) + op(1, 'gate') + queue(1, 'pending-answer') + op(1, 'cancel') + recv(1) + close(1)
    write_peer('cancel', peer_settings(), actions)

    # Fragment-count cap: the third piece of one message exceeds MaxFragments.
    cfg = peer_settings(maxFragments=2)
    actions = up(1) + fr(1, frame(False, 0x2, b'a')) + fr(1, frame(False, 0x0, b'b'))
    actions += fr(1, frame(True, 0x0, b'c')) + recv(1) + close(1)
    write_peer('fragment-count', cfg, actions)


def write(name, cfg, actions):
    payload = json.dumps({'settings': cfg, 'actions': actions}, indent=2, sort_keys=True) + '\n'
    (OUT / f'{name}.script.json').write_text(payload)


def main():
    OUT.mkdir(parents=True, exist_ok=True)

    write('accept-basic', settings(), upgrade(1) + close(1))
    write('accept-dribble', settings(), connect(1) + send(1, request(), chunk=1) + response(1) + close(1))
    # Arbitrary byte-split points: a 7-byte chunking and a head completed after a
    # pause that stays inside the handshake deadline.
    write('accept-split', settings(), connect(1) + send(1, request(), chunk=7) + response(1) + close(1))
    late = settings(handshakeTimeoutSeconds=1)
    actions = connect(1) + send(1, request()[:40]) + [{'connection': 1, 'op': 'stall', 'delayMs': 200}]
    actions += send(1, request()[40:]) + response(1) + close(1)
    write('accept-late-completion', late, actions)

    # P1048 refusal order: rate attempt, path/method, transport privilege, Origin, protocol.
    cases = [
        ('wrong-path', request(path='/nope')),
        ('trailing-slash', request(path='/game/')),
        ('query', request(path='/game?x=1')),
        ('empty-query', request(path='/game?')),
        ('post', request(method='POST')),
        ('plain-get', request(upgrade=None, conn='keep-alive', protocol=None, key=None, wsver=None)),
        ('no-origin', request(origin=None)),
        ('two-origins', request(extra=('Origin: http://localhost',))),
        ('origin-empty', request(origin='')),
        ('origin-case', request(origin='HTTP://localhost')),
        ('origin-port', request(origin='http://localhost:80')),
        ('origin-slash', request(origin='http://localhost/')),
        ('origin-unknown', request(origin='https://evil.invalid')),
        ('no-protocol', request(protocol=None)),
        ('wrong-protocol', request(protocol='other')),
        ('two-protocol-headers', request(extra=('Sec-WebSocket-Protocol: other',))),
        ('protocol-list', request(protocol='allegiance-fed-v1, other')),
        ('version-12', request(wsver='12')),
        ('version-list', request(wsver='13, 13')),
        ('version-mixed', request(wsver='13, 12')),
        ('two-version-headers', request(extra=('Sec-WebSocket-Version: 13',))),
        ('two-key-headers', request(extra=('Sec-WebSocket-Key: ' + KEY,))),
        ('upgrade-case', request(upgrade='WebSocket')),
        ('short-key', request(key='short')),
        ('bad-key-base64', request(key='!!!!!!!!!!!!!!!!!!!!!!!!')),
        ('no-upgrade', request(upgrade=None)),
        ('conn-token', request(conn='keep-alive, Upgrade')),
        ('conn-not-upgrade', request(conn='websocket')),
        ('mixed-case-headers', request().replace('Origin:', 'origin:').replace('Sec-WebSocket-Protocol:', 'sec-websocket-protocol:')),
    ]
    actions = []
    for i, (_, text) in enumerate(cases, start=1):
        actions += upgrade(i, text) + close(i)
    write('refusal-cases', settings(), actions)

    # Exact Origin allow-list matching, two configured origins.
    cfg = settings(allowedOrigins=['http://localhost', 'https://lobby.invalid'])
    actions = []
    for i, origin in enumerate(['http://localhost', 'https://lobby.invalid', 'http://localhost:80', 'http://localhost/'], start=1):
        actions += upgrade(i, request(origin=origin)) + close(i)
    write('origin-list', cfg, actions)

    # Plain ws loopback development is off: only a trusted https scheme passes.
    cfg = settings(allowedOrigins=['https://lobby.invalid'], allowLoopbackDevelopment=False)
    actions = upgrade(1, request(origin='https://lobby.invalid')) + close(1)
    actions += upgrade(2, request(origin='https://lobby.invalid', extra=('X-Forwarded-For: 198.51.100.7', 'X-Forwarded-Proto: https'))) + close(2)
    write('loopback-dev-off', cfg, actions)

    # Known proxies configured: the loopback dev bypass disables itself.
    cfg = settings(allowedOrigins=['https://lobby.invalid'], allowLoopbackDevelopment=True, knownProxies=['127.0.0.1'])
    actions = upgrade(1, request(origin='https://lobby.invalid')) + close(1)
    actions += upgrade(2, request(origin='https://lobby.invalid', extra=('X-Forwarded-For: 198.51.100.7', 'X-Forwarded-Proto: https'))) + close(2)
    write('loopback-dev-proxy-configured', cfg, actions)

    # One trusted proxy hop: ForwardLimit 1, RequireHeaderSymmetry.
    cfg = settings(allowedOrigins=['https://lobby.invalid'], allowLoopbackDevelopment=False, knownProxies=['127.0.0.1'])
    forwarded = [
        ('xff-xfp', ('X-Forwarded-For: 198.51.100.7', 'X-Forwarded-Proto: https')),
        ('xff-only', ('X-Forwarded-For: 198.51.100.7',)),
        ('xfp-only', ('X-Forwarded-Proto: https',)),
        ('xff-list', ('X-Forwarded-For: 198.51.100.7, 203.0.113.9', 'X-Forwarded-Proto: https')),
        ('xff-proxy-last', ('X-Forwarded-For: 203.0.113.9, 127.0.0.1', 'X-Forwarded-Proto: https')),
        ('xff-invalid', ('X-Forwarded-For: not-an-ip', 'X-Forwarded-Proto: https')),
        ('xff-ipv6', ('X-Forwarded-For: 2001:db8::7', 'X-Forwarded-Proto: https')),
        ('xfp-http', ('X-Forwarded-For: 198.51.100.7', 'X-Forwarded-Proto: http')),
        ('two-xff', ('X-Forwarded-For: 198.51.100.7', 'X-Forwarded-For: 203.0.113.9', 'X-Forwarded-Proto: https')),
    ]
    actions = []
    for i, (_, extra) in enumerate(forwarded, start=1):
        actions += upgrade(i, request(origin='https://lobby.invalid', extra=extra)) + close(i)
    write('proxy-forwarded', cfg, actions)

    # Physical admission: total and per-IP caps, then slot reuse.
    write('physical-cap', settings(maxConnections=1), connect(1) + connect(2) + close(1) + connect(3) + response(3) + close(3))
    write('physical-per-ip', settings(maxPerIp=1), connect(1) + connect(2) + close(1))

    # Exact proxy exemption bypasses the physical per-IP cap but the upgrade
    # source table has no exemption (P1052 F1).
    cfg = settings(allowedOrigins=['https://lobby.invalid'], allowLoopbackDevelopment=False,
                   knownProxies=['127.0.0.1'], maxPerIp=1)
    text = request(origin='https://lobby.invalid', extra=('X-Forwarded-For: 198.51.100.7', 'X-Forwarded-Proto: https'))
    actions = connect(1) + send(1, text) + response(1) + connect(2) + send(2, text) + response(2) + close(1) + close(2)
    write('physical-exempt', cfg, actions)

    # Attempt windows and expiry. A trusted proxy exempts the physical per-IP
    # quota (P1052 F1) while the upgrade source table still has no exemption, so
    # the source-layer per-IP attempt quota is reachable through the proxy.
    cfg = settings(allowedOrigins=['https://lobby.invalid'], allowLoopbackDevelopment=False,
                   knownProxies=['127.0.0.1'], attemptsPerIpPerWindow=1, handshakeWindowSeconds=0.3)
    proxied = request(origin='https://lobby.invalid', extra=('X-Forwarded-For: 198.51.100.7', 'X-Forwarded-Proto: https'))
    actions = upgrade(1, proxied) + close(1) + upgrade(2, proxied) + close(2)
    actions += [{'connection': 3, 'op': 'connect'}, {'connection': 3, 'op': 'stall', 'delayMs': 400}]
    actions += send(3, proxied) + response(3) + close(3)
    write('rate-attempts', cfg, actions)
    # The physical table's global attempt quota is charged per TCP connection and
    # is always reached before the shadowed source-layer global quota.
    write('physical-attempts', settings(attemptsPerWindow=2), upgrade(1) + close(1) + upgrade(2) + close(2) + connect(3))

    # Handshake deadline: a silent or partial head is aborted with no bytes.
    cfg = settings(handshakeTimeoutSeconds=0.5)
    write('handshake-timeout', cfg, connect(1) + [{'connection': 1, 'op': 'stall', 'delayMs': 900}] + response(1) + close(1))
    partial = request()[:40]
    write('handshake-partial', cfg, connect(1) + send(1, partial) + [{'connection': 1, 'op': 'stall', 'delayMs': 900}] + response(1) + close(1))

    # uint32 peer-ID exhaustion fails closed and releases the lease.
    actions = upgrade(1) + close(1) + [{'connection': 2, 'op': 'set_next_id', 'value': 4294967295}]
    actions += upgrade(2) + close(2)
    write('next-id-overflow', settings(), actions)

    # Kestrel HTTP/1 request parsing boundaries.
    big = 'X-Big: ' + 'a' * 17000
    many = tuple(f'X-{i}: v' for i in range(26))
    cases = [
        ('hdr-count-33', request(extra=many)),
        ('hdr-size', request(extra=(big,))),
        ('long-target', request(path='/game/' + 'a' * 9000)),
        ('malformed', 'garbage\r\n\r\n'),
        ('no-host', '\r\n'.join(['GET /game HTTP/1.1', 'Origin: http://localhost', 'Upgrade: websocket',
                                  'Connection: Upgrade', 'Sec-WebSocket-Key: ' + KEY,
                                  'Sec-WebSocket-Version: 13', 'Sec-WebSocket-Protocol: allegiance-fed-v1']) + '\r\n\r\n'),
        ('two-host', request(extra=('Host: other',))),
        ('obs-fold', request(extra=(' more',))),
        ('header-name-space', request(extra=('X A: v',))),
        ('lf-only', request(ending='\n')),
        ('absolute-form', request(path='http://127.0.0.1/game')),
        ('absolute-mismatch', request(path='http://127.0.0.1/game', host='127.0.0.1:9999')),
        ('percent-path', request(path='/%67ame')),
        ('http-1-0', request(version='HTTP/1.0')),
        ('double-space', request().replace('GET /game', 'GET  /game')),
    ]
    actions = []
    for i, (_, text) in enumerate(cases, start=1):
        actions += upgrade(i, text) + close(i)
    write('header-limits', settings(), actions)

    make_peer_scripts()


if __name__ == '__main__':
    main()