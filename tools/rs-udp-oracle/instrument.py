#!/usr/bin/env python3
"""Copy unchanged UDP source, injecting only external time/entropy/socket IO taps.

No production source is written. Renaming avoids hiding the real Core transport,
which the real loopback peer invokes. Exact anchors fail closed on source drift.
"""
from pathlib import Path
import sys
ROOT = Path(__file__).resolve().parents[2]

def replace_once(text, old, new):
    if text.count(old) != 1:
        raise RuntimeError('instrumentation anchor changed: ' + old)
    return text.replace(old, new)

def main():
    dest = Path(sys.argv[1]); dest.mkdir(parents=True, exist_ok=True)
    for path in sorted((ROOT/'src/Allegiance.Core/Transport').glob('UdpTransport*.cs')):
        text = path.read_text(encoding='utf-8-sig')
        text = text.replace('UdpTransport', 'OracleUdpTransport').replace('UdpReceiveDelayWindow', 'OracleUdpReceiveDelayWindow').replace('StunObservation', 'OracleStunObservation')
        text = text.replace('IUdpReceiveDiagnostics', 'IOracleUdpReceiveDiagnostics').replace('DelayHistogram', 'OracleDelayHistogram')
        text = text.replace('Environment.TickCount64', 'OracleHooks.Now')
        text = text.replace('DateTimeOffset.UtcNow.ToUnixTimeSeconds()', 'OracleHooks.UnixSeconds')
        text = text.replace('RandomNumberGenerator.GetBytes(32)', 'OracleHooks.Secret()')
        text = text.replace('RandomNumberGenerator.Fill(_hello.AsSpan(8, 16))', 'OracleHooks.Nonce(_hello.AsSpan(8, 16))')
        if path.name == 'UdpTransport.cs':
            text = replace_once(text, 'private bool RawSend(ReadOnlySpan<byte> data, IPEndPoint endpoint)\n    {',
                'private bool RawSend(ReadOnlySpan<byte> data, IPEndPoint endpoint)\n    {\n        if (OracleHooks.Send is { } send) return send(data, endpoint);')
            text = replace_once(text, 'if (!_peers.Remove(p.Id)) return;',
                'if (!_peers.Remove(p.Id)) return;\n        OracleHooks.Drop?.Invoke(p.Id, reason);')
        (dest/path.name).write_text(text)
    profiling=(ROOT/'src/Allegiance.Core/Profiling/DelayHistogram.cs').read_text()
    profiling=profiling[:profiling.index('public readonly record struct DelayWindow')].replace('DelayHistogram','OracleDelayHistogram')
    (dest/'OracleDelayHistogram.cs').write_text(profiling)
if __name__ == '__main__': main()
