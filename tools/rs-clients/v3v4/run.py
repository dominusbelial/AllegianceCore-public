#!/usr/bin/env python3
"""Translate the shared endpoint flag to existing consumer and MCP-driver command lines."""
import argparse
from pathlib import Path
import subprocess
from urllib.parse import urlsplit

ROOT = Path(__file__).resolve().parents[3]


def main(kind, style=None):
    parser = argparse.ArgumentParser(description=f'V3/V4 external {kind}' + (f' {style}' if style else ''))
    parser.add_argument('--server-endpoint', required=True, help='tcp://HOST:PORT, udp://HOST:PORT, ws(s)://HOST:PORT/game')
    parser.add_argument('--out', type=Path, default=Path('.scratch/rs-h70/v3v4') / (kind + ('-' + style if style else '')))
    parser.add_argument('--configuration', choices=['Debug', 'Release'], default='Release')
    if kind == 'mcp':
        parser.add_argument('--mcp-exe', required=True, type=Path)
        parser.add_argument('--commands', required=True, type=Path, help='Existing driver JSONL command file (append after its .ready appears)')
    args, extra = parser.parse_known_args()
    uri = urlsplit(args.server_endpoint)
    try:
        port = uri.port or ({'ws': 80, 'wss': 443}.get(uri.scheme))
        valid = uri.scheme in ['tcp', 'udp', 'ws', 'wss'] and uri.hostname and port and 1 <= port <= 65535 and not uri.username and not uri.password and not uri.fragment
    except ValueError:
        valid = False
    if not valid:
        parser.error('expected a host and explicit valid port in --server-endpoint')
    if kind in ['mcp', 'reconnect'] and (uri.scheme != 'tcp' or uri.path not in ['', '/'] or uri.query):
        parser.error('this wrapper requires tcp://HOST:PORT')
    if kind == 'ws' and uri.scheme not in ['ws', 'wss']:
        parser.error('WS proof requires a ws:// or wss:// route; no TCP substitution')
    args.out.mkdir(parents=True, exist_ok=True)
    if kind == 'mcp':
        # Do not modify the driver; its positional interface is the existing contract.
        argv = ['python3', str(ROOT / 'scripts/mcp_driver.py'), str(args.mcp_exe.resolve()), uri.hostname, str(uri.port),
                str(args.commands.resolve()), str((args.out / 'mcp.log').resolve()), str((args.out / 'mcp-errors.log').resolve()), *extra]
    else:
        tool = {'hud': 'hud2-proof', 'browser': 'p1051-browser-host', 'ws': 'p1048-ws-proof', 'reconnect': 'reconnect-fault'}[kind]
        argv = ['dotnet', str(ROOT / f'tools/{tool}/bin/{args.configuration}/net10.0/{tool}.dll'),
                '--server-endpoint', args.server_endpoint, '--out', str(args.out / 'observation.json')]
        if style:
            argv += ['--style', style, '--capture', str(args.out / f'{style}.png'),
                     '--client-bin', str(ROOT / f'src/Allegiance.ClientCore.MonoGame/bin/{args.configuration}/net10.0')]
        argv += extra
    return subprocess.call(argv, cwd=ROOT)


if __name__ == '__main__':
    raise SystemExit('Use a generated wrapper; run.py only supplies the shared CLI translation.')
